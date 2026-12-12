using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Company.EplAddin.ProjectAuditor
{
    internal sealed class KeyboardShortcutGuard : IMessageFilter, IDisposable
    {
        private const int WhGetMessage = 3;
        private const int PmRemove = 1;
        private const int WmKeyDown = 0x0100;
        private const int WmSysKeyDown = 0x0104;

        private readonly Form _form;
        private readonly IntPtr _eplanWindow;
        private readonly HookProcedure _hookProcedure;
        private IntPtr _hookHandle;
        private bool _fallbackFilterInstalled;
        private bool _ownerDisabledByGuard;
        private bool _reenablePending;

        public KeyboardShortcutGuard(Form form, IntPtr eplanWindow)
        {
            if (form == null)
            {
                throw new ArgumentNullException("form");
            }

            _form = form;
            _eplanWindow = eplanWindow;

            if (_eplanWindow != IntPtr.Zero)
            {
                _hookProcedure = HookCallback;
                _hookHandle = SetWindowsHookEx(WhGetMessage, _hookProcedure, IntPtr.Zero, GetCurrentThreadId());
                if (_hookHandle == IntPtr.Zero)
                {
                    Application.AddMessageFilter(this);
                    _fallbackFilterInstalled = true;
                }
            }
        }

        public bool PreFilterMessage(ref Message message)
        {
            if ((message.Msg != WmKeyDown && message.Msg != WmSysKeyDown) ||
                _eplanWindow == IntPtr.Zero ||
                _form.IsDisposed ||
                !_form.ContainsFocus ||
                !IsTextEntryControl(Control.FromHandle(message.HWnd)))
            {
                return false;
            }

            ProtectEplanAccelerators();

            // The message must still reach the focused TextBox/editing control.
            return false;
        }

        public void Dispose()
        {
            if (_hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }

            if (_fallbackFilterInstalled)
            {
                Application.RemoveMessageFilter(this);
                _fallbackFilterInstalled = false;
            }

            ReenableOwner();
        }

        private IntPtr HookCallback(int code, IntPtr parameter, IntPtr messagePointer)
        {
            try
            {
                if (code >= 0 && parameter == new IntPtr(PmRemove) && messagePointer != IntPtr.Zero)
                {
                    var message = (NativeMessage)Marshal.PtrToStructure(messagePointer, typeof(NativeMessage));
                    if ((message.Message == WmKeyDown || message.Message == WmSysKeyDown) &&
                        !_form.IsDisposed &&
                        _form.ContainsFocus &&
                        IsTextEntryControl(Control.FromHandle(message.Window)))
                    {
                        ProtectEplanAccelerators();
                    }
                }
            }
            catch
            {
                ReenableOwner();
            }

            return CallNextHookEx(_hookHandle, code, parameter, messagePointer);
        }

        private void ProtectEplanAccelerators()
        {
            try
            {
                if (!_ownerDisabledByGuard && IsWindowEnabled(_eplanWindow))
                {
                    EnableWindow(_eplanWindow, false);
                    _ownerDisabledByGuard = true;
                }

                if (_ownerDisabledByGuard && !_reenablePending)
                {
                    _reenablePending = true;
                    _form.BeginInvoke(new MethodInvoker(ReenableOwner));
                }
            }
            catch
            {
                ReenableOwner();
            }
        }

        private bool IsTextEntryControl(Control control)
        {
            if (control == null || (control != _form && !_form.Contains(control)))
            {
                return false;
            }

            return control is TextBoxBase || control is DataGridViewTextBoxEditingControl;
        }

        private void ReenableOwner()
        {
            _reenablePending = false;
            if (!_ownerDisabledByGuard)
            {
                return;
            }

            try
            {
                EnableWindow(_eplanWindow, true);
            }
            finally
            {
                _ownerDisabledByGuard = false;
            }
        }

        private delegate IntPtr HookProcedure(int code, IntPtr parameter, IntPtr messagePointer);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeMessage
        {
            public IntPtr Window;
            public int Message;
            public IntPtr WParam;
            public IntPtr LParam;
            public uint Time;
            public NativePoint Point;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(
            int hookId,
            HookProcedure hookProcedure,
            IntPtr module,
            uint threadId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(
            IntPtr hook,
            int code,
            IntPtr parameter,
            IntPtr messagePointer);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnableWindow(IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool enable);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowEnabled(IntPtr window);
    }
}
