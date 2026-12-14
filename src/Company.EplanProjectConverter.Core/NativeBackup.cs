using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    // Experimental input for the offline exporter. No dependency on the source application.
    public sealed class NativeBackup
    {
        public XElement Project { get; private set; }
        public XElement[] ProjectObjects { get; private set; }
        public XElement[] Layers { get; private set; }
        public Version PlatformVersion { get; private set; }
        public XElement Settings { get; private set; }
        public IEnumerable<XElement> SymbolLinks()
        {
            var setting = Settings.Descendants("Setting").Single(n => (string)n.Attribute("name") == "SymbolLibs");
            int index = 0;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in setting.Elements("Val").Select(n => n.Value))
            {
                var link = new XElement("ESymLib");
                if (name.Length != 0)
                {
                    if (name.IndexOfAny(Path.GetInvalidFileNameChars()) != -1 || !names.Add(name))
                        throw new InvalidDataException("Неоднозначное имя библиотеки символов.");
                    link.Add(new XAttribute("Name", name), new XAttribute("ID", index));
                }
                yield return link;
                index++;
            }
        }

        public IEnumerable<NativeSymbolLibrary> SymbolLibraries()
        {
            foreach (var link in SymbolLinks().Where(l => l.Attribute("Name") != null))
                yield return new NativeSymbolLibrary(Data, (string)link.Attribute("Name"));
        }

        public XElement[] Locations { get; private set; }
        public NativePartCatalog Parts { get; private set; }
        public XElement[] Forms { get; private set; }
        public XElement[] Pages { get; private set; }
        public NativeRecord[] Blocks { get; private set; }
        public NativeObject[] Geometry { get; private set; }
        public NativeObject[] DetachedGeometry { get; private set; }
        public NativeObject[] Instances { get; private set; }
        public NativeObject[] Functions { get; private set; }
        public NativeObject[] PlaceholderTexts { get; private set; }
        public NativeObject[] PropertyViews { get; private set; }
        public NativeObject[] InterruptionPoints { get; private set; }
        public NativeObject[] Potentials { get; private set; }
        public NativeConnection[] Connections { get; private set; }

        private NativeBackup() { }

        internal NativeArchive Data { get; private set; }

        public static NativeBackup ReadRecords(string archive)
        {
            return ReadRecords(archive, CancellationToken.None);
        }

        internal static NativeBackup ReadRecords(string archive, CancellationToken token,
            string expectedName = null, string expectedDescriptor = null)
        {
            if (!ConversionCoordinator.IsAbsolute(archive)) throw new InvalidDataException("Нужна локальная копия.");
            using (File.Open(archive, FileMode.Open, FileAccess.Read, FileShare.Read))
                return Decode(NativeArchive.Open(archive, token), token, expectedName, expectedDescriptor);
        }

        // A renamed project can retain its original database basename in the archived link.
        // This value is metadata only. Never resolve it as a path or use it as the output name.
        public static string DatabaseName(byte[] link)
        {
            var lines = new UnicodeEncoding(false, true, true).GetString(link).TrimStart('\ufeff')
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length != 2 || lines[1] != "18.0" || !lines[0].EndsWith(".edb", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Не подтверждена схема базы 18.0.");
            string name = lines[0].Substring(0, lines[0].Length - 4);
            if (!ProjectFiles.ValidName(name))
                throw new InvalidDataException("Недопустимое имя базы в описании проекта.");
            return name;
        }

        private static NativeBackup Decode(NativeArchive data, CancellationToken token,
            string expectedName, string expectedDescriptor)
        {
            token.ThrowIfCancellationRequested();
            var descriptor = new UTF8Encoding(false, true).GetString(
                data.Read(data.Names.Contains("A_BAKINFO.XML", StringComparer.OrdinalIgnoreCase) ?
                    "A_BAKINFO.XML" : "_BAKINFO.XML", 65536));
            if (ProjectFiles.ArchiveFamily(descriptor) != "2026" || ProjectFiles.TransferHash(descriptor) != null)
                throw new InvalidDataException("Требуется обычный архив EPLAN 2026.");
            string projectName = ProjectFiles.ProjectName(descriptor);
            if ((expectedName != null && projectName != expectedName) ||
                (expectedDescriptor != null && descriptor.TrimStart('\uFEFF') != expectedDescriptor.TrimStart('\uFEFF')))
                throw new InvalidOperationException("Описание архива изменилось. Выберите его повторно.");
            DatabaseName(data.Read("_elkfile.elk", 65536));
            const int limit = 256 * 1024 * 1024;
            var reader = new NativeRecordReader(data.Read("Blob.eod", limit), data.Read("XBlob.eod", limit));
            Func<string, IEnumerable<NativeRecord>> records = name =>
                reader.Read(name, data.Read(name + ".eox", limit), data.Read(name + ".eod", limit))
                    .Select(row => { token.ThrowIfCancellationRequested(); return row; });
            var result = new NativeBackup
            {
                Data = data,
                PlatformVersion = Version.Parse(ProjectFiles.ProductVersion(descriptor)),
                Settings = NativeSettingsPxf.Encode(data),
                Locations = records("Location").Select(NativeObject.Decode).Select(NativeObjectPxf.Encode)
                    .OrderBy(o => (int)o.Attribute("A85")).ThenBy(o => (double)o.Attribute("A83")).ToArray(),
                Instances = records("Instance").Select(NativeObject.Decode).ToArray(),
                Functions = records("Function").Select(NativeObject.Decode).ToArray(),
                PlaceholderTexts = records("PlaceHolderText").Select(NativeObject.Decode).ToArray(),
                PropertyViews = records("PropertyView")
                    .OrderBy(r => unchecked((short)NativeRecordReader.Big(r.Header, 24, 2)))
                    .ThenBy(r => unchecked((short)NativeRecordReader.Big(r.Header, 26, 2)))
                    .ThenBy(r => r.Header[28]).ThenBy(r => BitConverter.ToString(r.Header, 29, 52), StringComparer.Ordinal)
                    .Select(NativeObject.Decode).ToArray(),
                InterruptionPoints = records("IPoint").Select(NativeObject.Decode).ToArray(),
                Potentials = records("Potential").Select(NativeObject.Decode).ToArray(),
                Connections = records("Connection").OrderBy(r => r.Header[24]).ThenBy(r => r.Id)
                    .Select(NativeConnection.Decode).ToArray()
            };
            var forms = records("Form").ToArray();
            if (forms.Any(row => row.Kind != 51 && row.Kind != 21 && row.Kind != 169))
                throw new InvalidDataException("Неизвестный тип формы.");
            var ordinaryForms = forms.Where(row => row.Kind != 169).Select(NativeObject.Decode)
                .Select(NativeObjectPxf.Encode).OrderBy(row => row.Name == "O21")
                .ThenBy(row => (int)row.Attribute("A901"))
                .ThenBy(row => (string)row.Attribute("A902"), StringComparer.OrdinalIgnoreCase);
            // A named contour may occur more than once. Keep its actual ID and its own placement tree.
            result.Forms = ordinaryForms.Concat(forms.Where(row => row.Kind == 169)
                .Select(NativeObject.Decode).Select(NativeObjectPxf.Encode)).ToArray();
            result.Layers = records("Layer").Select(row =>
            {
                if (row.Kind != 76 || result.PlatformVersion.Revision < 0)
                    throw new InvalidDataException("Не подтверждена версия слоя.");
                var layer = NativeObjectPxf.Encode(NativeObject.Decode(row));
                layer.SetAttributeValue("Build", result.PlatformVersion.Revision);
                return layer;
            }).OrderBy(o => (int)o.Attribute("A1426")).ToArray();
            var project = records("Project").Where(row => row.Kind != 257).ToArray();
            result.Project = NativeObjectPxf.Encode(NativeObject.Decode(project.Single(row => row.Kind == 14)));
            result.ProjectObjects = NativeObjectPxf.ProjectObjects(project.Where(row => row.Kind != 14)
                .Concat(records("Component").OrderBy(r => unchecked((short)NativeRecordReader.Big(r.Header, 30, 2)))
                    .ThenBy(r => NativeRecordReader.Big(r.Header, 32, 4)).ThenBy(r => BitConverter.ToDouble(r.Header, 36)))
                .Concat(records("PlcIoEntries").OrderBy(r => BitConverter.ToString(r.Header, 40, 192), StringComparer.Ordinal))
                .Concat(records("Relation").Where(row => row.Kind == 254)
                    .OrderBy(r => BitConverter.ToString(r.Header, 24, 12), StringComparer.Ordinal))
                .Concat(records("User").Where(row => row.Kind == 211)));
            result.Parts = new NativePartCatalog(records("Article"), records("ArticleRef"), result);
            result.Pages = NativePagePxf.Sort(records("Page"), result.Locations);
            // Expand each drawing block on demand. The table can contain hundreds of thousands of shapes.
            var blocks = new List<NativeRecord>();
            var geometry = new List<NativeObject>();
            foreach (var block in records("Block"))
            {
                token.ThrowIfCancellationRequested();
                if (block.Kind == 5) blocks.Add(block);
                else if (block.Kind == 161 || block.Kind == 229) geometry.Add(NativeObject.Decode(block));
                else throw new InvalidDataException("Неизвестный тип блока " + block.Kind);
            }
            result.Blocks = blocks.ToArray();
            result.LinkGeometry(geometry, token);
            if (result.Connections.Length != 0)
            {
                var objects = new HashSet<string>(StringComparer.Ordinal);
                foreach (var key in result.Functions.Concat(result.InterruptionPoints).Concat(result.Potentials)
                    .Concat(result.Instances).Select(f => f.Key))
                    if (!objects.Add(key)) throw new InvalidDataException("Неоднозначный ключ объекта " + key);
                foreach (var linkRecord in result.Connections)
                    if ((linkRecord.Source != null && !objects.Contains(linkRecord.Source)) ||
                        (linkRecord.Target != null && !objects.Contains(linkRecord.Target)))
                        throw new InvalidDataException("Не найден объект на конце соединения " + linkRecord.Fields.Attribute("A1"));
            }
            result.CheckPotentialReferences();
            return result;
        }

        public IEnumerable<XElement> FormTrees()
        {
            return new NativePageTree(this, true).Read();
        }

        public IEnumerable<XElement> PageTrees()
        {
            return new NativePageTree(this).Read();
        }

        // Compare nested R9 references to A65 on the target. A drawing block may
        // reference an image via a nested S91 rather than a field of O5 itself.
        private static IEnumerable<string> References(NativeObject item)
        {
            foreach (var field in item.Fields)
            {
                if (field.Child != null)
                {
                    foreach (var key in References(field.Child)) yield return key;
                }
                else if (field.Code == 9)
                    foreach (string key in field.Values)
                        if (key.StartsWith("161/", StringComparison.Ordinal) || key.StartsWith("229/", StringComparison.Ordinal))
                            yield return key;
            }
        }

        private void LinkGeometry(List<NativeObject> geometry, CancellationToken token)
        {
            var links = geometry.ToDictionary(item => item.Key, item => new HashSet<string>());
            foreach (var source in Functions.Concat(Instances).Concat(geometry).Concat(Blocks.Select(NativeObject.Decode)))
            {
                token.ThrowIfCancellationRequested();
                foreach (var key in References(source))
                {
                    HashSet<string> owners;
                    if (!links.TryGetValue(key, out owners))
                        throw new InvalidDataException("Отсутствует блок геометрии " + key);
                    owners.Add(source.Key);
                }
            }
            foreach (var definition in ProjectObjects.Where(node => node.Name == "O219" && node.Attribute("R9") != null))
            {
                string key = (string)definition.Attribute("R9");
                if (!key.StartsWith("161/", StringComparison.Ordinal) || !links.ContainsKey(key))
                    throw new InvalidDataException("Не найдено изображение структуры " + key);
                links[key].Add((string)definition.Attribute("A1"));
            }
            var attached = new HashSet<string>();
            foreach (var item in geometry)
            {
                var reverse = item.Fields.Where(f => f.Code == 65).SelectMany(f => f.Values)
                    .Cast<string>().Where(k => k != "65535/2147483647");
                if (!links[item.Key].SetEquals(reverse))
                    throw new InvalidDataException("Не совпадают ссылки 3D " + item.Key);
                if (item.Kind == 161 && links[item.Key].Count != 0) attached.Add(item.Key);
            }
            foreach (var shape in geometry.Where(item => item.Kind == 229))
                if (links[shape.Key].Any(attached.Contains)) attached.Add(shape.Key);
            Geometry = geometry.Where(item => attached.Contains(item.Key)).ToArray();
            DetachedGeometry = geometry.Where(item => !attached.Contains(item.Key)).ToArray();
        }

        // O192 is native topology. Retain the data for verification after import.
        private void CheckPotentialReferences()
        {
            var links = new HashSet<string>(Connections.Where(c => c.RequiresModelCheck)
                .Select(c => (string)c.Fields.Attribute("A1")));
            var pages = new HashSet<string>(Pages.Select(p => (string)p.Attribute("A1")));
            var functions = new HashSet<string>(Functions.Select(f => f.Key));
            foreach (var network in Potentials.Where(p => p.Kind == 192))
            {
                foreach (var field in network.Fields)
                {
                    if (field.Code == 2723 || field.Code == 2725) continue;
                    var targets = field.Code == 2722 ? links : field.Code == 2724 ? functions : field.Code == 2726 ? pages : null;
                    if (targets == null || field.Values.Any(value => !targets.Contains((string)value)))
                        throw new InvalidDataException("Не подтверждены связи потенциала " + network.Key);
                }
            }
        }
    }
}
