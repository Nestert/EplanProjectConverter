using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Company.EplanProjectConverter.Core
{
    public enum SnapshotSection
    {
        Project, Pages, Functions, Terminals, Connections, Articles, MasterData, Layout3D, Documents, Images
    }

    // An empty section can only pass after a successful enumeration. Never serialize raw property values.
    public sealed class ProjectSnapshot
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        internal static readonly SnapshotSection[] Sections = (SnapshotSection[])Enum.GetValues(typeof(SnapshotSection));
        internal readonly Dictionary<SnapshotSection, string> Errors = new Dictionary<SnapshotSection, string>();
        internal readonly List<string> Rows = new List<string>();

        private readonly SortedSet<string> _localPoints = new SortedSet<string>(StringComparer.Ordinal);
        private readonly SortedSet<string> _otherPoints = new SortedSet<string>(StringComparer.Ordinal);

        public string[] RoutePointIssues { get { return _localPoints.Concat(_otherPoints).ToArray(); } }

        public void UnresolvedRoutePoint(string connection, bool start, string device, bool local, int count)
        {
            string label = connection + " · " + (start ? "начало" : "конец") + " · " + device;
            string text = label + (local ? " · локальных точек — " : " · точек изделия — ") + count;
            // The finder can also return the same route through its schematic connection.
            if ((local ? _localPoints : _otherPoints).Add(text))
                Add("Привязка точки 3D", label, connection, start, device, local, count);
        }

        public ProjectSnapshot()
        {
            foreach (var section in Sections) Errors.Add(section, "нет данных");
        }

        public void Read(SnapshotSection section, Action read)
        {
            if (Diagnostics != null) Diagnostics(section.ToString());
            int count = Rows.Count;
            try
            {
                read();
                if (section == SnapshotSection.Project && count == Rows.Count) throw new InvalidDataException();
                Errors.Remove(section);
            }
            catch (Exception ex)
            {
                Errors[section] = ex.GetType().Name;
                if (Diagnostics != null) Diagnostics(section + " " + ex.GetType().Name + " " + ex.StackTrace);
            }
        }

        public Action<string> Diagnostics { get; set; }

        public static string PageIndex(IEnumerable<string> names)
        {
            return Digest(names.OrderBy(n => n, StringComparer.Ordinal).Cast<object>().ToArray());
        }

        public void Add(string group, string label, params object[] values)
        {
            string key = group + " · " + label;
            string brief = new string(key.Take(160).Select(c => char.IsControl(c) || char.IsSurrogate(c) ? ' ' : c).ToArray());
            Rows.Add(brief + "\t" + Digest(new object[] { group, label }.Concat(values).ToArray()));
        }

        // Length-prefixed fields avoid separator collisions. Preserve null, empty and every language independently.
        public static string Digest(params object[] values)
        {
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer, Utf8))
            using (var sha = SHA256.Create())
            {
                foreach (var value in values)
                {
                    writer.Write(value != null);
                    if (value == null) continue;
                    var type = value.GetType();
                    if (!(value is string) && !type.IsPrimitive && !type.IsEnum && !(value is decimal))
                        throw new NotSupportedException(type.FullName);
                    writer.Write((byte)Type.GetTypeCode(type));
                    writer.Write(value is double || value is float
                        ? ((IFormattable)value).ToString("R", CultureInfo.InvariantCulture)
                        : Convert.ToString(value, CultureInfo.InvariantCulture));
                }
                writer.Flush();
                buffer.Position = 0;
                return Convert.ToBase64String(sha.ComputeHash(buffer));
            }
        }

        public void AddFiles(string group, string directory)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory)) throw new InvalidDataException();
            string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var parent = Directory.GetParent(root.TrimEnd('\\'));
            if (parent == null) throw new InvalidDataException();
            CheckDirectory(parent.FullName);
            try { CheckDirectory(root); }
            catch (DirectoryNotFoundException) { CheckDirectory(parent.FullName); return; }
            catch (FileNotFoundException) { CheckDirectory(parent.FullName); return; }
            ScanDirectory(group, root, root);
        }

        private static void CheckDirectory(string directory)
        {
            var flags = File.GetAttributes(directory);
            if ((flags & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory)
                throw new IOException();
        }

        private void ScanDirectory(string group, string root, string directory)
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                var flags = File.GetAttributes(path);
                if ((flags & FileAttributes.ReparsePoint) != 0) throw new IOException();
                if ((flags & FileAttributes.Directory) != 0) ScanDirectory(group, root, path);
                else
                {
                    using (var file = File.OpenRead(path))
                    using (var sha = SHA256.Create())
                        Add(group, path.Substring(root.Length), Convert.ToBase64String(sha.ComputeHash(file)));
                }
            }
        }
    }
}
