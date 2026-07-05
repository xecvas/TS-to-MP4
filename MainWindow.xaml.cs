using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using TS_to_MP4.Models;
using TS_to_MP4.Services;
using TS_to_MP4.Utilities;

namespace TS_to_MP4
{
    public partial class MainWindow : Window
    {
        private readonly SettingsService _settingsService;
        private readonly ConverterService _converterService;
        private readonly AppSettings _currentSettings;

        private readonly Stopwatch _executionTimer;
        private readonly DispatcherTimer _uiTimer;
        private CancellationTokenSource _cancellationTokenSource;
        private CancellationTokenSource _scanCts;

        private readonly ObservableCollection<LogInfo> _logCollection;
        private readonly ICollectionView _logView;
        private readonly Dictionary<string, LogInfo> _logLookupCache;

        private bool _isInitializing = true;
        private bool _areDependenciesSatisfied;
        private int _processedCount, _totalCount, _successCount, _errorCount, _skippedCount;

        public MainWindow()
        {
            InitializeComponent();

            _settingsService = new SettingsService();
            _converterService = new ConverterService();
            _executionTimer = new Stopwatch();
            _logCollection = new ObservableCollection<LogInfo>();
            _logLookupCache = new Dictionary<string, LogInfo>();

            _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _uiTimer.Tick += (s, e) => lblTimer.Content = $"⏱ {_executionTimer.Elapsed:hh\\:mm\\:ss}";

            dgvLog.ItemsSource = _logCollection;
            _logView = CollectionViewSource.GetDefaultView(_logCollection);
            _logView.Filter = FilterLogEntries;

            _currentSettings = _settingsService.Load();
            ApplyInitialSettings();
            AttachDynamicEventHandlers();
            ValidateEnvironmentAndInputs();

            _isInitializing = false;
        }

        #region Initialization

        private void ApplyInitialSettings()
        {
            bool isDarkMode = _currentSettings.Theme == "Dark";
            tglTheme.IsChecked = isDarkMode;
            ThemeHelper.ApplyTheme(this.Resources, isDarkMode, true);
        }

        private void AttachDynamicEventHandlers()
        {
            btnExport.Click -= btnExport_Click;
            btnExport.Click += btnExport_Click;
            btnExport.IsEnabled = false;
            txtFolder.TextChanged += async (s, e) => { UpdateStartButtonState(); await PopulatePendingFiles(txtFolder.Text); };
            txtOutput.TextChanged += (s, e) => UpdateStartButtonState();
        }

        private void ValidateEnvironmentAndInputs()
        {
            var dep = _converterService.CheckDependencies();
            _areDependenciesSatisfied = dep.IsOk;

            _logCollection.Add(new LogInfo
            {
                Action = _areDependenciesSatisfied ? "INIT" : "ERROR",
                Prefix = "[SYSTEM]",
                Src = _areDependenciesSatisfied ? "Dependency Check" : "Missing Tools",
                Dest = _areDependenciesSatisfied ? dep.Found : dep.Missing,
                Status = _areDependenciesSatisfied ? "OK" : "FAILED"
            });

            UpdateStartButtonState();
        }

        #endregion

        #region Window & Theme

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            _cancellationTokenSource?.Cancel();
            Application.Current.Shutdown();
        }

        private void tglTheme_Checked(object sender, RoutedEventArgs e) => ToggleApplicationTheme(true);
        private void tglTheme_Unchecked(object sender, RoutedEventArgs e) => ToggleApplicationTheme(false);

        private void ToggleApplicationTheme(bool isDark)
        {
            if (_isInitializing) return;
            _currentSettings.Theme = isDark ? "Dark" : "Light";
            ThemeHelper.ApplyTheme(this.Resources, isDark, true);
            _settingsService.Save(_currentSettings);
        }

        private void btnInfo_Click(object sender, RoutedEventArgs e)
            => new AboutWindow(tglTheme.IsChecked == true) { Owner = this }.ShowDialog();

        #endregion

        #region File Selection

        private void btnBrowseFolder_Click(object sender, RoutedEventArgs e)
        {
            string path = DialogHelper.ShowFolderBrowserDialog();
            if (string.IsNullOrEmpty(path)) return;
            txtFolder.Text = path;
            if (chkUseSource.IsChecked == true) txtOutput.Text = path;
        }

        private void btnBrowseOutput_Click(object sender, RoutedEventArgs e)
        {
            string path = DialogHelper.ShowFolderBrowserDialog();
            if (!string.IsNullOrEmpty(path)) txtOutput.Text = path;
        }

        private void chkUseSource_CheckedChanged(object sender, RoutedEventArgs e)
        {
            bool useSource = chkUseSource.IsChecked == true;
            txtOutput.IsEnabled = !useSource;
            btnBrowseOutput.IsEnabled = !useSource;
            txtOutput.Text = useSource ? txtFolder.Text : string.Empty;
            UpdateStartButtonState();
        }

        #endregion

        #region Batch Processing

        private async void btnStart_Click(object sender, RoutedEventArgs e)
        {
            if (!IsConfigurationValid(out string inputDir, out string outputDir)) return;

            btnStart.IsEnabled = false;
            lblProgress.Content = "Scanning directories...";

            bool keepOriginal = chkKeep.IsChecked == true;
            bool overwrite = chkOverwrite.IsChecked == true;
            bool openFolder = chkOpenFolder.IsChecked == true;
            bool playSound = chkSound.IsChecked == true;

            List<string> targetFiles = await Task.Run(() =>
                Directory.GetFiles(inputDir, "*.ts", SearchOption.AllDirectories).ToList());

            if (targetFiles.Count == 0)
            {
                UpdateStartButtonState();
                lblProgress.Content = "Ready (0%)";
                return;
            }

            PrepareForExecution(targetFiles);

            // Progress must be constructed on the UI thread to capture its SynchronizationContext.
            var progress = new Progress<LogInfo>(ProcessLogUpdate);

            try
            {
                var stats = await Task.Run(() =>
                    _converterService.ProcessBatchAsync(targetFiles, outputDir, keepOriginal, overwrite,
                        progress, _cancellationTokenSource.Token))
                    .ConfigureAwait(true);

                FinalizeExecution(stats, openFolder, playSound, outputDir);
            }
            catch (OperationCanceledException)
            {
                LogCancellationEvent();
            }
            finally
            {
                CleanupPostExecution();
            }
        }

        private void btnStop_Click(object sender, RoutedEventArgs e) => _cancellationTokenSource?.Cancel();

        private async void btnRecheck_Click(object sender, RoutedEventArgs e)
        {
            ResetInputFields();
            ResetProcessingMetrics();
            _logCollection.Clear();
            _logLookupCache.Clear();

            await Task.Delay(800);
            ValidateEnvironmentAndInputs();
        }

        private void ProcessLogUpdate(LogInfo logData)
        {
            // Update the existing WAITING entry in-place; INotifyPropertyChanged refreshes both cells automatically.
            if (_logLookupCache.TryGetValue(logData.Src, out var entry))
            {
                entry.Status = logData.Status;
                entry.Action  = logData.Status.StartsWith("CONVERTING") ? "Converting"
                              : logData.Status == "COMPLETED"            ? "Done"
                              : logData.Status == "SKIPPED"              ? "Skipped"
                              : logData.Status == "FAILED"               ? "Failed"
                              : entry.Action;
                entry.Prefix  = logData.Status.StartsWith("CONVERTING") ? "[PROCESS]"
                              : logData.Status == "COMPLETED"            ? "[INFO]"
                              : logData.Status == "SKIPPED"              ? "[SKIP]"
                              : logData.Status == "FAILED"               ? "[ERROR]"
                              : entry.Prefix;
                RefreshLogViewIfNeeded();
            }

            // Increment counters only when the file reaches a terminal state.
            if (logData.Status == "COMPLETED" || logData.Status == "FAILED" ||
                logData.Status == "ERROR"     || logData.Status == "SKIPPED")
                IncrementMetricsCounters(logData.Status);
        }

        #endregion

        #region State & Metrics

        private void UpdateStartButtonState()
        {
            if (_isInitializing) return;
            bool hasValidInput = !string.IsNullOrWhiteSpace(txtFolder.Text) && Directory.Exists(txtFolder.Text);
            bool hasValidOutput = chkUseSource.IsChecked == true ||
                                  (!string.IsNullOrWhiteSpace(txtOutput.Text) && Directory.Exists(txtOutput.Text));
            btnStart.IsEnabled = _areDependenciesSatisfied && hasValidInput && hasValidOutput;
        }

        private bool IsConfigurationValid(out string inputDir, out string outputDir)
        {
            inputDir = txtFolder.Text;
            outputDir = chkUseSource.IsChecked == true ? txtFolder.Text : txtOutput.Text;
            return !string.IsNullOrWhiteSpace(inputDir) && Directory.Exists(inputDir) &&
                   !string.IsNullOrWhiteSpace(outputDir) && Directory.Exists(outputDir);
        }

        private void PrepareForExecution(List<string> files)
        {
            ResetProcessingMetrics();
            _totalCount = files.Count;
            progressBar.Maximum = files.Count;
            grpConversionSettings.IsEnabled = false;
            btnStop.IsEnabled = true;
            btnRecheck.IsEnabled = false;
            _cancellationTokenSource?.Dispose();
            _cancellationTokenSource = new CancellationTokenSource();
            _executionTimer.Restart();
            _uiTimer.Start();
        }

        private void FinalizeExecution(SummaryStats stats, bool openFolder, bool playSound, string outputDir)
        {
            _logCollection.Add(new LogInfo
            {
                Action = "FINISH",
                Prefix = "[INFO]",
                Src = "Process Completed",
                Dest = $"S:{stats.Success} | F:{stats.Fail} | Sk:{stats.Skipped}",
                Status = "COMPLETE"
            });
            ScrollLogToLatest();
            btnExport.IsEnabled = true;

            if (openFolder) Process.Start("explorer.exe", outputDir);
            if (playSound) System.Media.SystemSounds.Exclamation.Play();
        }

        private void CleanupPostExecution()
        {
            _executionTimer.Stop();
            _uiTimer.Stop();
            grpConversionSettings.IsEnabled = true;
            btnStop.IsEnabled = false;
            btnRecheck.IsEnabled = true;

            UpdateStartButtonState();
        }

        private void LogCancellationEvent()
        {
            _logCollection.Add(new LogInfo
            {
                Action = "ABORT",
                Prefix = "[WARN]",
                Src = "User Interruption",
                Dest = "None",
                Status = "FAILED"
            });
            ScrollLogToLatest();
        }

        private void IncrementMetricsCounters(string status)
        {
            _processedCount++;
            progressBar.Value = _processedCount;
            lblProgress.Content = $"{_processedCount} / {_totalCount} ({(int)((double)_processedCount / _totalCount * 100)}%)";

            switch (status)
            {
                case "COMPLETED": _successCount++; break;
                case "FAILED":
                case "ERROR": _errorCount++; break;
                case "SKIPPED": _skippedCount++; break;
            }

            lblStats.Content = $"✔ {_successCount}  |  ✖ {_errorCount}  |  ⏭ {_skippedCount}";
        }

        private void ResetProcessingMetrics()
        {
            _processedCount = _totalCount = _successCount = _errorCount = _skippedCount = 0;
            _executionTimer.Reset();
            lblTimer.Content = "⏱ 00:00:00";
            lblProgress.Content = "Ready (0%)";
            progressBar.Value = 0;
            lblStats.Content = "✔ 0  |  ✖ 0  |  ⏭ 0";
        }

        private void ResetInputFields()
        {
            txtFolder.Text = string.Empty;
            txtOutput.Text = string.Empty;
            chkUseSource.IsChecked = false;
            chkKeep.IsChecked = false;
            chkOverwrite.IsChecked = false;
            chkSound.IsChecked = false;
            chkOpenFolder.IsChecked = false;
            cmbFilter.SelectedIndex = 0;
            btnExport.IsEnabled = false;
        }

        #endregion

        #region Log View & Export

        private void ScrollLogToLatest()
        {
            if (_logCollection.Count > 0) dgvLog.ScrollIntoView(_logCollection[_logCollection.Count - 1]);
        }

        private void RefreshLogViewIfNeeded()
        {
            if ((cmbFilter.SelectedItem as ComboBoxItem)?.Content.ToString() != "All Status")
                _logView.Refresh();
        }

        private void cmbFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) => _logView?.Refresh();

        private bool FilterLogEntries(object item)
        {
            if (!(item is LogInfo logEntry)) return false;
            string filter = (cmbFilter.SelectedItem as ComboBoxItem)?.Content.ToString() ?? "All Status";
            return filter == "All Status" ||
                   logEntry.StatusBase == "WAITING" ||
                   logEntry.StatusBase == "CONVERTING..." ||
                   logEntry.StatusBase == "COMPLETE" ||
                   filter == logEntry.StatusBase;
        }

        // Scans the selected folder and pre-populates the log with queued files.
        // Guards: no-op during active conversion; cancels any prior stale scan.
        private async Task PopulatePendingFiles(string folder)
        {
            if (btnStop.IsEnabled) return;

            _scanCts?.Cancel();
            _scanCts = new CancellationTokenSource();
            var token = _scanCts.Token;

            _logCollection.Clear();
            _logLookupCache.Clear();
            ResetProcessingMetrics();

            if (!Directory.Exists(folder)) return;

            List<string> files;
            try
            {
                files = await Task.Run(() =>
                    Directory.GetFiles(folder, "*.ts", SearchOption.AllDirectories).ToList(), token);
            }
            catch (OperationCanceledException) { return; }

            if (token.IsCancellationRequested) return;

            foreach (var file in files)
            {
                if (token.IsCancellationRequested) return;
                string fileName = Path.GetFileName(file);
                string baseName = Path.GetFileNameWithoutExtension(file);
                var entry = new LogInfo { Action = "Queue", Prefix = "[QUEUE]", Src = fileName, Dest = $"{baseName}.mp4", Status = "WAITING" };
                _logCollection.Add(entry);
                _logLookupCache[fileName] = entry;
            }
            ScrollLogToLatest();
        }

        private void btnExport_Click(object sender, RoutedEventArgs e)
        {
            bool isDark = tglTheme.IsChecked == true;

            if (_logCollection.Count == 0)
            {
                new InfoWindow(isDark, "Export", "No log data to export.", InfoType.Info) { Owner = this }.ShowDialog();
                return;
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter   = "CSV File (*.csv)|*.csv",
                Title    = "Export Log to CSV",
                FileName = "ConversionLog.csv"
            };

            if (dialog.ShowDialog() != true) return;

            try
            {
                string inputPath  = txtFolder.Text;
                string outputPath = chkUseSource.IsChecked == true ? txtFolder.Text : txtOutput.Text;

                using (var writer = new StreamWriter(dialog.FileName))
                {
                    writer.WriteLine($"Input Folder,{inputPath?.Replace(",", ";")}");
                    writer.WriteLine($"Output Folder,{outputPath?.Replace(",", ";")}");
                    writer.WriteLine($"Export Date,{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
                    writer.WriteLine("Action,Prefix,Source,Destination,Status");

                    foreach (var log in _logCollection)
                        writer.WriteLine($"{log.Action},{log.Prefix},{log.Src?.Replace(",", ";")},{log.Dest?.Replace(",", ";")},{log.Status}");
                }
                new InfoWindow(isDark, "Export Success", "Log exported successfully!", InfoType.Success) { Owner = this }.ShowDialog();
            }
            catch (Exception ex)
            {
                new InfoWindow(isDark, "Export Error", $"Failed to export log:\n{ex.Message}", InfoType.Error) { Owner = this }.ShowDialog();
            }
        }

        #endregion
    }
}
