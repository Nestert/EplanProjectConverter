using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Company.EplanProjectConverter.Core;
using Company.EplanProjectBackup.Tests;

namespace Company.EplanProjectConverter.Tests
{
    internal static class Program
    {
        private static int Main()
        {
            var tests = new TestRunner();
            tests.Run("Only upgrades to a newer installed family", Routes);
            tests.Run("Source, destination and archive checks", Paths);
            tests.Run("No archive before second verification", Publish);
            tests.Run("Cancellation and incomplete work", Cancel);
            tests.Run("Safe diagnostic report", Report);
            tests.Run("Archive metadata", Formats);
            tests.Run("Restore missing attachments, reject conflicts", Attachments);
#if !CONVERTER_PROBE
            tests.Run("Ordinary 2026 backup from 2023", Direct);
            tests.Run("Shared folder round trip and integrity", Exchange);
            tests.Run("Prepared transfer between two computers", Transfer);
            tests.Run("Semantic snapshot checks", SnapshotTests.Run);
#endif
            return tests.Finish();
        }

        private static void Routes()
        {
            var versions = new[] { "2.9", "2023", "2025", "2026" };
            for (int i = 0; i < versions.Length; i++)
                for (int j = 0; j < versions.Length; j++)
                    Assert.Equal(j > i, ConversionCoordinator.Supports(versions[i], versions[j]), "Invalid route");
            Assert.True(ConversionCoordinator.Supports("2024", "2026"), "No source installation required");
            Assert.True(ConversionCoordinator.Supports("2022", "2023"), "Older input");
            Assert.True(!ConversionCoordinator.Supports("2026", "2023"), "Downgrade");
            Assert.True(!ConversionCoordinator.Supports("2023", "2024"), "Unknown target");
            Assert.True(!ConversionCoordinator.Supports(null, "2023"), "Unknown source");
        }

        private static void Reject(Action action)
        {
            try { action(); }
            catch (InvalidOperationException) { return; }
            catch (IOException) { return; }
            throw new Exception("Expected rejection");
        }

        private static void Paths()
        {
            var request = new ConversionRequest { SourceVersion = "2023", TargetVersion = "2026",
                SourcePath = @"C:\jobs\test.elk", Destination = @"C:\jobs\test.edb\out", CurrentProject = true };
            Reject(delegate { ConversionCoordinator.Validate(request, "2026", new[] { "2023", "2026" }); });
            request.Destination = @"C:\output";
            Reject(delegate { ConversionCoordinator.Validate(request, "2026", new[] { "2023", "2026" }); });
            Reject(delegate { ConversionCoordinator.Validate(request, "2023", new[] { "2023" }); });
            ConversionCoordinator.Validate(request, "2023", new[] { "2023", "2026" });
            request.CurrentProject = false;
            Reject(delegate { ConversionCoordinator.Validate(request, "2026", new[] { "2023", "2026" }); });
            request.SourcePath = @"C:\jobs\резерв №1.zw1";
            ConversionCoordinator.Validate(request, "2026", new[] { "2026" });
            request.SourcePath = @"C:archive.zw1";
            Reject(delegate { ConversionCoordinator.Validate(request, "2023", new[] { "2023", "2026" }); });
        }

        private static void Publish()
        {
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            var archive = Path.Combine(folder, "result.zw1");
            var output = Path.Combine(folder, "Проверка.zw1");
            try
            {
                var check = new Verification();
                File.WriteAllText(archive, "new");
                Reject(delegate { check.Publish(archive, output); });
                check.RecordUpgrade(new string[0]);
                Reject(delegate { check.Publish(archive, output); });
                check.RecordRestore(new[] { "Отсутствует клемма" });
                Reject(delegate { check.Publish(archive, output); });
                Assert.True(!File.Exists(output), "Premature publication");
                check = new Verification();
                check.RecordUpgrade(new string[0]);
                check.RecordRestore(new string[0]);
                Reject(delegate { check.Publish(archive, output, "wrong"); });
                Assert.True(!File.Exists(output), "Wrong checksum published");
                check.Publish(archive, output);
                Assert.Equal("new", File.ReadAllText(output), "Wrong archive");
                File.WriteAllText(archive, "changed");
                Reject(delegate { check.Publish(archive, output); });
                Assert.Equal("new", File.ReadAllText(output), "Overwrote existing file");
            }
            finally { Directory.Delete(folder, true); }
        }

        private static void Cancel()
        {
            var check = new Verification();
            Reject(delegate { check.RecordRestore(new string[0]); });
            check.RecordUpgrade(new[] { "Утрачено соединение" });
            Reject(delegate { check.RecordRestore(new string[0]); });
            Assert.True(!check.Passed, "Lost issue");
            var cancelled = new Verification();
            cancelled.RecordUpgrade(new string[0]);
            cancelled.RecordRestore(new string[0]);
            cancelled.Cancel();
            Assert.True(!cancelled.Passed, "Published cancelled job");
        }

        private static void Direct()
        {
            var r = new ConversionRequest { SourceVersion = "2026", TargetVersion = "2023",
                SourcePath = @"C:\jobs\plain.zw1", Destination = @"C:\out" };
            Assert.True(r.Direct, "Plain backup should select automatic export");
            ConversionCoordinator.Validate(r, "2023", new[] { "2023", "2026" });
            Reject(delegate { ConversionCoordinator.Validate(r, "2023", new[] { "2023" }); });
            r.HelperFolder = @"\\server\trusted";
            ConversionCoordinator.Validate(r, "2023", new[] { "2023" });
            var job = new WorkerTicket { Id = Guid.NewGuid().ToString("N"), Phase = "export",
                SourceVersion = "2026", TargetVersion = "2023", ProjectName = "Test", InputHash = new string('1', 64) };
            Assert.True(job.ValidFor("2026") && !job.ValidFor("2023"), "No 2026 database open in 2023");
            job.Phase = "import";
            Assert.True(!job.ValidFor("2023"), "Missing digest");
            job.PayloadHash = new string('2', 64);
            Assert.True(job.ValidFor("2023") && !job.ValidFor("2026"), "Target check");
            job.Phase = "target";
            Assert.True(!job.ValidFor("2023"), "Direct input cannot use Restore in 2023");
            r.CurrentProject = true;
            r.SourcePath = @"C:\jobs\test.elk";
            Reject(delegate { ConversionCoordinator.Validate(r, "2026", new[] { "2023", "2026" }); });
        }

        private static void Exchange()
        {
            var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var source = Path.Combine(dir, "input.zw1");
                var result = Path.Combine(dir, "answer.zip");
                File.WriteAllText(source, "native");
                var hash = ConversionCoordinator.Hash(source);
                var client = DirectExchange.Send(dir, Guid.NewGuid().ToString("N"), source, hash);
                var worker = DirectExchange.Claim(dir);
                Assert.True(worker != null && DirectExchange.Claim(dir) == null, "No second claim");
                string tmp = Path.Combine(dir, "local.zw1");
                worker.ReadInput(tmp);
                Assert.Equal("native", File.ReadAllText(tmp), "Wrong input");
                Assert.True(client.Receive(result) == null, "Premature response");
                File.WriteAllText(tmp, "payload");
                worker.Reply(tmp, ConversionCoordinator.Hash(tmp));
                Assert.True(Path.GetFileName(Directory.GetFiles(dir, "*.reply").Single()).Length <= 112,
                    "Leave room for long Windows share paths");
                Assert.Equal(ConversionCoordinator.Hash(tmp), client.Receive(result), "Wrong answer");
                Assert.Equal("payload", File.ReadAllText(result), "Missing answer");
                client.Cleanup();
                client = DirectExchange.Send(dir, Guid.NewGuid().ToString("N"), source, hash);
                worker = DirectExchange.Claim(dir);
                worker.Reply(tmp, ConversionCoordinator.Hash(tmp));
                File.WriteAllText(Directory.GetFiles(dir, "*.reply").Single(), "corrupt");
                Reject(delegate { client.Receive(result + ".other"); });
                client.Cleanup();
                client = DirectExchange.Send(dir, Guid.NewGuid().ToString("N"), source, hash);
                client.Cleanup();
                Assert.True(DirectExchange.Claim(dir) == null, "Cancelled request");
                Assert.Equal("native", File.ReadAllText(source), "Changed source");
            }
            finally { Directory.Delete(dir, true); }
        }

        private static void Transfer()
        {
            var request = new ConversionRequest { SourceVersion = "2026", TargetVersion = "2023",
                SourcePath = @"C:\jobs\input.zw1", Destination = @"C:\jobs" };
            Reject(delegate { ConversionCoordinator.Validate(request, "2023", new[] { "2023" }); });
            request.TransferInput = true;
            ConversionCoordinator.Validate(request, "2023", new[] { "2023" });
            request.TargetVersion = "2026";
            Reject(delegate { ConversionCoordinator.Validate(request, "2026", new[] { "2026" }); });
            request.TransferInput = false;
            request.PrepareTransfer = true;
            ConversionCoordinator.Validate(request, "2026", new[] { "2026" });
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var project = Directory.CreateDirectory(Path.Combine(folder, "Trial.edb")).FullName;
                var doc = Directory.CreateDirectory(Path.Combine(project, "DOC")).FullName;
                File.WriteAllText(Path.Combine(doc, "Тест.txt"), "test");
                string epj = Path.Combine(folder, "project.epj");
                File.WriteAllText(epj, "<EplanPxfRoot Type='Project' Version='2026.0.3' NumMainObjects='1'/>");
                string zip = Path.Combine(folder, "payload.zip");
                TransferPackage.Create(zip, project, epj, "2026", "Trial", "pages");
                var hash = ConversionCoordinator.Hash(zip);
                string descriptor = "<prj name='Trial'><prodversion>2026.0.3.25794</prodversion><comment>" +
                    TransferPackage.Marker + hash + "</comment></prj>";
                Assert.Equal("2026.0.3.25794", ProjectFiles.ProductVersion(descriptor), "Exact build");
                Assert.Equal(hash, ProjectFiles.TransferHash(descriptor), "Transfer marker");
                Assert.True(ProjectFiles.TransferHash("<prj/>") == null, "Plain backup");
                var target = Path.Combine(folder, "import");
                Assert.Equal("pages", TransferPackage.Unpack(zip, target, "2026", "Trial", hash), "Page signature");
                Assert.Equal("test", File.ReadAllText(Path.Combine(target, "DOC", "Тест.txt")), "Document");
                Reject(delegate { TransferPackage.Unpack(zip, target+"1", "2026", "Trial", "bad"); });
                Reject(delegate { TransferPackage.Unpack(zip, target+"2", "2026", "other", hash); });
                using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Update))
                    archive.CreateEntry("Images/../../escape.txt");
                Reject(delegate { TransferPackage.Unpack(zip, target+"3", "2026", "Trial", ConversionCoordinator.Hash(zip)); });
                Assert.True(!File.Exists(Path.Combine(folder, "escape.txt")), "No traversal");
            }
            finally { Directory.Delete(folder, true); }
        }

        private static void Formats()
        {
            Assert.Equal("2026", ProjectFiles.ArchiveFamily("<prj><prodversion>2026.0.3.25794</prodversion></prj>"), "Metadata");
            Assert.Equal("2024", ProjectFiles.ArchiveFamily("<prj><prodversion>2024.0.1</prodversion></prj>"), "Intermediate version");
            Reject(delegate { ProjectFiles.ArchiveFamily("<prj/>"); });
            Assert.Equal("Проект №1", ProjectFiles.ProjectName("<prj name='Проект №1'/>"), "Preserve project name");
            Reject(delegate { ProjectFiles.ProjectName("<prj name='../escape'/>"); });
            Reject(delegate { ProjectFiles.ProjectName("<prj name='CON'/>"); });
        }

        private static void Attachments()
        {
            string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string source = Directory.CreateDirectory(Path.Combine(folder, "src", "Images", "test")).FullName;
            string target = Directory.CreateDirectory(Path.Combine(folder, "dst")).FullName;
            try
            {
                File.WriteAllText(Path.Combine(source, "1.jpg"), "image");
                ProjectFiles.CopyAttachments(Path.Combine(folder, "src"), target);
                string file = Path.Combine(target, "Images", "test", "1.jpg");
                Assert.Equal("image", File.ReadAllText(file), "Missing image");
                File.WriteAllText(file, "different");
                Reject(delegate { ProjectFiles.CopyAttachments(Path.Combine(folder, "src"), target); });
                Assert.Equal("different", File.ReadAllText(file), "Overwrote conflict");
            }
            finally { Directory.Delete(folder, true); }
        }

        private static void Report()
        {
            var result = new ConversionResult { Message = "A<B", Differences = new List<string> { "<script>1</script>" } };
            var html = ConversionReport.Html(new ConversionRequest { SourceVersion = "2023", TargetVersion = "2026" }, result);
            Assert.Contains("A&lt;B", html, "Message");
            Assert.Contains("&lt;script&gt;", html, "Escape");
            Assert.True(!html.Contains("<script>"), "Injected markup");
        }
    }
}
