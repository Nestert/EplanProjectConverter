using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    // IDs, continuations and block references are local to one library.
    public sealed class NativeSymbolLibrary
    {
        private readonly NativeArchive _archive;
        private readonly string _path;
        private readonly NativeRecordReader _reader;

        public string Name { get; private set; }
        public XElement Header { get; private set; }
        public int DetachedVariants { get; private set; }
        public int DetachedInstances { get; private set; }
        public int DetachedBlocks { get; private set; }

        internal NativeSymbolLibrary(NativeArchive archive, string name)
        {
            Name = name;
            _archive = archive;
            _path = name + ".sdb/";
            var lines = new UnicodeEncoding(false, true, true).GetString(archive.Read(name + ".slk", 65536))
                .TrimStart('\ufeff').Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length != 2 || lines[1] != "1.2" ||
                !string.Equals(lines[0], name + ".sdb", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Неизвестная версия библиотеки " + name);
            string large = _path + "XBlob.eod";
            _reader = new NativeRecordReader(archive.Read(_path + "Blob.eod"),
                archive.Names.Contains(large, StringComparer.OrdinalIgnoreCase) ? archive.Read(large) : new byte[1]);
            var header = Read("SymbolBib").Single();
            if (header.Kind != 46) throw new InvalidDataException("Неизвестный заголовок библиотеки " + name);
            Header = Encode(header);
        }

        internal int SymbolCount()
        {
            return Read("Symbol").Count();
        }

        private IEnumerable<NativeRecord> Read(string table)
        {
            var index = _archive.Read(_path + table + ".eox");
            return _reader.Read("Symbol/" + table, index, _archive.Read(_path + table + ".eod"));
        }

        private static int Parent(NativeRecord row, int kind)
        {
            if (row.Header.Length < 33 || NativeRecordReader.Big(row.Header, 24, 2) != kind)
                throw new InvalidDataException("Неверный родитель в библиотеке символов.");
            return NativeRecordReader.Big(row.Header, 26, 4);
        }

        // The library omits the default value. Explicit zero rotation signifies layer
        // inheritance by default. Explicit inheritance (-16002) signifies zero by default.
        private static bool LegacyText(IEnumerable<NativeRecord> variants)
        {
            foreach (var row in variants)
            {
                var children = NativeObject.Decode(row).Fields.Where(f => f.Code == 5).Select(f => f.Child);
                foreach (var format in children.SelectMany(c => c.Fields).Where(f => f.Code == 505))
                {
                    foreach (var field in format.Child.Fields)
                    {
                        if (field.Code == 962)
                        {
                            double rotation = BitConverter.ToDouble((byte[])field.Values.Single(), 0);
                            if (rotation == 0 || rotation == -16002) return rotation != 0;
                        }
                        if (field.Code == 966)
                        {
                            int alignment = (int)field.Values.Single();
                            if (alignment == 7 || alignment == 0) return alignment == 0;
                        }
                    }
                }
            }
            return true;
        }

        private XElement Encode(NativeRecord row, bool legacyText = false)
        {
            try
            {
                var obj = NativeObject.Decode(row);
                if (row.Kind == 45 && obj.Fields.Where(f => f.Code == 821).SelectMany(f => f.Values).SingleOrDefault()
                    as string != "20/" + Parent(row, 20))
                    throw new InvalidDataException("Несовпадение родителя варианта.");
                if (row.Header.Length == 33 && obj.Parent != "45/" + Parent(row, 45))
                    throw new InvalidDataException("Несовпадение родителя графики.");
                return NativeObjectPxf.EncodeSymbol(obj, legacyText);
            }
            catch (InvalidDataException error)
            {
                throw new InvalidDataException(Name + " " + row.Kind + "/" + row.Id + " " + error.Message, error);
            }
        }

        // Some legacy libraries retain blocks from deleted placements. The native
        // exporter omits them. Never discard a block with a live back-reference.
        public static bool HasMissingPlacements(XElement block, ISet<string> instances)
        {
            var owners = (string)block.Attribute("A65");
            if (block.Name != "O5" || string.IsNullOrEmpty(owners) ||
                block.DescendantsAndSelf().Attributes("R9").Any()) return false;
            foreach (var key in owners.Split(';'))
            {
                int id;
                if (!key.StartsWith("144/", StringComparison.Ordinal) ||
                    !int.TryParse(key.Substring(4), System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out id) ||
                    id <= 0 || key != "144/" + id || instances.Contains(key)) return false;
            }
            return true;
        }

        private void AppendBlock(XElement parent, string key, Dictionary<string, NativeRecord> blocks,
            HashSet<string> written, HashSet<string> visiting, bool legacyText)
        {
            if (written.Contains(key)) return;
            NativeRecord row;
            if (!blocks.TryGetValue(key, out row))
                throw new InvalidDataException("Не найден блок символа " + key);
            if (visiting.Count >= 128 || !visiting.Add(key))
                throw new InvalidDataException("Цикл блоков символа " + key);
            var block = Encode(row, legacyText);
            foreach (var link in block.DescendantsAndSelf().Attributes("R9"))
                AppendBlock(parent, link.Value, blocks, written, visiting, legacyText);
            visiting.Remove(key);
            parent.Add(block);
            written.Add(key);
        }

        // Stream a single definition with all of its variants. Never materialize an entire XML library.
        public IEnumerable<XElement> Symbols()
        {
            var symbols = Read("Symbol").OrderBy(r => NativeRecordReader.Big(r.Header, 24, 2)).ToArray();
            var variants = Read("Variant").ToLookup(r => Parent(r, 20));
            var drawings = Read("Instance").ToLookup(r => Parent(r, 45));
            var blocks = Read("Block").ToDictionary(r => r.Kind + "/" + r.Id);
            var written = new HashSet<string>();
            var visiting = new HashSet<string>();
            var ids = new HashSet<int>(symbols.Select(s => s.Id));
            var active = new HashSet<int>(variants.Where(g => ids.Contains(g.Key)).SelectMany(g => g).Select(r => r.Id));
            DetachedVariants = variants.Where(g => !ids.Contains(g.Key)).Sum(g => g.Count());
            DetachedInstances = drawings.Where(g => !active.Contains(g.Key)).Sum(g => g.Count());
            bool legacyText = LegacyText(variants.SelectMany(group => group).Where(row => active.Contains(row.Id)));
            int previous = -1;
            foreach (var symbol in symbols)
            {
                var tree = Encode(symbol);
                int number = NativeRecordReader.Big(symbol.Header, 24, 2);
                if (symbol.Kind != 20 || number <= previous || number != (int)tree.Attribute("A242"))
                    throw new InvalidDataException("Неоднозначный номер символа " + symbol.Id);
                previous = number;
                int last = -1;
                foreach (var variant in variants[symbol.Id].OrderBy(r => r.Header[30]))
                {
                    var node = Encode(variant, legacyText);
                    if (variant.Kind != 45 || variant.Header[30] <= last || variant.Header[30] != (int)node.Attribute("A822"))
                        throw new InvalidDataException("Неоднозначный номер варианта " + variant.Id);
                    last = variant.Header[30];
                    foreach (var row in drawings[variant.Id])
                    {
                        var item = Encode(row, legacyText);
                        foreach (var link in item.DescendantsAndSelf().Attributes("R9"))
                            AppendBlock(node, link.Value, blocks, written, visiting, legacyText);
                        node.Add(item);
                    }
                    tree.Add(node);
                }
                yield return tree;
            }
            DetachedBlocks = 0;
            if (written.Count != blocks.Count)
            {
                var instances = new HashSet<string>(drawings.SelectMany(g => g).Select(r => r.Kind + "/" + r.Id));
                foreach (var block in blocks.Where(entry => !written.Contains(entry.Key)))
                {
                    if (!HasMissingPlacements(Encode(block.Value, legacyText), instances))
                        throw new InvalidDataException("Не подтверждены связи блока " + Name + " " + block.Key);
                    DetachedBlocks++;
                }
            }
        }
    }
}
