using System;
using System.Windows.Forms;
using Company.EplAddin.ProjectBackup;
using Company.EplanProjectConverter.Core;
using Eplan.EplApi.ApplicationFramework;

namespace Company.EplAddin.ProjectConverter
{
    public sealed class ProjectConverterAddIn : IEplAddIn
    {
        public bool OnRegister(ref bool loadOnStart)
        {
            loadOnStart = false;
            try
            {
                string host = ConversionService.HostVersion;
                loadOnStart = ConversionCoordinator.Family(host) != null;
                ConverterLog.Info("addin.lifecycle", "phase=OnRegister; host=" + host + "; loadOnStart=" + loadOnStart);
                return loadOnStart;
            }
            catch (Exception error)
            {
                ConverterLog.Info("addin.register.failed", error.Message);
                return false;
            }
        }

        public bool OnInit()
        {
            ConverterLog.Info("addin.lifecycle", "phase=OnInit");
            return true;
        }

        public bool OnInitGui()
        {
            try
            {
                ConverterRibbon.Start();
                return true;
            }
            catch (Exception error)
            {
                ConverterLog.Info("command.start.failed", error.Message);
                return false;
            }
        }

        public bool OnExit()
        {
            return Shutdown(false);
        }

        public bool OnUnregister()
        {
            return Shutdown(true);
        }

        private static bool Shutdown(bool unregister)
        {
            try
            {
                ConverterRibbon.Stop();
                ConverterWindowManager.Close();
                if (unregister)
                {
                    ConverterRibbon.Remove();
                }
                return true;
            }
            catch (Exception error)
            {
                ConverterLog.Info("addin.shutdown.failed", error.Message);
                return false;
            }
        }
    }

    public sealed class OpenProjectConverterAction : IEplAction, IEplActionEnable
    {
        public const string ActionName = "CompanyProjectConverterOpen";

        public bool OnRegister(ref string name, ref int ordinal)
        {
            name = ActionName;
            ordinal = 50;
            ConverterLog.Info("action.lifecycle", "phase=OnRegister; registeredName=" + name);
            return true;
        }

        public bool Execute(ActionCallingContext context)
        {
            try
            {
                ConverterWindowManager.Show();
                return true;
            }
            catch (Exception error)
            {
                ConverterLog.Info("action.execute.failed", error.Message);
                MessageBox.Show("Не удалось открыть окно.\r\n\r\n" + error.Message, ConverterForm.Title,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        public bool Enabled(string actionName, ActionCallingContext context)
        {
            return true;
        }

        public void GetActionProperties(ref ActionProperties actionProperties)
        {
            actionProperties = new ActionProperties();
        }
    }

    internal static class ConverterWindowManager
    {
        private static ConverterForm _form;

        public static void Show()
        {
            if (_form == null || _form.IsDisposed)
            {
                var owner = EplanMainWindow.Owner;
                _form = new ConverterForm(owner == null ? IntPtr.Zero : owner.Handle, ConverterLog.DataDirectory);
                _form.FormClosed += delegate { _form = null; };
                if (owner == null)
                {
                    _form.Show();
                }
                else
                {
                    _form.Show(owner);
                }
            }
            else if (_form.WindowState == FormWindowState.Minimized)
            {
                _form.WindowState = FormWindowState.Normal;
            }
            _form.BringToFront();
            _form.Activate();
        }

        public static void Close()
        {
            var form = _form;
            _form = null;
            if (form != null && !form.IsDisposed)
            {
                form.Shutdown();
            }
        }
    }
}
