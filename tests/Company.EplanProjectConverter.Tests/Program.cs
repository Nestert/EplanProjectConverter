using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Company.EplanProjectConverter.Core;
using Company.EplanProjectBackup.Tests;
#if !CONVERTER_PROBE
using Company.EplAddin.ProjectConverter;
#endif

namespace Company.EplanProjectConverter.Tests
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
#if !CONVERTER_PROBE
            if (args.Length == 3 && args[0] == "--compare-native-closed")
            {
                var index = NativeModelIndex.FromSource(NativeBackup.ReadRecords(Path.GetFullPath(args[1])));
                var differences = index.CompareClosedTarget(Path.GetFullPath(args[2])).ToArray();
                foreach (string line in differences) Console.WriteLine(line);
                return differences.Length == 0 ? 0 : 1;
            }
            if ((args.Length == 3 || args.Length == 4) && args[0] == "--compare-native-epj")
                return NativeXmlComparison.CompareDocuments(args[1], args[2], args.Length == 4 ? args[3] : null);
            if (args.Length == 3 && args[0] == "--write-native-exchange")
            {
                try
                {
                    var sample = NativeBackup.ReadRecords(Path.GetFullPath(args[1]));
                    NativePxfWriter.Create(sample, Path.GetFullPath(args[2]));
                    Console.WriteLine("Experimental EPJ written, pages {0}, part cards {1}, pending O18 {2}",
                        sample.Pages.Length, sample.Parts.Articles.Length, sample.Connections.Count(c => c.RequiresModelCheck));
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex);
                    return 1;
                }
            }
            if (args.Length == 3 && args[0] == "--check-native-records")
                return NativeXmlComparison.CompareRecords(args[1], args[2]);
#endif
            if (args.Length != 0) return 2;
            var tests = new TestRunner();
            tests.Run("Only upgrades to a newer installed family", Routes);
            tests.Run("Source, destination and archive checks", Paths);
            tests.Run("No archive before second verification", Publish);
            tests.Run("Cancellation and incomplete work", Cancel);
            tests.Run("Safe diagnostic report", Report);
            tests.Run("Unresolved route points retain side, device and local data", RoutePointReport);
            tests.Run("Source view warnings by page, including repeated IDs", NativeRecordTests.SourceViewReport);
            tests.Run("Archive metadata", Formats);
            tests.Run("Restore missing attachments, reject conflicts", Attachments);
#if !CONVERTER_PROBE
            tests.Run("Native placement ownership and signed fields", NativeRecordTests.PlacementFields);
            tests.Run("Resolve master images by original directory", NativeRecordTests.MasterImagePaths);
            tests.Run("Offline archive paths, checksums and limits", NativeRecordTests.ArchiveRecords);
            tests.Run("Offline archive link metadata and schema", NativeRecordTests.ArchiveLink);
            tests.Run("Part reference header, owner and index", NativeRecordTests.ArticleReference);
            tests.Run("Part variant and nested templates", NativeRecordTests.Article);
            tests.Run("Plot frame columns and bounds", NativeRecordTests.PlotFrame);
            tests.Run("Standalone contour and stream", NativeRecordTests.Contours);
            tests.Run("Symbol index order and integrity", NativeRecordTests.SymbolIndex);
            tests.Run("Symbol libraries and legacy row stride", NativeRecordTests.Symbols);
            tests.Run("Exact shape bytes", NativeRecordTests.ShapeBytes);
            tests.Run("Native mesh stream", NativeRecordTests.MeshStream);
            tests.Run("3D attachment vectors", NativeRecordTests.GeometryStreams);
            tests.Run("Native function properties and children", NativeRecordTests.FunctionFields);
            tests.Run("Article owners survive connection renumbering", NativeRecordTests.OwnerIdentity);
            tests.Run("Cable and embedded connection", NativeRecordTests.EmbeddedCable);
            tests.Run("Compare potential membership, not generated ID", NativeRecordTests.NetworkMembership);
            tests.Run("Native model multiplicity", NativeRecordTests.ModelIndex);
            tests.Run("View part preserves existing and unresolved connection references", NativeRecordTests.ViewSource);
            tests.Run("Native connection endpoints", NativeRecordTests.Connections);
            tests.Run("Export a standalone shield once, keep generated shields implicit", NativeRecordTests.StandaloneShield);
            tests.Run("Compare A221 for explicit standalone shields", NativeRecordTests.ShieldComparison);
            tests.Run("Retain cable assignment and wire data on connected paths", NativeRecordTests.WireProperties);
            tests.Run("Ordered route points and segments survive import", NativeRecordTests.RoutingPath);
            tests.Run("Explain jumper changes only for uniquely paired connections", NativeRecordTests.JumperChanges);
            tests.Run("Reject ambiguous feedthrough explanations", NativeRecordTests.AmbiguousFeedthroughs);
            tests.Run("Explain feedthrough changes without accepting split or ambiguous paths", NativeRecordTests.ConnectionChanges);
            tests.Run("Instance 2717 reference arrays and repeated scalar fields", NativeRecordTests.ReferenceArray2717);
            tests.Run("Nested dimension text and units", NativeRecordTests.DimensionText);
            tests.Run("Long article references and table identity", NativeRecordTests.LongReference);
            tests.Run("Native object records and compressed continuations", NativeRecordTests.Run);
            tests.Run("Ordinary 2026 backup from 2023", Direct);
            tests.Run("Local imports require the correct EPJ source", LocalImport);
            tests.Run("Import embedded EPJ in the current EPLAN 2023 command", LocalTransfer);
            tests.Run("Transfer details must match the package fingerprint", TransferDetails);
            tests.Run("Transfer detects changed endpoints without relying on counts", TransferEnds);
            tests.Run("Transfer preserves mechanical feedthroughs on the correct connections", TransferFeedthroughs);
            tests.Run("Offline job runs in 2023 alone", Offline);
            tests.Run("Destination workspace belongs to an explicit local offline request", WorkspaceRoute);
            tests.Run("Offline workspace claims a new private directory, never an existing project", WorkspaceDirectory);
            tests.Run("Prepared import is bound to one synchronous action on the same thread", LocalAction);
            tests.Run("Offline preparation rejects wrong phases, tampering and cancellation", Preparation);
            tests.Run("Offline staging stops during copy and never overwrites a job", CopyCancellation);
            tests.Run("Offline staging binds the selected descriptor to the copied archive", ChangedDescriptor);
            tests.Run("Offline conversion never scans other platforms in 2023", OfflineDiscovery);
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

#if !CONVERTER_PROBE
        private static void LocalAction()
        {
            int runs = 0;
            var answer = new WorkerReply();
            Func<WorkerReply> import = delegate { runs++; return answer; };
            string stale = null;
            Reject(() => OfflineAction.Dispatch(import,
                token => { stale = token; return true; }));
            Reject(() => OfflineAction.Dispatch(import, token => false));
            var result = OfflineAction.Dispatch(import, token =>
            {
                Assert.True(!OfflineAction.Invoke(stale), "Expired token");
                Assert.True(!OfflineAction.Invoke(null), "Missing token");
                bool accepted = true;
                var thread = new System.Threading.Thread(() =>
                    { accepted = OfflineAction.Invoke(token); });
                thread.Start();
                thread.Join();
                Assert.True(!accepted, "Reject off-thread call");
                Reject(() => OfflineAction.Dispatch(import, nested => true));
                Assert.True(OfflineAction.Invoke(token), "Registered action");
                Assert.True(!OfflineAction.Invoke(token), "Already used");
                return true;
            });
            Assert.Equal(1, runs, "Import once");
            Assert.True(object.ReferenceEquals(answer, result), "Return verified reply");
            Assert.True(!OfflineAction.Invoke(stale), "No pending import");
        }

#endif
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

        private static void OfflineDiscovery()
        {
            Func<string[]> forbidden = delegate { throw new InvalidOperationException("Unexpected discovery"); };
            var versions = ConversionCoordinator.AvailableVersions("2023", true, forbidden);
            Assert.True(versions.Length == 1 && versions[0] == "2023", "Only the running host is required");
            Func<string[]> installed = delegate { return new[] { "2023", "2026" }; };
            Assert.Equal(2, ConversionCoordinator.AvailableVersions("2023", false, installed).Length,
                "Retain upgrades and explicit helper choice");
            Assert.Equal(2, ConversionCoordinator.AvailableVersions("2026", true, installed).Length,
                "Another host must still discover 2023");
        }

        private static void Offline()
        {
            var request = new ConversionRequest { SourceVersion = "2026", TargetVersion = "2023", Offline = true,
                SourcePath = @"C:\jobs\plain.zw1", Destination = @"C:\out" };
            var installed = new[] { "2023" };
            Assert.True(!request.Direct, "No helper export");
            ConversionCoordinator.Validate(request, "2023", installed);
            request.HelperFolder = @"\\server\trusted";
            Reject(delegate { ConversionCoordinator.Validate(request, "2023", installed); });
            request.HelperFolder = null;
            request.TransferInput = true;
            Reject(delegate { ConversionCoordinator.Validate(request, "2023", installed); });
            request.TransferInput = false;
            request.SourceVersion = "2025";
            Reject(delegate { ConversionCoordinator.Validate(request, "2023", installed); });
            var job = new WorkerTicket { Phase = "offline", ProjectName = "Test", SourceVersion = "2026",
                TargetVersion = "2023", InputHash = new string('a', 64) };
            Assert.True(job.ValidFor("2023") && !job.ValidFor("2026"), "Offline only in target");
            job.PayloadHash = job.InputHash;
            Assert.True(!job.ValidFor("2023"), "No prepared payload");
            job.PayloadHash = null;
            job.PreparedCopy = true;
            Assert.True(!job.ValidFor("2023"), "No open project");
            job.PreparedCopy = false;
            job.InputHash = null;
            Assert.True(!job.ValidFor("2023"), "Needs input digest");
        }

        private static void WorkspaceRoute()
        {
            var request = new ConversionRequest { Offline = true, SourceVersion = "2026", TargetVersion = "2023",
                SourcePath = @"C:\jobs\input.zw1", Destination = @"C:\results" };
            var installed = new[] { "2023", "2026" };
            Assert.True(!request.WorkInDestination, "Preserve private default");
            request.WorkInDestination = true;
            ConversionCoordinator.Validate(request, "2023", installed);
            Reject(() => ConversionCoordinator.Validate(request, "2026", installed));
            request.Offline = false;
            Reject(() => ConversionCoordinator.Validate(request, "2023", installed));
            request.TransferInput = true;
            Reject(() => ConversionCoordinator.Validate(request, "2023", installed));
            Assert.True(typeof(WorkerTicket).GetProperty("WorkInDestination") == null, "No work path accepted from disk");
        }

        private static void WorkspaceDirectory()
        {
            string parent = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                string id = Guid.NewGuid().ToString("N");
                string folder = Path.Combine(parent, "Результат 2023");
                Reject(() => OfflinePreparation.ReserveWorkspace(folder, ".."));
                Reject(() => OfflinePreparation.ReserveWorkspace(Path.Combine(parent, "project.edb", "DOC"), id));
                Reject(() => OfflinePreparation.ReserveWorkspace(@"\\server\share", id));
                Assert.True(!Directory.Exists(folder) && !Directory.Exists(Path.Combine(parent, "project.edb")), "Rejected before writing");
                string root = OfflinePreparation.ReserveWorkspace(folder, id);
                Assert.Equal(Path.Combine(folder, id), root, "Work on chosen drive");
                Assert.True(new DirectoryInfo(root).GetAccessControl().AreAccessRulesProtected, "Do not inherit shared access");
                string marker = Path.Combine(root, "sentinel.txt");
                File.WriteAllText(marker, "keep");
                Reject(() => OfflinePreparation.ReserveWorkspace(folder, id));
                Assert.Equal("keep", File.ReadAllText(marker), "Do not reuse another job");
                Assert.Equal(1, Directory.GetFileSystemEntries(folder).Length, "No staging debris");
            }
            finally { Directory.Delete(parent, true); }
        }

        private static void ChangedDescriptor()
        {
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                string source = Path.Combine(root, "source.zw1");
                string descriptor = "<prj name='Probe'><prodversion>2026.0.3.25794</prodversion><comment>A</comment></prj>";
                using (var archive = System.IO.Compression.ZipFile.Open(source, System.IO.Compression.ZipArchiveMode.Create))
                using (var writer = new StreamWriter(archive.CreateEntry("_BAKINFO.XML").Open()))
                    writer.Write(descriptor.Replace(">A<", ">B<"));
                var job = new WorkerTicket { Phase = "offline", ProjectName = "Probe", SourceVersion = "2026",
                    TargetVersion = "2023", Id = Path.GetFileName(root) };
                bool refused = false;
                try { OfflinePreparation.CopyAndBuild(job, root, source, descriptor, System.Threading.CancellationToken.None, null); }
                catch (InvalidOperationException error) { refused = error.Message.Contains("Описание архива изменилось"); }
                Assert.True(refused && !Directory.Exists(Path.Combine(root, "exchange")), "Descriptor changed before conversion");
                Assert.Equal(ConversionCoordinator.Hash(source), job.InputHash, "Hash the staged bytes");
            }
            finally { Directory.Delete(root, true); }
        }

        private static void CopyCancellation()
        {
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var job = new WorkerTicket { Phase = "offline", ProjectName = "Probe", SourceVersion = "2026",
                    TargetVersion = "2023", Id = Path.GetFileName(root) };
                string source = Path.Combine(root, "source.zw1");
                string copy = Path.Combine(root, "input.zw1");
                File.WriteAllBytes(source, new byte[5 << 20]);
                string expected = ConversionCoordinator.Hash(source);
                var descriptor = "<prj name='Probe'><prodversion>2026.0.3.25794</prodversion></prj>";
                using (var stop = new System.Threading.CancellationTokenSource())
                {
                    bool cancelled = false;
                    try
                    {
                        OfflinePreparation.CopyAndBuild(job, root, source, descriptor, stop.Token,
                            s => { if (File.Exists(copy) && new FileInfo(copy).Length > 0) stop.Cancel(); });
                    }
                    catch (OperationCanceledException) { cancelled = true; }
                    Assert.True(cancelled && job.InputHash == null && new FileInfo(copy).Length < new FileInfo(source).Length,
                        "Stop copying before parsing or issuing a hash");
                }
                string partial = ConversionCoordinator.Hash(copy);
                bool refused = false;
                try { OfflinePreparation.CopyAndBuild(job, root, source, descriptor, System.Threading.CancellationToken.None, null); }
                catch (IOException) { refused = true; }
                Assert.True(refused && partial == ConversionCoordinator.Hash(copy), "Do not overwrite a stale input");
                Assert.True(expected == ConversionCoordinator.Hash(source) && !Directory.Exists(Path.Combine(root, "exchange")),
                    "Source unchanged, EPJ not started");
            }
            finally { Directory.Delete(root, true); }
        }

        private static void Preparation()
        {
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var job = new WorkerTicket { Phase = "offline", ProjectName = "Probe", SourceVersion = "2026",
                    TargetVersion = "2023", Id = Path.GetFileName(root), InputHash = new string('0', 64) };
                var input = Path.Combine(root, "input.zw1");
                File.WriteAllText(input, "changed");
                var cancelled = new System.Threading.CancellationToken(true);
                bool stopped = false;
                try { OfflinePreparation.Build(job, root, cancelled, null); }
                catch (OperationCanceledException) { stopped = true; }
                Assert.True(stopped, "Stop before reading the archive");
                bool hashFailed = false;
                try { OfflinePreparation.Build(job, root, System.Threading.CancellationToken.None, null); }
                catch (IOException ex) { hashFailed = ex.Message.Contains("изменился"); }
                Assert.True(hashFailed, "Reject tampered input before parsing");
                job.Phase = "import";
                job.PayloadHash = job.InputHash;
                bool rejected = false;
                try { OfflinePreparation.Build(job, root, System.Threading.CancellationToken.None, null); }
                catch (InvalidOperationException) { rejected = true; }
                Assert.True(rejected && !Directory.Exists(Path.Combine(root, "exchange")), "No EPJ from import ticket");
            }
            finally { Directory.Delete(root, true); }
        }

        private static void LocalImport()
        {
            var job = new WorkerTicket { Phase = "offline", SourceVersion = "2026", TargetVersion = "2023",
                ProjectName = "Test", InputHash = new string('1', 64) };
            Assert.True(job.ValidLocalImport("2023", true) && !job.ValidLocalImport("2023", false), "Offline requires preparation");
            job.Phase = "export";
            Assert.True(!job.ValidLocalImport("2026", false), "Export cannot be dispatched as import");
            job.Phase = "import";
            Assert.True(!job.ValidLocalImport("2023", false), "No package digest");
            job.PayloadHash = new string('2', 64);
            Assert.True(job.ValidLocalImport("2023", false) && !job.ValidLocalImport("2023", true), "Only packaged EPJ");
            Assert.True(!job.ValidLocalImport("2026", false), "Wrong platform");
            job.Phase = "target";
            job.TransferInput = true;
            Assert.True(!job.ValidLocalImport("2023", false), "Reject direct exchange hashes on prepared archive");
        }

        private static void LocalTransfer()
        {
            var job = new WorkerTicket { Phase = "target", SourceVersion = "2026", TargetVersion = "2023",
                ProjectName = "Test", TransferInput = true };
            Assert.True(job.ValidLocalImport("2023", false), "Prepared archive uses local 2023 command");
            Assert.True(!job.ValidLocalImport("2023", true), "No offline preparation for embedded EPJ");
            Assert.True(!job.ValidLocalImport("2026", false), "Must use target host");
            job.InputHash = new string('1', 64);
            Assert.True(!job.ValidLocalImport("2023", false), "Reject direct input hash");
            job.InputHash = null;
            job.PayloadHash = new string('2', 64);
            Assert.True(!job.ValidLocalImport("2023", false), "Read the hash from the embedded package marker");
            job.PayloadHash = null;
            job.PreparedCopy = true;
            Assert.True(!job.ValidLocalImport("2023", false), "Cannot import a current project as an archive");
            job.PreparedCopy = false;
            job.TargetVersion = "2025";
            Assert.True(job.ValidFor("2025") && !job.ValidLocalImport("2025", false), "Preserve 2025 worker");
            job.TransferInput = false;
            job.TargetVersion = "2023";
            job.SourceVersion = "2.9";
            Assert.True(job.ValidFor("2023") && !job.ValidLocalImport("2023", false), "Ordinary upgrade stays separate");
        }

        private static void TransferDetails()
        {
            string pages = ProjectSnapshot.PageIndex(new[] { "1", "2" });
            string functions = ProjectSnapshot.PageIndex(new[] { "K1", "K1" });
            var source = new TransferSummary { Pages = pages, Functions = functions, Connections = 963 };
            var actual = new TransferSummary { Pages = pages, Functions = functions, Connections = 964 };
            string expected = ProjectSnapshot.Digest(pages, functions, 963);
            Assert.Equal(expected, source.Fingerprint(), "Legacy index");
            Assert.Equal(0, source.Compare(expected, null).Count, "Legacy match");
            Assert.Equal("Соединения — 963 → 964", actual.Compare(expected, source).Single(), "Only connections");
            actual.Pages = ProjectSnapshot.PageIndex(new[] { "2", "3" });
            actual.Functions = ProjectSnapshot.PageIndex(new[] { "K1" });
            Assert.Equal(3, actual.Compare(expected, source).Count, "All changed sections");
            var fallback = actual.Compare(expected, null).Single();
            Assert.Equal(fallback, actual.Compare(expected, actual).Single(), "Forged summary cannot authorize or describe differences");
            Assert.Equal(0, source.Compare(expected, actual).Count, "Extra diagnostics cannot change a match");

            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            var reply = json.Deserialize<WorkerReply>(json.Serialize(new WorkerReply { ExportSummary = source }));
            var ticket = json.Deserialize<WorkerTicket>(json.Serialize(new WorkerTicket { ExportSummary = reply.ExportSummary }));
            Assert.Equal(expected, ticket.ExportSummary.Fingerprint(), "Export reply and import job round trip");
            Assert.True(json.Deserialize<WorkerReply>("{\"Phase\":\"export\"}").ExportSummary == null, "Old exporter");
        }

        private static void TransferFeedthroughs()
        {
            string a = ProjectSnapshot.Digest("2D", "X1", "X2");
            string b = ProjectSnapshot.Digest("3D", "X1", "X2");
            var plain = new TransferSummary { Pages = "P", Functions = "F", Connections = 2,
                ConnectionEnds = ProjectSnapshot.PageIndex(new[] { a, b }) };
            string c2 = plain.Fingerprint();
            string legacy = ProjectSnapshot.Digest("P", "F", 2);
            Assert.Equal("C2:" + legacy + ":" + plain.ConnectionEnds, c2, "No change without feedthroughs");
            string expected = "C3:" + legacy + ":" + plain.ConnectionEnds + ":" +
                ProjectSnapshot.PageIndex(new[] { ProjectSnapshot.Digest(a, "TA1"), ProjectSnapshot.Digest(b, "TA2") });
            Assert.True(plain.Compare(expected, null).Single().Contains("проход"), "Missing feedthrough despite equal ends");
            Assert.True(TransferSummary.FeedthroughKey(a, false, "") == null, "No feedthrough");
            Reject(() => TransferSummary.FeedthroughKey(a, true, null));
            Reject(() => TransferSummary.FeedthroughKey(a, false, "TA1"));
            string first = TransferSummary.FeedthroughKey(a, true, "TA1");
            string second = TransferSummary.FeedthroughKey(b, true, "TA2");
            var source = new TransferSummary { Pages = "P", Functions = "F", Connections = 2,
                ConnectionEnds = plain.ConnectionEnds, Feedthroughs = ProjectSnapshot.PageIndex(new[] { second, first }) };
            Assert.Equal(expected, source.Fingerprint(), "Order independent C3 index");
            Assert.Equal(0, source.Compare(expected, null).Count, "Source and restore agree");
            Assert.True(source.Compare(c2, null).Count > 0 && source.Compare(legacy, null).Count > 0, "No downgrade in verification");
            TransferSummary.CheckTarget(c2, "2023");
            TransferSummary.CheckTarget(legacy, "2023");
            TransferSummary.CheckTarget(expected, "2025");
            TransferSummary.CheckTarget(expected, "2026");
            Reject(() => TransferSummary.CheckTarget(expected, "2023"));
            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            var actual = json.Deserialize<WorkerReply>(json.Serialize(new WorkerReply { ExportSummary = source })).ExportSummary;
            Assert.Equal(expected, actual.Fingerprint(), "Worker roundtrip");
            actual.Feedthroughs = ProjectSnapshot.PageIndex(new[] { TransferSummary.FeedthroughKey(b, true, "TA1"),
                TransferSummary.FeedthroughKey(a, true, "TA2") });
            Assert.True(actual.Compare(expected, actual).Count > 0, "Swapped devices, forged summary");
            actual.Feedthroughs = ProjectSnapshot.PageIndex(new[] { first, first });
            Assert.True(actual.Compare(expected, null).Count > 0, "Duplicate instead of second connection");
            actual.ConnectionEnds = null;
            Reject(() => actual.Fingerprint());
        }

        private static void TransferEnds()
        {
            string a = ProjectSnapshot.Digest("X1", 2, "X2", 2, 10);
            string b = ProjectSnapshot.Digest("X1", 0, "X2", 0, 10);
            var source = new TransferSummary { Pages = "P", Functions = "F", Connections = 3 };
            string legacy = source.Fingerprint();
            source.ConnectionEnds = ProjectSnapshot.PageIndex(new[] { a, b, a });
            string index = source.Fingerprint();
            var actual = new TransferSummary { Pages = "P", Functions = "F", Connections = 3,
                ConnectionEnds = ProjectSnapshot.PageIndex(new[] { a, a, b }) };
            Assert.True(index != legacy, "Extended index must not be accepted by a legacy reader");
            Assert.Equal(0, actual.Compare(index, null).Count, "Order independent without a worker summary");
            Assert.Equal(0, actual.Compare(legacy, null).Count, "Old package still supported");
            foreach (string changed in new[] { b, ProjectSnapshot.Digest("X2", 2, "X1", 2, 10),
                ProjectSnapshot.Digest("X1", 2, "X2", 2, 7) })
            {
                actual.ConnectionEnds = ProjectSnapshot.PageIndex(new[] { a, b, changed });
                Assert.True(actual.Compare(index, source).Single().Contains("вывод"), "Same count, changed connection");
                Assert.True(actual.Compare(index, null).Single().Contains("вывод"), "Prepared or remote transfer");
                Assert.True(actual.Compare(index, actual).Count > 0, "Untrusted summary cannot override package");
            }
            actual.ConnectionEnds = null;
            Assert.True(actual.Compare(index, source).Count > 0, "Missing target detail");
            Assert.True(actual.Compare(index + "x", null).Count > 0, "Corrupted extended index");
            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            Assert.Equal(index, json.Deserialize<TransferSummary>(json.Serialize(source)).Fingerprint(), "Roundtrip");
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
                var extended = new TransferSummary { Pages = "P", Functions = "F", Connections = 2,
                    ConnectionEnds = ProjectSnapshot.PageIndex(new[] { "a", "b" }) };
                string v2 = Path.Combine(folder, "connections.zip");
                TransferPackage.Create(v2, project, epj, "2026", "Trial", extended.Fingerprint());
                string index = TransferPackage.Unpack(v2, target + "4", "2026", "Trial", ConversionCoordinator.Hash(v2));
                Assert.Equal(0, extended.Compare(index, null).Count, "No separate summary in prepared archive");
                string v3 = Path.Combine(folder, "feedthroughs.zip");
                extended.Feedthroughs = ProjectSnapshot.PageIndex(new[] { TransferSummary.FeedthroughKey("a", true, "TA1") });
                TransferPackage.Create(v3, project, epj, "2026", "Trial", extended.Fingerprint());
                string routes = TransferPackage.Unpack(v3, target + "5", "2026", "Trial", ConversionCoordinator.Hash(v3));
                Assert.Equal(0, extended.Compare(routes, null).Count, "Prepared archive with mechanical feedthroughs");
                using (var archive = System.IO.Compression.ZipFile.Open(v3, System.IO.Compression.ZipArchiveMode.Update))
                {
                    archive.GetEntry("project.txt").Delete();
                    using (var writer = new StreamWriter(archive.CreateEntry("project.txt").Open()))
                        writer.WriteLine("2026\nTrial\n" + routes);
                }
                Reject(() => TransferPackage.Unpack(v3, target + "6", "2026", "Trial", ConversionCoordinator.Hash(v3), "2023"));
                Assert.True(!File.Exists(Path.Combine(target + "6", "project.epj")), "Check the index before extracting the EPJ");
                Assert.Equal(index, TransferPackage.Unpack(v2, target + "7", "2026", "Trial", ConversionCoordinator.Hash(v2), "2023"),
                    "No early rejection of an ordinary transfer");
                using (var archive = System.IO.Compression.ZipFile.Open(v3, System.IO.Compression.ZipArchiveMode.Update))
                    archive.CreateEntry("project.txt");
                Reject(() => TransferPackage.Unpack(v3, target + "8", "2026", "Trial", ConversionCoordinator.Hash(v3), "2025"));
                Assert.True(!File.Exists(Path.Combine(target + "8", "project.epj")), "Duplicate descriptor");
                extended.Feedthroughs = null;
                extended.ConnectionEnds = ProjectSnapshot.PageIndex(new[] { "a", "a" });
                Assert.True(extended.Compare(index, null).Count > 0, "Endpoint change in prepared archive");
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

        private static void RoutePointReport()
        {
            var request = new ConversionRequest { SourceVersion = "2026", TargetVersion = "2023", Offline = true };
            var result = new ConversionResult();
            var plain = ConversionReport.Html(request, result);
            Assert.True(!plain.Contains("Привязки точек 3D"), "No false alert");
            var snapshot = new ProjectSnapshot();
            snapshot.UnresolvedRoutePoint("166/1", false, "X<1>", false, 6);
            snapshot.UnresolvedRoutePoint("166/1", false, "X<1>", false, 6);
            snapshot.UnresolvedRoutePoint("166/1", true, "X&2", true, 1);
            snapshot.UnresolvedRoutePoint("166/2", true, "X&2", true, 1);
            result.RoutePointIssues = snapshot.RoutePointIssues;
            Assert.Equal(3, result.RoutePointIssues.Length, "One per directed end, including nested route reads");
            Assert.True(result.RoutePointIssues[0].Contains("X&2"), "Local points first");
            var html = ConversionReport.Html(request, result);
            Assert.True(html.Contains("Привязки точек 3D") && html.Contains("X&lt;1&gt;") && html.Contains("X&amp;2")
                && html.Contains("начало") && html.Contains("конец") && html.Contains("166/2"), "Actionable escaped details");
            request.Offline = false;
            Assert.True(!ConversionReport.Html(request, result).Contains("Привязки точек 3D"), "Only for native validation");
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
