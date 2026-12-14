using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Company.EplanProjectConverter.Core
{
    // bsdtar converts the input archive to an uncompressed PAX stream on stdout.
    // No paths from the archive are passed to the shell or extracted to disk.
    public sealed class NativeArchive
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly Dictionary<string, byte[]> _files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> _modified = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        private NativeArchive() { }

        public IEnumerable<string> Names { get { return _files.Keys; } }

        internal byte[] Read(string name, int limit = 256 << 20)
        {
            byte[] data;
            if (!_files.TryGetValue(name, out data) || data.Length > limit)
                throw new InvalidDataException("Отсутствует файл или превышен его размер: " + name);
            return data;
        }

        // Master-data images are keyed by their original, case-sensitive macro directory.
        // The project may also contain a different file of the same name at the Images root.
        public string MasterImage(string path, bool allowExternal = false)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith(@"$(MD_IMG)\", StringComparison.OrdinalIgnoreCase) ||
                !path.Substring(10).Split('\\').All(ProjectFiles.ValidName))
                throw new InvalidDataException("Неверный путь изображения мастер-данных.");
            int separator = path.LastIndexOf('\\');
            uint hash = 0;
            foreach (byte value in Encoding.Unicode.GetBytes(path.Substring(0, separator)))
                hash = unchecked(hash * 16777619u ^ value);
            string suffix = hash.ToString("x8", CultureInfo.InvariantCulture) + "/" + path.Substring(separator + 1);
            string normal = "Images/" + suffix;
            string alternate = "Images/M" + suffix;
            if (allowExternal && !_files.ContainsKey(normal) && !_files.ContainsKey(alternate))
                return null;
            if (_files.ContainsKey(normal) == _files.ContainsKey(alternate))
                throw new InvalidDataException("Нет однозначного изображения мастер-данных " + path);
            return _files.ContainsKey(normal) ? suffix : "M" + suffix;
        }

        public long Modified(string name) { return _modified[name]; }

        internal static NativeArchive Open(string path, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!ConversionCoordinator.IsAbsolute(path) || path.Contains("\"") ||
                !path.EndsWith(".zw1", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Нужен локальный архив ZW1.");
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tar.exe"),
                "-c --format=pax -f - \"@" + Path.GetFullPath(path) + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, RedirectStandardInput = true
            };
            using (var process = Process.Start(start))
            {
                Task<NativeArchive> read = null;
                try
                {
                    process.StandardInput.Close();
                    process.BeginErrorReadLine();
                    var input = process.StandardOutput.BaseStream;
                    read = Task.Run(() => Parse(input));
                    if (Task.WaitAny(new Task[] { read }, 300000, token) < 0)
                        throw new InvalidDataException("Превышено время чтения архива.");
                    var archive = read.GetAwaiter().GetResult();
                    if (!process.WaitForExit(5000) || process.ExitCode != 0)
                        throw new InvalidDataException("Ошибка при чтении архива ZW1.");
                    return archive;
                }
                finally
                {
                    // Only our private tar child owns the write end of this pipe. Await
                    // its exit and observe the reader before allowing job cleanup.
                    if (!process.HasExited)
                    {
                        process.Kill();
                        if (!process.WaitForExit(5000)) throw new IOException("Не удалось остановить чтение архива.");
                    }
                    if (read != null)
                    {
                        try { read.Wait(); }
                        catch (AggregateException) { /* Original failure or cancellation is propagated above. */ }
                    }
                }
            }
        }

        private static void Require(bool valid)
        {
            if (!valid) throw new InvalidDataException("Неверный формат или превышен размер содержимого ZW1.");
        }

        private static byte[] Take(Stream stream, int length)
        {
            var bytes = new byte[length];
            for (int offset = 0; offset < length; )
            {
                int read = stream.Read(bytes, offset, length - offset);
                Require(read > 0);
                offset += read;
            }
            return bytes;
        }

        private static string Field(byte[] data, int offset, int length)
        {
            int end = Array.IndexOf(data, (byte)0, offset, length);
            return Utf8.GetString(data, offset, end < 0 ? length : end - offset);
        }

        private static long Octal(byte[] data, int offset, int length)
        {
            var field = Field(data, offset, length).Trim(' ');
            Require(field.Length > 0 && field.All(c => c >= '0' && c <= '7'));
            return Convert.ToInt64(field, 8);
        }

        private static string ExtendedPath(byte[] data)
        {
            string path = null;
            for (int p = 0; p < data.Length; )
            {
                int split = Array.IndexOf(data, (byte)' ', p);
                Require(split > p && split - p < 8);
                int length;
                Require(int.TryParse(Utf8.GetString(data, p, split - p), NumberStyles.None,
                    CultureInfo.InvariantCulture, out length) && length <= data.Length - p && p + length > split + 2);
                Require(data[p + length - 1] == 10);
                string field = Utf8.GetString(data, split + 1, p + length - split - 2);
                int equal = field.IndexOf('=');
                Require(equal > 0);
                switch (field.Substring(0, equal))
                {
                    case "path":
                        Require(path == null);
                        path = field.Substring(equal + 1);
                        break;
                    case "mtime": case "atime": case "ctime": case "creationtime": case "LIBARCHIVE.creationtime":
                        break;
                    default: throw new InvalidDataException("Неизвестное расширение заголовка PAX.");
                }
                p += length;
            }
            return path;
        }

        public static NativeArchive Parse(Stream stream)
        {
            var result = new NativeArchive();
            long budget = 1024L << 20;
            string path = null;
            bool extended = false;
            for (int index = 0; index < 100000; index++)
            {
                byte[] header = Take(stream, 512);
                if (header.All(b => b == 0))
                {
                    Require(!extended && Take(stream, 512).All(b => b == 0));
                    int value;
                    int padding = 0;
                    while ((value = stream.ReadByte()) != -1) Require(value == 0 && ++padding < 65536);
                    return result;
                }
                Require(Field(header, 257, 6) == "ustar");
                long checksum = Octal(header, 148, 8);
                for (int i = 148; i < 156; i++) header[i] = 32;
                Require(header.Sum(b => (int)b) == checksum);
                long size = Octal(header, 124, 12);
                Require(size <= (256 << 20) && (budget -= size) >= 0);
                int type = header[156];
                if (type == 'x')
                {
                    Require(!extended && size < 65536);
                    path = ExtendedPath(Take(stream, (int)size));
                    extended = true;
                }
                else
                {
                    Require(type == 0 || type == '0' || type == '5');
                    if (path == null)
                    {
                        string prefix = Field(header, 345, 155);
                        path = (prefix == "" ? "" : prefix + "/") + Field(header, 0, 100);
                    }
                    path = path.Replace('\\', '/');
                    if (type == '5') path = path.TrimEnd('/');
                    Require(path.Length <= 4096 && path.Split('/').All(part =>
                        part.Length > 0 && !part.EndsWith(".", StringComparison.Ordinal) &&
                        !part.EndsWith(" ", StringComparison.Ordinal) && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0));
                    if (type == '5') Require(size == 0);
                    else
                    {
                        Require(!result._files.ContainsKey(path));
                        result._modified.Add(path, Octal(header, 136, 12));
                        result._files.Add(path, Take(stream, (int)size));
                    }
                    extended = false;
                    path = null;
                }
                Take(stream, (512 - (int)size % 512) % 512);
            }
            throw new InvalidDataException("Превышено число файлов ZW1.");
        }
    }
}
