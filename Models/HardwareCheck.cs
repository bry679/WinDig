using System;
using System.Text.Json.Serialization;

namespace WindowsDiagnosticsApp.Models
{
    public class HardwareCheckResult
    {
        [JsonPropertyName("componentType")]
        public string ComponentType { get; set; } = "cpu";

        [JsonPropertyName("deviceName")]
        public string DeviceName { get; set; } = "CPU(s)";

        [JsonPropertyName("status")]
        public string Status { get; set; } = "ok";

        [JsonPropertyName("healthScore")]
        public double? HealthScore { get; set; }

        [JsonPropertyName("errorMessage")]
        public string? ErrorMessage { get; set; }

        [JsonPropertyName("rawOutput")]
        public string RawOutput { get; set; } = string.Empty;

        [JsonPropertyName("lastCheckTimestamp")]
        public string LastCheckTimestamp { get; set; } = DateTime.UtcNow.ToString("o");

        [JsonPropertyName("details")]
        public HardwareCheckDetails? Details { get; set; }
    }

    public class HardwareCheckDetails
    {
        [JsonPropertyName("total")]
        public string Total { get; set; } = string.Empty;

        [JsonPropertyName("free")]
        public string Free { get; set; } = string.Empty;

        [JsonPropertyName("temperatureCelsius")]
        public double? TemperatureCelsius { get; set; }

        [JsonPropertyName("voltageV")]
        public double? VoltageVolts { get; set; }

        [JsonPropertyName("clockMHz")]
        public int? ClockMhz { get; set; }

        [JsonPropertyName("modules")]
        public HardwareModule[]? Modules { get; set; }

        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("serialNumber")]
        public string SerialNumber { get; set; } = string.Empty;

        [JsonPropertyName("mediaType")]
        public string MediaType { get; set; } = string.Empty;
    }

    public class HardwareModule
    {
        [JsonPropertyName("capacityMB")]
        public int CapacityMB { get; set; }

        [JsonPropertyName("slot")]
        public string Slot { get; set; } = string.Empty;

        [JsonPropertyName("speedMTS")]
        public int SpeedMts { get; set; }
    }
}
