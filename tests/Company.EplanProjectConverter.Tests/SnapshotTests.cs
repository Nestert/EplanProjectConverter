using System;
using System.IO;
using System.Linq;
using Company.EplanProjectConverter.Core;

namespace Company.EplanProjectConverter.Tests
{
    public static class SnapshotTests
    {
        public static void Run()
        {
            Require(ProjectSnapshot.PageIndex(new[] { "A", "B" }) == ProjectSnapshot.PageIndex(new[] { "B", "A" }), "page order");
            Require(ProjectSnapshot.PageIndex(new[] { "A", "A" }) != ProjectSnapshot.PageIndex(new[] { "A" }), "missing page");
            var first = Sample("A", "B", "A");
            Require(SnapshotComparer.Compare(first, Sample("B", "A", "A")).Count == 0, "order");
            var changes = SnapshotComparer.Compare(first, Sample("B", "B", "A"));
            Require(changes.Any(x => x.Contains("-X1")), "duplicate multiplicity and diagnostic tag");
            Require(SnapshotComparer.Compare(first, Sample("a", "B", "A")).Count > 0, "ordinal");
            Require(SnapshotComparer.Compare(new ProjectSnapshot(), new ProjectSnapshot()).Count > 0, "missing checks");
            Require(ProjectSnapshot.Digest("A|B", "C") != ProjectSnapshot.Digest("A", "B|C"), "boundaries");
            Require(ProjectSnapshot.Digest("A", null) != ProjectSnapshot.Digest("A", ""), "missing value");
            Require(ProjectSnapshot.Digest("1", "2") != ProjectSnapshot.Digest(1, 2), "typed fields");

            var folder = Path.Combine(Path.GetTempPath(), "converter-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var doc = Path.Combine(folder, "part.txt");
            try
            {
                var unread = new ProjectSnapshot();
                foreach (SnapshotSection section in Enum.GetValues(typeof(SnapshotSection)))
                    unread.Read(section, delegate
                    {
                        if (section == SnapshotSection.Connections) throw new IOException("private value");
                        unread.Add("Проект", "P", "ok");
                    });
                var errors = SnapshotComparer.IncompleteSections(unread);
                Require(errors.Count > 0 && !errors.Any(x => x.Contains("private value")), "both unread");

                File.WriteAllText(doc, "same size 1");
                var before = Files(folder);
                using (File.Open(doc, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Require(SnapshotComparer.Compare(Files(folder), Files(folder)).Count > 0, "locked attachment");
                File.WriteAllText(doc, "same size 2");
                Require(SnapshotComparer.Compare(before, Files(folder)).Count > 0, "file digest");
                Require(SnapshotComparer.Compare(before, before).Count == 0, "file capture");
                var absent = Files(Path.Combine(folder, "DOC"));
                Require(SnapshotComparer.Compare(absent, absent).Count == 0, "optional folder");
                var invalid = Files(Path.Combine(folder, "missing.edb", "DOC"));
                Require(SnapshotComparer.Compare(invalid, invalid).Count > 0, "missing project");
            }
            finally
            {
                File.Delete(doc);
                Directory.Delete(folder);
            }
        }

        private static ProjectSnapshot Sample(params string[] pins)
        {
            var result = new ProjectSnapshot();
            foreach (SnapshotSection section in Enum.GetValues(typeof(SnapshotSection)))
                result.Read(section, delegate
                {
                    if (section == SnapshotSection.Project) result.Add("Проект", "P", "ok");
                    if (section == SnapshotSection.Terminals)
                        foreach (var pin in pins) result.Add("Клеммы", "-X1", "1", pin);
                });
            return result;
        }

        private static ProjectSnapshot Files(string folder)
        {
            var result = new ProjectSnapshot();
            foreach (SnapshotSection section in Enum.GetValues(typeof(SnapshotSection)))
                result.Read(section, delegate
                {
                    if (section == SnapshotSection.Project) result.Add("Проект", "P", "ok");
                    if (section == SnapshotSection.Documents) result.AddFiles("DOC", folder);
                });
            return result;
        }

        private static void Require(bool ok, string check)
        {
            if (!ok) throw new Exception("Snapshot: " + check);
        }
    }
}
