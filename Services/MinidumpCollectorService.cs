using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WindowsDiagnosticsApp.Models;

namespace WindowsDiagnosticsApp.Services
{
    public static class MinidumpCollectorService
    {
        private static readonly string[] DumpFolders =
        {
            @"C:\Windows\Minidump",
            @"C:\Users\Public\Documents\MiniDump",
            @"C:\CrashDumps",
            @"C:\Windows\MemDump"
        };

        public static MinidumpResult[] Collect()
        {
            var results = new List<MinidumpResult>();

            foreach (var folder in DumpFolders)
            {
                if (!Directory.Exists(folder))
                    continue;

                try
                {
                    foreach (var file in Directory.GetFiles(folder, "*.dmp", SearchOption.TopDirectoryOnly))
                    {
                        results.Add(CreateMinidumpResult(file));
                    }
                }
                catch
                {
                }
            }

            foreach (var memDump in new[] { @"C:\Windows\MEMORY.DMP", @"C:\MEMORY.DMP" })
            {
                if (File.Exists(memDump))
                {
                    results.Add(CreateMinidumpResult(memDump));
                }
            }

            return results
                .GroupBy(r => r.Path, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderByDescending(r => r.Timestamp)
                .ToArray();
        }

        private static MinidumpResult CreateMinidumpResult(string path)
        {
            try
            {
                var file = new FileInfo(path);
                var fileName = Path.GetFileNameWithoutExtension(path);

                var isFullDump = fileName.Contains("Full", StringComparison.OrdinalIgnoreCase);
                var isMemoryDump = fileName.Contains("Memory", StringComparison.OrdinalIgnoreCase);

                return new MinidumpResult
                {
                    Path = path,
                    Timestamp = file.LastWriteTimeUtc.ToString("o"),
                    SizeBytes = file.Length,
                    SizeMB = (int)(file.Length / (1024L * 1024L)),
                    Type = isMemoryDump ? MinidumpType.MemoryDump :
                           isFullDump ? MinidumpType.FullDump :
                           MinidumpType.MiniDump,
                    FullDumpAvailable = isFullDump || isMemoryDump,
                    MemoryDumpAvailable = isMemoryDump
                };
            }
            catch
            {
                return new MinidumpResult
                {
                    Path = path,
                    Timestamp = string.Empty,
                    SizeMB = 0,
                    Type = MinidumpType.MiniDump
                };
            }
        }
    }
}
