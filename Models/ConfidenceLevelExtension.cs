namespace WindowsDiagnosticsApp.Models
{
    public static class ConfidenceLevelExtension
    {
        public const string High = "high";
        public const string Medium = "medium";
        public const string Low = "low";

        public static bool IsHigh(string? level) =>
            string.Equals(level, High, System.StringComparison.OrdinalIgnoreCase);

        public static bool IsMedium(string? level) =>
            string.Equals(level, Medium, System.StringComparison.OrdinalIgnoreCase);

        public static bool IsLow(string? level) =>
            string.Equals(level, Low, System.StringComparison.OrdinalIgnoreCase);
    }
}
