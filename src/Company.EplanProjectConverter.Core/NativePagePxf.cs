using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    // Only a page fragment, never a complete project. Fail on unknown attributes.
    public static class NativePagePxf
    {
        private static XElement Page(NativeRecord record)
        {
            var page = new XElement("O4", new XAttribute("Build", record.Build),
                new XAttribute("A1", "4/" + record.Id));
            NativeFields.Defaults(page, 0, 3, 13, 14, 50, 406, 407, 4043, 4049);
            NativeFields.Defaults(page, 1, 47, 59, 404, 431);
            NativeFields.Defaults(page, 64, 405);
            NativeFields.Defaults(page, new string('0', 32), 699);
            NativeFields.Defaults(page, Guid.Empty.ToString(), 700);
            NativeFields.Defaults(page, "", 1102, 1103);
            return page;
        }

        internal static XElement Report(int build)
        {
            var item = new XElement("S75x5", new XAttribute("Build", build));
            NativeFields.Defaults(item, 0, 3, 13, 14, 189, 1411, 2171, 2172, 2173, 2174, 2175, 2176, 2177, 2178, 2179,
                2188, 2189, 2192, 2193, 2194, 2195, 2197, 4062, 4063, 4084, 4085);
            NativeFields.Defaults(item, "", 1402, 1403, 1404, 1405, 1406, 1407, 1410, 1417, 1418, 1419, 2180, 2181,
                2182, 2183, 2184, 2185, 2190, 2191, 2196, 2198);
            NativeFields.Defaults(item, 99, 2199);
            return item;
        }

        private static string PagePart(XElement page, string key)
        {
            var value = (string)page.Element("P49").Attribute(key) ?? "";
            uint number;
            return uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number)
                ? number.ToString("D10", CultureInfo.InvariantCulture) : value;
        }

        internal static XElement[] Sort(IEnumerable<NativeRecord> pages, XElement[] locations)
        {
            var ranks = locations.ToDictionary(item => (string)item.Attribute("A1"), item => (double)item.Attribute("A83"));
            return pages.Select(row =>
            {
                var order = new double[7];
                var node = Decode(row, (slot, key) =>
                {
                    if (!ranks.TryGetValue(key, out order[slot]))
                        throw new InvalidDataException("Не найден идентификатор структуры страницы " + key);
                });
                return new { Node = node, Order = order };
            }).OrderBy(p => p.Order[0]).ThenBy(p => p.Order[1]).ThenBy(p => p.Order[2])
                .ThenBy(p => p.Order[3]).ThenBy(p => p.Order[4]).ThenBy(p => p.Order[5]).ThenBy(p => p.Order[6])
                .ThenBy(p => PagePart(p.Node, "P11012"), StringComparer.Ordinal)
                .ThenBy(p => PagePart(p.Node, "P11013"), StringComparer.Ordinal).Select(p => p.Node).ToArray();
        }

        public static XElement Decode(NativeRecord record)
        {
            return Decode(record, null);
        }

        private static XElement Decode(NativeRecord record, Action<int, string> rank)
        {
            if (record.Kind != 4) throw new InvalidDataException("Ожидалась страница.");
            var fields = new NativeFields(record);
            var page = Page(record);
            var node = page;
            var seen = new HashSet<int>();
            int code;
            while ((code = fields.Next()) != 0)
            {
                bool report = node != page;
                if (report ? code == 1400 : code == 11 || code == 49)
                {
                    node.Add(fields.Properties(code));
                    continue;
                }
                if (!seen.Add(code)) throw new InvalidDataException("Повтор атрибута " + code);
                if (code == 5 && !report && fields.Word() == 75)
                {
                    node = Report(record.Build);
                    page.Add(node);
                    seen.Clear();
                    continue;
                }
                if (report)
                {
                    if (code == 7) node.SetAttributeValue("R7", fields.Reference());
                    else node.SetAttributeValue("A" + code, ReportValue(fields, code));
                }
                else if (code >= 51 && code <= 58)
                {
                    fields.Integer(); // Internal identifiers absent from O4.
                }
                else if (code >= 981 && code <= 994)
                {
                    string key = fields.Reference();
                    if (rank != null && code <= 987) rank(code - 981, key);
                }
                else node.SetAttributeValue("A" + code, PageValue(fields, code));
            }
            if (page.Attribute("A1101") == null || page.Element("P49") == null)
                throw new InvalidDataException("Не прочитано имя страницы.");
            return page;
        }

        private static object PageValue(NativeFields fields, int code)
        {
            switch (code)
            {
                case 3: return fields.Word();
                case 47: case 404: case 4043: return fields.Byte();
                case 48: return fields.Long();
                case 50: return fields.Integer();
                case 59: return fields.Coordinate();
                case 699: return fields.Long().ToString("x16") + fields.Long().ToString("x16");
                case 1101: case 1102: case 1103: return fields.Text();
                default: throw new InvalidDataException("Неизвестное поле страницы " + code);
            }
        }

        internal static object ReportValue(NativeFields fields, int code)
        {
            if (code >= 2172 && code <= 2179) return fields.Word();
            if (code >= 2180 && code <= 2185) return fields.Text();
            switch (code)
            {
                case 2186: return fields.Reference();
                case 2189: return fields.Integer();
                case 4: case 1416: case 2192: case 2193: case 2194: case 2195: case 2197: case 4062: case 4063: return fields.Word();
                case 1409: return fields.Long();
                case 1411: case 1414: case 2171: return fields.Byte();
                case 2199: return fields.Integer();
                case 1402: case 1403: case 1404: case 1405: case 1406: case 1407: case 1408: case 1410:
                case 1412: case 1413: case 1415: case 1417: case 1418: case 1419: case 2187: case 2196:
                    return fields.Text();
                default: throw new InvalidDataException("Неизвестное поле отчёта " + code);
            }
        }
    }
}
