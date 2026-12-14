using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    // The Settings database has its own blob index and a class-specific set of field codes.
    internal static class NativeSettingsPxf
    {
        private static readonly string[] Types = { "invalid", "bool", "int", "unsigned int", "long",
            "unsigned long", "double", "string", "mlstring" };

        private static void Require(bool valid, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        {
            if (!valid) throw new InvalidDataException("Неподдерживаемая структура настроек проекта, строка " + line);
        }

        internal static XElement Encode(NativeArchive archive)
        {
            const string prefix = "Settings.xdb/";
            var reader = new NativeRecordReader(archive.Read(prefix + "Blob.eod"), archive.Read(prefix + "XBlob.eod"));
            var settings = new SortedDictionary<string, XElement>(StringComparer.Ordinal);
            var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var record in reader.Read("Setting", archive.Read(prefix + "Setting.eox"), archive.Read(prefix + "Setting.eod")))
            {
                Require(record.Kind == 60000);
                var fields = new NativeFields(record);
                try
                {
                    Read(fields, "", settings, kinds, 0);
                    Require(fields.Remaining == 0);
                }
                catch (InvalidDataException ex)
                {
                    throw new InvalidDataException("Setting " + record.Id + "/" + fields.Position + " " + ex.Message, ex);
                }
            }

            var category = new XElement("CAT", new XAttribute("name", "PROJECT"));
            var folders = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var entry in settings)
            {
                string[] parts = entry.Key.Split('.');
                Require(parts.Length <= 64 && parts.All(s => s.Length > 0));
                XElement parent = category;
                string key = "";
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    key += "." + parts[i];
                    XElement folder;
                    if (!folders.TryGetValue(key, out folder))
                    {
                        folder = new XElement(i == 0 ? "MOD" : "LEV" + i, new XAttribute("name", parts[i]));
                        string kind;
                        if (kinds.TryGetValue(key, out kind)) folder.Add(new XAttribute("nodekind", kind));
                        folders.Add(key, folder);
                        parent.Add(folder);
                    }
                    parent = folder;
                }
                parent.Add(entry.Value);
            }
            return new XElement("W3Settings", new XElement("Settings", new XAttribute("format", 2), category));
        }

        private static void Read(NativeFields fields, string prefix, IDictionary<string, XElement> settings,
            IDictionary<string, string> kinds, int depth)
        {
            Require(depth <= 16);
            string name = null, range = null;
            int type = 0, levels = 0;
            int? description = null;
            bool disabled = false;
            var values = new List<string>();
            var seen = new HashSet<int>();
            while (true)
            {
                int code = fields.Word();
                if (code == 0 || code == 65535)
                {
                    Require(depth == 0 || code == 65535);
                    if (depth == 0)
                        while (fields.Remaining != 0) Require(fields.Byte() == 0);
                    break;
                }
                Require(code == 65522 || code == 65533 || seen.Add(code));
                switch (code)
                {
                    case 65495: case 65496: case 65497: case 65498: case 65499: case 65529:
                        fields.Integer(); // Native hash indexes.
                        break;
                    case 65503: name = fields.Text(); break;
                    case 65506: type = fields.Word(); break;
                    case 65508: description = fields.Integer(); break;
                    case 65522: values.Add(fields.Text()); break;
                    case 65524: range = fields.Text(); break;
                    case 65530: fields.Word(); break;
                    case 65531: levels = fields.Word(); break;
                    case 65532:
                        Require(fields.Integer() == 1);
                        disabled = true;
                        break;
                    case 65533:
                        Require(type == 9 && name != null && fields.Word() == 60001);
                        Read(fields, prefix + name, settings, kinds, depth + 1);
                        break;
                    case 917:
                        Require(fields.Byte() == 146);
                        int length = fields.Integer();
                        Require(length >= 4 && length <= fields.Remaining);
                        int end = fields.Position + length;
                        int count = fields.Integer();
                        Require(count >= 0 && count <= length - 4 && count <= 1000000);
                        for (int i = 0; i < count; i++) values.Add(fields.Text());
                        Require(fields.Position == end);
                        break;
                    default: throw new InvalidDataException("Неизвестное поле настройки " + code);
                }
            }
            Require(!string.IsNullOrEmpty(name));
            if (type == 9)
            {
                Require(!disabled && values.Count == 0);
                kinds.Add("." + prefix + name, "block");
                return;
            }
            if (disabled) return;
            string path = prefix + name;
            Require(type < Types.Length && path.Length <= 8192 && !settings.ContainsKey(path));
            if (levels > 1)
            {
                string[] parts = path.Split('.');
                int count = parts.Length - levels + 1;
                Require(count >= 1);
                string folder = "." + string.Join(".", parts, 0, count);
                string existing;
                Require(!kinds.TryGetValue(folder, out existing) || existing == "scheme");
                kinds[folder] = "scheme";
            }
            var setting = new XElement("Setting", new XAttribute("name", path.Substring(path.LastIndexOf('.') + 1)),
                new XAttribute("type", Types[type]));
            if (range != null) setting.Add(new XAttribute("range", range));
            if (description.HasValue) setting.Add(new XAttribute("desc", description.Value));
            foreach (var value in values)
                setting.Add(value.Length == 0 ? new XElement("Val") : new XElement("Val", value));
            settings.Add(path, setting);
        }
    }
}
