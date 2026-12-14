using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Company.EplanProjectConverter.Core
{
    // Only fixed filenames and content digests cross the trusted folder. Never accept paths or commands.
    public sealed class DirectExchange
    {
        private readonly string _path;
        private readonly string _response;
        public string InputHash { get; private set; }
        private const string Prefix = "EPC12-";
        private const long Limit = 16L * 1024 * 1024 * 1024;

        public static bool IsDigest(string hash)
        {
            return hash != null && hash.Length == 64 && hash.All(Uri.IsHexDigit);
        }

        private DirectExchange(string folder, string id, string hash)
        {
            if (!Regex.IsMatch(id, @"\A[0-9a-f]{32}\z") || !IsDigest(hash)) throw new IOException("Неверная заявка.");
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder) || !Directory.Exists(folder) ||
                (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0 ||
                (Path.GetFullPath(folder).TrimEnd('\\') + "\\").IndexOf(".edb\\", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new IOException("Укажите выделенную доверенную папку обмена вне проекта.");
            InputHash = hash;
            _path = Path.Combine(folder, Prefix + id + "-" + hash);
            // Keep the correlation key short on legacy Windows paths. File hashes remain full SHA-256.
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] key = sha.ComputeHash(System.Text.Encoding.ASCII.GetBytes(id + hash));
                _response = Path.Combine(folder, Prefix + BitConverter.ToString(key, 0, 16).Replace("-", ""));
            }
            if (Path.GetFullPath(_response).Length + 71 >= 260 ||
                Path.GetFullPath(_path).Length + 8 >= 260)
                throw new IOException("Укажите более короткий путь к общей папке.");
        }

        public static DirectExchange Send(string folder, string id, string input, string hash)
        {
            var item = new DirectExchange(folder, id, hash);
            Publish(input, item._path + ".request", hash);
            return item;
        }

        private static void CopyChecked(string source, string destination, string hash)
        {
            var file = new FileInfo(source);
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length < 1 || file.Length > Limit)
                throw new IOException("Некорректный файл обмена или превышен предел 16 ГиБ.");
            using (var input = file.OpenRead())
            using (var output = File.Open(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                input.CopyTo(output);
            if (ConversionCoordinator.Hash(destination) != hash) throw new IOException("Данные при передаче изменились.");
        }

        private static void Publish(string source, string destination, string hash)
        {
            string temp = Path.Combine(Path.GetDirectoryName(destination), Prefix + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                CopyChecked(source, temp, hash);
                File.Move(temp, destination);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public static DirectExchange Claim(string folder)
        {
            foreach (string file in Directory.EnumerateFiles(folder, Prefix + "*.request"))
            {
                var match = Regex.Match(Path.GetFileName(file), @"\AEPC12-([0-9a-f]{32})-([A-F0-9]{64})\.request\z");
                if (!match.Success || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
                var item = new DirectExchange(folder, match.Groups[1].Value, match.Groups[2].Value);
                try { File.Move(file, item._path + ".claimed"); }
                catch (FileNotFoundException) { continue; }
                return item;
            }
            return null;
        }

        public bool Active { get { return File.Exists(_path + ".claimed"); } }
        public void ReadInput(string destination) { CopyChecked(_path + ".claimed", destination, InputHash); }

        public void Reply(string payload, string hash)
        {
            if (!IsDigest(hash)) throw new IOException("Отсутствует контрольная сумма ответа.");
            if (!Active) return;
            string path = _response + "-" + hash + ".reply";
            Publish(payload, path, hash);
            if (!Active && File.Exists(path)) File.Delete(path);
        }

        public void Fail()
        {
            if (!Active) return;
            using (File.Open(_path + ".failed", FileMode.CreateNew, FileAccess.Write)) { }
        }

        private string[] Replies()
        {
            return Directory.GetFiles(Path.GetDirectoryName(_path), Path.GetFileName(_response) + "-*.reply")
                .Where(f => f.Length == _response.Length + 71 && IsDigest(f.Substring(_response.Length + 1, 64))).ToArray();
        }

        public string Receive(string destination)
        {
            if (File.Exists(_path + ".failed"))
                throw new IOException("Помощник EPLAN 2026 не смог прочитать архив. Проверьте его журнал и лицензию.");
            var files = Replies();
            if (files.Length == 0) return null;
            if (files.Length != 1 || !Active) throw new IOException("Получен неоднозначный ответ помощника.");
            string hash = files[0].Substring(_response.Length + 1, 64);
            CopyChecked(files[0], destination, hash);
            return hash;
        }

        public void Cleanup()
        {
            foreach (string suffix in new[] { ".request", ".claimed", ".failed" })
                if (File.Exists(_path + suffix)) File.Delete(_path + suffix);
            foreach (var path in Replies()) File.Delete(path);
        }
    }
}
