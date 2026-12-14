using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Company.EplanProjectConverter.Core
{
    public static class ConversionCoordinator
    {
        private static readonly string[] Families = { "2.9", "2023", "2025", "2026" };

        public static string Family(string version)
        {
            return Families.FirstOrDefault(f => version == f ||
                (version ?? "").StartsWith(f + ".", StringComparison.Ordinal));
        }

        public static bool Supports(string source, string target)
        {
            return Families.Contains(target) && SourceFamily(source) == source && source != null &&
                new Version(source.Contains(".") ? source : source + ".0") <
                new Version(target.Contains(".") ? target : target + ".0");
        }

        public static string SourceFamily(string version)
        {
            if (string.IsNullOrEmpty(version)) return null;
            Version parsed;
            if (!Version.TryParse(version.Contains(".") ? version : version + ".0", out parsed)) return null;
            if (parsed.Major == 2 && parsed.Minor >= 0 && parsed.Minor <= 9) return parsed.ToString(2);
            return parsed.Major >= 2022 && parsed.Major <= 2099 ? parsed.Major.ToString() : null;
        }

        public static bool CanImport(string source, string target)
        {
            return source == "2026" && (target == "2023" || target == "2025");
        }

        public static bool ValidRoute(string source, string target, bool prepare, bool transfer, bool current)
        {
            return ValidRoute(source, target, prepare, transfer, current, false);
        }

        public static bool ValidRoute(string source, string target, bool prepare, bool transfer, bool current, bool offline)
        {
            if (offline) return !prepare && !transfer && !current && source == "2026" && target == "2023";
            if (prepare) return !transfer && source == "2026" && target == source;
            if (transfer) return !current && CanImport(source, target);
            return Supports(source, target);
        }

        public static string[] AvailableVersions(string host, bool offline, Func<string[]> discover)
        {
            if (offline && host == "2023") return new[] { host };
            return discover();
        }

        public static void Validate(ConversionRequest request, string host, string[] installed)
        {
            if (request == null || !request.Direct && !ValidRoute(request.SourceVersion, request.TargetVersion,
                request.PrepareTransfer, request.TransferInput, request.CurrentProject, request.Offline))
                throw new InvalidOperationException("Недопустимое направление конвертации.");
            if (request.Offline && !string.IsNullOrEmpty(request.HelperFolder))
                throw new InvalidOperationException("Автономная конвертация исключает передачу архива помощнику.");
            if (request.WorkInDestination && (!request.Offline || host != "2023"))
                throw new InvalidOperationException("Временные файлы рядом с результатом доступны только для автономного импорта в 2023.");
            if (request.Direct && !installed.Contains("2026") && string.IsNullOrWhiteSpace(request.HelperFolder))
                throw new InvalidOperationException("Для чтения обычного архива нужен EPLAN 2026 на этом ПК или помощник через общую папку.");
            if (!installed.Contains(request.TargetVersion))
                throw new InvalidOperationException("Не найдена целевая установка EPLAN.");
            if (request.CurrentProject && (request.SourceVersion != host || !installed.Contains(host)))
                throw new InvalidOperationException("Текущий проект принадлежит другой версии EPLAN.");
            if (!IsAbsolute(request.SourcePath) ||
                !string.Equals(Path.GetExtension(request.SourcePath), request.CurrentProject ? ".elk" : ".zw1", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Укажите текущий проект или одну резервную копию .zw1.");
            ValidateDestination(request.Destination);
        }

        internal static void ValidateDestination(string destination)
        {
            if (!IsAbsolute(destination))
                throw new InvalidOperationException("Укажите полный путь к папке результата.");
            string folder = Path.GetFullPath(destination).TrimEnd('\\') + "\\";
            if (folder.IndexOf(".edb\\", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new InvalidOperationException("Нельзя сохранять результат в базе проекта EPLAN.");
        }

        public static bool IsAbsolute(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return false;
            var root = Path.GetPathRoot(path);
            return root.Length >= 3 && root[1] == ':' && char.IsLetter(root[0]) &&
                !path.Substring(2).Contains(":") && new DriveInfo(root).DriveType != DriveType.Network;
        }

        public static string Hash(string path)
        {
            using (var file = File.OpenRead(path))
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "");
        }
    }

    // A failure is terminal. Neither a successful process exit nor a nonempty .zw1 is sufficient.
    public sealed class Verification
    {
        private enum Step { Initial, Upgraded, Verified, Blocked }
        private Step _step;
        public bool Passed { get { return _step == Step.Verified; } }

        public void RecordUpgrade(IEnumerable<string> differences)
        {
            Advance(Step.Initial, Step.Upgraded, differences);
        }

        public void RecordRestore(IEnumerable<string> differences)
        {
            Advance(Step.Upgraded, Step.Verified, differences);
        }

        private void Advance(Step expected, Step next, IEnumerable<string> differences)
        {
            if (_step != expected)
                throw new InvalidOperationException("Нарушена последовательность проверки проекта.");
            _step = differences == null || differences.Any() ? Step.Blocked : next;
        }

        public void Cancel()
        {
            _step = Step.Blocked;
        }

        public void Publish(string archive, string destination, string expectedHash = null)
        {
            if (!Passed || !File.Exists(archive) || new FileInfo(archive).Length == 0)
                throw new InvalidOperationException("Архив не прошёл обе проверки.");
            if (File.Exists(destination)) throw new InvalidOperationException("Файл результата уже существует.");
            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(archive, temporary, false);
                if ((expectedHash ?? ConversionCoordinator.Hash(archive)) != ConversionCoordinator.Hash(temporary))
                    throw new IOException("Контрольная сумма копии архива не совпала.");
                File.Move(temporary, destination);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
