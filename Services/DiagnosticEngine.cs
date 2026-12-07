using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WindowsDiagnosticsApp.Models;
using EventLogEntry = WindowsDiagnosticsApp.Models.EventLogEntry;

namespace WindowsDiagnosticsApp.Services
{
    public sealed record DumpCorrelationMatch(
        string DumpFile,
        string DumpPath,
        string Timestamp,
        string WindowSummary,
        bool HasMatches,
        List<string> MatchedSystemEvents,
        List<string> MatchedBugChecks);

    public sealed record ScanRunOutput(
        List<DiagnosticFinding> PrioritizedCauses,
        int ScanDurationMs,
        List<DumpCorrelationMatch> DumpCorrelations);

    public class DiagnosticEngine : IDisposable
    {
        private readonly MainWindow _mainWindow;
        private readonly List<DiagnosticFinding> _findings = new();
        private bool _disposed;

        private static readonly Dictionary<string, string> KnownBugChecks = new(StringComparer.OrdinalIgnoreCase)
        {
            ["0x0000000a"] = "IRQL_NOT_LESS_OR_EQUAL",
            ["0xa"] = "IRQL_NOT_LESS_OR_EQUAL",
            ["0x0000001e"] = "KMODE_EXCEPTION_NOT_HANDLED",
            ["0x1e"] = "KMODE_EXCEPTION_NOT_HANDLED",
            ["0x0000003b"] = "SYSTEM_SERVICE_EXCEPTION",
            ["0x3b"] = "SYSTEM_SERVICE_EXCEPTION",
            ["0x00000050"] = "PAGE_FAULT_IN_NONPAGED_AREA",
            ["0x50"] = "PAGE_FAULT_IN_NONPAGED_AREA",
            ["0x0000007f"] = "UNEXPECTED_KERNEL_MODE_TRAP",
            ["0x7f"] = "UNEXPECTED_KERNEL_MODE_TRAP",
            ["0x000000d1"] = "DRIVER_IRQL_NOT_LESS_OR_EQUAL",
            ["0xd1"] = "DRIVER_IRQL_NOT_LESS_OR_EQUAL",
            ["0x000000ef"] = "CRITICAL_PROCESS_DIED",
            ["0xef"] = "CRITICAL_PROCESS_DIED",
            ["0x00000116"] = "VIDEO_TDR_FAILURE",
            ["0x116"] = "VIDEO_TDR_FAILURE",
            ["0x00000124"] = "WHEA_UNCORRECTABLE_ERROR",
            ["0x124"] = "WHEA_UNCORRECTABLE_ERROR",
            ["0x000000f7"] = "DRIVER_OVERRAN_STACK_BUFFER",
            ["0xf7"] = "DRIVER_OVERRAN_STACK_BUFFER"
        };

        public DiagnosticEngine(MainWindow mainWindow)
        {
            _mainWindow = mainWindow;
        }

        public async Task<ScanRunOutput> RunAsync()
        {
            _findings.Clear();
            var stopwatch = Stopwatch.StartNew();

            var crashTask = BugCheckCollector.CollectAsync();
            var wheaTask = WheaAndPowerCollector.CollectAsync();
            var eventLogTask = EventLogCollector.CollectAsync();

            await Task.WhenAll(crashTask, wheaTask, eventLogTask);

            var crashResult = crashTask.Result;
            var wheaResult = wheaTask.Result;
            var eventLogResult = eventLogTask.Result;

            using var hardwareHealthCollector = new HardwareHealthCollectorService();
            var hardwareHealthResult = hardwareHealthCollector.CollectAll();

            var (totalBytes, availableBytes) = SystemMemoryHelper.GetMemoryBytes();
            var dumpCorrelations = BuildDumpCorrelations(crashResult, wheaResult, eventLogResult);

            AddCrashFindings(crashResult, eventLogResult, dumpCorrelations);
            AddWheaPowerFindings(wheaResult);
            AddEventLogFindings(eventLogResult);
            AddHardwareFindings(hardwareHealthResult);
            AddMemoryFinding(totalBytes, availableBytes);

            var prioritized = _findings
                .OrderByDescending(f => ScoreFinding(f, crashResult, eventLogResult))
                .ThenBy(f => f.Severity)
                .ToList();

            _mainWindow.Dispatcher.Invoke(_mainWindow.UpdateSystemInformation);

            stopwatch.Stop();
            return new ScanRunOutput(
                PrioritizedCauses: prioritized,
                ScanDurationMs: (int)stopwatch.ElapsedMilliseconds,
                DumpCorrelations: dumpCorrelations);
        }

        private static string? ExtractBugCheckFromMessage(string? message)
        {
            if (string.IsNullOrWhiteSpace(message)) return null;
            var match = Regex.Match(message, @"0x[0-9a-fA-F]{4,8}", RegexOptions.IgnoreCase);
            return match.Success ? match.Value : null;
        }

        private static List<DumpCorrelationMatch> BuildDumpCorrelations(
            BugCheckCollector.CrashReport crashResult,
            HardwareErrorReport wheaResult,
            List<EventLogEntry> eventLogs)
        {
            var correlations = new List<DumpCorrelationMatch>();
            var window = TimeSpan.FromMinutes(15);

            var crashes = (crashResult?.Crashes ?? new List<BugCheckCollector.CrashEntry>())
                .Where(c => c.FileName.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(c => c.Timestamp)
                .ToList();

            var logs = eventLogs ?? new List<EventLogEntry>();
            var wheaEvents = wheaResult?.WheaEvents ?? new List<HardwareEventEntry>();
            var powerEvents = wheaResult?.PowerErrors ?? new List<HardwareEventEntry>();

            foreach (var crash in crashes)
            {
                DateTimeOffset dumpTime = TryParseTimestamp(crash.Timestamp, crash.FilePath);

                var matchedSys = new List<string>();
                var matchedBugs = new List<string>();

                foreach (var log in logs)
                {
                    if (!TryParseLooseDate(log.Timestamp, out var logTime))
                        continue;

                    var delta = logTime - dumpTime;
                    if (delta.Duration() <= window)
                    {
                        var offsetMin = delta.TotalMinutes;
                        var sign = offsetMin >= 0 ? "+" : "";
                        matchedSys.Add($"[{sign}{offsetMin:F1}m] {log.Source} (ID {log.EventId}) · {log.Message}");

                        var msgBugCheck = ExtractBugCheckFromMessage(log.Message);
                        if (!string.IsNullOrWhiteSpace(msgBugCheck))
                        {
                            matchedBugs.Add($"{FormatBugCheck(msgBugCheck)} (Event {log.EventId})");
                        }
                    }
                }

                foreach (var we in wheaEvents)
                {
                    if (!TryParseLooseDate(we.Timestamp, out var wTime))
                        continue;

                    var delta = wTime - dumpTime;
                    if (delta.Duration() <= window)
                    {
                        var sign = delta.TotalMinutes >= 0 ? "+" : "";
                        matchedSys.Add($"[{sign}{delta.TotalMinutes:F1}m] WHEA-Logger (ID {we.EventId}) · {we.Description}");
                    }
                }

                foreach (var pe in powerEvents)
                {
                    if (!TryParseLooseDate(pe.Timestamp, out var pTime))
                        continue;

                    var delta = pTime - dumpTime;
                    if (delta.Duration() <= window)
                    {
                        var sign = delta.TotalMinutes >= 0 ? "+" : "";
                        matchedSys.Add($"[{sign}{delta.TotalMinutes:F1}m] Kernel-Power (ID {pe.EventId}) · {pe.Title}");
                    }
                }

                if (!string.IsNullOrWhiteSpace(crash.BugCheckCode))
                {
                    matchedBugs.Add($"{FormatBugCheck(crash.BugCheckCode)} (Dump header)");
                }

                var distinctSys = matchedSys.Distinct().ToList();
                var distinctBugs = matchedBugs.Distinct().ToList();
                bool hasMatches = distinctSys.Count > 0 || distinctBugs.Count > 0;

                if (distinctSys.Count == 0)
                {
                    distinctSys.Add("No System, Kernel-Power, or WHEA events recorded inside the ±15-minute window.");
                }

                if (distinctBugs.Count == 0)
                {
                    distinctBugs.Add("No BugCheck stop code matched inside the ±15-minute window.");
                }

                correlations.Add(new DumpCorrelationMatch(
                    DumpFile: crash.FileName,
                    DumpPath: crash.FilePath,
                    Timestamp: dumpTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                    WindowSummary: hasMatches
                        ? $"{matchedSys.Count} event(s), {matchedBugs.Count} stop code(s) within ±15m"
                        : "0 events inside ±15m window",
                    HasMatches: hasMatches,
                    MatchedSystemEvents: distinctSys,
                    MatchedBugChecks: distinctBugs));
            }

            return correlations;
        }

        private void AddCrashFindings(
            BugCheckCollector.CrashReport crashResult,
            List<EventLogEntry> eventLogs,
            List<DumpCorrelationMatch> correlations)
        {
            var crashes = crashResult?.Crashes ?? new List<BugCheckCollector.CrashEntry>();
            if (crashes.Count > 0)
            {
                var evidence = new List<string>();
                foreach (var crash in crashes)
                {
                    var match = correlations.FirstOrDefault(m =>
                        string.Equals(m.DumpFile, crash.FileName, StringComparison.OrdinalIgnoreCase));

                    var codeLabel = FormatBugCheck(crash.BugCheckCode);
                    var proximity = match != null ? $" [{match.WindowSummary}]" : string.Empty;
                    evidence.Add($"{crash.FileName} ({codeLabel}) — {crash.Title}{proximity}");
                }

                bool hasStrongCorroboration = correlations.Any(m => m.HasMatches) ||
                    (eventLogs?.Any(e => e.Level is "Critical" or "Error") ?? false);

                var severity = crashes.Count >= 3 || crashes.Any(c =>
                    string.Equals(c.Severity, "Critical", StringComparison.OrdinalIgnoreCase))
                    ? SeverityLevel.High
                    : SeverityLevel.Medium;

                var remediations = new List<RemediationSuggestion>
                {
                    new(1, "Inspect the ±15m Correlation tab around each dump timestamp to isolate BugCheck or Kernel-Power triggers.", "low"),
                    new(2, "Update or clean-reinstall GPU, chipset, storage, and anti-cheat/overlay drivers.", "medium"),
                    new(3, "Run 'sfc /scannow' in an elevated terminal and verify CPU/RAM stability under load.", "medium")
                };

                _findings.Add(new DiagnosticFinding(
                    Id: "minidumps-detected",
                    Title: $"{crashes.Count} Crash Dump / Report Artifact(s) Detected",
                    Severity: severity,
                    Category: "stability",
                    Description: $"Detected {crashes.Count} crash dump or Windows Error Reporting entry(ies). Compare dump timestamps against Kernel-Power and WHEA records within ±15 minutes to separate driver faults from hardware resets.")
                {
                    ConfidenceLevel = hasStrongCorroboration ? ConfidenceLevelExtension.High : ConfidenceLevelExtension.Medium,
                    Evidence = evidence,
                    Remediation = remediations,
                    Source = "BugCheckCollector, EventLogCollector"
                });
            }

            if (!string.IsNullOrEmpty(crashResult?.Error))
            {
                _findings.Add(new DiagnosticFinding(
                    Id: $"crash-error-{Guid.NewGuid():N}",
                    Title: "Crash Collection Error",
                    Severity: SeverityLevel.High,
                    Category: "stability",
                    Description: crashResult.Error)
                {
                    ConfidenceLevel = ConfidenceLevelExtension.Low,
                    Source = "BugCheckCollector"
                });
            }
        }

        private void AddWheaPowerFindings(HardwareErrorReport wheaResult)
        {
            if (wheaResult == null) return;

            if (wheaResult.WheaEvents != null && wheaResult.WheaEvents.Count > 0)
            {
                var flagged = wheaResult.WheaEvents
                    .Where(e => !e.Severity.HasValue || e.Severity.Value <= SeverityLevel.Medium)
                    .ToList();

                if (flagged.Count > 0)
                {
                    _findings.Add(new DiagnosticFinding(
                        Id: "whea-hardware-events",
                        Title: $"{flagged.Count} WHEA Hardware Logger Event(s)",
                        Severity: flagged.Any(e => e.Severity == SeverityLevel.Critical)
                            ? SeverityLevel.Critical
                            : SeverityLevel.High,
                        Category: "stability",
                        Description: "Windows Hardware Error Architecture (WHEA) events were recorded, indicating CPU core, cache, memory controller, or PCIe bus errors.")
                    {
                        ConfidenceLevel = ConfidenceLevelExtension.High,
                        Evidence = flagged.Take(8).Select(e => $"[WHEA {e.EventId}] {e.Description}").ToList(),
                        Remediation = new List<RemediationSuggestion>
                        {
                            new(1, "Review BIOS/UEFI CPU boost/voltage settings and RAM XMP/EXPO stability.", "medium"),
                            new(2, "Verify NVMe SSD and GPU PCIe slot seating and monitor temperatures under load.", "medium")
                        },
                        Source = "WheaAndPowerCollector"
                    });
                }
            }

            if (wheaResult.PowerErrors != null && wheaResult.PowerErrors.Count > 0)
            {
                _findings.Add(new DiagnosticFinding(
                    Id: "kernel-power-events",
                    Title: $"{wheaResult.PowerErrors.Count} Kernel-Power Unexpected Shutdown Event(s)",
                    Severity: SeverityLevel.High,
                    Category: "stability",
                    Description: "System rebooted without cleanly shutting down first (Kernel-Power 41 / power transition fault).")
                {
                    ConfidenceLevel = ConfidenceLevelExtension.Medium,
                    Evidence = wheaResult.PowerErrors.Take(8).Select(e => $"[Power {e.EventId}] {e.Title}: {e.Description}").ToList(),
                    Remediation = new List<RemediationSuggestion>
                    {
                        new(1, "Check whether a minidump was written at the exact same timestamp (hard power cut vs. BSOD).", "low"),
                        new(2, "Check PSU cables, GPU 12V power rails, and CPU/RAM stability.", "medium")
                    },
                    Source = "WheaAndPowerCollector"
                });
            }

            if (wheaResult.BiosInfo != null)
            {
                _findings.Add(new DiagnosticFinding(
                    Id: "bios-uefi-info",
                    Title: $"Platform Firmware: {wheaResult.BiosInfo.Manufacturer} ({wheaResult.BiosInfo.Version})",
                    Severity: SeverityLevel.Informational,
                    Category: "platform",
                    Description: "Active motherboard BIOS/UEFI firmware baseline recorded during scan.")
                {
                    ConfidenceLevel = ConfidenceLevelExtension.High,
                    Evidence = new List<string>
                    {
                        $"Vendor: {wheaResult.BiosInfo.Manufacturer}",
                        $"BIOS Version: {wheaResult.BiosInfo.Version}"
                    },
                    Source = "WheaAndPowerCollector"
                });
            }
        }

        private void AddEventLogFindings(List<EventLogEntry> eventLogs)
        {
            if (eventLogs == null || eventLogs.Count == 0) return;

            var criticalOrError = eventLogs
                .Where(e => string.Equals(e.Level, "Critical", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(e.Level, "Error", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (criticalOrError.Count > 0)
            {
                bool anyCritical = criticalOrError.Any(e =>
                    string.Equals(e.Level, "Critical", StringComparison.OrdinalIgnoreCase));

                _findings.Add(new DiagnosticFinding(
                    Id: "system-error-events",
                    Title: $"{criticalOrError.Count} Recent Critical/Error Windows Event(s)",
                    Severity: anyCritical ? SeverityLevel.High : SeverityLevel.Medium,
                    Category: "stability",
                    Description: $"Collected {criticalOrError.Count} recent Critical/Error entries across System and Application event logs.")
                {
                    ConfidenceLevel = ConfidenceLevelExtension.High,
                    Evidence = criticalOrError.Take(8).Select(e => $"[{e.Level} {e.EventId}] {e.Source}: {e.Message}").ToList(),
                    Remediation = new List<RemediationSuggestion>
                    {
                        new(1, "Open Dumps & Events to inspect recurring faulting services or driver providers.", "low")
                    },
                    Source = "EventLogCollector"
                });
            }
        }

        private void AddHardwareFindings(Dictionary<string, CheckResult> hardwareChecks)
        {
            if (hardwareChecks == null) return;

            foreach (var kvp in hardwareChecks.Where(kvp =>
                !string.Equals(kvp.Value.Status, "ok", StringComparison.OrdinalIgnoreCase)))
            {
                var component = kvp.Key;
                var result = kvp.Value;
                var isError = string.Equals(result.Status, "error", StringComparison.OrdinalIgnoreCase);

                _findings.Add(new DiagnosticFinding(
                    Id: $"hardware-{component}-{Guid.NewGuid():N}",
                    Title: $"{component.ToUpperInvariant()}: {result.DeviceName}",
                    Severity: isError ? SeverityLevel.High : SeverityLevel.Medium,
                    Category: component.ToLowerInvariant().Contains("disk") ? "disk" :
                              component.ToLowerInvariant().Contains("mem") ? "memory" : "hardware",
                    Description: result.RawOutput)
                {
                    ConfidenceLevel = ConfidenceLevelExtension.Medium,
                    Evidence = new List<string> { result.RawOutput },
                    Source = "HardwareHealthCollectorService"
                });
            }
        }

        private void AddMemoryFinding(long totalBytes, long availableBytes)
        {
            if (totalBytes <= 0 || availableBytes < 0) return;

            const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
            long usedBytes = Math.Max(0, totalBytes - availableBytes);
            double usedPct = (double)usedBytes / totalBytes * 100.0;
            double freePct = (double)availableBytes / totalBytes * 100.0;

            if (usedPct >= 75.0 || freePct < 20.0)
            {
                _findings.Add(new DiagnosticFinding(
                    Id: "memory-pressure-snapshot",
                    Title: $"High RAM Utilization ({usedPct:F0}% In Use)",
                    Severity: usedPct >= 90.0 ? SeverityLevel.High : SeverityLevel.Medium,
                    Category: "memory",
                    Description: $"{usedBytes / bytesPerGb:F1} GB of {totalBytes / bytesPerGb:F1} GB allocated ({availableBytes / bytesPerGb:F1} GB free). High background memory pressure increases pagefile I/O and frame-time spikes.")
                {
                    ConfidenceLevel = ConfidenceLevelExtension.High,
                    Evidence = new List<string>
                    {
                        $"Total Physical RAM: {totalBytes / bytesPerGb:F1} GB",
                        $"Available RAM: {availableBytes / bytesPerGb:F1} GB ({freePct:F1}% free)",
                        $"Allocated RAM: {usedBytes / bytesPerGb:F1} GB ({usedPct:F1}%)"
                    },
                    Remediation = new List<RemediationSuggestion>
                    {
                        new(1, "Switch to Tune → RAM Booster and run Release RAM before launching a game.", "low")
                    },
                    Source = "SystemMemoryHelper"
                });
            }
        }

        private static int ScoreFinding(
            DiagnosticFinding finding,
            BugCheckCollector.CrashReport crashResult,
            List<EventLogEntry> eventLogs)
        {
            int score = finding.Severity switch
            {
                SeverityLevel.Critical => 50,
                SeverityLevel.High => 35,
                SeverityLevel.Medium => 20,
                SeverityLevel.Low => 10,
                _ => 0
            };

            score += (finding.ConfidenceLevel ?? string.Empty).ToLowerInvariant() switch
            {
                "high" => 20,
                "medium" => 10,
                _ => 0
            };

            var hay = $"{finding.Title} {finding.Description} {string.Join(" ", finding.Evidence)}".ToLowerInvariant();
            if (hay.Contains("dump") || hay.Contains("bugcheck") || hay.Contains("whea") || hay.Contains("kernel-power"))
            {
                score += 20;
            }

            if ((eventLogs?.Count ?? 0) > 0 && finding.Evidence.Count > 1)
            {
                score += 5;
            }

            return score;
        }

        private static string FormatBugCheck(string? code)
        {
            if (string.IsNullOrWhiteSpace(code)) return "Unknown";
            var trimmed = code.Trim();
            if (KnownBugChecks.TryGetValue(trimmed, out var name))
            {
                return $"{trimmed} ({name})";
            }
            return trimmed;
        }

        private static DateTimeOffset TryParseTimestamp(string? raw, string? filePath)
        {
            if (TryParseLooseDate(raw, out var dt))
                return dt;

            if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
            {
                try
                {
                    return new DateTimeOffset(File.GetLastWriteTimeUtc(filePath), TimeSpan.Zero);
                }
                catch
                {
                }
            }

            return DateTimeOffset.UtcNow;
        }

        private static bool TryParseLooseDate(string? raw, out DateTimeOffset result)
        {
            result = default;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            return DateTimeOffset.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out result);
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                GC.SuppressFinalize(this);
            }
        }
    }
}
