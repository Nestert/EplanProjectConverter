using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;

namespace Company.EplanProjectConverter.Core
{
    // Process-local result. Tickets and files on disk cannot supply a model index.
    public sealed class OfflinePreparation
    {
        private readonly string _jobId;
        private readonly string _inputHash;
        private readonly string _name;
        private readonly string _root;
        private readonly string _exchangeHash;
        private readonly NativeModelIndex _index;
        private int _used;

        public string WorkingDirectory { get { return _root; } }
        public ViewSourceIssue[] ViewIssues { get { return _index.ViewIssues; } }

        // Reserve a fresh directory without inheriting read access from the output folder.
        // Moving an empty sibling fails atomically if another job already owns the name.
        public static string ReserveWorkspace(string destination, string id)
        {
            Guid parsed;
            if (!Guid.TryParseExact(id, "N", out parsed) || parsed.ToString("N") != id)
                throw new InvalidOperationException("Неверный номер задания.");
            ConversionCoordinator.ValidateDestination(destination);
            var parent = new DirectoryInfo(destination);
            var drive = new DriveInfo(parent.Root.FullName);
            if (drive.DriveType != DriveType.Fixed || drive.DriveFormat != "NTFS")
                throw new IOException("Для временных файлов выберите локальный диск NTFS.");
            for (var current = parent; current != null; current = current.Parent)
            {
                if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("В пути временной папки обнаружена ссылка.");
            }
            parent.Create();
            string root = Path.Combine(parent.FullName, id);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            using (var identity = WindowsIdentity.GetCurrent())
                security.AddAccessRule(new FileSystemAccessRule(identity.User, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None, AccessControlType.Allow));
            string staging = Path.Combine(parent.FullName, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging, security);
            try
            {
                Directory.Move(staging, root);
                return root;
            }
            catch
            {
                Directory.Delete(staging, false);
                throw;
            }
        }

        private OfflinePreparation(WorkerTicket job, string root, NativeModelIndex index)
        {
            _jobId = job.Id;
            _inputHash = job.InputHash;
            _name = job.ProjectName;
            _root = root;
            _index = index;
            _exchangeHash = ConversionCoordinator.Hash(Path.Combine(root, "exchange", "project.epj"));
        }

        private static void Validate(WorkerTicket job, string root)
        {
            if (job == null || job.Phase != "offline" || !job.ValidFor("2023") ||
                !ConversionCoordinator.IsAbsolute(root) || string.IsNullOrEmpty(job.Id) ||
                job.Id != Path.GetFileName(root))
                throw new InvalidOperationException("Неверное автономное задание.");
        }

        public static OfflinePreparation CopyAndBuild(WorkerTicket job, string root, string source,
            string descriptor, CancellationToken token, Action<string> progress)
        {
            if (job == null || job.Phase != "offline" || job.InputHash != null || job.PayloadHash != null ||
                !ConversionCoordinator.ValidRoute(job.SourceVersion, job.TargetVersion, job.PrepareTransfer,
                    job.TransferInput, job.PreparedCopy, true) ||
                !ConversionCoordinator.IsAbsolute(root) || string.IsNullOrEmpty(job.Id) || job.Id != Path.GetFileName(root) ||
                !ConversionCoordinator.IsAbsolute(source) || !source.EndsWith(".zw1", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrEmpty(descriptor) || ProjectFiles.ProjectName(descriptor) != job.ProjectName ||
                ProjectFiles.ProductVersion(descriptor) != NativePxfWriter.SupportedVersion ||
                ProjectFiles.TransferHash(descriptor) != null ||
                (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Неверный источник автономного задания.");
            token.ThrowIfCancellationRequested();
            using (var input = File.OpenRead(source))
            using (var copy = new FileStream(Path.Combine(root, "input.zw1"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var hash = SHA256.Create())
            {
                var buffer = new byte[1 << 20];
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    copy.Write(buffer, 0, count);
                    hash.TransformBlock(buffer, 0, count, buffer, 0);
                    if (progress != null) progress("Копирование архива " + (int)(100.0 * input.Position / input.Length) + "%");
                    token.ThrowIfCancellationRequested();
                }
                hash.TransformFinalBlock(buffer, 0, 0);
                job.InputHash = BitConverter.ToString(hash.Hash).Replace("-", "");
            }
            return Build(job, root, token, progress, descriptor);
        }

        public static OfflinePreparation Build(WorkerTicket job, string root, CancellationToken token, Action<string> progress)
        {
            return Build(job, root, token, progress, null);
        }

        private static OfflinePreparation Build(WorkerTicket job, string root, CancellationToken token,
            Action<string> progress, string descriptor)
        {
            Validate(job, root);
            token.ThrowIfCancellationRequested();
            string input = Path.Combine(root, "input.zw1");
            Action<string> report = message =>
            {
                token.ThrowIfCancellationRequested();
                if (progress != null) progress(message);
            };
            using (File.Open(input, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                report("Чтение архива");
                if (job.InputHash != ConversionCoordinator.Hash(input))
                    throw new IOException("Входной архив изменился.");
                var backup = NativeBackup.ReadRecords(input, token, job.ProjectName, descriptor);
                report("Проверка исходной модели");
                var index = NativeModelIndex.FromSource(backup);
                NativePxfWriter.Create(backup, Path.Combine(root, "exchange"), token, report);
                report("Проверка файла обмена");
                return new OfflinePreparation(job, root, index);
            }
        }

        public NativeModelIndex Claim(WorkerTicket job, string root)
        {
            Validate(job, root);
            if (_root != root || _jobId != job.Id || _inputHash != job.InputHash || _name != job.ProjectName ||
                Interlocked.Exchange(ref _used, 1) != 0)
                throw new InvalidOperationException("Подготовленная копия не соответствует заданию или уже использована.");
            if (_inputHash != ConversionCoordinator.Hash(Path.Combine(root, "input.zw1")) ||
                _exchangeHash != ConversionCoordinator.Hash(Path.Combine(root, "exchange", "project.epj")))
                throw new IOException("Архив или файл обмена изменился перед импортом.");
            return _index;
        }
    }
}
