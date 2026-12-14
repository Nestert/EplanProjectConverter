using System;
using System.IO;
using System.Collections.Generic;
using Company.EplanProjectConverter.Core;
using Eplan.EplApi.ApplicationFramework;

namespace Company.EplAddin.ProjectConverter
{
    public sealed class ConversionWorkerAction : IEplAction
    {
        public const string Name = "CompanyProjectConverterWorker";

        public bool OnRegister(ref string name, ref int ordinal)
        {
            name = Name;
            ordinal = 51;
            return true;
        }

        public void GetActionProperties(ref ActionProperties properties)
        {
            properties = new ActionProperties();
        }

        public bool Execute(ActionCallingContext context)
        {
            try
            {
                string id = string.Empty;
                context.GetParameter("JobId", ref id);
                if (id != null && id.StartsWith("local-", StringComparison.Ordinal))
                    return OfflineAction.Invoke(id.Substring("local-".Length));
                string root = EplanProcessLauncher.Folder(id);
                var ticket = EplanProcessLauncher.Read<WorkerTicket>(Path.Combine(root, "job.json"));
                if (ticket == null || id != ticket.Id || (ticket.Phase != "target" && ticket.Phase != "offline" && ticket.Phase != "import" && ticket.Phase != "export")) return false;
                string reply = Path.Combine(root, ticket.Phase + ".json");
                using (File.Open(reply + ".started", FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                var result = Run(ticket, delegate(string stage, string status)
                {
                    File.AppendAllText(Path.Combine(root, "progress.txt"), stage + "\t" + status + "\r\n");
                });
                EplanProcessLauncher.Write(reply, result);
                return string.IsNullOrEmpty(result.Error);
            }
            catch (Exception ex)
            {
                ConverterLog.Info("worker.failed", ex.GetType().Name + " " + ex.Message);
                return false;
            }
        }

        internal static WorkerReply RunLocalImport(WorkerTicket ticket, Action<string, string> progress, OfflinePreparation prepared)
        {
            if (!ticket.ValidLocalImport(ConversionService.HostVersion, prepared != null))
                throw new InvalidOperationException("Неверное задание импорта.");
            return OfflineAction.Dispatch(() => Run(ticket, progress, prepared), token =>
            {
                var context = new ActionCallingContext();
                context.AddParameter("JobId", "local-" + token);
                return new CommandLineInterpreter().Execute(Name, context);
            });
        }

        private static WorkerReply Run(WorkerTicket ticket, Action<string, string> progress, OfflinePreparation prepared = null)
        {
            var reply = new WorkerReply { Id = ticket.Id, Version = ConversionService.HostVersion, Phase = ticket.Phase,
                Differences = new List<string>() };
            try
            {
                if (!ticket.ValidFor(reply.Version) || (prepared != null && ticket.Phase != "offline"))
                    throw new InvalidOperationException("Неверная версия исполнителя или имя проекта.");
                var operations = new EplanConversionApi(ticket, reply, progress, prepared);
                if (ticket.Phase == "export") operations.ExportDirect();
                else operations.ConvertAndVerify(prepared);
            }
            catch (Exception error)
            {
                reply.Error = error.GetType().Name + " — " + error.Message;
                if (System.Text.RegularExpressions.Regex.IsMatch(reply.Error, "blob|index|индекс|диагност|diagnostic",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    File.WriteAllText(Path.Combine(prepared == null ? EplanProcessLauncher.Folder(ticket.Id) :
                        prepared.WorkingDirectory, "review.required"), "diagnostics");
                ConverterLog.Info("worker.error", reply.Error);
            }
            return reply;
        }
    }
}
