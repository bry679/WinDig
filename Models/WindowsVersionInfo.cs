using System.Text.Json.Serialization;

namespace WindowsDiagnosticsApp.Models
{
    public sealed record WindowsVersionInfo
    {
        [JsonPropertyName("productName")]
        public string ProductName { get; init; } = string.Empty;

        [JsonPropertyName("majorVersion")]
        public int MajorVersion { get; init; }

        [JsonPropertyName("minorVersion")]
        public int MinorVersion { get; init; }

        [JsonPropertyName("buildNumber")]
        public int BuildNumber { get; init; }

        [JsonPropertyName("displayVersion")]
        public string? DisplayVersion { get; init; }

        [JsonPropertyName("editionId")]
        public string? EditionId { get; init; }

        [JsonPropertyName("installationType")]
        public string? InstallationType { get; init; }

        [JsonPropertyName("productType")]
        public int ProductType { get; init; }

        public override string ToString() => ProductName;
    }
}
