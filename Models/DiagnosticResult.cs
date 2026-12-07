using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace WindowsDiagnosticsApp.Models
{
    public class DiagnosticResult
    {
        [Required]
        public string SessionId { get; set; } = Guid.NewGuid().ToString("N");

        public List<DiagnosticFinding> Causes { get; set; } = new();

        [JsonIgnore]
        private DiagnosticFinding? _selectedCause;

        public DiagnosticFinding? SelectedCause
        {
            get => _selectedCause ?? (Causes.Count > 0 ? Causes[0] : null);
            set => _selectedCause = value;
        }

        public string WindowsVersion { get; set; } = "Unknown";

        public SystemInfo MemoryInfo { get; set; } = new();

        public string DiskInfo { get; set; } = string.Empty;

        [JsonIgnore]
        public string PrivacyNote =>
            "Local-only telemetry & crash analysis via native Windows APIs.";

        [JsonIgnore]
        public string Disclaimer =>
            "Diagnostic findings are provided as troubleshooting guidance without warranty.";

        [JsonIgnore]
        public string Limitations =>
            "• Minidump header inspection without full symbol server unwinding\n" +
            "• Event log visibility depends on current Windows user privileges\n" +
            "• Thermal/GPU sensors depend on exposed driver interfaces";

        [JsonIgnore]
        public string SessionSummary =>
            $"Session {SessionId[..8]} · {Causes.Count} finding(s)";

        public bool IsComplete { get; set; }

        public static DiagnosticResult Empty() => new()
        {
            SessionId = Guid.NewGuid().ToString("N"),
            Causes = new(),
            MemoryInfo = new() { Total = "0 MB", Available = "0 MB" }
        };
    }

    public class SystemInfo
    {
        public string Total { get; set; } = "0 MB";
        public string Available { get; set; } = "0 MB";

        public override string ToString() => $"{Total} (Available: {Available})";
    }
}
