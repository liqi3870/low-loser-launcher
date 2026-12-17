using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace WpfJavaLauncher.Services
{
    /// <summary>
    /// 启动参数解析与 natives 解压服务。
    /// 从 MainWindow 拆出，方法体原样搬运，不改逻辑。
    /// NeoForge 的 -p 模块路径拼装、legacy_classpath.txt 换行分隔等踩坑逻辑原样保留。
    /// </summary>
    public class LaunchService
    {
        private readonly Action<string> _log;

        public LaunchService(Action<string> log)
        {
            _log = log;
        }

        /// <summary>
        /// 解析 version.json，构建 classpath 和启动参数字符串
        /// 兼容老格式（minecraftArguments 模板）和新格式（arguments.game + arguments.jvm）
        /// </summary>
        public (string classpath, string arguments, string javaLibraryPath) ParseLaunchArguments(
                string versionJsonPath, string version, string minecraftDir, string playerName, int memoryMb, string customJvmArgs, 
                    string uuid, string accessToken, string userType = "legacy")
        {
            string cleanLibrariesDir = Path.Combine(minecraftDir, "libraries").Replace("\\", "/");

            var jsonText = File.ReadAllText(versionJsonPath);
            var versionJson = JsonSerializer.Deserialize<VersionJson>(jsonText,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            // 1. 构建 classpath（含 inheritsFrom 继承处理，见 BuildClasspath）
            var classpathParts = BuildClasspath(versionJson, version, minecraftDir);
            var classpath = string.Join(";", classpathParts);

            // 2. natives 目录
            // 老格式：${natives_directory} = nativesDir（不含 OS 子目录），javaLibraryPath = 含 OS 的完整路径
            var nativesDir = Path.Combine(minecraftDir, "versions", version, "natives");
            var javaLibraryPath = Path.Combine(nativesDir, "windows");

            // 3. 公共占位符值（使用传入的 UUID 和 Token）
            var username = playerName;
            var assetIndex = versionJson?.assetIndex?.id ?? versionJson?.assets ?? "1.12";

            // 【版本隔离】直接使用版本文件夹作为工作目录
            var gameDir = Path.Combine(minecraftDir, "versions", version);
            Directory.CreateDirectory(gameDir);

            var assetsDir = Path.Combine(minecraftDir, "assets");
            var versionId = version;
            var launcherName = "loomy";
            var osName = "windows";

            var ctx = new LaunchContext
            {
                Version = version,
                VersionJson = versionJson,
                MinecraftDir = minecraftDir,
                Classpath = classpath,
                ClasspathParts = classpathParts,
                CleanLibrariesDir = cleanLibrariesDir,
                NativesDir = javaLibraryPath,
                JavaLibraryPath = javaLibraryPath,
                GameDir = gameDir,
                AssetsDir = assetsDir,
                AssetIndex = assetIndex,
                VersionId = versionId,
                Uuid = uuid,
                AccessToken = accessToken,
                UserType = userType,
                Username = username,
                LauncherName = launcherName,
                OsName = osName,
                MemoryMb = memoryMb,
                CustomJvmArgs = customJvmArgs
            };

            // 4. 判断是老格式还是新格式
            bool isNewFormat = string.IsNullOrEmpty(versionJson?.minecraftArguments)
                               && versionJson?.arguments != null
                               && ((versionJson.arguments.game?.Count ?? 0) > 0
                                    || (versionJson.arguments.jvm?.Count ?? 0) > 0);

            var sb = new StringBuilder();

            if (isNewFormat)
            {
                // ===== 新格式（1.13+）：arguments.jvm + 主类 + arguments.game =====
                var mainClass = versionJson?.mainClass ?? "net.minecraft.client.main.Main";

                // 【核心修复】正确使用 legacyClassPath.file 来加载类路径列表
                string cpFilePath = Path.Combine(nativesDir, "legacy_classpath.txt");
                // 【终极修复】用换行符分隔路径，避免 BootstrapLauncher 把分号当冒号解析
                File.WriteAllText(cpFilePath, string.Join(Environment.NewLine, classpathParts));
                ctx.CpFilePath = cpFilePath;

                var jvmArgs = BuildJvmArgs(ctx);
                PostProcessNeoForgeArgs(jvmArgs, ctx);

                jvmArgs.Add("-cp");
                jvmArgs.Add(classpath);

                var gameArgs = BuildGameArgs(ctx);

                // 拼装：jvm参数 + 主类 + game参数
                _log($"DEBUG gameArgs: {string.Join(" | ", gameArgs)}\r\n");

                // 【核心修复】专门处理 -p 后面的长路径，避免 Java 报 Illegal char <:>
                for (int i = 0; i < jvmArgs.Count; i++)
                {
                    string arg = jvmArgs[i];

                    // 如果当前参数是 -p，那么下一个参数必定是那一长串模块路径
                    if (arg == "-p")
                    {
                        sb.Append("-p ");
                        if (i + 1 < jvmArgs.Count)
                        {
                            string longPath = jvmArgs[i + 1];
                            // 替换掉可能会导致 Java 解析崩溃的冒号，确保每个 .jar 之间只有分号
                            longPath = System.Text.RegularExpressions.Regex.Replace(
                                longPath,
                                @"\.jar:",
                                ".jar;",
                                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

                            // 不要给这一长串路径加双引号！直接扔进去
                            sb.Append(longPath).Append(' ');
                            i++; // 跳过已经处理过的路径
                        }
                        continue;
                    }

                    // 普通参数沿用之前的逻辑
                    if (arg.StartsWith("-D") && arg.Contains("=\""))
                        sb.Append(arg).Append(' ');
                    else
                        sb.Append(QuoteIfNeeded(arg)).Append(' ');
                }
                sb.Append(QuoteIfNeeded(mainClass)).Append(' ');
                foreach (var arg in gameArgs)
                    sb.Append(QuoteIfNeeded(arg)).Append(' ');
            }
            else
            {
                // ===== 老格式（1.12.2）：minecraftArguments 模板 =====
                var mainClass = versionJson?.mainClass ?? "net.minecraft.launchwrapper.Launch";

                // 最大内存
                sb.Append($"-Xmx{memoryMb}M ");

                // -Djava.library.path（指向解压出来的 natives 目录）
                sb.Append($"-Djava.library.path=\"{javaLibraryPath}\" ");

                // -cp（所有 jar 包路径拼接，Windows 下用 ; 分隔，含空格需引号包裹）
                sb.Append($"-cp \"{classpath}\" ");

                // 主类
                sb.Append($"{mainClass} ");

                // minecraftArguments 模板替换后的参数
                sb.Append($"--username {username} --version {version} --gameDir \"{gameDir}\" --assetsDir \"{assetsDir}\" --assetIndex {assetIndex} --uuid {uuid} --accessToken {accessToken} --userType {userType} --versionType release ");
            }

            var arguments = sb.ToString().Trim();

            return (classpath, arguments, javaLibraryPath);
        }

        private string GenerateOfflineUuid(string username)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            var hash = md5.ComputeHash(Encoding.UTF8.GetBytes($"OfflinePlayer:{username}"));
            var uuidBytes = new byte[16];
            Array.Copy(hash, uuidBytes, 16);
            return new Guid(uuidBytes).ToString();
        }

        // ===== 拆分出的子方法（从 ParseLaunchArguments 拆出） =====

        private struct LaunchContext
        {
            public string Version;
            public VersionJson? VersionJson;
            public string MinecraftDir;
            public string Classpath;
            public List<string> ClasspathParts;
            public string CleanLibrariesDir;
            public string NativesDir;
            public string JavaLibraryPath;
            public string GameDir;
            public string AssetsDir;
            public string AssetIndex;
            public string VersionId;
            public string Uuid;
            public string AccessToken;
            public string UserType;
            public string Username;
            public string LauncherName;
            public string OsName;
            public int MemoryMb;
            public string CpFilePath;
            public string CustomJvmArgs;
        }

        private List<string> BuildClasspath(VersionJson? versionJson, string version, string minecraftDir)
        {
            // 【核心修复】处理 inheritsFrom 继承，把父版本的库合并进来
            if (versionJson != null && !string.IsNullOrEmpty(versionJson.inheritsFrom))
            {
                string parentJsonPath = Path.Combine(minecraftDir, "versions", versionJson.inheritsFrom, $"{versionJson.inheritsFrom}.json");
                if (File.Exists(parentJsonPath))
                {
                    var parentText = File.ReadAllText(parentJsonPath);
                    var parentJson = JsonSerializer.Deserialize<VersionJson>(parentText, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (parentJson != null)
                    {
                        var parentLibs = parentJson.libraries ?? new List<LibraryInfo>();
                        var childLibs = versionJson.libraries ?? new List<LibraryInfo>();
                        var mergedLibs = new List<LibraryInfo>(parentLibs);

                        foreach (var lib in childLibs)
                        {
                            mergedLibs.RemoveAll(l => l.name == lib.name);
                            mergedLibs.Add(lib);
                        }
                        versionJson.libraries = mergedLibs;

                        if (string.IsNullOrEmpty(versionJson.mainClass))
                            versionJson.mainClass = parentJson.mainClass;

                        if (string.IsNullOrEmpty(versionJson.assets))
                            versionJson.assets = parentJson.assets;
                        if (versionJson.assetIndex == null || string.IsNullOrEmpty(versionJson.assetIndex.id))
                            versionJson.assetIndex = parentJson.assetIndex;
                    }
                }
            }

            var classpathParts = new List<string>();
            string jarVersion = string.IsNullOrEmpty(versionJson?.jar) ? version : versionJson.jar;

            if (version.StartsWith("neoforge"))
            {
                string nfVersionStr = version.Replace("neoforge-", "");
                string vanillaJar = Path.Combine(minecraftDir, "versions", jarVersion, $"{jarVersion}.jar");
                string patchedJar = Path.Combine(minecraftDir, "libraries", "net", "neoforged", "minecraft-client-patched", nfVersionStr, $"minecraft-client-patched-{nfVersionStr}.jar");
                string universalJar = Path.Combine(minecraftDir, "libraries", "net", "neoforged", "neoforge", nfVersionStr, $"neoforge-{nfVersionStr}-universal.jar");

                if (File.Exists(vanillaJar)) classpathParts.Add(vanillaJar);
                if (File.Exists(patchedJar)) classpathParts.Add(patchedJar);
                if (File.Exists(universalJar)) classpathParts.Add(universalJar);
                else classpathParts.Add(vanillaJar);
            }
            else
            {
                classpathParts.Add(Path.Combine(minecraftDir, "versions", jarVersion, $"{jarVersion}.jar"));
            }

            foreach (var lib in versionJson?.libraries ?? new List<LibraryInfo>())
            {
                if (ShouldSkipLibrary(lib)) continue;
                var libPath = GetLibraryLocalPath(lib.name, minecraftDir);
                classpathParts.Add(libPath);
            }

            return classpathParts;
        }

        private List<string> BuildJvmArgs(LaunchContext ctx)
        {
            var jvmArgs = new List<string>
            {
                $"-Xmx{ctx.MemoryMb}M",
                $"-Djava.library.path=\"{ctx.JavaLibraryPath}\"",
                $"-Dorg.lwjgl.librarypath=\"{ctx.JavaLibraryPath}\"",
                $"-Djna.tmpdir=\"{ctx.JavaLibraryPath}\"",
                $"-Dorg.lwjgl.system.SharedLibraryExtractPath=\"{ctx.JavaLibraryPath}\"",
                $"-Dio.netty.native.workdir=\"{ctx.JavaLibraryPath}\"",
                $"-DlegacyClassPath.file=\"{ctx.CpFilePath}\""
            };

            // 【新增】拆分自定义 JVM 参数，放在最前面（用户参数优先级最高）
            if (!string.IsNullOrWhiteSpace(ctx.CustomJvmArgs))
            {
                var customArgs = SplitArguments(ctx.CustomJvmArgs);
                jvmArgs.InsertRange(0, customArgs);
            }

            foreach (var entry in ctx.VersionJson?.arguments?.jvm ?? new List<ArgumentEntry>())
            {
                // 【新增】整组跳过 quickPlay，避免多个 quick play 选项同时传入导致游戏崩溃
                string? entryValue = entry.value;
                if (entryValue != null && entryValue.Contains("quickPlay"))
                {
                    continue;
                }
                if (!PassesRules(entry.rules)) continue;

                if (entry.value == "-cp" ||
                    entry.value == "-classpath" ||
                    entry.value == "${classpath}" ||
                    entry.value.Contains("-cp ") ||
                    entry.value.Contains("-classpath ") ||
                    entry.value.Contains("-Djava.library.path=") ||
                    entry.value.Contains("-Dorg.lwjgl.librarypath=") ||
                    entry.value.Contains("-Djna.tmpdir=") ||
                    entry.value.Contains("-Dorg.lwjgl.system.SharedLibraryExtractPath=") ||
                    entry.value.Contains("-Dio.netty.native.workdir=") ||
                    entry.value.Contains("-XstartOnFirstThread"))
                {
                    continue;
                }

                var value = ReplacePlaceholders(entry.value, ctx.Classpath, ctx.NativesDir, ctx.GameDir,
                    ctx.AssetsDir, ctx.AssetIndex, ctx.VersionId, ctx.Uuid, ctx.AccessToken, ctx.Username,
                    ctx.LauncherName, ctx.OsName, ctx.UserType); // 最后加上 ctx.UserType
                if (value.Contains("${library_directory}") || value.Contains("/log4j-"))
                {
                    string dirtyLib = Path.Combine(ctx.NativesDir, "..", "..", "..", "..", "libraries").Replace("\\", "/");
                    string cleanLib = Path.GetFullPath(Path.Combine(ctx.MinecraftDir, "libraries")).Replace("\\", "/");
                    value = value.Replace(dirtyLib, ctx.CleanLibrariesDir);
                }

                // ==========================================
                // 【核心修复】处理 Mojang 拼在一起的参数
                // 如果这串包含空格且不是以引号开头的路径，按空格拆开
                // ==========================================
                if (value.Contains(" ") && !value.StartsWith("\"") && !value.Contains("=") && !value.Contains(";"))
                {
                    var parts = value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var p in parts)
                    {
                        jvmArgs.Add(p);
                    }
                }
                else
                {
                    jvmArgs.Add(value);
                }
            }

            return jvmArgs;
        }

        private void PostProcessNeoForgeArgs(List<string> jvmArgs, LaunchContext ctx)
        {
            if (!ctx.Version.StartsWith("neoforge")) return;

            // 1. 从 libraries 里动态提取 log4j-api、log4j-core 和 log4j-slf4j2-impl 的版本
            string log4jApiVersion = "";
            string log4jCoreVersion = "";
            string log4jSlf4jVersion = ""; // 新增：这个也经常版本对不上

            foreach (var lib in ctx.VersionJson?.libraries ?? new List<LibraryInfo>())
            {
                if (lib.name.StartsWith("org.apache.logging.log4j:log4j-api:"))
                    log4jApiVersion = lib.name.Split(':')[2];
                else if (lib.name.StartsWith("org.apache.logging.log4j:log4j-core:"))
                    log4jCoreVersion = lib.name.Split(':')[2];
                else if (lib.name.StartsWith("org.apache.logging.log4j:log4j-slf4j2-impl:"))
                    log4jSlf4jVersion = lib.name.Split(':')[2];
            }

            // 2. 构造三个 jar 的本地绝对路径（统一用正斜杠，避免 Windows 路径解析问题）
            string libBase = Path.Combine(ctx.MinecraftDir, "libraries", "org", "apache", "logging", "log4j").Replace("\\", "/");
            string log4jApi = $"{libBase}/log4j-api/{log4jApiVersion}/log4j-api-{log4jApiVersion}.jar";
            string log4jCore = $"{libBase}/log4j-core/{log4jCoreVersion}/log4j-core-{log4jCoreVersion}.jar";
            string log4jSlf4j = $"{libBase}/log4j-slf4j2-impl/{log4jSlf4jVersion}/log4j-slf4j2-impl-{log4jSlf4jVersion}.jar";

            // 3. 检查文件是否真的存在，不存在就跳过（防止塞入坏路径）
            var requiredJars = new List<string>();
            if (File.Exists(log4jApi)) requiredJars.Add(log4jApi);
            if (File.Exists(log4jCore)) requiredJars.Add(log4jCore);
            if (File.Exists(log4jSlf4j)) requiredJars.Add(log4jSlf4j);

            if (requiredJars.Count == 0) return;

            // 4. 找到 -p 参数，把 log4j 的 jar 塞到模块路径的最前面
            int pIndex = jvmArgs.IndexOf("-p");
            if (pIndex != -1 && pIndex + 1 < jvmArgs.Count)
            {
                string existingPath = jvmArgs[pIndex + 1];
                string prefix = string.Join(";", requiredJars);
                if (!existingPath.Contains("log4j-api"))
                {
                    jvmArgs[pIndex + 1] = $"{prefix};{existingPath}";
                }
            }
            else
            {
                // 如果 JSON 里压根没有 -p，我们就手动加一个
                string modulePath = string.Join(";", requiredJars);
                jvmArgs.Insert(0, "-p");
                jvmArgs.Insert(1, modulePath);
            }
        }

        private List<string> BuildGameArgs(LaunchContext ctx)
        {
            var gameArgs = new List<string>();

            // 【核心修复】如果当前版本有 inheritsFrom，先加载父版本的 arguments.game 并合并
            var allGameEntries = new List<ArgumentEntry>();
            if (!string.IsNullOrEmpty(ctx.VersionJson?.inheritsFrom))
            {
                string parentJsonPath = Path.Combine(ctx.MinecraftDir, "versions", ctx.VersionJson.inheritsFrom, $"{ctx.VersionJson.inheritsFrom}.json");
                if (File.Exists(parentJsonPath))
                {
                    var parentText = File.ReadAllText(parentJsonPath);
                    var parentJson = JsonSerializer.Deserialize<VersionJson>(parentText,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (parentJson?.arguments?.game != null)
                        allGameEntries.AddRange(parentJson.arguments.game);
                }
            }

            // 子版本自己的 game 参数追加在后面（Forge 的 --launchTarget 等）
            if (ctx.VersionJson?.arguments?.game != null)
                allGameEntries.AddRange(ctx.VersionJson.arguments.game);

            foreach (var entry in allGameEntries)
            {
                if (entry.value == "--demo") continue;
                if (!PassesRules(entry.rules)) continue;

                var value = ReplacePlaceholders(entry.value, ctx.Classpath, ctx.NativesDir, ctx.GameDir,
                    ctx.AssetsDir, ctx.AssetIndex, ctx.VersionId, ctx.Uuid, ctx.AccessToken, ctx.Username,
                    ctx.LauncherName, ctx.OsName, ctx.UserType);

                if (string.IsNullOrWhiteSpace(value)) continue;
                // 【核心修复】Quick Play 参数如果替换后只剩参数名（没有值），直接跳过
                if (value.StartsWith("--quickPlay") && !value.Contains(' '))
                {
                    continue;
                }
                if (value.StartsWith("--") && value.Contains(' '))
                {
                    var parts = SplitArguments(value);
                    foreach (var p in parts)
                    {
                        if (!string.IsNullOrWhiteSpace(p))
                            gameArgs.Add(p);
                    }
                }
                else
                {
                    gameArgs.Add(value);
                }
            }
            // 【核心修复】整组剔除 quickPlay 参数及其值，防止 "Only one quick play option can be specified" 崩溃
            var filtered = new List<string>();
            for (int i = 0; i < gameArgs.Count; i++)
            {
                string arg = gameArgs[i];
                if (arg.StartsWith("--quickPlay", StringComparison.OrdinalIgnoreCase))
                {
                    // 跳过参数名本身
                    i++;
                    // 再跳过紧跟它的值（占位符或空串）
                    if (i < gameArgs.Count && !gameArgs[i].StartsWith("--"))
                        continue;
                    else
                        i--;
                    continue;
                }
                filtered.Add(arg);
            }
            gameArgs = filtered;

            return gameArgs;

        }
        /// <summary>
        /// 判断 argument entry 的 rules 是否通过（当前系统是 windows）
        /// </summary>
        private bool PassesRules(List<ArgumentRuleInfo>? rules)
        {
            if (rules == null || rules.Count == 0)
                return true;  // 无 rules = 无限制

            // 如果有任何 exclude 规则匹配当前系统，跳过
            foreach (var rule in rules)
            {
                if (rule.action == "exclude" && RuleMatchesOs(rule))
                    return false;
            }

            // 如果有 require 规则，必须全部匹配，否则跳过
            foreach (var rule in rules)
            {
                if (rule.action == "require" && !RuleMatchesOs(rule))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// 判断规则是否匹配当前系统（windows）
        /// </summary>
        private bool RuleMatchesOs(ArgumentRuleInfo rule)
        {
            if (rule.os == null || string.IsNullOrEmpty(rule.os.name))
                return true;  // 无 os 限制 = 匹配所有系统

            const string currentOs = "windows";
            return rule.os.name.Equals(currentOs, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 替换 argument 中的占位符（新格式 arguments 专用）
        /// </summary>

private static string ReplacePlaceholders(
    string value,
    string classpath,
    string nativesDir,
    string gameDir,
    string assetsDir,
    string assetIndex,
    string version,
    string uuid,
    string accessToken,
    string username,
    string launcherName,
    string osName,
    string userType)
        {
            return value
                // === 老版本变量 ===
                .Replace("${natives_directory}", nativesDir)
                .Replace("${{library_directory}}", Path.GetFullPath(Path.Combine(Path.GetDirectoryName(gameDir)!, "..", "..", "libraries")).Replace("\\", "/"))
                .Replace("${library_directory}", Path.GetFullPath(Path.Combine(Path.GetDirectoryName(gameDir)!, "..", "..", "libraries")).Replace("\\", "/"))
                .Replace("${classpath}", classpath)
                .Replace("${classpath}", classpath)
                .Replace("${game_directory}", gameDir)
                .Replace("${assets_directory}", assetsDir)
                .Replace("${asset_index}", assetIndex)
                .Replace("${version}", version)
                .Replace("${uuid}", uuid)
                .Replace("${accessToken}", accessToken)
                .Replace("${username}", username)
                .Replace("${launcher_name}", launcherName)
                .Replace("${os_name}", osName)
                .Replace("${primary_version}", version)

                // === 1.20+ 新版本变量（关键修复） ===
                .Replace("${auth_player_name}", username)
                .Replace("${version_name}", version)
                .Replace("${assets_root}", assetsDir)
                .Replace("${assets_index_name}", assetIndex)
                .Replace("${auth_uuid}", uuid)
                .Replace("${auth_access_token}", accessToken)
                .Replace("${clientid}", userType == "msa" ? "00000000402b5328" : "offline") // msa 随便填个非空的值
                .Replace("${auth_xuid}", userType == "msa" ? "" : "offline")
                .Replace("${version_type}", "release")
                .Replace("${user_type}", userType) // 动态替换为 msa 或 legacy
                .Replace("${launcher_version}", "1.0")
                .Replace("${resolution_width}", "854")
                .Replace("${resolution_height}", "480")
;
        }

        /// <summary>
        /// 如果参数含空格或分号（classpath），用双引号包裹
        /// </summary>
        private static string QuoteIfNeeded(string arg)
        {
            if (string.IsNullOrEmpty(arg))
                return string.Empty;

            // classpath 用 ; 分隔，必须引号包裹；路径含空格也需引号包裹
            // 【核心修复】如果参数里包含冒号（比如 module-path 里的 D:/...），也必须加引号，否则 Java 会误以为这是环境变量的分隔符
            if (arg.Contains(";") || arg.Contains(" ") || arg.Contains(":"))
                return $"\"{arg}\"";
            return arg;
        }

        /// <summary>
        /// 分割参数字符串（处理引号）
        /// </summary>
        public static List<string> SplitArguments(string arguments)
        {
            var result = new List<string>();
            int i = 0;
            while (i < arguments.Length)
            {
                while (i < arguments.Length && char.IsWhiteSpace(arguments[i])) i++;
                if (i >= arguments.Length) break;

                var sb = new StringBuilder();
                bool inQuotes = false;
                while (i < arguments.Length)
                {
                    char c = arguments[i];
                    if (c == '"')
                    {
                        inQuotes = !inQuotes;
                    }
                    else if (char.IsWhiteSpace(c) && !inQuotes)
                    {
                        break;
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    i++;
                }
                result.Add(sb.ToString());
            }
            return result;
        }


        /// <summary>
        /// 从 libraries 中提取 natives/windows/ 下的原生库
        /// </summary>
        public void ExtractNatives(string versionJsonPath, string minecraftDir, string version)
        {
            // 1. 读取 JSON
            var jsonText = File.ReadAllText(versionJsonPath);
            var versionJson = JsonSerializer.Deserialize<VersionJson>(jsonText,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            // 2. 准备目录
            var nativesDir = Path.Combine(minecraftDir, "versions", version, "natives", "windows");
            try
            {
                if (Directory.Exists(nativesDir))
                {
                    Directory.Delete(nativesDir, true);
                }
            }
            catch (IOException ex)
            {
                // 说明上一局的游戏没关干净，DLL 被占用
                _log($"[警告] 无法清理旧的 natives 目录（游戏可能没关干净）：{ex.Message}\r\n");
                _log("[警告] 将跳过清理，直接使用现有文件尝试启动。如果进游戏报错，请先关闭游戏再试。\r\n");
            }
            catch (UnauthorizedAccessException ex)
            {
                _log($"[警告] 清理 natives 目录无权限：{ex.Message}\r\n");
                _log("[警告] 将跳过清理，直接使用现有文件尝试启动。\r\n");
            }

            // 确保目录存在（即使清理失败，可能目录本身还在）
            Directory.CreateDirectory(nativesDir);

            // 3. 遍历库，找 natives-windows 压缩包解压
            foreach (var lib in versionJson?.libraries ?? new List<LibraryInfo>())
            {
                // ShouldSkipLibrary 只按 os.name/os.arch 过滤（exclude/require 规则），
                // 不判断 classifier 是否为 natives。natives 的真正过滤靠下方文件名检查（-natives-windows）。
                if (ShouldSkipLibrary(lib)) continue;

                var parts = lib.name.Split(':');
                if (parts.Length >= 3)
                {
                    string groupId = parts[0].Replace('.', '/');
                    string artifactId = parts[1];
                    string libVer = parts[2];

                    var libDir = Path.Combine(minecraftDir, "libraries", groupId, artifactId, libVer);
                    if (!Directory.Exists(libDir)) continue;


                    var jarFiles = Directory.GetFiles(libDir, "*.jar")
    .Where(f =>
    {
        var n = Path.GetFileName(f);
        if (!n.Contains("-natives-windows")) return false;
        if (n.Contains("-natives-windows-x86") || n.Contains("-natives-windows-arm64")) return false;
        return true;
    })
    .ToArray();
                    foreach (var jar in jarFiles)
                    {
                        try
                        {
                            using var zip = ZipFile.OpenRead(jar);
                            foreach (var entry in zip.Entries)
                            {
                                if (entry.FullName.EndsWith(".dll") || entry.FullName.EndsWith(".so"))
                                {
                                    var fileName = Path.GetFileName(entry.FullName);
                                    if (string.IsNullOrEmpty(fileName)) continue;
                                    if (entry.FullName.Contains("META-INF")) continue;

                                    var targetPath = Path.Combine(nativesDir, fileName);
                                    entry.ExtractToFile(targetPath, true);
                                }
                            }
                        }
                        catch { /* 忽略损坏的压缩包 */ }
                    }
                }


            }
        }

        /// <summary>
        /// 判断 library 是否应该跳过（基于 rules，外加已下线库的黑名单）
        /// </summary>
        internal bool ShouldSkipLibrary(LibraryInfo lib)
        {
            // ------------------------------------------------------------
            // 1.8.9 的 Twitch 库已被官方删除：这两个库只有 natives、没有 artifact，
            // 拼出来的主 jar 地址（libraries.minecraft.net/.../twitch-platform-6.5.jar）必然 404。
            // 1.8.9 游戏主体不依赖它们，所以下载 / classpath / natives 解压三处统一在这里跳过。
            // 注意：不要连带跳过 tv.twitch:twitch:6.5（那个 jar 仍然存在且可下载）。
            // ------------------------------------------------------------
            if (!string.IsNullOrEmpty(lib.name) &&
                (lib.name.Contains("twitch-external-platform") || lib.name.Contains("twitch-platform")))
            {
                return true;
            }

            if (lib.rules == null || lib.rules.Count == 0)
                return false;

            // 如果有任何 exclude 规则匹配当前系统，跳过
            foreach (var rule in lib.rules)
            {
                if (rule.action == "exclude" && MatchesRule(rule))
                    return true;
            }

            // 如果有 require 规则，必须全部匹配，否则跳过
            foreach (var rule in lib.rules)
            {
                if (rule.action == "require" && !MatchesRule(rule))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 判断规则是否匹配当前系统
        /// </summary>
        private bool MatchesRule(LibraryRuleInfo rule)
        {
            if (rule.os != null)
            {
                // 1. 系统判断
                if (!string.IsNullOrEmpty(rule.os.name) && rule.os.name != "windows")
                    return false;

                // 2. 架构判断（防止 64 位系统错误拉取 32 位的库）
                if (!string.IsNullOrEmpty(rule.os.arch))
                {
                    // 如果 JSON 里要求 x86（32位），但系统是 64位，跳过这个库
                    if (rule.os.arch == "x86" && Environment.Is64BitOperatingSystem)
                        return false;

                    // 如果是 ARM64 需求的库，但当前不是 ARM64 架构，跳过
                    string processArch = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "";
                    if (rule.os.arch == "arm64" && processArch != "ARM64")
                        return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 根据 library name 推导本地路径
        /// name 格式：groupId:artifactId:version[:classifier]
        /// </summary>
        public string GetLibraryLocalPath(string name, string minecraftDir)
        {
            var parts = name.Split(':');
            if (parts.Length < 3)
                return string.Empty;

            var groupId = parts[0].Replace('.', '/');
            var artifactId = parts[1];
            var version = parts[2];
            var classifier = parts.Length > 3 ? parts[3] : "";

            // 【核心修复】老版本的 lwjgl-platform / jinput-platform 实际下载为 -natives-windows.jar
            if (classifier.Length == 0)
            {
                if (artifactId == "lwjgl-platform" || artifactId == "jinput-platform")
                {
                    classifier = "natives-windows";
                }
            }

            var fileName = classifier.Length > 0
                ? $"{artifactId}-{version}-{classifier}.jar"
                : $"{artifactId}-{version}.jar";

            return Path.Combine(minecraftDir, "libraries", groupId, artifactId, version, fileName);
        }
    }
}
