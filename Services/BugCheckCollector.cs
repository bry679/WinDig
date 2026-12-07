using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace WindowsDiagnosticsApp.Services
{
    public static class BugCheckCollector
    {
        public const string KindSystemDump = "system-dump";
        public const string KindAppCrash = "app-crash";
        public const string KindKernelEvent = "kernel-event";

        private const int MaxWerReports = 25;

        private static readonly string[] DumpDirectories =
        {
            @"C:\Windows\Minidump",
            @"C:\Users\Public\Documents\MiniDump",
            @"C:\CrashDumps",
            @"C:\Windows\MemDump"
        };

        public static async Task<CrashReport> CollectAsync()
        {
            try
            {
                var dumpsTask = ScanMinidumpsAsync();
                var werTask = ScanWerReportsAsync();
                await Task.WhenAll(dumpsTask, werTask);

                var crashes = new List<CrashEntry>();
                crashes.AddRange(dumpsTask.Result);
                crashes.AddRange(werTask.Result);
                return new CrashReport(crashes);
            }
            catch (Exception ex)
            {
                return new CrashReport(new List<CrashEntry>(), $"Bug check collection failed: {ex.Message}");
            }
        }

        private static Task<List<CrashEntry>> ScanMinidumpsAsync()
        {
            return Task.Run(() =>
            {
                var files = new List<CrashEntry>();
                var analyzer = new MinidumpAnalyzerService();

                foreach (var dir in DumpDirectories)
                {
                    try
                    {
                        if (!Directory.Exists(dir))
                            continue;

                        foreach (var file in Directory.EnumerateFiles(dir, "*.dmp", SearchOption.TopDirectoryOnly))
                        {
                            try
                            {
                                var info = new FileInfo(file);
                                var filename = Path.GetFileName(file);

                                files.Add(new CrashEntry(
                                    FileName: filename,
                                    FilePath: file,
                                    Title: $"Minidump: {filename} ({FormatSize(info.Length)})",
                                    Description: $"Dump file at {file}",
                                    Severity: "Critical",
                                    Timestamp: info.LastWriteTimeUtc.ToString("o"),
                                    BugCheckCode: analyzer.TryReadStopCode(file),
                                    Kind: KindSystemDump));
                            }
                            catch
                            {
                                // A single locked/unreadable dump must not hide the others.
                            }
                        }
                    }
                    catch
                    {
                        // Directory not accessible without elevation — skip it.
                    }
                }

                try
                {
                    const string memoryDumpPath = @"C:\Windows\MEMORY.DMP";
                    if (File.Exists(memoryDumpPath))
                    {
                        var info = new FileInfo(memoryDumpPath);
                        files.Add(new CrashEntry(
                            FileName: "MEMORY.DMP",
                            FilePath: memoryDumpPath,
                            Title: $"System Memory Dump ({FormatSize(info.Length)})",
                            Description: $"Full kernel memory dump at {memoryDumpPath}",
                            Severity: "Critical",
                            Timestamp: info.LastWriteTimeUtc.ToString("o"),
                            BugCheckCode: analyzer.TryReadStopCode(memoryDumpPath),
                            Kind: KindSystemDump));
                    }
                }
                catch
                {
                }

                return files
                    .GroupBy(c => c.FilePath, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .OrderByDescending(c => c.Timestamp, StringComparer.Ordinal)
                    .ToList();
            });
        }

        /// <summary>
        /// Windows Error Reporting keeps per-crash folders under %ProgramData%\Microsoft\Windows\WER\ReportArchive
        /// and ReportQueue, named like "AppCrash_app.exe_hash_..." or "Kernel_141_...".
        /// </summary>
        private static Task<List<CrashEntry>> ScanWerReportsAsync()
        {
            return Task.Run(() =>
            {
                var reports = new List<CrashEntry>();
                var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                var roots = new[]
                {
                    Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportArchive"),
                    Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportQueue")
                };

                var folders = new List<DirectoryInfo>();
                foreach (var root in roots)
                {
                    try
                    {
                        if (Directory.Exists(root))
                            folders.AddRange(new DirectoryInfo(root).EnumerateDirectories());
                    }
                    catch
                    {
                    }
                }

                foreach (var folder in folders
                    .Where(f => IsCrashReportFolder(f.Name))
                    .OrderByDescending(f => SafeLastWrite(f))
                    .Take(MaxWerReports))
                {
                    var parts = folder.Name.Split('_');
                    var prefix = parts[0];
                    bool isKernel = prefix.Equals("Kernel", StringComparison.OrdinalIgnoreCase) ||
                                    prefix.StartsWith("LiveKernelEvent", StringComparison.OrdinalIgnoreCase) ||
                                    prefix.StartsWith("BlueScreen", StringComparison.OrdinalIgnoreCase);

                    string label;
                    string? code = null;
                    if (isKernel)
                    {
                        // "Kernel_141_..." — the second segment is the live-dump / bugcheck code in hex.
                        code = parts.Length > 1 && IsHex(parts[1]) ? parts[1] : null;
                        label = DescribeKernelEvent(code);
                    }
                    else
                    {
                        var app = parts.Length > 1 ? parts[1] : prefix;
                        label = app;
                    }

                    reports.Add(new CrashEntry(
                        FileName: folder.Name,
                        FilePath: folder.FullName,
                        Title: isKernel ? label : $"{(prefix.Equals("AppHang", StringComparison.OrdinalIgnoreCase) ? "App hang" : "App crash")}: {label}",
                        Description: "Windows Error Reporting fault report",
                        Severity: isKernel ? "High" : "Medium",
                        Timestamp: SafeLastWrite(folder).ToString("o"),
                        BugCheckCode: code == null ? null : $"0x{code}",
                        Kind: isKernel ? KindKernelEvent : KindAppCrash,
                        AppName: label));
                }

                return reports;
            });
        }

        private static bool IsHex(string s) =>
            s.Length is > 0 and <= 8 && s.All(Uri.IsHexDigit);

        /// <summary>Friendly names for common live kernel event codes written by WER.</summary>
        private static string DescribeKernelEvent(string? hexCode)
        {
            if (!BugCheckNames.TryParse(hexCode, out var code) || code == 0)
                return "Live kernel event (unspecified)";

            var friendly = code switch
            {
                0x117 => "GPU driver timeout and recovery (TDR)",
                0x141 => "GPU engine timeout",
                0x193 => "Graphics kernel live dump",
                0x1B0 => "Graphics miniport failure",
                0x144 => "USB 3 controller error",
                0x15F => "Connected-standby watchdog timeout",
                0x1A1 => "Win32k callout watchdog timeout",
                _ => null
            };

            if (friendly != null) return $"{friendly} (0x{code:X})";
            return BugCheckNames.TryGetName(code, out var name)
                ? $"{name} (0x{code:X})"
                : $"Live kernel event 0x{code:X}";
        }

        private static bool IsCrashReportFolder(string name) =>
            name.StartsWith("AppCrash_", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("AppHang_", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Kernel_", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("BlueScreen", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("LiveKernelEvent", StringComparison.OrdinalIgnoreCase);

        private static DateTime SafeLastWrite(DirectoryInfo dir)
        {
            try { return dir.LastWriteTimeUtc; }
            catch { return DateTime.MinValue; }
        }

        private static string FormatSize(long bytes) =>
            bytes >= 1024L * 1024L ? $"{bytes / (1024.0 * 1024.0):F1} MB" : $"{Math.Max(1, bytes / 1024)} KB";

        public sealed record CrashEntry(
            string FileName,
            string FilePath,
            string Title,
            string Description,
            string Severity,
            string? Timestamp = null,
            string? BugCheckCode = null,
            string Kind = KindSystemDump,
            string? AppName = null);

        public sealed record CrashReport(List<CrashEntry> Crashes, string? Error = null)
        {
            public int Count => Crashes?.Count ?? 0;
            public bool HasError => !string.IsNullOrEmpty(Error);
        }
    }
}
