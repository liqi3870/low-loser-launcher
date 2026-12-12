using System;
using System.Threading.Tasks;
using CmlLib.Core.Auth;
using CmlLib.Core.Auth.Microsoft;
using XboxAuthNet.Game.Msal;

namespace WpfJavaLauncher.Services
{
    public class AuthService
    {
        // 不再写死 ID

        public async Task<MSession?> LoginAsync(string clientId)
        {
            if (string.IsNullOrWhiteSpace(clientId)) return null;

            try
            {
                var app = await MsalClientHelper.BuildApplicationWithCache(clientId);
                var loginHandler = JELoginHandlerBuilder.BuildDefault();
                var authenticator = loginHandler.CreateAuthenticatorWithNewAccount(default);

                // 用一个标记来记录弹窗是否被用户关闭
                bool popupClosed = false;

                authenticator.AddMsalOAuth(app, msal => msal.DeviceCode(deviceCode =>
                {
                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        try { System.Windows.Clipboard.SetText(deviceCode.UserCode); } catch { }
                        try
                        {
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                            {
                                FileName = deviceCode.VerificationUrl,
                                UseShellExecute = true
                            });
                        }
                        catch { }

                        // 弹出提示
                        MacMessageBox.Show(
                            $"浏览器已自动打开，请按照以下信息登录：\n\n" +
                            $"1. 在打开的网页中，粘贴你的设备代码\n" +
                            $"2. 代码已经自动复制好了，直接 Ctrl+V 即可\n" +
                            $"3. 登录你的微软账号\n\n" +
                            $"（关闭此弹窗将直接取消登录）", 
                            "微软正版登录");

                        // 弹窗关闭了，把标记设为 true
                        popupClosed = true;
                    });
                    
                    return Task.CompletedTask;
                }));

                authenticator.AddXboxAuthForJE(xbox => xbox.Basic());
                authenticator.AddJEAuthenticator();

                // 启动底层登录
                var loginTask = authenticator.ExecuteForLauncherAsync();

                // 这里开启一个检测循环，如果弹窗关闭了，我们直接让 loginTask 抛出取消异常
                while (!loginTask.IsCompleted)
                {
                    if (popupClosed)
                    {
                        // 如果弹窗关闭了，但登录还没完成，我们就主动停止
                        // 这里不能直接 cancel，所以抛出一个异常来打断 await
                        throw new OperationCanceledException("用户关闭了设备码弹窗，已取消登录。");
                    }
                    await Task.Delay(500); // 每 0.5 秒检测一次
                }

                return await loginTask;
            }
            catch (OperationCanceledException)
            {
                Console.WriteLine("[Auth] 用户手动关闭了弹窗，取消登录。");
                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Auth] 登录失败: {ex.Message}");
                return null;
            }
        }
    }
}