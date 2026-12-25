using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WpfJavaLauncher
{
    /// <summary>
    /// 亚克力模糊辅助类：优先使用 Win11 原生 DWM API，失败则回退到旧版 SetWindowCompositionAttribute。
    /// 不依赖 AllowsTransparency，不会导致窗口渲染失败。
    /// </summary>
    public static class AcrylicHelper
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        public static void EnableAcrylic(Window window, uint tintColor = 0xCCFFFFFF)
        {
            try
            {
                var windowHelper = new WindowInteropHelper(window);
                IntPtr hwnd = windowHelper.Handle;

                // Win11 原生 DWM 亚克力 (DWMSBT_TRANSIENTWINDOW = 3)
                int dwmSbtTransientWindow = 3; // 亚克力
                int result = DwmSetWindowAttribute(hwnd, 38, ref dwmSbtTransientWindow, sizeof(int));

                if (result != 0)
                {
                    // DWM 调用失败（比如 Win10），回退到旧的 SetWindowCompositionAttribute API
                    var accent = new AccentPolicy
                    {
                        AccentState = 4, // ACCENT_ENABLE_ACRYLICBLURBEHIND
                        GradientColor = (int)tintColor
                    };

                    var accentSize = Marshal.SizeOf(accent);
                    var accentPtr = Marshal.AllocHGlobal(accentSize);
                    Marshal.StructureToPtr(accent, accentPtr, false);

                    var data = new WindowCompositionAttributeData
                    {
                        Attribute = 19,
                        SizeOfData = accentSize,
                        Data = accentPtr
                    };

                    SetWindowCompositionAttribute(hwnd, ref data);
                    Marshal.FreeHGlobal(accentPtr);
                }
            }
            catch
            {
                // 亚克力失败不影响主功能，窗口照常显示
            }
        }
    }
}
