using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using WindowsDiagnosticsApp.Services;

namespace WindowsDiagnosticsApp.Models
{
    public sealed class DiagnosticResultViewModel : INotifyPropertyChanged
    {
        private readonly ObservableCollection<DiagnosticFinding> _causes = new();
        private readonly ObservableCollection<DumpCorrelationMatch> _latestCorrelations = new();
        private readonly ObservableCollection<HardwareCheckResult> _hardwareChecks = new();
        private readonly ObservableCollection<LogEntry> _eventLogs = new();

        private string _statusText = "Ready";
        private string _scanningStatus = string.Empty;
        private string _ramTrimStatus = "Ready to trim idle background working sets (system, anti-cheat & launchers protected).";
        private string _privacyNote = "100% local execution · No external telemetry";
        private string _disclaimer = "Results provided as troubleshooting guidance without warranty.";
        private string _limitationsText =
            "• Minidump inspection uses binary headers without symbol downloads" + Environment.NewLine +
            "• Some System/Security log channels require elevated privileges" + Environment.NewLine +
            "• GPU utilization/temp uses NVML/nvidia-smi when available";
        private DiagnosticFinding? _selectedCause;
        private string _selectedCauseId = string.Empty;
        private FpsVitalsData _fpsVitalsData = new();
        private MinidumpResult[] _minidumpResults = Array.Empty<MinidumpResult>();
        private EventLogEntry[] _eventLogEntries = Array.Empty<EventLogEntry>();
        private string _windowsVersion = "Windows";
        private string _memoryInfo = "0 / 0 MB";
        private string _ramUsedDisplay = "0 MB";
        private string _ramFreeDisplay = "0 MB";
        private string _ramTotalDisplay = "0 MB";
        private int _ramUsedPercent;
        private string _diskInfo = "C: Checking...";
        private string _reportJson = string.Empty;
        private bool _isScanning;
        private bool _hasScanned;
        private bool _isBusy;
        private string _statusState = "idle";
        private string _lastScanText = "Not scanned yet";

        public DiagnosticResultViewModel()
        {
            try
            {
                using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                IsElevated = new System.Security.Principal.WindowsPrincipal(identity)
                    .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch
            {
                IsElevated = false;
            }
        }

        /// <summary>True when the process runs with an elevated (administrator) token.</summary>
        public bool IsElevated { get; }

        public string ElevationText => IsElevated ? "Administrator" : "Standard user";

        public string ElevationHint => IsElevated
            ? "Full access to event logs, dumps and process trimming."
            : "Some logs, dumps and processes need admin rights.";

        /// <summary>A full diagnostic scan is in progress.</summary>
        public bool IsScanning
        {
            get => _isScanning;
            set
            {
                if (_isScanning != value)
                {
                    _isScanning = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ScanButtonText));
                    OnPropertyChanged(nameof(CausesEmptyTitle));
                    OnPropertyChanged(nameof(CausesEmptyText));
                }
            }
        }

        /// <summary>A short action (RAM trim, power plan switch) is in progress.</summary>
        public bool IsBusy
        {
            get => _isBusy;
            set
            {
                if (_isBusy != value)
                {
                    _isBusy = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool HasScanned
        {
            get => _hasScanned;
            set
            {
                if (_hasScanned != value)
                {
                    _hasScanned = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CorrelationEmptyText));
                    OnPropertyChanged(nameof(CausesEmptyTitle));
                    OnPropertyChanged(nameof(CausesEmptyText));
                }
            }
        }

        /// <summary>idle | busy | success | error — drives the status dot colour.</summary>
        public string StatusState
        {
            get => _statusState;
            set
            {
                if (_statusState != value)
                {
                    _statusState = value;
                    OnPropertyChanged();
                }
            }
        }

        public string LastScanText
        {
            get => _lastScanText;
            set
            {
                if (_lastScanText != value)
                {
                    _lastScanText = value;
                    OnPropertyChanged();
                }
            }
        }

        public string ScanButtonText => IsScanning ? "Scanning…" : "Run full scan";

        public string CausesEmptyTitle => IsScanning
            ? "Analyzing your system…"
            : HasScanned ? "No problems detected" : "No scan results yet";

        public string CausesEmptyText => IsScanning
            ? "Reading crash dumps, WHEA and Kernel-Power records, event logs and hardware state."
            : HasScanned
                ? "The last scan found no crash dumps, hardware errors or notable event log problems."
                : "Run a full scan to analyze crash dumps, WHEA and Kernel-Power records, event logs and hardware state.";

        public string CorrelationEmptyText => HasScanned
            ? "No crash dump files were found, so there is nothing to correlate. That's a good sign."
            : "Run a full scan to line up each crash dump against nearby system events.";

        public int CriticalCount => CountSeverity(SeverityLevel.Critical);
        public int HighCount => CountSeverity(SeverityLevel.High);
        public int MediumCount => CountSeverity(SeverityLevel.Medium);
        public int LowCount => CountSeverity(SeverityLevel.Low) + CountSeverity(SeverityLevel.Informational);

        private int CountSeverity(SeverityLevel level)
        {
            int count = 0;
            foreach (var cause in _causes)
            {
                if (cause.Severity == level) count++;
            }
            return count;
        }

        public string SessionId { get; set; } = Guid.NewGuid().ToString("N");

        public ObservableCollection<DiagnosticFinding> Causes => _causes;

        public ObservableCollection<DumpCorrelationMatch> LatestCorrelations => _latestCorrelations;

        public ObservableCollection<HardwareCheckResult> HardwareChecks => _hardwareChecks;

        public ObservableCollection<LogEntry> EventLogs => _eventLogs;

        public DiagnosticFinding? SelectedCause
        {
            get => _selectedCause;
            set
            {
                if (_selectedCause != value)
                {
                    _selectedCause = value;
                    _selectedCauseId = value?.Id ?? string.Empty;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(SelectedCauseId));
                }
            }
        }

        public string SelectedCauseId
        {
            get => _selectedCauseId;
            set
            {
                if (_selectedCauseId != value)
                {
                    _selectedCauseId = value;
                    OnPropertyChanged();
                }
            }
        }

        public FpsVitalsData FpsVitalsData
        {
            get => _fpsVitalsData;
            set
            {
                if (_fpsVitalsData != value)
                {
                    _fpsVitalsData = value ?? new FpsVitalsData();
                    OnPropertyChanged();
                }
            }
        }

        public MinidumpResult[] MinidumpResults
        {
            get => _minidumpResults;
            set
            {
                _minidumpResults = value ?? Array.Empty<MinidumpResult>();
                OnPropertyChanged();
                OnPropertyChanged(nameof(MinidumpCountText));
                OnPropertyChanged(nameof(HasNoMinidumps));
            }
        }

        public EventLogEntry[] EventLogEntries
        {
            get => _eventLogEntries;
            set
            {
                _eventLogEntries = value ?? Array.Empty<EventLogEntry>();
                OnPropertyChanged();
                OnPropertyChanged(nameof(EventLogCountText));
                OnPropertyChanged(nameof(HasNoEventLogs));
            }
        }

        public string MinidumpCountText => $"{_minidumpResults.Length} file(s)";
        public bool HasNoMinidumps => _minidumpResults.Length == 0;

        public string EventLogCountText => $"{_eventLogEntries.Length} entry(ies)";
        public bool HasNoEventLogs => _eventLogEntries.Length == 0;

        public bool HasNoCauses => _causes.Count == 0;
        public bool HasNoCorrelations => _latestCorrelations.Count == 0;

        public string WindowsVersion
        {
            get => _windowsVersion;
            set
            {
                if (_windowsVersion != value)
                {
                    _windowsVersion = value;
                    OnPropertyChanged();
                }
            }
        }

        public string MemoryInfo
        {
            get => _memoryInfo;
            set
            {
                if (_memoryInfo != value)
                {
                    _memoryInfo = value;
                    OnPropertyChanged();
                }
            }
        }

        public string RamUsedDisplay
        {
            get => _ramUsedDisplay;
            set
            {
                if (_ramUsedDisplay != value)
                {
                    _ramUsedDisplay = value;
                    OnPropertyChanged();
                }
            }
        }

        public string RamFreeDisplay
        {
            get => _ramFreeDisplay;
            set
            {
                if (_ramFreeDisplay != value)
                {
                    _ramFreeDisplay = value;
                    OnPropertyChanged();
                }
            }
        }

        public string RamTotalDisplay
        {
            get => _ramTotalDisplay;
            set
            {
                if (_ramTotalDisplay != value)
                {
                    _ramTotalDisplay = value;
                    OnPropertyChanged();
                }
            }
        }

        public int RamUsedPercent
        {
            get => _ramUsedPercent;
            set
            {
                if (_ramUsedPercent != value)
                {
                    _ramUsedPercent = value;
                    OnPropertyChanged();
                }
            }
        }

        public string DiskInfo
        {
            get => _diskInfo;
            set
            {
                if (_diskInfo != value)
                {
                    _diskInfo = value;
                    OnPropertyChanged();
                }
            }
        }

        public string StatusText
        {
            get => _statusText;
            set
            {
                if (_statusText != value)
                {
                    _statusText = value;
                    OnPropertyChanged();
                }
            }
        }

        public string ScanningStatus
        {
            get => _scanningStatus;
            set
            {
                if (_scanningStatus != value)
                {
                    _scanningStatus = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(SessionSummary));
                }
            }
        }

        public string RamTrimStatus
        {
            get => _ramTrimStatus;
            set
            {
                if (_ramTrimStatus != value)
                {
                    _ramTrimStatus = value;
                    OnPropertyChanged();
                }
            }
        }

        public string PrivacyNote
        {
            get => _privacyNote;
            set
            {
                if (_privacyNote != value)
                {
                    _privacyNote = value;
                    OnPropertyChanged();
                }
            }
        }

        public string Disclaimer
        {
            get => _disclaimer;
            set
            {
                if (_disclaimer != value)
                {
                    _disclaimer = value;
                    OnPropertyChanged();
                }
            }
        }

        public string LimitationsText
        {
            get => _limitationsText;
            set
            {
                if (_limitationsText != value)
                {
                    _limitationsText = value;
                    OnPropertyChanged();
                }
            }
        }

        public string ReportJson
        {
            get => _reportJson;
            set
            {
                if (_reportJson != value)
                {
                    _reportJson = value;
                    OnPropertyChanged();
                }
            }
        }

        public int CausesCount => Causes.Count;

        public string SessionSummary
        {
            get
            {
                if (!string.IsNullOrEmpty(ScanningStatus)) return ScanningStatus;

                if (!HasScanned) return "Press F5 to run a full scan";

                return Causes.Count switch
                {
                    0 => "No findings",
                    1 => "1 finding",
                    _ => $"{Causes.Count} findings"
                };
            }
        }

        public void NotifyCollectionsChanged()
        {
            OnPropertyChanged(nameof(CausesCount));
            OnPropertyChanged(nameof(HasNoCauses));
            OnPropertyChanged(nameof(HasNoCorrelations));
            OnPropertyChanged(nameof(SessionSummary));
            OnPropertyChanged(nameof(CriticalCount));
            OnPropertyChanged(nameof(HighCount));
            OnPropertyChanged(nameof(MediumCount));
            OnPropertyChanged(nameof(LowCount));
        }

        public string GenerateReportJson()
        {
            var payload = new
            {
                GeneratedAt = DateTimeOffset.Now,
                SessionId,
                Elevated = IsElevated,
                WindowsVersion,
                MemoryInfo,
                DiskInfo,
                Status = StatusText,
                FindingsCount = Causes.Count,
                Findings = Causes,
                Correlations = LatestCorrelations,
                Minidumps = MinidumpResults,
                EventLogs = EventLogEntries
            };

            var options = new JsonSerializerOptions { WriteIndented = true };
            options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            var json = JsonSerializer.Serialize(payload, options);
            ReportJson = json;
            return json;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
