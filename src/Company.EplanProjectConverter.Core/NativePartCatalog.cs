using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    // O68 is a native index. The exported data is attached to its owner, not a separate O68 node.
    public sealed class NativePartReference
    {
        public NativeObject Record { get; private set; }
        public string Owner { get; private set; }
        public int Position { get; private set; }
        public string Number { get; private set; }
        public string Variant { get; private set; }
        public int Quantity { get; private set; }
        public bool AssemblyMember { get; private set; }
        public bool Assembly { get; private set; }

        private object Value(int code)
        {
            var values = Record.Fields.Where(f => f.Code == code).SelectMany(f => f.Values).ToArray();
            if (values.Length > 1) throw new InvalidDataException("Повтор поля ссылки на изделие " + code);
            return values.SingleOrDefault();
        }

        public static NativePartReference Decode(NativeRecord row)
        {
            if (row.Kind != 68 || row.Header.Length < 34)
                throw new InvalidDataException("Неизвестная запись ссылки на изделие.");
            var result = new NativePartReference { Record = NativeObject.Decode(row) };
            result.Owner = (string)result.Value(1271);
            result.Position = (int)(result.Value(1272) ?? 0);
            result.Number = (string)result.Value(1273);
            result.Variant = (string)result.Value(1274);
            var quantity = result.Value(1275);
            // A zero count may be omitted in O68. The catalog still requires
            // the matching P20102_n value on an ordinary part's owner.
            result.Quantity = (int)(quantity ?? 0);
            int flags = (int)(result.Value(1279) ?? 0);
            result.AssemblyMember = (flags & 8) != 0;
            result.Assembly = (flags & 16) != 0;
            if (result.Owner != NativeRecordReader.Big(row.Header, 24, 2) + "/" + NativeRecordReader.Big(row.Header, 26, 4)
                || result.Position != NativeRecordReader.Big(row.Header, 30, 2) || result.Position < 1 ||
                (result.Number == null) != (result.Variant == null) ||
                (result.Number == null && quantity != null) || (result.Assembly && result.Number != null && quantity == null))
                throw new InvalidDataException("Неверный владелец, позиция или данные ссылки " + result.Record.Key);
            return result;
        }
    }

    public sealed class NativePartCatalog
    {
        public XElement[] Articles { get; private set; }
        public NativeRecord[] Auxiliary { get; private set; }
        public NativePartReference[] References { get; private set; }
        public int WithoutCard { get; private set; }

        private static string Key(string number, string variant)
        {
            return number + "\0" + variant;
        }

        internal NativePartCatalog(IEnumerable<NativeRecord> records, IEnumerable<NativeRecord> references,
            NativeBackup backup)
        {
            var rows = records.ToArray();
            Auxiliary = rows.Where(row => row.Kind != 117).ToArray();
            if (Auxiliary.Any(row => row.Kind != 135 && row.Kind != 156 && row.Kind != 157 &&
                row.Kind != 213 && row.Kind != 226))
                throw new InvalidDataException("Неизвестная вспомогательная запись изделия.");
            Articles = rows.Where(row => row.Kind == 117).Select(NativeObject.Decode).Select(NativeObjectPxf.Encode)
                .OrderBy(item => (string)item.Attribute("A2041"), StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => (string)item.Attribute("A2042"), StringComparer.OrdinalIgnoreCase).ToArray();
            var cards = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var article in Articles)
            {
                string number = (string)article.Attribute("A2041");
                string variant = (string)article.Attribute("A2042");
                string key = Key(number, variant);
                var properties = article.Element("P11");
                if (string.IsNullOrWhiteSpace(number) || string.IsNullOrWhiteSpace(variant) || properties == null ||
                    (string)properties.Attribute("P22001") != number || (string)properties.Attribute("P22024") != variant ||
                    cards.ContainsKey(key)) throw new InvalidDataException("Неоднозначная карточка " + article.Attribute("A1"));
                cards.Add(key, article);
            }

            References = references.Select(NativePartReference.Decode).ToArray();
            if (References.Length == 0) return;
            var owners = backup.Functions.ToDictionary(f => f.Key, f => f.Properties.FirstOrDefault(p => p.Name == "P11"));
            foreach (var node in backup.Connections.Select(c => c.Fields).Concat(backup.ProjectObjects)
                .Concat(new[] { backup.Project }))
                owners.Add((string)node.Attribute("A1"), node.Element("P11"));
            var positions = new HashSet<string>();
            var assemblies = new HashSet<string>();
            foreach (var reference in References)
            {
                XElement owner;
                if (!owners.TryGetValue(reference.Owner, out owner))
                    throw new InvalidDataException("Нет владельца ссылки " + reference.Record.Key);
                string position = reference.Position.ToString(CultureInfo.InvariantCulture);
                string number = owner == null ? null : (string)owner.Attribute("P20100_" + position);
                string variant = owner == null ? null : (string)owner.Attribute("P20101_" + position);
                string quantity = owner == null ? null : (string)owner.Attribute("P20102_" + position);
                if (reference.Assembly)
                {
                    XElement assembly;
                    if (owner == null || !assemblies.Add(reference.Owner + "/" + position) ||
                        (string)owner.Attribute("P20905_" + position) != reference.Number ||
                        (string)owner.Attribute("P20923_" + position) != reference.Variant ||
                        !cards.TryGetValue(Key(reference.Number, reference.Variant), out assembly) ||
                        !assembly.Elements("S85x5").Any(member =>
                            (string)member.Attribute("A1601") == number && (string)member.Attribute("A1604") == variant))
                        throw new InvalidDataException("Не подтверждён состав сборки " + reference.Record.Key);
                }
                else if (!positions.Add(reference.Owner + "/" + position) || number != reference.Number ||
                    variant != reference.Variant || quantity != (number == null ? null :
                    reference.Quantity.ToString(CultureInfo.InvariantCulture)))
                    throw new InvalidDataException("Ссылка не совпала со свойствами владельца " + reference.Record.Key);
                if (!string.IsNullOrWhiteSpace(reference.Number) && !cards.ContainsKey(Key(reference.Number, reference.Variant)))
                    WithoutCard++;
            }
            if (!assemblies.SetEquals(References.Where(r => r.AssemblyMember).Select(r => r.Owner + "/" + r.Position)))
                throw new InvalidDataException("Компонент без ссылки на сборку.");
        }
    }
}
