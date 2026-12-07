using System;
using System.Text.Json.Serialization;

namespace WindowsDiagnosticsApp.Models
{
    public sealed record EventLogEntry(
        string Source,
        int EventId,
        string Level,
        string Timestamp,
        string Message,
        string Category = "system")
    {
        public string DisplayTimestamp
        {
            get
            {
                if (DateTimeOffset.TryParse(Timestamp, out var dto))
                    return dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                return Timestamp;
            }
        }

        public string SummaryLine => $"[{Level.ToUpperInvariant()}] {Source} (ID {EventId})";

        public override string ToString() => $"{DisplayTimestamp} · {SummaryLine} · {Message}";
    }

    public class LogEntry
    {
        [JsonPropertyName("LogName")]
        public string LogName { get; set; } = string.Empty;

        [JsonPropertyName("EventId")]
        public int EventId { get; set; }

        [JsonPropertyName("Level")]
        public string Level { get; set; } = "Information";

        [JsonPropertyName("Timestamp")]
        public string Timestamp { get; set; } = DateTimeOffset.UtcNow.ToString("o");

        [JsonPropertyName("Message")]
        public string Message { get; set; } = string.Empty;

        public string DisplayTimestamp
        {
            get
            {
                if (DateTimeOffset.TryParse(Timestamp, out var dto))
                    return dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                return Timestamp;
            }
        }

        public override string ToString() => $"{DisplayTimestamp} · [{Level}] {LogName} (ID {EventId}) · {Message}";
    }
}
