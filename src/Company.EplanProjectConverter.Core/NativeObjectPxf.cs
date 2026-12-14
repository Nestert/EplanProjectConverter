using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    // Encodes native records with a common field layout. Page membership and child O elements belong to the project tree.
    public static partial class NativeObjectPxf
    {
        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

        public static XElement Encode(NativeObject function)
        {
            return Encode(function, 0);
        }

        internal static XElement EncodeSymbol(NativeObject item, bool legacyText)
        {
            return Encode(item, 0, legacyText);
        }

        private static XElement Encode(NativeObject item, int parentField, bool? legacyText = null)
        {
            int kind = item.Kind;

            var node = new XElement(parentField == 0 ? "O" + kind : "S" + kind + "x" + parentField);
            if (parentField == 0 || parentField == 5 || parentField == 2471 || parentField == 2922 ||
                parentField == 2043 || parentField == 2049)
                node.Add(new XAttribute("Build", item.Build));
            int stream = 0;
            if (parentField == 0)
            {
                node.Add(new XAttribute("A1", item.Key));
                if (!InstanceDefaults(node, kind) && !ProjectDefaults(node, kind)) switch (kind)
                {
                    case 117: Set(node, 0, 3, 13, 14, 2056); break;
                    case 169: case 199: case 200:
                        GraphicDefaults(node, kind, false);
                        if (kind == 169) stream = 2581;
                        break;
                    case 20: case 45: case 46:
                        Set(node, 0, 3, 13, 14);
                        Set(node, -1, 243);
                        if (kind == 20)
                        {
                            Set(node, "", 241);
                            Set(node, 0, 242, 1381);
                            Set(node, -1, 1382, 1383);
                            Set(node, 1, 245);
                            Set(node, 1, 247);
                        }
                        else if (kind == 45)
                        {
                            PlacementDefaults(node);
                            Set(node, 1, 431);
                            Set(node, 0, 822, 824, 825, 827);
                            Set(node, "0/0", 826);
                        }
                        else Set(node, 0, 832);
                        break;
                    case 5: case 161: case 229:
                        Set(node, 0, 3, 13, 14, 61, 68, 69);
                        Set(node, "", 67);
                        if (kind == 161) stream = 2491;
                        if (kind == 229) Set(node, "", 2982);
                        break;
                    case 6:
                        Set(node, 0, 3, 13, 14, 83, 4049);
                        Set(node, "", 82, 86);
                        break;
                    case 21: case 51:
                        PlacementDefaults(node);
                        Set(node, 0, 3, 13, 14, 901);
                        Set(node, 1, 431);
                        Set(node, "", 902);
                        if (kind == 21)
                        {
                            Set(node, 1, 265, 266, 267);
                            Set(node, "0/0", 263);
                        }
                        break;
                    case 52: PlaceholderDefaults(node); break;
                    case 70: case 93: case 234:
                        PlacementDefaults(node);
                        Set(node, 0, 3, 13, 14, 792, 793, 794, 1263);
                        if (kind == 70)
                        {
                            Set(node, 1, 148);
                            Set(node, 100, 1301);
                            Set(node, 0, 4049);
                        }
                        else Set(node, "", 1692, 1693);
                        break;
                    case 155: Set(node, 0, 3, 13, 14, 2453, 2455, 2456); break;
                    default:
                        if (FunctionDefaults(node, kind)) stream = 4024;
                        break;
                }
            }
            else if (parentField == 5)
            {
                if (kind == 75)
                {
                    node = NativePagePxf.Report(item.Build);
                    Set(node, -1, 1416);
                    Set(node, "", 2187);
                }
                else if (kind == 76 && legacyText.HasValue)
                {
                    ProjectDefaults(node, kind);
                    Set(node, 0, 189);
                }
                else if (kind == 18)
                {
                    NativeConnection.ExchangeDefaults(node);
                    Set(node, 0, 189, 204, 207, 216);
                    Set(node, 1, 148);
                    Set(node, "", 221, 4003, 4004);
                    Set(node, "", Enumerable.Range(971, 8).ToArray());
                    Set(node, "", Enumerable.Range(2131, 22).ToArray());
                }
                else if (kind == 173)
                {
                    if (FunctionDefaults(node, kind)) stream = 4024;
                    Set(node, 0, 189);
                }
                else if (kind == 99 || kind == 215 || kind == 224 || kind == 85)
                    ChildDefaults(node);
                else GraphicDefaults(node, kind);
                if (kind == 169) stream = 2581;
                if (kind == 89)
                {
                    Set(node, 0, 411);
                    Set(node, "0/0", 1651);
                }
            }
            else ChildDefaults(node);
            if (legacyText == true && kind == 54)
            {
                node.SetAttributeValue("A962", 0);
                node.SetAttributeValue("A966", 7);
            }
            string payload = null;
            foreach (var group in item.Fields.Where(f => f.Child == null).GroupBy(f => f.Code))
            {
                int code = group.Key;
                if (code == 2 || code == 6 || code == 624 || code == 821) continue;
                if (code == 502 && group.All(f => f.Values.All(v => Format(code, v) == "65535/2147483647/0"))) continue;
                if (kind == 54 && code == 4040 && group.All(f => f.Values.All(v => (int)v == 0))) continue;
                if ((kind == 76 && code == 1421 && parentField == 0) || code == 189 || code == 195 || code == 401 || code == 402 || (code >= 971 && code <= 992))
                    continue; // Native ownership, page and structure indexes.
                var values = group.SelectMany(f => f.Values);
                if (code == 65) values = values.Where(v => (string)v != "65535/2147483647");
                if (code == 2491 || code == 4024 || code == 2581)
                {
                    if (code != stream) throw new InvalidDataException("Неожиданный поток " + code);
                    var data = (byte[])values.Single();
                    payload = code == 2491 ? NativeGeometryStream.Decode(data) : NativeMateStream.Decode(code, data);
                    continue;
                }
                string name = (Reference(code) ? "R" : "A") + code;
                node.SetAttributeValue(name, string.Join(";", values.Select(v => Format(code, v))));
            }
            if (legacyText.HasValue && kind == 53 && item.Build <= 9364 && node.Attribute("A771") != null &&
                ((int)node.Attribute("A771") == 20308 || (int)node.Attribute("A771") == 20338) &&
                !item.Fields.Any(f => f.Code == 404))
                node.SetAttributeValue("A404", 17);
            foreach (var child in item.Fields.Where(f => f.Child != null && f.Code != 5))
                node.Add(Encode(child.Child, child.Code, legacyText));
            if (stream == 2491 && payload == null) throw new InvalidDataException("Отсутствует геометрия.");
            if (kind == 229 && node.Attribute("A2983") == null) throw new InvalidDataException("Отсутствует BRep.");
            if (stream != 0)
                node.Add(new XElement("Stream", new XAttribute("Id", 60000 + stream), new XCData(payload ?? "#,1,1{}")));
            if (stream == 2491)
                node.Add(new XElement("Stream", new XAttribute("Id", 62492), new XCData("#,1,1{}")));
            foreach (var group in item.Properties)
            {
                var copy = new XElement(group);
                if (parentField == 0 && copy.Name == "P11")
                    copy.Attributes().Where(IsEmptyIndex).Remove();
                if (kind == 99 && parentField == 5 && copy.Name == "P11")
                    copy.Attributes().Where(a => a.Value == "" &&
                        (a.Name == "P20374_1" || a.Name == "P21000_1" || a.Name == "P21007_1" || a.Name == "P21021_1")).Remove();
                node.Add(copy);
            }
            foreach (var child in item.Fields.Where(f => f.Code == 5))
                node.Add(Encode(child.Child, 5, legacyText));
            return node;
        }

        private static bool IsEmptyIndex(XAttribute attribute)
        {
            if (attribute.Value.Length != 0) return false;
            string name = attribute.Name.LocalName;
            return name.StartsWith("P44007_", StringComparison.Ordinal) || name.StartsWith("P20905_", StringComparison.Ordinal) || name.StartsWith("P20923_", StringComparison.Ordinal)
                || name.StartsWith("P20915_", StringComparison.Ordinal) || name.StartsWith("P20464_", StringComparison.Ordinal);
        }

        private static bool Reference(int code)
        {
            switch (code)
            {
                case 203: case 206: case 121: case 122: case 2028: case 2841: case 2902: case 2903:
                case 1421: case 2909: case 2927: case 2928: case 3082:
                case 84: case 698: case 1906: case 2705: case 2708: case 2784:
                case 948: case 7: case 9: case 1031: case 2481: case 2801: case 2802: case 4042: return true;
                default: return false;
            }
        }

        private static string Format(int code, object value)
        {
            switch (code)
            {
                case 241: return ((string)value).Replace("\u001f", "^31");
                case 557: if (BitConverter.ToUInt64((byte[])value, 0) == 0x7ff8000000000000UL) return "nan"; break;
                case 962: if (BitConverter.ToDouble((byte[])value, 0) == -16002) return "L"; break;
                case 2983: return NativeGeometryStream.BoundaryRepresentation((byte[])value);
                case 2864: case 2012: case 2822: return ((string)value).Replace(";", "\\;");
                case 247: case 1434: case 147: case 148: case 404: case 792: case 901: case 1263:
                    return unchecked((sbyte)(int)value).ToString(Culture);
                case 1428: case 2856: case 2861: case 2881:
                case 412: case 413: case 941: case 2451: case 192: case 690: case 771: case 964: case 1261: case 1262:
                    return unchecked((short)(int)value).ToString(Culture);
                case 1430: case 415: case 4000: case 4001:
                    return NativeMateStream.Number(BitConverter.ToSingle(BitConverter.GetBytes((int)value), 0));
            }
            var bytes = value as byte[];
            if (bytes == null) return Convert.ToString(value, Culture);
            switch (code)
            {
                case 1652:
                    // The archived image has no explicit bottom-right corner.
                    if (BitConverter.ToUInt64(bytes, 0) == 0xfff8000000000000UL &&
                        BitConverter.ToUInt64(bytes, 8) == 0xfff8000000000000UL) return "nan/nan";
                    break;
                case 2054: return BitConverter.ToInt64(bytes, 0).ToString(Culture);
                case 502:
                    return BitConverter.ToUInt16(bytes, 0).ToString(Culture) + "/"
                        + BitConverter.ToInt32(bytes, 2).ToString(Culture) + "/" + BitConverter.ToInt32(bytes, 6).ToString(Culture);
                case 699: case 700:
                    string hex = BitConverter.ToUInt64(bytes, 0).ToString("x16", Culture)
                        + BitConverter.ToUInt64(bytes, 8).ToString("x16", Culture);
                return code == 699 ? hex : Guid.ParseExact(hex, "N").ToString();
            }
            if (bytes.Length % 8 != 0) throw new InvalidDataException("Неверный размер поля " + code);
            return string.Join("/", Enumerable.Range(0, bytes.Length / 8)
                .Select(i => Coordinate(BitConverter.ToDouble(bytes, i * 8))));
        }

        private static string Coordinate(double value)
        {
            if (double.IsInfinity(value)) return value < 0 ? "-inf" : "inf";
            return NativeMateStream.Number(value);
        }

        private static void Set(XElement node, object value, params int[] codes)
        {
            NativeFields.Defaults(node, value, codes);
        }

        private static void PlacementDefaults(XElement node)
        {
            Set(node, 1, 404);
            Set(node, 64, 405);
            Set(node, 0, 406, 407);
        }

        private static void PlaceholderDefaults(XElement node)
        {
            PlacementDefaults(node);
            Set(node, 0, 3, 13, 14, 416, 503, 506, 941, 942, 943, 944, 945, 946, 949, 4064);
            Set(node, "L", 412, 413, 414, 415);
            Set(node, "", 511, 950, 4017);
            Set(node, 1, 947);
            Set(node, int.MaxValue, 4019);
            Set(node, -1, 4020, 4051);
            Set(node, -2, 4052);
        }

        private static bool FunctionDefaults(XElement node, int kind)
        {
            Set(node, 0, 3, 13, 14, 792, 793, 794, 1263);
            Set(node, "", 145);
            Set(node, 1, 148);
            PlacementDefaults(node);
            Set(node, -1, 1261, 1262);
            if (kind == 88) return false;
            Set(node, 1, 147, 182);
            Set(node, "1.79769313486232e+308/1.79769313486232e+308", 190);
            Set(node, "-1.79769313486232e+308/-1.79769313486232e+308", 191);
            Set(node, -1, 192);
            Set(node, "", 194, 2489, 4023, 4068);
            Set(node, 0, 4049);
            switch (kind)
            {
                case 17: case 59: case 203: return false;
                case 170: Set(node, "0/0", 2602, 2603); break;
                case 174: Set(node, "1/0/0", 2624); break;
                case 176:
                    Set(node, 0, 2608, 2609, 2610);
                    Set(node, "", 2611);
                    break;
                case 185: case 187: case 238:
                    Set(node, "0/0/0", 2616);
                    Set(node, 0, 2620, 2621);
                    if (kind != 187) Set(node, 0, 2619);
                    break;
                case 173: case 175: case 178: case 179: case 180: case 183: case 188: case 189: break;
                default: throw new InvalidDataException("Неизвестный тип функции " + kind);
            }
            Set(node, -1, 690);
            Set(node, new string('0', 32), 699);
            Set(node, Guid.Empty.ToString(), 700);
            Set(node, "0/0/0", 2482);
            Set(node, "1/0/0", 2483);
            Set(node, "0/1/0", 2484);
            Set(node, 0, 2486, 2487, 4025);
            Set(node, 100, 2488);
            return true;
        }

        private static void ChildDefaults(XElement node)
        {
            switch (node.Name.LocalName)
            {
                case "S85x5":
                    Set(node, 0, 3, 13, 14, 189, 1608);
                    Set(node, "", 1602, 1605, 1606, 1607);
                    break;
                case "S215x2049": case "S215x5": case "S224x5":
                    Set(node, 0, 3, 13, 14, 189);
                    break;
                case "S99x2043": case "S99x5": case "S99x2922":
                    Set(node, 0, 3, 13, 14, 189, 1792, 1793, 1795);
                    if (node.Name == "S99x5")
                    {
                        Set(node, 0, 1381);
                        Set(node, -1, 1382, 1383);
                    }
                    Set(node, -1, 1794);
                    break;
                case "S223x2844":
                    Set(node, 0, 2882, 2886);
                    Set(node, 1, 2884);
                    Set(node, "", 2885);
                    break;
                case "S236x2924": case "S236x3085": Set(node, "", 2011); break;
                case "S237x2923": case "S237x3084":
                    Set(node, "", 3033, 3034, 3036, 3037, 3038, 3040, 4077, 4078);
                    Set(node, 0, 4050);
                    break;
                case "S61x248": case "S61x183": Set(node, 0, 14, 1061, 1063); break;
                case "S40x21": case "S40x1201": Set(node, "0/0", 762); break;
                case "S39x761":
                    Set(node, 1, 751, 754);
                    Set(node, 0, 752, 753);
                    break;
                case "S16x1062":
                    Set(node, 0, 14, 162, 164, 166, 167, 168, 169, 171, 172, 173, 174, 176);
                    Set(node, "", 163, 165, 175);
                    Set(node, 1, 170);
                    break;
                case "S108x1898": case "S108x4072": case "S109x1895": case "S109x692": case "S114x1894": break;
                case "S115x1904": Set(node, 0, 1912); break;
                case "S48x823": case "S48x601":
                    Set(node, 0, 14, 861);
                    Set(node, "0/0", 862);
                    break;
                case "S94x1751":
                    Set(node, "L", 1701, 1702, 1703, 1704, 1705, 1706, 1707, 1708, 1709, 1710, 1711, 1712);
                    Set(node, 0, 1717, 1718, 1719, 1722, 1724, 1725, 1726, 1733);
                    Set(node, 1, 1720);
                    Set(node, 2, 1723);
                    Set(node, "2.5", 1727);
                    Set(node, "", 1730, 1731);
                    break;
                case "S54x1432": case "S54x1713": case "S54x1714": case "S54x1715": case "S54x1716":
                case "S54x505":
                    Set(node, "L", 961, 962, 964, 4000, 4001);
                    Set(node, 0, 963, 965, 966, 967, 968, 969, 4013, 4079);
                    break;
                case "S159x2471": Set(node, 0, 3, 13, 14, 189); break;
                default: throw new InvalidDataException("Неизвестный вложенный объект " + node.Name);
            }
        }

        private static void GraphicDefaults(XElement node, int kind, bool embedded = true)
        {
            Set(node, 0, 3, 13, 14);
            if (embedded) Set(node, 0, 189);
            if (kind == 212)
            {
                Set(node, 0, 2868, 4058, 4069, 4071, 4082, 4083, 4086);
                Set(node, 1, 2865);
                Set(node, 9000, 2867);
                Set(node, 15, 4057);
                Set(node, "", 4070);
                return;
            }
            if (kind == 157)
            {
                Set(node, "", 2041);
                Set(node, 0, 2056);
                return;
            }
            PlacementDefaults(node);
            if (kind == 144) return;
            if (kind == 199)
            {
                Set(node, 0, 792, 793, 794, 1263, 2753);
                return;
            }
            if (kind == 169 || kind == 200)
            {
                Set(node, 1, 431);
                return;
            }
            if (kind == 154)
            {
                Set(node, "0/1/0", 2440);
                Set(node, 0, 2443);
                Set(node, -1, 2445);
                Set(node, "", 4002, 4009);
                return;
            }
            Set(node, "L", 412, 413, 414, 415);
            Set(node, 0, 416);
            if (kind == 32 || kind == 34 || kind == 89 || kind == 91) Set(node, -10, 417);
            switch (kind)
            {
                case 30:
                    Set(node, "0/0", 501);
                    Set(node, 0, 503, 506);
                    break;
                case 31: Set(node, "0/0", 531, 532); break;
                case 32:
                    Set(node, 0, 553, 558);
                    Set(node, 1, 557);
                    Set(node, "6.28318530717959", 554);
                    break;
                case 34: Set(node, 0, 623); break;
                case 89:
                    Set(node, 0, 1653, 1654, 1655, 1656);
                    Set(node, "0/0", 1652);
                    break;
                case 91:
                    Set(node, 0, 411, 1653, 1654, 1655, 1656);
                    Set(node, "0/0", 1651);
                    Set(node, "", 1671, 1672);
                    Set(node, 1, 1673);
                    break;
                case 90: break;
                case 100:
                    Set(node, "0/0", 1802);
                    Set(node, 0, 1801);
                    Set(node, 1, 1803);
                    Set(node, "", 1804);
                    break;
                case 53: case 167:
                    Set(node, "0/0", 501);
                    Set(node, 0, 503, 506, 772, 773, 774, 952, 953, 954, 955);
                    Set(node, 2, 951);
                    if (kind == 167)
                    {
                        Set(node, 0, 2561);
                        Set(node, "1/0/0", 2562);
                        Set(node, "0/1/0", 2563);
                    }
                    break;
                default: throw new InvalidDataException("Неизвестный тип графики " + kind);
            }
        }
    }
}
