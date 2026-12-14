using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    public static class ProjectFiles
    {
        public static void VerifyOrdinaryBackup(string input, WorkerTicket job)
        {
            if (job.InputHash != ConversionCoordinator.Hash(input))
                throw new IOException("Входной архив изменился.");
            var xml = ReadDescriptor(input);
            if (ArchiveFamily(xml) != "2026" || ProjectName(xml) != job.ProjectName || TransferHash(xml) != null)
                throw new InvalidOperationException("Ожидалась обычная резервная копия EPLAN 2026.");
        }

        // EPLAN .zw1 may be 7z. Read only the small backup descriptor to stdout.
        public static string ReadArchiveFamily(string path)
        {
            return ArchiveFamily(ReadDescriptor(path));
        }

        public static string ReadDescriptor(string path)
        {
            if (!ConversionCoordinator.IsAbsolute(path)) throw new InvalidOperationException("Для обработки выберите локальный архив.");
            string tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
            if (!File.Exists(tar)) throw new InvalidOperationException("Для чтения версии .zw1 нужен системный tar.exe.");
            path = Path.GetFullPath(path);
            if (!File.Exists(path) || path.Contains("\"") || !path.EndsWith(".zw1", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Не найден архив .zw1.");
            foreach (var file in new[] { "A_BAKINFO.XML", "_BAKINFO.XML" })
            {
                var start = new ProcessStartInfo(tar, "-xqOf \"" + path + "\" " + file)
                {
                    CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
                    RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
                };
                using (var process = Process.Start(start))
                {
                    process.BeginErrorReadLine();
                    var buffer = new char[65537];
                    var read = process.StandardOutput.ReadBlockAsync(buffer, 0, buffer.Length);
                    if (!read.Wait(TimeSpan.FromMinutes(2)) || read.Result == buffer.Length || !process.WaitForExit(5000))
                    {
                        if (!process.HasExited) process.Kill();
                        throw new InvalidOperationException("Не удалось безопасно прочитать описание архива.");
                    }
                    if (process.ExitCode == 0 && read.Result > 0)
                        return new string(buffer, 0, read.Result);
                }
            }
            throw new InvalidOperationException("Не удалось определить версию архива. Проверьте целостность файла .zw1.");
        }

        private static XElement Descriptor(string xml)
        {
            using (var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF')),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536 }))
            {
                var root = XElement.Load(reader);
                if (root.Name != "prj") throw new InvalidOperationException("Неизвестный формат резервной копии EPLAN.");
                return root;
            }
        }

        public static string ProjectName(string xml)
        {
            string name = (string)Descriptor(xml).Attribute("name");
            if (!ValidName(name)) throw new InvalidOperationException("Некорректное имя проекта в архиве.");
            return name;
        }

        public static bool ValidName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                name.TrimEnd(' ', '.') == name && !System.Text.RegularExpressions.Regex.IsMatch(name,
                    @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        public static string ProductVersion(string xml)
        {
            string value = (string)Descriptor(xml).Elements("prodversion").SingleOrDefault();
            if (ConversionCoordinator.SourceFamily(value == null ? null : value.Trim()) == null)
                throw new InvalidOperationException("Неизвестная версия резервной копии EPLAN.");
            return value.Trim();
        }

        public static string TransferHash(string xml)
        {
            foreach (var comment in Descriptor(xml).Elements("comment"))
            {
                string value = comment.Value.Trim();
                if (!value.StartsWith(TransferPackage.Marker, StringComparison.Ordinal)) continue;
                string hash = value.Substring(TransferPackage.Marker.Length);
                if (hash.Length == 64 && hash.All(Uri.IsHexDigit)) return hash.ToUpperInvariant();
            }
            return null;
        }

        public static string ArchiveFamily(string xml)
        {
            return ConversionCoordinator.SourceFamily(ProductVersion(xml));
        }

        public static void CopyAttachments(string source, string destination)
        {
            CheckDirectory(source);
            CheckDirectory(destination);
            foreach (var group in new[] { "DOC", "Images" })
            {
                var folder = Path.Combine(source, group);
                if (Directory.GetDirectories(source, group).Length > 0) CopyTree(folder, Path.Combine(destination, group));
            }
        }

        private static void CheckDirectory(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Ссылка в каталоге проекта. Копирование остановлено.");
        }

        private static void CopyTree(string source, string destination)
        {
            CheckDirectory(source);
            Directory.CreateDirectory(destination);
            CheckDirectory(destination);
            foreach (string file in Directory.GetFiles(source))
            {
                CheckDirectory(file);
                string target = Path.Combine(destination, Path.GetFileName(file));
                if (File.Exists(target)) CheckDirectory(target);
                else File.Copy(file, target, false);
                if (ConversionCoordinator.Hash(file) != ConversionCoordinator.Hash(target))
                    throw new InvalidOperationException("Не совпадает вложение " + Path.GetFileName(file));
            }
            foreach (string child in Directory.GetDirectories(source))
                CopyTree(child, Path.Combine(destination, Path.GetFileName(child)));
        }
    }
}
