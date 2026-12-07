using EventLogEntry = WindowsDiagnosticsApp.Models.EventLogEntry;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using WindowsDiagnosticsApp.Models;
using WindowsDiagnosticsApp.Services;

namespace WindowsDiagnosticsApp
{
    public enum DiagnosticEngineStatus
    {
        Stopped,
        Scanning,
        Complete,
        Error
    }

    public partial class MainWindow : Window, INotifyPropertyChanged, IDisposable
    {
        private readonly DiagnosticResultViewModel _viewModel = ViewModelLocator.GetViewModel();
        private readonly DiagnosticEngine _engine;
        private DiagnosticEngineStatus _engineStatus = DiagnosticEngineStatus.Stopped;
        private bool _disposed;

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public DiagnosticEngineStatus EngineStatus
        {
            get => _engineStatus;
            set
            {
                if (_engineStatus != value)
                {
                    _engineStatus = value;
                    OnPropertyChanged();
                }
            }
        }

        public IReadOnlyList<DumpCorrelationMatch> LatestCorrelations => _viewModel.LatestCorrelations;

        public MainWindow()
        {
            InitializeComponent();
            DataContext = _viewModel;

            NavRamBooster.Checked += (_, _) => MainTabControl.SelectedIndex = 0;
            NavFpsVitals.Checked += (_, _) => MainTabControl.SelectedIndex = 1;
            NavCauses.Checked += (_, _) => MainTabControl.SelectedIndex = 2;
            NavCorrelation.Checked += (_, _) => MainTabControl.SelectedIndex = 3;
            NavDumps.Checked += (_, _) => MainTabControl.SelectedIndex = 4;

            MainTabControl.SelectedIndex = 2;
            _engine = new DiagnosticEngine(this);

            Dispatcher.InvokeAsync(async () =>
            {
                UpdateSystemInformation();
                await RefreshTelemetryAndLogsAsync();
            });
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _engine.Dispose();
                _disposed = true;
                GC.SuppressFinalize(this);
            }
        }

        private async Task RefreshTelemetryAndLogsAsync()
        {
            try
            {
                _viewModel.FpsVitalsData = await Task.Run(FpsVitalsCollectorService.Collect);
            }
            catch (Exception ex)
            {
                VitalsErrorText.Text = ex.Message;
            }

            try
            {
                _viewModel.MinidumpResults = await Task.Run(MinidumpCollectorService.Collect);
            }
            catch
            {
                _viewModel.MinidumpResults = Array.Empty<MinidumpResult>();
            }

            try
            {
                var eventLogs = await EventLogCollector.CollectAsync();
                _viewModel.EventLogEntries = eventLogs.ToArray();
            }
            catch
            {
                _viewModel.EventLogEntries = Array.Empty<EventLogEntry>();
            }
        }

        public async Task RunFullDiagnosticsAsync()
        {
            try
            {
                ScanButton.IsEnabled = false;
                EngineStatus = DiagnosticEngineStatus.Scanning;
                _viewModel.StatusText = "Scanning system...";
                _viewModel.ScanningStatus = "[COLLECTING DUMPS, WHEA, KERNEL-POWER & HARDWARE]";

                var scanResult = await _engine.RunAsync();

                _viewModel.LatestCorrelations.Clear();
                foreach (var match in scanResult.DumpCorrelations)
                {
                    _viewModel.LatestCorrelations.Add(match);
                }

                _viewModel.Causes.Clear();
                foreach (var finding in scanResult.PrioritizedCauses)
                {
                    _viewModel.Causes.Add(finding);
                }

                _viewModel.SelectedCause = _viewModel.Causes.FirstOrDefault();
                _viewModel.NotifyCollectionsChanged();

                await RefreshTelemetryAndLogsAsync();
                UpdateSystemInformation();

                _viewModel.ScanningStatus = string.Empty;
                EngineStatus = DiagnosticEngineStatus.Complete;
                _viewModel.StatusText = $"Scan complete — {_viewModel.Causes.Count} finding(s) in {scanResult.ScanDurationMs} ms";
            }
            catch (Exception ex)
            {
                EngineStatus = DiagnosticEngineStatus.Error;
                _viewModel.ScanningStatus = string.Empty;
                _viewModel.StatusText = $"Scan error: {ex.Message}";

                MessageBox.Show(
                    $"Diagnostic scan failed: {ex.Message}",
                    "WinDiag Scan Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                ScanButton.IsEnabled = true;
            }
        }

        public void UpdateSystemInformation()
        {
            try
            {
                var (totalBytes, availableBytes) = SystemMemoryHelper.GetMemoryBytes();
                const long mbDiv = 1024L * 1024L;
                long totalMb = totalBytes / mbDiv;
                long freeMb = availableBytes / mbDiv;
                long usedMb = Math.Max(0, totalMb - freeMb);
                int usedPct = totalMb > 0 ? (int)Math.Clamp(Math.Round(usedMb * 100.0 / totalMb), 0, 100) : 0;

                _viewModel.WindowsVersion = GetFriendlyWindowsVersion();
                _viewModel.MemoryInfo = string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0} MB", freeMb, totalMb);
                _viewModel.RamFreeDisplay = string.Format(CultureInfo.InvariantCulture, "{0:N0} MB", freeMb);
                _viewModel.RamUsedDisplay = string.Format(CultureInfo.InvariantCulture, "{0:N0} MB ({1}%)", usedMb, usedPct);
                _viewModel.RamTotalDisplay = string.Format(CultureInfo.InvariantCulture, "{0:N0} MB", totalMb);
                _viewModel.RamUsedPercent = usedPct;
                _viewModel.DiskInfo = DiskInfoHelper.GetFormattedDiskUsage();
            }
            catch (Exception ex)
            {
                _viewModel.StatusText = $"Telemetry update error: {ex.Message}";
            }
        }

        private async void OnReleaseRamClick(object sender, RoutedEventArgs e)
        {
            try
            {
                _viewModel.RamTrimStatus = "Trimming eligible background working sets...";

                var beforeBytes = SystemMemoryHelper.GetMemoryBytes();
                long beforeFreeMb = beforeBytes.Available / (1024L * 1024L);
                int currentPid = Environment.ProcessId;
                int trimmedCount = 0;

                await Task.Run(() =>
                {
                    foreach (var proc in Process.GetProcesses())
                    {
                        try
                        {
                            if (proc.Id == currentPid || FpsVitalsCollectorService.ProtectedProcessNames.Contains(proc.ProcessName))
                                continue;

                            if (proc.WorkingSet64 > 40L * 1024L * 1024L)
                            {
                                if (EmptyWorkingSet(proc.Handle))
                                {
                                    trimmedCount++;
                                }
                            }
                        }
                        catch
                        {
                        }
                        finally
                        {
                            proc.Dispose();
                        }
                    }
                });

                await Task.Delay(300);

                var afterBytes = SystemMemoryHelper.GetMemoryBytes();
                long afterFreeMb = afterBytes.Available / (1024L * 1024L);
                long reclaimedMb = Math.Max(0, afterFreeMb - beforeFreeMb);

                UpdateSystemInformation();
                _viewModel.FpsVitalsData = await Task.Run(FpsVitalsCollectorService.Collect);

                var summary = string.Format(
                    CultureInfo.InvariantCulture,
                    "Freed +{0:N0} MB ({1:N0} -> {2:N0} MB free across {3} background processes)",
                    reclaimedMb,
                    beforeFreeMb,
                    afterFreeMb,
                    trimmedCount);

                _viewModel.RamTrimStatus = summary;
                _viewModel.StatusText = $"RAM trimmed: +{reclaimedMb:N0} MB reclaimed";
            }
            catch (Exception ex)
            {
                _viewModel.RamTrimStatus = $"RAM trim error: {ex.Message}";
            }
        }

        private async void OnSetHighPerfClick(object sender, RoutedEventArgs e)
        {
            await ApplyPowerPlanAsync(FpsVitalsCollectorService.HighPerformancePlanGuid, "High performance");
        }

        private async void OnSetBalancedClick(object sender, RoutedEventArgs e)
        {
            await ApplyPowerPlanAsync(FpsVitalsCollectorService.BalancedPlanGuid, "Balanced");
        }

        private async Task ApplyPowerPlanAsync(string guid, string friendlyName)
        {
            try
            {
                _viewModel.StatusText = $"Applying {friendlyName} power plan...";
                string error = string.Empty;
                bool ok = await Task.Run(() => FpsVitalsCollectorService.SetPowerPlan(guid, out error));

                _viewModel.FpsVitalsData = await Task.Run(FpsVitalsCollectorService.Collect);
                _viewModel.StatusText = ok
                    ? $"Active power plan: {_viewModel.FpsVitalsData.PowerPlan}"
                    : $"Power plan switch failed: {error}";
            }
            catch (Exception ex)
            {
                _viewModel.StatusText = $"Power plan error: {ex.Message}";
            }
        }

        private async void OnRefreshVitalsClick(object sender, RoutedEventArgs e)
        {
            _viewModel.StatusText = "Refreshing live vitals...";
            UpdateSystemInformation();
            _viewModel.FpsVitalsData = await Task.Run(FpsVitalsCollectorService.Collect);
            _viewModel.StatusText = $"Vitals updated @ {_viewModel.FpsVitalsData.LastUpdated}";
        }

        private static string GetFriendlyWindowsVersion()
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                var productName = key?.GetValue("ProductName")?.ToString();
                var displayVersion = key?.GetValue("DisplayVersion")?.ToString();
                var currentBuild = key?.GetValue("CurrentBuild")?.ToString();
                var ubr = key?.GetValue("UBR")?.ToString();

                if (!string.IsNullOrWhiteSpace(productName))
                {
                    if (int.TryParse(currentBuild, NumberStyles.Integer, CultureInfo.InvariantCulture, out var buildNum) &&
                        buildNum >= 22000 &&
                        productName.Contains("Windows 10", StringComparison.OrdinalIgnoreCase))
                    {
                        productName = productName.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
                    }

                    var buildPart = !string.IsNullOrWhiteSpace(currentBuild)
                        ? (!string.IsNullOrWhiteSpace(ubr) ? $"{currentBuild}.{ubr}" : currentBuild)
                        : string.Empty;

                    return string.IsNullOrWhiteSpace(displayVersion)
                        ? (string.IsNullOrWhiteSpace(buildPart) ? productName : $"{productName} ({buildPart})")
                        : $"{productName} {displayVersion} ({buildPart})";
                }
            }
            catch
            {
            }

            return Environment.OSVersion.VersionString;
        }

        private async void OnScanButtonClick(object sender, RoutedEventArgs e)
        {
            await RunFullDiagnosticsAsync();
        }
    }
}
