using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    public static partial class NativeObjectPxf
    {
        internal static XElement[] ProjectObjects(IEnumerable<NativeRecord> rows)
        {
            var objects = rows.Select(NativeObject.Decode).ToArray();
            var definitions = objects.Where(item => item.Kind == 219).ToDictionary(item => item.Key);
            return objects.Select(item =>
            {
                var result = Encode(item);
                if (item.Kind != 219) return result;
                // A project can store the inherited field only on the parent definition.
                var seen = new HashSet<string>();
                var current = item;
                while (!current.Fields.Any(f => f.Code == 2856))
                {
                    var parent = current.Fields.SingleOrDefault(f => f.Code == 2841);
                    if (parent == null) break;
                    if (!seen.Add(current.Key) || !definitions.TryGetValue((string)parent.Values.Single(), out current))
                        throw new InvalidDataException("Не найдена родительская структура " + item.Key);
                }
                if (item != current)
                {
                    var value = current.Fields.SingleOrDefault(f => f.Code == 2856);
                    if (value != null) result.SetAttributeValue("A2856", Format(2856, value.Values.Single()));
                }
                return result;
            }).ToArray();
        }

        private static bool ProjectDefaults(XElement node, int kind)
        {
            switch (kind)
            {
                case 14: Set(node, 0, 135); break;
                case 211: case 261: case 263: break;
                case 76:
                    Set(node, 1, 1422, 1423);
                    Set(node, 0, 1427, 1428, 1433, 1434, 1435);
                    Set(node, "0.18", 1429);
                    break;
                case 116:
                    Set(node, "", 2021, 2022, 2025, 2027, 2031, 2032, 2033, 2034, 2035, 2036);
                    Set(node, 0, 2029, 2030);
                    break;
                case 217: Set(node, 0, 4049); break;
                case 218: case 256:
                    Set(node, 0, 2904, 2906, 2908, 2925, 2926, 4049);
                    break;
                case 219:
                    Set(node, 0, 2847, 2848, 2851, 2855, 4049);
                    Set(node, -1, 2856);
                    Set(node, "", 2857);
                    break;
                case 254: Set(node, 0, 123); break;
                default: return false;
            }
            Set(node, 0, 3, 13, 14);
            return true;
        }
    }
}
