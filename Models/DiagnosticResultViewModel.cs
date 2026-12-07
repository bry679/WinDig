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

                var causesString = Causes.Count switch
                {
                    0 => "No findings",
                    1 => $"1 finding: {Causes[0].Title}",
                    _ => $"{Causes.Count} findings"
                };

                return $"{SessionId[..8]} · {causesString}";
            }
        }

        public void NotifyCollectionsChanged()
        {
            OnPropertyChanged(nameof(CausesCount));
            OnPropertyChanged(nameof(HasNoCauses));
            OnPropertyChanged(nameof(HasNoCorrelations));
            OnPropertyChanged(nameof(SessionSummary));
        }

        public string GenerateReportJson()
        {
            var payload = new
            {
                GeneratedAt = DateTimeOffset.Now,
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

            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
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
