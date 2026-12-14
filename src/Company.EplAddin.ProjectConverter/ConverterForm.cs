using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Company.EplAddin.ProjectAuditor;
using Company.EplanProjectBackup.Core;
using Company.EplanProjectConverter.Core;

namespace Company.EplAddin.ProjectConverter
{
    internal sealed class ConverterForm : Form
    {
        public const string Title = "Конвертация проекта EPLAN";
        private readonly KeyboardShortcutGuard _guard;
        private readonly ConverterHistory _history;
        private readonly AtomicJsonFile _settings;
        private string[] _versions;
        private readonly Timer _timer = new Timer { Interval = 500 };
        private readonly Stopwatch _elapsed = new Stopwatch();
        private readonly TableLayoutPanel _inputs = new TableLayoutPanel
        {
            ColumnCount = 3, Dock = DockStyle.Top, AutoSize = true
        };
        private readonly TextBox _source = new TextBox { ReadOnly = true, Dock = DockStyle.Fill };
        private readonly Button _current = new Button { Text = "Текущий проект", AutoSize = true };
        private readonly Button _archive = new Button { Text = "Архив .zw1…", AutoSize = true };
        private readonly TextBox _destination = new TextBox { Dock = DockStyle.Fill };
        private readonly TextBox _version = new TextBox { ReadOnly = true, Width = 100 };
        private readonly ComboBox _target = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
        private readonly Label _mode = new Label { AutoSize = true, Padding = new Padding(3, 4, 0, 3) };
        private readonly Label _status = new Label { Dock = DockStyle.Bottom, Height = 26, AutoEllipsis = true };
        private readonly Button _start = new Button { AutoSize = true };
        private readonly Button _prepare = new Button { Text = "Подготовить для передачи", AutoSize = true, Visible = false };
        private readonly Label _details = new Label { AutoSize = true, Margin = new Padding(8, 7, 0, 0) };
        private readonly CheckBox _offline = new CheckBox { Text = "Автономно в EPLAN 2023 (экспериментально)", AutoSize = true, Checked = true };
        private readonly CheckBox _workInDestination = new CheckBox { Text = "Временные файлы в папке результата", AutoSize = true };
        private readonly CheckBox _useHelper = new CheckBox { Text = "Помощник 2026 в общей папке", AutoSize = true };
        private readonly TextBox _helperFolder = new TextBox { Dock = DockStyle.Fill };
        private readonly Button _browseHelper = new Button { Text = "Обзор…", AutoSize = true };
        private HelperTab _helper;
        private string _descriptor;
        private bool _portable;
        private readonly Button _cancel = new Button { Text = "Отменить", AutoSize = true, Enabled = false };
        private readonly Button _folder = new Button { Text = "Открыть папку", AutoSize = true, Enabled = false };
        private readonly Button _report = new Button { Text = "Отчёт сравнения", AutoSize = true, Enabled = false };
        private readonly TextBox _output = new TextBox
        {
            Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
            BackColor = SystemColors.Window
        };
        private bool _currentProject;
        private bool _busy;
        private string _stage;
        private ConversionResult _result;
        private DateTime? _settingsStamp;
        private bool _canSave;
        private string _preferredTarget;

        public ConverterForm(IntPtr eplanWindow, string directory)
        {
            Text = Title;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(980, 550);
            MinimumSize = new Size(810, 450);
            ShowInTaskbar = false;

            _settings = new AtomicJsonFile(Path.Combine(directory, "settings.json"), true);
            _history = new ConverterHistory(directory);
            BuildLayout();
            LoadSettings();
            _versions = new[] { ConversionService.HostVersion };
            _offline.CheckedChanged += delegate { UpdateTargets(); };
            _workInDestination.CheckedChanged += delegate { UpdateControls(); };
            _useHelper.CheckedChanged += delegate { UpdateControls(); };
            _helperFolder.TextChanged += delegate { UpdateControls(); };
            _browseHelper.Click += delegate { HelperTab.Browse(this, _helperFolder); };
            _target.SelectedIndexChanged += delegate { UpdateControls(); };
            _current.Click += delegate { ChooseCurrent(); };
            _archive.Click += delegate { ChooseArchive(); };
            _destination.TextChanged += delegate { _workInDestination.Checked = false; UpdateControls(); };
            _start.Click += delegate { StartConversion(false); };
            _prepare.Click += delegate { StartConversion(true); };
            _cancel.Click += delegate { RequestCancel(); };
            _folder.Click += delegate { ConverterHistory.OpenFileLocation(this, _result.ArchivePath, null); };
            _report.Click += delegate { ConverterHistory.OpenFileLocation(this, _result.ArchivePath, _result.ReportPath); };
            _timer.Tick += delegate { ShowStatus(); };
            _status.Text = "Текущая версия EPLAN — " + ConversionService.HostVersion;
            UpdateTargets();
            _guard = new KeyboardShortcutGuard(this, eplanWindow);
        }

        private void BuildLayout()
        {
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var page = new TabPage("Конвертация") { Padding = new Padding(8) };
            tabs.TabPages.Add(page);
            tabs.TabPages.Add(_history);
            if (ConversionService.HostVersion == "2026")
            {
                _helper = new HelperTab();
                tabs.TabPages.Add(_helper);
            }
            tabs.SelectedIndexChanged += delegate
            {
                if (tabs.SelectedTab == _history)
                {
                    _history.Reload();
                }
            };
            Controls.Add(tabs);

            _inputs.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _inputs.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _inputs.Controls.Add(Caption("Источник"), 0, 0);
            _inputs.Controls.Add(_source, 1, 0);
            _inputs.Controls.Add(Row(_current, _archive), 2, 0);
            _inputs.Controls.Add(Caption("Версия источника"), 0, 1);
            var versions = Row(_version, Caption("Версия результата"), _target, _details);
            _inputs.Controls.Add(versions, 1, 1);
            _inputs.SetColumnSpan(versions, 2);
            _inputs.Controls.Add(Caption("Папка результата"), 0, 2);
            _inputs.Controls.Add(_destination, 1, 2);
            var browse = new Button { AutoSize = true, Text = "Обзор…" };
            browse.Click += delegate { ChooseDestination(); };
            _inputs.Controls.Add(browse, 2, 2);
            _inputs.Controls.Add(Caption("Состав архива"), 0, 3);
            var data = Caption("Проект, DOC, Images и сохранённые мастер-данные.");
            _inputs.Controls.Add(data, 1, 3);
            _inputs.SetColumnSpan(data, 2);
            _inputs.Controls.Add(_mode, 0, 4);
            _inputs.SetColumnSpan(_mode, 3);
            var offlineOptions = Row(_offline, _workInDestination);
            _inputs.Controls.Add(offlineOptions, 0, 5);
            _inputs.SetColumnSpan(offlineOptions, 3);
            _inputs.Controls.Add(_useHelper, 0, 6);
            _inputs.Controls.Add(_helperFolder, 1, 6);
            _inputs.Controls.Add(_browseHelper, 2, 6);
            var actions = Row(_start, _prepare, _cancel, _folder, _report);
            actions.Dock = DockStyle.Bottom;
            actions.Padding = new Padding(0, 6, 0, 6);
            page.Controls.AddRange(new Control[] { _output, _inputs, _status, actions });
        }

        private static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(3, 7, 7, 6) };
        }

        private static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
            row.Controls.AddRange(controls);
            return row;
        }

        private void ChooseCurrent()
        {
            if (_busy || !_current.Enabled)
            {
                return;
            }
            ResetSource();
            try
            {
                _currentProject = true;
                _source.Text = ConversionService.CurrentProjectPath();
                _version.Text = ConversionService.HostVersion;
            }
            catch (Exception error)
            {
                _output.Text = "Не удалось выбрать проект.\r\n" + error.Message;
            }
            _current.Enabled = _archive.Enabled = true;
            UpdateTargets();
        }

        private void ResetSource()
        {
            _workInDestination.Checked = false;
            _descriptor = null;
            _portable = false;
            _details.Text = string.Empty;
            _source.Clear();
            _version.Clear();
            _current.Enabled = _archive.Enabled = false;
            _folder.Enabled = _report.Enabled = false;
            _output.Clear();
            _status.Text = "Текущая версия EPLAN — " + ConversionService.HostVersion;
            UpdateTargets();
        }

        private void ChooseArchive()
        {
            using (var dialog = new OpenFileDialog
            {
                Filter = "Архив проекта EPLAN (*.zw1)|*.zw1", CheckFileExists = true, RestoreDirectory = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                ReadArchive(dialog.FileName);
            }
        }

        private void ReadArchive(string path)
        {
            ResetSource();
            _currentProject = false;
            _source.Text = path;
            _mode.Text = "Чтение версии архива…";
            // Only archive metadata is read off the UI thread. No EPLAN handles cross this boundary.
            var reader = new BackgroundWorker();
            reader.DoWork += delegate(object sender, DoWorkEventArgs args)
            {
                string xml = ConversionService.ArchiveDescriptor(path);
                ProjectFiles.ProductVersion(xml);
                ProjectFiles.ProjectName(xml);
                args.Result = xml;
            };
            // Some EPLAN hosts do not install a WindowsFormsSynchronizationContext.
            // Marshal back to the window even when BackgroundWorker calls us on a pool thread.
            if (!IsHandleCreated) CreateHandle();
            reader.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs args)
            {
                reader.Dispose();
                if (IsDisposed || Disposing) return;
                try { BeginInvoke(new Action(delegate { ShowArchive(args); })); }
                catch (InvalidOperationException) { if (!IsDisposed && !Disposing) throw; }
            };
            reader.RunWorkerAsync();
        }

        private void ShowArchive(RunWorkerCompletedEventArgs args)
        {
            if (IsDisposed || Disposing) return;
            if (args.Error != null)
            {
                _output.Text = "Не удалось прочитать версию архива.\r\n" + args.Error.Message;
            }
            else
            {
                _descriptor = (string)args.Result;
                _version.Text = ProjectFiles.ArchiveFamily(_descriptor);
                _portable = ProjectFiles.TransferHash(_descriptor) != null;
                _offline.Checked = true;
                _details.Text = "Сборка " + ProjectFiles.ProductVersion(_descriptor) +
                    (_portable ? " · Для передачи" : " · Обычный архив");
                _output.Text = "Проект — " + ProjectFiles.ProjectName(_descriptor) + "\r\n" + _details.Text + "\r\n";
            }
            _current.Enabled = _archive.Enabled = true;
            UpdateTargets();
        }

        private void ChooseDestination()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Папка для архива проекта" })
            {
                if (Directory.Exists(_destination.Text))
                {
                    dialog.SelectedPath = _destination.Text;
                }
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _destination.Text = dialog.SelectedPath;
                }
            }
        }

        private void UpdateTargets()
        {
            _target.Items.Clear();
            if (_version.TextLength > 0)
            {
                bool localArchive = !_portable && !_currentProject && _version.Text == "2026" && _offline.Checked;
                _versions = ConversionService.AvailableVersions(localArchive)
                    .Where(v => v != null && ConversionCoordinator.Family(v) == v)
                    .Distinct().OrderBy(v => v, StringComparer.Ordinal).ToArray();
                _target.Items.AddRange(_versions.Where(v => _portable ?
                    ConversionCoordinator.CanImport(_version.Text, v) :
                    ConversionCoordinator.Supports(_version.Text, v) ||
                    (!_currentProject && _version.Text == "2026" && v == "2023")).ToArray());
            }
            _target.Enabled = _target.Items.Count > 0;
            if (_target.Enabled)
            {
                _target.SelectedItem = (_portable || _version.Text == "2026") && _target.Items.Contains(ConversionService.HostVersion) ? ConversionService.HostVersion : _preferredTarget;
                if (_target.SelectedIndex < 0)
                {
                    _target.SelectedIndex = _target.Items.Count - 1;
                }
            }
            UpdateControls();
        }

        private bool Direct
        {
            get { return !_portable && !_currentProject && _version.Text == "2026" && _target.Text == "2023"; }
        }

        private bool Offline
        {
            get { return Direct && _offline.Checked; }
        }

        private bool Remote
        {
            get { return Direct && !Offline && (!_versions.Contains("2026") || _useHelper.Checked); }
        }

        private void UpdateControls()
        {
            bool canPrepare = !_portable && _version.Text == "2026" && _versions.Contains("2026");
            _prepare.Visible = canPrepare;
            _prepare.Enabled = !_busy && canPrepare && !string.IsNullOrWhiteSpace(_destination.Text);
            _start.Visible = !canPrepare || _target.Items.Count > 0;
            bool local = _versions.Contains("2026");
            _offline.Visible = Direct;
            bool canChooseWorkspace = Offline && ConversionService.HostVersion == "2023";
            _workInDestination.Visible = canChooseWorkspace;
            if (!canChooseWorkspace) _workInDestination.Checked = false;
            _useHelper.Visible = Direct && !Offline;
            _useHelper.Enabled = local;
            if (Direct && !Offline && !local && !_useHelper.Checked) _useHelper.Checked = true;
            _browseHelper.Visible = _helperFolder.Visible = Remote;
            _start.Text = (_portable || Direct) ? "Конвертировать" : "Обновить копию";
            _start.Enabled = !_busy && _source.TextLength > 0 && _version.TextLength > 0 &&
                _target.SelectedIndex >= 0 && (!Remote || !string.IsNullOrWhiteSpace(_helperFolder.Text)) && !string.IsNullOrWhiteSpace(_destination.Text);
            _mode.ForeColor = SystemColors.ControlText;
            if (_source.TextLength == 0)
            {
                _mode.Text = "Выберите открытый проект или архив .zw1.";
            }
            else if (_version.TextLength == 0)
            {
                _mode.Text = _archive.Enabled ? "Версия источника не подтверждена." : "Чтение версии архива…";
            }
            else if (Offline)
            {
                _mode.ForeColor = Color.DarkRed;
                _mode.Text = "Только на этом ПК. При расхождениях архив не выдаётся. Проверьте схемы и 3D.";
                if (_workInDestination.Checked)
                    _mode.Text = "Выберите личную папку на диске NTFS без синхронизации. При ошибке там останется копия проекта.";
                if (ProjectFiles.ProductVersion(_descriptor) != NativePxfWriter.SupportedVersion)
                {
                    _mode.Text = "Автономный режим проверен только для сборки " + NativePxfWriter.SupportedVersion + ".";
                    _start.Enabled = false;
                }
            }
            else if (Direct)
            {
                _mode.ForeColor = Color.DarkRed;
                _mode.Text = Remote
                    ? "Весь архив получит помощник 2026. Укажите доверенную общую папку. При обмене EPJ возможны потери."
                    : "Плагин запустит EPLAN 2026 и 2023 на этом ПК. При обмене EPJ возможны потери данных.";
            }
            else if (canPrepare)
            {
                _mode.Text = "Для компьютера с EPLAN 2023 подготовьте один архив .zw1. Версию выберет получатель.";
            }
            else if (_portable && _target.Items.Count > 0)
            {
                _mode.ForeColor = Color.DarkRed;
                _mode.Text = "Импорт EPJ в более старую версию. Возможны потери данных. Проверьте схемы и 3D после импорта.";
            }
            else if (_portable)
            {
                _mode.Text = "Архив готов к передаче. Откройте его в плагине EPLAN 2023 или 2025.";
            }
            else if (_version.Text == "2026")
            {
                _mode.ForeColor = Color.DarkRed;
                _mode.Text = "Для EPLAN 2023 попросите отправителя нажать «Подготовить для передачи» в плагине EPLAN 2026.";
            }
            else if (_target.Items.Count == 0)
            {
                _mode.ForeColor = Color.DarkRed;
                _mode.Text = "Нет установленной версии EPLAN новее " + _version.Text + ".";
            }
            else
            {
                _mode.Text = "Обновится только рабочая копия. Новый архив .zw1 пройдёт контрольное восстановление.";
            }
        }

        private void StartConversion(bool prepare)
        {
            if (_busy || !(prepare ? _prepare.Enabled : _start.Enabled))
            {
                return;
            }
            var request = new ConversionRequest
            {
                CurrentProject = _currentProject, SourcePath = _source.Text, SourceVersion = _version.Text,
                Offline = !prepare && Offline,
                WorkInDestination = !prepare && Offline && _workInDestination.Checked,
                HelperFolder = !prepare && Remote ? _helperFolder.Text.Trim() : null,
                Descriptor = _descriptor, TransferInput = _portable, PrepareTransfer = prepare,
                TargetVersion = prepare ? _version.Text : _target.Text, Destination = _destination.Text.Trim()
            };
            if (!string.IsNullOrEmpty(request.HelperFolder) && MessageBox.Show(this,
                "Передать весь архив помощнику EPLAN 2026 через папку " + request.HelperFolder + "?\r\n" +
                "Продолжайте только при ограниченном доступе доверенных пользователей.",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _busy = true;
            _inputs.Enabled = _start.Enabled = _prepare.Enabled = _folder.Enabled = _report.Enabled = false;
            _cancel.Enabled = true;
            _elapsed.Restart();
            _timer.Start();
            _stage = "Подготовка";
            ShowStatus();
            _output.Text = request.SourcePath + "\r\nEPLAN " + request.SourceVersion + (prepare ? " · Подготовка для передачи" : " → " + request.TargetVersion) + "\r\n";
            try
            {
                ConversionCoordinator.Validate(request, ConversionService.HostVersion, _versions);
                SaveSettings(request);
                ConversionService.Start(request, Progress, result => Complete(request, result));
            }
            catch (Exception error)
            {
                Complete(request, new ConversionResult { Status = "Ошибка", Message = error.Message });
            }
        }

        private string Duration
        {
            get { return _elapsed.Elapsed.ToString(@"hh\:mm\:ss"); }
        }

        private void ShowStatus()
        {
            _status.Text = _stage + "   ·   " + Duration;
        }

        private void Progress(string stage, string status)
        {
            if (!_busy || IsDisposed)
            {
                return;
            }
            if (_cancel.Enabled)
            {
                _stage = stage + " — " + status;
            }
            _output.AppendText(Duration + "   " + stage + " — " + status + "\r\n");
            ShowStatus();
            Update();
        }

        private void Complete(ConversionRequest request, ConversionResult result)
        {
            if (!_busy || IsDisposed)
            {
                return;
            }
            _timer.Stop();
            _elapsed.Stop();
            _result = result;
            _busy = false;
            _cancel.Enabled = false;
            _inputs.Enabled = true;
            _folder.Enabled = !string.IsNullOrWhiteSpace(result.ArchivePath);
            _report.Enabled = !string.IsNullOrWhiteSpace(result.ReportPath);
            _stage = result.Status;
            ShowStatus();
            UpdateControls();
            _output.AppendText("\r\n" + result.Status + ". " + result.Message + "\r\n");
            if (_folder.Enabled)
            {
                _output.AppendText(result.ArchivePath + "\r\n");
            }
            if (_report.Enabled)
            {
                _output.AppendText(result.ReportPath + "\r\n");
            }
            if (result.Differences != null && result.Differences.Count > 0)
            {
                _output.AppendText("Расхождения и непроверенные данные (" + result.Differences.Count + ")\r\n" +
                    string.Join("\r\n", result.Differences.Take(30)) + "\r\n");
                if (result.Differences.Count > 30)
                {
                    _output.AppendText("Показаны первые 30 строк. Полный список доступен в отчёте сравнения.\r\n");
                }
            }
            try
            {
                _history.Append(request, result, Duration);
            }
            catch (Exception error)
            {
                _output.AppendText("Не удалось сохранить историю. " + error.Message + "\r\n");
                ConverterLog.Info("history.save.failed", error.Message);
            }
        }

        private void RequestCancel()
        {
            if (!_busy || !_cancel.Enabled)
            {
                return;
            }
            _cancel.Enabled = false;
            _stage = "Запрошена отмена после завершения текущего этапа";
            ShowStatus();
            try
            {
                ConversionService.Cancel();
            }
            catch (Exception error)
            {
                _cancel.Enabled = true;
                _stage = "Не удалось запросить отмену";
                _output.AppendText(_stage + ". " + error.Message + "\r\n");
                ShowStatus();
            }
        }

        internal sealed class Settings
        {
            public int schemaVersion { get; set; }
            public string destination { get; set; }
            public string targetVersion { get; set; }
        }

        private void LoadSettings()
        {
            try
            {
                string text = _settings.ReadAllText(out _settingsStamp);
                if (text != null)
                {
                    var settings = new JavaScriptSerializer().Deserialize<Settings>(text);
                    if (settings == null || settings.schemaVersion != 1)
                    {
                        throw new InvalidDataException("Неизвестный формат settings.json.");
                    }
                    _destination.Text = settings.destination;
                    _preferredTarget = settings.targetVersion;
                }
                _canSave = true;
            }
            catch (Exception error)
            {
                _output.Text = "Настройки не загружены. " + error.Message;
                ConverterLog.Info("settings.load.failed", error.Message);
            }
        }

        private void SaveSettings(ConversionRequest request)
        {
            if (!request.PrepareTransfer) _preferredTarget = request.TargetVersion;
            if (!_canSave)
            {
                _output.AppendText("Файл настроек не прочитан и оставлен без изменений.\r\n");
                return;
            }
            try
            {
                var settings = new Settings
                {
                    schemaVersion = 1, destination = request.Destination, targetVersion = _preferredTarget
                };
                DateTime stamp;
                if (_settings.Write(new JavaScriptSerializer().Serialize(settings), _settingsStamp, out stamp) == SaveOutcome.Conflict)
                {
                    _output.AppendText("Настройки изменены в другом окне. Для обновления откройте окно заново.\r\n");
                    return;
                }
                _settingsStamp = stamp;
            }
            catch (Exception error)
            {
                _output.AppendText("Не удалось сохранить настройки. " + error.Message + "\r\n");
                ConverterLog.Info("settings.save.failed", error.Message);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busy && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                _output.AppendText("Дождитесь завершения или нажмите «Отменить».\r\n");
            }
            base.OnFormClosing(e);
        }

        public void Shutdown()
        {
            RequestCancel();
            Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_helper != null) _helper.Stop();
                _timer.Dispose();
                if (_guard != null)
                {
                    _guard.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}
