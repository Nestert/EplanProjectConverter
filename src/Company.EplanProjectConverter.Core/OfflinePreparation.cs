using System;
using System.IO;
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

        public static OfflinePreparation Build(WorkerTicket job, string root, CancellationToken token, Action<string> progress)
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
                ProjectFiles.VerifyOrdinaryBackup(input, job);
                var backup = NativeBackup.ReadRecords(input, token);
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
