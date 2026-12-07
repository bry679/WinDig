using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using WindowsDiagnosticsApp.Models;

namespace WindowsDiagnosticsApp.Services
{
    public sealed class WheaAndPowerCollector
    {
        private const string SystemLogName = "System";
        public const int MaxEventsPerQuery = 20;

        public static async Task<HardwareErrorReport> CollectAsync()
        {
            return await Task.Run(() =>
            {
                try
                {
                    var bios = TryGetBiosInfo();
                    var wheaEvents = CollectWheaEvents();
                    var powerErrors = CollectKernelPowerEvents();

                    return new HardwareErrorReport
                    {
                        BiosInfo = bios,
                        WheaEvents = wheaEvents,
                        PowerErrors = powerErrors
                    };
                }
                catch (Exception ex)
                {
                    return new HardwareErrorReport
                    {
                        Error = $"WHEA/Power collection failed: {ex.Message}"
                    };
                }
            });
        }

        private static BiosDetails? TryGetBiosInfo()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Manufacturer, SMBIOSBIOSVersion, SerialNumber FROM Win32_BIOS");
                var bios = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                if (bios != null)
                {
                    return new BiosDetails(
                        Manufacturer: bios["Manufacturer"]?.ToString()?.Trim() ?? "Unknown",
                        Version: bios["SMBIOSBIOSVersion"]?.ToString()?.Trim() ?? "Unknown",
                        SerialNumber: bios["SerialNumber"]?.ToString()?.Trim());
                }
            }
            catch
            {
            }

            return null;
        }

        private static List<HardwareEventEntry> CollectWheaEvents()
        {
            var events = new List<HardwareEventEntry>();

            try
            {
                const string query = "*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger']]]";
                var logQuery = new EventLogQuery(SystemLogName, PathType.LogName, query)
                {
                    ReverseDirection = true
                };

                using var reader = new EventLogReader(logQuery);
                int count = 0;
                while (count < MaxEventsPerQuery)
                {
                    using var record = reader.ReadEvent();
                    if (record == null) break;

                    var severity = record.Level switch
                    {
                        1 => SeverityLevel.Critical,
                        2 => SeverityLevel.High,
                        3 => SeverityLevel.Medium,
                        _ => SeverityLevel.Low
                    };

                    string desc;
                    try { desc = record.FormatDescription() ?? "WHEA hardware log record"; }
                    catch { desc = "WHEA hardware log record"; }

                    events.Add(new HardwareEventEntry(
                        Source: record.ProviderName ?? "WHEA-Logger",
                        EventId: record.Id,
                        Title: $"WHEA Event {record.Id}",
                        Description: desc.Replace("\r\n", " ").Replace("\n", " ").Trim(),
                        Timestamp: (record.TimeCreated ?? DateTime.UtcNow).ToUniversalTime().ToString("o"),
                        Severity: severity));

                    count++;
                }
            }
            catch
            {
            }

            return events;
        }

        private static List<HardwareEventEntry> CollectKernelPowerEvents()
        {
            var events = new List<HardwareEventEntry>();

            try
            {
                const string query = "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=41 or EventID=109 or EventID=137)]]";
                var logQuery = new EventLogQuery(SystemLogName, PathType.LogName, query)
                {
                    ReverseDirection = true
                };

                using var reader = new EventLogReader(logQuery);
                int count = 0;
                while (count < MaxEventsPerQuery)
                {
                    using var record = reader.ReadEvent();
                    if (record == null) break;

                    string desc;
                    try { desc = record.FormatDescription() ?? "Kernel-Power transition/error"; }
                    catch { desc = "Kernel-Power transition/error"; }

                    // Kernel-Power 41 event data: [0] BugcheckCode, [1..4] BugcheckParameter1..4
                    string? bugCheck = null;
                    if (record.Id == 41)
                    {
                        try
                        {
                            var raw = record.Properties.Count > 0 ? record.Properties[0].Value : null;
                            ulong code = raw == null ? 0 : Convert.ToUInt64(raw, System.Globalization.CultureInfo.InvariantCulture);
                            bugCheck = $"0x{code:X8}";
                        }
                        catch
                        {
                        }
                    }

                    string title = record.Id switch
                    {
                        41 => "Unexpected shutdown (ID 41)",
                        109 => "Kernel shutdown transition (ID 109)",
                        137 => "Firmware power management change (ID 137)",
                        _ => $"Kernel-Power event {record.Id}"
                    };

                    events.Add(new HardwareEventEntry(
                        Source: record.ProviderName ?? "Kernel-Power",
                        EventId: record.Id,
                        Title: title,
                        Description: desc.Replace("\r\n", " ").Replace("\n", " ").Trim(),
                        Timestamp: (record.TimeCreated ?? DateTime.UtcNow).ToUniversalTime().ToString("o"),
                        Severity: record.Id == 41 ? SeverityLevel.High : SeverityLevel.Low,
                        BugCheckCode: bugCheck));

                    count++;
                }
            }
            catch
            {
            }

            return events;
        }
    }

    public sealed class HardwareErrorReport
    {
        public BiosDetails? BiosInfo { get; set; }
        public List<HardwareEventEntry> WheaEvents { get; set; } = new();
        public List<HardwareEventEntry> PowerErrors { get; set; } = new();
        public string? Error { get; set; }
    }

    public sealed record BiosDetails(
        string Manufacturer,
        string Version,
        string? SerialNumber);

    public sealed record HardwareEventEntry(
        string Source,
        int EventId,
        string Title,
        string Description,
        string Timestamp,
        SeverityLevel? Severity,
        string? BugCheckCode = null);
}
