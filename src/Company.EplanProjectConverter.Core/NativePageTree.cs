using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    // Build one page at a time. Parent (401) controls nesting. Owner (402) binds
    // a placement to the page and prevents a cross-page reference from moving it.
    internal sealed class NativePageTree
    {
        private readonly NativeBackup _backup;
        private readonly XElement[] _roots;
        private readonly ILookup<string, NativeObject> _children;
        private readonly Dictionary<string, NativeRecord> _blocks;
        private readonly Dictionary<string, NativeObject> _images;
        private readonly HashSet<string> _pending;
        private readonly HashSet<string> _written = new HashSet<string>();
        private readonly HashSet<string> _writing = new HashSet<string>();
        private readonly HashSet<string> _files;
        private readonly CancellationToken _token;
        private readonly Action<string> _pageProgress;

        internal static int Id(NativeObject item)
        {
            return int.Parse(item.Key.Substring(item.Key.IndexOf('/') + 1), System.Globalization.CultureInfo.InvariantCulture);
        }

        internal NativePageTree(NativeBackup backup, bool forms = false, HashSet<string> files = null,
            CancellationToken token = default(CancellationToken), Action<string> pageProgress = null)
        {
            _token = token;
            _pageProgress = pageProgress;
            _backup = backup;
            _files = files ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _roots = forms ? backup.Forms : backup.Pages;
            var owners = new HashSet<string>(_roots.Select(r => (string)r.Attribute("A1")));
            if (owners.Count != _roots.Length) throw new InvalidDataException("Повтор страницы или формы.");
            // The native table order takes precedence over the ID within a table.
            var entries = new[] { backup.Instances, backup.Functions, backup.InterruptionPoints,
                    backup.Potentials, backup.PlaceholderTexts }
                .SelectMany(table => table.Where(item => item.Owner != null &&
                    (forms ? item.Owner.StartsWith("21/", StringComparison.Ordinal) ||
                    item.Owner.StartsWith("51/", StringComparison.Ordinal) || item.IsFormPlacement :
                    item.Owner.StartsWith("4/", StringComparison.Ordinal))).OrderBy(Id)).ToArray();
            if (entries.Any(item => !owners.Contains(item.Owner))) throw new InvalidDataException("Не найден владелец размещения.");
            _pending = new HashSet<string>(entries.Select(item => item.Key));
            if (_pending.Count != entries.Length) throw new InvalidDataException("Повтор объекта страницы.");
            _children = entries.ToLookup(item => item.Parent);
            _blocks = forms ? new Dictionary<string, NativeRecord>() : backup.Blocks.ToDictionary(row => "5/" + row.Id);
            _images = backup.Geometry.Where(item => item.Kind == 161 &&
                item.Fields.Any(f => f.Code == 65 && f.Values.Cast<string>().Any(k => _blocks.ContainsKey(k) || _pending.Contains(k))))
                .ToDictionary(item => item.Key);
        }

        internal IEnumerable<XElement> Read()
        {
            return Read(null);
        }

        // Production can flush each dependency immediately, even for a page
        // with millions of drawing elements. Tests can still read whole trees.
        internal void WriteTo(XmlWriter writer)
        {
            foreach (var unused in Read(writer)) { }
        }

        private IEnumerable<XElement> Read(XmlWriter writer)
        {
            int number = 0;
            foreach (var page in _roots)
            {
                _token.ThrowIfCancellationRequested();
                if (_pageProgress != null) _pageProgress("Страница " + (++number) + " из " + _roots.Length);
                var root = new XElement(page);
                if (writer != null) NativePxfWriter.Open(writer, root);
                Append(root, (string)root.Attribute("A1"), 0, writer);
                if (writer != null) writer.WriteEndElement();
                else yield return root;
            }
            if (_pending.Count != 0) throw new InvalidDataException("Есть размещения без родителя на странице.");
            if (_written.Count != _blocks.Count + _images.Count)
                throw new InvalidDataException("Остались неразмещённые графические блоки.");
        }

        private void Append(XElement parent, string owner, int depth, XmlWriter writer)
        {
            if (depth > 128) throw new InvalidDataException("Слишком много уровней размещения.");
            foreach (var obj in _children[(string)parent.Attribute("A1")])
            {
                _token.ThrowIfCancellationRequested();
                if (!_pending.Remove(obj.Key) || obj.Owner != owner)
                    throw new InvalidDataException("Неоднозначная привязка объекта " + obj.Key);
                var item = NativeObjectPxf.Encode(obj);
                Dependencies(parent, item, depth, writer);
                if (writer == null) parent.Add(item);
                else NativePxfWriter.Open(writer, item);
                Append(item, owner, depth + 1, writer);
                if (writer != null) writer.WriteEndElement();
                if (obj.Kind == 91) Image(parent, (string)item.Attribute("A1671"), writer);
            }
        }

        private void Dependencies(XElement parent, XElement item, int depth, XmlWriter writer)
        {
            foreach (var link in item.DescendantsAndSelf().Attributes("R9"))
            {
                string key = link.Value;
                if (!key.StartsWith("5/", StringComparison.Ordinal) && !key.StartsWith("161/", StringComparison.Ordinal))
                    continue;
                if (_written.Contains(key)) continue;
                if (depth > 128 || !_writing.Add(key)) throw new InvalidDataException("Цикл графических блоков " + key);
                NativeRecord row;
                NativeObject obj;
                if (_blocks.TryGetValue(key, out row)) obj = NativeObject.Decode(row);
                else if (!_images.TryGetValue(key, out obj)) throw new InvalidDataException("Не найден блок " + key);
                var block = NativeObjectPxf.Encode(obj);
                Dependencies(parent, block, depth + 1, writer);
                foreach (var picture in block.Descendants("S91x5"))
                {
                    if (picture.Attribute("R9") == null) Image(parent, (string)picture.Attribute("A1671"), writer);
                }
                if (writer == null) parent.Add(block);
                else block.WriteTo(writer);
                _writing.Remove(key);
                _written.Add(key);
            }
        }

        private void Image(XElement parent, string path, XmlWriter writer)
        {
            if (string.IsNullOrEmpty(path)) return;
            string relative;
            if (path.StartsWith("$(IMG)\\", StringComparison.OrdinalIgnoreCase)) relative = path.Substring(7);
            else if (path.StartsWith("$IMG\\", StringComparison.OrdinalIgnoreCase)) relative = path.Substring(5);
            else if (path.StartsWith("$(MD_IMG)\\", StringComparison.OrdinalIgnoreCase))
            {
                // Unarchived master data remains an external A1671 reference.
                // Never substitute a project file which merely shares its name.
                relative = _backup.Data.MasterImage(path, true);
                if (relative == null) return;
                path = "$(IMG)\\" + relative.Replace('/', '\\');
            }
            else throw new InvalidDataException("Изображение вне архива " + path);
            string name = "Images/" + relative.Replace('\\', '/');
            if (!_files.Add(name)) return;
            byte[] bytes = _backup.Data.Read(name, 64 << 20);
            const string digits = "0123456789abcdef";
            var hex = new char[bytes.Length * 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                hex[2 * i] = digits[bytes[i] >> 4];
                hex[2 * i + 1] = digits[bytes[i] & 15];
            }
            var file = new XElement("ExternalFile", new XAttribute("Path", path), new XAttribute("Coding", "Hex"),
                new XAttribute("Modification", _backup.Data.Modified(name)), new string(hex));
            if (writer == null) parent.Add(file);
            else file.WriteTo(writer);
        }
    }
}
