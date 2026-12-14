using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Company.EplanProjectConverter.Core;

namespace Company.EplanProjectConverter.Tests
{
    internal static partial class NativeXmlComparison
    {
        private static byte[] ImageData(string stream)
        {
            const string prefix = "#,1,1{1,2,16,1,1,";
            if (!stream.StartsWith(prefix, StringComparison.Ordinal) || !stream.EndsWith("}", StringComparison.Ordinal))
                throw new InvalidDataException("Unexpected image stream");
            var fields = stream.Substring(prefix.Length, stream.Length - prefix.Length - 1).Split(',');
            if (int.Parse(fields[0]) != fields.Length - 1) throw new InvalidDataException("Image length mismatch");
            return fields.Skip(1).Select(b => byte.Parse(b)).ToArray();
        }

        private static byte[] Pixels(Bitmap bitmap)
        {
            var area = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var pixels = bitmap.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = checked(bitmap.Width * 4);
                var data = new byte[checked(stride * bitmap.Height)];
                for (int y = 0; y < bitmap.Height; y++)
                    Marshal.Copy(IntPtr.Add(pixels.Scan0, y * pixels.Stride), data, y * stride, stride);
                return data;
            }
            finally { bitmap.UnlockBits(pixels); }
        }

        private static void CompareImage(XElement expected, XElement actual)
        {
            using (var a = new MemoryStream(ImageData(expected.Value)))
            using (var b = new MemoryStream(ImageData(actual.Value)))
            using (var source = new Bitmap(a))
            using (var result = new Bitmap(b))
            {
                if (source.Size != result.Size || !Pixels(source).SequenceEqual(Pixels(result)))
                    throw new InvalidDataException("Image pixels mismatch");
            }
            // EPLAN recompresses these PNGs. Compare all other XML fields normally.
            expected.RemoveNodes();
            actual.RemoveNodes();
        }

        private static void ComparePage(XElement actual, XElement expected, bool checkImages = false)
        {
            var generated = actual.DescendantsAndSelf().GetEnumerator();
            foreach (var node in expected.DescendantsAndSelf())
            {
                if (!generated.MoveNext() || generated.Current.Name != node.Name ||
                    generated.Current.Elements().Count() != node.Elements().Count())
                    throw new InvalidDataException("Page tree mismatch " + expected.Attribute("A1") + " at " +
                        node.Name + " " + node.Attribute("A1"));
                var item = generated.Current;
                if (node.Name == "Stream" && item.Value.StartsWith("#,1,1{1,2,", StringComparison.Ordinal))
                {
                    // The project-level geometry check also compares page images.
                    if (!node.Value.StartsWith("#,1,1{1,2,", StringComparison.Ordinal))
                        throw new InvalidDataException("Unexpected image stream");
                    if (checkImages) CompareImage(node, item);
                }
                else if (!node.HasElements && node.Value != item.Value)
                    throw new InvalidDataException("Page text mismatch " + node.Name);
                var attrs = node.Attributes().Where(a => node.Name != "S157x5" || a.Name != "A2054" ||
                    item.Attribute("A2054") != null).ToArray();
                if (attrs.Length != item.Attributes().Count() || attrs.Any(a => (string)item.Attribute(a.Name) != a.Value))
                    throw new InvalidDataException("Page attribute mismatch " + node.Name + " " + node.Attribute("A1") +
                        " vs " + item.Attribute("A1") + " in " + expected.Attribute("A1") + " " +
                        string.Join(", ", attrs.Where(a => (string)item.Attribute(a.Name) != a.Value).Select(a => a.Name)) +
                        " extra " + string.Join(",", item.Attributes().Where(a => node.Attribute(a.Name) == null).Select(a => a.Name)));
            }
            if (generated.MoveNext()) throw new InvalidDataException("Extra page items");
        }

        private static void CompareSettings(XElement settings, XElement expected)
        {
            // EPLAN can change its backup dialog between the export and creating the ZW1.
            int changed = 0;
            foreach (string name in new[] { "BackupPath", "CopyReferences", "Description", "SubPaths" })
            {
                Func<XElement, XElement> find = root => root.Descendants("MOD")
                    .Where(m => (string)m.Attribute("name") == "BakBackupDlgGui").Elements("LEV1")
                    .Where(l => (string)l.Attribute("name") == "Projects").Elements("Setting")
                    .SingleOrDefault(n => (string)n.Attribute("name") == name);
                var a = find(settings);
                var b = find(expected);
                if (a != null && b != null && !XNode.DeepEquals(a, b))
                {
                    b.ReplaceNodes(a.Nodes().ToArray());
                    changed++;
                }
            }
            ComparePage(settings, expected);
            Console.WriteLine("Settings {0}, values {1}, differing backup dialog entries {2}",
                settings.Descendants("Setting").Count(), settings.Descendants("Val").Count(), changed);
        }

        // Only the test uses a reference EPJ. The reader receives the ZW1 alone.
        public static int CompareRecords(string archive, string reference)
        {
            try
            {
                var sample = NativeBackup.ReadRecords(Path.GetFullPath(archive));
                bool settingsChecked = false, projectChecked = false;
                var project = new XElement(sample.Project);
                var metadata = sample.ProjectObjects.ToDictionary(n => (string)n.Attribute("A1"));
                int changes = 0;
                var links = sample.SymbolLinks().GetEnumerator();
                var libraries = sample.SymbolLibraries().GetEnumerator();
                var articles = sample.Parts.Articles.AsEnumerable().GetEnumerator();
                int articleTimestamps = 0;
                // Standalone contours are absent from the reference export. Check them against the native archive separately.
                var forms = sample.FormTrees().Where(f => f.Name != "O169").GetEnumerator();
                var trees = sample.PageTrees().GetEnumerator();
                var locations = sample.Locations.GetEnumerator();
                var layerNumbers = new System.Collections.Generic.HashSet<string>(
                    sample.Layers.Select(layer => (string)layer.Attribute("A1426")));
                var exportOnly = new System.Collections.Generic.HashSet<string>();
                var layers = sample.Layers.GetEnumerator();
                var layerIds = new System.Collections.Generic.HashSet<string>();
                int completePages = 0;
                var items = sample.Pages.Concat(sample.Connections.Select(c => c.ExchangeElement())
                    .Where(c => c != null)).ToDictionary(p => (string)p.Attribute("A1"));
                int exportedLinks = items.Count - sample.Pages.Length;
                var blocks = sample.Blocks.ToDictionary(b => "5/" + b.Id);
                int blockAttributes = 0, checkedParents = 0;
                int geometryAttributes = 0, images = 0;
                var geometry = sample.Geometry.ToDictionary(item => item.Key);
                var placements = sample.Instances.Where(o => !o.IsFormPlacement).ToArray();
                var display = sample.PlaceholderTexts.Concat(sample.PropertyViews).ToArray();
                var points = sample.InterruptionPoints.Concat(sample.Potentials.Where(p => p.Kind != 192)).ToArray();
                var records = sample.Functions.Concat(display).Concat(points).Concat(placements).ToDictionary(f => f.Key);
                var objectTags = new System.Collections.Generic.HashSet<string>(records.Values.Select(f => "O" + f.Kind));
                int functionAttributes = 0, missingTimes = 0, streams = 0;
                int placementAttributes = 0, displayAttributes = 0, pointAttributes = 0;
                var placementKeys = new System.Collections.Generic.HashSet<string>(placements.Select(o => o.Key));
                var placementTags = new System.Collections.Generic.HashSet<string>(placements.Select(o => "O" + o.Kind));
                int pageAttributes = 0;
                int linkAttributes = 0;
                int separate = 0;
                using (var xml = XmlReader.Create(reference, new XmlReaderSettings
                    { IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16L << 30 }))
                {
                    while (xml.Read())
                    {
                        if (xml.NodeType != XmlNodeType.Element) continue;
                        if (xml.Name == "ESymLib")
                        {
                            if (!links.MoveNext()) throw new InvalidDataException("Missing symbol link");
                            using (var sub = xml.ReadSubtree()) ComparePage(links.Current, XElement.Load(sub));
                            continue;
                        }
                        if (xml.Name == "O46")
                        {
                            if (!libraries.MoveNext()) throw new InvalidDataException("Missing symbol library");
                            var library = libraries.Current;
                            int symbols = 0, variants = 0;
                            using (var sub = xml.ReadSubtree())
                            using (var definitions = library.Symbols().GetEnumerator())
                            {
                                sub.Read();
                                if (library.Header.Attributes().Count() != sub.AttributeCount ||
                                    library.Header.Attributes().Any(a => a.Value != sub.GetAttribute(a.Name.LocalName)))
                                    throw new InvalidDataException("Library header mismatch " + library.Name);
                                bool properties = false;
                                while (sub.Read())
                                {
                                    if (sub.NodeType != XmlNodeType.Element) continue;
                                    XElement symbolXml;
                                    using (var part = sub.ReadSubtree()) symbolXml = XElement.Load(part);
                                    if (!properties && symbolXml.Name == "P11")
                                    {
                                        ComparePage(library.Header.Element("P11"), symbolXml);
                                        properties = true;
                                        continue;
                                    }
                                    if (symbolXml.Name != "O20" || !definitions.MoveNext())
                                        throw new InvalidDataException("Missing symbol " + symbolXml.Name);
                                    ComparePage(definitions.Current, symbolXml, true);
                                    symbols++;
                                    variants += symbolXml.Elements("O45").Count();
                                }
                                if (!properties || definitions.MoveNext()) throw new InvalidDataException("Symbol tree mismatch");
                            }
                            Console.WriteLine("Library {0}, symbols {1}, variants {2}, detached variants/instances {3}/{4}",
                                library.Name, symbols, variants, library.DetachedVariants, library.DetachedInstances);
                            continue;
                        }
                        if (xml.Name == "O14")
                        {
                            string exported = xml.GetAttribute("Build");
                            if (exported != (string)project.Attribute("Build") &&
                                xml.GetAttribute("A134").EndsWith("." + exported, StringComparison.Ordinal) &&
                                (int)project.Attribute("Build") > int.Parse(exported))
                            {
                                Console.WriteLine("Project build differs from earlier export {0} -> {1}",
                                    exported, project.Attribute("Build").Value);
                                project.SetAttributeValue("Build", exported);
                            }
                            if (project.Attributes().Count() != xml.AttributeCount ||
                                project.Attributes().Any(a => a.Value != xml.GetAttribute(a.Name.LocalName)))
                                throw new InvalidDataException("Project header mismatch");
                            continue;
                        }
                        if (xml.Depth == 2 && xml.Name == "P11")
                        {
                            XElement properties;
                            using (var sub = xml.ReadSubtree()) properties = XElement.Load(sub);
                            var group = project.Element("P11");
                            foreach (string key in new[] { "P10517", "P10518" })
                            {
                                if ((string)group.Attribute(key) == (string)properties.Attribute(key)) continue;
                                properties.SetAttributeValue(key, (string)group.Attribute(key));
                                changes++;
                            }
                            ComparePage(group, properties);
                            projectChecked = true;
                            continue;
                        }
                        if (xml.Depth == 2 && new[] { "O211", "O116", "O217", "O218", "O219", "O254", "O256", "O261", "O263" }.Contains(xml.Name))
                        {
                            string id = xml.GetAttribute("A1");
                            using (var sub = xml.ReadSubtree()) ComparePage(metadata[id], XElement.Load(sub));
                            metadata.Remove(id);
                            continue;
                        }
                        if (xml.Depth == 2 && xml.Name == "O117")
                        {
                            if (!articles.MoveNext()) throw new InvalidDataException("Missing part");
                            XElement partXml;
                            using (var sub = xml.ReadSubtree()) partXml = XElement.Load(sub);
                            if (articles.Current.Attribute("A2054") == null && partXml.Attribute("A2054") != null)
                            {
                                // Export assigns a timestamp when none is present in the stored record.
                                partXml.Attribute("A2054").Remove();
                                articleTimestamps++;
                            }
                            ComparePage(articles.Current, partXml);
                            continue;
                        }
                        if (xml.Name == "W3Settings")
                        {
                            using (var sub = xml.ReadSubtree()) CompareSettings(sample.Settings, XElement.Load(sub));
                            settingsChecked = true;
                            continue;
                        }
                        if (xml.Name == "O76")
                        {
                            string number = xml.GetAttribute("A1426");
                            if (!layerNumbers.Contains(number))
                            {
                                if (!exportOnly.Add(number)) throw new InvalidDataException("Duplicate extra layer");
                                continue;
                            }
                            if (!layers.MoveNext()) throw new InvalidDataException("Missing layer");
                            XElement layer;
                            using (var sub = xml.ReadSubtree()) layer = XElement.Load(sub);
                            var generated = (XElement)layers.Current;
                            // Export assigns fresh O76 keys. Placements use A1426 via A411.
                            if (!layerIds.Add((string)generated.Attribute("A1")))
                                throw new InvalidDataException("Duplicate native layer ID");
                            layer.SetAttributeValue("A1", (string)generated.Attribute("A1"));
                            ComparePage(generated, layer);
                            continue;
                        }
                        if (xml.Name == "O6")
                        {
                            if (!locations.MoveNext()) throw new InvalidDataException("Extra location");
                            using (var sub = xml.ReadSubtree()) ComparePage((XElement)locations.Current, XElement.Load(sub));
                            continue;
                        }
                        bool geometryRoot = (xml.Name == "O161" || xml.Name == "O229") && geometry.ContainsKey(xml.GetAttribute("A1"));
                        if (!geometryRoot && xml.Name != "O51" && xml.Name != "O21" && !objectTags.Contains(xml.Name) && xml.Name != "O4" && xml.Name != "O166" && xml.Name != "O233" && xml.Name != "O18") continue;
                        // Master data can reuse a placement key. Match within the project pages only.
                        if (placementTags.Contains(xml.Name) && xml.Name != "O255") continue;
                        XElement expected;
                        using (var sub = xml.ReadSubtree()) expected = XElement.Load(sub);
                        if (expected.Name == "O51" || expected.Name == "O21")
                        {
                            if (!forms.MoveNext()) throw new InvalidDataException("Missing form");
                            ComparePage(forms.Current, expected);
                        }
                        if (expected.Name == "O4")
                        {
                            if (!trees.MoveNext()) throw new InvalidDataException("Missing page");
                            ComparePage(trees.Current, expected);
                            completePages++;
                        }
                        foreach (var element in expected.DescendantsAndSelf())
                        {
                            string key = (string)element.Attribute("A1");
                            bool isBlock = element.Name == "O5" && expected.Name == "O4";
                            bool isGeometry = (element.Name == "O161" || element.Name == "O229") && geometry.ContainsKey(key);
                            bool isRecord = isGeometry || isBlock || objectTags.Contains(element.Name.LocalName);
                            if (!isRecord && element.Name != "O4" && element.Name != "O166" && element.Name != "O233" && element.Name != "O18") continue;
                            NativeObject record = isGeometry ? geometry[key] : isBlock ? NativeObject.Decode(blocks[key]) : isRecord ? records[key] : null;
                            if (record != null && record.Owner != null && element != expected)
                            {
                                if (record.Owner != (string)expected.Attribute("A1") ||
                                    record.Parent != (string)element.Parent.Attribute("A1"))
                                    throw new InvalidDataException("Parent mismatch " + key);
                                checkedParents++;
                            }
                            var actual = isRecord ? NativeObjectPxf.Encode(record) : items[key];
                            var fragment = new XElement(element.Name, element.Attributes());
                            foreach (var child in element.Elements())
                            {
                                if (child.Name.LocalName.StartsWith("O", StringComparison.Ordinal) || child.Name == "ExternalFile")
                                {
                                    if (element.Name == "O4") separate++;
                                }
                                else fragment.Add(child);
                            }
                            if (isRecord)
                            {
                                var objects = fragment.Elements("S157x5").ToArray();
                                var sources = record.Fields.Where(f => f.Code == 5 && f.Child.Kind == 157).ToArray();
                                if (objects.Length != sources.Length) throw new InvalidDataException("S157 count mismatch " + key);
                                for (int i = 0; i < objects.Length; i++)
                                {
                                    // The exporter supplies a timestamp only when the native field is absent.
                                    var time = objects[i].Attribute("A2054");
                                    if (time == null || sources[i].Child.Fields.Any(f => f.Code == 2054)) continue;
                                    if ((long)time <= 0) throw new InvalidDataException("Invalid timestamp " + key);
                                    time.Remove();
                                    missingTimes++;
                                }
                            }
                            if (isGeometry && actual.Name == "O161" && actual.Element("Stream").Value.StartsWith("#,1,1{1,2,", StringComparison.Ordinal))
                            {
                                CompareImage(fragment.Element("Stream"), actual.Element("Stream"));
                                images++;
                            }
                            foreach (var node in fragment.DescendantsAndSelf().Concat(actual.DescendantsAndSelf()))
                            {
                                var ordered = node.Attributes().OrderBy(a => a.Name.LocalName, StringComparer.Ordinal).ToList();
                                node.ReplaceAttributes(ordered);
                            }
                            if (!XNode.DeepEquals(fragment, actual)) throw new InvalidDataException("Record mismatch " + key);
                            int fields = actual.DescendantsAndSelf().Attributes().Count();
                            if (isRecord)
                            {
                                if (isGeometry)
                                {
                                    geometryAttributes += fields;
                                    geometry.Remove(key);
                                    continue;
                                }
                                if (isBlock)
                                {
                                    blockAttributes += fields;
                                    blocks.Remove(key);
                                    continue;
                                }
                                if (placementKeys.Contains(key)) placementAttributes += fields;
                                else if (actual.Name == "O52" || actual.Name == "O155") displayAttributes += fields;
                                else if (actual.Name == "O70" || actual.Name == "O93" || actual.Name == "O234") pointAttributes += fields;
                                else functionAttributes += fields;
                                streams += actual.Descendants("Stream").Count();
                                records.Remove(key);
                                continue;
                            }
                            if (actual.Name == "O4") pageAttributes += fields;
                            else linkAttributes += fields;
                            items.Remove(key);
                        }
                    }
                }
                if (!projectChecked || metadata.Count != 0) throw new InvalidDataException("Unmatched project objects");
                Console.WriteLine("Project metadata {0}, differing last-backup properties {1}", sample.ProjectObjects.Length, changes);
                if (exportOnly.Count != 0)
                {
                    // An export can include additional platform layers absent from the backup.
                    // Refuse to treat them as unused until we check every placement in the EPJ.
                    using (var scan = XmlReader.Create(reference, new XmlReaderSettings
                        { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16L << 30 }))
                    {
                        while (scan.Read())
                        {
                            if (scan.NodeType == XmlNodeType.Element && exportOnly.Contains(scan.GetAttribute("A411")))
                                throw new InvalidDataException("Referenced layer missing from backup");
                        }
                    }
                }
                Console.WriteLine("Layers by number and name {0}, export-only layers without A411 {1}", layerIds.Count, exportOnly.Count);
                if (articles.MoveNext() || forms.MoveNext() || links.MoveNext() || libraries.MoveNext() || layers.MoveNext() || !settingsChecked || trees.MoveNext() || locations.MoveNext()) throw new InvalidDataException("Extra tree or location");
                Console.WriteLine("Part cards {0}, export timestamps excluded {1}, auxiliary records {2}",
                    sample.Parts.Articles.Length, articleTimestamps, sample.Parts.Auxiliary.Length);
                Console.WriteLine("Part references {0}, assemblies {1}, without card {2}, blank {3}",
                    sample.Parts.References.Length, sample.Parts.References.Count(r => r.Assembly),
                    sample.Parts.WithoutCard, sample.Parts.References.Count(r => string.IsNullOrWhiteSpace(r.Number)));
                Console.WriteLine("Form and plot frame trees {0}, additional contours {1}",
                    sample.Forms.Count(f => f.Name != "O169"), sample.Forms.Count(f => f.Name == "O169"));
                Console.WriteLine("Complete page trees {0}, locations {1}", completePages, sample.Locations.Length);
                if (sample.Pages.Length == 0 || items.Count != 0 || records.Count != 0 || blocks.Count != 0 || geometry.Count != 0) throw new InvalidDataException("Unmatched records");
                int pending = sample.Connections.Count(c => c.RequiresModelCheck);
                Console.WriteLine("Page records {0}, attributes {1}, direct child objects/files counted separately {2}",
                    sample.Pages.Length, pageAttributes, separate);
                Console.WriteLine("Connection records {0}, attributes {1}, O18 pending model check {2}",
                    exportedLinks, linkAttributes, pending);
                Console.WriteLine("Function records {0}, attributes {1}, streams {2}, export timestamps excluded {3}",
                    sample.Functions.Length, functionAttributes, streams, missingTimes);
                Console.WriteLine("Placeholder texts {0}, property views {1}, attributes {2}",
                    sample.PlaceholderTexts.Length, sample.PropertyViews.Length, displayAttributes);
                Console.WriteLine("Point and potential records {0}, attributes {1}, O192 pending model check {2}",
                    points.Length, pointAttributes, sample.Potentials.Count(p => p.Kind == 192));
                Console.WriteLine("Placement records {0}, attributes {1}, form placements excluded {2}",
                    placements.Length, placementAttributes, sample.Instances.Length - placements.Length);
                Console.WriteLine("Graphics blocks {0}, attributes {1}, parent pairs checked {2}",
                    sample.Blocks.Length, blockAttributes, checkedParents);
                Console.WriteLine("Geometry {0}, attributes {1}, images checked by pixels {2}, detached records {3}",
                    sample.Geometry.Length, geometryAttributes, images, sample.DetachedGeometry.Length);
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }

    }
}
