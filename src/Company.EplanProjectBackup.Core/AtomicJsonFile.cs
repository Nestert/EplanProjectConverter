using System;
using System.IO;
using System.Text;

namespace Company.EplanProjectBackup.Core
{
    public enum SaveOutcome
    {
        Saved,
        Conflict
    }

    // BK-61/62: write to <path>.tmp, then replace; optional <path>.bak keeps the previous version.
    public sealed class AtomicJsonFile
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);
        private readonly string _path;
        private readonly bool _keepBackup;

        public AtomicJsonFile(string path, bool keepBackup)
        {
            _path = path;
            _keepBackup = keepBackup;
        }

        public string BackupPath
        {
            get { return _path + ".bak"; }
        }

        public string ReadAllText(out DateTime? lastWriteUtc)
        {
            if (!File.Exists(_path))
            {
                lastWriteUtc = null;
                return null;
            }

            lastWriteUtc = File.GetLastWriteTimeUtc(_path);
            return File.ReadAllText(_path, Utf8);
        }

        public DateTime? CurrentLastWriteUtc()
        {
            return File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : (DateTime?)null;
        }

        // Conflict when the file changed (or appeared) since expectedLastWriteUtc was read.
        public SaveOutcome Write(string text, DateTime? expectedLastWriteUtc, out DateTime newLastWriteUtc)
        {
            DateTime? current = File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : (DateTime?)null;
            if (current != expectedLastWriteUtc)
            {
                newLastWriteUtc = current ?? DateTime.MinValue;
                return SaveOutcome.Conflict;
            }

            Write(text);
            newLastWriteUtc = File.GetLastWriteTimeUtc(_path);
            if (current.HasValue && newLastWriteUtc <= current.Value)
            {
                // Two saves within one system clock tick (~15 ms) would keep the same stamp and hide a conflict.
                newLastWriteUtc = current.Value.AddTicks(1);
                File.SetLastWriteTimeUtc(_path, newLastWriteUtc);
            }

            return SaveOutcome.Saved;
        }

        // Without conflict detection: state and history belong to the scheduler of this EPLAN window.
        public void Write(string text)
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, text, Utf8);
            if (File.Exists(_path))
            {
                File.Replace(temporary, _path, _keepBackup ? BackupPath : null);
            }
            else
            {
                File.Move(temporary, _path);
            }
        }

        public bool RestoreBackup()
        {
            if (!File.Exists(BackupPath))
            {
                return false;
            }

            File.Copy(BackupPath, _path, true);
            return true;
        }
    }
}
