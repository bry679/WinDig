using System;
using System.IO;

namespace WindowsDiagnosticsApp.Models
{
    public sealed class MinidumpResult
    {
        public string Path { get; set; } = string.Empty;
        public string Timestamp { get; set; } = string.Empty;
        public int SizeMB { get; set; }
        public long SizeBytes { get; set; }
        public MinidumpType? Type { get; set; } = MinidumpType.MiniDump;
        public bool FullDumpAvailable { get; set; }
        public bool MemoryDumpAvailable { get; set; }

        public string FileName => string.IsNullOrWhiteSpace(Path) ? "Unknown" : System.IO.Path.GetFileName(Path);

        public string DisplaySize
        {
            get
            {
                if (SizeBytes >= 1024L * 1024L)
                    return $"{SizeBytes / (1024.0 * 1024.0):F2} MB";
                if (SizeBytes > 0)
                    return $"{SizeBytes / 1024.0:F0} KB";
                return $"{SizeMB} MB";
            }
        }

        public string DisplayTimestamp
        {
            get
            {
                if (DateTimeOffset.TryParse(Timestamp, out var dto))
                    return dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                return Timestamp;
            }
        }

        public override string ToString() => $"{FileName} ({DisplaySize}) · {DisplayTimestamp}";
    }

    public enum MinidumpType
    {
        None = 0,
        MiniDump = 1,
        FullDump = 2,
        MemoryDump = 3
    }
}
