using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using NAudio.Wave;
using TuneSlice.App.Utils;

namespace TuneSlice.App.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private const string DefaultOutputLabel = "Same as source";
    private string _audioFileName = "No audio loaded";
    private string? _audioFilePath;
    private string _intervalSeconds = "00:05";
    private string _segmentLengthSeconds = "00:10";
    private string _startSeconds = "00:00";
    private string _endSeconds = string.Empty;
    private bool _useAccurateMp4Slicing = true;
    private string _outputFolderDisplay = DefaultOutputLabel;
    private string? _outputFolderPath;
    private string _status = string.Empty;

    public MainWindowViewModel()
    {
        LoadAudioCommand = new RelayCommand(async () => await LoadAudioAsync());
        ChooseOutputFolderCommand = new RelayCommand(async () => await ChooseOutputFolderAsync());
        RestoreFullLengthCommand = new RelayCommand(async () => await RestoreFullLengthAsync());
        SliceCommand = new RelayCommand(async () => await SliceAsync());
    }

    public string AudioFileName
    {
        get => _audioFileName;
        private set => SetProperty(ref _audioFileName, value);
    }

    public string IntervalSeconds
    {
        get => _intervalSeconds;
        set => SetProperty(ref _intervalSeconds, value);
    }

    public string SegmentLengthSeconds
    {
        get => _segmentLengthSeconds;
        set => SetProperty(ref _segmentLengthSeconds, value);
    }

    public string StartSeconds
    {
        get => _startSeconds;
        set => SetProperty(ref _startSeconds, value);
    }

    public string EndSeconds
    {
        get => _endSeconds;
        set => SetProperty(ref _endSeconds, value);
    }

    public bool UseAccurateMp4Slicing
    {
        get => _useAccurateMp4Slicing;
        set => SetProperty(ref _useAccurateMp4Slicing, value);
    }

    public string OutputFolderDisplay
    {
        get => _outputFolderDisplay;
        private set => SetProperty(ref _outputFolderDisplay, value);
    }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public RelayCommand LoadAudioCommand { get; }
    public RelayCommand ChooseOutputFolderCommand { get; }
    public RelayCommand RestoreFullLengthCommand { get; }
    public RelayCommand SliceCommand { get; }

    private async Task LoadAudioAsync()
    {
        var path = await PickFileAsync("Select audio or video file", new[] { "wav", "mp4" });
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        _audioFilePath = path;
        AudioFileName = Path.GetFileName(path);

        try
        {
            using var reader = OpenAudioReader(_audioFilePath);
            StartSeconds = "00:00";
            EndSeconds = FormatMinutesSeconds(reader.TotalTime.TotalSeconds);
        }
        catch (Exception ex)
        {
            EndSeconds = string.Empty;
            Status = $"Audio loaded, but failed to read duration: {ex.Message}";
            return;
        }

        Status = "Audio loaded.";
    }

    private async Task ChooseOutputFolderAsync()
    {
        var folder = await PickFolderAsync("Select output folder");
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        _outputFolderPath = folder;
        OutputFolderDisplay = folder;
        Status = "Output folder set.";
    }

    private async Task SliceAsync()
    {
        if (string.IsNullOrWhiteSpace(_audioFilePath) || !File.Exists(_audioFilePath))
        {
            Status = "Load a WAV or MP4 file first.";
            return;
        }

        if (!TryParsePositiveDuration(IntervalSeconds, out var intervalSeconds))
        {
            Status = "Enter a valid interval (mm:ss).";
            return;
        }

        if (!TryParsePositiveDuration(SegmentLengthSeconds, out var lengthSeconds))
        {
            Status = "Enter a valid length (mm:ss).";
            return;
        }

        if (!TryParseNonNegativeDuration(StartSeconds, out var startSeconds))
        {
            Status = "Enter a valid start time (mm:ss).";
            return;
        }

        var endSeconds = 0.0;
        if (!string.IsNullOrWhiteSpace(EndSeconds) && !TryParseNonNegativeDuration(EndSeconds, out endSeconds))
        {
            Status = "Enter a valid end time (mm:ss).";
            return;
        }

        IntervalSeconds = FormatMinutesSeconds(intervalSeconds);
        SegmentLengthSeconds = FormatMinutesSeconds(lengthSeconds);
        StartSeconds = FormatMinutesSeconds(startSeconds);
        if (!string.IsNullOrWhiteSpace(EndSeconds))
        {
            EndSeconds = FormatMinutesSeconds(endSeconds);
        }

        var outputFolder = _outputFolderPath ?? Path.GetDirectoryName(_audioFilePath) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(outputFolder))
        {
            Status = "Unable to determine output folder.";
            return;
        }

        Directory.CreateDirectory(outputFolder);

        var extension = Path.GetExtension(_audioFilePath).ToLowerInvariant();
        try
        {
            double totalSeconds;
            using (var durationReader = OpenAudioReader(_audioFilePath))
            {
                totalSeconds = durationReader.TotalTime.TotalSeconds;
            }

            if (totalSeconds <= 0)
            {
                Status = "Audio file has no duration.";
                return;
            }

            if (endSeconds <= 0)
            {
                endSeconds = totalSeconds;
            }

            if (startSeconds >= endSeconds)
            {
                Status = "Start must be before end.";
                return;
            }

            if (endSeconds > totalSeconds)
            {
                Status = "End exceeds audio duration.";
                return;
            }

            var maxStart = endSeconds - lengthSeconds;
            if (maxStart < 0)
            {
                Status = "Audio is shorter than the requested length.";
                return;
            }

            var count = 0;
            if (extension == ".mp4")
            {
                for (var start = startSeconds; start <= maxStart + 0.0001; start += intervalSeconds)
                {
                    var end = start + lengthSeconds;
                    var outputPath = BuildOutputPath(_audioFilePath, outputFolder, start, end);
                    var (ok, error) = await SliceMp4Async(_audioFilePath, outputPath, start, end, UseAccurateMp4Slicing);
                    if (!ok)
                    {
                        Status = string.IsNullOrWhiteSpace(error)
                            ? "MP4 slice failed. Ensure ffmpeg is installed and on PATH."
                            : $"MP4 slice failed: {error}";
                        return;
                    }

                    count++;
                }
            }
            else
            {
                using var reader = OpenAudioReader(_audioFilePath);
                for (var start = startSeconds; start <= maxStart + 0.0001; start += intervalSeconds)
                {
                    var end = start + lengthSeconds;
                    var outputPath = BuildOutputPath(_audioFilePath, outputFolder, start, end);
                    WriteSegment(reader, start, lengthSeconds, outputPath);
                    count++;
                }
            }

            Status = $"Created {count} slices in {outputFolder}.";
        }
        catch (Exception ex)
        {
            Status = $"Slice failed: {ex.Message}";
        }

        await Task.CompletedTask;
    }

    private async Task RestoreFullLengthAsync()
    {
        if (string.IsNullOrWhiteSpace(_audioFilePath) || !File.Exists(_audioFilePath))
        {
            Status = "Load a WAV or MP4 file first.";
            return;
        }

        try
        {
            using var reader = OpenAudioReader(_audioFilePath);
            StartSeconds = "00:00";
            EndSeconds = FormatMinutesSeconds(reader.TotalTime.TotalSeconds);
            Status = "Start/end reset to full length.";
        }
        catch (Exception ex)
        {
            Status = $"Failed to read duration: {ex.Message}";
        }

        await Task.CompletedTask;
    }

    private static bool TryParsePositiveDuration(string input, out double seconds)
    {
        if (TryParseMinutesSeconds(input, out seconds) && seconds > 0)
        {
            return true;
        }

        seconds = 0;
        return false;
    }

    private static bool TryParseNonNegativeDuration(string input, out double seconds)
    {
        if (TryParseMinutesSeconds(input, out seconds) && seconds >= 0)
        {
            return true;
        }

        seconds = 0;
        return false;
    }

    private static bool TryParseMinutesSeconds(string input, out double seconds)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            seconds = 0;
            return false;
        }

        var trimmed = input.Trim();
        if (trimmed.Contains(':'))
        {
            var parts = trimmed.Split(':');
            if (parts.Length < 2 || parts.Length > 3)
            {
                seconds = 0;
                return false;
            }

            var offset = parts.Length == 3 ? 1 : 0;
            var hours = 0;
            if (offset == 1)
            {
                if (!int.TryParse(parts[0], out hours) || hours < 0)
                {
                    seconds = 0;
                    return false;
                }
            }

            if (!int.TryParse(parts[offset], out var minutes) || minutes < 0)
            {
                seconds = 0;
                return false;
            }

            if (!double.TryParse(parts[offset + 1], out var secs) || secs < 0 || secs >= 60)
            {
                seconds = 0;
                return false;
            }

            seconds = hours * 3600 + minutes * 60 + secs;
            return true;
        }

        if (double.TryParse(trimmed, out seconds))
        {
            return true;
        }

        seconds = 0;
        return false;
    }

    private static string FormatMinutesSeconds(double seconds)
    {
        if (seconds <= 0)
        {
            return "00:00";
        }

        var totalSeconds = (int)Math.Round(seconds, MidpointRounding.AwayFromZero);
        var hours = totalSeconds / 3600;
        var minutes = (totalSeconds % 3600) / 60;
        var secs = totalSeconds % 60;
        return hours > 0
            ? $"{hours:00}:{minutes:00}:{secs:00}"
            : $"{minutes:00}:{secs:00}";
    }

    private static string BuildOutputPath(string sourcePath, string outputFolder, double startSeconds, double endSeconds)
    {
        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        var startLabel = FormatFileTime(TimeSpan.FromSeconds(startSeconds));
        var endLabel = FormatFileTime(TimeSpan.FromSeconds(endSeconds));
        var extension = Path.GetExtension(sourcePath);
        if (string.IsNullOrWhiteSpace(extension))
        {
            extension = ".wav";
        }

        var fileName = $"{baseName}_{startLabel}_{endLabel}{extension}";
        return Path.Combine(outputFolder, fileName);
    }

    private static string FormatFileTime(TimeSpan time)
    {
        return $"{(int)time.TotalHours:00}{time.Minutes:00}{time.Seconds:00}{time.Milliseconds:000}";
    }

    private static string FormatFfmpegTimestamp(double seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000}";
    }

    private static void WriteSegment(WaveStream reader, double startSeconds, double lengthSeconds, string outputPath)
    {
        var bytesPerSecond = reader.WaveFormat.AverageBytesPerSecond;
        var blockAlign = reader.WaveFormat.BlockAlign;
        var startBytes = (long)Math.Round(startSeconds * bytesPerSecond);
        var lengthBytes = (long)Math.Round(lengthSeconds * bytesPerSecond);

        startBytes -= startBytes % blockAlign;
        lengthBytes -= lengthBytes % blockAlign;

        if (lengthBytes <= 0)
        {
            return;
        }

        if (startBytes >= reader.Length)
        {
            return;
        }

        var availableBytes = reader.Length - startBytes;
        if (lengthBytes > availableBytes)
        {
            lengthBytes = availableBytes - (availableBytes % blockAlign);
        }

        if (lengthBytes <= 0)
        {
            return;
        }

        reader.Position = startBytes;
        using var writer = new WaveFileWriter(outputPath, reader.WaveFormat);
        var buffer = new byte[64 * 1024];
        var remaining = lengthBytes;

        while (remaining > 0)
        {
            var toRead = (int)Math.Min(buffer.Length, remaining);
            var read = reader.Read(buffer, 0, toRead);
            if (read == 0)
            {
                break;
            }

            writer.Write(buffer, 0, read);
            remaining -= read;
        }
    }

    private static async Task<(bool ok, string? error)> SliceMp4Async(
        string sourcePath,
        string outputPath,
        double startSeconds,
        double endSeconds,
        bool useAccurateSlicing)
    {
        var start = FormatFfmpegTimestamp(startSeconds);
        var durationSeconds = endSeconds - startSeconds;
        if (durationSeconds <= 0)
        {
            return (false, "Invalid segment duration.");
        }

        var duration = FormatFfmpegTimestamp(durationSeconds);
        var arguments = useAccurateSlicing
            // Re-encode for accurate, frame-level cuts.
            ? $"-y -i \"{sourcePath}\" -ss {start} -t {duration} -c:v libx264 -c:a aac -movflags +faststart \"{outputPath}\""
            // Stream copy keeps original codecs but cuts at keyframes.
            : $"-y -ss {start} -i \"{sourcePath}\" -t {duration} -c copy -movflags +faststart \"{outputPath}\"";
        var startInfo = new ProcessStartInfo
        {
            FileName = "ffmpeg",
            Arguments = arguments,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return (false, "Unable to start ffmpeg.");
            }

            var errorText = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode == 0)
            {
                return (true, null);
            }

            var message = errorText?.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            return (false, message);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static WaveStream OpenAudioReader(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension == ".wav"
            ? new WaveFileReader(path)
            : new MediaFoundationReader(path);
    }

    private async Task<string?> PickFileAsync(string title, string[] extensions)
    {
        var window = GetMainWindow();
        if (window?.StorageProvider is null)
        {
            Status = "Unable to open file picker.";
            return null;
        }

        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(title)
                {
                    Patterns = extensions.Select(ext => $"*.{ext}").ToArray()
                }
            }
        });

        return files.FirstOrDefault()?.Path.LocalPath;
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        var window = GetMainWindow();
        if (window?.StorageProvider is null)
        {
            Status = "Unable to open folder picker.";
            return null;
        }

        var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });

        return folders.FirstOrDefault()?.Path.LocalPath;
    }

    private static Window? GetMainWindow()
    {
        return (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
    }
}
