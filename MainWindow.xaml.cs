using EventLogEntry = WindowsDiagnosticsApp.Models.EventLogEntry;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using WindowsDiagnosticsApp.Models;
using WindowsDiagnosticsApp.Services;

namespace WindowsDiagnosticsApp
{
    public partial class MainWindow : Window, IDisposable
    {
        private const long BytesPerMb = 1024L * 1024L;

        private readonly DiagnosticResultViewModel _viewModel = ViewModelLocator.GetViewModel();
        private readonly DiagnosticEngine _engine = new();
        private readonly DispatcherTimer _memoryTimer;
        private readonly DispatcherTimer _toastTimer;
        private readonly ScrollViewer[] _pages;
        private ScrollViewer? _currentPage;
        private bool _disposed;

        private enum ToastKind { Success, Info, Warning, Error }



        #region Native

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWCP_ROUND = 2;
        private const int SM_CXSIZEFRAME = 32;
        private const int SM_CXPADDEDBORDER = 92;

        #endregion

        public MainWindow()
        {
            InitializeComponent();
            TryApplyFragDriveIcon();
            DataContext = _viewModel;
            FitToWorkArea();

            _pages = new[] { PageCauses, PageCorrelation, PageDumps, PageMemory, PagePerformance };
            foreach (var page in _pages)
            {
                page.RenderTransform = new TranslateTransform();
            }
            _currentPage = PageCauses;

            NavCauses.Checked += (_, _) => ShowPage(PageCauses);
            NavCorrelation.Checked += (_, _) => ShowPage(PageCorrelation);
            NavDumps.Checked += (_, _) => ShowPage(PageDumps);
            NavRamBooster.Checked += (_, _) => ShowPage(PageMemory);
            NavFpsVitals.Checked += (_, _) => ShowPage(PagePerformance);

            // Lightweight live memory readout (GlobalMemoryStatusEx is cheap).
            _memoryTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
            _memoryTimer.Tick += (_, _) => UpdateSystemInformation();

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.6) };
            _toastTimer.Tick += (_, _) => HideToast();

            SourceInitialized += OnSourceInitialized;
            StateChanged += (_, _) => ApplyWindowStateLayout();
            Loaded += OnLoaded;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            PlayWindowEntrance();
            UpdateSystemInformation();
            _memoryTimer.Start();

            _viewModel.StatusState = "busy";
            _viewModel.StatusText = "Loading system telemetry\u2026";
            await RefreshTelemetryAndLogsAsync();
            _viewModel.StatusState = "idle";
            _viewModel.StatusText = "Ready. Press F5 or click Run full scan to start a diagnosis.";
        }

        public void Dispose()
        {
            if (_disposed) return;
            _memoryTimer.Stop();
            _toastTimer.Stop();
            _engine.Dispose();
            _disposed = true;
            GC.SuppressFinalize(this);
        }



        #region Window chrome

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

                // Windows 11 only - ignored on older builds.
                int round = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

                int borderColor = 0x00342A23; // COLORREF (BGR) of #232A34
                DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
            }
            catch
            {
                // dwmapi unavailable - purely cosmetic.
            }
        }

        /// <summary>Keeps the default window size inside the work area on small or high-DPI screens.</summary>
        private void FitToWorkArea()
        {
            var area = SystemParameters.WorkArea;
            Width = Math.Min(Width, Math.Max(MinWidth, area.Width * 0.94));
            Height = Math.Min(Height, Math.Max(MinHeight, area.Height * 0.94));
        }

        private void ApplyWindowStateLayout()
        {
            if (WindowState == WindowState.Maximized)
            {
                // A maximized borderless window extends past the monitor by the resize frame; pad it back in.
                double frame = 8;
                try
                {
                    var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                    frame = (GetSystemMetrics(SM_CXSIZEFRAME) + GetSystemMetrics(SM_CXPADDEDBORDER)) / dpi;
                }
                catch
                {
                }
                RootBorder.Margin = new Thickness(frame);
                MaxGlyph.Data = (Geometry)FindResource("CaptionRestore");
            }
            else
            {
                RootBorder.Margin = new Thickness(0);
                MaxGlyph.Data = (Geometry)FindResource("CaptionMax");
            }
        }

        private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void OnMaximizeClick(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Handled) return;

            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

            if (e.Key == Key.F5)
            {
                _ = RunFullDiagnosticsAsync();
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.E)
            {
                ExportReport();
                e.Handled = true;
            }
            else if (ctrl)
            {
                RadioButton? target = e.Key switch
                {
                    Key.D1 or Key.NumPad1 => NavCauses,
                    Key.D2 or Key.NumPad2 => NavCorrelation,
                    Key.D3 or Key.NumPad3 => NavDumps,
                    Key.D4 or Key.NumPad4 => NavRamBooster,
                    Key.D5 or Key.NumPad5 => NavFpsVitals,
                    _ => null
                };

                if (target != null)
                {
                    target.IsChecked = true;
                    e.Handled = true;
                }
            }
        }

        #endregion



        #region Animation

        private void PlayWindowEntrance()
        {
            var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
            RootGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)));

            if (RootGrid.RenderTransform is ScaleTransform scale)
            {
                var grow = new DoubleAnimation(0.985, 1, TimeSpan.FromMilliseconds(520)) { EasingFunction = ease };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            }
        }

        private void ShowPage(ScrollViewer page)
        {
            if (ReferenceEquals(page, _currentPage)) return;

            var previous = _currentPage;
            _currentPage = page;

            if (previous != null)
            {
                previous.BeginAnimation(OpacityProperty, null);
                previous.Visibility = Visibility.Collapsed;
            }

            page.Visibility = Visibility.Visible;
            page.ScrollToTop();

            var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });

            if (page.RenderTransform is TranslateTransform translate)
            {
                translate.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease });
            }
        }

        private void TryApplyFragDriveIcon()
        {
            try
            {
                var uri = new Uri("pack://application:,,,/Assets/FragDrive.ico", UriKind.Absolute);
                var info = Application.GetResourceStream(uri);
                if (info?.Stream != null)
                {
                    using var stream = info.Stream;
                    Icon = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    return;
                }

                var diskPath = Path.Combine(AppContext.BaseDirectory, "Assets", "FragDrive.ico");
                if (File.Exists(diskPath))
                {
                    Icon = new BitmapImage(new Uri(diskPath, UriKind.Absolute));
                }
            }
            catch
            {
                // Ignore icon load failure so startup is never blocked
            }
        }


        private void ShowToast(string title, string message, ToastKind kind)
        {
            if (Toast == null || ToastTitle == null || ToastMessage == null || ToastIconTile == null || ToastIcon == null)
            {
                return;
            }

            var (accent, soft, icon) = kind switch
            {
                ToastKind.Success => ("SuccessBrush", "SuccessSoftBrush", "IconCheck"),
                ToastKind.Warning => ("WarningBrush", "WarningSoftBrush", "IconAlert"),
                ToastKind.Error => ("DangerBrush", "DangerSoftBrush", "IconAlert"),
                _ => ("AccentBrush", "AccentSoftBrush", "IconInfo")
            };

            ToastTitle.Text = title;
            ToastMessage.Text = message;
            ToastMessage.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
            ToastIconTile.Background = (Brush)TryFindResource(soft) ?? ToastIconTile.Background;
            ToastIcon.Data = (Geometry)TryFindResource(icon) ?? ToastIcon.Data;
            ToastIcon.Stroke = (Brush)TryFindResource(accent) ?? ToastIcon.Stroke;

            Toast.Visibility = Visibility.Visible;
            var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
            Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
            if (Toast.RenderTransform is TranslateTransform t)
            {
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease });
            }

            if (_toastTimer != null)
            {
                _toastTimer.Stop();
                _toastTimer.Interval = TimeSpan.FromSeconds(kind == ToastKind.Error ? 6 : 3.6);
                _toastTimer.Start();
            }
        }

        private void HideToast()
        {
            _toastTimer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(260));
            fade.Completed += (_, _) =>
            {
                if (!_toastTimer.IsEnabled) Toast.Visibility = Visibility.Collapsed;
            };
            Toast.BeginAnimation(OpacityProperty, fade);
            if (Toast.RenderTransform is TranslateTransform t)
            {
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, TimeSpan.FromMilliseconds(260)));
            }
        }

        #endregion


        #region Data refresh

        private async Task RefreshTelemetryAndLogsAsync()
        {
            var vitalsTask = Task.Run(FpsVitalsCollectorService.Collect);
            var dumpsTask = Task.Run(MinidumpCollectorService.Collect);
            var logsTask = EventLogCollector.CollectAsync();

            try
            {
                // Collect() reports its own failures via FpsVitalsData.Error, which the UI binds to.
                _viewModel.FpsVitalsData = await vitalsTask;
            }
            catch (Exception ex)
            {
                _viewModel.FpsVitalsData = new FpsVitalsData { Error = ex.Message, GpuName = "Unavailable" };
            }

            try
            {
                _viewModel.MinidumpResults = await dumpsTask;
            }
            catch
            {
                _viewModel.MinidumpResults = Array.Empty<MinidumpResult>();
            }

            try
            {
                var eventLogs = await logsTask;
                _viewModel.EventLogEntries = eventLogs.ToArray();
            }
            catch
            {
                _viewModel.EventLogEntries = Array.Empty<EventLogEntry>();
            }
        }

        public async Task RunFullDiagnosticsAsync()
        {
            if (_viewModel.IsScanning) return;

            try
            {
                _viewModel.IsScanning = true;
                _viewModel.StatusState = "busy";
                _viewModel.StatusText = "Scanning system\u2026";
                _viewModel.ScanningStatus = "Collecting crash dumps, WHEA, Kernel-Power, event logs and hardware state";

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
                _viewModel.HasScanned = true;
                _viewModel.NotifyCollectionsChanged();

                await RefreshTelemetryAndLogsAsync();
                UpdateSystemInformation();

                int count = _viewModel.Causes.Count;
                int serious = _viewModel.CriticalCount + _viewModel.HighCount;
                _viewModel.LastScanText = DateTime.Now.ToString("MMM d, HH:mm", CultureInfo.CurrentCulture);
                _viewModel.StatusState = serious > 0 ? "warning" : "success";
                _viewModel.StatusText = $"Scan complete \u2014 {count} finding(s) in {scanResult.ScanDurationMs / 1000.0:F1} s";

                ShowToast(
                    "Scan complete",
                    serious > 0
                        ? $"{serious} high-priority issue(s) need attention."
                        : count > 0 ? $"{count} finding(s), nothing critical." : "No problems detected.",
                    serious > 0 ? ToastKind.Warning : ToastKind.Success);

                NavCauses.IsChecked = true;
            }
            catch (Exception ex)
            {
                _viewModel.StatusState = "error-state";
                _viewModel.StatusText = $"Scan failed: {ex.Message}";
                ShowToast("Scan failed", ex.Message, ToastKind.Error);
            }
            finally
            {
                _viewModel.ScanningStatus = string.Empty;
                _viewModel.IsScanning = false;
            }
        }

        public void UpdateSystemInformation()
        {
            try
            {
                var (totalBytes, availableBytes) = SystemMemoryHelper.GetMemoryBytes();
                long totalMb = totalBytes / BytesPerMb;
                long freeMb = availableBytes / BytesPerMb;
                long usedMb = Math.Max(0, totalMb - freeMb);
                int usedPct = totalMb > 0 ? (int)Math.Clamp(Math.Round(usedMb * 100.0 / totalMb), 0, 100) : 0;

                if (_viewModel.WindowsVersion == "Windows")
                {
                    _viewModel.WindowsVersion = GetFriendlyWindowsVersion();
                }

                _viewModel.MemoryInfo = string.Format(CultureInfo.InvariantCulture, "{0:F1} GB free of {1:F1} GB", freeMb / 1024.0, totalMb / 1024.0);
                _viewModel.RamFreeDisplay = FormatMb(freeMb);
                _viewModel.RamUsedDisplay = FormatMb(usedMb);
                _viewModel.RamTotalDisplay = FormatMb(totalMb);
                _viewModel.RamUsedPercent = usedPct;
                _viewModel.DiskInfo = DiskInfoHelper.GetFormattedDiskUsage();
            }
            catch (Exception ex)
            {
                _viewModel.StatusText = $"Telemetry update error: {ex.Message}";
            }
        }

        private static string FormatMb(long mb) =>
            mb >= 1024
                ? string.Format(CultureInfo.InvariantCulture, "{0:F1} GB", mb / 1024.0)
                : string.Format(CultureInfo.InvariantCulture, "{0:N0} MB", mb);

        #endregion


        #region Actions

        private async void OnReleaseRamClick(object sender, RoutedEventArgs e)
        {
            if (_viewModel.IsBusy) return;

            try
            {
                _viewModel.IsBusy = true;
                _viewModel.StatusState = "busy";
                _viewModel.RamTrimStatus = "Trimming eligible background working sets\u2026";

                long beforeFreeMb = SystemMemoryHelper.GetMemoryBytes().Available / BytesPerMb;
                int currentPid = Environment.ProcessId;

                int trimmedCount = await Task.Run(() =>
                {
                    int trimmed = 0;
                    foreach (var proc in Process.GetProcesses())
                    {
                        try
                        {
                            if (proc.Id == currentPid || proc.Id <= 4 ||
                                FpsVitalsCollectorService.ProtectedProcessNames.Contains(proc.ProcessName))
                                continue;

                            if (proc.WorkingSet64 > 40L * BytesPerMb && EmptyWorkingSet(proc.Handle))
                            {
                                trimmed++;
                            }
                        }
                        catch
                        {
                            // Access denied for elevated / protected processes - skip.
                        }
                        finally
                        {
                            proc.Dispose();
                        }
                    }
                    return trimmed;
                });

                await Task.Delay(400);

                long afterFreeMb = SystemMemoryHelper.GetMemoryBytes().Available / BytesPerMb;
                long reclaimedMb = Math.Max(0, afterFreeMb - beforeFreeMb);

                UpdateSystemInformation();
                _viewModel.FpsVitalsData = await Task.Run(FpsVitalsCollectorService.Collect);

                _viewModel.RamTrimStatus = string.Format(
                    CultureInfo.InvariantCulture,
                    "Freed {0:N0} MB \u00B7 {1:N0} \u2192 {2:N0} MB available \u00B7 {3} process(es) trimmed",
                    reclaimedMb, beforeFreeMb, afterFreeMb, trimmedCount);
                _viewModel.StatusState = "success";
                _viewModel.StatusText = $"RAM released: {reclaimedMb:N0} MB reclaimed";

                ShowToast("Memory released",
                    trimmedCount == 0 && !_viewModel.IsElevated
                        ? "No processes could be trimmed. Run as administrator for full access."
                        : $"{reclaimedMb:N0} MB reclaimed from {trimmedCount} background process(es).",
                    trimmedCount == 0 ? ToastKind.Warning : ToastKind.Success);
            }
            catch (Exception ex)
            {
                _viewModel.RamTrimStatus = $"RAM trim error: {ex.Message}";
                _viewModel.StatusState = "error-state";
                ShowToast("RAM trim failed", ex.Message, ToastKind.Error);
            }
            finally
            {
                _viewModel.IsBusy = false;
            }
        }

        private async void OnSetHighPerfClick(object sender, RoutedEventArgs e) =>
            await ApplyPowerPlanAsync(FpsVitalsCollectorService.HighPerformancePlanGuid, "High performance");

        private async void OnSetBalancedClick(object sender, RoutedEventArgs e) =>
            await ApplyPowerPlanAsync(FpsVitalsCollectorService.BalancedPlanGuid, "Balanced");

        private async Task ApplyPowerPlanAsync(string guid, string friendlyName)
        {
            if (_viewModel.IsBusy) return;

            try
            {
                _viewModel.IsBusy = true;
                _viewModel.StatusState = "busy";
                _viewModel.StatusText = $"Applying {friendlyName} power plan\u2026";

                string error = string.Empty;
                bool ok = await Task.Run(() => FpsVitalsCollectorService.SetPowerPlan(guid, out error));

                _viewModel.FpsVitalsData = await Task.Run(FpsVitalsCollectorService.Collect);

                if (ok)
                {
                    _viewModel.StatusState = "success";
                    _viewModel.StatusText = $"Active power plan: {_viewModel.FpsVitalsData.PowerPlan}";
                    ShowToast("Power plan applied", _viewModel.FpsVitalsData.PowerPlan, ToastKind.Success);
                }
                else
                {
                    _viewModel.StatusState = "error-state";
                    _viewModel.StatusText = $"Power plan switch failed: {error}";
                    ShowToast("Couldn't switch power plan", error, ToastKind.Error);
                }
            }
            catch (Exception ex)
            {
                _viewModel.StatusState = "error-state";
                _viewModel.StatusText = $"Power plan error: {ex.Message}";
                ShowToast("Power plan error", ex.Message, ToastKind.Error);
            }
            finally
            {
                _viewModel.IsBusy = false;
            }
        }

        private async void OnRefreshVitalsClick(object sender, RoutedEventArgs e)
        {
            if (_viewModel.IsBusy) return;

            try
            {
                _viewModel.IsBusy = true;
                _viewModel.StatusState = "busy";
                _viewModel.StatusText = "Refreshing live vitals\u2026";
                UpdateSystemInformation();
                _viewModel.FpsVitalsData = await Task.Run(FpsVitalsCollectorService.Collect);
                _viewModel.StatusState = "idle";
                _viewModel.StatusText = $"Vitals updated at {_viewModel.FpsVitalsData.LastUpdated}";
            }
            finally
            {
                _viewModel.IsBusy = false;
            }
        }

        private async void OnScanButtonClick(object sender, RoutedEventArgs e) => await RunFullDiagnosticsAsync();

        private void OnExportClick(object sender, RoutedEventArgs e) => ExportReport();

        private void ExportReport()
        {
            if (_viewModel.IsScanning) return;

            var dialog = new SaveFileDialog
            {
                Title = "Export diagnostic report",
                Filter = "JSON report (*.json)|*.json",
                FileName = $"FragDrive-report-{DateTime.Now:yyyyMMdd-HHmm}.json",
                AddExtension = true
            };

            if (dialog.ShowDialog(this) != true) return;

            try
            {
                File.WriteAllText(dialog.FileName, _viewModel.GenerateReportJson());
                ShowToast("Report exported", Path.GetFileName(dialog.FileName), ToastKind.Success);
            }
            catch (Exception ex)
            {
                ShowToast("Export failed", ex.Message, ToastKind.Error);
            }
        }

        /// <summary>Called by the application-level exception handler.</summary>
        public void ReportUnexpectedError(Exception ex)
        {
            if (_viewModel != null)
            {
                _viewModel.IsBusy = false;
                _viewModel.StatusState = "error-state";
                _viewModel.StatusText = $"Unexpected error: {ex.Message}";
            }

            if (!IsLoaded || Toast == null || _toastTimer == null)
            {
                MessageBox.Show(ex.ToString(), "FragDrive - Unexpected Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            ShowToast("Something went wrong", ex.Message, ToastKind.Error);
        }

        #endregion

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
                    // Windows 11 still reports "Windows 10" in ProductName.
                    if (int.TryParse(currentBuild, NumberStyles.Integer, CultureInfo.InvariantCulture, out var buildNum) &&
                        buildNum >= 22000 &&
                        productName.Contains("Windows 10", StringComparison.OrdinalIgnoreCase))
                    {
                        productName = productName.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
                    }

                    var buildPart = !string.IsNullOrWhiteSpace(currentBuild)
                        ? (!string.IsNullOrWhiteSpace(ubr) ? $"{currentBuild}.{ubr}" : currentBuild)
                        : string.Empty;

                    var name = string.IsNullOrWhiteSpace(displayVersion) ? productName : $"{productName} {displayVersion}";
                    return string.IsNullOrWhiteSpace(buildPart) ? name : $"{name} (build {buildPart})";
                }
            }
            catch
            {
            }

            return Environment.OSVersion.VersionString;
        }
    }
}