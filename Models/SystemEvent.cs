using System;
using System.Text.Json.Serialization;

namespace WindowsDiagnosticsApp.Models
{
    public class SystemEvent
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        [JsonPropertyName("source")]
        public string Source { get; set; } = "Microsoft-Windows-Kernel-Power";

        [JsonPropertyName("eventId")]
        public int EventId { get; set; }

        [JsonPropertyName("level")]
        public string Level { get; set; } = "Information";

        [JsonPropertyName("timestamp")]
        public string Timestamp { get; set; } = DateTime.UtcNow.ToString("o");

        [JsonPropertyName("message")]
        public string Message { get; set; } = string.Empty;

        [JsonPropertyName("wheaInfo")]
        public WheaEventInfo? WheaInfo { get; set; }

        [JsonPropertyName("powerInfo")]
        public PowerEventInfo? PowerInfo { get; set; }

        [JsonPropertyName("bugcheckCode")]
        public string? BugcheckCode { get; set; }

        [JsonPropertyName("bugcheckParameters")]
        public string[]? BugcheckParameters { get; set; }

        [JsonPropertyName("relatedProcess")]
        public string? RelatedProcess { get; set; }

        [JsonIgnore]
        public bool IsCritical =>
            string.Equals(Level, "Critical", StringComparison.OrdinalIgnoreCase) ||
            Message.Contains("error", StringComparison.OrdinalIgnoreCase) ||
            Message.Contains("failure", StringComparison.OrdinalIgnoreCase);

        public override string ToString() => $"[{Source} {EventId}] - {Message}";
    }

    public class WheaEventInfo
    {
        [JsonPropertyName("errorCode")]
        public string ErrorCode { get; set; } = string.Empty;

        [JsonPropertyName("parameter0")]
        public string Parameter0 { get; set; } = string.Empty;

        [JsonPropertyName("parameter1")]
        public string Parameter1 { get; set; } = string.Empty;

        [JsonPropertyName("parameter2")]
        public string Parameter2 { get; set; } = string.Empty;

        [JsonPropertyName("parameter3")]
        public string Parameter3 { get; set; } = string.Empty;

        [JsonPropertyName("cpuMask")]
        public int CpuMask { get; set; }

        [JsonPropertyName("address")]
        public string Address { get; set; } = string.Empty;

        [JsonPropertyName("mcaStatus")]
        public string McaStatus { get; set; } = string.Empty;

        [JsonPropertyName("mcaAddress")]
        public string McaAddress { get; set; } = string.Empty;
    }

    public class PowerEventInfo
    {
        [JsonPropertyName("eventType")]
        public string EventType { get; set; } = string.Empty;

        [JsonPropertyName("eventDescription")]
        public string EventDescription { get; set; } = string.Empty;

        [JsonPropertyName("bugCheckCode")]
        public string? BugcheckCode { get; set; }

        [JsonPropertyName("bugCheckParameter1")]
        public int? BugcheckParameter1 { get; set; }

        [JsonPropertyName("bugCheckParameter2")]
        public int? BugcheckParameter2 { get; set; }

        [JsonPropertyName("bugCheckParameter3")]
        public int? BugcheckParameter3 { get; set; }

        [JsonPropertyName("bugCheckParameter4")]
        public int? BugcheckParameter4 { get; set; }

        [JsonPropertyName("dumpFile")]
        public string? DumpFile { get; set; }
    }
}
