using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Company.EplanProjectBackup.Core;
using Company.EplanProjectConverter.Core;
using Eplan.EplApi.ApplicationFramework;

namespace Company.EplAddin.ProjectConverter
{
    internal static class EplanProcessLauncher
    {
        internal static string HostVersion
        {
            get
            {
                string family = ConversionCoordinator.Family(FileVersionInfo.GetVersionInfo(typeof(IEplAddIn).Assembly.Location).ProductVersion);
                if (family == null || FileVersionInfo.GetVersionInfo(typeof(EplanProcessLauncher).Assembly.Location).Comments != "EPLAN " + family ||
                    FileVersionInfo.GetVersionInfo(typeof(ConversionCoordinator).Assembly.Location).Comments != "EPLAN " + family)
                    throw new InvalidOperationException("Сборка конвертера не соответствует версии EPLAN.");
                return family;
            }
        }

        internal static Dictionary<string, string> Installations()
        {
            var result = new Dictionary<string, string>();
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "EPLAN", "Platform");
            string hostBin = Path.GetDirectoryName(typeof(IEplAddIn).Assembly.Location);
            var roots = new[] { root, Directory.GetParent(hostBin).Parent.FullName }.Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (string directory in roots.Where(Directory.Exists))
            {
                foreach (string install in Directory.GetDirectories(directory))
                {
                    string exe = Path.Combine(install, "Bin", "EPLAN.exe");
                    if (!File.Exists(exe)) continue;
                    string version = FileVersionInfo.GetVersionInfo(exe).ProductVersion;
                    string family = ConversionCoordinator.Family(version);
                    if (family == null || !new[] { "AF", "Base", "DataModel", "Gui", "HEServices", "MasterData", "Starter" }
                        .All(api => File.Exists(Path.Combine(install, "Bin", "Eplan.EplApi." + api + "u.dll")))) continue;
                    string previous;
                    if (!result.TryGetValue(family, out previous) ||
                        new Version(version) > new Version(FileVersionInfo.GetVersionInfo(previous).ProductVersion))
                        result[family] = exe;
                }
            }
            if (HostVersion != null) result[HostVersion] = Path.Combine(hostBin, "EPLAN.exe");
            return result;
        }

        internal static string Folder(string id)
        {
            Guid guid;
            if (!Guid.TryParseExact(id, "N", out guid)) throw new InvalidOperationException("Неверный номер задания.");
            return Path.Combine(ConverterLog.DataDirectory, "temp", guid.ToString("N"));
        }

        internal static void Write(string file, object value)
        {
            new AtomicJsonFile(file, false).Write(new JavaScriptSerializer().Serialize(value));
        }

        internal static T Read<T>(string file)
        {
            return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(file));
        }

        internal static Process Launch(WorkerTicket ticket, string version)
        {
            return LaunchExecutable(ticket, Installations()[version]);
        }

        internal static Process LaunchExecutable(WorkerTicket ticket, string exe)
        {
            var folder = Folder(ticket.Id);
            Write(Path.Combine(folder, "job.json"), ticket);
            // EPLAN may request interactive license selection. Do not suppress that dialog.
            var info = new ProcessStartInfo(exe, "/Variant:\"Electric P8\" /NoLoadWorkspace /Auto /NoSplash /Frame:0 " +
                ConversionWorkerAction.Name + " /JobId:" + ticket.Id)
            {
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = false
            };
            return Process.Start(info);
        }
    }
}
