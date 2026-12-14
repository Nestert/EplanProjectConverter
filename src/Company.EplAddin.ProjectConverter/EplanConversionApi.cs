using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using Company.EplAddin.ProjectBackup;
using Company.EplanProjectBackup.Core;
using Company.EplanProjectConverter.Core;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;

namespace Company.EplAddin.ProjectConverter
{
    // Every project opened here belongs to one operation, except Current(), which is never closed.
    internal sealed class EplanConversionApi
    {
        private readonly WorkerTicket _job;
        private readonly WorkerReply _reply;
        private readonly string _folder;
        private readonly Action<string, string> _progress;

        internal EplanConversionApi(WorkerTicket job, WorkerReply reply, Action<string, string> progress,
            OfflinePreparation prepared = null)
        {
            _job = job;
            _reply = reply;
            _folder = prepared == null ? EplanProcessLauncher.Folder(job.Id) : prepared.WorkingDirectory;
            _progress = progress;
            CheckLicense();
        }

        internal static void CheckLicense()
        {
            var status = LicenseGate.Detect();
            if (!status.IsAvailable) throw new InvalidOperationException(status.DisplayName);
        }

        private string Work(string file) { return Path.Combine(_folder, file); }
        private string Source { get { return Path.Combine(Work(_job.Phase == "export" ? "source" : "original"), _job.ProjectName + ".elk"); } }
        private void Stage(string name, Action action)
        {
            if (File.Exists(Work("cancel"))) throw new System.OperationCanceledException();
            if (DirectHelper.NeedsReview(_folder)) throw new IOException("Проект требует диагностики.");
            _progress(name, "Выполняется");
            action();
            if (DirectHelper.NeedsReview(_folder)) throw new IOException("Проект требует диагностики.");
            _progress(name, "Выполнено");
        }

        internal static string Current()
        {
            CheckLicense();
            using (new LockingStep())
            {
                var selection = new SelectionSet { LockProjectByDefault = false, LockSelectionByDefault = false };
                var selected = selection.SelectedProjects;
                if (selected != null && selected.Length > 1)
                    throw new InvalidOperationException("Выберите один проект или одну из его страниц.");
                var project = selected != null && selected.Length == 1 ? selected[0] : selection.GetCurrentProject(false);
                if (project == null || !project.IsValid || !project.IsOpen)
                    throw new InvalidOperationException("Выберите открытый проект.");
                return Path.GetFullPath(project.ProjectLinkFilePath);
            }
        }

        internal void CopyCurrent(string expected)
        {
            Directory.CreateDirectory(Work("original"));
            using (new LockingStep())
            using (var manager = new ProjectManager())
            {
                string path = Current();
                if (!string.Equals(path, Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Активный проект изменился. Выберите проект повторно.");
                var selected = manager.OpenProjects.Single(p => string.Equals(Path.GetFullPath(p.ProjectLinkFilePath),
                    path, StringComparison.OrdinalIgnoreCase));
                var check = new SessionCheck { Determined = true };
                foreach (var user in selected.CurrentUsers ?? new UserInfo[0])
                    using (user)
                        check.Sessions.Add(new ProjectSession { UserName = user.LogonName, ComputerName = user.ComputerName });
                var session = SessionPolicy.Evaluate(check, Environment.UserName, Environment.MachineName, true);
                if (!session.Free) throw new InvalidOperationException(session.BusyReason);
                _job.SourcePages = Pages(selected);
                manager.CopyProject(path, Source, ProjectManager.CopyMode.All);
                ProjectFiles.CopyAttachments(Path.ChangeExtension(path, ".edb"), Path.ChangeExtension(Source, ".edb"));
            }
        }

        private static void RestoreTo(string archive, string project)
        {
            using (new LockingStep())
            using (var restore = new Restore())
            {
                restore.Project(new StringCollection { archive }, Path.GetDirectoryName(project),
                    Path.GetFileNameWithoutExtension(project), false, true);
            }
            if (!File.Exists(project) || Directory.GetFiles(Path.GetDirectoryName(project), "*.elk").Length != 1)
                throw new InvalidOperationException("Архив должен содержать один проект.");
        }

        private static string Pages(Project project)
        {
            using (var finder = new DMObjectsFinder(project))
                return ProjectSnapshot.PageIndex(finder.GetPages(null).Select(page => page.Name));
        }

        private NativeModelIndex _offlineIndex;
        private string _transferIndex;
        private string _transferHash;

        private static TransferSummary TransferIndex(Project project)
        {
            using (var finder = new DMObjectsFinder(project))
            {
                var functions = finder.GetFunctions(null, true).Where(f => !f.IsTransient || !f.IsTemplate);
                var connections = new List<string>();
                var feedthroughs = new List<string>();
                foreach (var wire in finder.GetConnections(null))
                {
                    if (wire.IsTransient && wire.IsTemplate) continue;
                    var key = EplanSnapshotReader.TransferConnection(wire);
                    connections.Add(key);
#if EPLAN2025 || EPLAN2026
                    var properties = wire.Properties;
                    var flag = properties.CONNECTION_HAS_FEEDTHROUGH;
                    var devices = properties.CONNECTION_FEEDTHROUGH;
                    var via = TransferSummary.FeedthroughKey(key, !flag.IsEmpty && flag.ToBool(),
                        devices.IsEmpty ? null : devices.ToString());
                    if (via != null) feedthroughs.Add(via);
#endif
                }
                return new TransferSummary { Pages = Pages(project),
                    Functions = ProjectSnapshot.PageIndex(functions.Select(f => f.Name)), Connections = connections.Count,
                    ConnectionEnds = ProjectSnapshot.PageIndex(connections),
                    Feedthroughs = feedthroughs.Count == 0 ? null : ProjectSnapshot.PageIndex(feedthroughs) };
            }
        }

        internal void ExportDirect()
        {
            string input = Work("input.zw1");
            Stage("Чтение обычного архива в EPLAN 2026", delegate
            {
                ProjectFiles.VerifyOrdinaryBackup(input, _job);
                if (Directory.Exists(Work("source"))) throw new IOException("Рабочая папка уже существует.");
                Directory.CreateDirectory(Work("source"));
                RestoreTo(input, Source);
            });
            Stage("Экспорт EPJ и вложений", delegate
            {
                ExportPackage();
                _reply.InputHash = _job.InputHash;
                _reply.PayloadHash = _transferHash;
            });
        }

        private void PrepareTransfer()
        {
            string db = Path.ChangeExtension(Source, ".edb");
            string doc = Directory.CreateDirectory(Path.Combine(db, "DOC")).FullName;
            string payload = Path.Combine(doc, TransferPackage.FileName);
            if (File.Exists(payload))
                throw new InvalidOperationException("Проект уже содержит вложение для передачи. Выберите исходный проект.");
            ExportPackage();
            File.Move(Work("transfer.zip"), payload);
        }

        private void ExportPackage()
        {
            string db = Path.ChangeExtension(Source, ".edb");
            string epj = Work("project");
            using (new LockingStep())
            using (var manager = new ProjectManager())
            {
                if (manager.GetProjectDataCompatibility(Source) != ProjectManager.DatabaseVersion.Status.IsCompatible)
                    throw new InvalidOperationException("Исходная база не соответствует версии EPLAN.");
                var project = manager.OpenProject(Source, ProjectManager.OpenMode.ReadOnly, false);
                try
                {
                    _reply.ExportSummary = TransferIndex(project);
                    _transferIndex = _reply.ExportSummary.Fingerprint();
                    using (var writer = new Export()) writer.PXFProject(project, epj, true, true);
                }
                finally { project.Close(); }
            }
            string zip = Work("transfer.zip");
            TransferPackage.Create(zip, db, epj + ".epj", _job.SourceVersion, _job.ProjectName, _transferIndex);
            _transferHash = ConversionCoordinator.Hash(zip);
        }

        private void ImportTransfer(string archive, string descriptor)
        {
            string hash = ProjectFiles.TransferHash(descriptor);
            if (hash == null)
                throw new InvalidOperationException("Для понижения версии подготовьте архив в EPLAN 2026.");
            string zip = Work("transfer.zip");
            TransferPackage.ReadPayload(archive, zip);
            ImportPackage(zip, hash);
        }

        private void ImportPackage(string zip, string hash)
        {
            string folder = Work("exchange");
            _transferIndex = TransferPackage.Unpack(zip, folder, _job.SourceVersion, _job.ProjectName, hash, _job.TargetVersion);
            ImportExchange(folder);
        }

        private void ImportExchange(string folder)
        {
            using (new LockingStep())
            using (var reader = new Import())
                reader.PXFProject(Path.Combine(folder, "project.epj"), Source, false);
            if (!File.Exists(Source)) throw new IOException("EPLAN не создал проект из EPJ.");
            ProjectFiles.CopyAttachments(folder, Path.ChangeExtension(Source, ".edb"));
        }

        private ProjectSnapshot Inspect(string path)
        {
            ConverterLog.Info("inspect.begin", "version=" + ConversionService.HostVersion);
            using (new LockingStep())
            using (var manager = new ProjectManager())
            {
                if (!File.Exists(path) || manager.GetProjectDataCompatibility(path) != ProjectManager.DatabaseVersion.Status.IsCompatible)
                    throw new InvalidOperationException("Версия базы не совпадает с платформой или проект не создан.");
                var project = manager.OpenProject(path, ProjectManager.OpenMode.ReadOnly, false);
                try
                {
                    ConverterLog.Info("inspect.open", "ok");
                    if (_job.PreparedCopy && Pages(project) != _job.SourcePages)
                        throw new InvalidOperationException("Список страниц отличается от открытого исходного проекта.");
                    if (_transferIndex != null)
                    {
                        var actual = TransferIndex(project);
                        var differences = actual.Compare(_transferIndex, _job.ExportSummary ?? _reply.ExportSummary);
                        if (differences.Count > 0)
                        {
                            _reply.Differences.AddRange(differences);
                            throw new InvalidOperationException("Проект не совпадает с данными экспорта. Архив не выдан.");
                        }
                        _reply.ConnectionEndsVerified = actual.Fingerprint() == _transferIndex;
                    }
                    var snapshot = EplanSnapshotReader.Capture(project, _offlineIndex);
                    ConverterLog.Info("inspect.snapshot", "complete");
                    return snapshot;
                }
                finally { project.Close(); ConverterLog.Info("inspect.close", "complete"); }
            }
        }

        private void UpgradeCopy(OfflinePreparation prepared)
        {
            if (!_job.PreparedCopy)
            {
                var input = Work("input.zw1");
                if (_job.Phase == "offline" || _job.Phase == "import")
                {
                    if (_job.Phase == "import") ProjectFiles.VerifyOrdinaryBackup(input, _job);
                    if (Directory.Exists(Work("original")) && Directory.EnumerateFileSystemEntries(Work("original")).Any())
                        throw new IOException("Рабочая папка уже существует.");
                    Directory.CreateDirectory(Work("original"));
                    if (_job.Phase == "offline")
                    {
                        var folder = Work("exchange");
                        if (prepared == null)
                            prepared = OfflinePreparation.Build(_job, _folder, System.Threading.CancellationToken.None, null);
                        _offlineIndex = prepared.Claim(_job, _folder);
                        _reply.MissingViewSources = _offlineIndex.MissingViewSourceCount;
                        if (_reply.MissingViewSources > 0)
                            _progress("Исходные ссылки вида без соединения", _reply.MissingViewSources.ToString());
                        Stage("Импорт в EPLAN 2023", delegate { ImportExchange(folder); });
                    }
                    else ImportPackage(Work("transfer.zip"), _job.PayloadHash);
                    _reply.InputHash = _job.InputHash;
                    _reply.PayloadHash = _job.PayloadHash;
                    return;
                }
                var descriptor = ProjectFiles.ReadDescriptor(input);
                if (ProjectFiles.ArchiveFamily(descriptor) != _job.SourceVersion ||
                    ProjectFiles.ProjectName(descriptor) != _job.ProjectName)
                    throw new InvalidOperationException("Архив изменился после выбора.");
                Directory.CreateDirectory(Work("original"));
                if (_job.TransferInput)
                {
                    ImportTransfer(input, descriptor);
                    return;
                }
                RestoreTo(input, Source);
            }

            if (_job.PrepareTransfer)
            {
                PrepareTransfer();
                return;
            }
            using (new LockingStep())
            using (var manager = new ProjectManager())
            {
                // Restore can already have upgraded the working copy. Never upgrade a user path.
                var status = manager.GetProjectDataCompatibility(Source);
                ConverterLog.Info("upgrade.compatibility", status.ToString());
                if (status == ProjectManager.DatabaseVersion.Status.NeedsUpgrade)
                {
                    if (!manager.UpgradeProjectDatabase(Source))
                        throw new InvalidOperationException("EPLAN не смог обновить базу рабочей копии.");
                }
                else if (_job.PreparedCopy || status != ProjectManager.DatabaseVersion.Status.IsCompatible)
                    throw new InvalidOperationException("База проекта не требует обновления или несовместима с выбранной версией.");
            }
        }

        internal void ConvertAndVerify(OfflinePreparation prepared)
        {
            string project = Source;
            Stage(_job.Phase == "offline" ? "Автономное преобразование 2026 → 2023" :
                _job.PrepareTransfer ? "Подготовка архива для передачи" :
                (_job.TransferInput || _job.Phase == "import") ? "Импорт EPJ в EPLAN " + _job.TargetVersion :
                "Обновление копии в EPLAN " + _job.TargetVersion, delegate { UpgradeCopy(prepared); });
            ProjectSnapshot reference = null;
            Stage("Проверка проекта", delegate
            {
                reference = Inspect(project);
                if (_job.Phase == "offline") _reply.RoutePointIssues = reference.RoutePointIssues;
                _reply.Differences.AddRange(SnapshotComparer.IncompleteSections(reference));
                _reply.UpgradeVerified = _reply.Differences.Count == 0;
            });
            if (!_reply.UpgradeVerified) return;

            if (_job.Phase == "offline")
            {
                Stage("Сверка с исходным архивом", delegate
                {
                    _reply.Differences.AddRange(_offlineIndex.CompareClosedTarget(project));
                    if (_reply.Differences.Count != 0) _reply.UpgradeVerified = false;
                });
                if (!_reply.UpgradeVerified) return;
            }
            string archive = Work("result.zw1");
            Stage("Резервирование", delegate
            {
                string comment = _job.PrepareTransfer ? TransferPackage.Marker + _transferHash : "";
                using (new LockingStep())
                using (var backup = new Backup())
#if EPLAN2026
                    backup.Project(project, comment, _folder, "result", Backup.Type.MakeBackup, false);
#elif EPLAN29
                    backup.Project(project, comment, _folder, "result", Backup.Type.MakeBackup, Backup.Medium.Disk,
                        0, Backup.Amount.All, false, true, true, false);
#else
                    backup.Project(project, comment, _folder, "result", Backup.Type.MakeBackup,
                        0, Backup.Amount.All, false, true, true, false);
#endif
                if (ProjectFiles.ReadArchiveFamily(archive) != _job.TargetVersion)
                    throw new InvalidOperationException("Версия записанного архива не соответствует выбранной.");
                if (_job.PrepareTransfer)
                {
                    if (ProjectFiles.TransferHash(ProjectFiles.ReadDescriptor(archive)) != _transferHash)
                        throw new IOException("EPLAN не сохранил метку передачи.");
                    var zip = Work("check.zip");
                    TransferPackage.ReadPayload(archive, zip);
                    if (ConversionCoordinator.Hash(zip) != _transferHash)
                        throw new IOException("EPLAN не сохранил вложение для передачи.");
                }
                _reply.ArchiveHash = ConversionCoordinator.Hash(archive);
            });
            Stage("Контрольное восстановление", delegate
            {
                var restored = Path.Combine(Directory.CreateDirectory(Work("restore")).FullName, _job.ProjectName + ".elk");
                RestoreTo(archive, restored);
                _reply.Differences.AddRange(SnapshotComparer.Compare(reference, Inspect(restored)));
                if (_job.Phase == "offline" && _reply.Differences.Count == 0)
                    _reply.Differences.AddRange(_offlineIndex.CompareClosedTarget(restored));
                _reply.RestoreVerified = _reply.Differences.Count == 0;
            });
        }
    }
}
