using System;

namespace WindowsDiagnosticsApp.Models
{
    public sealed class FpsVitalsData
    {
        public int CpuLoadPct { get; set; }
        public double CpuDetailPct { get; set; }
        public string GpuSummary { get; set; } = "N/A";
        public string GpuName { get; set; } = "Detecting GPU…";
        public string GpuDetail { get; set; } = string.Empty;
        public int MemUsedPct { get; set; }
        public int AvailableMemMB { get; set; }
        public int TotalMemMB { get; set; }
        public string PowerPlan { get; set; } = "Unknown";
        public bool GameModeEnabled { get; set; }
        public ProcessInfo[] TopProcesses { get; set; } = Array.Empty<ProcessInfo>();
        public string LastUpdated { get; set; } = "—";
        public string Error { get; set; } = string.Empty;

        public string MemoryInfo => TotalMemMB > 0
            ? $"{(TotalMemMB - AvailableMemMB) / 1024.0:F1} / {TotalMemMB / 1024.0:F1} GB ({MemUsedPct}%)"
            : "N/A";

        public string GameModeText => GameModeEnabled ? "Enabled" : "Disabled";

        public double CpuLoadFraction => Math.Clamp(CpuLoadPct / 100.0, 0, 1);

        public double MemUsedFraction => Math.Clamp(MemUsedPct / 100.0, 0, 1);

        public bool HasError => !string.IsNullOrWhiteSpace(Error);

        /// <summary>True when live load/temperature came from nvidia-smi rather than static WMI data.</summary>
        public bool HasLiveGpuTelemetry => GpuDetail.Contains("load", StringComparison.OrdinalIgnoreCase);
    }

    public sealed record ProcessInfo
    {
        public string Name { get; init; } = string.Empty;
        public int Id { get; init; }
        public int MemoryMB { get; init; }
        public bool IsProtected { get; init; }

        /// <summary>Working set relative to the largest process in the list (0..1), used for inline bars.</summary>
        public double RelativeLoad { get; init; }

        public string DisplayMemory => $"{MemoryMB:N0} MB";
        public string DisplayPid => $"PID {Id}";
        public string TagText => IsProtected ? "Protected" : "Trimmable";
        public string TagKey => IsProtected ? "info" : "success";

        public override string ToString() => $"{Name} ({Id}) - {MemoryMB:N0} MB";
    }
}
