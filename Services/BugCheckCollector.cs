using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace WindowsDiagnosticsApp.Services
{
    public static class BugCheckCollector
    {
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
                var crashes = new List<CrashEntry>();

                crashes.AddRange(await ScanMinidumpsAsync());
                crashes.AddRange(await ScanWerFaultEventsAsync());
                crashes.AddRange(await ScanReliabilityDataAsync());

                return new CrashReport(crashes);
            }
            catch (Exception ex)
            {
                return new CrashReport(new List<CrashEntry>(), $"Bug check collection failed: {ex.Message}");
            }
        }

        private static async Task<List<CrashEntry>> ScanMinidumpsAsync()
        {
            return await Task.Run(() =>
            {
                var files = new List<CrashEntry>();
                var analyzer = new MinidumpAnalyzerService();

                try
                {
                    foreach (var dir in DumpDirectories)
                    {
                        if (!Directory.Exists(dir))
                            continue;

                        foreach (var file in Directory.EnumerateFiles(dir, "*.dmp", SearchOption.TopDirectoryOnly))
                        {
                            var info = new FileInfo(file);
                            var filename = Path.GetFileName(file);
                            var ts = info.Exists
                                ? info.LastWriteTimeUtc.ToString("o")
                                : DateTime.UtcNow.ToString("o");

                            string? stopCode = analyzer.TryReadStopCode(file);

                            files.Add(new CrashEntry(
                                FileName: filename,
                                FilePath: file,
                                Title: $"Minidump: {filename} ({Math.Max(1, info.Length / (1024 * 1024))} MB)",
                                Description: $"Dump file at {file}",
                                Severity: "Critical",
                                Timestamp: ts,
                                BugCheckCode: stopCode));
                        }
                    }

                    var memoryDumpPath = @"C:\Windows\MEMORY.DMP";
                    if (File.Exists(memoryDumpPath))
                    {
                        var info = new FileInfo(memoryDumpPath);
                        files.Add(new CrashEntry(
                            FileName: "MEMORY.DMP",
                            FilePath: memoryDumpPath,
                            Title: $"System Memory Dump ({info.Length / (1024 * 1024)} MB)",
                            Description: $"Full kernel memory dump at {memoryDumpPath}",
                            Severity: "Critical",
                            Timestamp: info.LastWriteTimeUtc.ToString("o"),
                            BugCheckCode: null));
                    }

                    return files
                        .GroupBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.First())
                        .OrderByDescending(c => c.Timestamp)
                        .ToList();
                }
                catch
                {
                    return files;
                }
            });
        }

        private static async Task<List<CrashEntry>> ScanWerFaultEventsAsync()
        {
            return await Task.Run(() =>
            {
                var reports = new List<CrashEntry>();
                var systemRoot = Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows";
                var werPath = Path.Combine(systemRoot, "System32", "LogFiles", "WER");

                try
                {
                    if (Directory.Exists(werPath))
                    {
                        foreach (var folder in Directory.GetDirectories(werPath)
                            .OrderByDescending(s => s)
                            .Take(20))
                        {
                            var fileName = Path.GetFileName(folder);
                            if (folder.Contains("report", StringComparison.OrdinalIgnoreCase) &&
                                !fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                            {
                                var ts = Directory.GetLastWriteTimeUtc(folder).ToString("o");
                                reports.Add(new CrashEntry(
                                    FileName: fileName,
                                    FilePath: folder,
                                    Title: $"WER Fault Report: {fileName}",
                                    Description: "Windows Error Reporting fault report",
                                    Severity: "Medium",
                                    Timestamp: ts,
                                    BugCheckCode: null));
                            }
                        }
                    }

                    return reports;
                }
                catch
                {
                    return reports;
                }
            });
        }

        private static async Task<List<CrashEntry>> ScanReliabilityDataAsync()
        {
            return await Task.Run(() =>
            {
                var items = new List<CrashEntry>();
                var systemRoot = Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows";
                var relMonPath = Path.Combine(systemRoot, "System32", "wpa", "BStore", "RelMon.html");

                try
                {
                    if (File.Exists(relMonPath))
                    {
                        items.Add(new CrashEntry(
                            FileName: "RelMon.html",
                            FilePath: relMonPath,
                            Title: "Windows Reliability Monitor Data Available",
                            Description: "Reliability monitor crash history is available for review.",
                            Severity: "Informational",
                            Timestamp: File.GetLastWriteTimeUtc(relMonPath).ToString("o"),
                            BugCheckCode: null));
                    }

                    return items;
                }
                catch
                {
                    return items;
                }
            });
        }

        public sealed record CrashEntry(
            string FileName,
            string FilePath,
            string Title,
            string Description,
            string Severity,
            string? Timestamp = null,
            string? BugCheckCode = null);

        public sealed record CrashReport(List<CrashEntry> Crashes, string? Error = null)
        {
            public int Count => Crashes?.Count ?? 0;
            public bool HasError => !string.IsNullOrEmpty(Error);
        }
    }
}
