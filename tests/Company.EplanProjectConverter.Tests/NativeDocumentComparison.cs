using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Company.EplanProjectConverter.Core;

namespace Company.EplanProjectConverter.Tests
{
    internal static partial class NativeXmlComparison
    {
        // Compare the serialized files in export order, retaining at most one page or one symbol per file.
        private static IEnumerable<XElement> Sections(string path)
        {
            var options = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true,
                MaxCharactersInDocument = 16L << 30
            };
            using (var reader = XmlReader.Create(path, options))
            {
                while (reader.Read())
                {
                    if (reader.NodeType == XmlNodeType.XmlDeclaration) continue;
                    if (reader.NodeType == XmlNodeType.EndElement)
                    {
                        yield return new XElement("End" + reader.Name);
                        continue;
                    }
                    if (reader.NodeType != XmlNodeType.Element) throw new InvalidDataException("Unexpected node");
                    if (reader.Name == "EplanPxfRoot" || reader.Name == "O14" || reader.Name == "O46")
                    {
                        var header = new XElement(reader.Name);
                        while (reader.MoveToNextAttribute()) header.Add(new XAttribute(reader.Name, reader.Value));
                        reader.MoveToElement();
                        yield return header;
                    }
                    else
                    {
                        XElement section;
                        using (var sub = reader.ReadSubtree()) section = XElement.Load(sub);
                        yield return section;
                    }
                }
            }
        }

        public static int CompareDocuments(string generated, string reference, string archive)
        {
            try
            {
                int total = 0, pages = 0, symbols = 0, parts = 0, times = 0, changes = 0;
                int mainObjects = 0;
                // The platform export omits standalone contours. Require an independent source for the extra sections.
                var contours = archive == null ? new XElement[0] : NativeBackup.ReadRecords(Path.GetFullPath(archive))
                    .FormTrees().Where(x => x.Name == "O169").ToArray();
                int contourIndex = 0;
                string previous = null;
                var extra = new HashSet<string>();
                var layers = new HashSet<string>();
                bool projectProperties = false;
                using (var actual = Sections(generated).GetEnumerator())
                {
                    bool available = actual.MoveNext();
                    foreach (var expected in Sections(reference))
                    {
                        if (!available) throw new InvalidDataException("Missing section " + expected.Name);
                        var item = actual.Current;
                        if (item.Name == "O169" && expected.Name != "O169")
                        {
                            if (contourIndex != 0 || contours.Length == 0 || (previous != "O21" && previous != "O51"))
                                throw new InvalidDataException("Unexpected standalone contour. Supply the original ZW1 for comparison.");
                            foreach (var contour in contours)
                            {
                                ComparePage(item, contour, true);
                                contourIndex++;
                                if (!actual.MoveNext()) throw new InvalidDataException("Missing section after contour");
                                item = actual.Current;
                            }
                        }
                        if (expected.Name == "O76" && (item.Name != "O76" ||
                            (string)expected.Attribute("A1426") != (string)item.Attribute("A1426")))
                        {
                            if (!extra.Add((string)expected.Attribute("A1426"))) throw new InvalidDataException("Duplicate layer");
                            continue;
                        }
                        if (item.Name != expected.Name)
                            throw new InvalidDataException("Section " + total + " expected " + expected.Name +
                                " " + expected.Attribute("A1") + " got " + item.Name + " " + item.Attribute("A1"));
                        if (item.Name == "EplanPxfRoot")
                        {
                            mainObjects = (int)item.Attribute("NumMainObjects");
                            if ((string)item.Attribute("Name") != Path.GetFileNameWithoutExtension(generated))
                                throw new InvalidDataException("Invalid exchange name");
                            expected.SetAttributeValue("Name", (string)item.Attribute("Name"));
                            if (contours.Length > 0)
                                expected.SetAttributeValue("NumMDSteps", (int)expected.Attribute("NumMDSteps") + contours.Length);
                        }
                        if (item.Name == "O76")
                        {
                            if (!layers.Add((string)item.Attribute("A1"))) throw new InvalidDataException("Layer ID collision");
                            expected.SetAttributeValue("A1", (string)item.Attribute("A1"));
                        }
                        if (item.Name == "O14")
                        {
                            projectProperties = true;
                            if ((int)item.Attribute("Build") > (int)expected.Attribute("Build") &&
                                ((string)expected.Attribute("A134")).EndsWith("." + expected.Attribute("Build").Value, StringComparison.Ordinal))
                                expected.SetAttributeValue("Build", (string)item.Attribute("Build"));
                        }
                        if (item.Name == "P11" && projectProperties)
                        {
                            foreach (string key in new[] { "P10517", "P10518" })
                            {
                                if ((string)item.Attribute(key) != (string)expected.Attribute(key)) changes++;
                                expected.SetAttributeValue(key, (string)item.Attribute(key));
                            }
                            projectProperties = false;
                        }
                        if (item.Name == "O117")
                        {
                            parts++;
                            if (item.Attribute("A2054") == null && expected.Attribute("A2054") != null)
                            {
                                if ((long)expected.Attribute("A2054") <= 0) throw new InvalidDataException("Invalid part timestamp");
                                expected.Attribute("A2054").Remove();
                                times++;
                            }
                        }
                        if (item.Name == "O4") pages++;
                        if (item.Name == "O20") symbols++;
                        if (extra.Count > 0 && item.DescendantsAndSelf().Attributes("A411").Any(a => extra.Contains(a.Value)))
                            throw new InvalidDataException("Missing layer used in exchange");
                        if (item.Name == "W3Settings") CompareSettings(item, expected);
                        else ComparePage(item, expected, true);
                        total++;
                        previous = item.Name.LocalName;
                        available = actual.MoveNext();
                    }
                    if (available || pages != mainObjects || pages == 0 || projectProperties || contourIndex != contours.Length)
                        throw new InvalidDataException("Document length or page count mismatch");
                }
                Console.WriteLine("Compared {0} ordered sections, pages {1}, symbols {2}, parts {3}", total, pages, symbols, parts);
                Console.WriteLine("Additional contour trees from the original ZW1: {0}", contourIndex);
                Console.WriteLine("Reference-only layers {0}, export-only part timestamps {1}, backup fields {2}",
                    extra.Count, times, changes);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
    }
}
