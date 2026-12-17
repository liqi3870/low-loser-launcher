# Low Loser Launcher

一个基于 WPF 开发的高功能 Minecraft 启动器，支持版本管理、Mod Loader 安装、联机游戏、资源下载等丰富功能。

## 功能特性

### 🎮 游戏启动
- 支持 Minecraft 官方版本及 Forge、Fabric、Quilt、NeoForge 等多种 Mod Loader
- 智能内存分配建议
- 微软账户正版登录
- 自定义 JVM 参数
- 多语言支持

### 📦 版本管理
- 在线版本列表浏览与下载
- 本地版本管理（重命名、删除）
- 版本隔离（每个版本独立的配置文件和 Mod 目录）

### 🔧 Java 管理
- 自动扫描系统中已安装的 Java
- 一键下载 Java 8 / 21 / 25
- 根据 Minecraft 版本智能推荐合适的 Java 版本

### 🌐 联机功能
- 内置 EasyTier 虚拟网络支持
- P2P 联机游戏（创建/加入房间）
- 邀请码分享机制

### 📥 资源中心
- 集成 CurseForge / Modrinth 模组搜索
- 支持按游戏版本、Loader 类型筛选
- Mod 一键下载

### 🎨 界面定制
- 亚克力（Acrylic）毛玻璃效果
- 动态 GIF 背景支持
- 按钮发光特效
- 自定义主题颜色
- 启动画面定制
- 背景音乐播放

### 📊 统计与设置
- 游玩时长统计
- 每日签到系统
- 下载源切换（官方 / BMCLAPI）
- 启动器自动更新

## 技术栈

- **框架**: WPF (.NET)
- **语言**: C#
- **主要依赖**:
  - HttpClient（网络请求）
  - System.Text.Json（JSON 解析）
  - P/Invoke（Windows API 调用）

## 项目结构

```
├── Services/               # 核心服务层
│   ├── DownloadService.cs    # 下载服务（多线程、断点续传）
│   ├── LaunchService.cs      # 启动服务（参数构建、Native 提取）
│   ├── JavaScanner.cs        # Java 扫描与下载
│   ├── ModLoaderInstaller.cs # Mod Loader 安装
│   ├── TunnelService.cs      # EasyTier 联机服务
│   ├── AuthService.cs        # 微软登录认证
│   ├── UpdateService.cs      # 启动器更新
│   └── ...
├── ViewModels/            # MVVM 视图模型
├── Views/                 # XAML 视图
├── Models/                # 数据模型
├── Themes/                # 主题资源
└── LauncherContext.cs     # 启动器上下文（依赖注入容器）
```

## 使用说明

1. 下载并运行启动器
2. 首次使用需下载 Minecraft 核心文件
3. 可在"版本管理"中安装需要的 Mod Loader
4. 在"资源中心"搜索并下载 Mod
5. 通过"工具"页面进行联机游戏

## 相关链接

- B站主页：https://space.bilibili.com/3546940457356175

---

*此项目为北京市经开区（亦庄）学生与 AI 共同制作*