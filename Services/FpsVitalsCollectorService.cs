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

        public const string HighPerformancePlanGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string BalancedPlanGuid = "381b4222-7d92-48f6-914f-07e43dbcd3f6";

        public static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Idle", "System", "Registry", "smss", "csrss", "wininit",
            "services", "lsass", "svchost", "dwm", "audiodg", "fontdrvhost",
            "WmiPrvSE", "taskhostw", "sihost", "ctfmon", "explorer",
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
                var gpuSummary = TryGetGpuSummary();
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
                    GpuSummary = gpuSummary,
                    MemUsedPct = memUsedPct,
                    AvailableMemMB = (int)(memoryInfo.Available / MbDivisor),
                    TotalMemMB = (int)(memoryInfo.Total / MbDivisor),
                    PowerPlan = powerPlan,
                    GameModeEnabled = gameMode,
                    TopProcesses = GetTopProcesses(15),
                    LastUpdated = DateTimeOffset.Now.ToString("HH:mm:ss"),
                    Error = string.Empty
                };
            }
            catch (Exception ex)
            {
                return new FpsVitalsData
                {
                    CpuLoadPct = 0,
                    GpuSummary = "N/A",
                    MemUsedPct = 0,
                    AvailableMemMB = 0,
                    TotalMemMB = 0,
                    PowerPlan = "Unknown",
                    GameModeEnabled = false,
                    TopProcesses = Array.Empty<ProcessInfo>(),
                    LastUpdated = DateTimeOffset.Now.ToString("HH:mm:ss"),
                    Error = ex.Message
                };
            }
        }

        public static bool SetPowerPlan(string schemeGuid, out string error)
        {
            error = string.Empty;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powercfg",
                    Arguments = $"/setactive {schemeGuid}",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    UseShellExecute = false
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    error = "Failed to start powercfg.";
                    return false;
                }

                var stderr = proc.StandardError.ReadToEnd().Trim();
                proc.WaitForExit(2500);
                if (proc.ExitCode != 0)
                {
                    error = string.IsNullOrWhiteSpace(stderr)
                        ? $"powercfg exited with code {proc.ExitCode}."
                        : stderr;
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static int TryGetCpuLoadPct()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT LoadPercentage FROM Win32_Processor");
                var loads = searcher.Get()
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

        private static string TryGetGpuSummary()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "nvidia-smi",
                    Arguments = "--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    var output = proc.StandardOutput.ReadToEnd().Trim();
                    proc.WaitForExit(2500);
                    if (proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
                    {
                        var firstLine = output
                            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                            .FirstOrDefault();

                        if (!string.IsNullOrWhiteSpace(firstLine))
                        {
                            var parts = firstLine.Split(',').Select(p => p.Trim()).ToArray();
                            if (parts.Length >= 5)
                            {
                                return $"{parts[0]}\n{parts[1]}% load · {parts[2]}/{parts[3]} MB VRAM · {parts[4]}°C";
                            }
                            return firstLine;
                        }
                    }
                }
            }
            catch
            {
            }

            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController");
                var gpu = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (gpu != null)
                {
                    var name = gpu["Name"]?.ToString() ?? "GPU";
                    var vramBytes = Convert.ToInt64(gpu["AdapterRAM"] ?? 0, CultureInfo.InvariantCulture);
                    return vramBytes > 0
                        ? $"{name}\n{vramBytes / (1024 * 1024):N0} MB VRAM"
                        : name;
                }
            }
            catch
            {
            }

            return "N/A";
        }

        private static string TryGetActivePowerPlan()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powercfg",
                    Arguments = "/getactivescheme",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    var line = proc.StandardOutput.ReadToEnd().Trim();
                    proc.WaitForExit(2000);
                    var start = line.IndexOf('(');
                    var end = line.IndexOf(')');
                    if (start >= 0 && end > start)
                    {
                        return line.Substring(start + 1, end - start - 1).Trim();
                    }
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        return line;
                    }
                }
            }
            catch
            {
            }

            return "Unknown";
        }

        private static bool TryGetAutoGameMode()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar");
                var val = key?.GetValue("AllowAutoGameMode");
                if (val != null)
                {
                    return Convert.ToInt32(val, CultureInfo.InvariantCulture) != 0;
                }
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

            return list
                .OrderByDescending(p => p.MemoryMB)
                .Take(count)
                .ToArray();
        }
    }

    internal static class ProcessNameHelper
    {
        public static string NormalizeProcessName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Unknown";
            return Path.GetFileNameWithoutExtension(name).Trim();
        }
    }
}
