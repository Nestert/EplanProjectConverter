using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    // Preserve ordering, repeated attributes, embedded objects and opaque values.
    public sealed class NativeField
    {
        public int Code { get; internal set; }
        public object[] Values { get; internal set; }
        public NativeObject Child { get; internal set; }
    }

    public sealed class NativeObject
    {
        public string Key { get; private set; }
        public int Kind { get; private set; }
        public int Build { get; private set; }
        public readonly List<NativeField> Fields = new List<NativeField>();
        public readonly List<XElement> Properties = new List<XElement>();

        public string Parent { get { return SingleReference(401); } }
        public string Owner { get { return SingleReference(402); } }

        private string SingleReference(int code)
        {
            return Fields.Where(f => f.Code == code).SelectMany(f => f.Values).Cast<string>().SingleOrDefault();
        }

        public bool IsFormPlacement
        {
            get { return Owner != null && Owner.StartsWith("169/", StringComparison.Ordinal); }
        }

        private NativeObject() { }

        public static NativeObject Decode(NativeRecord record)
        {
            var fields = new NativeFields(record);
            var result = Read(fields, record.Kind, record.Build, 0);
            result.Key = record.Kind + "/" + record.Id;
            return result;
        }

        private static NativeObject Read(NativeFields fields, int kind, int build, int depth)
        {
            if (depth > 16) throw new InvalidDataException("Слишком много уровней вложенности.");
            var item = new NativeObject { Kind = kind, Build = build };
            int code;
            while (true)
            {
                if (depth > 0 && fields.Remaining < 2) throw new InvalidDataException("Оборвана вложенная запись.");
                code = fields.Next(true, depth != 0);
                if (code == 0) break;
                switch (code)
                {
                    case 2043: case 2049: case 2844: case 2922: case 2923: case 2924: case 3084: case 3085:
                    case 1432: case 21: case 601: case 692: case 1713: case 1714: case 1715: case 1716: case 1751:
                    case 1894: case 1895: case 1898: case 1904: case 4072:
                    case 248: case 823: case 5: case 183: case 505: case 761: case 1062: case 1201: case 2471:
                        item.Fields.Add(new NativeField
                        {
                            Code = code, Child = Read(fields, fields.Word(), build, depth + 1)
                        });
                        break;
                    case 1276: case 1400: case 11: case 144: case 150: case 2605: case 2614:
                        item.Properties.Add(fields.Properties(code));
                        break;
                    default:
                        var values = code < 0 ? Vector(fields, -code) :
                            new[] { kind == 75 && code != 7 ? NativePagePxf.ReportValue(fields, code) : Value(fields, code) };
                        item.Fields.Add(new NativeField { Code = Math.Abs(code), Values = values });
                        break;
                }
            }
            return item;
        }

        private static object[] Vector(NativeFields fields, int code)
        {
            switch (code)
            {
                case 2983:
                    int size = fields.Integer();
                    int byteCount = fields.Integer();
                    if (byteCount < 1 || size != 4L + byteCount) throw new InvalidDataException("Неверный размер BRep.");
                    return new object[] { fields.Bytes(byteCount) };
                case 261: case 262: case 2012: case 3024: case 2854: case 2864: case 2866:
                case 65: case 66: case 185: case 186: case 199: case 621: case 622: case 683: case 2098:
                case 2710: case 2711: case 2717: case 2718: case 2722: case 2726: case 3041: case 3042: case 3043: case 1896: case 1900: case 4056: break;
                default: throw new InvalidDataException("Неизвестный массив объекта " + code);
            }
            int length = fields.Integer();
            if (length < 4 || length > fields.Remaining) throw new InvalidDataException("Оборван массив объекта.");
            int end = fields.Position + length;
            int count = fields.Integer();
            if (count < 0 || count > length - 4 || count > 1000000)
                throw new InvalidDataException("Неверное число элементов объекта.");
            var values = new object[count];
            for (int i = 0; i < count; i++) values[i] = Value(fields, code);
            if (fields.Position != end) throw new InvalidDataException("Длина массива объекта не совпадает.");
            return values;
        }

        private static object Value(NativeFields fields, int code)
        {
            switch (code)
            {
                case 1278: case 624: case 247: case 822: case 824: case 825: case 827:
                case 1422: case 1423: case 1433: case 1434: case 1435: case 2847: case 2865: case 2868: case 2882: case 2884: case 4071:
                case 61: case 68: case 69: case 23: case 416: case 558: case 623: case 682: case 684: case 693: case 863:
                case 1654: case 1656: case 1721: case 1722: case 1725: case 1729: case 2096:
                case 2097: case 4074: case 212: case 219: case 2751: case 3072:
                case 947: case 949: case 2453: case 2455: case 2456: case 4051: case 4052: case 4064:
                case 147: case 148: case 162: case 164: case 166: case 170: case 172: case 174: case 176: case 182: case 794:
                case 189: case 404: case 405: case 406: case 792: case 901: case 952: case 953: case 954:
                case 966: case 969: case 1061: case 1063: case 1263: case 1803: case 2625: case 4025:
                    return fields.Byte();
                case 201: case 204: case 205: case 207: case 208:
                case 1793: case 1795: case 1912: case 1301: case 963:
                case 1272: case 242: case 245:
                case 1426: case 1427: case 1428: case 2848: case 2855: case 2856: case 2861: case 2866: case 2881:
                case 3021: case 3022: case 3031:
                case 81: case 85: case 2981: case 24: case 431: case 687: case 689: case 696: case 702: case 793: case 861:
                case 1733: case 1728: case 1900: case 1911: case 2709: case 2712: case 2713: case 2716:
                case 2719: case 2752: case 2753:
                case 2723: case 2725: case 506: case 941: case 942: case 943: case 944: case 945: case 946: case 2451: case 2452: case 4079:
                case 3: case 4: case 167: case 168: case 169: case 192: case 411: case 412: case 413:
                case 503: case 690: case 771: case 772: case 773: case 774: case 951: case 964: case 965:
                case 1261: case 1262: case 1381: case 1382: case 1383: case 2486: case 2488:
                    return fields.Word();
                case 13: case 14: case 2099: case 216: case 1275: case 1279: case 1603: case 2056: case 955: case 4040:
                case 1430: case 135: case 2030: case 2867: case 2886: case 2925: case 4057: case 4069:
                case 66: case 415: case 695: case 701: case 1674: case 1675: case 1784:
                case 4013: case 195: case 1801: case 2487: case 2619: case 4000: case 4001:
                    return fields.Integer();
                case 203: case 206: case 1271: case 1280: case 2: case 6: case 821:
                case 1421: case 121: case 122: case 2028: case 2841: case 2902: case 2903:
                case 2909: case 2927: case 2928: case 3082:
                case 84: case 65: case 683: case 698: case 1906: case 2098: case 2705: case 2708: case 2710:
                case 2711: case 2717: case 2718: case 2784: case 4056:
                case 2722: case 2724: case 2726: case 948: case 7: case 9: case 199: case 401: case 402:
                case 981: case 982: case 983: case 984: case 985: case 986: case 987:
                case 988: case 989: case 990: case 991: case 992: case 993: case 994:
                case 1031: case 2481: case 2801: case 2802: case 4042:
                    return fields.Reference();
                case 62: case 2852: case 2869: case 3086: case 3173: case 3186: return fields.Long();
                case 1672: case 1892: case 2100: case 1273: case 1274: case 1601: case 1602: case 1604: case 1606: case 2041: case 2042:
                case 241: case 831:
                case 1424: case 1425: case 133: case 134: case 2021: case 2022: case 2023: case 2024: case 2025: case 2026:
                case 2031: case 2032: case 2842: case 2846: case 2854: case 2857: case 2862: case 2863:
                case 2864: case 3023: case 3024: case 3032: case 3033: case 3035: case 3036: case 3037:
                case 3038: case 3039: case 3081: case 3171: case 3172: case 3181: case 4070:
                    return fields.Text();
                case 82: case 86: case 2982: case 63: case 67: case 22: case 1671: case 1730: case 1732: case 1770: case 1896: case 1913:
                case 2011: case 2012: case 2821: case 2822:
                case 971: case 975: case 1691: case 1692: case 511: case 950: case 2454: case 2457:
                case 145: case 161: case 163: case 165: case 175: case 185: case 186: case 194: case 902:
                case 972: case 973: case 974: case 976: case 977: case 978: case 2489: case 4023: case 4068:
                    return fields.Text();
                case 261: case 262: case 557: case 1429: case 2904: case 83: case 622: case 1653: case 1720: case 1752: case 1772: case 2714:
                case 414: case 553: case 554: case 751: case 754: case 961: case 962: case 967: case 968:
                case 1655: case 2054: case 2604: case 2607: case 2608: case 2621: case 2623: case 3042:
                    return fields.Bytes(8);
                case 502:
                    return fields.Bytes(10);
                case 1281: case 263: case 826: case 685: case 862: case 1761: case 1764: case 1767: case 1768: case 1769:
                case 1891: case 2128: case 4015: case 4016:
                case 190: case 191: case 501: case 531: case 532: case 555: case 556: case 621: case 699:
                case 700: case 762: case 1631: case 1632: case 1651: case 1652: case 1661: case 1662:
                case 1802: case 2601: case 2602: case 2603: case 2606:
                    return fields.Bytes(16);
                case 2440: case 2448: case 2449: case 2482: case 2483: case 2484: case 2562: case 2563:
                case 2616: case 2617: case 2622: case 3041: case 3043:
                    return fields.Bytes(24);
                case 2491: case 2581: case 4024:
                    int size = fields.Integer();
                    if (size < 4) throw new InvalidDataException("Некорректная длина блока объекта.");
                    return fields.Bytes(size - 4);
                default: throw new InvalidDataException("Неизвестный атрибут объекта " + code + ", смещение " + (fields.Position - 2));
            }
        }
    }
}
