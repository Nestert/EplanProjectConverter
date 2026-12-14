using System.Collections.Generic;

namespace Company.EplanProjectConverter.Core
{
    public sealed class ConversionRequest
    {
        public string HelperFolder { get; set; }
        public bool Offline { get; set; }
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
        public List<string> Differences { get; set; }
    }

    // Only data, never project handles, cross the process boundary.
    public sealed class WorkerTicket
    {
        public string InputHash { get; set; }
        public string PayloadHash { get; set; }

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
        public int MissingViewSources { get; set; }
        public string InputHash { get; set; }
        public string PayloadHash { get; set; }
        public string Id { get; set; }
        public string Phase { get; set; }
        public string Version { get; set; }
        public string Error { get; set; }
        public bool UpgradeVerified { get; set; }
        public bool RestoreVerified { get; set; }
        public string ArchiveHash { get; set; }
        public List<string> Differences { get; set; }
    }
}
