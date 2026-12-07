using System;
using System.Collections.Generic;

namespace WindowsDiagnosticsApp.Models
{
    public sealed record CrashEvent(
        string Id,
        string AppName,
        string AppPath,
        int ProcessId,
        double MemoryUsedMB,
        int ThreadCount,
        string CrashTimestamp,
        string? ExceptionCode = null)
    {
        public bool AutoRestarted { get; init; }
        public int CrashCount { get; init; }

        public override string ToString() => $"{AppName} crashed ({ProcessId}) - Memory: {MemoryUsedMB:F2} MB";
    }

    public sealed record CrashReport(List<CrashEvent> Crashes, string? Error = null)
    {
        public int Count => Crashes?.Count ?? 0;
        public bool HasError => !string.IsNullOrEmpty(Error);
    }
}
