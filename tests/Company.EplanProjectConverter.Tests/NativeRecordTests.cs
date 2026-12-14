using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Company.EplanProjectBackup.Tests;
using Company.EplanProjectConverter.Core;

namespace Company.EplanProjectConverter.Tests
{
    internal static class NativeRecordTests
    {
        private static void Invalid(Action read)
        {
            try { read(); }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid record accepted");
        }

        private static byte[] Entry(string name, byte type)
        {
            var header = new byte[512];
            var ascii = System.Text.Encoding.ASCII;
            ascii.GetBytes(name).CopyTo(header, 0);
            ascii.GetBytes("00000000000").CopyTo(header, 124);
            ascii.GetBytes("00000000013").CopyTo(header, 136);
            ascii.GetBytes("        ").CopyTo(header, 148);
            header[156] = type;
            ascii.GetBytes("ustar").CopyTo(header, 257);
            int checksum = header.Sum(b => (int)b);
            ascii.GetBytes(Convert.ToString(checksum, 8).PadLeft(6, '0') + "\0 ").CopyTo(header, 148);
            return header;
        }

        public static void ArchiveLink()
        {
            Func<string, byte[]> encode = value => System.Text.Encoding.Unicode.GetBytes("\ufeff" + value);
            Assert.Equal("Original", NativeBackup.DatabaseName(encode("Original.edb\r\n18.0\r\n")), "Original link basename");
            foreach (var value in new[] { "../X.edb", @"X\Y.edb", "X:.edb", "NUL.edb", ".edb", "X.elk", "X .edb" })
                Invalid(() => NativeBackup.DatabaseName(encode(value + "\n18.0")));
            Invalid(() => NativeBackup.DatabaseName(encode("X.edb\n15.0")));
            Invalid(() => NativeBackup.DatabaseName(encode("X.edb\n18.0\nY.edb")));
        }

        public static void ArchiveRecords()
        {
            byte[] file = Entry("Images/test.png", 48);
            byte[] end = new byte[1024];
            var data = file.Concat(end).ToArray();
            var archive = NativeArchive.Parse(new MemoryStream(data));
            Assert.Equal(11L, archive.Modified("Images/test.png"), "Archive modification time");
            Invalid(() => NativeArchive.Parse(new MemoryStream(file)));
            Invalid(() => NativeArchive.Parse(new MemoryStream(file.Concat(data).ToArray())));
            Invalid(() => NativeArchive.Parse(new MemoryStream(Entry("Images/../x", 48).Concat(end).ToArray())));
            Invalid(() => NativeArchive.Parse(new MemoryStream(Entry("Images/link", 50).Concat(end).ToArray())));
            data[0]++;
            Invalid(() => NativeArchive.Parse(new MemoryStream(data)));
        }

        public static void MasterImagePaths()
        {
            var bytes = new[] { "Images/c8263465/part.jpg", "Images/490aab94/part.jpg", "Images/91b6b0f8/motor.png",
                "Images/Mbc146770/drawing.png", "Images/bc146770/ambiguous.png", "Images/Mbc146770/ambiguous.png" }
                .SelectMany(path => Entry(path, 48)).Concat(new byte[1024]).ToArray();
            var archive = NativeArchive.Parse(new MemoryStream(bytes));
            Assert.Equal("c8263465/part.jpg", archive.MasterImage(@"$(md_img)\pxc\part.jpg"), "Directory hash");
            Assert.Equal("490aab94/part.jpg", archive.MasterImage(@"$(md_img)\pxc\terminals\part.jpg"), "Same leaf");
            Assert.Equal("91b6b0f8/motor.png", archive.MasterImage(@"$(md_img)\stöber\motor.png"), "Unicode hash");
            Assert.Equal("Mbc146770/drawing.png", archive.MasterImage(@"$(MD_IMG)\drawing.png"), "Archive prefix");
            Invalid(() => archive.MasterImage(@"$(MD_IMG)\ambiguous.png"));
            Invalid(() => archive.MasterImage(@"$(MD_IMG)\ambiguous.png", true));
            Assert.True(archive.MasterImage(@"$(MD_IMG)\unknown\part.jpg", true) == null, "Keep external master reference");
            Invalid(() => archive.MasterImage(@"$(MD_IMG)\..\part.jpg", true));
            Invalid(() => archive.MasterImage(@"$(md_img)\unknown\part.jpg"));
            Invalid(() => archive.MasterImage(@"$(md_img)\..\part.jpg"));
        }

        public static void ArticleReference()
        {
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 1;
            index[14] = 24;
            index[36] = 1;
            var data = new byte[285];
            data[3] = 2;
            data[5] = 68;
            data[25] = 17;
            data[29] = 8;
            data[31] = 4;
            data[38] = data[39] = 255;
            data[280] = 10;
            new byte[] {
                97, 234, 68, 0, 2, 0, 0, 0, 87, 239, 17, 0, 8, 0, 0, 0,
                88, 239, 4, 0, 89, 239, 65, 0, 90, 239, 86, 0, 91, 239, 3, 0, 0, 0
            }.CopyTo(data, 40);
            Func<NativePartReference> read = () => NativePartReference.Decode(
                reader.Read("ArticleRef", index, data).Single());
            var part = read();
            Assert.Equal("17/8", part.Owner, "Owner");
            Assert.Equal(4, part.Position, "Position");
            Assert.Equal("V", part.Variant, "Variant");
            Assert.Equal(3, part.Quantity, "Quantity");
            Array.Clear(data, 68, 6);
            Assert.Equal(0, read().Quantity, "Native zero quantity omitted from the index");
            data[64] = 0;
            data[65] = 0;
            data[66] = 0;
            Invalid(() => read());
            data[64] = 90;
            data[65] = 239;
            data[66] = 86;
            data[31] = 3;
            Invalid(() => read());
            data[31] = 4;
            data[29] = 7;
            Invalid(() => read());
        }

        public static void Article()
        {
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 7;
            index[14] = 143;
            index[36] = 1;
            var data = new byte[1940];
            data[3] = 7;
            data[5] = 117;
            data[23] = 9;
            data[133] = data[134] = 255;
            data[1935] = 10;
            new byte[] {
                97, 234, 117, 0, 7, 0, 0, 0,
                89, 242, 65, 0, 90, 242, 86, 50, 0,
                102, 242, 72, 0, 0, 0, 0, 0, 0, 0,
                91, 242, 99, 0, 197, 239, 200, 0, 198, 239, 1, 0, 199, 239, 2, 0, 255, 255,
                107, 234, 241, 85, 0, 0, 65, 0, 8, 86, 0, 0, 86, 50, 0, 255, 255
            }.CopyTo(data, 135);
            var row = reader.Read("Article", index, data).Single();
            var xml = NativeObjectPxf.Encode(NativeObject.Decode(row));
            Assert.Equal("V2", (string)xml.Attribute("A2042"), "Non-numeric part variant");
            Assert.Equal("V2", (string)xml.Element("P11").Attribute("P22024"), "Stored part variant");
            Assert.Equal("9", (string)xml.Element("S99x2043").Attribute("Build"), "Template build");
            Assert.Equal("2", (string)xml.Element("S99x2043").Attribute("A1383"), "Template definition");
            Assert.Equal("72", (string)xml.Attribute("A2054"), "Stored timestamp");
        }

        public static void Contours()
        {
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 5;
            index[14] = 20;
            index[36] = 1;
            var data = new byte[1305];
            data[3] = 9;
            data[5] = 169;
            data[98] = data[99] = 255;
            data[1300] = 10;
            new byte[] { 97, 234, 169, 0, 9, 0, 0, 0, 229, 237, 249, 230, 237, 67, 49, 0,
                117, 244, 19, 0, 0, 0, 17, 1, 7, 0, 0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0 }.CopyTo(data, 100);
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var item = NativeObject.Decode(reader.Read("Form", index, data).Single());
            var node = NativeObjectPxf.Encode(item);
            Assert.Equal("O169", node.Name.LocalName, "Top-level contour");
            Assert.Equal("169/9", (string)node.Attribute("A1"), "Contour identity");
            Assert.Equal("-7", (string)node.Attribute("A901"), "Contour type");
            Assert.Equal("C1", (string)node.Attribute("A902"), "Contour name");
            Assert.Equal("62581", (string)node.Element("Stream").Attribute("Id"), "Contour stream ID");
            Assert.Equal("#,1,1{13,1,16,0}", node.Element("Stream").Value, "Contour stream");
            Assert.True(node.Attribute("A189") == null, "No embedded flags on root");
            string key = NativeModelIndex.ContourKey(node, null, null);
            node.SetAttributeValue("Build", 19351);
            Assert.Equal(key, NativeModelIndex.ContourKey(node, null, null), "Build can change");
            node.Element("Stream").Value = "changed";
            Assert.True(key != NativeModelIndex.ContourKey(node, null, null), "Lost contour payload");
            var line = new XElement("O31", new XAttribute("A531", "0/0"));
            var placement = NativeModelIndex.ContourKey(line, "200/1", "169/9");
            Assert.True(placement != NativeModelIndex.ContourKey(line, "200/2", "169/9"), "Moved contour placement");
            line.SetAttributeValue("A531", "0/1");
            Assert.True(placement != NativeModelIndex.ContourKey(line, "200/1", "169/9"), "Moved line endpoint");
        }

        public static void PlotFrame()
        {
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 5;
            index[14] = 20;
            index[36] = 1;
            var data = new byte[1305];
            data[3] = 9;
            data[5] = 21;
            data[98] = data[99] = 255;
            data[1300] = 10;
            new byte[] { 97, 234, 21, 0, 9, 0, 0, 0, 129, 3, 5, 20, 0, 0, 0, 2, 0, 0, 0 }.CopyTo(data, 100);
            BitConverter.GetBytes(40.0).CopyTo(data, 119);
            BitConverter.GetBytes(42.0).CopyTo(data, 127);
            new byte[] { 229, 237, 255, 230, 237, 70, 78, 49, 0 }.CopyTo(data, 135);
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var row = reader.Read("Form", index, data).Single();
            var output = NativeObjectPxf.Encode(NativeObject.Decode(row));
            Assert.Equal("40;42", (string)output.Attribute("A261"), "Frame divisions");
            Assert.Equal("-1", (string)output.Attribute("A901"), "Frame type");
            row.Body[10] = 6;
            output = NativeObjectPxf.Encode(NativeObject.Decode(row));
            Assert.Equal("40;42", (string)output.Attribute("A262"), "Frame row divisions");
            row.Body[15] = 3;
            Invalid(() => NativeObject.Decode(row));
        }

        public static void SymbolIndex()
        {
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var index = new byte[4 * 4096];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[6] = 15;
            index[7] = 255;
            index[14] = 133;
            index[36] = 2;
            index[4096 + 23] = 4;
            const int root = 3 * 4096;
            new byte[] { 0, 25, 0, 0, 45, 0, 0, 0, 7, 0, 0, 0, 1, 128, 0, 0, 2,
                0, 0, 0, 2, 0, 0, 0, 1 }.CopyTo(index, root);
            var data = new byte[268];
            for (int offset = 0; offset < data.Length; offset += 134)
            {
                byte id = (byte)(offset == 0 ? 1 : 2);
                data[offset + 3] = id;
                data[offset + 5] = 31;
                data[offset + 25] = 45;
                data[offset + 29] = 7;
                data[offset + 31] = data[offset + 32] = 255;
                data[offset + 133] = 10;
                new byte[] { 97, 234, 31, 0, id, 0, 0, 0 }.CopyTo(data, offset + 33);
            }
            Action check = () => reader.Read("Symbol/Instance", index, data).ToArray();
            var rows = reader.Read("Symbol/Instance", index, data).ToArray();
            Assert.True(rows.Select(r => r.Id).SequenceEqual(new[] { 2, 1 }), "Lost drawing order");
            index[root + 24] = 2;
            Invalid(check);
            index[root + 24] = 1;
            index[root + 8] = 8;
            Invalid(check);
            index[root + 8] = 7;
            index[root + 1] = 24;
            Invalid(check);
        }

        public static void Symbols()
        {
            var instances = new System.Collections.Generic.HashSet<string> { "144/7" };
            var detached = new XElement("O5", new XAttribute("A65", "144/8"));
            Assert.True(NativeSymbolLibrary.HasMissingPlacements(detached, instances), "Deleted placement");
            detached.SetAttributeValue("A65", "144/8;144/7");
            Assert.True(!NativeSymbolLibrary.HasMissingPlacements(detached, instances), "Still used");
            detached.SetAttributeValue("A65", "144/8");
            detached.Add(new XElement("S144x5", new XAttribute("R9", "5/7")));
            Assert.True(!NativeSymbolLibrary.HasMissingPlacements(detached, instances), "Nested dependency");
            Assert.True(!NativeSymbolLibrary.HasMissingPlacements(new XElement("O5"), instances), "No evidence");
            Assert.True(!NativeSymbolLibrary.HasMissingPlacements(new XElement("O5", new XAttribute("A65", "144/")), instances), "Invalid link");
            var blob = new byte[256];
            blob[1] = 7;
            blob[5] = 9;
            blob[8] = blob[9] = 255;
            blob[10] = 1;
            blob[255] = 10;
            var slot = new byte[134];
            slot[3] = 9;
            slot[5] = 34;
            slot[32] = 3;
            slot[133] = 10;
            slot[25] = 45;
            slot[29] = 7;
            var symbolIndex = new byte[4 * 4096];
            symbolIndex[0] = 254;
            symbolIndex[1] = 83;
            symbolIndex[6] = 15;
            symbolIndex[7] = 255;
            symbolIndex[14] = 133;
            symbolIndex[36] = 1;
            symbolIndex[4096 + 23] = 4;
            new byte[] { 0, 17, 0, 0, 45, 0, 0, 0, 7, 0, 0, 0, 1, 0, 0, 0, 1 }.CopyTo(symbolIndex, 3 * 4096);
            new byte[] { 97, 234, 34, 0, 9, 0, 0, 0, 95, 236 }.CopyTo(slot, 33);
            for (int i = 43; i < 133; i++) slot[i] = 65;
            new byte[] { 66, 67, 68, 0, 255, 255 }.CopyTo(blob, 11);
            Func<NativeObject> readSymbol = () => NativeObject.Decode(new NativeRecordReader(blob, new byte[1])
                .Read("Symbol/Instance", symbolIndex, slot).Single());
            Assert.Equal(new string('A', 90) + "BCD", (string)readSymbol().Fields.Single().Values.Single(),
                "Full legacy symbol text continuation");
            blob[10] = 2;
            Invalid(() => readSymbol());
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 2;
            index[14] = 122;
            index[36] = 1;
            var data = new byte[635];
            data[3] = 8;
            data[5] = 45;
            data[24] = 0;
            data[25] = 20;
            data[29] = 5;
            data[31] = 2;
            data[32] = data[33] = 255;
            data[634] = 10;
            new byte[] { 97, 234, 45, 0, 8, 0, 0, 0, 149, 237, 20, 0, 5, 0, 0, 0,
                150, 237, 2, 151, 237, 48, 0, 191, 237, 4, 255, 255 }.CopyTo(data, 34);
            foreach (int padding in new[] { 0, 4 })
            {
                var row = reader.Read("Symbol/Variant", index, data.Concat(new byte[padding]).ToArray()).Single();
                var output = NativeObjectPxf.Encode(NativeObject.Decode(row));
                Assert.Equal("45/8", (string)output.Attribute("A1"), "Variant");
                Assert.Equal("2", (string)output.Attribute("A822"), "Variant number");
                Assert.Equal("4", (string)output.Element("S48x823").Attribute("A863"), "Connection point");
                Assert.True(output.Attribute("A821") == null, "Native parent leaked into PXF");
            }
            Invalid(() => reader.Read("Symbol/Variant", index, data.Concat(new byte[1]).ToArray()).ToList());
            Invalid(() => reader.Read("Instance", index, data).ToList());
        }

        public static void ShapeBytes()
        {
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 4;
            index[14] = 37;
            index[36] = 1;
            var bytes = new byte[1066];
            bytes[3] = 21;
            bytes[5] = 229;
            bytes[1061] = 10;
            bytes[35] = bytes[36] = 255;
            byte[] fields = { 97, 234, 229, 0, 21, 0, 0, 0, 139, 3, 167,
                8, 0, 0, 0, 4, 0, 0, 0, 0, 127, 128, 255 };
            fields.CopyTo(bytes, 37);
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var block = reader.Read("Block", index, bytes).Single();
            var xml = NativeObjectPxf.Encode(NativeObject.Decode(block));
            Assert.Equal("0;127;-128;-1", (string)xml.Attribute("A2983"), "Signed BRep bytes");
            block.Body[15] = 3;
            Invalid(() => NativeObject.Decode(block));
        }

        public static void MeshStream()
        {
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer))
            {
                writer.Write(new byte[] { 17, 2, 12, 1, 0, 0, 0, 0 });
                writer.Write(68);
                writer.Write(1);
                for (int i = 0; i < 2; i++) writer.Write(new byte[] { 0, 0, 254, 255, 0, 0, 0, 0 });
                writer.Write(4);
                writer.Write(1);
                writer.Write(1.25);
                writer.Write(-3.5);
                writer.Write(7.0);
                for (int i = 0; i < 4; i++) writer.Write(0);
                var data = buffer.ToArray();
                Assert.Equal("#,1,1{20,2,16,1>{}{}4,1,1.25/-3.5/7,0,0,0,0}",
                    NativeGeometryStream.Decode(data), "Mesh coordinates");
                var material = data.Take(16).Concat(new byte[] { 17, 3, 10, 0, 0, 0, 0, 8, 0, 0, 0,
                    12, 0, 0, 0, 0, 0, 0, 0 }).Concat(data.Skip(24)).ToArray();
                material[8] += 11;
                Assert.Equal("#,1,1{20,2,16,1>{17,3,16,12,*}{}4,1,1.25/-3.5/7,0,0,0,0}",
                    NativeGeometryStream.Decode(material), "Material reference before line style");
                material[31] = 1;
                Invalid(() => NativeGeometryStream.Decode(material));
                data[36] = 2;
                Invalid(() => NativeGeometryStream.Decode(data));
                data[36] = 1;
                data[1] = 6;
                Invalid(() => NativeGeometryStream.Decode(data));
                data[1] = 2;
                data[8]--;
                Invalid(() => NativeGeometryStream.Decode(data));
            }
        }

        public static void GeometryStreams()
        {
            byte[] jpeg = { 17, 2, 0, 0, 0, 0, 0, 11, 0, 0, 0, 1, 2, 0, 4, 0, 0, 0, 255, 216, 255, 217 };
            Assert.Equal("#,1,1{1,2,16,1,2,4,255,216,255,217}", NativeGeometryStream.Decode(jpeg), "Image format 2");
            jpeg[12] = 3;
            Invalid(() => NativeGeometryStream.Decode(jpeg));
            byte[] vector = { 17, 0, 3, 0, 0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0 };
            Assert.Equal("#,1,1{5,0,16,0}", NativeMateStream.Decode(4024, vector), "Empty vector");
            vector[11] = 2;
            Invalid(() => NativeMateStream.Decode(4024, vector));
            vector[11] = 0;
            vector[1] = 1;
            vector[2] = 7;
            Assert.Equal("#,1,1{13,1,16,0}", NativeMateStream.Decode(2581, vector), "NC vector");
            vector[7] = 0;
            Invalid(() => NativeMateStream.Decode(2581, vector));
        }

        public static void DimensionText()
        {
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[14] = 187;
            index[36] = 1;
            var data = new byte[192];
            data[3] = 21;
            data[5] = 97;
            data[187] = 10;
            data[35] = data[36] = 255;
            new byte[] { 97, 234, 97, 0, 21, 0, 0, 0, 55, 241, 94, 0,
                34, 241, 195, 152, 0, 36, 241, 32, 208, 188, 208, 188, 0, 255, 255 }.CopyTo(data, 37);
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var row = reader.Read("Instance", index, data).Single();
            var child = NativeObjectPxf.Encode(NativeObject.Decode(row)).Element("S94x1751");
            Assert.Equal("Ø", (string)child.Attribute("A1730"), "Diameter prefix");
            Assert.Equal(" мм", (string)child.Attribute("A1732"), "Dimension unit after prefix");
        }

        public static void SourceViewReport()
        {
            var a = XElement.Parse("<O4 A1='4/1'><P49 P1200='A&amp;B' P11012='8' P11013='2'/></O4>");
            var b = XElement.Parse("<O4 A1='4/2'><P49 P1200='&lt;script&gt;' P11012='8'/></O4>");
            var result = new ConversionResult { ViewIssues = new[]
            {
                new ViewSourceIssue("4/2", ViewSourceIssue.Label(b), "190/22", "191/50", "166/12"),
                new ViewSourceIssue("4/1", ViewSourceIssue.Label(a), "190/20", "191/51", "166/12"),
                new ViewSourceIssue("4/1", ViewSourceIssue.Label(a), "190/21", "191/52", "166/13")
            }};
            var request = new ConversionRequest { Offline = true };
            var html = ConversionReport.Html(request, result);
            Assert.Contains("Ссылок — 3", html, "All references, even with repeated sources");
            Assert.Contains("разных соединений — 2", html, "Unique unresolved sources");
            Assert.Contains("Лист 8 · Подлист 2 · A&B (4/1)", System.Net.WebUtility.HtmlDecode(html), "Sheet and subpage");
            Assert.Contains("A&amp;B", html, "Escape location");
            Assert.Contains("&lt;script&gt; (4/2)", html, "Same sheet number, different structure");
            Assert.True(!html.Contains("<script>") && html.IndexOf("(4/1)") < html.IndexOf("(4/2)"), "Priority and escaping");
            Assert.Contains("190/20", html, "View");
            Assert.Contains("191/51", html, "View part");
            Assert.Contains("166/12", html, "Unresolved reference");
            Assert.True(result.Differences.Count == 0, "Source warnings are separate from conversion changes");
            Assert.True(!ConversionReport.Html(request, new ConversionResult()).Contains("Ссылок —"), "No issues");
            Assert.True(!ConversionReport.Html(new ConversionRequest(), result).Contains("191/51"), "Only offline input");
            var unknown = new ViewSourceIssue("4/7", null, "<img>", "191/4", "166/1");
            result.ViewIssues = Enumerable.Repeat(unknown, 501).ToArray();
            html = ConversionReport.Html(request, result);
            Assert.Contains("Ссылок — 501", html, "Totals before truncation");
            Assert.Contains("Показаны первые 500", html, "Explicit truncation");
            Assert.Contains("4/7", html, "Unknown page uses source owner");
            Assert.Equal(500, html.Split(new[] { "&lt;img&gt;" }, StringSplitOptions.None).Length - 1, "Bounded details");
        }

        public static void ViewSource()
        {
            var connections = new System.Collections.Generic.Dictionary<string, string> { { "166/12", "path" } };
            var view = new XElement("O191", new XAttribute("A1", "191/7"), new XAttribute("R2708", "166/12"));
            Assert.True(NativeModelIndex.MissingViewConnection(view, connections) == null, "Existing connection");
            view.SetAttributeValue("R2708", "166/13");
            Assert.Equal("166/13", NativeModelIndex.MissingViewConnection(view, connections), "Missing connection");
            view.SetAttributeValue("R2708", "180/13");
            Assert.True(NativeModelIndex.MissingViewConnection(view, connections) == null, "Cannot excuse other source types");
            view.SetAttributeValue("R2708", "166/0");
            Assert.True(NativeModelIndex.MissingViewConnection(view, connections) == null, "Invalid ID");
            view.SetAttributeValue("R2708", "166/13");
            view.Name = "O190";
            Assert.True(NativeModelIndex.MissingViewConnection(view, connections) == null, "Wrong placement type");
        }

        public static void ReferenceArray2717()
        {
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[14] = 187;
            index[36] = 1;
            var bytes = new byte[192];
            bytes[3] = 21;
            bytes[5] = 190;
            bytes[187] = 10;
            bytes[35] = bytes[36] = 255;
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            Func<NativeObject> read = () => NativeObject.Decode(reader.Read("Instance", index, bytes).Single());
            using (var writer = new BinaryWriter(new MemoryStream(bytes)))
            {
                writer.BaseStream.Position = 37;
                writer.Write((ushort)60001);
                writer.Write((ushort)190);
                writer.Write(21);
                writer.Write((ushort)(896 + (2717 >> 8)));
                writer.Write((byte)(2717 & 255));
                writer.Write(4 + 3 * 6);
                writer.Write(3);
                foreach (var id in new[] { 90100, 31, 90100 })
                {
                    writer.Write((ushort)180);
                    writer.Write(id);
                }
                writer.Write((ushort)(60000 + 2717));
                writer.Write((ushort)180);
                writer.Write(32);
                writer.Write((ushort)(60000 + 2719));
                writer.Write((ushort)2);
            }
            var node = NativeObjectPxf.Encode(read());
            Assert.Equal("180/90100;180/31;180/90100;180/32", (string)node.Attribute("A2717"), "Ordered links");
            Assert.Equal("2", (string)node.Attribute("A2719"), "Following field");
            var symbol = (byte[])bytes.Clone();
            symbol[5] = symbol[39] = 42;
            Array.Clear(symbol, 45, 142);
            new byte[] { 121, 237, 2, 0, 122, 237, 1, 77, 239, 0, 0, 78, 239, 72, 0, 79, 239, 1 }.CopyTo(symbol, 45);
            var instance = NativeObjectPxf.Encode(NativeObject.Decode(reader.Read("Instance", index, symbol).Single()));
            Assert.Equal("1", (string)instance.Attribute("A794"), "Byte following symbol orientation");
            Assert.Equal("72", (string)instance.Attribute("A1262"), "Symbol number after field 794");
            bytes[48] = 21;
            Invalid(() => read());
            bytes[48] = 22;
            bytes[52] = 4;
            Invalid(() => read());
        }

        public static void PlacementFields()
        {
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[14] = 187;
            index[36] = 1;
            var bytes = new byte[192];
            bytes[3] = 21;
            bytes[5] = 31;
            bytes[187] = 10;
            bytes[35] = bytes[36] = 255;
            byte[] fields = { 97, 234, 31, 0, 21, 0, 0, 0,
                241, 235, 26, 0, 9, 0, 0, 0, 242, 235, 4, 0, 7, 0, 0, 0,
                252, 235, 127, 193, 253, 235, 251, 255 };
            fields.CopyTo(bytes, 37);
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var shape = NativeObject.Decode(reader.Read("Instance", index, bytes).Single());
            Assert.Equal("26/9", shape.Parent, "Placement group");
            Assert.Equal("4/7", shape.Owner, "Placement page");
            var line = NativeObjectPxf.Encode(shape);
            Assert.Equal("-16001", (string)line.Attribute("A412"), "Signed line field");
            Assert.Equal("-5", (string)line.Attribute("A413"), "Signed line field");
            Assert.True(line.Attribute("A401") == null && line.Attribute("A402") == null, "Native hierarchy leaked");
        }

        public static void FunctionFields()
        {
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 5;
            index[14] = 36;
            index[36] = 1;
            var bytes = new byte[1321];
            bytes[3] = 21;
            bytes[5] = 17;
            bytes[1316] = 10;
            bytes[314] = bytes[315] = 255;
            byte[] fields = { 97, 234, 17, 0, 21, 0, 0, 0, 23, 235, 61, 0, 133, 238, 1, 255, 255,
                128, 3, 185, 8, 0, 0, 0, 2, 0, 0, 0, 49, 0, 50, 0,
                79, 239, 255,
                107, 234, 45, 78, 0, 0, 75, 0, 255, 255 };
            fields.CopyTo(bytes, 316);
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var record = reader.Read("Function", index, bytes).Single();
            var function = NativeObject.Decode(record);
            Assert.Equal("17/21", function.Key, "Wrong function");
            Assert.Equal("K", (string)function.Properties.Single().Attribute("P20013"), "Function DT");
            Assert.Equal(61, function.Fields[0].Child.Kind, "Nested object");
            Assert.Equal(2, function.Fields[1].Values.Length, "Contact array");
            var xml = NativeObjectPxf.Encode(function);
            Assert.Equal("1;2", (string)xml.Attribute("A185"), "Contact labels");
            Assert.Equal("-1", (string)xml.Attribute("A1263"), "Signed function field 1263");
            Assert.Equal("1", (string)xml.Element("S61x183").Attribute("A1061"), "Nested attribute");
            Assert.Equal("K", (string)xml.Element("P11").Attribute("P20013"), "Property output");
            Assert.True(xml.Element("Stream") == null, "Unexpected geometry");
            var key = NativeModelIndex.FunctionKey(function);
            function.Properties.Single().SetAttributeValue("P20013", "X");
            Assert.True(key != NativeModelIndex.FunctionKey(function), "Changed DT on P11");
            function.Properties.Add(new XElement("P150", new XAttribute("P1200", "A4"), new XAttribute("P20013", "K")));
            var tag = NativeModelIndex.FunctionKey(function);
            function.Properties.Last().SetAttributeValue("P1200", "B5");
            Assert.True(tag != NativeModelIndex.FunctionKey(function), "Structure path changed");
            function.Properties.Add(new XElement("P144", new XAttribute("P20014", "7")));
            var component = NativeModelIndex.FunctionKey(function);
            function.Properties.Last().SetAttributeValue("P20014", "8");
            Assert.True(component != NativeModelIndex.FunctionKey(function), "Local designation changed");
            record.Body[24] = 5;
            Invalid(() => NativeObject.Decode(record));
            record.Body[19] = 0;
            Invalid(() => NativeObject.Decode(record));
        }

        public static void OwnerIdentity()
        {
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 1;
            index[14] = 24;
            index[36] = 1;
            Func<byte, byte, NativePartReference> part = (owner, slot) =>
            {
                var data = new byte[285];
                data[3] = 2;
                data[5] = 68;
                data[25] = 18;
                data[29] = owner;
                data[31] = slot;
                data[38] = data[39] = 255;
                data[280] = 10;
                new byte[] { 97, 234, 68, 0, 2, 0, 0, 0, 87, 239, 18, 0, owner, 0, 0, 0,
                    88, 239, slot, 0, 89, 239, 65, 0, 90, 239, 86, 0, 91, 239, 3, 0, 0, 0 }
                    .CopyTo(data, 40);
                return NativePartReference.Decode(reader.Read("ArticleRef", index, data).Single());
            };
            var map = new System.Collections.Generic.Dictionary<string, string>
                { { "18/8", "path-A" }, { "18/9", "path-A" }, { "18/7", "path-B" } };
            Func<NativePartReference[], string[]> keys = refs => NativeModelIndex.PartKeys(refs, map);
            var original = keys(new[] { part(8, 1), part(8, 2) });
            Assert.True(NativeModelIndex.Equivalent(original, keys(new[] { part(9, 2), part(9, 1) })), "Renumbered connection");
            Assert.True(!NativeModelIndex.Equivalent(original, keys(new[] { part(7, 1), part(7, 2) })), "New physical path");
            Assert.True(!NativeModelIndex.Equivalent(original, keys(new[] { part(8, 1), part(9, 2) })), "Split articles");
            Invalid(() => keys(new[] { part(6, 1) }));
        }

        public static void EmbeddedCable()
        {
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 5;
            index[14] = 36;
            index[36] = 1;
            var row = new byte[1321];
            row[3] = 1;
            row[5] = 59;
            row[1316] = 10;
            row[314] = row[315] = 255;
            new byte[] { 97, 234, 59, 0, 1, 0, 0, 0, 101, 234, 18, 0, 100, 234, 5, 0,
                103, 234, 59, 0, 1, 0, 0, 0, 41, 235, 2, 0, 43, 235, 17, 0, 10, 0, 0, 0,
                45, 235, 1, 0, 46, 235, 17, 0, 11, 0, 0, 0, 48, 235, 1, 0, 52, 235, 19, 59, 235, 0, 255, 255
            }.CopyTo(row, 316);
            var record = reader.Read("Function", index, row).Single();
            var wire = NativeObjectPxf.Encode(NativeObject.Decode(record)).Element("S18x5");
            Assert.Equal("59/1", (string)wire.Attribute("R7"), "Cable owner");
            Assert.Equal("17/10", (string)wire.Attribute("R203"), "Core source");
            Assert.Equal("17/11", (string)wire.Attribute("R206"), "Core target");
            Assert.Equal("19", (string)wire.Attribute("A212"), "Core field width");
            Assert.Equal("1", (string)wire.Attribute("A148"), "Embedded wire class");
            Assert.Equal("64", (string)wire.Attribute("A405"), "Wire display flags");
            Assert.Equal("-1", (string)wire.Attribute("A4018"), "Wire default");
            foreach (var number in Enumerable.Range(971, 8).Concat(Enumerable.Range(2131, 22)))
                Assert.Equal("", (string)wire.Attribute("A" + number), "Empty wire field " + number);
            var before = NativeModelIndex.FunctionKey(NativeObject.Decode(record));
            row[348] = 12;
            var changed = NativeObject.Decode(reader.Read("Function", index, row).Single());
            Assert.Equal("17/12", (string)NativeObjectPxf.Encode(changed).Element("S18x5").Attribute("R203"),
                "Only the source of the embedded core changed");
            Assert.True(before != NativeModelIndex.FunctionKey(changed), "A moved embedded core must block delivery");
        }

        public static void NetworkMembership()
        {
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 1;
            index[14] = 186;
            index[36] = 1;
            var row = new byte[447];
            row[3] = 1;
            row[5] = 192;
            row[442] = 10;
            row[40] = row[41] = 255;
            var map = new System.Collections.Generic.Dictionary<string, string>
                { { "18/8", "path-A" }, { "18/9", "path-A" }, { "18/7", "path-B" } };
            Func<byte, byte, string> capture = (link, page) =>
            {
                new byte[] { 97, 234, 192, 0, 1, 0, 0, 0, 2, 245, 18, 0, link, 0, 0, 0,
                    4, 245, 17, 0, 3, 0, 0, 0, 6, 245, 4, 0, page, 0, 0, 0 }.CopyTo(row, 42);
                var network = NativeObject.Decode(reader.Read("Potential", index, row).Single());
                return NativeModelIndex.PotentialKey(network, map);
            };
            string expected = capture(8, 1);
            Assert.Equal(expected, capture(9, 1), "Regenerated connection");
            Assert.True(expected != capture(7, 1), "Potential moved to another circuit");
            Assert.True(expected != capture(8, 2), "Potential moved to another page");
            Invalid(() => capture(6, 1));
        }

        public static void ModelIndex()
        {
            var contact = new XElement("O17", new XAttribute("A185", ""), new XAttribute("A186", ";"));
            Assert.Equal(NativeModelIndex.PinText(contact, "A185"), NativeModelIndex.PinText(new XElement("O17"), "A185"),
                "Empty contact label omitted on import");
            Assert.Equal(";", NativeModelIndex.PinText(contact, "A186"), "Preserve pin positions");
            var expected = new[] { "a", "b", "a" };
            Assert.True(NativeModelIndex.Equivalent(expected, new[] { "b", "a", "a" }), "Order independent");
            Assert.True(!NativeModelIndex.Equivalent(expected, new[] { "a", "b", "b" }), "Multiplicity");
            Assert.True(!NativeModelIndex.Equivalent(expected, new[] { "a", "b" }), "Missing record");
            Assert.Equal("Цепи — всего 3 → 3, отсутствуют 1, добавлены 1",
                NativeModelIndex.Difference("Цепи", expected, new[] { "a", "b", "b" }), "Equal totals hide a replacement");
            Assert.Equal("Цепи — всего 3 → 1, отсутствуют 2, добавлены 0",
                NativeModelIndex.Difference("Цепи", expected, new[] { "a" }), "Repeated missing values");
        }

        private static NativeConnection TestLink(int id, int start, int pin, int end, int otherPin, int via)
        {
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 3;
            index[14] = 195;
            index[36] = 1;
            var data = new byte[968];
            data[3] = (byte)id;
            data[5] = 18;
            data[963] = 10;
            data[361] = data[362] = 255;
            using (var writer = new BinaryWriter(new MemoryStream(data)))
            {
                writer.BaseStream.Position = 363;
                writer.Write((ushort)60001);
                writer.Write((ushort)18);
                writer.Write(id);
                for (int i = 0; i < 2; i++)
                {
                    int node = i == 0 ? start : end;
                    int point = i == 0 ? pin : otherPin;
                    data[34 + i * 8] = 17;
                    data[38 + i * 8] = (byte)node;
                    data[40 + i * 8] = (byte)point;
                    writer.Write((ushort)(60203 + i * 3));
                    writer.Write((ushort)17);
                    writer.Write(node);
                    writer.Write((ushort)(60204 + i * 3));
                    writer.Write((ushort)point);
                }
            }
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var link = NativeConnection.Decode(reader.Read("Connection", index, data).Single());
            if (via != 0) link.Fields.SetAttributeValue("A4080", "17/" + via);
            return link;
        }

        public static void WireProperties()
        {
            var original = TestLink(1, 10, 2, 20, 4, 0);
            var copy = TestLink(2, 10, 2, 20, 4, 0);
            foreach (var wire in new[] { original, copy })
            {
                wire.Fields.Add(new XElement("P150", new XAttribute("P1100", "M1"),
                    new XAttribute("P20013", "W"), new XAttribute("P20014", "3")));
                wire.Fields.Add(new XElement("P11", new XAttribute("P31004", "BK"),
                    new XAttribute("P31002", "0,75"), new XAttribute("P31049", "SH")));
            }
            string key = NativeModelIndex.ConnectionKey(original);
            var cable = copy.Fields.Element("P150");
            var properties = copy.Fields.Element("P11");
            properties.SetAttributeValue("P31005", "3");
            Assert.Equal(key, NativeModelIndex.ConnectionKey(copy), "Generated ID and graphical line color");
            cable.SetAttributeValue("P1100", "M2");
            Assert.True(key != NativeModelIndex.ConnectionKey(copy), "Same endpoints on a different cable");
            cable.SetAttributeValue("P1100", "M1");
            foreach (var name in new[] { "P31002", "P31004", "P31006", "P31011", "P31025", "P31048",
                "P31049", "P31050", "P31059", "P31065", "P31142" })
            {
                string initial = (string)properties.Attribute(name);
                properties.SetAttributeValue(name, "2");
                Assert.True(key != NativeModelIndex.ConnectionKey(copy), "Changed " + name);
                Assert.True(NativeModelIndex.ConnectionChanges(new[] { original }, new[] { copy })
                    .First().Contains(name.Substring(1)), "Identify changed property " + name);
                properties.SetAttributeValue(name, initial);
            }
            properties.SetAttributeValue("P31049", null);
            Assert.True(key != NativeModelIndex.ConnectionKey(copy), "Lost shield on a connected wire");
            var changed = NativeModelIndex.ConnectionChanges(new[] { original, copy }, new[] { copy, copy }).ToArray();
            Assert.Equal(2, changed.Length, "One of two parallel wires lost a shield");
        }

        public static void RoutingPath()
        {
            var original = TestLink(1, 10, 2, 20, 4, 0);
            var copy = TestLink(2, 10, 2, 20, 4, 0);
            foreach (var path in new[] { original, copy })
            {
                path.Fields.Name = "O166";
                path.Fields.SetAttributeValue("A2551", "0/-1/2;3/4/5");
                path.Fields.SetAttributeValue("A2552", "185/2;185/2;185/3");
            }
            string key = NativeModelIndex.ConnectionKey(original);
            copy.Fields.SetAttributeValue("A2551", "4.6E-16/-1/2;3/4/5");
            Assert.Equal(key, NativeModelIndex.ConnectionKey(copy), "PXF round trip near zero");
            foreach (var points in new[] { "0/-1/2;3/4/5.000001", "3/4/5;0/-1/2", "0/-1/2", null })
            {
                copy.Fields.SetAttributeValue("A2551", points);
                Assert.True(key != NativeModelIndex.ConnectionKey(copy), "Changed path " + points);
            }
            copy.Fields.SetAttributeValue("A2551", "0/-1/2;3/4/5");
            copy.Fields.SetAttributeValue("A2552", "185/2;185/3");
            Assert.True(key != NativeModelIndex.ConnectionKey(copy), "Lost repeated segment");
            Assert.True(NativeModelIndex.ConnectionChanges(new[] { original }, new[] { copy })
                .First().Contains("маршрут 3D"), "Identify route mismatch");
            copy.Fields.SetAttributeValue("A2551", "1/2;3/4/5");
            Invalid(() => NativeModelIndex.ConnectionKey(copy));
        }

        public static void JumperChanges()
        {
            var old = TestLink(1, 10, 5, 20, 4, 0);
            var replacement = TestLink(2, 10, 5, 20, 4, 0);
            var other = TestLink(3, 10, 0, 20, 0, 0);
            old.Fields.SetAttributeValue("A1383", "7");
            replacement.Fields.SetAttributeValue("A1383", "10");
            foreach (var wire in new[] { old, replacement })
            {
                wire.Fields.SetAttributeValue("A1381", "4");
                wire.Fields.SetAttributeValue("A1382", "1");
            }
            old.Fields.Add(new XElement("P11", new XAttribute("P31017", "533")));
            replacement.Fields.Add(new XElement("P11", new XAttribute("P31017", "510")));
            var single = NativeModelIndex.ConnectionChanges(new[] { old }, new[] { replacement, other }).First();
            Assert.Contains("4/1/7 → 4/1/10", single, "Identify definition fields");
            Assert.Contains("31017", single, "Explain accompanying layer change");
            Assert.Contains("533 → 510", single, "Identify layer values");
            Assert.True(single.Contains("18/2") && single.Contains("определение"), "Prefer exact pins");
            var moved = NativeModelIndex.ConnectionChanges(new[] { old }, new[] { other }).First();
            Assert.True(moved.Contains("индексы выводов"), "Changed pin assignment");
            Assert.True(!NativeModelIndex.ConnectionChanges(new[] { old }, new[] { replacement, replacement })
                .First().Contains("Отличия"), "Multiple candidate replacements");
            Assert.True(!NativeModelIndex.ConnectionChanges(new[] { old, old }, new[] { replacement })
                .First().Contains("Отличия"), "Multiple candidate originals");
        }

        public static void AmbiguousFeedthroughs()
        {
            var original = TestLink(1, 10, 2, 20, 4, 30);
            var parallel = TestLink(2, 10, 2, 20, 4, 30);
            var sharedEnd = TestLink(3, 10, 2, 40, 6, 30);
            var first = TestLink(4, 30, 0, 20, 4, 0);
            var second = TestLink(5, 30, 1, 10, 2, 0);
            var third = TestLink(6, 30, 2, 40, 6, 0);
            var direct = TestLink(7, 10, 2, 20, 4, 0);
            Action<NativeConnection[], NativeConnection[]> ambiguous = (before, after) =>
            {
                var lines = NativeModelIndex.ConnectionChanges(before, after).ToArray();
                Assert.Equal(before.Length + after.Length, lines.Length, "Every unmatched record still reported");
                Assert.True(!lines.Any(s => s.Contains("разделено") || s.Contains("отсутствует механический проход")),
                    "Cannot assign the same replacement to multiple originals or choose between split and direct");
            };
            ambiguous(new[] { original, parallel }, new[] { first, second });
            ambiguous(new[] { original, sharedEnd }, new[] { first, second, third });
            ambiguous(new[] { original, TestLink(8, 10, 2, 20, 4, 50) }, new[] { direct });
            ambiguous(new[] { original }, new[] { direct, first, second });
            var otherPin = TestLink(9, 10, 3, 40, 6, 30);
            Assert.True(NativeModelIndex.ConnectionChanges(new[] { original, otherPin }, new[] { first, second })
                .First().Contains("разделено"), "Another pin on the same device is not a competing path");
        }

        public static void ConnectionChanges()
        {
            var old = TestLink(1, 10, 2, 20, 4, 30);
            var first = TestLink(2, 30, 0, 20, 4, 0);
            var second = TestLink(3, 30, 1, 10, 2, 0);
            var direct = TestLink(4, 10, 2, 20, 4, 0);
            var wrongPin = TestLink(5, 30, 1, 10, 3, 0);
            var changed = NativeModelIndex.ConnectionChanges(new[] { old }, new[] { first, second });
            Assert.True(changed.Any(s => s.Contains("разделено") && s.Contains("18/2") && s.Contains("18/3")), "Proven split");
            Assert.True(changed.Any(s => s.Contains("Добавлено") && s.Contains("17/30")), "Show target endpoints");
            Assert.True(NativeModelIndex.ConnectionChanges(new[] { old }, new[] { direct })
                .Any(s => s.Contains("проход") && s.Contains("18/4")), "Lost through reference");
            Assert.True(!NativeModelIndex.ConnectionChanges(new[] { old }, new[] { first, wrongPin })
                .Any(s => s.Contains("разделено")), "Different original point");
            Assert.True(!NativeModelIndex.ConnectionChanges(new[] { old }, new[] { first, first, second })
                .Any(s => s.Contains("разделено")), "Ambiguous path");
            Assert.True(!NativeModelIndex.ConnectionChanges(new[] { old, old }, new[] { old, old }).Any(), "Multiset equal");
            Assert.Equal(1, NativeModelIndex.ConnectionChanges(new[] { old }, new[] { old, old }).Count(), "Added only");
            Assert.Equal(24, NativeModelIndex.ConnectionChanges(Enumerable.Repeat(old, 13), Enumerable.Repeat(first, 14))
                .Count(), "Limit both sides independently");
            var sameViaPin = TestLink(6, 30, 0, 10, 2, 0);
            Assert.True(!NativeModelIndex.ConnectionChanges(new[] { old }, new[] { first, sameViaPin })
                .Any(s => s.Contains("разделено")), "A branch on one pin is not a split");
        }

        private static NativeConnection TestShield()
        {
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 3;
            index[14] = 195;
            index[36] = 1;
            var bytes = new byte[968];
            bytes[3] = 7;
            bytes[5] = 18;
            bytes[963] = 10;
            bytes[361] = bytes[362] = 255;
            var missing = new byte[] { 255, 255, 127, 255, 255, 255, 0, 0 };
            missing.CopyTo(bytes, 33);
            missing.CopyTo(bytes, 41);
            new byte[] { 97, 234, 18, 0, 7, 0, 0, 0, 52, 235, 0 }.CopyTo(bytes, 363);
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var shield = NativeConnection.Decode(reader.Read("Connection", index, bytes).Single());
            var node = shield.Fields;
            node.SetAttributeValue("A201", "2");
            node.SetAttributeValue("A216", "562");
            node.SetAttributeValue("A221", "0;0|0;0");
            node.SetAttributeValue("A1381", "4");
            node.SetAttributeValue("A1382", "1");
            node.SetAttributeValue("A1383", "4");
            node.Add(new XElement("P11", new XAttribute("P31004", "S2"), new XAttribute("P31006", "7"),
                new XAttribute("P31142", "1")));
            node.Add(new XElement("P150", new XAttribute("P20013", "W"), new XAttribute("P20014", "8")));
            return shield;
        }

        public static void ShieldComparison()
        {
            var before = TestShield();
            var after = TestShield();
            after.Fields.SetAttributeValue("A1", "18/42");
            Assert.Equal(NativeModelIndex.ConnectionKey(before), NativeModelIndex.ConnectionKey(after), "Ignore object renumbering");
            after.Fields.SetAttributeValue("A221", "0;0|1;1");
            Assert.True(NativeModelIndex.ConnectionKey(before) != NativeModelIndex.ConnectionKey(after), "Detect changed A221 on an explicit shield");
            var changes = NativeModelIndex.ConnectionChanges(new[] { before }, new[] { after }).ToArray();
            Assert.True(changes.Length == 2 && changes[0].Contains("A221") && changes[0].Contains("18/42"), "Explain a unique shield change");
            after.Fields.SetAttributeValue("A221", null);
            Assert.True(NativeModelIndex.ConnectionKey(before) != NativeModelIndex.ConnectionKey(after), "Detect lost A221");
            Assert.True(!NativeModelIndex.ConnectionChanges(new[] { before, before }, new[] { after })
                .Any(line => line.Contains("A221")), "Do not guess between repeated shields");
            after.Fields.SetAttributeValue("A220", "1");
            before.Fields.SetAttributeValue("A220", "1");
            Assert.Equal(NativeModelIndex.ConnectionKey(before), NativeModelIndex.ConnectionKey(after), "Leave generated shields unchanged");
        }

        public static void StandaloneShield()
        {
            var shield = TestShield();
            var node = shield.Fields;
            var key = NativeModelIndex.ConnectionKey(shield);
            var output = shield.ExchangeElement();
            Assert.True(output != null && output.Name == "O18" && shield.RequiresModelCheck, "Explicit O18 still checked");
            Assert.Equal("S2", (string)output.Element("P11").Attribute("P31004"), "Use the original core code");
            Assert.Equal("8", (string)output.Element("P150").Attribute("P20014"), "Cable identity");
            Assert.Equal("1", (string)output.Attribute("A219"), "Standalone default");
            Assert.Equal("0", (string)output.Attribute("A205"), "Unresolved endpoint");
            Assert.Equal(key, NativeModelIndex.ConnectionKey(shield), "PXF defaults stay out of source index");
            var connected = TestLink(4, 1, 0, 2, 0, 0);
            foreach (var field in node.Attributes().Where(a => a.Name != "A1"))
                connected.Fields.SetAttributeValue(field.Name, field.Value);
            connected.Fields.Add(node.Elements());
            Assert.True(connected.ExchangeElement() == null, "A shield with endpoints is not standalone");
            node.Element("P11").SetAttributeValue("P31006", "0");
            Assert.True(shield.ExchangeElement() == null, "An ordinary core is not a shield");
            node.Element("P11").SetAttributeValue("P31006", "7");
            node.SetAttributeValue("A220", "1");
            Assert.True(shield.ExchangeElement() == null, "Never duplicate an automatic shield");
            node.SetAttributeValue("A220", null);
            node.SetAttributeValue("A212", null);
            Assert.True(shield.ExchangeElement() == null, "Require explicit zero");
            node.SetAttributeValue("A212", "0");
            node.Element("P150").SetAttributeValue("P20013", "");
            Assert.True(shield.ExchangeElement() == null, "Require a named cable");
            node.Element("P150").Remove();
            Assert.True(shield.ExchangeElement() == null, "Do not invent a cable");
            Assert.True(TestLink(4, 1, 0, 2, 0, 0).ExchangeElement() == null, "Keep derived links implicit");
        }

        public static void Connections()
        {
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 3;
            index[14] = 195;
            index[36] = 1;
            var bytes = new byte[968];
            bytes[3] = 21;
            bytes[5] = 18;
            bytes[963] = 10;
            bytes[361] = bytes[362] = 255;
            byte[] endpoints = { 0, 17, 0, 0, 0, 2, 0, 3, 0, 70, 0, 0, 0, 5, 0, 0 };
            endpoints.CopyTo(bytes, 33);
            byte[] fields = { 97, 234, 18, 0, 21, 0, 0, 0, 43, 235, 17, 0, 2, 0, 0, 0,
                44, 235, 3, 0, 46, 235, 70, 0, 5, 0, 0, 0 };
            fields.CopyTo(bytes, 363);
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var link = NativeConnection.Decode(reader.Read("Connection", index, bytes).Single());
            Assert.Equal("17/2", link.Source, "Source");
            Assert.Equal("70/5", link.Target, "Target");
            Assert.Equal(3, link.SourcePoint, "Source point");
            Assert.Equal(0, link.TargetPoint, "Target point");
            Assert.True(link.RequiresModelCheck, "Do not emit unverified O18");
            string key = NativeModelIndex.ConnectionKey(link);
            link.Fields.SetAttributeValue("A1383", "10");
            var jumper = NativeModelIndex.ConnectionKey(link);
            link.Fields.SetAttributeValue("A1383", "5");
            Assert.True(jumper != NativeModelIndex.ConnectionKey(link), "Changed jumper definition");
            link.Fields.SetAttributeValue("A1383", null);
            link.Fields.SetAttributeValue("A4080", "17/19");
            link.Fields.SetAttributeValue("A4081", "1");
            Assert.True(key != NativeModelIndex.ConnectionKey(link), "Lost mechanical feedthrough");
            string through = NativeModelIndex.ConnectionKey(link);
            link.Fields.SetAttributeValue("A4081", "0");
            Assert.True(through != NativeModelIndex.ConnectionKey(link), "Different feedthrough pin");
            link.Fields.SetAttributeValue("A4003", "+A1-X1:1");
            var detail = NativeModelIndex.ConnectionDescription(link);
            Assert.True(detail.Contains("+A1-X1:1") && detail.Contains("70/5") && detail.Contains("17/19"),
                "Both endpoints and intermediate object in diagnostic");
            link.Fields.SetAttributeValue("A4080", null);
            link.Fields.SetAttributeValue("A4081", null);
            link.Fields.SetAttributeValue("A201", "3");
            Assert.True(key != NativeModelIndex.ConnectionKey(link), "Parallel connections have different end types");
            link.Fields.SetAttributeValue("A201", null);
            link.Fields.SetAttributeValue("A205", "2");
            Assert.True(key != NativeModelIndex.ConnectionKey(link), "Target end type changed");
            link.Fields.SetAttributeValue("A205", null);
            bytes[40] = fields[18] = 1;
            fields.CopyTo(bytes, 363);
            var moved = NativeConnection.Decode(reader.Read("Connection", index, bytes).Single());
            Assert.True(key != NativeModelIndex.ConnectionKey(moved), "Same device, different pin");
            bytes[40] = 2;
            Invalid(() => NativeConnection.Decode(reader.Read("Connection", index, bytes).Single()));
            bytes[40] = 1;
            Array.Clear(bytes, 363 + 20, 64);
            Invalid(() => NativeConnection.Decode(reader.Read("Connection", index, bytes).Single()));
            new byte[] { 255, 255, 127, 255, 255, 255, 0, 0 }.CopyTo(bytes, 41);
            var open = NativeConnection.Decode(reader.Read("Connection", index, bytes).Single());
            Assert.True(open.Target == null && open.Source == "17/2", "Unresolved end is not an object reference");
            open.Fields.Add(new XElement("P150", new XAttribute("P20013", "W1")));
            var unresolved = NativeModelIndex.ConnectionKey(open);
            open.Fields.Element("P150").SetAttributeValue("P20013", "W2");
            Assert.True(unresolved != NativeModelIndex.ConnectionKey(open), "Different cable on an open end");
            open.Fields.Element("P150").SetAttributeValue("P20013", "W1");
            open.Fields.Add(new XElement("P11", new XAttribute("P31004", "SH")));
            Assert.True(unresolved != NativeModelIndex.ConnectionKey(open), "Shield designation lost");
            bytes[46] = 254;
            Invalid(() => NativeConnection.Decode(reader.Read("Connection", index, bytes).Single()));
        }

        public static void Run()
        {
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 4;
            index[14] = 0x75;
            index[36] = 2;
            var rows = new byte[2 * 1146];
            rows[3] = 21;
            rows[5] = 4;
            rows[22] = 0x63;
            rows[23] = 5;
            rows[1141] = 10;
            rows[139] = rows[140] = 255;
            new byte[] { 97, 234, 4, 0, 21, 0, 0, 0 }.CopyTo(rows, 141);
            var reader = new NativeRecordReader(new byte[1], new byte[1]);
            var record = reader.Read("Page", index, rows).Single();
            Assert.Equal(21, record.Id, "Wrong identity");
            Assert.Equal(4, record.Kind, "Wrong type");
            Assert.Equal(25349, record.Build, "Wrong object build");
            Invalid(() => NativePagePxf.Decode(record));
            byte[] fields = { 173, 238, 49, 0, 107, 234, 0, 43, 1, 0, 65, 0, 255, 255,
                145, 234, 4, 43, 0, 0, 49, 0, 255, 255 };
            fields.CopyTo(record.Body, 8);
            new byte[] { 155, 234 }.CopyTo(record.Body, 8 + fields.Length);
            BitConverter.GetBytes(153.0).CopyTo(record.Body, 10 + fields.Length);
            var page = NativePagePxf.Decode(record);
            Assert.Equal(153.0, (double)page.Attribute("A59"), "Page scalar");
            Assert.Equal("4/21", (string)page.Attribute("A1"), "Object key");
            Assert.Equal("1", (string)page.Attribute("A1101"), "Page number");
            Assert.Equal("A", (string)page.Element("P11").Attribute("P11008_1"), "Indexed property");
            Assert.Equal("1", (string)page.Element("P49").Attribute("P11012"), "Page name");
            record.Body[16] = 0xe8;
            record.Body[17] = 0x80;
            Assert.Equal("A", (string)NativePagePxf.Decode(record).Element("P11").Attribute("P11008_-32536"),
                "Signed property index");
            record.Body[8] = 23;
            Invalid(() => NativePagePxf.Decode(record));
            rows[145] = 25;
            Invalid(() => reader.Read("Page", index, rows).ToList());
            Invalid(() => reader.Read("Page", index, new byte[1146]).ToList());

            var compressed = Convert.FromBase64String("eNpLfMXCIMrAwJD96qQ6A0N4aIBLqKGBoYkFw///AGbqCDs=");
            rows[139] = 0;
            rows[140] = 2;
            BitConverter.GetBytes(244).CopyTo(rows, 141);
            BitConverter.GetBytes(compressed.Length).CopyTo(rows, 145);
            compressed.CopyTo(rows, 149);
            var expected = reader.Read("Page", index, rows).Single().Body;
            Assert.Equal(27, expected.Length, "Wrong inflated length");
            rows[149 + compressed.Length - 1] ^= 1;
            Invalid(() => reader.Read("Page", index, rows).ToList());

            // One short Instance slot and a continuation in Blob, no project files.
            var split = new byte[215];
            split[3] = 21;
            split[5] = 4;
            split[59] = 1;
            split[210] = 10;
            index[13] = 0;
            index[14] = 210;
            index[36] = 1;
            var blob = new byte[256];
            blob[1] = 7;
            blob[5] = 21;
            blob[9] = 1;
            blob[255] = 10;
            NativeSplit(split, blob, expected);
            Invalid(() => reader.Read("Instance", index, split).ToList());
            var withBlob = new NativeRecordReader(blob, new byte[1]);
            var body = withBlob.Read("Instance", index, split).Single().Body;
            Assert.True(body.Take(expected.Length).SequenceEqual(expected), "Reassembly changed object");
            Assert.Equal(227, body.Length, "Truncated continuation");
        }

        public static void LongReference()
        {
            var row = new byte[305];
            row[3] = 21;
            row[5] = 68;
            row[59] = 1;
            row[300] = 10;
            var index = new byte[64];
            index[0] = 0xfe;
            index[1] = 0x53;
            index[13] = 1;
            index[14] = 44;
            index[36] = 1;
            var blob = new byte[256];
            blob[1] = 4;
            blob[5] = 21;
            blob[9] = 1;
            blob[255] = 10;
            NativeSplit(row, blob, new byte[] { 97, 234, 68, 0, 21, 0, 0, 0 }, 232);
            Func<NativeRecord> read = () => new NativeRecordReader(blob, new byte[1]).Read("ArticleRef", index, row).Single();
            Assert.Equal(298, read().Body.Length, "Truncated article reference");
            blob[1] = 7;
            Invalid(() => read());
            blob[1] = 4;
            blob[11] ^= 1;
            Invalid(() => read());
        }

        private static void NativeSplit(byte[] row, byte[] blob, byte[] prefix, int inline = 142)
        {
            var body = new byte[prefix.Length + inline + 58];
            new Random(1).NextBytes(body);
            prefix.CopyTo(body, 0);
            using (var stream = new MemoryStream())
            {
                using (var deflate = new System.IO.Compression.DeflateStream(stream,
                    System.IO.Compression.CompressionMode.Compress, true)) deflate.Write(body, 0, body.Length);
                var compressed = stream.ToArray();
                var z = new byte[compressed.Length + 6];
                z[0] = 120;
                z[1] = 218;
                compressed.CopyTo(z, 2);
                uint a = 1, b = 0;
                foreach (byte v in body) { a = (a + v) % 65521; b = (b + a) % 65521; }
                BitConverter.GetBytes((b << 16) | a).Reverse().ToArray().CopyTo(z, z.Length - 4);
                BitConverter.GetBytes(body.Length).CopyTo(row, 60);
                BitConverter.GetBytes(z.Length).CopyTo(row, 64);
                Array.Copy(z, 0, row, 68, inline);
                Array.Copy(z, inline, blob, 11, z.Length - inline);
            }
        }
    }
}
