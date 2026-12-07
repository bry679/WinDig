using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Threading.Tasks;
using WindowsDiagnosticsApp.Models;

namespace WindowsDiagnosticsApp.Services
{
    public static class EventLogCollector
    {
        private const int MaxRecordsPerQuery = 35;

        public const string CollectorNoticeCategory = "event_viewer";

        public static Task<List<EventLogEntry>> CollectAsync()
        {
            return Task.Run(() =>
            {
                var entries = new List<EventLogEntry>();
                string[] logNames = { "System", "Application" };
                const string query = "*[System[(Level=1 or Level=2)]]";

                foreach (var logName in logNames)
                {
                    try
                    {
                        var logQuery = new EventLogQuery(logName, PathType.LogName, query)
                        {
                            ReverseDirection = true
                        };

                        using var reader = new EventLogReader(logQuery);
                        int count = 0;

                        while (count < MaxRecordsPerQuery)
                        {
                            using EventRecord? record = reader.ReadEvent();
                            if (record == null) break;

                            string levelName = record.Level == 1 ? "Critical" : "Error";
                            string message = SafeFormatDescription(record);

                            entries.Add(new EventLogEntry(
                                Source: record.ProviderName ?? logName,
                                EventId: record.Id,
                                Level: levelName,
                                Timestamp: (record.TimeCreated ?? DateTime.UtcNow).ToUniversalTime().ToString("o"),
                                Message: ParseEventMessage(message),
                                Category: logName.ToLowerInvariant()));

                            count++;
                        }
                    }
                    catch (UnauthorizedAccessException)
                    {
                        entries.Add(new EventLogEntry(
                            Source: logName,
                            EventId: 0,
                            Level: "Warning",
                            Timestamp: DateTime.UtcNow.ToString("o"),
                            Message: $"Access denied reading {logName} event log. Run as Administrator for full access.",
                            Category: CollectorNoticeCategory));
                    }
                    catch (Exception ex)
                    {
                        entries.Add(new EventLogEntry(
                            Source: logName,
                            EventId: 0,
                            Level: "Warning",
                            Timestamp: DateTime.UtcNow.ToString("o"),
                            Message: $"Failed reading {logName} log: {ex.Message}",
                            Category: CollectorNoticeCategory));
                    }
                }

                return entries
                    .OrderByDescending(e => e.Timestamp, StringComparer.Ordinal)
                    .Take(50)
                    .ToList();
            });
        }

        private static string SafeFormatDescription(EventRecord record)
        {
            try
            {
                return record.FormatDescription() ?? "No description available";
            }
            catch
            {
                return "Description unavailable";
            }
        }

        private static string ParseEventMessage(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return "No message available";

            return message
                .Replace("...</description>", string.Empty)
                .Replace("<data description=\"", string.Empty)
                .Replace("\r\n", " ")
                .Replace("\n", " ")
                .Trim();
        }
    }
}
