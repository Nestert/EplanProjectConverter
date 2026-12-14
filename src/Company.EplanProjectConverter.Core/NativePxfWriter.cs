using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    // Experimental PXF 1.23 writer. The only input is the closed archive read by NativeBackup.
    public static class NativePxfWriter
    {
        public const string SupportedVersion = "2026.0.3.25794";

        // Wire type names and IDs for the observed 2026.0.3 stream schema.
        private const string StreamSchema =
            "EBitmap, ,2,1,2;EPosition3D, ,0,3,2;ERay3D, ,0,4,2;EStreamableVector, ,0,5,2;" +
            "BaseTextLine@W3D, ,2,9,2;Box3d@W3D, ,0,10,2;DMNCDataSet, ,1,12,2;DMNCDataSetVector, ,1,13,2;" +
            "Linetype@W3D, ,0,15,2;Color@W3D, ,0,16,2;Material@W3D, ,3,17,2;Mesh3d@W3D, ,8,19,2;" +
            "Mesh3dX@W3D, ,2,20,2;MeshBox@W3D, ,5,21,2;MeshEdge3d@W3D, ,0,22,2;MeshFace3d@W3D, ,2,23,2;" +
            "MeshPoint3d@W3D, ,1,24,2;MeshPolygon3d@W3D, ,1,25,2;MeshSimpleTextureTriangle3d@W3D, ,2,26,2;" +
            "MeshSimpleTriangle3d@W3D, ,1,27,2;MeshText3dX@W3D, ,0,28,2;MeshTriangle3d@W3D, ,2,29,2;" +
            "MeshTriangleFace3d@W3D, ,0,30,2;MeshTriangleFaceEdge3D@W3D, ,0,31,2;CTexture@W3D,W3dBaseGeometry,0,32,2;" +
            "MeshMate@W3D,W3dMeshModeller,7,33,2;MeshMateFace@W3D,W3dMeshModeller,1,34,2;" +
            "MeshMateGrid@W3D,W3dMeshModeller,8,35,2;MeshMateGridLine@W3D,W3dMeshModeller,1,36,2;" +
            "MeshMateLine@W3D,W3dMeshModeller,1,37,2";

        public static void Create(NativeBackup source, string directory)
        {
            Create(source, directory, CancellationToken.None, delegate { });
        }

        internal static void Create(NativeBackup source, string directory, CancellationToken token, Action<string> report)
        {
            token.ThrowIfCancellationRequested();
            if (!ConversionCoordinator.IsAbsolute(directory) || Directory.Exists(directory) || File.Exists(directory))
                throw new IOException("Для обмена требуется новая локальная папка.");
            if (source.PlatformVersion != new Version(SupportedVersion) || source.Pages.Length == 0)
                throw new InvalidDataException("Не подтверждена схема потоков " + source.PlatformVersion);
            Directory.CreateDirectory(directory);
            CheckDirectory(directory);
            var settings = new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(false, true),
                CheckCharacters = true,
                NewLineHandling = NewLineHandling.Entitize,
                Indent = true,
                IndentChars = " "
            };
            string temporary = Path.Combine(directory, "project.epj.tmp");
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var xml = XmlWriter.Create(file, settings))
                Write(source, xml, token, report);
            report("Копирование вложений");
            Attachments(source.Data, directory);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, Path.Combine(directory, "project.epj"));
        }

        private static void CheckDirectory(string directory)
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Недопустимая ссылка в папке обмена.");
        }

        private static void Attachments(NativeArchive data, string directory)
        {
            foreach (string name in data.Names)
            {
                if (!name.StartsWith("DOC/", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("Images/", StringComparison.OrdinalIgnoreCase)) continue;
                var parts = name.Split('/');
                if (!parts.All(ProjectFiles.ValidName)) throw new InvalidDataException("Неверное имя вложения.");
                string folder = directory;
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    folder = Path.Combine(folder, parts[i]);
                    Directory.CreateDirectory(folder);
                    CheckDirectory(folder);
                }
                string target = Path.Combine(folder, parts.Last());
                byte[] bytes = data.Read(name);
                using (var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(bytes, 0, bytes.Length);
                using (var hash = SHA256.Create())
                    if (BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "") != ConversionCoordinator.Hash(target))
                        throw new IOException("Контрольная сумма вложения не совпала.");
            }
        }

        internal static void Open(XmlWriter xml, XElement header)
        {
            xml.WriteStartElement(header.Name.LocalName);
            foreach (var field in header.Attributes()) xml.WriteAttributeString(field.Name.LocalName, field.Value);
            foreach (var child in header.Elements()) child.WriteTo(xml);
        }

        private static void Write(NativeBackup source, XmlWriter xml, CancellationToken token, Action<string> report)
        {
            report("Обработка библиотек");
            var connections = source.Connections.Select(c => c.ExchangeElement()).Where(c => c != null).ToArray();
            var libraries = source.SymbolLibraries().ToArray();
            var metadata = source.ProjectObjects.ToLookup(n => n.Name.LocalName);
            int steps = 11 + source.Pages.Length + source.Locations.Length + connections.Length +
                source.Parts.Articles.Length + source.PropertyViews.Length;
            int masterSteps = source.Forms.Length + libraries.Sum(l => l.SymbolCount());
            int revision = source.PlatformVersion.Revision;
            var root = new XElement("EplanPxfRoot", new XAttribute("Name", "project"), new XAttribute("Type", "Project"),
                new XAttribute("Version", "2026.0." + revision), new XAttribute("PxfVersion", "1.23"),
                new XAttribute("SchemaVersion", "1.7." + revision), new XAttribute("Source", ""),
                new XAttribute("SourceProject", ""), new XAttribute("Description", ""),
                new XAttribute("ConfigurationFlags", 73732), new XAttribute("NumMainObjects", source.Pages.Length),
                new XAttribute("NumProjectSteps", steps), new XAttribute("NumMDSteps", masterSteps),
                new XAttribute("StreamSchema", StreamSchema));
            xml.WriteStartDocument();
            Open(xml, root);
            foreach (var link in source.SymbolLinks()) link.WriteTo(xml);
            foreach (var layer in source.Layers) layer.WriteTo(xml);
            Open(xml, source.Project);
            source.Settings.WriteTo(xml);
            foreach (var item in metadata["O211"]) item.WriteTo(xml);
            foreach (var location in source.Locations) location.WriteTo(xml);
            foreach (var library in libraries)
            {
                Open(xml, library.Header);
                foreach (var symbol in library.Symbols())
                {
                    token.ThrowIfCancellationRequested();
                    symbol.WriteTo(xml);
                }
                xml.WriteEndElement();
            }
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            report("Формы и изделия");
            new NativePageTree(source, true, files, token).WriteTo(xml);
            foreach (var link in connections) link.WriteTo(xml);
            foreach (var entry in metadata["O116"]) entry.WriteTo(xml);
            foreach (var article in source.Parts.Articles) article.WriteTo(xml);
            foreach (var view in source.PropertyViews) NativeObjectPxf.Encode(view).WriteTo(xml);
            report("Размещения и 3D");
            foreach (var item in ProjectPlacements(source))
            {
                token.ThrowIfCancellationRequested();
                item.WriteTo(xml);
            }
            new NativePageTree(source, false, files, token, report).WriteTo(xml);
            var tail = new[] { "O219", "O217", "O261", "O263", "O218", "O256", "O254" };
            var images = source.Geometry.Where(g => HasOwner(g, "219/")).ToDictionary(g => g.Key);
            var written = new HashSet<string>();
            foreach (var kind in tail)
                foreach (var item in metadata[kind])
                {
                    var key = (string)item.Attribute("R9");
                    if (kind == "O219" && key != null && written.Add(key))
                        NativeObjectPxf.Encode(images[key]).WriteTo(xml);
                    item.WriteTo(xml);
                }
            if (written.Count != images.Count) throw new InvalidDataException("Не записаны изображения структуры.");
            if (metadata.Any(g => g.Key != "O211" && g.Key != "O116" && !tail.Contains(g.Key)))
                throw new InvalidDataException("Не определён раздел метаданных.");
            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        private static bool HasOwner(NativeObject item, string prefix)
        {
            return item.Fields.Any(f => f.Code == 65 && f.Values.Cast<string>().Any(v => v.StartsWith(prefix, StringComparison.Ordinal)));
        }

        private static IEnumerable<XElement> ProjectPlacements(NativeBackup source)
        {
            var geometry = source.Geometry.Where(g => !HasOwner(g, "5/") && !HasOwner(g, "91/") &&
                !HasOwner(g, "219/")).ToDictionary(g => g.Key);
            var written = new HashSet<string>();
            foreach (var obj in new[] { source.Instances, source.Functions }.SelectMany(
                group => group.Where(o => o.Owner == null).OrderBy(NativePageTree.Id)))
            {
                var node = NativeObjectPxf.Encode(obj);
                foreach (var reference in node.DescendantsAndSelf().Attributes("R9"))
                {
                    string key = reference.Value;
                    while (key != null && written.Add(key))
                    {
                        NativeObject dependency;
                        if (!geometry.TryGetValue(key, out dependency))
                            throw new InvalidDataException("Неизвестный объект геометрии " + key);
                        var shape = NativeObjectPxf.Encode(dependency);
                        yield return shape;
                        key = (string)shape.Attribute("R9");
                    }
                }
                yield return node;
            }
            if (written.Count != geometry.Count) throw new InvalidDataException("Не выведена часть 3D-модели.");
        }
    }
}
