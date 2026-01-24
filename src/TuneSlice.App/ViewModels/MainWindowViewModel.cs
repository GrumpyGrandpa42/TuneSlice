using System;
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
    private string _intervalSeconds = "5";
    private string _segmentLengthSeconds = "10";
    private string _outputFolderDisplay = DefaultOutputLabel;
    private string? _outputFolderPath;
    private string _status = string.Empty;

    public MainWindowViewModel()
    {
        LoadAudioCommand = new RelayCommand(async () => await LoadAudioAsync());
        ChooseOutputFolderCommand = new RelayCommand(async () => await ChooseOutputFolderAsync());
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
    public RelayCommand SliceCommand { get; }

    private async Task LoadAudioAsync()
    {
        var path = await PickFileAsync("Select WAV file", new[] { "wav" });
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        _audioFilePath = path;
        AudioFileName = Path.GetFileName(path);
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
            Status = "Load a WAV file first.";
            return;
        }

        if (!TryParsePositiveSeconds(IntervalSeconds, out var intervalSeconds))
        {
            Status = "Enter a valid interval (seconds).";
            return;
        }

        if (!TryParsePositiveSeconds(SegmentLengthSeconds, out var lengthSeconds))
        {
            Status = "Enter a valid length (seconds).";
            return;
        }

        var outputFolder = _outputFolderPath ?? Path.GetDirectoryName(_audioFilePath) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(outputFolder))
        {
            Status = "Unable to determine output folder.";
            return;
        }

        Directory.CreateDirectory(outputFolder);

        try
        {
            using var reader = new WaveFileReader(_audioFilePath);
            var totalSeconds = reader.TotalTime.TotalSeconds;
            if (totalSeconds <= 0)
            {
                Status = "Audio file has no duration.";
                return;
            }

            var maxStart = totalSeconds - lengthSeconds;
            if (maxStart < 0)
            {
                Status = "Audio is shorter than the requested length.";
                return;
            }

            var count = 0;
            for (var start = 0.0; start <= maxStart + 0.0001; start += intervalSeconds)
            {
                var end = start + lengthSeconds;
                var outputPath = BuildOutputPath(_audioFilePath, outputFolder, start, end);
                WriteSegment(reader, start, lengthSeconds, outputPath);
                count++;
            }

            Status = $"Created {count} slices in {outputFolder}.";
        }
        catch (Exception ex)
        {
            Status = $"Slice failed: {ex.Message}";
        }

        await Task.CompletedTask;
    }

    private static bool TryParsePositiveSeconds(string input, out double seconds)
    {
        if (double.TryParse(input, out seconds) && seconds > 0)
        {
            return true;
        }

        seconds = 0;
        return false;
    }

    private static string BuildOutputPath(string sourcePath, string outputFolder, double startSeconds, double endSeconds)
    {
        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        var startLabel = FormatFileTime(TimeSpan.FromSeconds(startSeconds));
        var endLabel = FormatFileTime(TimeSpan.FromSeconds(endSeconds));
        var fileName = $"{baseName}_{startLabel}_{endLabel}.wav";
        return Path.Combine(outputFolder, fileName);
    }

    private static string FormatFileTime(TimeSpan time)
    {
        return $"{(int)time.TotalHours:00}{time.Minutes:00}{time.Seconds:00}{time.Milliseconds:000}";
    }

    private static void WriteSegment(WaveFileReader reader, double startSeconds, double lengthSeconds, string outputPath)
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
