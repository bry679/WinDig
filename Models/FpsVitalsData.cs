using System;

namespace WindowsDiagnosticsApp.Models
{
    public sealed class FpsVitalsData
    {
        public int CpuLoadPct { get; set; }
        public double CpuDetailPct { get; set; }
        public string GpuSummary { get; set; } = "N/A";
        public int MemUsedPct { get; set; }
        public int AvailableMemMB { get; set; }
        public int TotalMemMB { get; set; }
        public string PowerPlan { get; set; } = "Unknown";
        public bool GameModeEnabled { get; set; }
        public ProcessInfo[] TopProcesses { get; set; } = Array.Empty<ProcessInfo>();
        public string LastUpdated { get; set; } = DateTimeOffset.UtcNow.ToString("o");
        public string Error { get; set; } = string.Empty;

        public string MemoryInfo => TotalMemMB > 0
            ? $"{(TotalMemMB - AvailableMemMB) / 1024.0:F1} / {TotalMemMB / 1024.0:F1} GB ({MemUsedPct}%)"
            : "N/A";

        public string GameModeText => GameModeEnabled ? "ENABLED" : "DISABLED";
    }

    public sealed record ProcessInfo
    {
        public string Name { get; init; } = string.Empty;
        public int Id { get; init; }
        public int MemoryMB { get; init; }
        public bool IsProtected { get; init; }

        public string DisplayMemory => $"{MemoryMB:N0} MB";
        public string DisplayPid => $"PID {Id}";
        public string TagText => IsProtected ? "PROTECTED" : "ELIGIBLE";

        public override string ToString() => $"{Name} ({Id}) - {MemoryMB:N0} MB";
    }
}
