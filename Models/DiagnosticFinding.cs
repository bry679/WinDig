using System;
using System.Collections.Generic;
using System.Linq;

namespace WindowsDiagnosticsApp.Models
{
    public sealed record ConfidenceNote(string Text);

    public sealed record RemediationSuggestion(
        int Priority,
        string Action,
        string? EstimatedEffort = null)
    {
        public string DisplayText => string.IsNullOrWhiteSpace(EstimatedEffort)
            ? $"{Priority}. {Action}"
            : $"{Priority}. {Action} [{EstimatedEffort}]";

        public override string ToString() => DisplayText;
    }

    public sealed record DiagnosticFinding(
        string Id,
        string Title,
        SeverityLevel Severity,
        string Category,
        string Description)
    {
        public string ConfidenceLevel { get; init; } = ConfidenceLevelExtension.Medium;

        public List<ConfidenceNote> Notes { get; init; } = new();

        public List<string> Evidence { get; init; } = new();

        public List<RemediationSuggestion>? Remediation { get; init; }

        public string Source { get; init; } = string.Empty;

        private readonly DateTimeOffset _timestampValue = DateTimeOffset.UtcNow;

        public string Timestamp => _timestampValue.ToString("O");

        public string SeverityBadge => Severity == SeverityLevel.Informational ? "Info" : Severity.ToString();

        public string ConfidenceBadge
        {
            get
            {
                var level = string.IsNullOrWhiteSpace(ConfidenceLevel) ? "medium" : ConfidenceLevel;
                return $"{char.ToUpperInvariant(level[0])}{level[1..].ToLowerInvariant()} confidence";
            }
        }

        public string CategoryLabel => string.IsNullOrWhiteSpace(Category)
            ? "General"
            : char.ToUpperInvariant(Category[0]) + Category[1..];

        public bool HasRemediation => Remediation != null && Remediation.Count > 0;

        public bool HasEvidence => Evidence != null && Evidence.Count > 0;

        public string EvidenceHeader => Evidence.Count == 1
            ? "Show 1 evidence line"
            : $"Show {Evidence.Count} evidence lines";

        public List<RemediationSuggestion> OrderedRemediation =>
            Remediation?.OrderBy(r => r.Priority).ToList() ?? new List<RemediationSuggestion>();

        public static DiagnosticFinding Empty() =>
            new(string.Empty, string.Empty, SeverityLevel.Informational, string.Empty, string.Empty);
    }
}
