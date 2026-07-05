using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using TS_to_MP4.Models;
using TS_to_MP4.Utilities;

namespace TS_to_MP4.Services
{
    // Manages loading and saving of user preferences.
    public class SettingsService
    {
        private static readonly string AppDataFolder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TS to MP4");
        private static readonly string SettingsFilePath =
            Path.Combine(AppDataFolder, "settings.json");

        public AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsFilePath))
                    return new JavaScriptSerializer().Deserialize<AppSettings>(File.ReadAllText(SettingsFilePath)) ?? new AppSettings();
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Settings Load Error: {ex.Message}"); }
            return new AppSettings();
        }

        public void Save(AppSettings settings)
        {
            try
            {
                Directory.CreateDirectory(AppDataFolder);
                File.WriteAllText(SettingsFilePath, new JavaScriptSerializer().Serialize(settings));
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Settings Save Error: {ex.Message}"); }
        }
    }

    // Orchestrates the batch conversion of media files.
    public class ConverterService
    {
        public (bool IsOk, string Found, string Missing) CheckDependencies()
        {
            string[] tools = { "ffmpeg.exe", "mkvmerge.exe" };
            var paths = Environment.GetEnvironmentVariable("PATH")?.Split(';') ?? new string[0];

            bool Exists(string tool) => paths.Any(p => File.Exists(Path.Combine(p.Trim(), tool)));

            string found   = string.Join(", ", tools.Where(Exists));
            string missing = string.Join(", ", tools.Where(t => !Exists(t)));

            return (string.IsNullOrEmpty(missing), found, missing);
        }

        // Sequential processing avoids CPU/IO bottlenecks during video encoding.
        public async Task<SummaryStats> ProcessBatchAsync(
            System.Collections.Generic.List<string> files, string outputDir,
            bool keepOriginal, bool overwrite,
            IProgress<LogInfo> progress, CancellationToken token)
        {
            var summary = new SummaryStats { Total = files.Count };

            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();

                string fileName  = Path.GetFileName(file);
                string baseName  = Path.GetFileNameWithoutExtension(file);
                string tmpMkv    = Path.Combine(outputDir, $"{baseName}.mkv");
                string outputMp4 = Path.Combine(outputDir, $"{baseName}.mp4");

                if (!overwrite && File.Exists(outputMp4))
                {
                    summary.Skipped++;
                    ReportProgress(progress, fileName, "SKIPPED");
                    continue;
                }

                ReportProgress(progress, fileName, "CONVERTING... (0%)");

                // Callback from ConvertFileAsync; fires on background thread so use IProgress to marshal to UI.
                void OnPercent(int pct) => progress?.Report(new LogInfo { Src = fileName, Status = $"CONVERTING... ({pct}%)" });

                bool success = await ConvertFileAsync(file, tmpMkv, outputMp4, OnPercent, token).ConfigureAwait(false);

                if (File.Exists(tmpMkv)) File.Delete(tmpMkv);
                if (success && !keepOriginal && File.Exists(file)) File.Delete(file);

                if (success) summary.Success++; else summary.Fail++;
                ReportProgress(progress, fileName, success ? "COMPLETED" : "FAILED");
            }

            return summary;
        }

        // Phase 1 (mkvmerge) does the heavy TS→MKV remux and owns all visible progress (0–99%).
        // Phase 2 (ffmpeg -c copy) is near-instant box-swap; runs silently.
        private async Task<bool> ConvertFileAsync(
            string inputFile, string tmpMkv, string outputMp4,
            Action<int> onPercent, CancellationToken token)
        {
            bool mkvOk = await ProcessHelper.RunCommandAsync(
                $"mkvmerge -o \"{tmpMkv}\" \"{inputFile}\"",
                line =>
                {
                    var m = Regex.Match(line, @"Progress: (\d+)%");
                    if (m.Success) onPercent(Math.Min(99, int.Parse(m.Groups[1].Value)));
                }, token).ConfigureAwait(false);

            if (!mkvOk) return false;

            bool converted = await ProcessHelper.RunCommandAsync(
                $"ffmpeg -y -i \"{tmpMkv}\" -c copy \"{outputMp4}\"", null, token).ConfigureAwait(false);

            return converted && File.Exists(outputMp4);
        }

        private void ReportProgress(IProgress<LogInfo> progress, string src, string status)
        {
            progress?.Report(new LogInfo { Src = src, Status = status });
        }
    }
}
