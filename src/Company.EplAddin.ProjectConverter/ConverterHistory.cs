using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Company.EplanProjectBackup.Core;
using Company.EplanProjectConverter.Core;

namespace Company.EplAddin.ProjectConverter
{
    internal sealed class ConverterHistory : TabPage
    {
        private readonly string _directory;
        private readonly AtomicJsonFile _file;
        private readonly TextBox _filter = new TextBox { Width = 210 };
        private readonly CheckBox _errors = new CheckBox { AutoSize = true, Text = "Без успешных" };
        private readonly Button _export = new Button { AutoSize = true, Text = "Экспорт CSV…" };
        private readonly Button _folder = new Button { AutoSize = true, Text = "Открыть папку" };
        private readonly Button _report = new Button { AutoSize = true, Text = "Отчёт сравнения" };
        private readonly Label _notice = new Label { Dock = DockStyle.Bottom, AutoEllipsis = true };
        private readonly TextBox _details = new TextBox
        {
            Dock = DockStyle.Bottom, Height = 100, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical
        };
        private readonly DataGridView _grid = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect
        };
        private List<Entry> _entries = new List<Entry>();

        internal sealed class Entry
        {
            public string Time { get; set; }
            public string Source { get; set; }
            public string FromVersion { get; set; }
            public string ToVersion { get; set; }
            public string Duration { get; set; }
            public string Status { get; set; }
            public bool Success { get; set; }
            public string Message { get; set; }
            public string Archive { get; set; }
            public string Report { get; set; }
            public string Differences { get; set; }

            public string[] Columns()
            {
                return new[] { Time, Source, FromVersion, ToVersion, Duration, Status, Message, Archive, Report, Differences };
            }
        }

        public ConverterHistory(string directory)
        {
            _directory = directory;
            _file = new AtomicJsonFile(Path.Combine(directory, "history.json"), false);
            Text = "История";
            var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
            actions.Controls.AddRange(new Control[]
            {
                new Label { AutoSize = true, Text = "Поиск", Margin = new Padding(4, 6, 4, 4) },
                _filter, _errors, _export, _folder, _report
            });
            foreach (var name in new[] { "Время", "Источник", "Из", "В", "Длительность", "Статус", "Сообщение",
                "Файл архива", "Отчёт", "Расхождения" })
            {
                _grid.Columns.Add(name, name);
            }
            int[] widths = { 130, 180, 54, 54, 95, 120, 220, 220, 220, 220 };
            for (int i = 0; i < widths.Length; i++)
            {
                _grid.Columns[i].Width = widths[i];
            }
            Controls.AddRange(new Control[] { _grid, _details, _notice, actions });
            _filter.TextChanged += delegate { Fill(); };
            _errors.CheckedChanged += delegate { Fill(); };
            _grid.SelectionChanged += delegate { ShowEntry(); };
            _export.Click += delegate { Export(); };
            _folder.Click += delegate { OpenFileLocation(this, SelectedEntry.Archive, null); };
            _report.Click += delegate { OpenFileLocation(this, SelectedEntry.Archive, SelectedEntry.Report); };
            Reload();
        }

        private Entry SelectedEntry
        {
            get { return _grid.CurrentRow == null ? null : _grid.CurrentRow.Tag as Entry; }
        }

        private List<Entry> ReadEntries()
        {
            DateTime? ignored;
            var text = _file.ReadAllText(out ignored);
            if (text == null)
            {
                return new List<Entry>();
            }
            var entries = new JavaScriptSerializer { MaxJsonLength = 16777216 }.Deserialize<List<Entry>>(text);
            if (entries == null || entries.Any(item => item == null || string.IsNullOrEmpty(item.Time)))
            {
                throw new InvalidDataException("Неизвестная структура history.json.");
            }
            return entries;
        }

        public void Reload()
        {
            try
            {
                _entries = ReadEntries();
                _notice.Text = string.Empty;
                Fill();
            }
            catch (Exception error)
            {
                _notice.Text = "Не удалось прочитать историю. " + error.Message;
                ConverterLog.Info("history.load.failed", error.Message);
            }
        }

        public void Append(ConversionRequest request, ConversionResult result, string duration)
        {
            var item = new Entry
            {
                Time = SystemClock.Kernel().LocalNow.ToString("dd.MM.yyyy HH:mm:ss"),
                Source = request.SourcePath, FromVersion = request.SourceVersion, ToVersion = request.TargetVersion,
                Success = result.Success, Duration = duration, Status = result.Status, Message = result.Message,
                Archive = result.ArchivePath, Report = result.ReportPath,
                Differences = string.Join("\r\n", (result.Differences ?? new List<string>()).Take(30))
            };
            // Multiple EPLAN versions can finish at once. Serialize the entire read-modify-write.
            Directory.CreateDirectory(_directory);
            using (File.Open(Path.Combine(_directory, "history.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                var entries = ReadEntries();
                entries.Insert(0, item);
                _entries = entries.Take(500).ToList();
                _file.Write(new JavaScriptSerializer { MaxJsonLength = 16777216 }.Serialize(_entries));
            }
            Fill();
        }

        private void Fill()
        {
            string term = _filter.Text.Trim();
            _grid.Rows.Clear();
            foreach (var item in _entries)
            {
                if (_errors.Checked && item.Success)
                {
                    continue;
                }
                var values = item.Columns();
                if (term.Length == 0 || values.Any(value => value != null &&
                    value.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0))
                {
                    _grid.Rows[_grid.Rows.Add(values)].Tag = item;
                }
            }
            ShowEntry();
            _export.Enabled = _grid.Rows.Count > 0;
        }

        private void ShowEntry()
        {
            var entry = SelectedEntry;
            _folder.Enabled = entry != null && !string.IsNullOrEmpty(entry.Archive);
            _report.Enabled = entry != null && !string.IsNullOrEmpty(entry.Report);
            _details.Text = entry == null ? string.Empty :
                string.Join("\r\n", new[] { entry.Source, entry.Message, entry.Archive, entry.Report, entry.Differences }
                    .Where(value => !string.IsNullOrWhiteSpace(value)));
        }

        public static void OpenFileLocation(IWin32Window owner, string archive, string report)
        {
            try
            {
                var directory = string.IsNullOrEmpty(archive) ? null : Path.GetDirectoryName(Path.GetFullPath(archive));
                if (report != null)
                {
                    var full = Path.GetFullPath(report);
                    var reports = Path.Combine(ConverterLog.DataDirectory, "reports");
                    var parent = Path.GetDirectoryName(full);
                    if ((!string.Equals(parent, directory, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(parent, reports, StringComparison.OrdinalIgnoreCase)) ||
                        !string.Equals(Path.GetExtension(full), ".html", StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                    {
                        throw new FileNotFoundException("HTML-отчёт недоступен.");
                    }
                    Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
                }
                else
                {
                    if (!Directory.Exists(directory))
                    {
                        throw new DirectoryNotFoundException("Папка архива недоступна.");
                    }
                    Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
                }
            }
            catch (Exception error)
            {
                MessageBox.Show(owner, error.Message, ConverterForm.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void Export()
        {
            using (var save = new SaveFileDialog
            {
                Filter = "Файлы CSV (*.csv)|*.csv", FileName = "Конвертация проектов.csv", RestoreDirectory = true
            })
            {
                if (save.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                try
                {
                    WriteCsv(save.FileName);
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void WriteCsv(string file)
        {
            using (var writer = new StreamWriter(file, false, new UTF8Encoding(true)))
            {
                writer.NewLine = "\r\n";
                writer.WriteLine(string.Join(";", _grid.Columns.Cast<DataGridViewColumn>().Select(c => Quote(c.HeaderText))));
                foreach (DataGridViewRow row in _grid.Rows)
                {
                    writer.WriteLine(string.Join(";", ((Entry)row.Tag).Columns().Select(Quote)));
                }
            }
        }

        private static string Quote(string text)
        {
            string value = text ?? string.Empty;
            string trimmed = value.TrimStart();
            if (trimmed.Length > 0 && "=+-@".IndexOf(trimmed[0]) >= 0)
            {
                value = "'" + value;
            }
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
