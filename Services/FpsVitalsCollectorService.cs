using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using Microsoft.Win32;
using WindowsDiagnosticsApp.Models;

namespace WindowsDiagnosticsApp.Services
{
    public static class FpsVitalsCollectorService
    {
        private const double MbDivisor = 1024.0 * 1024.0;
        private const string DisplayAdapterClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

        public const string HighPerformancePlanGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string BalancedPlanGuid = "381b4222-7d92-48f6-914f-07e43dbcd3f6";

        public static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Idle", "System", "Registry", "smss", "csrss", "wininit",
            "services", "lsass", "svchost", "dwm", "audiodg", "fontdrvhost",
            "WmiPrvSE", "taskhostw", "sihost", "ctfmon", "explorer", "MsMpEng", "Memory Compression",
            "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "BattlEye",
            "vgk", "vgc", "FaceItService", "FACEITClient",
            "steam", "steamservice", "steamwebhelper", "EpicGamesLauncher",
            "RiotClientServices", "Battle.net", "EADesktop",
            "nvcontainer", "NVDisplay.Container", "RadeonSoftware"
        };

        public static FpsVitalsData Collect()
        {
            try
            {
                var memoryInfo = SystemMemoryHelper.GetMemoryBytes();
                var cpuLoad = TryGetCpuLoadPct();
                var (gpuName, gpuDetail) = TryGetGpuInfo();
                var powerPlan = TryGetActivePowerPlan();
                var gameMode = TryGetAutoGameMode();

                int memUsedPct = memoryInfo.Total > 0
                    ? (int)Math.Clamp(
                        Math.Round(((double)(memoryInfo.Total - memoryInfo.Available) / memoryInfo.Total) * 100.0),
                        0,
                        100)
                    : 0;

                return new FpsVitalsData
                {
                    CpuLoadPct = cpuLoad,
                    CpuDetailPct = cpuLoad,
                    GpuName = gpuName,
                    GpuDetail = gpuDetail,
                    GpuSummary = string.IsNullOrEmpty(gpuDetail) ? gpuName : $"{gpuName}\n{gpuDetail}",
                    MemUsedPct = memUsedPct,
                    AvailableMemMB = (int)(memoryInfo.Available / MbDivisor),
                    TotalMemMB = (int)(memoryInfo.Total / MbDivisor),
                    PowerPlan = powerPlan,
                    GameModeEnabled = gameMode,
                    TopProcesses = GetTopProcesses(15),
                    LastUpdated = DateTimeOffset.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    Error = string.Empty
                };
            }
            catch (Exception ex)
            {
                return new FpsVitalsData
                {
                    GpuName = "Unavailable",
                    PowerPlan = "Unknown",
                    TopProcesses = Array.Empty<ProcessInfo>(),
                    LastUpdated = DateTimeOffset.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    Error = ex.Message
                };
            }
        }

        public static bool SetPowerPlan(string schemeGuid, out string error)
        {
            var result = RunTool("powercfg", $"/setactive {schemeGuid}", 5000);
            if (!result.Started)
            {
                error = result.Error;
                return false;
            }

            if (result.TimedOut)
            {
                error = "powercfg did not respond in time.";
                return false;
            }

            if (result.ExitCode != 0)
            {
                error = !string.IsNullOrWhiteSpace(result.StdErr) ? result.StdErr
                    : !string.IsNullOrWhiteSpace(result.StdOut) ? result.StdOut
                    : $"powercfg exited with code {result.ExitCode}. The plan may not exist on this system.";
                return false;
            }

            error = string.Empty;
            return true;
        }

        private readonly record struct ToolResult(bool Started, bool TimedOut, int ExitCode, string StdOut, string StdErr, string Error);

        /// <summary>
        /// Runs a console tool, draining stdout and stderr concurrently so a chatty stream can never
        /// block the child, and only reads ExitCode after the process has actually exited.
        /// </summary>
        private static ToolResult RunTool(string fileName, string arguments, int timeoutMs)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                    return new ToolResult(false, false, -1, string.Empty, string.Empty, $"Failed to start {fileName}.");

                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();

                if (!proc.WaitForExit(timeoutMs))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return new ToolResult(true, true, -1, string.Empty, string.Empty, $"{fileName} timed out.");
                }

                proc.WaitForExit(); // flush async output buffers
                return new ToolResult(true, false, proc.ExitCode, stdoutTask.Result.Trim(), stderrTask.Result.Trim(), string.Empty);
            }
            catch (Exception ex)
            {
                return new ToolResult(false, false, -1, string.Empty, string.Empty, ex.Message);
            }
        }

        private static int TryGetCpuLoadPct()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT LoadPercentage FROM Win32_Processor");
                using var results = searcher.Get();
                var loads = results
                    .Cast<ManagementObject>()
                    .Select(mo => Convert.ToDouble(mo["LoadPercentage"] ?? 0, CultureInfo.InvariantCulture))
                    .ToList();

                if (loads.Count > 0)
                {
                    return (int)Math.Clamp(Math.Round(loads.Average()), 0, 100);
                }
            }
            catch
            {
            }

            return 0;
        }

        private static (string Name, string Detail) TryGetGpuInfo()
        {
            var smi = RunTool(
                "nvidia-smi",
                "--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits",
                3000);

            if (smi.Started && !smi.TimedOut && smi.ExitCode == 0 && !string.IsNullOrWhiteSpace(smi.StdOut))
            {
                var firstLine = smi.StdOut
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(firstLine))
                {
                    var parts = firstLine.Split(',').Select(p => p.Trim()).ToArray();
                    if (parts.Length >= 5)
                    {
                        return (parts[0], $"{parts[1]}% load · {parts[2]} / {parts[3]} MB VRAM · {parts[4]}°C");
                    }
                    return (firstLine, string.Empty);
                }
            }

            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM, PNPDeviceID FROM Win32_VideoController");
                using var results = searcher.Get();
                var adapters = results.Cast<ManagementObject>().ToList();

                // Prefer a real adapter over "Microsoft Basic Display" / remote display drivers.
                var gpu = adapters.FirstOrDefault(a =>
                              !(a["Name"]?.ToString() ?? string.Empty).Contains("Basic", StringComparison.OrdinalIgnoreCase) &&
                              !(a["Name"]?.ToString() ?? string.Empty).Contains("Remote", StringComparison.OrdinalIgnoreCase))
                          ?? adapters.FirstOrDefault();

                if (gpu != null)
                {
                    var name = gpu["Name"]?.ToString()?.Trim() ?? "GPU";

                    // AdapterRAM is a UInt32 and saturates at 4 GB; the driver's qwMemorySize is accurate.
                    long vramBytes = TryGetVramFromRegistry(name);
                    if (vramBytes <= 0)
                        vramBytes = Convert.ToInt64(gpu["AdapterRAM"] ?? 0, CultureInfo.InvariantCulture);

                    return vramBytes > 0
                        ? (name, $"{vramBytes / (1024L * 1024L):N0} MB dedicated VRAM")
                        : (name, string.Empty);
                }
            }
            catch
            {
            }

            return ("No GPU detected", string.Empty);
        }

        private static long TryGetVramFromRegistry(string adapterName)
        {
            try
            {
                using var classKey = Registry.LocalMachine.OpenSubKey(DisplayAdapterClassKey);
                if (classKey == null) return 0;

                foreach (var sub in classKey.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
                {
                    try
                    {
                        using var key = classKey.OpenSubKey(sub);
                        var desc = key?.GetValue("DriverDesc")?.ToString();
                        if (!string.Equals(desc?.Trim(), adapterName, StringComparison.OrdinalIgnoreCase))
                            continue;

                        var value = key?.GetValue("HardwareInformation.qwMemorySize");
                        switch (value)
                        {
                            case long l when l > 0: return l;
                            case byte[] b when b.Length >= 8: return BitConverter.ToInt64(b, 0);
                            case byte[] b when b.Length >= 4: return BitConverter.ToUInt32(b, 0);
                            case int i when i != 0: return (uint)i;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            return 0;
        }

        private static string TryGetActivePowerPlan()
        {
            var result = RunTool("powercfg", "/getactivescheme", 3000);
            if (result.Started && !result.TimedOut && !string.IsNullOrWhiteSpace(result.StdOut))
            {
                var line = result.StdOut;
                var start = line.LastIndexOf('(');
                var end = line.LastIndexOf(')');
                if (start >= 0 && end > start)
                {
                    return line.Substring(start + 1, end - start - 1).Trim();
                }
                return line;
            }

            return "Unknown";
        }

        private static bool TryGetAutoGameMode()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar");
                var val = key?.GetValue("AutoGameModeEnabled") ?? key?.GetValue("AllowAutoGameMode");
                if (val != null)
                {
                    return Convert.ToInt32(val, CultureInfo.InvariantCulture) != 0;
                }

                // Game Mode is on by default in Windows 10 1903+ / Windows 11 when the value is absent.
                return Environment.OSVersion.Version.Build >= 18362;
            }
            catch
            {
            }

            return false;
        }

        public static ProcessInfo[] GetTopProcesses(int count)
        {
            var list = new List<ProcessInfo>();
            Process[] allProcesses;
            try
            {
                allProcesses = Process.GetProcesses();
            }
            catch
            {
                return Array.Empty<ProcessInfo>();
            }

            foreach (var p in allProcesses)
            {
                try
                {
                    long ws = p.WorkingSet64;
                    var normalizedName = ProcessNameHelper.NormalizeProcessName(p.ProcessName);
                    list.Add(new ProcessInfo
                    {
                        Name = normalizedName,
                        Id = p.Id,
                        MemoryMB = (int)(ws / MbDivisor),
                        IsProtected = ProtectedProcessNames.Contains(p.ProcessName) ||
                                      ProtectedProcessNames.Contains(normalizedName)
                    });
                }
                catch
                {
                }
                finally
                {
                    p.Dispose();
                }
            }

            var top = list
                .OrderByDescending(p => p.MemoryMB)
                .Take(count)
                .ToList();

            double max = Math.Max(1, top.Count > 0 ? top[0].MemoryMB : 1);
            return top
                .Select(p => p with { RelativeLoad = p.MemoryMB / max })
                .ToArray();
        }
    }

    internal static class ProcessNameHelper
    {
        public static string NormalizeProcessName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Unknown";
            // Process.ProcessName has no ".exe"; GetFileNameWithoutExtension would mangle names like "Battle.net".
            var trimmed = name.Trim();
            return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? trimmed[..^4] : trimmed;
        }
    }
}
