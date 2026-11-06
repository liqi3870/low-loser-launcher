using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WpfJavaLauncher
{
    /// <summary>
    /// 亚克力模糊辅助类：调用 Windows 底层 SetWindowCompositionAttribute API 实现窗口亚克力效果。
    /// </summary>
    public static class AcrylicHelper
    {
        [DllImport("user32.dll")]
        internal static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [StructLayout(LayoutKind.Sequential)]
        internal struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        /// <summary>
        /// 为窗口启用亚克力模糊效果。
        /// </summary>
        /// <param name="window">要启用亚克力的窗口</param>
        /// <param name="tintColor">叠加色调（00BBGGRR 格式的 ARGB），如 0x99000000 为偏黑半透明</param>
        public static void EnableAcrylic(Window window, uint tintColor = 0x99000000)
        {
            try
            {
                var windowHelper = new WindowInteropHelper(window);

                var accent = new AccentPolicy
                {
                    AccentState = 4, // ACCENT_ENABLE_ACRYLICBLURBEHIND（亚克力模糊）
                    GradientColor = (int)tintColor // 00BBGGRR（ARGB）
                };

                var accentSize = Marshal.SizeOf(accent);
                var accentPtr = Marshal.AllocHGlobal(accentSize);
                Marshal.StructureToPtr(accent, accentPtr, false);

                var data = new WindowCompositionAttributeData
                {
                    Attribute = 19, // WCA_ACCENT_POLICY
                    SizeOfData = accentSize,
                    Data = accentPtr
                };

                SetWindowCompositionAttribute(windowHelper.Handle, ref data);
                Marshal.FreeHGlobal(accentPtr);
            }
            catch
            {
                // 亚克力 API 调用失败（系统不支持/权限不足等），静默忽略，不影响窗口正常显示
            }
        }
    }
}
