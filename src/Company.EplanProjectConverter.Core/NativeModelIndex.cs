using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    // A comparison across versions, independent of the later same-version restore snapshot.
    public sealed class NativeModelIndex
    {
        private readonly Dictionary<string, string[]> _groups = new Dictionary<string, string[]>();
        private const string Connections = "Соединения и выводы";
        private readonly List<PathDetail> _paths = new List<PathDetail>();
        private readonly Dictionary<string, string> _missingViewSources = new Dictionary<string, string>();

        private ViewSourceIssue[] _viewIssues = new ViewSourceIssue[0];

        public ViewSourceIssue[] ViewIssues { get { return (ViewSourceIssue[])_viewIssues.Clone(); } }

        public int MissingViewSourceCount { get { return _missingViewSources.Count; } }

        public string MissingViewSource(string key)
        {
            string source;
            return _missingViewSources.TryGetValue(key, out source) ? source : null;
        }

        public static string MissingViewConnection(XElement view, IDictionary<string, string> connections)
        {
            string key = (string)view.Attribute("R2708");
            int id;
            if (view.Name != "O191" || key == null || !key.StartsWith("166/", StringComparison.Ordinal) ||
                !int.TryParse(key.Substring(4), out id) || id <= 0 || key != "166/" + id ||
                connections.ContainsKey(key)) return null;
            return key;
        }

        private NativeModelIndex() { }

        public static bool Equivalent(IEnumerable<string> first, IEnumerable<string> second)
        {
            return Difference(string.Empty, first.ToArray(), second.ToArray()) == null;
        }

        public static string Difference(string group, string[] before, string[] after)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var key in before)
            {
                int count;
                counts.TryGetValue(key, out count);
                counts[key] = count + 1;
            }
            int matched = 0;
            foreach (var key in after)
            {
                int count;
                if (!counts.TryGetValue(key, out count) || count == 0) continue;
                counts[key] = count - 1;
                matched++;
            }
            if (matched == before.Length && matched == after.Length) return null;
            return group + " — всего " + before.Length + " → " + after.Length +
                ", отсутствуют " + (before.Length - matched) + ", добавлены " + (after.Length - matched);
        }

        // P11 includes regenerated graphics and provenance. Compare the engineering values
        // directly, including the difference between an absent and an explicitly empty field.
        private static readonly string[] WireFields =
        {
            "P31002", "P31004", "P31006", "P31011", "P31025", "P31048",
            "P31049", "P31050", "P31059", "P31065", "P31142"
        };

        private static string[] WireValues(XElement node)
        {
            var values = new string[WireFields.Length + 1];
            var properties = node.Element("P11");
            if (properties != null)
                for (int i = 0; i < WireFields.Length; i++)
                    values[i] = (string)properties.Attribute(WireFields[i]);
            values[WireFields.Length] = Structure(node.Element("P150"));
            return values;
        }

        private static string RouteKey(XElement node)
        {
            if (node.Name != "O166") return null;
            var points = (string)node.Attribute("A2551");
            if (!string.IsNullOrEmpty(points))
            {
                // PXF reserialization leaves sub-1e-15 noise around zero. Keep the point
                // sequence, including duplicates. Never round the data written to PXF.
                var route = new System.Text.StringBuilder();
                foreach (var point in points.Split(';'))
                {
                    var coordinates = point.Split('/');
                    if (coordinates.Length != 3) throw new InvalidDataException("Неверная точка маршрута 3D.");
                    foreach (var value in coordinates)
                    {
                        double number;
                        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) ||
                            double.IsNaN(number) || double.IsInfinity(number))
                            throw new InvalidDataException("Неверная координата маршрута 3D.");
                        route.Append(Math.Round(number, 9).ToString("R", CultureInfo.InvariantCulture)).Append('/');
                    }
                }
                points = route.ToString();
            }
            return ProjectSnapshot.Digest(points, Identity(node, "A2552", "A2555", "R2556", "R2557", "A2558"));
        }

        public static string ConnectionKey(NativeConnection link)
        {
            return new PathDetail(link).Key;
        }

        private static string ConnectionIdentity(NativeConnection link, string[] wire, string route)
        {
            // Automatically generated connections may get new IDs. Keep both directed, indexed ends.
            string unresolved = null;
            if (link.Source == null || link.Target == null)
            {
                // Unplaced shields can share two null endpoints. Keep their cable and core identity.
                unresolved = ProjectSnapshot.Digest(Structure(link.Fields.Element("P11")),
                    Identity(link.Fields, "A202", "A214", "A217", "A218", "A402",
                        "A4003", "A4004", "A4005", "A4006"));
            }
            return ProjectSnapshot.Digest(link.Fields.Name.LocalName, link.Source, link.SourcePoint,
                link.Target, link.TargetPoint, (string)link.Fields.Attribute("A201"), (string)link.Fields.Attribute("A205"),
                (string)link.Fields.Attribute("A1381"), (string)link.Fields.Attribute("A1382"), (string)link.Fields.Attribute("A1383"),
                (string)link.Fields.Attribute("A4080"), (string)link.Fields.Attribute("A4081"), unresolved,
                ProjectSnapshot.Digest(wire), route);
        }

        private static string Endpoint(string name, string fallback, int index)
        {
            string label = string.IsNullOrWhiteSpace(name) ? fallback ?? "без объекта" : name;
            if (label.Length > 120) label = label.Substring(0, 119) + "…";
            return label + " [" + index + "]";
        }

        public static string ConnectionDescription(NativeConnection link)
        {
            var node = link.Fields;
            var via = (string)node.Attribute("A4080");
            var cable = node.Element("P150");
            var properties = node.Element("P11");
            if (link.Source == null && link.Target == null && cable != null)
            {
                string designation = (string)cable.Attribute("P20013") + (string)cable.Attribute("P20014");
                string core = properties == null ? null : (string)properties.Attribute("P31004");
                if (!string.IsNullOrEmpty(designation))
                    return (string)node.Attribute("A1") + " · " + designation + " " + core + " (без конечных объектов)";
            }
            return (string)node.Attribute("A1") + " · " +
                Endpoint((string)node.Attribute("A4003"), link.Source, link.SourcePoint) + " → " +
                Endpoint((string)node.Attribute("A4004"), link.Target, link.TargetPoint) +
                (via == null ? "" : " через " + via + " [" + (string)node.Attribute("A4081") + "]");
        }

        // Keep only the information needed to explain a mismatch. A complete
        // native routing record can include a very large coordinate array.
        private sealed class PathDetail
        {
            internal readonly string Key, Id, Kind, Source, Target, Via, Description;
            internal readonly int StartPin, EndPin;

            private readonly string[] _wire;
            private readonly string _definition, _route, _shieldIdentity, _layer;

            internal PathDetail(NativeConnection link)
            {
                _wire = WireValues(link.Fields);
                _route = RouteKey(link.Fields);
                Key = ConnectionIdentity(link, _wire, _route);
                if (link.IsStandaloneShield())
                {
                    // Both PXF exports retain A221, but 2023 can rewrite it during import.
                    _shieldIdentity = Key;
                    Key = ProjectSnapshot.Digest(_shieldIdentity, Identity(link.Fields, "A221"));
                }
                _definition = string.Join("/", new[] { "A1381", "A1382", "A1383" }
                    .Select(name => (string)link.Fields.Attribute(name) ?? "—"));
                // Autoconnecting line layers are graphical. Only explain an already unmatched pair.
                var properties = link.Fields.Element("P11");
                _layer = properties == null ? null : (string)properties.Attribute("P31017");
                Id = (string)link.Fields.Attribute("A1");
                Kind = link.Fields.Name.LocalName;
                Source = link.Source;
                Target = link.Target;
                StartPin = link.SourcePoint;
                EndPin = link.TargetPoint;
                Via = (string)link.Fields.Attribute("A4080");
                Description = ConnectionDescription(link);
            }

            internal int? PinAt(string via, string end, int point)
            {
                if (Source == via && Target == end && EndPin == point) return StartPin;
                if (Target == via && Source == end && StartPin == point) return EndPin;
                return null;
            }

            private bool SameEnds(PathDetail path)
            {
                return path.Source == Source && path.Target == Target && path.StartPin == StartPin && path.EndPin == EndPin;
            }

            private bool CouldUse(PathDetail candidate)
            {
                if (Kind != candidate.Kind) return false;
                if (SameEnds(candidate)) return true;
                return Via != null && (candidate.PinAt(Via, Source, StartPin).HasValue ||
                    candidate.PinAt(Via, Target, EndPin).HasValue);
            }

            private bool SameObjects(PathDetail path)
            {
                return path.Kind == Kind && path.Source == Source && path.Target == Target && path.Via == Via;
            }

            private bool SamePins(PathDetail path)
            {
                return SameObjects(path) && path.StartPin == StartPin && path.EndPin == EndPin;
            }

            internal string Explain(PathDetail[] missing, PathDetail[] added)
            {
                if (_shieldIdentity != null && missing.Count(p => p._shieldIdentity == _shieldIdentity) == 1)
                {
                    var matches = added.Where(p => p._shieldIdentity == _shieldIdentity).Take(2).ToArray();
                    if (matches.Length == 1)
                        return ". В " + matches[0].Id + " изменилось поле A221 экрана кабеля.";
                }
                if (Source != null && Target != null)
                {
                    var pairs = added.Where(SamePins).Take(2).ToArray();
                    if (pairs.Length == 0 && missing.Count(SameObjects) == 1)
                        pairs = added.Where(SameObjects).Take(2).ToArray();
                    if (pairs.Length == 1 && missing.Count(SamePins) == 1)
                    {
                        var other = pairs[0];
                        var differences = new List<string>();
                        if (StartPin != other.StartPin || EndPin != other.EndPin)
                            differences.Add("индексы выводов [" + other.StartPin + "] → [" + other.EndPin + "]");
                        if (_definition != other._definition)
                            differences.Add("определение соединения " + _definition + " → " + other._definition);
                        if (_layer != other._layer)
                            differences.Add("слой линии автосоединения (31017) " + (_layer ?? "нет") + " → " + (other._layer ?? "нет"));
                        if (_route != other._route) differences.Add("маршрут 3D");
                        if (_wire[WireFields.Length] != other._wire[WireFields.Length])
                            differences.Add("обозначение или структура кабеля");
                        for (int i = 0; i < WireFields.Length; i++)
                            if (_wire[i] != other._wire[i]) differences.Add("свойство " + WireFields[i].Substring(1));
                        if (differences.Count > 0)
                            return ". Отличия в " + other.Id + " — " + string.Join(", ", differences) + ".";
                    }
                }
                if (Via == null || Source == null || Target == null || Source == Target ||
                    Via == Source || Via == Target) return "";
                var candidates = added.Where(p => p.Kind == Kind && p.Via == null).ToArray();
                var direct = candidates.Where(SameEnds).Take(2).ToArray();
                var first = candidates.Where(p => p.PinAt(Via, Source, StartPin).HasValue).Take(2).ToArray();
                var last = candidates.Where(p => p.PinAt(Via, Target, EndPin).HasValue).Take(2).ToArray();
                // A unique match in the target is insufficient when two missing paths could use it.
                if (direct.Length != 0)
                {
                    if (direct.Length > 1 || (first.Length != 0 && last.Length != 0) ||
                        missing.Any(p => p != this && p.CouldUse(direct[0]))) return "";
                    return ". В " + direct[0].Id + " сохранены оба вывода, отсутствует механический проход.";
                }
                if (first.Length != 1 || last.Length != 1 ||
                    first[0].PinAt(Via, Source, StartPin) == last[0].PinAt(Via, Target, EndPin) ||
                    missing.Any(p => p != this && (p.CouldUse(first[0]) || p.CouldUse(last[0])))) return "";
                return ". В целевой модели соединение разделено на " + first[0].Id + " и " + last[0].Id +
                    ". Проверьте механический проход.";
            }
        }

        private static IEnumerable<PathDetail> Unmatched(PathDetail[] before, PathDetail[] after)
        {
            var remaining = after.GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Count());
            foreach (var path in before)
            {
                int count;
                if (remaining.TryGetValue(path.Key, out count) && count > 0)
                    remaining[path.Key] = count - 1;
                else
                    yield return path;
            }
        }

        public static IEnumerable<string> ConnectionChanges(IEnumerable<NativeConnection> before,
            IEnumerable<NativeConnection> after)
        {
            return ConnectionChanges(before.Select(p => new PathDetail(p)).ToArray(),
                after.Select(p => new PathDetail(p)).ToArray());
        }

        private static IEnumerable<string> ConnectionChanges(PathDetail[] before, PathDetail[] after)
        {
            // Explanation never changes the acceptance criterion or cancels a missing path.
            var added = Unmatched(after, before).ToArray();
            var missing = Unmatched(before, after).ToArray();
            foreach (var path in missing.Take(12))
                yield return "Не совпало соединение " + path.Description + path.Explain(missing, added);
            foreach (var path in added.Take(12))
                yield return "Добавлено в целевой модели " + path.Description;
        }

        public static string PotentialKey(NativeObject network, IDictionary<string, string> connections)
        {
            if (network.Kind != 192) return network.Key;
            var members = new List<string>();
            foreach (var field in network.Fields)
            {
                if (field.Code != 2722 && field.Code != 2723 && field.Code != 2724 && field.Code != 2725 && field.Code != 2726)
                    throw new InvalidDataException("Неизвестное поле сети " + field.Code);
                foreach (var value in field.Values)
                {
                    string member = value.ToString();
                    if (field.Code == 2722 && !connections.TryGetValue(member, out member))
                        throw new InvalidDataException("Нет соединения сети " + value);
                    members.Add(field.Code + "=" + member);
                }
            }
            return "192/" + ProjectSnapshot.PageIndex(members);
        }

        public static string FunctionKey(NativeObject item)
        {
            var node = NativeObjectPxf.Encode(item);
            return ProjectSnapshot.Digest(item.Key, item.Parent, item.Owner,
                Identity(node, "A145", "A1261", "A1262", "A1263", "A1381", "A1382", "A1383"),
                PinText(node, "A185"), PinText(node, "A186"),
                Structure(node.Element("P144")), Structure(node.Element("P150")),
                Identity(node.Element("P11"), "P20012", "P20013", "P20014", "P20030", "P20034"),
                EmbeddedCores(node));
        }

        // Embedded cores belong to their cable and are absent from the connection table.
        // Keep order and multiplicity even when several cores share both endpoints.
        private static string EmbeddedCores(XElement node)
        {
            if (node.Element("S18x5") == null) return null;
            return ProjectSnapshot.Digest(node.Elements("S18x5").Select(core => ProjectSnapshot.Digest(
                Identity(core, "A4", "R7", "A201", "R203", "A204", "A205", "R206", "A207", "A208",
                    "A1381", "A1382", "A1383"),
                Identity(core.Element("P11"), "P31079_1", "P31079_2"),
                ProjectSnapshot.Digest(WireValues(core)))).ToArray());
        }

        // 2023 omits an empty pin text. Do not collapse whitespace or separators between pins.
        public static string PinText(XElement node, string name)
        {
            return (string)node.Attribute(name) ?? string.Empty;
        }

        private static string Structure(XElement element)
        {
            if (element == null) return null;
            return ProjectSnapshot.Digest(element.Attributes().OrderBy(a => a.Name.LocalName, StringComparer.Ordinal)
                .SelectMany(a => new object[] { a.Name.LocalName, a.Value }).ToArray());
        }

        private static string Identity(XElement item, params string[] keys)
        {
            return ProjectSnapshot.Digest(keys.Select(k => item == null ? null : (string)item.Attribute(k)).Cast<object>().ToArray());
        }

        private static string PageKey(XElement node)
        {
            var structure = node.Element("P49");
            if (structure == null) throw new InvalidDataException("Нет структуры страницы.");
            return ProjectSnapshot.Digest(Identity(node, "A1", "A1101", "A1102", "A1103"),
                Structure(structure));
        }

        private static string PartKey(NativePartReference part)
        {
            return ProjectSnapshot.Digest(part.Position, part.Number, part.Variant, part.Quantity,
                part.Assembly, part.AssemblyMember);
        }

        public static string[] PartKeys(IEnumerable<NativePartReference> parts, IDictionary<string, string> connections)
        {
            // Preserve each owner's whole bill of materials, including on parallel links.
            return parts.GroupBy(p => p.Owner).Select(group =>
            {
                string owner = group.Key;
                if (owner.StartsWith("18/", StringComparison.Ordinal))
                {
                    string path;
                    if (!connections.TryGetValue(owner, out path))
                        throw new InvalidDataException("Нет соединения для ссылки на изделие " + owner);
                    owner = "18/" + path;
                }
                return ProjectSnapshot.Digest(owner, ProjectSnapshot.PageIndex(group.Select(PartKey)));
            }).ToArray();
        }

        private void Capture(IEnumerable<XElement> pages, IEnumerable<NativeObject> functions,
            IEnumerable<NativeConnection> links, IEnumerable<NativeObject> points, IEnumerable<NativeObject> potentials,
            IEnumerable<string> forms, IEnumerable<NativeObject> placements, IEnumerable<XElement> articles,
            IEnumerable<NativePartReference> parts)
        {
            _groups.Add("Страницы", pages.Select(PageKey).ToArray());
            _groups.Add("Функции и выводы", functions.Select(FunctionKey).ToArray());
            var connections = new Dictionary<string, string>();
            foreach (var link in links)
            {
                var detail = new PathDetail(link);
                connections.Add(detail.Id, detail.Key);
                _paths.Add(detail);
            }
            _groups.Add(Connections, connections.Values.ToArray());
            _groups.Add("Точки разрыва", points.Select(x => x.Key).ToArray());
            _groups.Add("Потенциалы", potentials.Select(x => PotentialKey(x, connections)).ToArray());
            _groups.Add("Формы и рамки", forms.ToArray());
            _groups.Add("Размещения", placements.Select(p => PlacementKey(p, connections)).ToArray());
            _groups.Add("Изделия", articles.Select(x => Identity(x, "A1", "A2041", "A2042")).ToArray());
            _groups.Add("Наборы изделий по владельцам", PartKeys(parts, connections));
        }

        private const string Files = "Документы и изображения";

        private static string[] Attachments(NativeArchive data)
        {
            var snapshot = new ProjectSnapshot();
            using (var hash = SHA256.Create())
            {
                foreach (var name in data.Names)
                {
                    var group = name.StartsWith("DOC/", StringComparison.OrdinalIgnoreCase) ? "DOC" :
                        name.StartsWith("Images/", StringComparison.OrdinalIgnoreCase) ? "Images" : null;
                    if (group == null) continue;
                    snapshot.Add(group, name.Substring(group.Length + 1).Replace('/', '\\'),
                        Convert.ToBase64String(hash.ComputeHash(data.Read(name))));
                }
            }
            return snapshot.Rows.ToArray();
        }

        public static string ContourKey(XElement node, string parent, string owner)
        {
            // Existing geometry can be saved under a new application build after the import.
            var copy = new XElement(node);
            copy.DescendantsAndSelf().Attributes("Build").Remove();
            return ProjectSnapshot.Digest(parent, owner, copy.ToString(SaveOptions.DisableFormatting));
        }

        private static string FormKey(XElement form)
        {
            return form.Name == "O169" ? ContourKey(form, null, null) : (string)form.Attribute("A1");
        }

        private string PlacementKey(NativeObject item, IDictionary<string, string> connections)
        {
            if (item.IsFormPlacement) return ContourKey(NativeObjectPxf.Encode(item), item.Parent, item.Owner);
            if (item.Kind == 191)
            {
                var part = NativeObjectPxf.Encode(item);
                string missing = MissingViewConnection(part, connections);
                if (missing != null) _missingViewSources.Add(item.Key, missing);
                string connection;
                connections.TryGetValue((string)part.Attribute("R2708") ?? "", out connection);
                return ProjectSnapshot.Digest(item.Key, item.Parent, item.Owner, missing, connection,
                    Identity(part, "R9", "R2708", "A2719"));
            }
            if (item.Kind != 190 && item.Kind != 42 && item.Kind != 97 && item.Kind != 91) return item.Key;
            var node = NativeObjectPxf.Encode(item);
            return ProjectSnapshot.Digest(item.Key, item.Parent, item.Owner,
                Identity(node, "A2717", "A2718", "A2719", "A794", "A1261", "A1262", "A1263", "A1671", "R9"),
                Identity(node.Element("S94x1751"), "A1730", "A1732"));
        }

        public static NativeModelIndex FromSource(NativeBackup source)
        {
            var result = new NativeModelIndex();
            result._groups.Add(Files, Attachments(source.Data));
            result.Capture(source.Pages, source.Functions, source.Connections, source.InterruptionPoints,
                source.Potentials, source.Forms.Select(FormKey), source.Instances,
                source.Parts.Articles, source.Parts.References);
            if (result.MissingViewSourceCount > 0)
            {
                var pages = source.Pages.ToDictionary(p => (string)p.Attribute("A1"), ViewSourceIssue.Label);
                var issues = new List<ViewSourceIssue>();
                foreach (var item in source.Instances.Where(x => x.Kind == 191))
                {
                    string connection = result.MissingViewSource(item.Key);
                    if (connection == null) continue;
                    string label;
                    pages.TryGetValue(item.Owner ?? "", out label);
                    issues.Add(new ViewSourceIssue(item.Owner, label, item.Parent, item.Key, connection));
                }
                result._viewIssues = issues.ToArray();
            }
            return result;
        }

        private static byte[] ReadTable(string file, ref long remaining)
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Ссылка в рабочей копии.");
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            using (var buffer = new BinaryReader(stream))
            {
                if (stream.Length > (256 << 20) || (remaining -= stream.Length) < 0)
                    throw new InvalidDataException("Превышен размер данных для сверки.");
                var bytes = buffer.ReadBytes((int)stream.Length);
                if (bytes.Length != stream.Length) throw new EndOfStreamException();
                return bytes;
            }
        }

        // Only for an isolated 2023 project after the API has closed it. No writes or filesystem copy.
        public IEnumerable<string> CompareClosedTarget(string project)
        {
            var other = new NativeModelIndex();
            string db = Path.ChangeExtension(project, ".edb");
            if (!ConversionCoordinator.IsAbsolute(project) ||
                !string.Equals(Path.GetExtension(project), ".elk", StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(project) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(db) & FileAttributes.ReparsePoint) != 0 ||
                File.Exists(Path.Combine(db, "NeedsDiagnostics.marker")))
                throw new InvalidDataException("Не подтверждена рабочая копия EPLAN 2023.");
            using (var link = new FileStream(project, FileMode.Open, FileAccess.Read, FileShare.None))
            using (var text = new StreamReader(link, System.Text.Encoding.Unicode))
            {
                if (link.Length > 65536 || text.ReadLine() != Path.GetFileName(db) || text.ReadLine() != "15.0")
                    throw new InvalidDataException("Не подтверждена схема базы 15.0.");
                long remaining = 1024L << 20;
                Func<string, byte[]> read = name => ReadTable(Path.Combine(db, name), ref remaining);
                var reader = new NativeRecordReader(read("Blob.eod"), read("XBlob.eod"));
                Func<string, IEnumerable<NativeRecord>> rows = name =>
                    reader.Read(name, read(name + ".eox"), read(name + ".eod"));
                other.Capture(rows("Page").Select(NativePagePxf.Decode), rows("Function").Select(NativeObject.Decode),
                    rows("Connection").Select(NativeConnection.Decode), rows("IPoint").Select(NativeObject.Decode),
                    rows("Potential").Select(NativeObject.Decode), rows("Form").Select(row => row.Kind == 169
                        ? FormKey(NativeObjectPxf.Encode(NativeObject.Decode(row))) : row.Kind + "/" + row.Id),
                    rows("Instance").Select(NativeObject.Decode),
                    rows("Article").Select(x => NativeObjectPxf.Encode(NativeObject.Decode(x))),
                    rows("ArticleRef").Select(NativePartReference.Decode));
                var snapshot = new ProjectSnapshot();
                foreach (var group in new[] { "DOC", "Images" }) snapshot.AddFiles(group, Path.Combine(db, group));
                other._groups.Add(Files, snapshot.Rows.ToArray());
            }
            var differences = _groups.Select(g => Difference(g.Key, g.Value, other._groups[g.Key]))
                .Where(difference => difference != null).ToList();
            if (differences.Count != 0)
                differences.AddRange(ConnectionChanges(_paths.ToArray(), other._paths.ToArray()));
            return differences;
        }
    }
}
