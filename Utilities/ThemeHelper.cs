using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;

namespace TS_to_MP4.Utilities
{
    // Handles dynamic UI theme switching.
    public static class ThemeHelper
    {
        private static readonly BrushConverter _brushConverter = new BrushConverter();
        private static SolidColorBrush Brush(string hex) => (SolidColorBrush)_brushConverter.ConvertFromString(hex);

        public static void ApplyTheme(System.Windows.ResourceDictionary resources, bool isDark, bool isMain)
        {
            resources["CardBgBrush"]        = Brush(isDark ? "#2D2D30" : "#FFFFFF");
            resources["TextPrimaryBrush"]   = Brush(isDark ? "#FFFFFF" : "#212529");
            resources["TextSecondaryBrush"] = Brush(isDark ? "#CCCCCC" : "#495057");
            resources["BorderDefaultBrush"] = Brush(isDark ? "#434346" : "#DEE2E6");
            resources["ControlBgBrush"]     = Brush(isDark ? "#3E3E42" : "#E9ECEF");
            if (isMain) resources["AppBgBrush"] = Brush(isDark ? "#202020" : "#F0F2F5");
        }
    }

    // Provides a wrapper for legacy WinForms dialogs in WPF.
    public static class DialogHelper
    {
        public static string ShowFolderBrowserDialog()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
                return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dialog.SelectedPath : null;
        }
    }

    // Safely executes external command-line processes asynchronously.
    public static class ProcessHelper
    {
        public static async Task<bool> RunCommandAsync(string arguments, Action<string> onLine, CancellationToken token)
        {
            var tcs = new TaskCompletionSource<bool>();

            using (var process = new Process())
            {
                process.StartInfo = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c {arguments}",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                process.EnableRaisingEvents = true;
                process.Exited += (sender, args) => tcs.TrySetResult(process.ExitCode == 0);

                using (token.Register(() =>
                {
                    try { if (!process.HasExited) process.Kill(); } catch { }
                    tcs.TrySetCanceled();
                }))
                {
                    process.Start();

                    // Read both stdout and stderr line-by-line — mkvmerge writes Progress to stdout, ffmpeg to stderr.
                    _ = Task.Run(async () =>
                    {
                        string line;
                        while ((line = await process.StandardOutput.ReadLineAsync()) != null)
                            onLine?.Invoke(line);
                    }, token);
                    _ = Task.Run(async () =>
                    {
                        string line;
                        while ((line = await process.StandardError.ReadLineAsync()) != null)
                            onLine?.Invoke(line);
                    }, token);

                    return await tcs.Task.ConfigureAwait(false);
                }
            }
        }
    }
}
