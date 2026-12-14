using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace Company.EplanProjectConverter.Core
{
    // The older platform only receives an EPJ and attachments. Never open the newer database there.
    public static class TransferPackage
    {
        public const string Marker = "CompanyPC1-";
        public const string FileName = "CompanyEplanTransfer1.zip";
        private const long Limit = 16L * 1024 * 1024 * 1024;

        public static void Create(string path, string project, string epj, string family, string name, string index)
        {
            CheckEpj(epj, family);
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("project.txt").Open(), Encoding.UTF8))
                {
                    writer.WriteLine(family);
                    writer.WriteLine(name);
                    writer.WriteLine(index);
                }
                zip.CreateEntryFromFile(epj, "project.epj", CompressionLevel.Fastest);
                CheckPath(project);
                foreach (var group in new[] { "DOC", "Images" })
                {
                    string folder = Path.Combine(project, group);
                    if (Directory.GetDirectories(project, group).Length > 0) AddTree(zip, folder, group);
                }
            }
            using (var check = ZipFile.OpenRead(path))
            {
                if (check.Entries.Count > 100000 || check.Entries.Sum(e => e.Length) > Limit || new FileInfo(path).Length > Limit)
                    throw new IOException("Для передачи допустимо до 100 000 записей и 16 ГиБ данных.");
            }
        }

        private static void CheckPath(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Нельзя передать ссылку на другой каталог или файл.");
        }

        private static void AddTree(ZipArchive zip, string path, string prefix)
        {
            CheckPath(path);
            foreach (var file in Directory.GetFiles(path))
            {
                CheckPath(file);
                zip.CreateEntryFromFile(file, prefix + "/" + Path.GetFileName(file), CompressionLevel.Fastest);
            }
            foreach (var folder in Directory.GetDirectories(path))
                AddTree(zip, folder, prefix + "/" + Path.GetFileName(folder));
        }

        private static void CheckEpj(string path, string family)
        {
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null, MaxCharactersInDocument = Limit }))
            {
                reader.MoveToContent();
                int count;
                if (reader.Name != "EplanPxfRoot" || reader.GetAttribute("Type") != "Project" ||
                    ConversionCoordinator.SourceFamily(reader.GetAttribute("Version")) != family ||
                    !int.TryParse(reader.GetAttribute("NumMainObjects"), out count) || count < 1)
                    throw new InvalidOperationException("Не подтверждена версия или структура проекта EPJ.");
            }
        }

        // Extract only the fixed stream, never use member names from the .zw1 as destination paths.
        public static void ReadPayload(string archive, string output)
        {
            using (var file = File.Open(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                CopyMember(archive, "DOC/" + FileName, file, Limit);
        }

        internal static void CopyMember(string archive, string member, Stream output, long limit)
        {
            if (archive.Contains("\"") || member.Contains("..") || member.Any(c =>
                !char.IsLetterOrDigit(c) && c != '.' && c != '_' && c != '/'))
                throw new IOException("Недопустимое имя файла.");
            string tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
            var start = new ProcessStartInfo(tar, "-xqOf \"" + archive + "\" " + member)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var process = Process.Start(start))
            {
                try
                {
                    process.BeginErrorReadLine();
                    long remaining = CopyLimited(process.StandardOutput.BaseStream, output, limit);
                    if (!process.WaitForExit(10000) || process.ExitCode != 0 || remaining == limit)
                        throw new IOException("Не удалось прочитать файл архива " + member);
                }
                finally { if (!process.HasExited) process.Kill(); }
            }
        }

        private static long CopyLimited(Stream input, Stream output, long remaining)
        {
            var buffer = new byte[81920];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
            {
                remaining -= read;
                if (remaining < 0) throw new IOException("Превышен лимит объёма данных для передачи.");
                output.Write(buffer, 0, read);
            }
            return remaining;
        }

        public static string Unpack(string zipPath, string destination, string family, string name, string hash)
        {
            return Unpack(zipPath, destination, family, name, hash, null);
        }

        public static string Unpack(string zipPath, string destination, string family, string name, string hash,
            string targetVersion)
        {
            if (ConversionCoordinator.Hash(zipPath) != hash)
                throw new IOException("Контрольная сумма данных для передачи не совпала.");
            if (Directory.Exists(destination)) throw new IOException("Рабочая папка уже существует.");
            Directory.CreateDirectory(destination);
            long remaining = Limit;
            string index = null;
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                if (zip.Entries.Count > 100000) throw new IOException("Слишком много файлов для передачи.");
                // Validate the hash-checked descriptor before extracting a potentially multi-gigabyte EPJ.
                if (zip.Entries.Count(e => e.FullName == "project.txt") != 1)
                    throw new IOException("Ожидается одно описание проекта для передачи.");
                foreach (var entry in zip.Entries.OrderByDescending(e => e.FullName == "project.txt"))
                {
                    string key = entry.FullName;
                    if ((key != "project.epj" && key != "project.txt" &&
                        !key.StartsWith("DOC/", StringComparison.Ordinal) && !key.StartsWith("Images/", StringComparison.Ordinal)) ||
                        !key.Split('/').All(ProjectFiles.ValidName) || entry.Length > remaining ||
                        (key == "project.txt" && entry.Length > 4096))
                        throw new IOException("Некорректный состав данных для передачи.");
                    string target = Path.GetFullPath(Path.Combine(destination, key));
                    if (!target.StartsWith(Path.GetFullPath(destination) + "\\", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Недопустимый путь вложения.");
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using (var input = entry.Open())
                    using (var output = File.Open(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        if (CopyLimited(input, output, entry.Length) != 0)
                            throw new IOException("Вложение прочитано не полностью.");
                    }
                    remaining -= entry.Length;
                    if (key == "project.txt")
                    {
                        var lines = File.ReadAllLines(target);
                        if (lines.Length != 3 || lines[0] != family || lines[1] != name || string.IsNullOrEmpty(lines[2]))
                            throw new InvalidOperationException("Данные для передачи относятся к другому проекту.");
                        index = lines[2];
                        TransferSummary.CheckTarget(index, targetVersion);
                    }
                }
            }
            CheckEpj(Path.Combine(destination, "project.epj"), family);
            return index;
        }
    }
}
