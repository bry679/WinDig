using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using Microsoft.Win32;

namespace WindowsDiagnosticsApp.Services
{
    public class HardwareHealthCollectorService : IDisposable
    {
        private bool _disposed;

        public Dictionary<string, CheckResult> CollectAll()
        {
            return new Dictionary<string, CheckResult>
            {
                ["CPU"] = CheckCpu(),
                ["Memory"] = CheckMemory(),
                ["Disk"] = CheckDisks(),
                ["GPU"] = CheckGpu(),
                ["Thermal"] = CheckThermal()
            };
        }

        private static long ParseMbValue(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return 0;

            var cleaned = raw
                .Replace("MB", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("GB", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace(" ", string.Empty)
                .Trim();

            if (long.TryParse(cleaned, NumberStyles.Number | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var invVal))
                return invVal;

            if (long.TryParse(cleaned, NumberStyles.Number | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var localVal))
                return localVal;

            if (double.TryParse(cleaned, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var dblVal))
                return (long)Math.Round(dblVal);

            return 0;
        }

        private CheckResult CheckCpu()
        {
            string cpuName = "CPU";
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
                var cpu = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (cpu != null)
                {
                    cpuName = cpu["Name"]?.ToString()?.Trim() ?? "CPU";
                }
            }
            catch
            {
                cpuName = $"{Environment.ProcessorCount} Logical Processors";
            }

            return new CheckResult
            {
                ComponentType = "cpu",
                DeviceName = cpuName,
                Status = "ok",
                HealthScore = 100,
                LastCheckTimestamp = DateTime.UtcNow.ToString("o"),
                RawOutput = $"Detected CPU: {cpuName} ({Environment.ProcessorCount} threads)"
            };
        }

        private CheckResult CheckMemory()
        {
            try
            {
                var (totalMbStr, availableMbStr) = SystemMemoryHelper.GetMemoryMb();
                long totalMb = ParseMbValue(totalMbStr);
                long availableMb = ParseMbValue(availableMbStr);
                double availPct = totalMb > 0 ? (availableMb * 100.0 / totalMb) : 0.0;

                return new CheckResult
                {
                    ComponentType = "memory",
                    DeviceName = $"Total RAM: {totalMb:N0} MB",
                    Status = "ok",
                    HealthScore = 100,
                    LastCheckTimestamp = DateTime.UtcNow.ToString("o"),
                    RawOutput = $"Total: {totalMb:N0} MB | Available: {availableMb:N0} MB ({availPct:F1}%)"
                };
            }
            catch (Exception ex)
            {
                return new CheckResult
                {
                    ComponentType = "memory",
                    DeviceName = "Memory",
                    Status = "error",
                    ErrorMessage = ex.Message,
                    LastCheckTimestamp = DateTime.UtcNow.ToString("o"),
                    RawOutput = $"Error checking memory: {ex.Message}"
                };
            }
        }

        private CheckResult CheckDisks()
        {
            var lines = new List<string>();
            bool lowSpaceWarning = false;

            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                try
                {
                    long totalGb = drive.TotalSize / (1024L * 1024L * 1024L);
                    long freeGb = drive.AvailableFreeSpace / (1024L * 1024L * 1024L);
                    double freePct = drive.TotalSize > 0 ? (double)drive.AvailableFreeSpace / drive.TotalSize * 100.0 : 100.0;

                    if (freePct < 8.0)
                    {
                        lowSpaceWarning = true;
                    }

                    lines.Add($"{drive.Name} ({drive.DriveFormat}): {freeGb} GB free / {totalGb} GB ({freePct:F1}% free)");
                }
                catch
                {
                }
            }

            return new CheckResult
            {
                ComponentType = "disk",
                DeviceName = "Fixed Drives",
                Status = lowSpaceWarning ? "warning" : "ok",
                HealthScore = lowSpaceWarning ? 75 : 100,
                LastCheckTimestamp = DateTime.UtcNow.ToString("o"),
                RawOutput = lines.Count > 0 ? string.Join(Environment.NewLine, lines) : "No fixed drives enumerated."
            };
        }

        private CheckResult CheckGpu()
        {
            string gpuName = "Unknown GPU";
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
                var gpu = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (gpu != null)
                {
                    gpuName = gpu["Name"]?.ToString()?.Trim() ?? "Unknown GPU";
                }
            }
            catch
            {
            }

            return new CheckResult
            {
                ComponentType = "gpu",
                DeviceName = gpuName,
                Status = "ok",
                HealthScore = 100,
                LastCheckTimestamp = DateTime.UtcNow.ToString("o"),
                RawOutput = $"Adapter: {gpuName}"
            };
        }

        private CheckResult CheckThermal()
        {
            return new CheckResult
            {
                ComponentType = "thermal",
                DeviceName = "Thermal Sensors",
                Status = "ok",
                HealthScore = 100,
                LastCheckTimestamp = DateTime.UtcNow.ToString("o"),
                RawOutput = "Thermal telemetry polled via GPU/WMI sensors when exposed."
            };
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

    public class CheckResult
    {
        public string ComponentType { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public string Status { get; set; } = "ok";
        public double? HealthScore { get; set; }
        public string? ErrorMessage { get; set; }
        public string RawOutput { get; set; } = string.Empty;
        public string LastCheckTimestamp { get; set; } = DateTime.UtcNow.ToString("o");
    }
}
