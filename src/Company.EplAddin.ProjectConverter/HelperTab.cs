using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Company.EplAddin.ProjectConverter
{
    internal sealed class HelperTab : TabPage
    {
        private readonly TextBox _folder = new TextBox { Width = 520 };
        private readonly Button _browse = new Button { Text = "Обзор…", AutoSize = true };
        private readonly Button _toggle = new Button { Text = "Запустить", AutoSize = true };
        private readonly Label _status = new Label { Text = "Помощник остановлен.", AutoSize = true };
        private CancellationTokenSource _stop;

        internal HelperTab() : base("Помощник 2026")
        {
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
                Padding = new Padding(10), WrapContents = false, AutoScroll = true
            };
            panel.Controls.Add(new Label
            {
                AutoSize = true, Text = "Укажите отдельную папку с доступом только для доверенных пользователей.\r\n" +
                    "Помощник обработает все заявки из этой папки в отдельных сеансах EPLAN 2026.\r\n" +
                    "Оставьте окно открытым. Для каждого запуска может потребоваться выбор лицензии."
            });
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            row.Controls.Add(_folder);
            row.Controls.Add(_browse);
            panel.Controls.Add(row);
            panel.Controls.Add(_toggle);
            panel.Controls.Add(_status);
            Controls.Add(panel);
            _browse.Click += delegate { Browse(this, _folder); };
            _toggle.Click += delegate { Toggle(); };
        }

        internal static void Browse(Control owner, TextBox box)
        {
            using (var dialog = new FolderBrowserDialog { Description = "Общая папка помощника EPLAN 2026" })
                if (dialog.ShowDialog(owner) == DialogResult.OK) box.Text = dialog.SelectedPath;
        }

        internal void Stop()
        {
            if (_stop == null) return;
            _toggle.Enabled = false;
            _status.Text = "Остановка после текущего задания…";
            _stop.Cancel();
        }

        private void Post(Action action)
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke(new Action(delegate { if (!IsDisposed) action(); })); }
            catch (InvalidOperationException) { }
        }

        private void Toggle()
        {
            if (_stop != null) { Stop(); return; }
            string folder = _folder.Text.Trim();
            if (!Directory.Exists(folder))
            {
                _status.Text = "Укажите доступную папку обмена.";
                return;
            }
            string exe = EplanProcessLauncher.Installations()["2026"];
            _folder.Enabled = _browse.Enabled = false;
            _toggle.Text = "Остановить";
            _status.Text = "Ожидание архивов из EPLAN 2023…";
            var stop = _stop = new CancellationTokenSource();
            Task.Run(delegate
            {
                string final = "Помощник остановлен.";
                try
                {
                    DirectHelper.Serve(folder, exe, stop.Token, message => Post(() => _status.Text = message));
                }
                catch (Exception error) { final += " " + error.Message; }
                Post(delegate
                {
                    _stop = null;
                    stop.Dispose();
                    _status.Text = final;
                    _toggle.Text = "Запустить";
                    _toggle.Enabled = _folder.Enabled = _browse.Enabled = true;
                });
            });
        }
    }
}
