using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Company.EplAddin.ProjectBackup;
using Company.EplanProjectBackup.Core;
using Company.EplanProjectConverter.Core;

namespace Company.EplAddin.ProjectConverter
{
    internal sealed class ConversionService
    {
        private static ConversionService _active;
        private readonly WorkerTicket _job;
        private readonly ConversionRequest _request;
        private readonly Action<string, string> _progress;
        private readonly Action<ConversionResult> _completed;
        private readonly Timer _timer = new Timer { Interval = 400 };
        private readonly Stopwatch _watch = new Stopwatch();
        private readonly ConversionResult _result = new ConversionResult();
        private string _root;
        private bool _ownsRoot;
        private readonly string _output;
        private Process _process;
        private int _lines;
        private volatile bool _cancelled;
        private Task<string> _remote;
        private Task<OfflinePreparation> _preparation;
        private readonly System.Threading.CancellationTokenSource _stop = new System.Threading.CancellationTokenSource();
        private volatile string _status;
        private string _shownStatus;
        private bool _started;
        private bool _workerPending;

        public static string HostVersion { get { return EplanProcessLauncher.HostVersion; } }
        public static string[] AvailableVersions(bool offline)
        {
            return ConversionCoordinator.AvailableVersions(HostVersion, offline,
                () => EplanProcessLauncher.Installations().Keys.ToArray());
        }
        public static string CurrentProjectPath() { return EplanConversionApi.Current(); }
        public static string ArchiveDescriptor(string path) { return ProjectFiles.ReadDescriptor(path); }

        private ConversionService(ConversionRequest request, Action<string, string> progress, Action<ConversionResult> completed)
        {
            _request = request;
            _progress = progress;
            _completed = completed;
            _job = new WorkerTicket
            {
                Id = Guid.NewGuid().ToString("N"), Phase = request.Offline ? "offline" : request.Direct ? "export" : "target",
                ProjectName = request.CurrentProject ? Path.GetFileNameWithoutExtension(request.SourcePath) :
                    ProjectFiles.ProjectName(request.Descriptor),
                PrepareTransfer = request.PrepareTransfer, TransferInput = request.TransferInput,
                SourceVersion = request.SourceVersion, TargetVersion = request.TargetVersion
            };
            _root = EplanProcessLauncher.Folder(_job.Id);
            _output = _job.ProjectName + (_job.PrepareTransfer ? "_Transfer_EPLAN" : "_EPLAN") + _job.TargetVersion + "_" +
                SystemClock.Kernel().LocalNow.ToString("yyyyMMdd-HHmmss") + "_" + _job.Id.Substring(0, 8);
            _timer.Tick += Tick;
        }

        public static void Start(ConversionRequest request, Action<string, string> progress, Action<ConversionResult> completed)
        {
            if (_active != null) throw new InvalidOperationException("Конвертация уже выполняется.");
            ConversionCoordinator.Validate(request, HostVersion, AvailableVersions(request != null && request.Offline));
            if (!File.Exists(request.SourcePath)) throw new InvalidOperationException("Исходный файл недоступен.");
            var run = new ConversionService(request, progress, completed);
            _active = run;
            run._timer.Start();
        }

        public static void Cancel()
        {
            var run = _active;
            if (run == null) return;
            run._cancelled = true;
            run._stop.Cancel();
            if (run._ownsRoot && Directory.Exists(run._root))
            {
                try { File.WriteAllText(Path.Combine(run._root, "cancel"), "cancel"); }
                catch (Exception ex) { ConverterLog.Info("cancel.failed", ex.Message); }
            }
        }

        private void Prepare()
        {
            if (_request.WorkInDestination)
                _root = OfflinePreparation.ReserveWorkspace(_request.Destination, _job.Id);
            else
            {
                Directory.CreateDirectory(_request.Destination);
                if (Directory.Exists(_root)) throw new IOException("Папка задания занята.");
                Directory.CreateDirectory(_root);
            }
            _ownsRoot = true;
            if (_request.WorkInDestination) _progress("Временные файлы", _root);
            using (new FileStream(Path.Combine(_request.Destination, _job.Id + ".tmp"), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose)) { }
            if (_request.CurrentProject)
            {
                _progress("Копирование текущего проекта", "Выполняется");
                new EplanConversionApi(_job, new WorkerReply(), _progress).CopyCurrent(_request.SourcePath);
                _job.PreparedCopy = true;
                _progress("Копирование текущего проекта", "Выполнено");
            }
            else if (!_request.Offline || HostVersion != _job.TargetVersion)
            {
                _progress("Копирование архива", "Выполняется");
                File.Copy(_request.SourcePath, Path.Combine(_root, "input.zw1"), false);
                string descriptor = ProjectFiles.ReadDescriptor(Path.Combine(_root, "input.zw1"));
                if (descriptor != _request.Descriptor)
                    throw new InvalidOperationException("Описание архива изменилось. Выберите его повторно.");
                if (_request.Direct || _request.Offline)
                    _job.InputHash = ConversionCoordinator.Hash(Path.Combine(_root, "input.zw1"));
                _progress("Копирование архива", "Выполнено");
            }
            _started = true;
        }

        private void StartPreparation()
        {
            EplanConversionApi.CheckLicense();
            if (HostVersion != "2023" || DirectHelper.NeedsReview(_root))
                throw new InvalidOperationException("Невозможно начать автономную подготовку.");
            _progress("Подготовка EPJ", "Выполняется");
            _workerPending = true;
            var token = _stop.Token;
            var source = _request.SourcePath;
            var descriptor = _request.Descriptor;
            _preparation = Task.Run(() => OfflinePreparation.CopyAndBuild(_job, _root, source, descriptor,
                token, s => _status = s), token);
        }

        private void Tick(object sender, EventArgs args)
        {
            // EPLAN pumps UI messages inside backup. Stop the timer before any API call.
            _timer.Stop();
            try
            {
                // Only this UI timer touches EPLAN or controls. Never remove the
                // job directory while the background writer may still be using it.
                OfflinePreparation prepared = null;
                if (_preparation != null)
                {
                    string status = _status;
                    if (!_cancelled && status != null && status != _shownStatus)
                    {
                        _shownStatus = status;
                        _progress("Подготовка EPJ", status);
                    }
                    if (!_preparation.IsCompleted) { _timer.Start(); return; }
                    if (_preparation.IsCanceled || (_cancelled && !_preparation.IsFaulted)) _workerPending = false;
                    prepared = _preparation.GetAwaiter().GetResult();
                }
                if (_process == null && _remote == null && _cancelled) throw new OperationCanceledException();
                bool importHere = _job.UsesLocalImport(HostVersion);
                if ((!_started || importHere) && EplanBusyDetector.IsBusy())
                {
                    _timer.Start();
                    return;
                }
                if (!_started) Prepare();
                if (importHere && _job.Phase == "offline" && _preparation == null)
                {
                    StartPreparation();
                    _timer.Start();
                    return;
                }
                if (_job.Phase == "export" && !string.IsNullOrWhiteSpace(_request.HelperFolder))
                {
                    if (_remote == null)
                    {
                        _progress("Чтение через помощника EPLAN 2026", _request.HelperFolder);
                        _remote = Task.Run(() => DirectHelper.Request(_job, _root, _request.HelperFolder, () => _cancelled));
                    }
                    if (!_remote.IsCompleted) { _timer.Start(); return; }
                    BeginImport(_remote.GetAwaiter().GetResult());
                    _remote = null;
                    return;
                }
                string version = _job.Phase == "export" ? _job.SourceVersion : _job.TargetVersion;
                if (importHere)
                {
                    // Every local path imports EPJ. The older platform never opens the 2026 database.
                    _workerPending = true;
                    if (prepared != null) _progress("Подготовка EPJ", "Выполнено");
                    var local = ConversionWorkerAction.RunLocalImport(_job, _progress, prepared);
                    if (prepared != null) _result.ViewIssues = prepared.ViewIssues;
                    AcceptReply(local, version);
                    _workerPending = false;
                }
                else if (!PollWorker(version)) return;
            }
            catch (Exception error)
            {
                _result.Status = _cancelled ? "Отменено" : "Заблокировано";
                _result.Message = _cancelled ? "Архив не создан." : error.Message;
            }
            Finish();
        }

        private bool PollWorker(string version)
        {
            if (_process == null)
            {
                _progress("Запуск EPLAN " + version, "Проверьте окно выбора лицензии");
                _process = EplanProcessLauncher.Launch(_job, version);
                _workerPending = true;
                _watch.Restart();
            }
            ReadProgress();
            if (!_process.HasExited)
            {
                if (_watch.Elapsed > TimeSpan.FromHours(2))
                    throw new TimeoutException("EPLAN не ответил за два часа. Временные файлы сохранены до закрытия процесса.");
                _timer.Start();
                return false;
            }
            int exitCode = _process.ExitCode;
            _process.Dispose();
            _process = null;
            if (_cancelled) throw new OperationCanceledException();
            string path = Path.Combine(_root, _job.Phase + ".json");
            if (!File.Exists(path))
            {
                if (File.Exists(path + ".started")) File.WriteAllText(Path.Combine(_root, "review.required"), "no reply");
                throw new InvalidOperationException("Нет ответа EPLAN " + version + ". Проверьте регистрацию плагина 1.3.0-preview.13 и лицензию.");
            }
            var reply = EplanProcessLauncher.Read<WorkerReply>(path);
            if (exitCode != 0 && (reply == null || string.IsNullOrEmpty(reply.Error)))
                throw new InvalidOperationException("Исполнитель EPLAN завершился с кодом " + exitCode);
            AcceptReply(reply, version);
            _workerPending = false;
            return reply.Phase != "export";
        }

        private void AcceptReply(WorkerReply reply, string version)
        {
            if (reply == null || reply.Id != _job.Id || reply.Version != version || reply.Phase != _job.Phase)
                throw new InvalidOperationException("Ответ не соответствует заданию или версии EPLAN.");
            if (DirectHelper.NeedsReview(_root)) throw new IOException("Требуется диагностика.");
            if (_request.Offline) _result.RoutePointIssues = reply.RoutePointIssues;
            if (reply.Differences != null) _result.Differences.AddRange(reply.Differences);
            if (!string.IsNullOrEmpty(reply.Error)) throw new InvalidOperationException(reply.Error);
            if ((_request.Direct || _request.Offline) && reply.InputHash != _job.InputHash)
                throw new IOException("Ответ относится к другому архиву.");
            if (_job.Phase == "export")
            {
                _job.ExportSummary = reply.ExportSummary;
                BeginImport(reply.PayloadHash);
                return;
            }
            if (_request.Direct && reply.PayloadHash != _job.PayloadHash)
                throw new IOException("Ответ относится к другому пакету EPJ.");
            Publish(reply);
        }

        private void BeginImport(string hash)
        {
            if (_cancelled) throw new OperationCanceledException();
            if (!DirectExchange.IsDigest(hash) || ConversionCoordinator.Hash(Path.Combine(_root, "transfer.zip")) != hash)
                throw new IOException("Не подтверждён пакет от EPLAN 2026.");
            _job.PayloadHash = hash;
            _job.Phase = "import";
            _progress("Экспорт из EPLAN 2026", "Данные получены и проверены");
            _timer.Start();
        }

        private void ReadProgress()
        {
            string file = Path.Combine(_root, "progress.txt");
            if (!File.Exists(file)) return;
            try
            {
                string text;
                using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream)) text = reader.ReadToEnd();
                var rows = text.Split('\n');
                while (_lines < rows.Length - 1)
                {
                    var parts = rows[_lines++].TrimEnd('\r').Split('\t');
                    if (parts.Length == 2) _progress(parts[0], parts[1]);
                }
            }
            catch (IOException) { } // retry after the worker finishes appending
        }

        private void Publish(WorkerReply reply)
        {
            if (DirectHelper.NeedsReview(_root)) throw new IOException("Требуется диагностика. Архив не выдан.");
            if (!reply.UpgradeVerified || !reply.RestoreVerified || reply.Differences == null || _result.Differences.Count > 0)
                throw new InvalidOperationException("Обнаружены расхождения или непроверенные данные. Архив не выдан.");
            string archive = Path.Combine(_root, "result.zw1");
            if (reply.ArchiveHash != ConversionCoordinator.Hash(archive))
                throw new InvalidOperationException("Архив изменился после проверки.");
            var verified = new Verification();
            verified.RecordUpgrade(_result.Differences);
            verified.RecordRestore(_result.Differences);
            string output = Path.Combine(_request.Destination, _output + ".zw1");
            if (_cancelled) throw new OperationCanceledException();
            verified.Publish(archive, output, reply.ArchiveHash);
            _result.ArchivePath = output;
            _result.Success = true;
            _result.Status = _job.PrepareTransfer ? "Готово к передаче" :
                (_job.TransferInput || _request.Direct || _request.Offline) ? "Импортировано. Требуется сверка" : "Проверено";
            _result.Message = (_job.PrepareTransfer ? "Передайте этот .zw1 на другой компьютер. Выберите его в плагине целевой версии." :
                _request.Offline ? "Локальная копия восстановлена в EPLAN 2023. Сверены страницы, функции, выводы соединений, изделия и вложения. Обмен EPJ может изменить свойства. Проверьте схемы и 3D." :
                (_job.TransferInput || _request.Direct) ? "Архив EPLAN " + _job.TargetVersion + " восстановлен. " +
                    (reply.ConnectionEndsVerified ? "Сверены страницы, обозначения функций и выводы соединений." :
                        "Сверены страницы, обозначения функций и число соединений. Для сверки выводов обновите оба плагина и повторите экспорт.") +
                    " Возможны потери при обмене EPJ. Проверьте схемы и 3D." :
                "Архив восстановлен в EPLAN " + _job.TargetVersion + ". Данные после восстановления совпадают с обновлённой копией.") +
                " SHA-256 " + reply.ArchiveHash;
            if (_request.Offline && reply.RoutePointIssues != null && reply.RoutePointIssues.Length > 0)
                _result.Message += " Проверьте привязки точек 3D по HTML-отчёту. Концов без выбранной точки в API — " +
                    reply.RoutePointIssues.Length + ".";
            if (_request.Offline && reply.MissingViewSources > 0)
                _result.Message += " Внимание! В исходном архиве есть ссылки модельных видов на отсутствующие соединения (" +
                    reply.MissingViewSources + "). Ссылки сохранены. Проверьте модельные виды по списку листов в HTML-отчёте.";
        }

        private void Finish()
        {
            _timer.Dispose();
            try
            {
                if (_process != null && !_process.HasExited) Cancel();
                else if (_ownsRoot && Directory.Exists(_root))
                {
                    if (_workerPending || DirectHelper.NeedsReview(_root))
                        _result.Message += " Рабочая папка сохранена для диагностики. " + _root;
                    else DeleteJobDirectory(_root, _root);
                }
            }
            catch (Exception error) { _result.Message += " Не удалось очистить рабочую папку " + _root + ". " + error.Message; }
            try
            {
                string directory = _result.Success ? _request.Destination : Path.Combine(ConverterLog.DataDirectory, "reports");
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, _output + ".html");
                using (var stream = File.Open(path, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream, Encoding.UTF8))
                    writer.Write(ConversionReport.Html(_request, _result));
                _result.ReportPath = path;
            }
            catch (Exception error) { _result.Message += " Отчёт не записан. " + error.Message; }
            finally
            {
                if (_process != null) _process.Dispose();
                _stop.Dispose();
                _active = null;
            }
            ConverterLog.Info("conversion.completed", "id=" + _job.Id + "; result=" + _result.Status);
            _completed(_result);
        }

        internal static void DeleteJobDirectory(string root, string path)
        {
            if (!(Path.GetFullPath(path) + "\\").StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Небезопасный путь временного каталога.");
            foreach (string directory in Directory.GetDirectories(path)) DeleteJobDirectory(root, directory);
            foreach (string file in Directory.GetFiles(path))
            {
                if (string.Equals(Path.GetFileName(file), "NeedsDiagnostics.marker", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetFileName(file), "review.required", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Требуется диагностика.");
                File.Delete(file);
            }
            Directory.Delete(path, false);
        }
    }
}
