# TuneSlice

TuneSlice is a desktop app built with Avalonia UI and .NET that slices WAV or MP4 files into overlapping segments.

## What it does
- Load a WAV or MP4 file.
- Set the interval (seconds) between slice starts.
- Set the slice length (seconds).
- Generate sequential slices such as 0-10, 5-15, 10-20, etc.

## Project layout
```
TuneSlice.sln
src/
  TuneSlice.App/
    TuneSlice.App.csproj
    App.axaml
    App.axaml.cs
    Program.cs
    Models/
    ViewModels/
    Views/
```

## Running (when .NET SDK is installed)
```bash
dotnet restore
dotnet run --project src/TuneSlice.App/TuneSlice.App.csproj
```

## MP4 support
MP4 slicing uses `ffmpeg`. Ensure it is installed and available on PATH.
- Enable **MP4: Re-encode for exact cut lengths** for precise durations (slower, re-encodes).
- Disable it to use keyframe-based stream copy (faster, cuts may run longer than requested).

## Using the app
1. Click **Load File** and choose a `.wav` or `.mp4` file.
2. Enter **Interval (seconds)** and **Length (seconds)**.
3. (Optional) Click **Choose Folder** to pick an output location. If you skip this, the slices are saved next to the source file.
4. Click **Slice Audio** to generate the segments.

## Example
If interval = 5 and length = 10, TuneSlice creates:
- 0-10
- 5-15
- 10-20

## Output filenames
Slices are named with their start/end times:
`Song_000000000_000010000.wav` or `Song_000000000_000010000.mp4` (HHMMSSmmm format)
