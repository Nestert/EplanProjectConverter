using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace Company.EplanProjectConverter.Core
{
    public sealed class ConversionRequest
    {
        public string HelperFolder { get; set; }
        public bool Offline { get; set; }
        public bool WorkInDestination { get; set; }
        public bool Direct
        {
            get { return !Offline && !CurrentProject && !PrepareTransfer && !TransferInput && SourceVersion == "2026" && TargetVersion == "2023"; }
        }
        public string Descriptor { get; set; }
        public bool CurrentProject { get; set; }
        public string SourcePath { get; set; }
        public bool PrepareTransfer { get; set; }
        public bool TransferInput { get; set; }
        public string SourceVersion { get; set; }
        public string TargetVersion { get; set; }
        public string Destination { get; set; }
    }

    // These IDs identify source records only. Do not retain the page XML or treat them as target IDs.
    public sealed class ViewSourceIssue
    {
        public readonly string PageId, PageLabel, Parent, Part, Connection;

        public ViewSourceIssue(string owner, string label, string parent, string part, string connection)
        {
            PageId = owner;
            PageLabel = string.IsNullOrEmpty(label) ? owner : label + " (" + owner + ")";
            Parent = parent;
            Part = part;
            Connection = connection;
        }

        public static string Label(XElement page)
        {
            var structure = page == null ? null : page.Element("P49");
            var labels = new List<string>();
            if (structure != null)
            {
                var number = (string)structure.Attribute("P11012");
                var sub = (string)structure.Attribute("P11013");
                var location = string.Join(" · ", structure.Attributes()
                    .Where(a => a.Name != "P11012" && a.Name != "P11013" && !string.IsNullOrWhiteSpace(a.Value))
                    .Select(a => a.Value));
                if (!string.IsNullOrWhiteSpace(number)) labels.Add("Лист " + number);
                if (!string.IsNullOrWhiteSpace(sub)) labels.Add("Подлист " + sub);
                if (location.Length > 0) labels.Add(location);
            }
            return string.Join(" · ", labels);
        }
    }

    public sealed class ConversionResult
    {
        public ConversionResult()
        {
            Differences = new List<string>();
        }

        public bool Success { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
        public string ArchivePath { get; set; }
        public string ReportPath { get; set; }
        public ViewSourceIssue[] ViewIssues { get; set; }
        public List<string> Differences { get; set; }
    }

    // Only data, never project handles, cross the process boundary.
    public sealed class WorkerTicket
    {
        public TransferSummary ExportSummary { get; set; }
        public string InputHash { get; set; }
        public string PayloadHash { get; set; }

        // Select the host before Prepare() has filled in the input digest.
        public bool UsesLocalImport(string version)
        {
            return TargetVersion == version && (Phase == "offline" || Phase == "import" ||
                (Phase == "target" && TransferInput && version == "2023"));
        }

        public bool ValidLocalImport(string version, bool prepared)
        {
            if (!UsesLocalImport(version) || !ValidFor(version) || prepared != (Phase == "offline")) return false;
            // Embedded EPJ has its own digest in the archive descriptor.
            return Phase != "target" || (InputHash == null && PayloadHash == null && ExportSummary == null);
        }

        public bool ValidFor(string version)
        {
            if (!ProjectFiles.ValidName(ProjectName)) return false;
            if (Phase == "offline")
                return TargetVersion == version && DirectExchange.IsDigest(InputHash) && PayloadHash == null &&
                    ConversionCoordinator.ValidRoute(SourceVersion, TargetVersion, PrepareTransfer, TransferInput, PreparedCopy, true);
            if (Phase == "target")
                return TargetVersion == version && ConversionCoordinator.ValidRoute(SourceVersion, TargetVersion,
                    PrepareTransfer, TransferInput, PreparedCopy);
            if (PrepareTransfer || TransferInput || PreparedCopy || SourceVersion != "2026" ||
                TargetVersion != "2023" || !DirectExchange.IsDigest(InputHash)) return false;
            return (Phase == "export" && version == SourceVersion && PayloadHash == null) ||
                (Phase == "import" && version == TargetVersion && DirectExchange.IsDigest(PayloadHash));
        }

        public string SourcePages { get; set; }
        public bool PreparedCopy { get; set; }
        public string Id { get; set; }
        public string Phase { get; set; }
        public bool PrepareTransfer { get; set; }
        public bool TransferInput { get; set; }
        public string SourceVersion { get; set; }
        public string TargetVersion { get; set; }
        public string ProjectName { get; set; }
    }

    public sealed class WorkerReply
    {
        public TransferSummary ExportSummary { get; set; }
        public int MissingViewSources { get; set; }
        public string InputHash { get; set; }
        public string PayloadHash { get; set; }
        public string Id { get; set; }
        public string Phase { get; set; }
        public string Version { get; set; }
        public string Error { get; set; }
        public bool UpgradeVerified { get; set; }
        public bool RestoreVerified { get; set; }
        public bool ConnectionEndsVerified { get; set; }
        public string ArchiveHash { get; set; }
        public List<string> Differences { get; set; }
    }

    // Optional diagnostics from a local exporter. The original package fingerprint
    // remains authoritative, including for older exporters and prepared archives.
    public sealed class TransferSummary
    {
        public string Pages { get; set; }
        public string Functions { get; set; }
        public int Connections { get; set; }
        public string ConnectionEnds { get; set; }

        // The third line of project.txt is covered by the package SHA-256.
        // An older importer will reject C2 instead of reporting a count-only match.
        public string Fingerprint()
        {
            string legacy = LegacyFingerprint();
            return ConnectionEnds == null ? legacy : "C2:" + legacy + ":" + ConnectionEnds;
        }

        private string LegacyFingerprint()
        {
            return ProjectSnapshot.Digest(Pages, Functions, Connections);
        }

        public List<string> Compare(string expected, TransferSummary source)
        {
            var differences = new List<string>();
            if (Fingerprint() == expected || LegacyFingerprint() == expected) return differences;
            const string endpoints = "Изменились соединения, их определения или выводы.";
            if (expected != null && expected.StartsWith("C2:" + LegacyFingerprint() + ":", System.StringComparison.Ordinal))
            {
                differences.Add(endpoints);
                return differences;
            }
            if (source == null || source.Fingerprint() != expected)
                differences.Add("Изменились страницы, обозначения функций или число соединений.");
            else
            {
                if (Pages != source.Pages) differences.Add("Изменился список страниц.");
                if (Functions != source.Functions) differences.Add("Изменились обозначения функций или их количество.");
                if (Connections != source.Connections)
                    differences.Add("Соединения — " + source.Connections + " → " + Connections);
                else if (source.ConnectionEnds != null && ConnectionEnds != source.ConnectionEnds)
                    differences.Add(endpoints);
            }
            return differences;
        }
    }
}
