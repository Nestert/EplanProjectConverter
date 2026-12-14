using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Company.EplanProjectConverter.Core;

namespace Company.EplAddin.ProjectConverter
{
    // Managed file and process operations only. No EPLAN objects cross UI threads.
    internal static class DirectHelper
    {
        internal static bool NeedsReview(string root)
        {
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0 ||
                File.Exists(Path.Combine(root, "NeedsDiagnostics.marker")) ||
                File.Exists(Path.Combine(root, "review.required"))) return true;
            foreach (string child in Directory.GetDirectories(root))
                if (NeedsReview(child)) return true;
            return false;
        }

        internal static string Request(WorkerTicket job, string root, string share, Func<bool> cancelled)
        {
            var watch = Stopwatch.StartNew();
            if (cancelled()) throw new OperationCanceledException();
            var client = DirectExchange.Send(share, job.Id, Path.Combine(root, "input.zw1"), job.InputHash);
            try
            {
                while (!cancelled())
                {
                    string hash = client.Receive(Path.Combine(root, "transfer.zip"));
                    if (hash != null) return hash;
                    if (watch.Elapsed > TimeSpan.FromHours(2) || (!client.Active && watch.Elapsed > TimeSpan.FromMinutes(2)))
                        throw new TimeoutException("Нет ответа от помощника. Запустите его в EPLAN 2026 и проверьте общую папку.");
                    Thread.Sleep(750);
                }
                throw new OperationCanceledException();
            }
            finally { client.Cleanup(); }
        }

        internal static void Serve(string folder, string exe, CancellationToken stop, Action<string> status)
        {
            while (!stop.IsCancellationRequested)
            {
                var request = DirectExchange.Claim(folder);
                if (request == null)
                {
                    if (stop.WaitHandle.WaitOne(1500)) break;
                    continue;
                }
                status("Чтение обычного архива. Если появится окно лицензии EPLAN 2026, выберите лицензию.");
                try
                {
                    RunOne(request, exe);
                    status("Ответ передан. Ожидание следующего архива.");
                }
                catch (Exception ex)
                {
                    request.Fail();
                    ConverterLog.Info("helper.failed", ex.Message);
                    throw;
                }
            }
        }

        private static void RunOne(DirectExchange request, string exe)
        {
            var job = new WorkerTicket
            {
                Id = Guid.NewGuid().ToString("N"), Phase = "export", SourceVersion = "2026",
                TargetVersion = "2023", InputHash = request.InputHash
            };
            var root = EplanProcessLauncher.Folder(job.Id);
            if (Directory.Exists(root)) throw new IOException("Папка задания занята.");
            Directory.CreateDirectory(root);
            bool safeToClean = true;
            try
            {
                string archive = Path.Combine(root, "input.zw1");
                request.ReadInput(archive);
                string descriptor = ProjectFiles.ReadDescriptor(archive);
                if (ProjectFiles.ArchiveFamily(descriptor) != "2026" || ProjectFiles.TransferHash(descriptor) != null)
                    throw new IOException("Получен неподдерживаемый архив.");
                job.ProjectName = ProjectFiles.ProjectName(descriptor);
                if (!request.Active) return;
                using (var process = EplanProcessLauncher.LaunchExecutable(job, exe))
                {
                    safeToClean = false;
                    if (!process.WaitForExit(7200000))
                        throw new TimeoutException("EPLAN не завершил экспорт. Папка сохранена. " + root);
                    var path = Path.Combine(root, "export.json");
                    if (!File.Exists(path)) throw new IOException("Нет ответа от EPLAN 2026. Проверьте регистрацию и лицензию.");
                    var reply = EplanProcessLauncher.Read<WorkerReply>(path);
                    if (reply == null || reply.Id != job.Id || reply.Phase != "export" || reply.Version != "2026")
                        throw new IOException("Неверный ответ исполнителя EPLAN 2026.");
                    if (!string.IsNullOrEmpty(reply.Error)) throw new IOException(reply.Error);
                    if (process.ExitCode != 0 || reply.InputHash != job.InputHash || NeedsReview(root))
                        throw new IOException("Ошибка экспорта в EPLAN 2026. Папка сохранена. " + root);
                    safeToClean = true;
                    request.Reply(Path.Combine(root, "transfer.zip"), reply.PayloadHash);
                }
            }
            finally
            {
                if (safeToClean && !NeedsReview(root)) ConversionService.DeleteJobDirectory(root, root);
            }
        }
    }
}
