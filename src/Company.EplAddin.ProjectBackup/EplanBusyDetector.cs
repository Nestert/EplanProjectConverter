using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Company.EplAddin.ProjectBackup
{
    internal static class EplanMainWindow
    {
        public static IntPtr Handle
        {
            get
            {
                try
                {
                    using (var process = Process.GetCurrentProcess())
                    {
                        return process.MainWindowHandle;
                    }
                }
                catch
                {
                    return IntPtr.Zero;
                }
            }
        }

        public static IWin32Window Owner
        {
            get
            {
                var handle = Handle;
                return handle == IntPtr.Zero ? null : new WindowOwner(handle);
            }
        }

        private sealed class WindowOwner : IWin32Window
        {
            private readonly IntPtr _handle;

            public WindowOwner(IntPtr handle)
            {
                _handle = handle;
            }

            public IntPtr Handle
            {
                get { return _handle; }
            }
        }
    }

    // BK-37, spike S5: a modal dialog or a running EPLAN operation with progress disables the main window.
    internal static class EplanBusyDetector
    {
        public static bool IsBusy()
        {
            var main = EplanMainWindow.Handle;
            return main != IntPtr.Zero && !IsWindowEnabled(main);
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowEnabled(IntPtr hWnd);
    }
}
