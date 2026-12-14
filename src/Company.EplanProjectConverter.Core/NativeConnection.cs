using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    public sealed class NativeConnection
    {
        public string Source { get; private set; }
        public string Target { get; private set; }
        public int SourcePoint { get; private set; }
        public int TargetPoint { get; private set; }
        public bool RequiresModelCheck { get; private set; }
        public XElement Fields { get; private set; }

        private static void ValidateEndpoint(byte[] header, int offset, string reference, int point)
        {
            if (header.Length < offset + 8) throw new InvalidDataException("Оборван заголовок соединения.");
            int kind = NativeRecordReader.Big(header, offset, 2);
            int id = NativeRecordReader.Big(header, offset + 2, 4);
            bool missing = kind == ushort.MaxValue && id == int.MaxValue;
            if ((missing ? reference != null || (point != 0 && point != ushort.MaxValue) : reference != kind + "/" + id) ||
                point != NativeRecordReader.Big(header, offset + 6, 2))
                throw new InvalidDataException("Вывод соединения не совпадает с ключом записи.");
        }

        private static XElement Create(NativeRecord record)
        {
            if (record.Kind != 166 && record.Kind != 233 && record.Kind != 18)
                throw new InvalidDataException("Неизвестный тип соединения.");
            var item = new XElement("O" + record.Kind, new XAttribute("Build", record.Build),
                new XAttribute("A1", record.Kind + "/" + record.Id));
            NativeFields.Defaults(item, 0, 204, 207);
            // Index O18 without PXF defaults, even when it needs an explicit exchange record.
            if (record.Kind == 18) return item;
            ExchangeDefaults(item);
            if (record.Kind == 166)
            {
                NativeFields.Defaults(item, -1, 690);
                NativeFields.Defaults(item, new string('0', 32), 699);
                NativeFields.Defaults(item, Guid.Empty.ToString(), 700);
                NativeFields.Defaults(item, 25215358, 2553);
                NativeFields.Defaults(item, "-1/-1/-1", 4065, 4066);
            }
            return item;
        }

        internal static void ExchangeDefaults(XElement item)
        {
            NativeFields.Defaults(item, 0, 3, 13, 14, 220, 406, 407, 4006, 4049);
            NativeFields.Defaults(item, 1, 404);
            NativeFields.Defaults(item, 64, 405);
            NativeFields.Defaults(item, -1, 4018);
            NativeFields.Defaults(item, "", 4029);
        }

        internal bool IsStandaloneShield()
        {
            if (!RequiresModelCheck || Source != null || Target != null) return false;
            // Most O18 records are regenerated. The native export also includes a
            // standalone, unconnected cable shield with explicit A212=0. Generated
            // shields have A220=1 and no A212. Neither a null pin nor a color suffices.
            var wire = Fields.Element("P11");
            var cable = Fields.Element("P150");
            return SourcePoint == 0 && TargetPoint == 0 &&
                (string)Fields.Attribute("A212") == "0" && Fields.Attribute("A220") == null &&
                (string)Fields.Attribute("A201") == "2" && (string)Fields.Attribute("A1381") == "4" &&
                (string)Fields.Attribute("A1382") == "1" && (string)Fields.Attribute("A1383") == "4" &&
                wire != null && (string)wire.Attribute("P31142") == "1" &&
                (string)wire.Attribute("P31006") == "7" && !string.IsNullOrWhiteSpace((string)wire.Attribute("P31004")) &&
                cable != null && !string.IsNullOrWhiteSpace((string)cable.Attribute("P20013"));
        }

        public XElement ExchangeElement()
        {
            if (!RequiresModelCheck) return Fields;
            if (!IsStandaloneShield()) return null;
            var item = new XElement(Fields.Name);
            ExchangeDefaults(item);
            NativeFields.Defaults(item, 1, 148, 219);
            NativeFields.Defaults(item, 0, 205, 208);
            NativeFields.Defaults(item, "", 4003, 4004);
            foreach (var field in Fields.Attributes()) item.SetAttributeValue(field.Name, field.Value);
            item.Add(Fields.Elements());
            return item;
        }

        public static NativeConnection Decode(NativeRecord record)
        {
            var item = Create(record);
            var fields = new NativeFields(record);
            var seen = new HashSet<int>();
            var references = new Dictionary<int, List<string>>();
            int code;
            while ((code = fields.Next(true)) != 0)
            {
                if (code == 11 || code == 150 || code == 4021 || code == 4022)
                {
                    item.Add(fields.Properties(code));
                    continue;
                }
                if (code == 2552 || code == 2555 || code == 211 || code == 214 || code == 4044)
                {
                    List<string> list;
                    if (!references.TryGetValue(code, out list)) references.Add(code, list = new List<string>());
                    list.Add(fields.Reference());
                    continue;
                }
                if (!seen.Add(code)) throw new InvalidDataException("Повтор поля соединения " + code);
                switch (code)
                {
                    case 971: case 972: case 973: case 974: case 975: case 976: case 977: case 978:
                        fields.Text();
                        break;
                    case 981: case 982: case 983: case 984: case 985: case 986: case 987:
                    case 988: case 989: case 990: case 991: case 992: case 993: case 994:
                        fields.Reference();
                        break;
                    case -2551: case -2552:
                        int count = fields.VectorLength(code == -2551 ? 24 : 6);
                        var values = new List<string>();
                        for (int i = 0; i < count; i++)
                        {
                            string value = code == -2551 ? fields.Point3D() : fields.Reference();
                            if (value != "65535/2147483647") values.Add(value);
                        }
                        item.SetAttributeValue("A" + (-code), string.Join(";", values));
                        break;
                    case 2556: case 2557:
                        item.SetAttributeValue("R" + code, fields.Reference());
                        break;
                    case 203: case 206:
                        item.SetAttributeValue("R" + code, fields.Reference());
                        break;
                    default:
                        item.SetAttributeValue("A" + code, Value(fields, code));
                        break;
                }
            }
            foreach (var list in references)
            {
                if (seen.Contains(-list.Key)) throw new InvalidDataException("Повтор маршрута.");
                item.Add(new XAttribute("A" + list.Key, string.Join(";", list.Value)));
            }
            var result = new NativeConnection
            {
                Source = (string)item.Attribute("R203"), Target = (string)item.Attribute("R206"),
                SourcePoint = (int)item.Attribute("A204"), TargetPoint = (int)item.Attribute("A207"),
                RequiresModelCheck = record.Kind == 18, Fields = item
            };
            if (record.Kind != 18 && (result.Source == null || result.Target == null))
                throw new InvalidDataException("Нет вывода для экспортируемого соединения.");
            ValidateEndpoint(record.Header, 33, result.Source, result.SourcePoint);
            ValidateEndpoint(record.Header, 41, result.Target, result.TargetPoint);
            return result;
        }

        private static object Value(NativeFields fields, int code)
        {
            switch (code)
            {
                case 148: return unchecked((sbyte)fields.Byte());
                case 189: case 212: case 219: case 220: case 404: case 2558: return fields.Byte();
                case 201: case 204: case 205: case 207: case 208: case 1381: case 1382: case 1383:
                case 2554: case 4018: case 4081: return fields.Word();
                case 4005: case 202: case 217: case 218: case 402: case 4026: case 4027: case 4042:
                case 4080: return fields.Reference();
                case 216: case 4006: case 2553: return fields.Integer();
                case 221: case 4003: case 4004: case 4029: return fields.Text();
                case 4065: case 4066: return fields.Point3D();
                default: throw new InvalidDataException("Неизвестное поле соединения " + code);
            }
        }
    }
}
