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
        private static readonly TimeSpan CorrelationWindow = TimeSpan.FromMinutes(15);
        private static readonly Regex HexCode = new(@"0x[0-9a-fA-F]{1,8}\b", RegexOptions.Compiled);

        private readonly List<DiagnosticFinding> _findings = new();
        private bool _disposed;

        public async Task<ScanRunOutput> RunAsync()
        {
            _findings.Clear();
            var stopwatch = Stopwatch.StartNew();

            var crashTask = BugCheckCollector.CollectAsync();
            var wheaTask = WheaAndPowerCollector.CollectAsync();
            var eventLogTask = EventLogCollector.CollectAsync();
            var hardwareTask = Task.Run(() =>
            {
                using var collector = new HardwareHealthCollectorService();
                return collector.CollectAll();
            });

            await Task.WhenAll(crashTask, wheaTask, eventLogTask, hardwareTask);

            var crashResult = crashTask.Result;
            var wheaResult = wheaTask.Result;
            // Collector notices ("access denied" placeholders) are not real system events.
            var eventLogResult = eventLogTask.Result
                .Where(e => !string.Equals(e.Category, EventLogCollector.CollectorNoticeCategory, StringComparison.Ordinal))
                .ToList();
            var hardwareHealthResult = hardwareTask.Result;

            var (totalBytes, availableBytes) = SystemMemoryHelper.GetMemoryBytes();
            var dumpCorrelations = BuildDumpCorrelations(crashResult, wheaResult, eventLogResult);

            AddCrashFindings(crashResult, eventLogResult, dumpCorrelations);
            AddWheaPowerFindings(wheaResult);
            AddEventLogFindings(eventLogResult);
            AddHardwareFindings(hardwareHealthResult);
            AddMemoryFinding(totalBytes, availableBytes);

            var prioritized = _findings
                .OrderByDescending(ScoreFinding)
                .ThenBy(f => f.Severity)
                .ToList();

            stopwatch.Stop();
            return new ScanRunOutput(
                PrioritizedCauses: prioritized,
                ScanDurationMs: (int)stopwatch.ElapsedMilliseconds,
                DumpCorrelations: dumpCorrelations);
        }

        /// <summary>
        /// Only BugCheck / WER-SystemErrorReporting events carry a stop code in their text. Scanning every
        /// message for hex numbers misreported HRESULTs (0x80070005 …) as blue screens.
        /// </summary>
        private static string? ExtractBugCheckFromEvent(EventLogEntry log)
        {
            bool isBugCheckSource =
                log.Source.Contains("BugCheck", StringComparison.OrdinalIgnoreCase) ||
                log.Source.Contains("WER-SystemErrorReporting", StringComparison.OrdinalIgnoreCase);

            if (!isBugCheckSource || string.IsNullOrWhiteSpace(log.Message)) return null;

            var match = HexCode.Match(log.Message);
            return match.Success ? match.Value : null;
        }

        private static List<DumpCorrelationMatch> BuildDumpCorrelations(
            BugCheckCollector.CrashReport crashResult,
            HardwareErrorReport wheaResult,
            List<EventLogEntry> eventLogs)
        {
            var correlations = new List<DumpCorrelationMatch>();

            var dumps = (crashResult?.Crashes ?? new List<BugCheckCollector.CrashEntry>())
                .Where(c => c.Kind == BugCheckCollector.KindSystemDump)
                .OrderByDescending(c => c.Timestamp, StringComparer.Ordinal)
                .ToList();

            var logs = eventLogs ?? new List<EventLogEntry>();
            var wheaEvents = wheaResult?.WheaEvents ?? new List<HardwareEventEntry>();
            var powerEvents = wheaResult?.PowerErrors ?? new List<HardwareEventEntry>();

            foreach (var crash in dumps)
            {
                DateTimeOffset dumpTime = TryParseTimestamp(crash.Timestamp, crash.FilePath);

                var matchedSys = new List<(double Offset, string Text)>();
                var matchedBugs = new List<string>();

                foreach (var log in logs)
                {
                    if (!TryParseLooseDate(log.Timestamp, out var logTime)) continue;

                    var delta = logTime - dumpTime;
                    if (delta.Duration() > CorrelationWindow) continue;

                    matchedSys.Add((delta.TotalMinutes, $"{FormatOffset(delta)}  {log.Source} (ID {log.EventId}) · {log.Message}"));

                    var msgBugCheck = ExtractBugCheckFromEvent(log);
                    if (!string.IsNullOrWhiteSpace(msgBugCheck))
                    {
                        matchedBugs.Add($"{FormatBugCheck(msgBugCheck)} · {log.Source} event {log.EventId}");
                    }
                }

                foreach (var we in wheaEvents)
                {
                    if (!TryParseLooseDate(we.Timestamp, out var wTime)) continue;

                    var delta = wTime - dumpTime;
                    if (delta.Duration() <= CorrelationWindow)
                    {
                        matchedSys.Add((delta.TotalMinutes, $"{FormatOffset(delta)}  WHEA-Logger (ID {we.EventId}) · {we.Description}"));
                    }
                }

                foreach (var pe in powerEvents)
                {
                    if (!TryParseLooseDate(pe.Timestamp, out var pTime)) continue;

                    var delta = pTime - dumpTime;
                    if (delta.Duration() <= CorrelationWindow)
                    {
                        matchedSys.Add((delta.TotalMinutes, $"{FormatOffset(delta)}  Kernel-Power · {pe.Title}"));
                        if (pe.EventId == 41 && IsNonZeroCode(pe.BugCheckCode))
                        {
                            matchedBugs.Add($"{FormatBugCheck(pe.BugCheckCode)} · Kernel-Power 41");
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(crash.BugCheckCode))
                {
                    matchedBugs.Insert(0, $"{FormatBugCheck(crash.BugCheckCode)} · dump header");
                }

                var distinctSys = matchedSys
                    .OrderBy(m => m.Offset)
                    .Select(m => m.Text)
                    .Distinct()
                    .ToList();
                var distinctBugs = matchedBugs.Distinct().ToList();
                bool hasMatches = distinctSys.Count > 0 || distinctBugs.Count > 0;

                var summary = hasMatches
                    ? $"{distinctSys.Count} event(s) · {distinctBugs.Count} stop code(s) within ±15 min"
                    : "No events within ±15 min";

                if (distinctSys.Count == 0)
                    distinctSys.Add("No System, Kernel-Power or WHEA events recorded within ±15 minutes.");

                if (distinctBugs.Count == 0)
                    distinctBugs.Add("No stop code found in the dump header or nearby events.");

                correlations.Add(new DumpCorrelationMatch(
                    DumpFile: crash.FileName,
                    DumpPath: crash.FilePath,
                    Timestamp: dumpTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    WindowSummary: summary,
                    HasMatches: hasMatches,
                    MatchedSystemEvents: distinctSys,
                    MatchedBugChecks: distinctBugs));
            }

            return correlations;
        }

        private static string FormatOffset(TimeSpan delta)
        {
            var minutes = delta.TotalMinutes;
            return string.Format(CultureInfo.InvariantCulture, "{0}{1:F1}m", minutes >= 0 ? "+" : "−", Math.Abs(minutes));
        }

        private void AddCrashFindings(
            BugCheckCollector.CrashReport crashResult,
            List<EventLogEntry> eventLogs,
            List<DumpCorrelationMatch> correlations)
        {
            var all = crashResult?.Crashes ?? new List<BugCheckCollector.CrashEntry>();
            var dumps = all.Where(c => c.Kind == BugCheckCollector.KindSystemDump).ToList();
            var appReports = all.Where(c => c.Kind == BugCheckCollector.KindAppCrash).ToList();
            var kernelEvents = all.Where(c => c.Kind == BugCheckCollector.KindKernelEvent).ToList();

            if (dumps.Count > 0)
            {
                var evidence = new List<string>();
                foreach (var crash in dumps)
                {
                    var match = correlations.FirstOrDefault(m =>
                        string.Equals(m.DumpPath, crash.FilePath, StringComparison.OrdinalIgnoreCase));

                    var codeLabel = FormatBugCheck(crash.BugCheckCode);
                    var when = TryParseLooseDate(crash.Timestamp, out var ts)
                        ? ts.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                        : "unknown time";
                    var proximity = match != null ? $" — {match.WindowSummary}" : string.Empty;
                    evidence.Add($"{crash.FileName} · {when} · {codeLabel}{proximity}");
                }

                var stopCodes = dumps
                    .Where(d => !string.IsNullOrWhiteSpace(d.BugCheckCode))
                    .GroupBy(d => FormatBugCheck(d.BugCheckCode))
                    .OrderByDescending(g => g.Count())
                    .Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key)
                    .ToList();

                bool hasStrongCorroboration = correlations.Any(m => m.HasMatches) ||
                    eventLogs.Any(e => e.Level is "Critical" or "Error");

                var remediations = new List<RemediationSuggestion>
                {
                    new(1, "Open the ±15m Correlation view to see what happened around each crash.", "low"),
                    new(2, "Update or clean-reinstall GPU, chipset, storage and anti-cheat/overlay drivers.", "medium"),
                    new(3, "Run 'sfc /scannow' and 'DISM /Online /Cleanup-Image /RestoreHealth' in an elevated terminal.", "medium"),
                    new(4, "Stress-test CPU and RAM at stock settings (disable XMP/EXPO and overclocks while testing).", "high")
                };

                var description = $"Windows wrote {dumps.Count} system crash dump(s), which means the system blue-screened. ";
                description += stopCodes.Count > 0
                    ? $"Stop code(s): {string.Join(", ", stopCodes)}."
                    : "No stop code could be read from the dump headers (reading them may require administrator rights).";

                _findings.Add(new DiagnosticFinding(
                    Id: "minidumps-detected",
                    Title: dumps.Count == 1 ? "System crash (blue screen) detected" : $"{dumps.Count} system crashes (blue screens) detected",
                    Severity: dumps.Count >= 3 ? SeverityLevel.Critical : SeverityLevel.High,
                    Category: "stability",
                    Description: description)
                {
                    ConfidenceLevel = hasStrongCorroboration ? ConfidenceLevelExtension.High : ConfidenceLevelExtension.Medium,
                    Evidence = evidence,
                    Remediation = remediations,
                    Source = "BugCheckCollector, MinidumpAnalyzerService"
                });
            }

            if (appReports.Count > 0)
            {
                var byApp = appReports
                    .GroupBy(r => r.AppName ?? r.Title, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(g => g.Count())
                    .ToList();

                var top = byApp.First();

                _findings.Add(new DiagnosticFinding(
                    Id: "wer-app-crashes",
                    Title: $"{appReports.Count} recent application crash report(s)",
                    Severity: top.Count() >= 3 ? SeverityLevel.Medium : SeverityLevel.Low,
                    Category: "applications",
                    Description: byApp.Count == 1
                        ? $"Windows Error Reporting recorded crashes for {top.Key}."
                        : $"Windows Error Reporting recorded crashes across {byApp.Count} programs. Most frequent: {top.Key} ({top.Count()}).")
                {
                    ConfidenceLevel = ConfidenceLevelExtension.High,
                    Evidence = byApp
                        .Take(10)
                        .Select(g => $"{g.Key} — {g.Count()} report(s), latest {FormatLocal(g.Max(r => r.Timestamp))}")
                        .ToList(),
                    Remediation = new List<RemediationSuggestion>
                    {
                        new(1, $"Update or reinstall {top.Key}, and verify game files if it is a game.", "low"),
                        new(2, "Disable overlays (Discord, GeForce Experience, MSI Afterburner) for the crashing program.", "low"),
                        new(3, "Check Reliability Monitor (perfmon /rel) for the faulting module name.", "low")
                    },
                    Source = "BugCheckCollector (WER)"
                });
            }

            if (kernelEvents.Count > 0)
            {
                var byCode = kernelEvents
                    .GroupBy(r => r.AppName ?? r.Title, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(g => g.Count())
                    .ToList();

                static bool IsGraphics(string? label) =>
                    !string.IsNullOrEmpty(label) &&
                    (label.Contains("GPU", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("Graphics", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("VIDEO_", StringComparison.OrdinalIgnoreCase));

                int gpuEvents = kernelEvents.Count(r => IsGraphics(r.AppName));

                var remediation = new List<RemediationSuggestion>();
                if (gpuEvents > 0)
                {
                    remediation.Add(new(1, "Clean-install the latest GPU driver (use DDU in Safe Mode if timeouts persist).", "medium"));
                    remediation.Add(new(2, "Remove GPU overclocks/undervolts and check GPU temperatures under load.", "medium"));
                    remediation.Add(new(3, "On laptops, plug in the charger and use the dedicated GPU mode in the vendor's control app.", "low"));
                }
                else
                {
                    remediation.Add(new(1, "Update chipset, USB and GPU drivers from the PC or motherboard vendor.", "medium"));
                }

                _findings.Add(new DiagnosticFinding(
                    Id: "wer-live-kernel-events",
                    Title: $"{kernelEvents.Count} live kernel event(s) recorded",
                    Severity: gpuEvents >= 3 ? SeverityLevel.High : SeverityLevel.Medium,
                    Category: gpuEvents > 0 ? "graphics" : "drivers",
                    Description: gpuEvents > 0
                        ? $"Windows recovered from {gpuEvents} GPU/graphics driver hang(s) without a blue screen. These often show up as black screens, freezes or game crashes. Most frequent: {byCode[0].Key}."
                        : $"Windows logged driver hangs that it recovered from without a blue screen. Most frequent: {byCode[0].Key}.")
                {
                    ConfidenceLevel = ConfidenceLevelExtension.High,
                    Evidence = byCode
                        .Select(g => $"{g.Key} — {g.Count()} event(s), latest {FormatLocal(g.Max(r => r.Timestamp))}")
                        .ToList(),
                    Remediation = remediation,
                    Source = "BugCheckCollector (WER live kernel reports)"
                });
            }

            if (!string.IsNullOrEmpty(crashResult?.Error))
            {
                _findings.Add(new DiagnosticFinding(
                    Id: "crash-collection-error",
                    Title: "Crash collection error",
                    Severity: SeverityLevel.Low,
                    Category: "collector",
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

            if (wheaResult.WheaEvents is { Count: > 0 })
            {
                var flagged = wheaResult.WheaEvents
                    .Where(e => !e.Severity.HasValue || e.Severity.Value <= SeverityLevel.Medium)
                    .ToList();

                // Error/Critical level = uncorrectable (fatal) machine-check; Warning level = corrected by hardware.
                var fatal = flagged.Where(e => e.Severity is SeverityLevel.Critical or SeverityLevel.High).ToList();
                var corrected = flagged.Except(fatal).ToList();
                string countText(int n) => n >= WheaAndPowerCollector.MaxEventsPerQuery ? $"{n}+" : n.ToString(CultureInfo.InvariantCulture);
                bool pcie = flagged.Any(e => e.Description.Contains("PCI Express", StringComparison.OrdinalIgnoreCase));

                if (fatal.Count > 0)
                {
                    _findings.Add(new DiagnosticFinding(
                        Id: "whea-hardware-events",
                        Title: $"{countText(fatal.Count)} uncorrectable hardware error(s) (WHEA)",
                        Severity: fatal.Any(e => e.Severity == SeverityLevel.Critical) || fatal.Count >= 2
                            ? SeverityLevel.Critical
                            : SeverityLevel.High,
                        Category: "hardware",
                        Description: "The hardware reported errors it could not correct (WHEA). These point to CPU core, cache, memory controller or PCIe failures, often caused by unstable overclocks or undervolts, overheating, or failing hardware.")
                    {
                        ConfidenceLevel = ConfidenceLevelExtension.High,
                        Evidence = fatal.Take(8).Select(e => $"WHEA {e.EventId} · {FormatLocal(e.Timestamp)} · {e.Description}").ToList(),
                        Remediation = new List<RemediationSuggestion>
                        {
                            new(1, "Reset BIOS/UEFI CPU boost, voltage and undervolt settings to defaults.", "medium"),
                            new(2, "Disable RAM XMP/EXPO temporarily and test stability.", "medium"),
                            new(3, "Reseat the GPU and NVMe drives and monitor temperatures under load.", "medium")
                        },
                        Source = "WheaAndPowerCollector"
                    });
                }

                if (corrected.Count > 0)
                {
                    _findings.Add(new DiagnosticFinding(
                        Id: "whea-corrected-events",
                        Title: $"{countText(corrected.Count)} corrected hardware error(s) (WHEA)",
                        Severity: corrected.Count >= 10 ? SeverityLevel.Medium : SeverityLevel.Low,
                        Category: "hardware",
                        Description: pcie
                            ? "The hardware detected and corrected PCI Express link errors. Occasional corrected errors are harmless, but a steady stream points to PCIe power management, a marginal riser/slot, or a device or driver problem."
                            : "The hardware detected and corrected errors (WHEA). Occasional corrected errors are harmless; frequent ones can come before instability.")
                    {
                        ConfidenceLevel = ConfidenceLevelExtension.Medium,
                        Evidence = corrected.Take(8).Select(e => $"WHEA {e.EventId} · {FormatLocal(e.Timestamp)} · {e.Description}").ToList(),
                        Remediation = pcie
                            ? new List<RemediationSuggestion>
                            {
                                new(1, "Update BIOS/UEFI and chipset drivers from your PC or motherboard vendor.", "medium"),
                                new(2, "Set Power Options → PCI Express → Link State Power Management to Off and see whether errors stop.", "low"),
                                new(3, "Reseat the GPU/NVMe drive (desktop) or check the vendor's support page for a known fix (laptop).", "medium")
                            }
                            : new List<RemediationSuggestion>
                            {
                                new(1, "Update BIOS/UEFI and remove CPU/RAM overclocks if errors keep occurring.", "medium")
                            },
                        Source = "WheaAndPowerCollector"
                    });
                }
            }

            // Only ID 41 is an unexpected shutdown; 109/137 are normal transitions kept for correlation context.
            var unexpected = (wheaResult.PowerErrors ?? new List<HardwareEventEntry>())
                .Where(e => e.EventId == 41)
                .ToList();

            if (unexpected.Count > 0)
            {
                int powerLoss = unexpected.Count(e => !IsNonZeroCode(e.BugCheckCode));
                int bsod = unexpected.Count - powerLoss;

                var description = "The system restarted without shutting down cleanly (Kernel-Power 41). ";
                if (powerLoss > 0 && bsod == 0)
                    description += "No stop code was recorded, which usually means a hard power loss, PSU problem, forced power-off or a freeze that needed a reset.";
                else if (bsod > 0 && powerLoss == 0)
                    description += "Each event recorded a stop code, so these restarts were caused by blue screens.";
                else
                    description += $"{bsod} restart(s) were caused by a blue screen, and {powerLoss} had no stop code (power loss or hard reset).";

                _findings.Add(new DiagnosticFinding(
                    Id: "kernel-power-events",
                    Title: $"{unexpected.Count} unexpected shutdown(s)",
                    Severity: unexpected.Count >= 3 ? SeverityLevel.High : SeverityLevel.Medium,
                    Category: "power",
                    Description: description)
                {
                    ConfidenceLevel = ConfidenceLevelExtension.Medium,
                    Evidence = unexpected.Take(8).Select(e =>
                        $"{FormatLocal(e.Timestamp)} · Kernel-Power 41 · " +
                        (IsNonZeroCode(e.BugCheckCode) ? FormatBugCheck(e.BugCheckCode) : "no stop code (power loss / reset)")).ToList(),
                    Remediation = new List<RemediationSuggestion>
                    {
                        new(1, "If no stop code was recorded, check PSU health, power cables and the wall outlet or UPS.", "medium"),
                        new(2, "Check GPU 12V power connectors, and CPU/RAM stability at stock settings.", "medium"),
                        new(3, "Turn off Fast Startup (Control Panel → Power Options) to rule out resume failures.", "low")
                    },
                    Source = "WheaAndPowerCollector"
                });
            }

            if (wheaResult.BiosInfo != null)
            {
                _findings.Add(new DiagnosticFinding(
                    Id: "bios-uefi-info",
                    Title: $"Firmware: {wheaResult.BiosInfo.Manufacturer} {wheaResult.BiosInfo.Version}",
                    Severity: SeverityLevel.Informational,
                    Category: "platform",
                    Description: "Motherboard BIOS/UEFI version recorded during this scan. Compare it with the latest release on your board vendor's support page.")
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

            if (criticalOrError.Count == 0) return;

            bool anyCritical = criticalOrError.Any(e =>
                string.Equals(e.Level, "Critical", StringComparison.OrdinalIgnoreCase));

            var topSources = criticalOrError
                .GroupBy(e => e.Source, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .Take(3)
                .Select(g => $"{g.Key} ({g.Count()})");

            _findings.Add(new DiagnosticFinding(
                Id: "system-error-events",
                Title: $"{criticalOrError.Count} recent critical/error Windows event(s)",
                Severity: anyCritical ? SeverityLevel.High : SeverityLevel.Medium,
                Category: "events",
                Description: $"Recent Critical/Error entries in the System and Application logs. Most frequent sources: {string.Join(", ", topSources)}.")
            {
                ConfidenceLevel = ConfidenceLevelExtension.High,
                Evidence = criticalOrError.Take(8).Select(e => $"{e.Level} {e.EventId} · {e.Source}: {e.Message}").ToList(),
                Remediation = new List<RemediationSuggestion>
                {
                    new(1, "Open Dumps & Events to look for services or drivers that fail repeatedly.", "low")
                },
                Source = "EventLogCollector"
            });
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
                bool isDisk = component.Contains("disk", StringComparison.OrdinalIgnoreCase);

                _findings.Add(new DiagnosticFinding(
                    Id: $"hardware-{component.ToLowerInvariant()}",
                    Title: isDisk ? "Low free disk space" : $"{component}: {result.DeviceName}",
                    Severity: isError ? SeverityLevel.High : SeverityLevel.Medium,
                    Category: component.Contains("disk", StringComparison.OrdinalIgnoreCase) ? "disk" :
                              component.Contains("mem", StringComparison.OrdinalIgnoreCase) ? "memory" : "hardware",
                    Description: isDisk
                        ? "A fixed drive has less than 8% free space. Low free space slows Windows Update, the pagefile, shader caches and game patching."
                        : result.RawOutput)
                {
                    ConfidenceLevel = ConfidenceLevelExtension.High,
                    Evidence = result.RawOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList(),
                    Remediation = isDisk
                        ? new List<RemediationSuggestion>
                        {
                            new(1, "Run Settings → System → Storage → Cleanup recommendations.", "low"),
                            new(2, "Uninstall unused games or move them to another drive with the launcher's move tool.", "low")
                        }
                        : null,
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

            if (usedPct >= 75.0)
            {
                _findings.Add(new DiagnosticFinding(
                    Id: "memory-pressure-snapshot",
                    Title: $"High memory usage ({usedPct:F0}% in use)",
                    Severity: usedPct >= 90.0 ? SeverityLevel.High : SeverityLevel.Medium,
                    Category: "memory",
                    Description: $"{usedBytes / bytesPerGb:F1} GB of {totalBytes / bytesPerGb:F1} GB in use ({availableBytes / bytesPerGb:F1} GB available). High memory pressure increases pagefile I/O and can cause stutter and frame-time spikes.")
                {
                    ConfidenceLevel = ConfidenceLevelExtension.High,
                    Evidence = new List<string>
                    {
                        $"Total physical RAM: {totalBytes / bytesPerGb:F1} GB",
                        $"Available: {availableBytes / bytesPerGb:F1} GB ({freePct:F1}% free)",
                        $"In use: {usedBytes / bytesPerGb:F1} GB ({usedPct:F1}%)"
                    },
                    Remediation = new List<RemediationSuggestion>
                    {
                        new(1, "Open Memory and run Release RAM before launching a game.", "low"),
                        new(2, "Close browser tabs and launchers you don't need, and turn off unneeded startup apps in Task Manager.", "low")
                    },
                    Source = "SystemMemoryHelper"
                });
            }
        }

        private static int ScoreFinding(DiagnosticFinding finding)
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

            if (finding.Id is "minidumps-detected" or "whea-hardware-events" or "kernel-power-events")
            {
                score += 20;
            }

            return score;
        }

        private static bool IsNonZeroCode(string? code) => BugCheckNames.TryParse(code, out var v) && v != 0;

        private static string FormatBugCheck(string? code) => BugCheckNames.Format(code);

        private static string FormatLocal(string? isoTimestamp) =>
            TryParseLooseDate(isoTimestamp, out var ts)
                ? ts.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                : "unknown time";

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
