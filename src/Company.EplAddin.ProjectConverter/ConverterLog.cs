using System;
using System.IO;
using System.Text;
using Company.EplanProjectBackup.Core;

namespace Company.EplAddin.ProjectConverter
{
    internal static class ConverterLog
    {
        public static string DataDirectory
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Company", "EplanProjectConverter");
            }
        }

        public static void Info(string eventName, string details)
        {
            try
            {
                var now = SystemClock.Kernel().LocalNow;
                var directory = Path.Combine(DataDirectory, "logs");
                Directory.CreateDirectory(directory);
                string file;
                using (var process = System.Diagnostics.Process.GetCurrentProcess())
                {
                    file = Path.Combine(directory, now.ToString("yyyyMMdd") + "-" + process.Id + ".log");
                }
                string line = now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + eventName + " " + details;
                File.AppendAllText(file, line.Replace('\r', ' ').Replace('\n', ' ') + "\r\n", Encoding.UTF8);
            }
            catch (Exception)
            {
                // A logging failure must never interrupt conversion or host startup.
            }
        }
    }
}
