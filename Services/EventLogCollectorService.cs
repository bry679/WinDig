using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Management;
using WindowsDiagnosticsApp.Models;

namespace WindowsDiagnosticsApp.Services
{
    public class EventLogCollectorService
    {
        public LogEntry[] CollectAll()
        {
            var entries = new List<LogEntry>();

            foreach (var logName in new[] { "System", "Application" })
            {
                try
                {
                    entries.AddRange(ReadRecentErrors(logName, 15));
                }
                catch
                {
                }
            }

            try
            {
                entries.AddRange(GetPowerCrashEvents());
            }
            catch
            {
            }

            return entries.ToArray();
        }

        public bool CollectReliabilityMonitor()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_ReliabilityRecords");
                using var collection = searcher.Get();
                return true;
            }
            catch
            {
                return false;
            }
        }

        private List<LogEntry> ReadRecentErrors(string logName, int maxEvents)
        {
            var list = new List<LogEntry>();
            var query = new EventLogQuery(logName, PathType.LogName, "*[System[(Level=1 or Level=2)]]")
            {
                ReverseDirection = true
            };

            using var reader = new EventLogReader(query);
            for (int i = 0; i < maxEvents; i++)
            {
                using var record = reader.ReadEvent();
                if (record == null) break;

                list.Add(new LogEntry
                {
                    LogName = logName,
                    EventId = record.Id,
                    Level = record.Level == 1 ? "Critical" : "Error",
                    Timestamp = record.TimeCreated?.ToUniversalTime().ToString("o") ?? DateTime.UtcNow.ToString("o"),
                    Message = Truncate(record.FormatDescription() ?? record.ProviderName ?? "Event error", 240)
                });
            }

            return list;
        }

        private List<LogEntry> GetPowerCrashEvents()
        {
            var entries = new List<LogEntry>();

            using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_ReliabilityRecords");
            using var collection = searcher.Get();

            foreach (ManagementObject obj in collection)
            {
                try
                {
                    string message = obj["Message"]?.ToString() ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(message))
                    {
                        entries.Add(new LogEntry
                        {
                            LogName = "Microsoft-Windows-Kernel-Power",
                            EventId = -1,
                            Level = message.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                                    message.Contains("failure", StringComparison.OrdinalIgnoreCase)
                                ? "Error"
                                : "Information",
                            Timestamp = DateTime.UtcNow.ToString("o"),
                            Message = $"Reliability Monitor: {Truncate(message, 240)}"
                        });
                    }
                }
                catch
                {
                }
            }

            return entries;
        }

        private static string Truncate(string value, int maxLength) =>
            value.Length <= maxLength ? value : value[..maxLength] + "...";
    }
}
