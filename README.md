# NAudio Visualizer

NAudio Visualizer is a real-time audio visualizer built on NAudio for capture and SkiaSharp for drawing. `AudioCaptureService` captures frames from an input device, which can be buffered in an `AudioBuffer`, and `WaveformService`, `SpectrumAnalyzer`, and `SpectrogramAnalyzer` turn those samples into waveform, spectrum, and spectrogram data. `MidiInputService` accepts MIDI input, and `AsciiSpectrumRenderer` draws spectra as text. An event bus, a cache, and a configuration layer (`ServiceContainer`, `ConfigurationManager`) connect the pieces, and the project ships as both a Windows Forms app and a NuGet library.

## Requirements

- .NET 10 SDK, version pinned in `global.json` (`10.0.100`, `rollForward: latestMinor`)
- Windows for audio capture (WASAPI/WaveIn) and MIDI input; the library targets `net10.0-windows` and only compiles elsewhere because `EnableWindowsTargeting` is set
- An audio input device, if you run live capture

## Table of Contents

- [Getting Started](#getting-started)
- [Render a WAV File to PNG (no audio device)](#render-a-wav-file-to-png-no-audio-device)
- [PathUtility](#pathutility)
- [PathUtilityValidation](#pathutilityvalidation)
- [PerformanceProfiler](#performanceprofiler)
- [StringUtility](#stringutility)
- [DateTimeUtility](#datetimeutility)
- [AudioDeviceExtensions](#audiodeviceextensions)
- [ValidationUtility](#validationutility)
- [WaveformDataExtensions](#waveformdataextensions)
- [WaveformData](#waveformdata)
- [ValidationAndStringUtilityTests](#validationandstringutilitytests)
- [AudioBufferAndEventBusTests](#audiobufferandeventbustests)
- [WaveformServiceBenchmarks](#waveformservicebenchmarks)
- [FftBenchmarks](#fftbenchmarks)
- [MathUtility](#mathutility)
- [MathUtilityTests](#mathutilitytests)
- [EventPublisher](#eventpublisher)
- [WaveformServiceTests](#waveformservicetests)
- [AudioSessionRepository](#audiosessionrepository)
- [VstPluginInfo](#vstplugininfo)
- [VisualizationDataRepository](#visualizationdatarepository)
- [FrequencyBands](#frequencybands)
- [FileSystemUtility](#filesystemutility)
- [EventBus Extensions](#eventbus-extensions)
- [CacheStatistics](#cachestatistics)
- [Event Catalog](#event-catalog)
- [Constants](#constants)
- [Logger](#logger)
- [ILogger and LoggerExtensions](#ilogger-and-loggerextensions)
- [AudioProcessingWorker](#audioprocessingworker)
- [VisualizerTheme](#visualizertheme)
- [GradientStop](#gradientstop)
- [AudioBuffer](#audiobuffer)
- [AudioDataConverter](#audiodataconverter)
- [ProcessingTask](#processingtask)
- [ColorUtility](#colorutility)
- [MidiInputService](#midiinputservice)
- [AudioCaptureService](#audiocaptureservice)
- [ServiceContainer](#servicecontainer)
- [ConfigurationManager](#configurationmanager)
- [CacheManager](#cachemanager)
- [EventBus](#eventbus)
- [SpectrogramAnalyzer](#spectrogramanalyzer)
- [WaveformService](#waveformservice)
- [SpectrumAnalyzer](#spectrumanalyzer)
- [Validation Helpers](#validation-helpers)
- [JSON Serialization Helpers](#json-serialization-helpers)
- [VST Plugin Model](#vst-plugin-model)
- [Exceptions](#exceptions)
- [VisualizationData (base class)](#visualizationdata-base-class)
- [SpectrogramData](#spectrogramdata)
- [SpectrumData](#spectrumdata)
- [MidiNoteEvent](#midinoteevent)
- [ColorScheme](#colorscheme)
- [AudioFrame](#audioframe)
- [AudioDevice](#audiodevice)
- [VisualizationSettings](#visualizationsettings)
- [License](#license)

## Getting Started

This console example captures mono audio from the first input device, pushes each captured frame into an `AudioBuffer`, runs `SpectrumAnalyzer` every 100 ms to print the dominant frequency, and stops cleanly when you press a key.

### Requirements

- .NET 10 SDK
- Target framework `net10.0-windows` (NAudio's `WaveInEvent` capture is Windows-only; the library builds elsewhere but capture only runs on Windows)
- An audio input device

### Install

From NuGet:

```bash
dotnet new console -n AudioDemo -f net10.0-windows
cd AudioDemo
dotnet add package naudio-visualizer
```

Or, from a local clone, reference the project directly:

```bash
dotnet add reference path/to/naudio-visualizer/naudio-visualizer.csproj
```

The generated `.csproj` must target `net10.0-windows`:

```xml
<PropertyGroup>
  <OutputType>Exe</OutputType>
  <TargetFramework>net10.0-windows</TargetFramework>
  <ImplicitUsings>enable</ImplicitUsings>
  <Nullable>enable</Nullable>
</PropertyGroup>
```

### Example

Replace `Program.cs` with the following and run `dotnet run`:

```csharp
using NAudioVisualizer.Constants;
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Services;

const int sampleRate = AudioConstants.SAMPLE_RATE_48000;
const int fftSize = AudioConstants.DEFAULT_FFT_SIZE;

// Ring buffer sized to one FFT window, so Peek returns the newest fftSize samples.
var buffer = new AudioBuffer(capacity: fftSize, sampleRate: sampleRate, channelCount: 1);
var analyzer = new SpectrumAnalyzer();

using var capture = new AudioCaptureService();

capture.DeviceStatusChanged += (_, args) =>
{
    Console.WriteLine($"Device available: {args.IsAvailable}");

    if (args.Exception is not null)
    {
        Console.WriteLine(args.Exception.Message);
    }
};

capture.FrameCaptured += (_, args) =>
{
    if (args.Frame is not null)
    {
        buffer.Write(args.Frame.Samples);
    }
};

var devices = capture.GetAvailableDevices();

if (devices.Count == 0)
{
    Console.WriteLine("No audio input devices found.");
    return;
}

capture.Initialize(deviceIndex: devices[0].DeviceIndex, sampleRate: sampleRate, channelCount: 1);
await capture.StartRecordingAsync();

using var cts = new CancellationTokenSource();
var printing = PrintDominantFrequencyAsync(cts.Token);

Console.WriteLine("Press any key to stop...");
Console.ReadKey(intercept: true);

cts.Cancel();
await printing;
await capture.StopRecordingAsync();

async Task PrintDominantFrequencyAsync(CancellationToken token)
{
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));

    try
    {
        while (await timer.WaitForNextTickAsync(token))
        {
            if (buffer.Count < fftSize)
            {
                continue;
            }

            var frame = new AudioFrame(buffer.Peek(fftSize), channelCount: 1, sampleRate, frameIndex: 0);
            var spectrum = analyzer.AnalyzeSpectrum(frame, fftSize);
            float dominant = analyzer.FindDominantFrequency(spectrum);

            Console.WriteLine($"Dominant frequency: {dominant:F1} Hz");
        }
    }
    catch (OperationCanceledException)
    {
        // Expected when a key is pressed and cts is cancelled.
    }
}
```

`AudioCaptureService` raises `FrameCaptured` on the capture thread with each chunk of samples, so the handler only writes to the buffer. The timer loop reads the newest window and analyzes it on the thread pool. Pressing a key cancels the loop, then `StopRecordingAsync()` stops the device, and `using` disposes the service.

## Render a WAV File to PNG (no audio device)

This example reads a WAV file with NAudio's `AudioFileReader`, builds a waveform with `WaveformService` and a spectrum with `SpectrumAnalyzer`, and draws both with SkiaSharp into `waveform.png` and `spectrum.png`. It never opens an audio device, so it runs on machines without a sound card.

The library has no `WaveformRenderer` type. The waveform is drawn directly with SkiaSharp from the `WaveformService` output.

### Requirements

- .NET 10 SDK, target `net10.0-windows` (same as the rest of the library)
- NAudio **2.2.1** (`NAudio` package)
- SkiaSharp **2.88.9** (`SkiaSharp` package)

These are the versions pinned in `naudio-visualizer.csproj`. If you reference them directly, use the same versions to avoid conflicts. On Linux or macOS, also reference `SkiaSharp.NativeAssets.Linux` or `SkiaSharp.NativeAssets.macOS` at 2.88.9, because the native SkiaSharp library is not pulled in automatically there. Windows needs no extra package.

### Setup

```bash
dotnet new console -n RenderAudio -f net10.0-windows
cd RenderAudio
dotnet add package naudio-visualizer
dotnet add package NAudio --version 2.2.1
dotnet add package SkiaSharp --version 2.88.9
```

From a local clone, replace the `naudio-visualizer` line with `dotnet add reference path/to/naudio-visualizer/naudio-visualizer.csproj`.

### Example

Replace `Program.cs` with the following, then run `dotnet run -- path/to/input.wav`:

```csharp
using NAudio.Wave;
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Services;
using SkiaSharp;

if (args.Length != 1)
{
    Console.WriteLine("Usage: RenderAudio <input.wav>");
    return;
}

const int width = 1200;
const int height = 300;
const int fftSize = 2048;

using var reader = new AudioFileReader(args[0]);
int sampleRate = reader.WaveFormat.SampleRate;
float[] samples = ReadMono(reader);

if (samples.Length == 0)
{
    Console.WriteLine("The file contains no audio samples.");
    return;
}

// Waveform: keep every sample (downsamplingFactor 1), then take min/max per pixel column
// so short peaks are not averaged away.
var waveformService = new WaveformService();
var fullFrame = new AudioFrame(samples, channelCount: 1, sampleRate, frameIndex: 0);
WaveformData waveform = waveformService.GenerateWaveform(fullFrame, downsamplingFactor: 1);
var columns = waveformService.DownsampleMinMax(waveform.GetData(), width);

using (var surface = SKSurface.Create(new SKImageInfo(width, height)))
{
    SKCanvas canvas = surface.Canvas;
    canvas.Clear(SKColors.Black);

    using var paint = new SKPaint { Color = SKColors.LimeGreen, StrokeWidth = 1, IsAntialias = false };
    float middle = height / 2f;

    for (int x = 0; x < columns.Length; x++)
    {
        var (min, max) = columns[x];
        canvas.DrawLine(x, middle - max * middle, x, middle - min * middle, paint);
    }

    SavePng(surface, "waveform.png");
}

// Spectrum: one Hann-windowed FFT of fftSize samples taken from the middle of the file.
var analyzer = new SpectrumAnalyzer();
int start = Math.Max(0, (samples.Length - fftSize) / 2);
float[] window = samples.Skip(start).Take(fftSize).ToArray();
var windowFrame = new AudioFrame(window, channelCount: 1, sampleRate, frameIndex: 0);
SpectrumData spectrum = analyzer.AnalyzeSpectrum(windowFrame, fftSize);
analyzer.NormalizeSpectrum(spectrum);
float[] bins = spectrum.GetData();

using (var surface = SKSurface.Create(new SKImageInfo(width, height)))
{
    SKCanvas canvas = surface.Canvas;
    canvas.Clear(SKColors.Black);

    using var paint = new SKPaint { Color = SKColors.DeepSkyBlue, Style = SKPaintStyle.Fill };
    float barWidth = (float)width / bins.Length;

    for (int i = 0; i < bins.Length; i++)
    {
        float barHeight = bins[i] * height;
        canvas.DrawRect(i * barWidth, height - barHeight, barWidth, barHeight, paint);
    }

    SavePng(surface, "spectrum.png");
}

Console.WriteLine($"Wrote waveform.png and spectrum.png ({samples.Length} samples at {sampleRate} Hz).");

// Mixes interleaved channels down to mono so both analyzers get one channel.
static float[] ReadMono(AudioFileReader reader)
{
    int channels = reader.WaveFormat.Channels;
    var buffer = new float[reader.WaveFormat.SampleRate * channels];
    var mono = new List<float>();
    int read;

    while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
    {
        for (int i = 0; i + channels <= read; i += channels)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++)
            {
                sum += buffer[i + c];
            }

            mono.Add(sum / channels);
        }
    }

    return mono.ToArray();
}

static void SavePng(SKSurface surface, string path)
{
    using SKImage image = surface.Snapshot();
    using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
    using FileStream output = File.Create(path);
    data.SaveTo(output);
}
```

### Expected output

The console prints one line, for a 3-second, 44.1 kHz file:

```
Wrote waveform.png and spectrum.png (132300 samples at 44100 Hz).
```

Both PNGs are 1200 × 300 with a black background.

- **`waveform.png`**: green vertical lines centred on y = 150, one per pixel column. Each column spans the minimum and maximum sample in its slice of the file. A 220 Hz tone at half amplitude appears as a band that fills about half the height. A louder section, such as a 1 kHz burst from 1 s to 2 s, shows as a taller block.
- **`spectrum.png`**: blue bars rising from the bottom edge. The x-axis is linear from 0 Hz to 22,050 Hz (Nyquist for 44.1 kHz), so each bar is about 21.5 Hz wide. Bar height is normalized so the strongest bin reaches the top. For the test tone above, two tall peaks sit at the left edge, near 220 Hz and 1 kHz, and the rest of the plot stays near zero. The analysis uses one window from the middle of the file.

## PathUtility

`PathUtility` is a utility class for managing file paths and directories. It provides static methods for path normalization, validation, and manipulation, as well as directory operations and file existence checks.

### Usage Example

```csharp
using Utilities;

// Normalize a path
string normalizedPath = PathUtility.NormalizePath("C:/some/path");

// Combine paths
string combinedPath = PathUtility.Combine("C:/base", "subdir", "file.txt");

// Get absolute path
string absolutePath = PathUtility.GetAbsolutePath("relative/path");

// Get relative path
string relativePath = PathUtility.GetRelativePath("C:/base", "C:/base/subdir/file.txt");

// Ensure trailing path separator
string ensuredPath = PathUtility.EnsureTrailingSeparator("C:/some/path");

// Remove trailing path separator
string removedPath = PathUtility.RemoveTrailingSeparator("C:/some/path/");

// Check if path is absolute or relative
bool isAbsolute = PathUtility.IsAbsolute("C:/some/path");
bool isRelative = PathUtility.IsRelative("relative/path");

// Get files recursively
string[] files = PathUtility.GetFilesRecursive("C:/some/directory");

// Check if path exists
bool exists = PathUtility.IsValidPath("C:/some/existing/path");

// Get directory size
long size = PathUtility.GetDirectorySize("C:/some/directory");

// Generate unique file name
string uniqueName = PathUtility.GenerateUniqueFileName("C:/some/existing/file.txt");

// Get application directory
string appDir = PathUtility.GetApplicationDirectory();

// Get application data directory
string appDataDir = PathUtility.GetApplicationDataDirectory();

// Get logs directory
string logsDir = PathUtility.GetLogsDirectory();

// Get temp directory
string tempDir = PathUtility.GetTempDirectory();
```

## PathUtilityValidation

`PathUtilityValidation` provides validation helpers for PathUtility operations. Each method validates a specific PathUtility function and returns a list of validation problems (empty if valid).

### Public Methods

- `ValidateNormalizePath(string? path)` - Validates path normalization edge cases (null, empty, backslash conversion)
- `ValidateCombine(IEnumerable<string> segments)` - Validates path combination operations (null, empty, valid segments)
- `ValidateGetAbsolutePath(string relativePath)` - Validates absolute path conversion (null, empty, valid relative path)
- `ValidateGetRelativePath(string fromPath, string toPath)` - Validates relative path calculation (null/empty inputs, valid paths)
- `ValidateEnsureTrailingSeparator(string? path)` - Validates trailing separator addition (null, empty, add/preserve separator)
- `ValidateRemoveTrailingSeparator(string? path)` - Validates trailing separator removal (null, empty, remove/preserve separator)
- `ValidateIsAbsolute(string? path)` - Validates absolute path detection (null, empty, absolute/relative paths)
- `ValidateIsRelative(string? path)` - Validates relative path detection (null, empty, relative/absolute paths)
- `ValidateGetFilesRecursive(string? directoryPath)` - Validates recursive file enumeration (null, empty, non-existent directory)
- `ValidateGetApplicationDirectory()` - Validates application directory retrieval (non-empty, existing directory)
- `ValidateGetApplicationDataDirectory()` - Validates application data directory retrieval (non-empty, existing, contains "NAudioVisualizer")
- `ValidateGetLogsDirectory()` - Validates logs directory retrieval (non-empty, existing, contains "logs")
- `ValidateGetTempDirectory()` - Validates temp directory retrieval (non-empty, existing, contains "temp")
- `ValidateIsValidPath(string? path)` - Validates path validity checking (null, empty, valid path)
- `ValidateGetDirectorySize(string? directoryPath)` - Validates directory size calculation (null, empty, non-existent, valid directory)
- `ValidateGenerateUniqueFileName(string filePath)` - Validates unique filename generation (null, empty, non-existent/existing files)
- `IsValid(this IReadOnlyList<string>? problems)` - Extension method to check if validation passed (no problems)
- `EnsureValid(this IReadOnlyList<string>? problems)` - Extension method to throw ArgumentException if validation failed

### Usage Example

```csharp
using NAudioVisualizer.Utilities;

// Validate path normalization
var normalizeProblems = PathUtilityValidation.ValidateNormalizePath("C:\\Test\\File.txt");
if (normalizeProblems.IsValid())
{
    Console.WriteLine("Path normalization is valid");
}

// Validate path combination
var combineProblems = PathUtilityValidation.ValidateCombine(new[] { "folder", "subfolder", "file.txt" });
if (combineProblems.IsValid())
{
    Console.WriteLine("Path combination is valid");
}

// Validate absolute path conversion
var absoluteProblems = PathUtilityValidation.ValidateGetAbsolutePath("test.txt");
if (absoluteProblems.IsValid())
{
    Console.WriteLine("Absolute path conversion is valid");
}

// Using EnsureValid to throw on validation failure
try
{
    PathUtilityValidation.ValidateNormalizePath(null).EnsureValid();
}
catch (ArgumentException ex)
{
    Console.WriteLine($"Validation failed: {ex.Message}");
}
```

## PerformanceProfiler

`PerformanceProfiler` is a utility class for tracking and analyzing the execution time of operations. It provides comprehensive performance metrics including total, average, minimum, maximum, and median execution times, along with call counts. The profiler supports both manual timing with `RecordTime` and automatic timing using the disposable `TimingToken` pattern.


### Usage Example

```csharp
using NAudioVisualizer.Utilities;

// Create a profiler instance
var profiler = new PerformanceProfiler("AudioProcessingSession");

// Manual timing approach
profiler.RecordTime("AudioFileLoad", 150);
profiler.RecordTime("AudioFileLoad", 165);
profiler.RecordTime("AudioFileLoad", 142);

// Using the disposable TimingToken (recommended)
using (profiler.StartTimer("AudioProcessing"))
{
    // Simulate audio processing work
    await Task.Delay(200);
}

using (profiler.StartTimer("AudioFileSave"))
{
    // Simulate file saving work
    await Task.Delay(85);
}

// Retrieve performance metrics
Console.WriteLine(profiler.GetReport());

// Get specific metrics
int callCount = profiler.GetCallCount("AudioFileLoad");
double averageTime = profiler.GetAverageTime("AudioFileLoad");
long totalTime = profiler.GetTotalTime("AudioProcessing");
long minTime = profiler.GetMinTime("AudioFileLoad");
long maxTime = profiler.GetMaxTime("AudioFileLoad");
long medianTime = profiler.GetMedianTime("AudioFileLoad");

// Clear all recorded metrics
profiler.Clear();
```

## StringUtility

`StringUtility` is a utility class for string manipulation and formatting. It provides static methods for truncating strings, repeating text, padding strings to specific widths, case conversion, whitespace removal, and formatting numbers for human-readable display.



### Usage Example

```csharp
using NAudioVisualizer.Utilities;

// Truncate a string with ellipsis
string truncated = StringUtility.Truncate("This is a very long string that needs to be shortened", 20);
Console.WriteLine(truncated); // "This is a very lon..."

// Repeat a string multiple times
string repeated = StringUtility.Repeat("naudio-", 3);
Console.WriteLine(repeated); // "naudio-naudio-naudio-"

// Pad a string to center it
string centered = StringUtility.PadCenter("Hello", 11, '-');
Console.WriteLine(centered); // "---Hello----"

// Format bytes to human-readable format
string fileSize = StringUtility.FormatBytes(15728640); // 15MB
Console.WriteLine(fileSize);

// Format milliseconds to time string
string duration = StringUtility.FormatMilliseconds(150000); // "2m 30s"
Console.WriteLine(duration);

// Format large numbers with suffixes
string formattedNumber = StringUtility.FormatLargeNumber(1500000); // "1.5M"
Console.WriteLine(formattedNumber);

// Convert to title case
string titleCase = StringUtility.ToTitleCase("hello world");
Console.WriteLine(titleCase); // "Hello World"

// Convert to snake_case
string snakeCase = StringUtility.ToSnakeCase("HelloWorld");
Console.WriteLine(snakeCase); // "hello_world"

// Convert to camelCase
string camelCase = StringUtility.ToCamelCase("hello_world");
Console.WriteLine(camelCase); // "helloWorld");

// Remove whitespace from a string
string noWhitespace = StringUtility.RemoveWhitespace("Hello  World  Test");
Console.WriteLine(noWhitespace); // "HelloWorldTest");

// Check if string is alphanumeric
bool isAlphanumeric = StringUtility.IsAlphanumeric("Hello123");
Console.WriteLine(isAlphanumeric); // true

// Count occurrences of a substring
int count = StringUtility.CountOccurrences("hello hello world", "hello");
Console.WriteLine(count); // 2
```

## DateTimeUtility

`DateTimeUtility` provides a collection of static helpers for working with dates and times, including timestamp conversions, ISO‑8601 formatting, duration formatting, and common calendar calculations.

### Usage Example

```csharp
using NAudioVisualizer.Utilities;

// Current timestamp in milliseconds since the Unix epoch
long nowMs = DateTimeUtility.GetCurrentTimestampMs();

// Convert a timestamp back to a DateTime
DateTime now = DateTimeUtility.FromTimestampMs(nowMs);

// Format the DateTime as an ISO‑8601 string and parse it back
string iso = DateTimeUtility.ToIso8601(now);
DateTime parsed = DateTimeUtility.FromIso8601(iso);

// Format a TimeSpan as a human‑readable duration
string duration = DateTimeUtility.FormatDuration(TimeSpan.FromMinutes(2.5));

// Calendar calculations
int days = DateTimeUtility.DaysBetween(DateTime.Today, DateTime.Today.AddDays(10));
bool today = DateTimeUtility.IsToday(DateTime.Today);
bool past = DateTimeUtility.IsInPast(DateTime.UtcNow.AddHours(-1));
bool future = DateTimeUtility.IsInFuture(DateTime.UtcNow.AddHours(1));
string relative = DateTimeUtility.GetRelativeTime(DateTime.UtcNow.AddHours(-3));

// Start/end of periods
DateTime startDay = DateTimeUtility.GetStartOfDay(DateTime.Now);
DateTime endDay = DateTimeUtility.GetEndOfDay(DateTime.Now);
DateTime startWeek = DateTimeUtility.GetStartOfWeek(DateTime.Now);
DateTime startMonth = DateTimeUtility.GetStartOfMonth(DateTime.Now);
DateTime endMonth = DateTimeUtility.GetEndOfMonth(DateTime.Now);

// Additional helpers
int age = DateTimeUtility.CalculateAge(new DateTime(1990, 5, 15));
string dayName = DateTimeUtility.GetDayName(DateTime.Now);
bool leapYear = DateTimeUtility.IsLeapYear(2024);
```

## AudioDeviceExtensions

`AudioDeviceExtensions` provides extension methods for the `AudioDevice` class, offering convenient ways to query device properties and capabilities. These methods simplify common audio device operations such as checking supported sample rates, retrieving device metadata, and determining device availability.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Example: Querying audio device properties and capabilities
var audioDevices = AudioDevice.GetAvailableDevices();

foreach (var device in audioDevices)
{
    // Check if device is available
    bool isAvailable = device.IsAvailable();
    Console.WriteLine($"Device '{device.GetName()}' is {(isAvailable ? "available" : "unavailable")}");
    
    // Get basic device information
    Console.WriteLine($"  Manufacturer: {device.GetManufacturer()}");
    Console.WriteLine($"  Channels: {device.GetChannelCount()}");
    Console.WriteLine($"  Bit Depth: {device.GetBitDepth()} bits");
    Console.WriteLine($"  Default Sample Rate: {device.GetDefaultSampleRate()} Hz");
    
    // Check if device is the default system device
    bool isDefault = device.IsDefaultDevice();
    Console.WriteLine($"  Is Default Device: {isDefault}");
    
    // Get all supported sample rates
    var supportedSampleRates = device.GetSupportedSampleRates();
    Console.WriteLine($"  Supported Sample Rates: {string.Join(", ", supportedSampleRates)}");
    
    // Check if a specific sample rate is supported
    bool supports48kHz = device.IsSampleRateSupported(48000);
    Console.WriteLine($"  Supports 48kHz: {supports48kHz}");
    
    bool supports192kHz = device.IsSampleRateSupported(192000);
    Console.WriteLine($"  Supports 192kHz: {supports192kHz}");
    
    // Get device capabilities
    var capabilities = device.GetCapabilities();
    Console.WriteLine($"  Capabilities: {capabilities}");
}

// Example: Filtering devices by capabilities
var inputDevices = audioDevices.Where(d => d.GetCapabilities().HasFlag(DeviceCapabilities.Input));
Console.WriteLine($"Found {inputDevices.Count()} input devices");

// Example: Finding a device with specific requirements
var suitableDevice = audioDevices.FirstOrDefault(d => 
    d.IsAvailable() && 
    d.IsSampleRateSupported(44100) && 
    d.GetChannelCount() >= 2);
```

## ValidationUtility

`ValidationUtility` provides comprehensive validation methods for common audio processing parameters and data validation scenarios. It centralizes validation logic to ensure consistency across the application, with both boolean validation methods and exception-throwing variants for different use cases.

### Usage Example

```csharp
using NAudioVisualizer.Utilities;

// Validate audio processing parameters
bool isValidSampleRate = ValidationUtility.ValidateSampleRate(44100); // true
bool isValidFftSize = ValidationUtility.ValidateFftSize(1024); // true
bool isValidChannelCount = ValidationUtility.ValidateChannelCount(2); // true
bool isValidFps = ValidationUtility.ValidateFps(60); // true
bool isValidFrequency = ValidationUtility.ValidateFrequency(1000f); // true

// Validate audio data
float[] audioData = new float[] { 0.5f, -0.3f, 0.8f };
bool isValidAudioData = ValidationUtility.ValidateAudioData(audioData); // true
bool isValidAmplitude = ValidationUtility.ValidateAmplitude(0.75f); // true

// Validate file paths and durations
bool isValidFilePath = ValidationUtility.ValidateFilePath("audio.wav"); // true
bool isValidDuration = ValidationUtility.ValidateDuration(30.5f); // true
bool isValidDeviceIndex = ValidationUtility.ValidateDeviceIndex(0); // true
bool isValidTimeInMs = ValidationUtility.ValidateTimeInMs(5000); // true
bool isValidNormalization = ValidationUtility.ValidateNormalization(1.0f); // true

// Validate collections and required parameters
bool isValidCollection = ValidationUtility.ValidateCollection(new List<float> { 1.0f, 2.0f }); // true
bool areParametersValid = ValidationUtility.ValidateRequiredParameters("audio.wav", 44100, 2); // true

// Using exception-throwing methods for direct validation in method calls
ValidationUtility.ThrowIfNull(audioData, nameof(audioData));
ValidationUtility.ThrowIfNullOrWhitespace("audio.wav", nameof(filePath));
ValidationUtility.ThrowIfOutOfRange(44100, 8000, 192000, nameof(sampleRate));
ValidationUtility.ThrowIfInvalid(ValidationUtility.ValidateSampleRate(44100), nameof(sampleRate), "must be between 8000 and 192000");
```

## WaveformDataExtensions

`WaveformDataExtensions` provides extension methods for the `WaveformData` class, offering convenient utilities for audio waveform manipulation and analysis. These methods enable common operations such as converting mono to stereo, downsampling, calculating amplitude metrics, splitting stereo channels, and accessing waveform properties without modifying the original waveform data.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Create a waveform from audio samples
var samples = new float[] { 0.1f, 0.5f, -0.3f, 0.8f, -0.6f, 0.2f };
var waveform = new WaveformData(samples, channelCount: 1, sampleRate: 44100);

// Calculate waveform properties
Console.WriteLine($"Duration: {waveform.GetDurationSeconds():F3} seconds");
Console.WriteLine($"Total samples: {waveform.GetTotalSampleCount()}");
Console.WriteLine($"Points per channel: {waveform.GetPointsPerChannel()}");
Console.WriteLine($"Peak amplitude: {waveform.GetPeakAmplitude():F3}");
Console.WriteLine($"RMS amplitude: {waveform.GetRmsAmplitude():F3}");
Console.WriteLine($"Average amplitude: {waveform.GetAverageAmplitude():F3}");

// Convert mono to stereo
var stereoWaveform = waveform.ToStereo();
Console.WriteLine($"Stereo channel count: {stereoWaveform.ChannelCount}");

// Downsample waveform (reduce resolution by factor of 2)
var downsampled = waveform.Downsample(2);
Console.WriteLine($"Downsampled sample rate: {downsampled.SampleRate} Hz");

// Normalize waveform to range [0, 1]
var normalized = waveform.NormalizedCopy();
Console.WriteLine($"Normalized peak: {normalized.GetPeakAmplitude():F3}");

// Get sample at specific index
float sampleAtIndex = waveform.GetSample(2);
Console.WriteLine($"Sample at index 2: {sampleAtIndex:F3}");

// Get range of samples
var sampleRange = waveform.GetSampleRange(1, 3);
Console.WriteLine($"Samples from index 1-3: [{string.Join(", ", sampleRange.Select(s => s.ToString("F3")))}]");

// For stereo waveforms: split channels or get channel-specific peaks
var leftSamples = new float[] { 0.1f, 0.2f, 0.3f };
var rightSamples = new float[] { 0.4f, 0.5f, 0.6f };
var stereoFromChannels = leftSamples.ToStereoWaveform(rightSamples, 44100);

var leftPeaks = stereoFromChannels.GetChannelPeaks(0);
var rightPeaks = stereoFromChannels.GetChannelPeaks(1);

if (stereoFromChannels.SplitStereoChannels() is (float[] Left, float[] Right) channels)
{
    Console.WriteLine($"Left channel length: {channels.Left.Length}");
    Console.WriteLine($"Right channel length: {channels.Right.Length}");
}
```

## WaveformData

`WaveformData` represents waveform visualization data derived from audio samples. It inherits from `VisualizationData` and provides properties for sample rate, channel count, downsampling factor, and stereo channel peak arrays.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Create a waveform from audio samples
var samples = new float[] { 0.1f, 0.5f, -0.3f, 0.8f, -0.6f, 0.2f };
var waveform = new WaveformData(samples, channelCount: 1, sampleRate: 44100);

// Access properties
Console.WriteLine($"Sample rate: {waveform.SampleRate} Hz");
Console.WriteLine($"Channel count: {waveform.ChannelCount}");
Console.WriteLine($"Downsampling factor: {waveform.DownsamplingFactor}");
Console.WriteLine($"Data point count: {waveform.DataPointCount}");
Console.WriteLine($"Min value: {waveform.MinValue:F3}");
Console.WriteLine($"Max value: {waveform.MaxValue:F3}");
Console.WriteLine($"Is normalized: {waveform.IsNormalized}");

// Get waveform data
float[] data = waveform.GetData();
Console.WriteLine($"First sample: {data[0]:F3}");

// Normalize waveform
waveform.Normalize();
Console.WriteLine($"After normalization - Min: {waveform.MinValue:F3}, Max: {waveform.MaxValue:F3}");

// Validate waveform data
bool isValid = waveform.IsValid();
Console.WriteLine($"Waveform data is valid: {isValid}");

// Serialize to JSON
string json = waveform.ToJson(indented: true);
Console.WriteLine($"JSON representation:\n{json}");
```

## ValidationAndStringUtilityTests

### Usage Example

```csharp
using FluentAssertions;
using NAudioVisualizer.Utilities;
using Xunit;

// Test ValidationUtility methods
ValidationUtility.ValidateSampleRate(44100).Should().BeTrue(); // Valid sample rate
ValidationUtility.ValidateFftSize(1024).Should().BeTrue(); // Valid FFT size
ValidationUtility.ValidateChannelCount(2).Should().BeTrue(); // Valid channel count
ValidationUtility.ValidateFrequency(1000f).Should().BeTrue(); // Valid frequency
ValidationUtility.ValidateAmplitude(0.75f).Should().BeTrue(); // Valid amplitude

float[] audioData = new float[] { 0.5f, -0.3f, 0.8f };
ValidationUtility.ValidateAudioData(audioData).Should().BeTrue(); // Valid audio data

// Test exception-throwing validation methods
ValidationUtility.ThrowIfNull(audioData, nameof(audioData)); // Does not throw
ValidationUtility.ThrowIfOutOfRange(44100, 8000, 192000, nameof(sampleRate)); // Does not throw
ValidationUtility.ThrowIfNullOrWhitespace("audio.wav", nameof(filePath)); // Does not throw

// Test StringUtility methods
string truncated = StringUtility.Truncate("This is a very long string", 15);
truncated.Should().Be("This is a ve...");

string snakeCase = StringUtility.ToSnakeCase("SampleRate");
snakeCase.Should().Be("sample_rate");

string formattedBytes = StringUtility.FormatBytes(15728640);
formattedBytes.Should().Contain("MB");

int occurrences = StringUtility.CountOccurrences("hello hello world", "hello");
occurrences.Should().Be(2);
```

## AudioBufferAndEventBusTests

### Usage Example

```csharp
using FluentAssertions;
using NAudioVisualizer.Caching;
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Events;
using Xunit();

// Test AudioBuffer functionality
var buffer = new AudioBuffer(capacity: 1024, sampleRate: 44100, channelCount: 2);

// Write samples to buffer
buffer.Write(new float[] { 0.1f, 0.2f, 0.3f, 0.4f });
buffer.Count.Should().Be(4);

// Read samples from buffer
var samples = buffer.Read(2, out int actualRead);
samples.Should().HaveCount(2);
actualRead.Should().Be(2);

// Peek at samples without consuming them
buffer.Peek(3);
buffer.Count.Should().Be(4); // Count unchanged

// Test capacity management - oldest samples get overwritten
buffer.Write(new float[1024]); // Fill buffer
buffer.IsFull().Should().BeTrue();

// Test duration calculation
var duration = buffer.GetDurationSeconds();
duration.Should().BeApproximately(0.0232f, precision: 0.0001f); // 1024 samples at 44100 Hz

// Test EventBus functionality
var eventBus = new EventBus();
bool eventReceived = false;

// Subscribe to events
var subscription = eventBus.Subscribe<string>(payload => {
    eventReceived = true;
    payload.Should().Be("test-event");
});

// Publish an event
eventBus.Publish("test-event");
eventReceived.Should().BeTrue();

// Unsubscribe using token
subscription.Dispose();
eventReceived = false;
eventBus.Publish("test-event-after-dispose");
eventReceived.Should().BeFalse();

// Test cache functionality
var cache = new CacheManager<string, int>();
cache.Set("sampleRate", 48000);
cache.TryGetValue("sampleRate", out var retrievedValue).Should().BeTrue();
retrievedValue.Should().Be(48000);
```

## WaveformServiceBenchmarks

`WaveformServiceBenchmarks` is a benchmark class for measuring the performance of various waveform processing operations in the `WaveformService` class. It uses BenchmarkDotNet to provide detailed performance metrics including execution time, memory allocation, and other diagnostic information for optimizing audio waveform generation and processing algorithms.

### Usage Example

```csharp
using NAudioVisualizer.Benchmarks;
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Services;

// Create benchmark instance
var benchmarks = new WaveformServiceBenchmarks();

// Initialize the benchmark (required before running any benchmarks)
benchmarks.Setup();

// Generate a waveform from audio samples
WaveformData waveform = benchmarks.GenerateWaveform();

// Downsample audio samples by a factor of 4
float[] downsampled = benchmarks.DownsampleSamples();

// Calculate peak values with a window size of 512
float[] peaks = benchmarks.CalculatePeakValues();

// Apply smoothing filter with a filter size of 3
float[] smoothed = benchmarks.ApplySmoothingFilter();

// Run all benchmarks and display results
WaveformServiceBenchmarks.Program.Main(new string[0]);
```

## FftBenchmarks

`FftBenchmarks` is a benchmark class for measuring the performance of FFT (Fast Fourier Transform) operations in the `SpectrumAnalyzer` class. It uses BenchmarkDotNet with `[MemoryDiagnoser]` to provide detailed performance metrics including execution time, memory allocation, and other diagnostic information for FFT sizes 256, 1024, 4096, and 16384.

### Running the Benchmarks

```bash
# From the project root
dotnet run -c Release --project tests/naudio-visualizer.FftBenchmarks/naudio-visualizer.FftBenchmarks.csproj

# Or using make
make benchmarks-fft
```

### Usage Example

```csharp
using NAudioVisualizer.FftBenchmarks;
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Services;

// Create benchmark instance
var benchmarks = new FftBenchmarks();

// Initialize the benchmark (required before running any benchmarks)
benchmarks.Setup();

// Run FFT at size 256
SpectrumData spectrum256 = benchmarks.Fft_256();

// Run FFT at size 1024
SpectrumData spectrum1024 = benchmarks.Fft_1024();

// Run FFT at size 4096
SpectrumData spectrum4096 = benchmarks.Fft_4096();

// Run FFT at size 16384
SpectrumData spectrum16384 = benchmarks.Fft_16384();

// Run all benchmarks and display results
FftBenchmarks.Program.Main(new string[0]);
```

### Expected Output

The benchmark will produce a table comparing the four FFT sizes:

| Method | Mean | Error | StdDev | Gen0 | Allocated |
|--------|------|-------|--------|------|-----------|
| Fft_256 | ~X µs | ... | ... | ... | X KB |
| Fft_1024 | ~X µs | ... | ... | ... | X KB |
| Fft_4096 | ~X µs | ... | ... | ... | X KB |
| Fft_16384 | ~X µs | ... | ... | ... | X KB |

The `[MemoryDiagnoser]` attribute tracks:
- **Gen0/Gen1/Gen2**: Garbage collection counts
- **Allocated**: Memory allocated per operation
- **Mean/Error/StdDev**: Execution time statistics

## MathUtility

`MathUtility` provides mathematical utility functions for audio processing. Includes functions for frequency conversions, dB calculations, window functions, and signal processing.

### Usage Example

```csharp
using NAudioVisualizer.Utilities;

// Convert frequency to MIDI note and back
int midiNote = MathUtility.FrequencyToMidiNote(440f); // Returns 69 (A4)
float frequency = MathUtility.MidiNoteToFrequency(69); // Returns 440f

// Convert amplitude to decibels
float db = MathUtility.AmplitudeToDb(0.5f); // Approximately -6.02f
float amplitude = MathUtility.DbToAmplitude(-6f); // Approximately 0.5f

// Calculate signal metrics
float[] signal = new float[] { 0.2f, -0.5f, 0.8f, -0.3f };
float rms = MathUtility.CalculateRms(signal); // RMS value
float peak = MathUtility.CalculatePeak(signal); // 0.8f

// Apply window functions
float[] windowedSignal = new float[] { 0.2f, -0.5f, 0.8f, -0.3f };
MathUtility.ApplyHannWindow(windowedSignal); // Applies Hann window in-place
MathUtility.ApplyHammingWindow(windowedSignal); // Applies Hamming window in-place

// Power of two operations (useful for FFT)
int nextPowerOfTwo = MathUtility.NextPowerOf2(15); // Returns 16
bool isPowerOfTwo = MathUtility.IsPowerOf2(16); // Returns true

// Interpolation and mapping
float interpolated = MathUtility.Lerp(0f, 10f, 0.5f); // Returns 5f
float mapped = MathUtility.MapRange(0.5f, 0f, 1f, 0f, 100f); // Returns 50f

// Distance calculation
float distance = MathUtility.Distance(0f, 0f, 3f, 4f); // Returns 5f
```

## MathUtilityTests

`MathUtilityTests` is a test class that verifies the behavior of mathematical utility methods provided by the `MathUtility` class. It contains unit tests for frequency-to-MIDI conversion, amplitude-to-decibel conversion, RMS calculation, power-of-two operations, linear interpolation, and range mapping functions.

### Usage Example

```csharp
using FluentAssertions;
using NAudioVisualizer.Utilities;
using Xunit;

// Test frequency to MIDI conversion
MathUtility.FrequencyToMidiNote(440f).Should().Be(69); // A4 note
MathUtility.FrequencyToMidiNote(0f).Should().Be(0); // Non-positive frequency returns 0

// Test amplitude to decibel conversion
MathUtility.AmplitudeToDb(0f).Should().Be(float.NegativeInfinity); // Zero amplitude
MathUtility.AmplitudeToDb(1f).Should().Be(0f); // Unit amplitude = 0 dB

// Test RMS calculation
float[] uniformSignal = new float[] { 0.5f, 0.5f, 0.5f, 0.5f };
MathUtility.CalculateRms(uniformSignal).Should().BeApproximately(0.5f, 0.0001f);
MathUtility.CalculateRms(Array.Empty<float>()).Should().Be(0f); // Empty array

// Test peak calculation
float[] signalWithNegative = new float[] { 0.3f, -0.7f, 0.4f };
MathUtility.CalculatePeak(signalWithNegative).Should().Be(0.7f); // Absolute maximum

// Test power-of-two operations
MathUtility.NextPowerOf2(15).Should().Be(16);
MathUtility.IsPowerOf2(16).Should().BeTrue();
MathUtility.IsPowerOf2(15).Should().BeFalse();

// Test linear interpolation and range mapping
MathUtility.Lerp(0.5f, 0f, 10f).Should().Be(5f); // Midpoint
MathUtility.MapRange(0.5f, 0f, 1f, 10f, 20f).Should().Be(15f); // Midpoint of target range
MathUtility.MapRange(0.5f, 0f, 0.5f, 10f, 20f).Should().Be(10f); // Clamped to target minimum
```

## EventPublisher

`EventPublisher` is a static facade for the EventBus that provides convenient helper methods for publishing events throughout the application. It simplifies event publishing by offering strongly-typed Publish* methods for each event type, along with a generic Subscribe<T> method and a Reset method to clear all subscriptions.

### Usage Example

```csharp
using NAudioVisualizer.Events;
using NAudioVisualizer.Domain.Models;

// Publish an audio capture started event
EventPublisher.PublishAudioCaptureStarted(
    deviceId: 0,
    sampleRate: 44100,
    channelCount: 2);

// Publish a waveform generated event
var waveform = new WaveformData(new float[] { 0.1f, 0.5f, -0.3f }, 1, 44100);
EventPublisher.PublishWaveformGenerated(waveform, generationTimeMs: 10, frameCount: 1024);

// Subscribe to audio capture started events
using var subscription = EventPublisher.Subscribe<AudioCaptureStartedEvent>(e =>
{
    Console.WriteLine($"Capture started: device {e.DeviceId}, {e.SampleRate}Hz, {e.ChannelCount} channels");
});

// Later, reset the event bus (e.g., during application shutdown)
EventPublisher.Reset();
```

## WaveformServiceTests

`WaveformServiceTests` is a comprehensive test class that verifies the behavior of the `WaveformService` class. It contains unit tests for waveform processing operations including downsampling, peak calculation, smoothing filters, frame energy calculation, and zero-crossing detection. The tests use FluentAssertions for readable assertions and Xunit as the testing framework.

### Usage Example

```csharp
using FluentAssertions;
using NAudioVisualizer.Services;
using Xunit;

// Create test instance
var tests = new WaveformServiceTests();

// Test downsampling - reduces sample count by averaging
var samples = new float[] { 0.1f, 0.2f, 0.3f, 0.4f };
var downsampled = tests.DownsampleSamples(samples, 2);
downsampled.Should().HaveCount(2);
downsampled[0].Should().BeApproximately(0.15f, 0.0001f); // Average of first two samples

// Test peak calculation - finds top N peaks in audio data
var peaks = tests.CalculatePeakValues(new float[] { 0.1f, 0.8f, 0.2f, 0.5f }, 2);
peaks.Should().HaveCount(2);
peaks[0].Should().Be(0.8f); // Highest peak
peaks[1].Should().Be(0.5f); // Second highest

// Test smoothing filter - applies moving average to reduce noise
var smoothed = tests.ApplySmoothingFilter(new float[] { 0.0f, 1.0f, 0.0f }, 3);
smoothed.Should().HaveCount(3);
smoothed[1].Should().BeApproximately(0.333f, 0.001f); // Center point after smoothing

// Test frame energy calculation - computes RMS energy per frame
var frameEnergies = tests.CalculateFrameEnergy(new float[] { 0.5f, 0.5f, 0.5f, 0.5f }, 2);
frameEnergies.Should().HaveCount(2);
frameEnergies[0].Should().BeApproximately(0.5f, 0.0001f); // RMS of first frame

// Test zero-crossing detection - counts signal sign changes
int zeroCrossings = tests.CountZeroCrossings(new float[] { -0.1f, 0.1f, -0.1f, 0.1f });
zeroCrossings.Should().Be(3); // Three sign changes in the signal

// Test exception handling - invalid peak count throws
Action invalidPeakCount = () => tests.CalculatePeakValues(new float[] { 0.1f, 0.2f }, 0);
invalidPeakCount.Should().Throw<ArgumentException>();
```

## AudioSessionRepository

`AudioSessionRepository` manages audio session metadata and frame data storage. It provides thread-safe operations for creating sessions, adding audio frames, retrieving frame data with various filtering options, managing session lifecycle, and obtaining repository statistics.

### Usage Example

```csharp
using NAudioVisualizer.Data.Repositories;
using NAudioVisualizer.Domain.Models;

// Create repository instance
var repository = new AudioSessionRepository();

// Create a new audio session
var metadata = new AudioMetadata
{
    SessionId = Guid.NewGuid(),
    StartTime = DateTime.UtcNow,
    AudioDevice = AudioDevice.GetDefaultDevice(),
    SampleRate = 44100,
    ChannelCount = 2
};
var session = repository.CreateSession(metadata);

// Add audio frames to the session
var frame = new AudioFrame
{
    Timestamp = DateTime.UtcNow,
    Samples = new float[] { 0.1f, 0.2f, 0.3f },
    ChannelCount = 2
};
repository.AddFrameToSession(session.SessionId, frame);

// Retrieve session frames
var allFrames = repository.GetSessionFrames(session.SessionId);
var recentFrames = repository.GetRecentFrames(session.SessionId, 100);
var timeRangeFrames = repository.GetFramesInTimeRange(
    session.SessionId,
    DateTime.UtcNow.AddMinutes(-5),
    DateTime.UtcNow
);

// Get specific frame
var firstFrame = repository.GetFrame(session.SessionId, 0);

// Update session limits
repository.SetMaxFramesPerSession(10000);

// End session
repository.EndSession(session.SessionId);

// Get repository statistics
var stats = repository.GetStats();
Console.WriteLine($"Total sessions: {stats.TotalSessionCount}");
Console.WriteLine($"Total frames: {stats.TotalFrameCount}");

// Clean up (optional)
// repository.DeleteSession(session.SessionId);
```

## VstPluginInfo

`VstPluginInfo` and related classes provide a comprehensive model for VST plugin metadata, parameter management, automation lanes, and presets. `VstPluginInfo` captures immutable plugin identity and capabilities. `VstParameter` represents live automatable controls with normalization utilities. `VstParameterAutomationLane` manages timed automation points with support for linear, step, cosine, and cubic spline interpolation. `VstPreset` stores complete parameter snapshots for saving, loading, and categorizing plugin states.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Create a plugin info snapshot
var pluginInfo = new VstPluginInfo(
    Id: Guid.NewGuid(),
    Name: "SuperReverb",
    Vendor: "AudioCorp",
    Version: "1.0.0",
    PluginPath: "/plugins/superreverb.dll",
    Category: VstPluginCategory.Reverb,
    ParameterCount: 12,
    IsSynth: false);

// Check validity
bool isValid = pluginInfo.IsValid();

// Work with parameters
var cutoffParam = new VstParameter(
    id: 0,
    name: "Cutoff",
    label: "Hz",
    units: "Hz",
    minValue: 20f,
    maxValue: 20000f,
    defaultValue: 1000f);

// Normalize and denormalize values
float normalized = cutoffParam.NormalizedValue;
float denormalized = cutoffParam.DenormalizeValue(0.5f); // Returns 10010f

// Manage automation lanes
var lane = new VstParameterAutomationLane
{
    PluginId = pluginInfo.Id,
    ParameterId = 0,
    ParameterName = "Cutoff"
};

// Add automation points
lane.AddPoint(0.0, 0.0f, VstAutomationInterpolation.Linear);
lane.AddPoint(2.5, 0.8f, VstAutomationInterpolation.Cosine);
lane.AddPoint(5.0, 0.2f, VstAutomationInterpolation.Step);

// Evaluate at a specific time
float? valueAt3s = lane.Evaluate(3.0);

// Remove a point
lane.RemovePoint(2.5);

// Clear all points
lane.Clear();

// Create and manage presets
var preset = new VstPreset
{
    PluginId = pluginInfo.Id,
    Name: "Warm Pad",
    Description: "Soft, atmospheric reverb setting",
    Category: "Pads",
    Tags = ["warm", "atmospheric", "reverb"],
    ParameterValues = new Dictionary<int, float> { [0] = 0.5f, [1] = 0.3f }
};

bool presetValid = preset.IsValid();
```

## VisualizationDataRepository

`VisualizationDataRepository` provides thread-safe, in-memory storage for visualization data. It supports storing and retrieving visualizations by ID, source-frame session ID, or visualization type; finding the most recent entry; deleting individual entries or complete sessions; clearing the repository; collecting repository statistics; pruning older entries; and exporting a session to an indented JSON file.

### Usage Example

```csharp
using NAudioVisualizer.Data.Repositories;
using NAudioVisualizer.Domain.Models;

var repository = new VisualizationDataRepository();
var sessionId = Guid.NewGuid();
var sourceFrame = new AudioFrame([0.1f, -0.2f, 0.3f], 1, 44100, 0)
{
    Id = sessionId
};

var waveform = new WaveformData([0.1f, -0.2f, 0.3f], 1, 44100)
{
    SourceFrame = sourceFrame
};

// Store visualization data
repository.Store(waveform);

// Retrieve entries
VisualizationData? byId = repository.GetById(waveform.Id);
IReadOnlyList<VisualizationData> bySession = repository.GetBySession(sessionId);
IReadOnlyList<VisualizationData> byType = repository.GetByType(VisualizationType.Waveform);
VisualizationData? mostRecent = repository.GetMostRecent(VisualizationType.Waveform);
IReadOnlyList<VisualizationData> all = repository.GetAll();

// Inspect repository statistics
RepositoryStats stats = repository.GetStats();
Console.WriteLine($"{stats.TotalCount} visualizations across {stats.SessionCount} sessions");

// Keep only the most recently generated entries
int prunedCount = repository.PruneOldest(100);

// Export all entries associated with a source-frame session ID
repository.ExportSessionToJson(sessionId, "visualization-session.json");

// Delete entries
bool deleted = repository.Delete(waveform.Id);
int deletedForSession = repository.DeleteBySession(sessionId);
repository.Clear();
```

## FrequencyBands

`FrequencyBands` represents normalized energy values for the bass, midrange, and treble frequency bands extracted from audio spectrum data. The three bands are:
- Bass: 0–250 Hz
- Midrange: 250–4000 Hz  
- Treble: >4000 Hz

The `BassEnergy`, `MidEnergy`, and `TrebleEnergy` properties are normalized so their sum equals 1.0 when total audio energy is non-zero, making them suitable for visualizing relative energy distribution across the frequency spectrum.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Services;

// Analyze audio spectrum
var analyzer = new SpectrumAnalyzer();
SpectrumData spectrum = analyzer.AnalyzeSpectrum(audioFrame, fftSize: 2048);

// Extract normalized frequency band energies
FrequencyBands bands = analyzer.ExtractFrequencyBands(spectrum);

// Access individual band values (0.0 to 1.0)
float bass = bands.BassEnergy;
float mid = bands.MidEnergy;
float treble = bands.TrebleEnergy;

// Verify normalization (should be ~1.0 when energy present)
float total = bands.BassEnergy + bands.MidEnergy + bands.TrebleEnergy;

// Convert to array for easier processing
float[] bandArray = bands.ToArray(); // [bass, mid, treble]

// Example usage in visualization
Console.WriteLine($"Bass: {bands.BassEnergy:P0}, Mid: {bands.MidEnergy:P0}, Treble: {bands.TrebleEnergy:P0}");
```

## FileSystemUtility

`FileSystemUtility` provides static helpers for common file system operations, including creating and validating directories, measuring and formatting file sizes, generating unique file names, safely deleting files and directories, asynchronously reading and writing text files, cleaning up files based on retention time, and calculating directory sizes.

### Usage Example

```csharp
using NAudioVisualizer.Utilities;

// Create a directory only when it does not already exist
bool created = FileSystemUtility.CreateDirectoryIfNotExists("output");

// Ensure a directory exists
FileSystemUtility.EnsureDirectoryExists("output/archive");

// Get and format a file's size
long fileSize = FileSystemUtility.GetFileSize("output/report.txt");
string formattedFileSize = FileSystemUtility.FormatFileSize(fileSize);

// Generate an available file name when the requested file already exists
string uniqueFileName = FileSystemUtility.GenerateUniqueFileName("output/report.txt");

// Write and read text asynchronously
await FileSystemUtility.WriteFileAsync(uniqueFileName, "Analysis complete.");
string content = await FileSystemUtility.ReadFileAsync(uniqueFileName);

// Safely delete a file or a directory and all its contents
bool fileDeleted = FileSystemUtility.SafeDeleteFile(uniqueFileName);
FileSystemUtility.SafeDeleteDirectory("output/archive");

// Delete files older than the retention period
int deletedFileCount = FileSystemUtility.CleanupOldFiles("output", 30);

// Calculate the total size of a directory and its contents
long directorySize = FileSystemUtility.GetDirectorySize("output");
```

## EventBus Extensions

`EventBusExtensions` provides extension methods for <see cref="EventBus"/> to simplify common event bus operations.

### Public Methods

- `HasSubscribers<T>(this EventBus bus)` - Determines whether there are any subscribers for the specified event type.
- `PublishIfSubscribed<T>(this EventBus bus, T @event)` - Publishes the event only if there are subscribers for the specified event type.
- `UnsubscribeAllAndPublish<T>(this EventBus bus, T @event)` - Unsubscribes all handlers for the specified event type and then publishes the event.

### Usage Example

```csharp
using NAudioVisualizer.Events;

// Check if there are subscribers before publishing
if (eventBus.HasSubscribers<MyEvent>())
{
    eventBus.Publish(new MyEvent { Data = "Hello" });
}

// Publish only if subscribers exist (more efficient)
eventBus.PublishIfSubscribed(new MyEvent { Data = "Hello" });

// Unsubscribe all handlers and then publish
eventBus.UnsubscribeAllAndPublish(new MyEvent { Data = "Hello" });
```

`EventBusAsyncExtensions` provides asynchronous extension methods for <see cref="EventBus"/>.

### Public Methods

- `PublishAsync<T>(this EventBus bus, T eventData)` - Publishes an event asynchronously.

### Usage Example

```csharp
using NAudioVisualizer.Events;
using System.Threading.Tasks;

// Publish an event asynchronously
await eventBus.PublishAsync(new MyEvent { Data = "Hello" });
```

## CacheStatistics

`CacheStatistics` provides information about the cache usage and performance. It is returned by `CacheManager.GetStatistics()`.

### Properties

- `CurrentSize`: The current number of cached entries.
- `MaxSize`: The maximum number of cached entries.
- `FillPercentage`: The percentage of the cache currently in use.
- `Hits`: The number of successful cache retrievals.
- `Misses`: The number of unsuccessful cache retrievals.
- `Evictions`: The number of entries removed by the eviction policy (LRU).
- `Expirations`: The number of expired entries removed from the cache.
- `HitRate`: The ratio of successful retrievals to total retrieval attempts (calculated as Hits/(Hits+Misses)).

### Usage Example

```csharp
using NAudioVisualizer.Caching;

var cache = new CacheManager<string, int>(maxSize: 100);
cache.Set("key1", 100);
cache.TryGetValue("key1", out var value);

CacheStatistics stats = cache.GetStatistics();
Console.WriteLine($"Cache size: {stats.CurrentSize}/{stats.MaxSize}");
Console.WriteLine($"Fill percentage: {stats.FillPercentage:F1}%");
Console.WriteLine($"Hits: {stats.Hits}, Misses: {stats.Misses}");
Console.WriteLine($"Hit rate: {stats.HitRate:P1}");
Console.WriteLine($"Evictions: {stats.Evictions}, Expirations: {stats.Expirations}");
```

Additionally, the `CacheStatisticsExtensions` class provides a `ToJson` method for serializing the statistics to JSON.

```csharp
string json = stats.ToJson(indented: true);
Console.WriteLine(json);
```

## Event Catalog

This section lists all event classes in the audio visualization pipeline. Events enable decoupled communication between components.

## Constants

This section documents the constant values defined in `src/Constants/AudioConstants.cs`. These constants provide standardized values used throughout the application for audio processing, visualization rendering, colors, and text formatting.

### AudioConstants

Contains audio-related constants and default values.

| Constant | Value | Description |
|----------|-------|-------------|
| SAMPLE_RATE_44100 | 44100 | Sample rate of 44,100 Hz |
| SAMPLE_RATE_48000 | 48000 | Sample rate of 48,000 Hz |
| SAMPLE_RATE_96000 | 96000 | Sample rate of 96,000 Hz |
| SAMPLE_RATE_192000 | 192000 | Sample rate of 192,000 Hz |
| DEFAULT_SAMPLE_RATE | 44100 | Default sample rate (44,100 Hz) |
| DEFAULT_CHANNEL_COUNT | 2 | Default number of audio channels (2) |
| DEFAULT_BIT_DEPTH | 16 | Default bit depth (16 bits) |
| DEFAULT_BUFFER_SIZE | 4096 | Default buffer size (4096 samples) |
| SILENCE_THRESHOLD | 0.01f | Silence threshold (amplitude 0.01, unitless) |
| PEAK_DETECTION_THRESHOLD | 0.8f | Peak detection threshold (amplitude 0.8, unitless) |
| CLIPPING_THRESHOLD | 0.95f | Clipping threshold (amplitude 0.95, unitless) |
| DEFAULT_FFT_SIZE | 2048 | Default FFT size (2048 points) |
| DEFAULT_FFT_SIZE_LARGE | 4096 | Default large FFT size (4096 points) |
| FFT_MINIMUM | 256 | Minimum FFT size (256 points) |
| FFT_MAXIMUM | 16384 | Maximum FFT size (16,384 points) |
| FRAME_ANALYSIS_WINDOW_MS | 100 | Frame analysis window duration (100 ms) |
| HISTORY_BUFFER_DURATION_SECONDS | 30 | History buffer duration (30 seconds) |
| MIN_FREQUENCY_HZ | 20f | Minimum audible frequency (20 Hz) |
| MAX_FREQUENCY_HZ | 20000f | Maximum audible frequency (20 000 Hz) |
| NYQUIST_FREQUENCY_HZ_44100 | 22050f | Nyquist frequency for 44,100 Hz sample rate (22,050 Hz) |
| NYQUIST_FREQUENCY_HZ_48000 | 24000f | Nyquist frequency for 48,000 Hz sample rate (24,000 Hz) |
| DB_REFERENCE_LEVEL | 1f | Reference level for dB calculations (1.0, unitless) |
| DB_MIN_LEVEL | -96f | Minimum dB level (-96 dB) |
| DB_MAX_LEVEL | 0f | Maximum dB level (0 dB) |

### VisualizationConstants

Contains visualization rendering constants.

| Constant | Value | Description |
|----------|-------|-------------|
| DEFAULT_RENDER_WIDTH | 1920 | Default render width (1920 pixels) |
| DEFAULT_RENDER_HEIGHT | 1080 | Default render height (1080 pixels) |
| MINIMUM_RENDER_WIDTH | 320 | Minimum render width (320 pixels) |
| MINIMUM_RENDER_HEIGHT | 240 | Minimum render height (240 pixels) |
| DEFAULT_TARGET_FPS | 60 | Default target frames per second (60 fps) |
| MAXIMUM_TARGET_FPS | 144 | Maximum target frames per second (144 fps) |
| DEFAULT_RENDERING_QUALITY | 85 | Default rendering quality (85 % JPEG quality or equivalent) |
| DEFAULT_WAVEFORM_DOWNSAMPLING | 4 | Default waveform down‑sampling factor (4) |
| DEFAULT_WAVEFORM_LINE_WIDTH | 1.5f | Default waveform line width (1.5 units) |
| MINIMUM_WAVEFORM_LINE_WIDTH | 0.5f | Minimum waveform line width (0.5 units) |
| MAXIMUM_WAVEFORM_LINE_WIDTH | 5f | Maximum waveform line width (5 units) |
| DEFAULT_SPECTRUM_FFT_SIZE | 2048 | Default spectrum FFT size (2048 points) |
| DEFAULT_SPECTRUM_SMOOTHING | 3 | Default spectrum smoothing factor (3) |
| MAXIMUM_SPECTRUM_SMOOTHING | 10 | Maximum spectrum smoothing factor (10) |
| DEFAULT_BAR_GAP | 1 | Default bar gap between spectrum bars (1 pixel) |
| DEFAULT_SPECTROGRAM_TIME_WINDOW | 10f | Default spectrogram time window (10 seconds) |
| MINIMUM_SPECTROGRAM_TIME_WINDOW | 1f | Minimum spectrogram time window (1 second) |
| MAXIMUM_SPECTROGRAM_TIME_WINDOW | 60f | Maximum spectrogram time window (60 seconds) |
| DEFAULT_SPECTROGRAM_FFT_SIZE | 2048 | Default spectrogram FFT size (2048 points) |

### ColorConstants

Contains color constants for visualization (ARGB format).

| Constant | Value | Description |
|----------|-------|-------------|
| COLOR_BLACK | 0xFF000000 | Black color (ARGB 0xFF000000) |
| COLOR_WHITE | 0xFFFFFFFF | White color (ARGB 0xFFFFFFFF) |
| COLOR_DARK_BACKGROUND | 0xFF1a1a1a | Dark background color (ARGB 0xFF1A1A1A) |
| COLOR_LIGHT_BACKGROUND | 0xFFf5f5f5 | Light background color (ARGB 0xFFF5F5F5) |
| COLOR_WAVEFORM_DEFAULT | 0xFF00D9FF | Default waveform color (ARGB 0xFF00D9FF) |
| COLOR_WAVEFORM_OUTLINE | 0xFFFFFFFF | Waveform outline color (ARGB 0xFFFFFFFF) |
| COLOR_SPECTRUM_DEFAULT | 0xFF00FF00 | Default spectrum color (ARGB 0xFF00FF00) |
| COLOR_SPECTRUM_PEAK | 0xFFFF0000 | Spectrum peak color (ARGB 0xFFFF0000) |
| COLOR_SPECTRUM_AVERAGE | 0xFFFFFF00 | Spectrum average color (ARGB 0xFFFFFF00) |
| COLOR_GRID_LINE | 0x33FFFFFF | Grid line color (ARGB 0x33FFFFFF, semi‑transparent white) |
| COLOR_TEXT | 0xFFCCCCCC | Text color (ARGB 0xFFCCCCCC) |
| COLOR_TEXT_LABEL | 0xFF999999 | Text label color (ARGB 0xFF999999) |
| COLOR_BUTTON_NORMAL | 0xFF404040 | Normal button color (ARGB 0xFF404040) |
| COLOR_BUTTON_HOVER | 0xFF606060 | Hovered button color (ARGB 0xFF606060) |
| COLOR_BUTTON_PRESSED | 0xFF202020 | Pressed button color (ARGB 0xFF202020) |

### TextConstants

Contains font and text constants.

| Constant | Value | Description |
|----------|-------|-------------|
| DEFAULT_FONT_SIZE | 12f | Default font size (12 points) |
| LABEL_FONT_SIZE | 10f | Label font size (10 points) |
| TITLE_FONT_SIZE | 16f | Title font size (16 points) |
| DEFAULT_FONT_FAMILY | "Arial" | Default font family name ("Arial") |
| MONOSPACE_FONT_FAMILY | "Courier New" | Monospace font family name ("Courier New") |

### Usage Example

```csharp
using NAudioVisualizer.Constants;

// Access audio constants
int sampleRate = AudioConstants.DEFAULT_SAMPLE_RATE;
int bufferSize = AudioConstants.DEFAULT_BUFFER_SIZE;
float silenceThreshold = AudioConstants.SILENCE_THRESHOLD;

// Access visualization constants
int renderWidth = VisualizationConstants.DEFAULT_RENDER_WIDTH;
int targetFps = VisualizationConstants.DEFAULT_TARGET_FPS;
int waveformDownsampling = VisualizationConstants.DEFAULT_WAVEFORM_DOWNSAMPLING;

// Access color constants
uint waveformColor = ColorConstants.COLOR_WAVEFORM_DEFAULT;
uint spectrumPeakColor = ColorConstants.COLOR_SPECTRUM_PEAK;
uint textColor = ColorConstants.COLOR_TEXT;

// Access text constants
float titleSize = TextConstants.TITLE_FONT_SIZE;
string fontFamily = TextConstants.DEFAULT_FONT_FAMILY;
```

| Event Name | When Published | Key Properties |
|------------|----------------|----------------|
| AudioCaptureStartedEvent | Raised when audio capture starts. | DeviceId, SampleRate, ChannelCount, StartTime |
| AudioCaptureStoppedEvent | Raised when audio capture stops. | DeviceId, TotalSamplesCaptured, Duration, StopTime |
| AudioFrameCapturedEvent | Raised when a new audio frame is captured. | Frame, FrameSequenceNumber, ElapsedTime |
| WaveformGeneratedEvent | Raised when waveform data is generated. | Waveform, GenerationTimeMs, FrameCount |
| SpectrumAnalyzedEvent | Raised when spectrum analysis is complete. | Spectrum, AnalysisTimeMs, PeakMagnitude |
| SpectrogramGeneratedEvent | Raised when spectrogram data is generated. | Spectrogram, GenerationTimeMs, TimeFramesProcessed |
| VisualizationRenderStartedEvent | Raised when visualization rendering begins. | VisualizationType, Width, Height, StartTime |
| VisualizationRenderCompletedEvent | Raised when visualization rendering completes. | VisualizationType, RenderTimeMs, FrameRate, CompletionTime |
| VisualizationErrorEvent | Raised when an error occurs in the visualization pipeline. | ErrorMessage, Exception, ComponentName, ErrorCode, OccurredAt |
| AudioDeviceConnectedEvent | Raised when audio device is connected. | DeviceId, DeviceName, MaxChannels, ConnectedAt |
| AudioDeviceDisconnectedEvent | Raised when audio device is disconnected. | DeviceId, DeviceName, DisconnectedAt |
| VisualizationSettingsChangedEvent | Raised when visualization settings are changed. | SettingName, OldValue, NewValue, ChangedAt |
| PerformanceMetricsEvent | Raised when performance metrics are available. | CpuUsagePercent, MemoryUsageBytes, FramesProcessed, AverageFrameTimeMs, RecordedAt |
| DataExportStartedEvent | Raised when data export starts. | ExportPath, Format, DataPointCount, StartTime |
| DataExportCompletedEvent | Raised when data export completes. | ExportPath, Format, FileSize, ExportTimeMs, Success, CompletionTime |
| ApplicationShuttingDownEvent | Raised when application is shutting down. | Reason, UptimeMs, ShutdownTime |

### Example Subscribing via EventBus

```csharp
using NAudioVisualizer.Events;
using NAudioVisualizer.Domain.Models;

// Create an event bus instance
var eventBus = new EventBus();

// Subscribe to audio capture started events
var subscription = eventBus.Subscribe<AudioCaptureStartedEvent>(e =>
{
    Console.WriteLine($"Audio capture started: Device {e.DeviceId}, {e.SampleRate}Hz, {e.ChannelCount} channels");
});

// Publish an event (typically done by services)
eventBus.Publish(new AudioCaptureStartedEvent
{
    DeviceId = 0,
    SampleRate = 44100,
    ChannelCount = 2
});

// Dispose subscription when no longer needed
subscription.Dispose();
```

## Logger

`Logger` writes diagnostic messages to a log file and, optionally, the console. Its constructor accepts an optional log file path and console-output flag, while `MinimumLevel` filters messages below the selected `LogLevel`; it provides `Debug`, `Info`, `Warn`, `Error`, and `Critical` methods, supports exception details for error and critical messages, implements the `ILogger` abstraction, and implements `IDisposable` so the underlying log writer can be released with `Dispose`.

### Usage Example

```csharp
using NAudioVisualizer.Infrastructure;

var logger = new Logger(
    logFilePath: "logs/application.log",
    writeToConsole: true)
{
    MinimumLevel = LogLevel.Debug
};

logger.Debug("Starting audio analysis.");
logger.Info("Audio analysis is running.");
logger.Warn("The input signal is close to clipping.");

try
{
    throw new InvalidOperationException("The audio device is unavailable.");
}
catch (Exception exception)
{
    logger.Error("Audio processing failed.", exception);
    logger.Critical("The application cannot continue.", exception);
}

// Logger can be supplied wherever the ILogger abstraction is expected.
ILogger applicationLogger = logger;
applicationLogger.Info("Logged through ILogger.");

// Release the underlying log writer when logging is complete.
logger.Dispose();
```

## ILogger and LoggerExtensions

`ILogger` is a minimal logger abstraction used throughout the application, defining the contract for logging operations. `LoggerExtensions` provides extension methods for the `Logger` class that add convenient formatting and functionality.

### ILogger Interface

The `ILogger` interface defines the core logging contract:

- `LogLevel MinimumLevel { get; set; }` - Gets or sets the minimum log level that will be emitted
- `void Debug(string message)` - Logs a debug message
- `void Info(string message)` - Logs an information message
- `void Warn(string message)` - Logs a warning message
- `void Error(string message, Exception? exception = null)` - Logs an error message, optionally with an exception
- `void Critical(string message, Exception? exception = null)` - Logs a critical message, optionally with an exception

### LogLevel Enum

The `LogLevel` enumeration defines the available log levels:
- `Debug = 0` - Detailed diagnostic information
- `Info = 1` - General informational messages
- `Warn = 2` - Warning messages
- `Error = 3` - Error messages
- `Critical = 4` - Critical messages

### LoggerExtensions

The `LoggerExtensions` class provides extension methods for the `Logger` class:

#### Formatted Logging Methods
- `void Debug(this Logger logger, string message, params object?[]? args)` - Logs a debug message with optional string formatting
- `void Info(this Logger logger, string message, params object?[]? args)` - Logs an information message with optional string formatting
- `void Warn(this Logger logger, string message, params object?[]? args)` - Logs a warning message with optional string formatting
- `void Error(this Logger logger, string message, Exception? exception = null, params object?[]? args)` - Logs an error message with optional string formatting and exception
- `void Critical(this Logger logger, string message, Exception? exception = null, params object?[]? args)` - Logs a critical message with optional string formatting and exception

#### Additional Functionality
- `IDisposable MethodScope(this Logger logger, [CallerMemberName] string methodName = "")` - Logs method entry and exit with timing information for performance monitoring
- `long Time(this Logger logger, string operationName, Action action, params object?[]? args)` - Logs a message with the current execution time and returns the elapsed milliseconds
- `bool If(this Logger logger, bool condition, string message, params object?[]? args)` - Conditionally logs a message based on a condition

### Usage Example

```csharp
using NAudioVisualizer.Infrastructure;

// Create a logger instance
var logger = new Logger(
    logFilePath: "logs/application.log",
    writeToConsole: true)
{
    MinimumLevel = LogLevel.Debug
};

// Basic logging
logger.Debug("Starting audio analysis.");
logger.Info("Audio analysis is running.");
logger.Warn("The input signal is close to clipping.");

try
{
    throw new InvalidOperationException("The audio device is unavailable.");
}
catch (Exception exception)
{
    logger.Error("Audio processing failed.", exception);
    logger.Critical("The application cannot continue.", exception);
}

// Using extension methods with formatting
logger.Info("Processing {Count} files at {Path}", fileCount, directoryPath);

// Method scope timing
using (logger.MethodScope())
{
    // Method execution here
    PerformAudioProcessing();
}

// Timing operations
long elapsedMs = logger.Time("AudioFileProcessing", () => 
{
    ProcessAudioFile("sample.wav");
});

// Conditional logging
logger.If(debugMode, "Debug mode is enabled with level {Level}", logger.MinimumLevel);

// Logger can be supplied wherever the ILogger abstraction is expected.
ILogger applicationLogger = logger;
applicationLogger.Info("Logged through ILogger.");

// Release the underlying log writer when logging is complete.
logger.Dispose();
```

### Implementing a Custom ILogger

To create a custom logger implementation, implement the `ILogger` interface:

```csharp
using NAudioVisualizer.Infrastructure;

public class CustomLogger : ILogger
{
    public LogLevel MinimumLevel { get; set; } = LogLevel.Info;
    
    public void Debug(string message)
    {
        if (MinimumLevel <= LogLevel.Debug)
        {
            // Custom debug logging implementation
            WriteToCustomSink($"[DEBUG] {message}");
        }
    }
    
    public void Info(string message)
    {
        if (MinimumLevel <= LogLevel.Info)
        {
            // Custom info logging implementation
            WriteToCustomSink($"[INFO] {message}");
        }
    }
    
    public void Warn(string message)
    {
        if (MinimumLevel <= LogLevel.Warn)
        {
            // Custom warning logging implementation
            WriteToCustomSink($"[WARN] {message}");
        }
    }
    
    public void Error(string message, Exception? exception = null)
    {
        if (MinimumLevel <= LogLevel.Error)
        {
            // Custom error logging implementation
            var formattedMessage = exception != null 
                ? $"[ERROR] {message}\nException: {exception}"
                : $"[ERROR] {message}";
            WriteToCustomSink(formattedMessage);
        }
    }
    
    public void Critical(string message, Exception? exception = null)
    {
        if (MinimumLevel <= LogLevel.Critical)
        {
            // Custom critical logging implementation
            var formattedMessage = exception != null 
                ? $"[CRITICAL] {message}\nException: {exception}"
                : $"[CRITICAL] {message}";
            WriteToCustomSink(formattedMessage);
        }
    }
    
    private void WriteToCustomSink(string message)
    {
        // Implement your custom logging logic here
        // For example: write to database, send to external service, etc.
        Console.WriteLine(message); // Placeholder
    }
}
```

## AudioProcessingWorker

`AudioProcessingWorker` runs queued `ProcessingTask` instances asynchronously in the background. Use `Start` to begin processing, `EnqueueTask(ProcessingTask)` to add work, `GetQueueDepth` to inspect pending work, `ClearQueue` to remove and count pending tasks, `StopAsync` to stop gracefully, and `Dispose` to release the worker's resources.

### Usage Example

```csharp
using NAudioVisualizer.Workers;

var worker = new AudioProcessingWorker();

worker.Start();

worker.EnqueueTask(new ProcessingTask
{
    Name = "Analyze audio frame",
    ExecuteAsync = async cancellationToken =>
    {
        await ProcessAudioFrameAsync(cancellationToken);
    },
    OnComplete = () => Console.WriteLine("Audio frame processed."),
    OnError = exception => Console.WriteLine(exception.Message)
});

int pendingTasks = worker.GetQueueDepth();
Console.WriteLine($"Pending tasks: {pendingTasks}");

// Remove any work that has not started and get the number of removed tasks.
int clearedTasks = worker.ClearQueue();

await worker.StopAsync();
worker.Dispose();
```

## VisualizerTheme

`VisualizerTheme` defines the background, waveform gradient, and spectrogram palette used by a visualizer. Each `GradientStop(float position, uint color)` pairs a normalized position from `0` through `1` with an ARGB color (`0xAARRGGBB`); `VisualizerTheme(string name, uint backgroundColor, IReadOnlyList<GradientStop> waveformGradient, IReadOnlyList<GradientStop> spectrogramPalette)` requires a non-null, non-whitespace name and at least two stops in both gradient collections. Built-in themes are available through `VisualizerTheme.Presets.Classic`, `Accessible`, and `Monochrome`, while `ColorScheme.Dark`, `Light`, `Neon`, and `Grayscale` provide named wrappers whose `Theme` property exposes a `VisualizerTheme`.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Themes;

var customTheme = new VisualizerTheme(
    name: "Ocean",
    backgroundColor: 0xFF001122,
    waveformGradient: new[]
    {
        new GradientStop(0f, 0xFF006699),
        new GradientStop(1f, 0xFFCCFFFF)
    },
    spectrogramPalette: new[]
    {
        new GradientStop(0f, 0xFF001122),
        new GradientStop(0.5f, 0xFF0088CC),
        new GradientStop(1f, 0xFFFFFFFF)
    });

VisualizerTheme classic = VisualizerTheme.Presets.Classic;
VisualizerTheme accessible = VisualizerTheme.Presets.Accessible;
VisualizerTheme monochrome = VisualizerTheme.Presets.Monochrome;

ColorScheme darkScheme = ColorScheme.Dark;
ColorScheme lightScheme = ColorScheme.Light;
ColorScheme neonScheme = ColorScheme.Neon;
ColorScheme grayscaleScheme = ColorScheme.Grayscale;

VisualizerTheme darkTheme = darkScheme.Theme;
```

## GradientStop

`GradientStop` defines a single color stop in a gradient, combining a normalized position in the [0, 1] range with an ARGB color value.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Create a gradient stop at position 0.0 (start) with green color
var startStop = new GradientStop(0f, 0xFF00FF00);

// Create a gradient stop at position 1.0 (end) with blue color
var endStop = new GradientStop(1f, 0xFFFF0000);

// Use in a VisualizerTheme
var theme = new VisualizerTheme(
    name: "Custom Theme",
    backgroundColor: 0xFF000000,
    waveformGradient: new[] { startStop, endStop },
    spectrogramPalette: new[]
    {
        new GradientStop(0f, 0xFF000000),
        new GradientStop(1f, 0xFFFFFFFF)
    });
```

### GradientStopExtensions

Provides useful extension methods for GradientStop operations:

- `WithColor(uint newColor)` - Creates a new GradientStop with the same position but modified color
- `WithPosition(float newPosition)` - Creates a new GradientStop with the same color but modified position
- `GetArgbComponents(out byte alpha, out byte red, out byte green, out byte blue)` - Gets the ARGB color components
- `WithAlpha(byte alpha)` - Creates a new gradient stop with adjusted alpha/transparency
- `AdjustBrightness(float brightnessFactor)` - Creates a new gradient stop with adjusted brightness (0.0 to 2.0)
- `AdjustContrast(float contrastFactor)` - Creates a new gradient stop with adjusted contrast (0.0 to 2.0)
- `IndexIn(IReadOnlyList<GradientStop> stops)` - Gets the relative position of this gradient stop within a collection
- `IsFirst(IReadOnlyList<GradientStop> stops)` - Determines whether this gradient stop is the first stop in the collection
- `IsLast(IReadOnlyList<GradientStop> stops)` - Determines whether this gradient stop is the last stop in the collection
- `Next(IReadOnlyList<GradientStop> stops)` - Gets the next gradient stop in the collection, or null if this is the last stop
- `Previous(IReadOnlyList<GradientStop> stops)` - Gets the previous gradient stop in the collection, or null if this is the first stop
- `Interpolate(GradientStop other, float t)` - Creates a new gradient stop that is the color-interpolated version between this stop and another
- `HasSameColor(GradientStop other)` - Determines whether two gradient stops have the same color
- `HasSamePosition(GradientStop other)` - Determines whether two gradient stops have the same position
- `GetBrightness()` - Gets the perceived brightness of the gradient stop's color (0-255)
- `IsDark()` - Determines whether the gradient stop's color is considered dark (brightness < 128)
- `IsLight()` - Determines whether the gradient stop's color is considered light (brightness >= 128)

### GradientStopValidation

Provides validation helpers for GradientStop instances:

- `Validate(GradientStop? value)` - Validates a GradientStop instance and returns a list of human-readable problems
- `IsValid(GradientStop? value)` - Determines whether a GradientStop instance is valid
- `EnsureValid(GradientStop? value)` - Ensures that a GradientStop instance is valid, throwing an exception if it is not

## AudioBuffer

`AudioBuffer` is a circular buffer for storing audio data with efficient memory usage. It provides thread-safe operations for writing, reading, and managing audio samples with automatic overwriting of oldest samples when the buffer is full. The buffer tracks sample rate and channel count to enable duration calculations and provides statistics about buffer usage.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Create a buffer for stereo audio at 44.1kHz with capacity for 1 second of audio
var buffer = new AudioBuffer(capacity: 44100 * 2, sampleRate: 44100, channelCount: 2);

// Write audio samples to the buffer
float[] samples = new float[] { 0.1f, 0.2f, 0.3f, 0.4f };
buffer.Write(samples);

// Peek at samples without removing them
float[] peeked = buffer.Peek(2); // Returns first 2 samples

// Read and remove samples from the buffer
int actualRead;
float[] readSamples = buffer.Read(2, out actualRead); // Returns 2 samples, actualRead = 2

// Get all available samples
float[] allSamples = buffer.GetAll();

// Check buffer status
bool isFull = buffer.IsFull();
bool isEmpty = buffer.IsEmpty();
int availableSpace = buffer.AvailableSpace();

// Get duration of audio in buffer
double durationSeconds = buffer.GetDurationSeconds();

// Get buffer statistics
AudioBufferStats stats = buffer.GetStats();

// Clear the buffer
buffer.Clear();
```

## AudioDataConverter

## ProcessingTask

`ProcessingTask` represents a unit of work to be executed by the `AudioProcessingWorker`. It encapsulates an asynchronous operation, along with optional completion and error callbacks.

### Public Properties

- `Name` (string): The name of the task.
- `ExecuteAsync` (Func<CancellationToken, Task>): The asynchronous operation to perform.
- `OnError` (Action<Exception>?): Optional callback invoked when the task throws an exception.
- `OnComplete` (Action?): Optional callback invoked when the task completes successfully.
- `CreatedAt` (DateTime): The timestamp when the task was created (set automatically to UTC now).

### ProcessingTaskExtensions

The `ProcessingTaskExtensions` class provides extension methods for `ProcessingTask`.

#### ToJson(this ProcessingTask task)

Serializes the public scalar properties (Name and CreatedAt) of a `ProcessingTask` to a JSON string.

### Usage Example

```csharp
using NAudioVisualizer.Workers;
using NAudioVisualizer.Infrastructure;

// Create a worker (with optional logger)
var worker = new AudioProcessingWorker();

// Start the worker
worker.Start();

// Create a processing task using object initializer
var task = new ProcessingTask
{
    Name = "Analyze audio spectrum",
    ExecuteAsync = async token =>
    {
        // Placeholder for actual spectrum analysis
        await Task.Delay(50, token);
    },
    OnComplete = () => Console.WriteLine("Spectrum analysis complete."),
    OnError = ex => Console.WriteLine($"Analysis failed: {ex.Message}")
};

// Serialize the task for logging (using the extension method)
string taskJson = task.ToJson();
Console.WriteLine($"Serialized task: {taskJson}");

// Enqueue the task
worker.EnqueueTask(task);

// Optionally, check the queue depth
Console.WriteLine($"Tasks in queue: {worker.GetQueueDepth()}");

// Stop the worker when done
await worker.StopAsync();
worker.Dispose();
```

`AudioDataConverter` provides static helpers for converting between decibel and linear amplitude values, formatting frequencies, durations, and audio levels, converting float samples to and from 16-bit PCM, extracting and interleaving audio channels, calculating RMS and peak levels, normalizing samples, and applying gain.

### Usage Example

```csharp
using NAudioVisualizer.Infrastructure;

// Convert between decibels and linear amplitude.
float linear = AudioDataConverter.DbToLinear(-6f);
float referencedLinear = AudioDataConverter.DbToLinear(-6f, 0.5f);
float decibels = AudioDataConverter.LinearToDb(linear);
float referencedDecibels = AudioDataConverter.LinearToDb(referencedLinear, 0.5f);

// Format frequency, duration, and audio levels for display.
string frequency = AudioDataConverter.FormatFrequency(440f);
string duration = AudioDataConverter.FormatDuration(90d);
string level = AudioDataConverter.FormatAudioLevel(0.75f);
string levelDb = AudioDataConverter.FormatAudioLevelDb(0.5f);

float[] samples = [0.25f, -0.5f, 0.75f, -1f];

// Convert float samples to little-endian 16-bit PCM and back.
byte[] pcmBytes = AudioDataConverter.FloatToInt16Pcm(samples);
float[] decodedSamples = AudioDataConverter.Int16PcmToFloat(pcmBytes);

// Extract channels from interleaved audio and combine them again.
float[] interleaved = [0.1f, 0.2f, 0.3f, 0.4f];
float[] leftChannel = AudioDataConverter.ExtractChannel(interleaved, 0, 2);
float[] rightChannel = AudioDataConverter.ExtractChannel(interleaved, 1, 2);
float[] combinedChannels = AudioDataConverter.InterleaveChannels([leftChannel, rightChannel]);

// Measure, normalize, and adjust sample levels.
float rmsLevel = AudioDataConverter.CalculateRmsLevel(samples);
float peakLevel = AudioDataConverter.CalculatePeakLevel(samples);
float[] normalizedSamples = AudioDataConverter.NormalizeSamples(samples);
float[] gainedSamples = AudioDataConverter.ApplyGain(samples, -3f);
```

## ColorUtility

`ColorUtility` provides static helpers for converting between RGB and HSV color spaces, interpolating colors, mapping normalized values to viridis, jet, and grayscale palettes, adjusting brightness and saturation, finding complementary colors, and converting colors to and from six-digit hexadecimal strings.

### Usage Example

```csharp
using System.Drawing;
using NAudioVisualizer.Utilities;

// Convert normalized RGB components to HSV and back to 0-255 RGB components.
ColorUtility.RgbToHsv(0.2f, 0.4f, 0.8f, out float hue, out float saturation, out float value);
ColorUtility.HsvToRgb(hue, saturation, value, out float red, out float green, out float blue);

// Interpolate halfway between two colors.
Color midpoint = ColorUtility.LerpColor(Color.Blue, Color.Red, 0.5f);

// Map normalized values to visualization palettes.
Color viridis = ColorUtility.GetViririsColor(0.75f);
Color jet = ColorUtility.GetJetColor(0.5f);
Color grayscale = ColorUtility.GetGrayscale(0.25f);

// Adjust a color's brightness and saturation.
Color brighter = ColorUtility.AdjustBrightness(midpoint, 1.2f);
Color lessSaturated = ColorUtility.AdjustSaturation(midpoint, 0.5f);

// Find the opposite hue on the color wheel.
Color complementary = ColorUtility.GetComplementaryColor(midpoint);

// Convert between Color and #RRGGBB strings.
string hex = ColorUtility.ColorToHex(complementary);
Color parsed = ColorUtility.HexToColor(hex);
```

## MidiInputService

`MidiInputService` discovers MIDI input devices with `GetAvailableDevicesAsync(CancellationToken)`, opens and closes a selected device with `StartAsync(int, CancellationToken)` and `StopAsync()`, and raises the `NoteReceived` event with a `MidiNoteEventArgs.Note` value for each received note message. Call `Dispose()` when finished to release the active device and other resources; `MidiNoteEvent.GetNoteName(int)` returns a note name with its octave, while `MidiNoteEvent.GetFrequency(int)` calculates its equal-tempered frequency in hertz.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Services;

var midiInput = new MidiInputService();

IReadOnlyList<MidiDeviceInfo> devices =
    await midiInput.GetAvailableDevicesAsync();

midiInput.NoteReceived += (_, args) =>
{
    MidiNoteEvent note = args.Note;
    Console.WriteLine(
        $"{note.NoteName}: {note.Frequency:F2} Hz, velocity {note.Velocity}");
};

if (devices.Count > 0)
{
    await midiInput.StartAsync(devices[0].Index);

    // Receive note events until MIDI capture is no longer needed.
    await Task.Delay(TimeSpan.FromSeconds(10));

    await midiInput.StopAsync();
}

string middleCName = MidiNoteEvent.GetNoteName(60);
float concertPitchFrequency = MidiNoteEvent.GetFrequency(69);

midiInput.Dispose();
```

## AudioCaptureService

`AudioCaptureService` discovers audio input devices with `GetAvailableDevices()`, configures a selected device with `Initialize(int deviceIndex, int sampleRate, int channelCount)`, and controls capture with `StartRecordingAsync()` and `StopRecordingAsync()`. During capture, `GetCurrentMetadata()` returns the current `AudioMetadata`, `GetBufferedAudio()` returns a copy of the captured samples, `GetAudioBuffer()` provides the current `AudioBuffer`, and `ClearBuffer()` removes buffered samples. Subscribe to `FrameCaptured` to receive each `AudioFrameEventArgs.Frame` and to `DeviceStatusChanged` to receive availability and error details through `AudioDeviceEventArgs`; call `Dispose()` when finished to stop capture and release device and buffer resources.

### Usage Example

```csharp
using NAudioVisualizer.Services;

var audioCapture = new AudioCaptureService();

audioCapture.FrameCaptured += (_, args) =>
{
    if (args.Frame is not null)
    {
        Console.WriteLine("Captured an audio frame.");
    }
};

audioCapture.DeviceStatusChanged += (_, args) =>
{
    Console.WriteLine($"Device available: {args.IsAvailable}");

    if (args.Exception is not null)
    {
        Console.WriteLine(args.Exception.Message);
    }
};

var devices = audioCapture.GetAvailableDevices();

if (devices.Count > 0)
{
    audioCapture.Initialize(deviceIndex: 0, sampleRate: 48000, channelCount: 2);
    await audioCapture.StartRecordingAsync();

    await Task.Delay(TimeSpan.FromSeconds(5));

    var metadata = audioCapture.GetCurrentMetadata();
    float[]? samples = audioCapture.GetBufferedAudio();
    var buffer = audioCapture.GetAudioBuffer();

    Console.WriteLine($"Buffered samples: {samples?.Length ?? 0}");
    audioCapture.ClearBuffer();

    await audioCapture.StopRecordingAsync();
}

audioCapture.Dispose();
```

## ServiceContainer

`ServiceContainer` is a lightweight dependency injection container that registers singleton instances with `Register<T>(T)`, registers lazily created services with `RegisterFactory<T>(Func<ServiceContainer, T>)`, retrieves services with `Resolve<T>()`, checks registrations with `IsRegistered<T>()`, and removes them with `Unregister<T>()`. `ApplicationConfiguration.ConfigureServices()` creates the default application container, while `ApplicationConfiguration.ConfigureServices(ApplicationSettings)` accepts settings such as buffer size, sample rate, FFT size, target frame rate, logging, and session frame limits.

### Usage Example

```csharp
using NAudioVisualizer.Configuration;
using NAudioVisualizer.Data.Repositories;
using NAudioVisualizer.Services;

var container = new ServiceContainer();

// Register an existing singleton instance.
container.Register(new AudioSessionRepository());

// Register a service factory; the first resolved instance is cached.
container.RegisterFactory<AudioCaptureService>(
    serviceContainer => new AudioCaptureService());

bool hasRepository = container.IsRegistered<AudioSessionRepository>();
AudioSessionRepository? repository =
    container.Resolve<AudioSessionRepository>();
AudioCaptureService? captureService =
    container.Resolve<AudioCaptureService>();

bool removed = container.Unregister<AudioCaptureService>();

// Create the default application service container.
ServiceContainer defaultServices =
    ApplicationConfiguration.ConfigureServices();

// Or configure it with application settings.
var settings = new ApplicationSettings
{
    MaxAudioBufferSize = 384000,
    DefaultSampleRate = 48000,
    DefaultFftSize = 4096,
    TargetFps = 60,
    EnableLogging = true,
    MaxFramesPerSession = 10000
};

ServiceContainer configuredServices =
    ApplicationConfiguration.ConfigureServices(settings);
```

## ConfigurationManager

`ConfigurationManager` stores typed configuration values with `GetValue<T>(string, T?)` and `SetValue<T>(string, T)`, loads and persists the configured JSON file with `LoadSettings()` and `SaveSettings()`, restores built-in settings with `ResetToDefaults()`, describes the current values with `GetConfigurationSummary()`, and transfers settings to or from another JSON file with `ExportSettings(string)` and `ImportSettings(string)`.

### Usage Example

```csharp
using NAudioVisualizer.Configuration;
using NAudioVisualizer.Infrastructure;

var logger = new Logger();
var configuration = new ConfigurationManager(logger, "settings.json");

// Read and update typed values.
int sampleRate = configuration.GetValue<int>("audio.sampleRate", 44100);
configuration.SetValue("audio.sampleRate", 48000);

// Reload values from, or save values to, the configured JSON file.
configuration.LoadSettings();
configuration.SaveSettings();

// Restore the built-in defaults and inspect the current configuration.
configuration.ResetToDefaults();
string summary = configuration.GetConfigurationSummary();
Console.WriteLine(summary);

// Export the current values and import values from another JSON file.
configuration.ExportSettings("settings-backup.json");
configuration.ImportSettings("settings-backup.json");
```

## CacheManager

`CacheManager<TKey, TValue>` stores typed values in a size-limited LRU cache. `Set(TKey, TValue, TimeSpan?)` adds or replaces an entry with an optional expiration, `TryGetValue(TKey, out TValue?)` and `GetOrDefault(TKey, TValue?)` retrieve values, `Contains(TKey)` checks for an unexpired entry, `Remove(TKey)` removes an entry, and `RemoveExpiredEntries()` clears expired entries. `GetStatistics()` returns cache usage, hit, miss, eviction, and expiration statistics, while `ResetStatistics()` resets those counters.

### Usage Example

```csharp
using NAudioVisualizer.Caching;

var cache = new CacheManager<string, string>(
    maxSize: 100,
    defaultExpiration: TimeSpan.FromMinutes(30));

// Store an entry with a custom expiration.
cache.Set("current-track", "Example Song", TimeSpan.FromMinutes(5));

if (cache.TryGetValue("current-track", out string? track))
{
    Console.WriteLine(track);
}

string? artist = cache.GetOrDefault("current-artist", "Unknown Artist");
bool hasCurrentTrack = cache.Contains("current-track");
bool removed = cache.Remove("current-track");

int expiredEntryCount = cache.RemoveExpiredEntries();

CacheStatistics statistics = cache.GetStatistics();
Console.WriteLine(
    $"Hits: {statistics.Hits}, misses: {statistics.Misses}, " +
    $"evictions: {statistics.Evictions}, expirations: {statistics.Expirations}");

cache.ResetStatistics();
```

## EventBus

`EventBus` is a central, thread-safe event bus for the application that implements the pub-sub pattern. It decouples event publishers from subscribers and uses weak references internally to automatically clean up dead subscriptions and prevent memory leaks. It provides `Subscribe<T>(Action<T>)` to register handlers (returning an `IDisposable` for easy unsubscription), `Publish<T>(T)` to broadcast events to all active subscribers, `GetSubscriberCount<T>()` to inspect registration counts, `UnsubscribeAll<T>()` to remove handlers for a specific event type, `Clear()` to remove all subscriptions, and `Dispose()` to release resources.

### Usage Example

```csharp
using NAudioVisualizer.Events;

// Create an event bus instance
var eventBus = new EventBus();

// Subscribe to events (returns an IDisposable for cleanup)
var subscription = eventBus.Subscribe<MyEvent>(e =>
{
    Console.WriteLine($"Received event: {e.Data}");
});

// Publish an event to all subscribers
eventBus.Publish(new MyEvent { Data = "Hello" });

// Check subscriber count
int count = eventBus.GetSubscriberCount<MyEvent>();

// Unsubscribe all handlers for a specific event type
eventBus.UnsubscribeAll<MyEvent>();

// Clear all subscriptions
eventBus.Clear();

// Dispose the event bus to release resources and clean up weak references
eventBus.Dispose();
```

## SpectrogramAnalyzer

`SpectrogramAnalyzer` builds time-frequency data from ordered audio frames with `BuildSpectrogram(AudioFrame[], int, int)` and supports streaming analysis through a bounded rolling buffer using `AddSpectrumFrame(SpectrumData)`, `GetCurrentSpectrogram()`, and `SetBufferSize(int)`. It can extract frequency and time slices with `GetFrequencySlice(SpectrogramData, float)` and `GetTimeSlice(SpectrogramData, double)`, calculate frame-to-frame spectral change with `CalculateSpectralFlux(SpectrogramData)`, and locate transient onset frame indices with `DetectTransients(SpectrogramData, float)`.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Services;

var spectrogramAnalyzer = new SpectrogramAnalyzer();

// Build a spectrogram from an ordered array of captured audio frames.
AudioFrame[] audioFrames = GetAudioFrames();
SpectrogramData spectrogram = spectrogramAnalyzer.BuildSpectrogram(
    audioFrames,
    fftSize: 2048,
    hopSize: 512);

// Extract magnitudes over time at 1 kHz and across frequencies at 0.25 seconds.
float[] frequencySlice = spectrogramAnalyzer.GetFrequencySlice(
    spectrogram,
    frequencyHz: 1000f);
float[] timeSlice = spectrogramAnalyzer.GetTimeSlice(
    spectrogram,
    timeSeconds: 0.25);

// Measure spectral change and detect strong local peaks in that curve.
float[] spectralFlux = spectrogramAnalyzer.CalculateSpectralFlux(spectrogram);
List<int> transientFrames = spectrogramAnalyzer.DetectTransients(
    spectrogram,
    threshold: 0.5f);

// Streaming mode keeps only the newest spectrum frames.
var spectrumAnalyzer = new SpectrumAnalyzer();
spectrogramAnalyzer.SetBufferSize(maxFrames: 200);

SpectrumData spectrumFrame = spectrumAnalyzer.AnalyzeSpectrum(audioFrames[0]);
spectrogramAnalyzer.AddSpectrumFrame(spectrumFrame);

SpectrogramData? currentSpectrogram =
    spectrogramAnalyzer.GetCurrentSpectrogram();
```

## WaveformService

`WaveformService` creates renderable waveform data with `GenerateWaveform(AudioFrame, int)`, reduces sample data with `DownsampleSamples(float[], int)` or min/max buckets with `DownsampleMinMax(float[], int)`, normalizes waveforms with `NormalizeWaveform(WaveformData)`, calculates peaks with `CalculatePeakValues(float[], int)`, smooths samples with `ApplySmoothingFilter(float[], int)`, and counts signal transitions with `CountZeroCrossings(float[])`. It also provides waveform navigation through `ApplyZoomWindow(WaveformData, long, long)`, `ZoomIn(WaveformData, long?)`, `ZoomOut(WaveformData, long?)`, `Pan(WaveformData, long)`, and `GetZoomWindow(WaveformData, out long, out long)`.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Services;

var waveformService = new WaveformService();
var frame = new AudioFrame(
    samples: new[] { -0.8f, -0.2f, 0.4f, 1.0f, 0.3f, -0.5f, -1.0f, 0.2f },
    channelCount: 1,
    sampleRate: 48000,
    frameIndex: 0);

// Generate and normalize waveform data.
WaveformData waveform = waveformService.GenerateWaveform(
    frame,
    downsamplingFactor: 1);
waveformService.NormalizeWaveform(waveform);

float[] samples = waveform.GetData();

// Prepare reduced and analyzed representations for rendering.
float[] averaged = waveformService.DownsampleSamples(samples, factor: 2);
(float min, float max)[] minMax = waveformService.DownsampleMinMax(
    samples,
    targetBuckets: 4);
float[] peaks = waveformService.CalculatePeakValues(samples, peakCount: 4);
float[] smoothed = waveformService.ApplySmoothingFilter(samples, windowSize: 3);
int zeroCrossings = waveformService.CountZeroCrossings(samples);

// Apply and inspect zoom and pan operations.
waveformService.ApplyZoomWindow(waveform, startSample: 1, lengthSamples: 4);
waveformService.ZoomIn(waveform, zoomCenterSample: 2);
waveformService.ZoomOut(waveform);
waveformService.Pan(waveform, samplesToMove: 1);

bool isZoomed = waveformService.GetZoomWindow(
    waveform,
    out long startSample,
    out long lengthSamples);
```

## SpectrumAnalyzer

`SpectrumAnalyzer` creates FFT magnitude data from an `AudioFrame` with `AnalyzeSpectrum(AudioFrame, int)`, converts and smooths spectrum data in place with `ConvertToLogScale(SpectrumData, float)` and `SmoothSpectrum(SpectrumData, int)`, identifies its strongest frequency with `FindDominantFrequency(SpectrumData)`, and calculates its center of mass with `CalculateSpectralCentroid(SpectrumData)`. It also summarizes the spectrum through logarithmically spaced averages with `CalculateBandEnergies(SpectrumData, int)` and normalized bass, mid, and treble energy with `ExtractFrequencyBands(SpectrumData)`. Per-bin peak holds are controlled by `PeakHoldDecayDbPerSecond`, updated with `UpdatePeakHolds(SpectrumData, double)`, read with `GetPeakHolds()`, and cleared with `ResetPeakHolds()`.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Services;

var analyzer = new SpectrumAnalyzer
{
    PeakHoldDecayDbPerSecond = 10f
};

AudioFrame audioFrame = GetAudioFrame();
SpectrumData spectrum = analyzer.AnalyzeSpectrum(audioFrame, fftSize: 2048);

// Convert magnitudes to dB and reduce visual noise between adjacent bins.
analyzer.ConvertToLogScale(spectrum, referenceValue: 1f);
analyzer.SmoothSpectrum(spectrum, windowSize: 3);

float dominantFrequency = analyzer.FindDominantFrequency(spectrum);
float spectralCentroid = analyzer.CalculateSpectralCentroid(spectrum);
float[] bandEnergies = analyzer.CalculateBandEnergies(spectrum, bandCount: 8);
FrequencyBands frequencyBands = analyzer.ExtractFrequencyBands(spectrum);

// Update peak holds once per rendered frame, then read or reset them.
analyzer.UpdatePeakHolds(spectrum, elapsedSeconds: 1.0 / 60.0);
float[]? peakHolds = analyzer.GetPeakHolds();
analyzer.ResetPeakHolds();
```

## Validation Helpers

This section provides an overview of all validation classes in the `src/` directory. Each validation class offers methods to validate specific domain objects and return lists of validation problems (empty if valid).

| Validation Class | Methods | Description |
|------------------|---------|-------------|
| `AudioDeviceValidation` | `Validate(AudioDevice)`, `IsValid(AudioDevice)`, `EnsureValid(AudioDevice)` | Validates AudioDevice instances including GUID, name, device index, manufacturer, channel count, sample rates, bit depth, status check time, and capabilities |
| `AudioFrameValidation` | `Validate(AudioFrame)`, `IsValid(AudioFrame)`, `EnsureValid(AudioFrame)` | Validates AudioFrame instances including ID, samples (null, empty, NaN, infinity), channel count, sample rate, timestamp (UTC), frame index, duration, peak amplitude, and RMS energy |
| `GradientStopValidation` | `Validate(GradientStop)`, `IsValid(GradientStop)`, `EnsureValid(GradientStop)` | Validates GradientStop instances including position range [0,1] and color validation (ARGB format) |
| `AudioStreamExceptionValidation` | `Validate(AudioStreamException)`, `IsValid(AudioStreamException)`, `EnsureValid(AudioStreamException)` | Validates AudioStreamException instances including ErrorCode enum validation and message/not-null checks |
| `ConfigurationManagerValidation` | `Validate(ConfigurationManager)`, `IsValid(ConfigurationManager)`, `EnsureValid(ConfigurationManager)` | Validates ConfigurationManager instances including numeric ranges (sample rate, channel count, bit depth, FFT size, FPS, brightness, contrast, display dimensions), boolean settings, and string settings (export format, logging level) |
| `SpectrogramAnalyzerValidation` | `Validate(SpectrogramAnalyzer)`, `IsValid(SpectrogramAnalyzer)`, `EnsureValid(SpectrogramAnalyzer)` | Validates SpectrogramAnalyzer instances by checking internal state via public API (buffer frame count) |
| `PathUtilityValidation` | See PathUtility section above | Validates PathUtility operations including path normalization, combination, absolute/relative conversion, trailing separator handling, file enumeration, directory retrieval, path validation, directory size calculation, and unique filename generation |

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Configuration;

// Validate an audio device
var device = new AudioDevice 
{
    Id = Guid.NewGuid(),
    Name = "Microphone",
    DeviceIndex = 0,
    Manufacturer = "Test Corp",
    ChannelCount = 2,
    SupportedSampleRates = new List<int> { 44100, 48000 },
    DefaultSampleRate = 44100,
    BitDepth = 16,
    LastStatusCheck = DateTime.UtcNow,
    Capabilities = DeviceCapabilities.Input
};

var deviceProblems = AudioDeviceValidation.Validate(device);
if (deviceProblems.Count == 0)
{
    Console.WriteLine("Audio device is valid");
}
else
{
    foreach (var problem in deviceProblems)
    {
        Console.WriteLine($"Validation issue: {problem}");
    }
}

// Using EnsureValid to throw on validation failure
try
{
    AudioDeviceValidation.EnsureValid(device);
}
catch (ArgumentException ex)
{
    Console.WriteLine($"Validation failed: {ex.Message}");
}
```

## JSON Serialization Helpers

The following extension classes provide `System.Text.Json` serialization and deserialization capabilities for various domain models, services, and utilities across the application.

| Class | Methods | Description |
|---|---|---|
| `AudioBufferJsonExtensions` | `ToJson`, `FromJson`, `TryFromJson` | Serializes and deserializes `AudioBuffer` instances. |
| `AudioDeviceJsonExtensions` | `ToJson` | Serializes `AudioDevice` essential properties. |
| `AudioFrameJsonExtensions` | `ToJson` | Serializes `AudioFrame` metadata and optionally raw samples. |
| `AudioMetadataJsonExtensions` | `ToJson` | Serializes `AudioMetadata` with camelCase naming. |
| `MidiNoteEventJsonExtensions` | `ToJson` | Serializes `MidiNoteEvent` to JSON. |
| `SpectrogramDataJsonExtensions` | `ToJson` | Serializes `SpectrogramData` metadata and optionally the data matrix. |
| `SpectrumDataJsonExtensions` | `ToJson` | Serializes `SpectrumData` to a JSON string. |
| `VisualizationDataJsonExtensions` | `ToJson`, `FromJson`, `TryFromJson` | Serializes and deserializes abstract `VisualizationData` types. |
| `VisualizationSettingsJsonExtensions` | `ToJson` | Serializes `VisualizationSettings` to JSON. |
| `WaveformDataJsonExtensions` | `ToJson` | Serializes `WaveformData` properties and data points. |
| `ColorSchemeJsonExtensions` | `ToJson` | Serializes `ColorScheme` including theme and gradients. |
| `AudioCaptureStartedEventJsonExtensions` | `ToJson`, `FromJson`, `TryFromJson` | Serializes and deserializes `AudioCaptureStartedEvent`. |
| `EventPublisherJsonExtensions` | `ToJson`, `FromJson`, `TryFromJson` | Serializes and deserializes `EventPublisher` state and subscriber counts. |
| `ServiceContainerJsonExtensions` | `ToJson`, `FromJson`, `TryFromJson` | Serializes and deserializes `ServiceContainer` registered types. |
| `MidiInputServiceJsonExtensions` | `ToJson`, `FromJson`, `TryFromJson` | Serializes and deserializes `MidiInputService` state. |
| `AudioDataConverterJsonExtensions` | `ToJson<T>`, `FromJson<T>`, `TryFromJson<T>` | Generic JSON serialization and deserialization helpers. |
| `MathUtilityJsonExtensions` | `ToJson`, `FromJson`, `TryFromJson` | Serializes and deserializes `MathUtility` type information. |

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Serialize an AudioBuffer to JSON
var buffer = new AudioBuffer(capacity: 1024, sampleRate: 44100, channelCount: 2);
string json = buffer.ToJson(indented: true);

// Deserialize back to an AudioBuffer
var restoredBuffer = AudioBufferJsonExtensions.FromJson(json);
if (restoredBuffer != null)
{
    Console.WriteLine($"Restored buffer capacity: {restoredBuffer.Capacity}");
}
```

## VST Plugin Model

The VST plugin model provides a comprehensive set of types for managing plugin metadata, parameters, automation, and presets.

### Enums

- `VstPluginState` - Lifecycle states for a VST plugin instance (`Unloaded`, `Loaded`, `Initializing`, `Active`, `Suspended`, `Error`).
- `VstPluginCategory` - Functional categories for classifying plugins (`Undefined`, `Effect`, `Synth`, `Analyzer`, `Spatial`, `Mastering`, `Dynamics`, `EQ`, `Reverb`, `Delay`, `Distortion`, `Modulation`).
- `VstAutomationInterpolation` - Interpolation curves for automation lanes (`Linear`, `CubicSpline`, `Step`, `Cosine`).

### Core Types

- `VstParameter` - Represents a single automatable control. Tracks raw and normalised values (`0.0`–`1.0`), labels, units, and read-only/automated states. Includes `DenormalizeValue` for converting UI values back to the plugin's domain.
- `VstParameterAutomationPoint` - A single timed value on an automation lane, storing `PositionSeconds`, `Value`, and the `Interpolation` shape to apply toward the next point.
- `VstParameterAutomationLane` - A thread-safe, ordered collection of automation points for a specific plugin parameter. Supports adding/removing points, evaluating interpolated values at any timeline position, and clearing the lane.
- `VstPreset` - A complete, named snapshot of a plugin's parameter state. Supports categories, tags, factory flags, author metadata, and stores parameter state either as raw binary chunks or explicit normalised values.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Define a parameter
var cutoffParam = new VstParameter(
    id: 0,
    name: "Cutoff",
    label: "Hz",
    units: "Hz",
    minValue: 20f,
    maxValue: 20000f,
    defaultValue: 1000f);

// Create an automation lane for this parameter
var lane = new VstParameterAutomationLane
{
    PluginId = Guid.NewGuid(),
    ParameterId = 0,
    ParameterName = "Cutoff"
};

// Add automation points with different interpolation curves
lane.AddPoint(0.0, 0.0f, VstAutomationInterpolation.Linear);
lane.AddPoint(2.5, 0.8f, VstAutomationInterpolation.Cosine);
lane.AddPoint(5.0, 0.2f, VstAutomationInterpolation.Step);

// Evaluate the lane at a specific time (e.g., 3.0 seconds)
float? valueAt3s = lane.Evaluate(3.0);

// Remove a point and clear the lane if needed
lane.RemovePoint(2.5);
lane.Clear();
```

## Exceptions

This section documents the custom exception classes used throughout the NAudioVisualizer application for handling various error conditions in audio processing, device management, and visualization rendering.

### AudioDeviceException

Thrown when an audio device is not found or inaccessible.

#### Properties
- `DeviceIndex`: The index of the audio device that caused the error (nullable)

#### Constructors
- `AudioDeviceException(string message)` - Basic constructor with error message
- `AudioDeviceException(string message, int deviceIndex)` - Constructor with message and device index
- `AudioDeviceException(string message, Exception innerException)` - Constructor with message and inner exception
- `AudioDeviceException(string message, int deviceIndex, Exception innerException)` - Constructor with message, device index, and inner exception

#### Extension Methods (AudioDeviceExceptionExtensions)
- `GetDeviceIndexOrDefault(int defaultValue = -1)` - Returns the device index if set; otherwise returns the supplied defaultValue
- `WithMessage(string newMessage)` - Creates a new AudioDeviceException with the same device index but a different message
- `ToLogString()` - Returns a formatted string suitable for logging purposes
- `HasDeviceIndex()` - Indicates whether the exception carries a device index

### AudioStreamException

Thrown when an error occurs during audio streaming or capture.

#### Properties
- `ErrorCode`: Error code for categorization (AudioStreamErrorCode enum)

#### Constructors
- `AudioStreamException(string message)` - Basic constructor with error message (sets ErrorCode to Unknown)
- `AudioStreamException(string message, AudioStreamErrorCode errorCode)` - Constructor with message and error code
- `AudioStreamException(string message, Exception innerException)` - Constructor with message and inner exception (sets ErrorCode to Unknown)
- `AudioStreamException(string message, AudioStreamErrorCode errorCode, Exception innerException)` - Constructor with message, error code, and inner exception

#### AudioStreamErrorCode Enum
- `Unknown` = 0 - An unknown error occurred
- `BufferOverflow` = 1 - The audio buffer overflowed
- `BufferUnderrun` = 2 - The audio buffer underran
- `DeviceDisconnected` = 3 - The audio device was disconnected
- `FormatUnsupported` = 4 - The audio format is not supported
- `PermissionDenied` = 5 - Permission to access the audio device was denied
- `InitializationFailed` = 6 - Failed to initialize the audio device or stream
- `HardwareError` = 7 - A hardware error occurred

#### Extension Methods (AudioStreamExceptionExtensions)
- `GetDetailedErrorMessage()` - Creates a detailed error message that includes the error code and any inner exception information
- `IsRecoverable()` - Determines whether the exception represents a recoverable audio stream error
- `IsFatal()` - Determines whether the exception represents a fatal audio stream error that cannot be recovered
- `WithMessage(string newMessage)` - Creates a new exception with the same error code but a modified message
- `GetUserFriendlyMessage()` - Gets a user-friendly description of the error code

#### Validation Helper (AudioStreamExceptionValidation)
- `Validate(AudioStreamException value)` - Validates an AudioStreamException instance and returns a list of validation problems
- `IsValid(AudioStreamException value)` - Determines whether an AudioStreamException instance is valid
- `EnsureValid(AudioStreamException value)` - Ensures that an AudioStreamException instance is valid, throwing an ArgumentException if not

### VisualizationException

Thrown when an error occurs during visualization generation or rendering.

#### Properties
- `VisualizationType`: Type of visualization that failed

#### Constructors
- `VisualizationException(string message)` - Basic constructor with error message
- `VisualizationException(string message, string visualizationType)` - Constructor with message and visualization type
- `VisualizationException(string message, Exception innerException)` - Constructor with message and inner exception
- `VisualizationException(string message, string visualizationType, Exception innerException)` - Constructor with message, visualization type, and inner exception

#### Extension Methods (VisualizationExceptionExtensions)
- `GetFormattedMessage()` - Returns a formatted message that includes the exception message and the associated visualization type, if available
- `IsVisualizationType(string visualizationType)` - Determines whether the exception is associated with a specific visualization type
- `WithVisualizationType(string visualizationType)` - Creates a new VisualizationException with the same message and inner exception, but with the specified visualization type

### Usage Example

```csharp
using NAudioVisualizer.Exceptions;

// Example: Handling audio device exceptions
try
{
    var device = GetAudioDevice(-1); // Invalid device index
}
catch (AudioDeviceException ex) when (ex.HasDeviceIndex())
{
    Console.WriteLine($"Audio device error for device {ex.DeviceIndex}: {ex.Message}");
    // Log detailed information
    Logger.Error(ex.ToLogString());
}
catch (AudioDeviceException ex)
{
    Console.WriteLine($"Audio device error: {ex.Message}");
}

// Example: Handling audio stream exceptions with recovery logic
try
{
    StartAudioCapture(deviceIndex, sampleRate, channelCount);
}
catch (AudioStreamException ex) when (ex.IsRecoverable())
{
    Console.WriteLine($"Recoverable audio error: {ex.GetUserFriendlyMessage()}");
    // Attempt recovery or retry
    RetryAudioCapture();
}
catch (AudioStreamException ex) when (ex.IsFatal())
{
    Console.WriteLine($"Fatal audio error: {ex.GetUserFriendlyMessage()}");
    // Notify user and potentially shut down
    NotifyUserOfAudioFailure(ex.GetUserFriendlyMessage());
}

// Example: Using validation helpers
var streamException = new AudioStreamException("Buffer underrun occurred", AudioStreamErrorCode.BufferUnderrun);
var validationProblems = streamException.Validate();
if (validationProblems.Count == 0)
{
    Console.WriteLine("AudioStreamException is valid");
}
else
{
    foreach (var problem in validationProblems)
    {
        Console.WriteLine($"Validation issue: {problem}");
    }
}

// Example: Visualization exception with type information
try
{
    GenerateWaveformVisualization(audioData);
}
catch (VisualizationException ex)
{
    var formattedMessage = ex.GetFormattedMessage();
    Console.WriteLine(formattedMessage);
    // Add visualization type if missing
    if (string.IsNullOrEmpty(ex.VisualizationType))
    {
        ex = ex.WithVisualizationType("Waveform");
    }
}
```

## VisualizationData (base class)

`VisualizationData` is an abstract base class for all visualization data types (waveform, spectrum, spectrogram) in the NAudioVisualizer domain model. It defines common properties and abstract methods that derived classes must implement.

### Abstract Members

- `GetData()` - Returns the visualization data as a float array
- `Normalize()` - Normalizes the visualization data to 0-1 range
- `IsValid()` - Validates that the visualization data is consistent

### Shared Properties

- `Id` - Unique identifier for this visualization data (Guid)
- `VisualizationType` - Type of visualization (Waveform, Spectrum, Spectrogram)
- `GeneratedAt` - Timestamp when this visualization was generated
- `SourceFrame` - The audio frame from which this visualization was derived
- `DataPointCount` - Number of data points in this visualization
- `MinValue` - Minimum value in the visualization data
- `MaxValue` - Maximum value in the visualization data
- `IsNormalized` - Whether this visualization data has been normalized to 0-1 range

### VisualizationType Enum

The `VisualizationType` enumeration defines the supported visualization types:
- `Waveform` - Represents waveform visualization data
- `Spectrum` - Represents spectrum visualization data
- `Spectrogram` - Represents spectrogram visualization data

### Derived Classes

Classes that derive from `VisualizationData` include:
- `WaveformData` - Represents audio waveform visualization data
- `SpectrumData` - Represents audio spectrum visualization data
- `SpectrogramData` - Represents audio spectrogram visualization data

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Example of polymorphic usage with VisualizationData base class
public void ProcessVisualization(VisualizationData visualization)
{
    // Access common properties
    Console.WriteLine($"Visualization ID: {visualization.Id}");
    Console.WriteLine($"Type: {visualization.VisualizationType}");
    Console.WriteLine($"Generated at: {visualization.GeneratedAt}");
    Console.WriteLine($"Data points: {visualization.DataPointCount}");
    
    // Validate the visualization data
    if (!visualization.IsValid())
    {
        throw new InvalidOperationException("Invalid visualization data");
    }
    
    // Get the raw data
    float[] data = visualization.GetData();
    
    // Normalize if needed
    if (!visualization.IsNormalized)
    {
        visualization.Normalize();
    }
    
    // Process the data...
}

// Usage with concrete types
var waveform = new WaveformData(samples, 1, 44100);
ProcessVisualization(waveform);

var spectrum = new SpectrumData(magnitudes, 44100, 2048);
ProcessVisualization(spectrum);
```

## SpectrogramData

`SpectrogramData` represents spectrogram visualization data (time-frequency representation). It inherits from `VisualizationData` and provides properties for FFT parameters, color mapping, and methods for accessing spectrogram data.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Create spectrogram data from a 2D magnitude matrix
float[][] spectrogramMatrix = new float[100][]; // 100 time frames
for (int i = 0; i < 100; i++)
{
    spectrogramMatrix[i] = new float[512]; // 512 frequency bins
    // Fill with magnitude data...
}

var spectrogram = new SpectrogramData(
    spectrogramMatrix,
    sampleRate: 44100,
    fftSize: 2048,
    hopSize: 512);

// Access properties
Console.WriteLine($"Time frames: {spectrogram.TimeFrames}");
Console.WriteLine($"Frequency bins: {spectrogram.FrequencyBins}");
Console.WriteLine($"Sample rate: {spectrogram.SampleRate} Hz");
Console.WriteLine($"FFT size: {spectrogram.FftSize}");
Console.WriteLine($"Hop size: {spectrogram.HopSize}");
Console.WriteLine($"Time per frame: {spectrogram.TimePerFrame:F3} seconds");
Console.WriteLine($"Frequency resolution: {spectrogram.FrequencyResolution:F2} Hz/bin");

// Get spectrogram data
float[] flattenedData = spectrogram.GetData(); // Flattened magnitude data

// Get a single time frame as a spectrum
float[] timeFrame = spectrogram.GetTimeFrame(10); // Spectrum at time index 10

// Get a frequency slice across all time frames
float[] frequencySlice = spectrogram.GetFrequencySlice(100); // Magnitudes for frequency bin 100 over time

// Add spectrum frames
var spectrum = new SpectrumData(new float[512], 44100, 2048);
spectrogram.AddSpectrumFrame(spectrum);

// Get all spectrum frames
IReadOnlyList<SpectrumData> frames = spectrogram.GetSpectrumFrames();

// Normalize spectrogram data to 0-1 range
spectrogram.Normalize();

// Apply logarithmic scaling to spectrogram magnitudes
spectrogram.ApplyLogScale(); // Default reference value of 1f
spectrogram.ApplyLogScale(0.00001f); // Custom reference value

// Validate spectrogram data integrity
bool isValid = spectrogram.IsValid();
```

### JSON Serialization

`SpectrogramData` provides JSON serialization extensions through `SpectrogramDataJsonExtensions`:

```csharp
using NAudioVisualizer.Domain.Models;

// Serialize spectrogram metadata only
string json = spectrogram.ToJson();

// Serialize spectrogram metadata and flattened data
string jsonWithData = spectrogram.ToJson(includeMatrix: true);
```

The JSON output includes:
- TimeFrames: Number of time frames
- FrequencyBins: Number of frequency bins
- SampleRate: Sample rate of source audio
- FftSize: FFT size used for each spectrum frame
- HopSize: Hop size between consecutive frames
- ColormapType: Color mapping mode for visualization
- Frames: Flattened spectrogram data (when includeMatrix is true)

## SpectrumData

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Create spectrum data with sample magnitudes and frequencies
var magnitudes = new float[] { 1f, 2f, 3f, 4f };
var frequencies = new float[] { 100f, 200f, 300f, 400f };
var spectrum = new SpectrumData(magnitudes, frequencies, 44100, 2048);

// Access properties
Console.WriteLine($"Sample rate: {spectrum.SampleRate} Hz");
Console.WriteLine($"FFT size: {spectrum.FftSize}");
Console.WriteLine($"Window type: {spectrum.WindowType}");
Console.WriteLine($"Is log scale: {spectrum.IsLogScale}");
Console.WriteLine($"Frequency resolution: {spectrum.FrequencyResolution} Hz/bin");
Console.WriteLine($"Peak frequency: {spectrum.PeakFrequency} Hz");
Console.WriteLine($"Peak magnitude: {spectrum.PeakMagnitude}");

// Get magnitude spectrum data
var data = spectrum.GetData();
Console.WriteLine($"Magnitude data length: {data.Length}");

// Get frequency values for each magnitude bin
var freqValues = spectrum.GetFrequencies();
Console.WriteLine($"Frequency data length: {freqValues.Length}");

// Convert magnitude values to logarithmic scale (dB)
spectrum.ConvertToLogScale();
Console.WriteLine($"After log conversion - Is log scale: {spectrum.IsLogScale}");

// Normalize spectrum data to 0-1 range
spectrum.Normalize();
Console.WriteLine($"After normalization - Min: {spectrum.MinValue}, Max: {spectrum.MaxValue}, Is normalized: {spectrum.IsNormalized}");

// Apply smoothing to the spectrum using moving average
spectrum.SmoothSpectrum(windowSize: 3);
Console.WriteLine($"After smoothing - Peak frequency: {spectrum.PeakFrequency} Hz");

// Validate the spectrum data integrity
bool isValid = spectrum.IsValid();
Console.WriteLine($"Spectrum data is valid: {isValid}");

// Use extension methods
bool hasValidPeak = spectrum.HasValidPeak();
Console.WriteLine($"Has valid peak: {hasValidPeak}");

int peakIndex = spectrum.GetPeakFrequencyIndex();
Console.WriteLine($"Peak frequency index: {peakIndex}");

// Normalize the spectrum data to a maximum magnitude of 1
spectrum.NormalizeToOne();

// JSON serialization
string json = spectrum.ToJson();
string jsonIndented = spectrum.ToJson(indented: true);
```

## MidiNoteEvent

`MidiNoteEvent` represents a single MIDI note event captured from a MIDI input device, including pitch identity, velocity, and derived visualization properties.

### Properties

- `Channel`: Gets the MIDI channel (1–16) on which the note was received.
- `NoteNumber`: Gets the MIDI note number (0–127) identifying the pitch.
- `NoteName`: Gets the human-readable note name including octave, e.g. "A4" or "C#3".
- `Velocity`: Gets the note velocity (0–127). A zero velocity on a NoteOn command is treated as NoteOff.
- `IsNoteOn`: Gets a value indicating whether this is a note-on (key press) event.
- `Frequency`: Gets the fundamental frequency in Hz derived from equal-temperament tuning (A4 = 440 Hz).
- `Timestamp`: Gets the UTC timestamp at which the event was received from the device.
- `DeviceIndex`: Gets the zero-based index of the MIDI input device that produced this event.

### Methods

- `GetNoteName(int noteNumber)`: Returns the standard note name for the given MIDI note number.
- `GetFrequency(int noteNumber)`: Calculates the fundamental frequency in Hz for a given MIDI note number using equal-temperament tuning with A4 (note 69) anchored at 440 Hz.
- `IsValid()`: Determines whether this event contains valid MIDI data.

### Related Classes

- `MidiDeviceInfo`: Describes a MIDI input device available on the current system.
- `MidiNoteEventExtensions`: Provides extension methods for `MidiNoteEvent` to simplify common MIDI event operations.
- `MidiNoteEventJsonExtensions`: Provides JSON serialization extensions for `MidiNoteEvent`.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Creating a MidiNoteEvent
var noteEvent = new MidiNoteEvent
{
    Channel = 1,
    NoteNumber = 60, // Middle C
    Velocity = 100,
    IsNoteOn = true,
    DeviceIndex = 0
};

// Accessing properties
Console.WriteLine($"Note: {noteEvent.NoteName}"); // "C3"
Console.WriteLine($"Frequency: {noteEvent.Frequency:F2} Hz"); // ~261.63 Hz
Console.WriteLine($"Is valid: {noteEvent.IsValid()}"); // true

// Using static methods
string noteName = MidiNoteEvent.GetNoteName(69); // "A4"
float frequency = MidiNoteEvent.GetFrequency(60); // ~261.63 Hz

// Using extension methods
bool isPressed = noteEvent.IsNotePressed(); // true
string readable = noteEvent.ToReadableString(); // "C3 (Channel 1, Velocity 100)"
string json = noteEvent.ToJson(indented: true);
```

## ColorScheme

`ColorScheme` provides predefined color scheme presets for audio visualization. Each preset bundles a `VisualizerTheme` with a descriptive name and a suggested `BackgroundStyle` hint. The class includes built-in Dark, Light, Neon, and Grayscale schemes, along with extension methods for querying and formatting.

### Usage Example

```csharp
using NAudioVisualizer.Themes;

// Access predefined color schemes
ColorScheme dark = ColorScheme.Dark;
ColorScheme light = ColorScheme.Light;
ColorScheme neon = ColorScheme.Neon;
ColorScheme grayscale = ColorScheme.Grayscale;

// Check scheme properties
Console.WriteLine($"Dark scheme: {dark.Name}");
Console.WriteLine($"Light theme background: 0x{light.Theme.BackgroundColor:X8}");
Console.WriteLine($"Neon waveform gradient stops: {neon.Theme.WaveformGradient.Count}");

// Use extension methods
bool isDark = dark.IsDark(); // true
bool isPredefined = neon.IsPredefined(); // true
string displayString = grayscale.ToDisplayString(); // "Grayscale (theme: Grayscale)"
IReadOnlyList<ColorScheme> schemes = ColorSchemeExtensions.GetPredefinedSchemes(null);

// JSON serialization
string json = dark.ToJson(indented: true);
Console.WriteLine(json);
```

## AudioFrame

`AudioFrame` represents a single frame of audio data with timing and sample information. It contains raw audio samples as floats normalized between -1.0 and 1.0, along with metadata such as timestamp, sample rate, channel count, and calculated metrics like peak amplitude and RMS energy.

### Public Properties

- `Id` - Unique identifier for this audio frame (Guid)
- `Samples` - Raw audio samples as floats, normalized between -1.0 and 1.0
- `ChannelCount` - Number of channels in this audio frame (mono=1, stereo=2)
- `SampleRate` - Sample rate of the audio (e.g., 44100 Hz, 48000 Hz)
- `Timestamp` - Timestamp when this frame was captured (UTC)
- `FrameIndex` - Frame index in the audio stream sequence
- `DurationSeconds` - Duration of this frame in seconds
- `PeakAmplitude` - Peak amplitude value in this frame (-1.0 to 1.0)
- `RmsEnergy` - RMS (Root Mean Square) energy value for this frame

### Public Methods

- `GetChannelData(int channelIndex)` - Gets the audio data for a specific channel
- `IsValid()` - Validates that the frame data is consistent and valid

### Extension Methods

AudioFrame is extended with additional functionality through extension classes:

- `AudioFrameExtensions` - Provides `CalculateAverageAmplitude()`, `GetChannelDataDictionary()`, and `Format()` methods
- `AudioFrameValidation` - Provides `Validate()`, `IsValid()`, and `EnsureValid()` validation helpers
- `AudioFrameJsonExtensions` - Provides `ToJson()` serialization method

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Create an audio frame with stereo samples
var samples = new float[] { 0.1f, -0.2f, 0.3f, -0.4f, 0.5f, -0.6f };
var frame = new AudioFrame(samples, channelCount: 2, sampleRate: 44100, frameIndex: 0);

// Access properties
Console.WriteLine($"Sample rate: {frame.SampleRate} Hz");
Console.WriteLine($"Channel count: {frame.ChannelCount}");
Console.WriteLine($"Duration: {frame.DurationSeconds:F3} seconds");
Console.WriteLine($"Peak amplitude: {frame.PeakAmplitude:F3}");
Console.WriteLine($"RMS energy: {frame.RmsEnergy:F3}");

// Get channel data
var leftChannel = frame.GetChannelData(0);
var rightChannel = frame.GetChannelData(1);
Console.WriteLine($"Left channel length: {leftChannel.Length}");
Console.WriteLine($"Right channel length: {rightChannel.Length}");

// Calculate average amplitude using extension method
float avgAmplitude = frame.CalculateAverageAmplitude();
Console.WriteLine($"Average amplitude: {avgAmplitude:F3}");

// Get channel data as dictionary
var channelDict = frame.GetChannelDataDictionary();
Console.WriteLine($"Channel count in dict: {channelDict.Count}");

// Format frame information
string frameInfo = frame.Format();
Console.WriteLine(frameInfo);

// Validate frame data
bool isValid = frame.IsValid();
Console.WriteLine($"Frame is valid: {isValid}");

// Using validation helpers
var validationProblems = frame.Validate();
if (validationProblems.Count == 0)
{
    Console.WriteLine("AudioFrame validation passed");
}
else
{
    foreach (var problem in validationProblems)
    {
        Console.WriteLine($"Validation issue: {problem}");
    }
}

// Serialize to JSON (without samples)
string json = frame.ToJson();
Console.WriteLine($"JSON: {json}");

// Serialize to JSON with samples included
string jsonWithSamples = frame.ToJson(includeSamples: true);
Console.WriteLine($"JSON with samples: {jsonWithSamples}");
```

## AudioDevice

`AudioDevice` represents an audio input device (microphone, line-in, etc.).

### Public Properties

- `Id` - Unique device identifier (Guid)
- `Name` - Human-readable device name (string)
- `DeviceIndex` - Device index used by NAudio (int)
- `Manufacturer` - Manufacturer name (string)
- `ChannelCount` - Number of input channels (int)
- `SupportedSampleRates` - Supported sample rates (Hz) (List<int>)
- `DefaultSampleRate` - Default sample rate for this device (int)
- `BitDepth` - Bit depth (16, 24, 32) (int)
- `IsDefault` - Whether this is the default device (bool)
- `IsAvailable` - Whether the device is currently available/connected (bool)
- `LastStatusCheck` - Timestamp of last status check (DateTime)
- `Capabilities` - Device capabilities flags (DeviceCapabilities enum)

### Public Methods

- `AudioDevice(string name, int deviceIndex, int channelCount)` - Initializes a new audio device
- `IsValid()` - Validates that the device configuration is valid (bool)
- `SupportsSampleRate(int sampleRate)` - Checks if a specific sample rate is supported (bool)
- `AddSupportedSampleRate(int sampleRate)` - Adds a supported sample rate
- `UpdateStatus(bool available)` - Updates the device availability status
- `ToString()` - Returns string representation of the device

### DeviceCapabilities Enum

- `None` - No capabilities
- `Microphone` - Device is a microphone
- `LineIn` - Device is a line-in input
- `Stereo` - Device supports stereo input
- `Mono` - Device supports mono input
- `HighResolution` - Device supports high-resolution audio
- `RealTime` - Device supports real-time processing

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;

// Creating an audio device
var device = new AudioDevice("USB Microphone", 0, 2)
{
    Manufacturer = "AudioTech",
    DefaultSampleRate = 48000,
    BitDepth = 24,
    IsAvailable = true
};

// Adding supported sample rates
device.AddSupportedSampleRate(44100);
device.AddSupportedSampleRate(48000);
device.AddSupportedSampleRate(96000);

// Checking device validity
if (device.IsValid())
{
    Console.WriteLine($"Device {device.Name} is valid");
}

// Checking capabilities
if (device.Capabilities.HasFlag(DeviceCapabilities.Microphone))
{
    Console.WriteLine($"{device.Name} is a microphone");
}

// Getting device info
Console.WriteLine(device.ToString());
// Output: USB Microphone (Device 0, 2 ch, 48000Hz)
```

### Related Classes

- `AudioDeviceValidation` - Provides validation methods for AudioDevice instances
- `AudioDeviceJsonExtensions` - Provides JSON serialization extensions for AudioDevice

## VisualizationSettings

`VisualizationSettings` contains configuration settings for audio visualization rendering, including theme, color scheme, rendering quality, and specific settings for waveform, spectrum, and spectrogram views.

### Usage Example

```csharp
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Themes;

// Create default visualization settings
var settings = new VisualizationSettings();

// Customize theme settings
settings.Theme = VisualizerTheme.Presets.Accessible;
settings.ColorScheme = ColorScheme.Dark;

// Adjust rendering quality and performance
settings.RenderingQuality = 90;
settings.TargetFPS = 120;
settings.EnableAntiAliasing = true;

// Configure waveform appearance
settings.WaveformSettings.LineColor = 0xFF00D9FF;
settings.WaveformSettings.LineThickness = 2.0f;
settings.WaveformSettings.ShowStereoSeparate = false;
settings.WaveformSettings.AmplitudeZoom = 1.5f;

// Configure spectrum appearance
settings.SpectrumSettings.BarColor = 0xFF00FF00;
settings.SpectrumSettings.UseLogFrequencyScale = true;
settings.SpectrumSettings.UseLogMagnitudeScale = true;
settings.SpectrumSettings.FrequencySmoothing = 5;
settings.SpectrumSettings.TemporalSmoothing = 3;

// Configure spectrogram appearance
settings.SpectrogramSettings.Colormap = ColormapType.Plasma;
settings.SpectrogramSettings.UseLogFrequencyScale = true;
settings.SpectrogramSettings.UseLogMagnitudeScale = true;
settings.SpectrogramSettings.TimeWindowSeconds = 15f;
settings.SpectrogramSettings.Brightness = 1.2f;
settings.SpectrogramSettings.Contrast = 1.1f;

// General display settings
settings.BackgroundColor = 0xFF1a1a1a;
settings.ShowGrid = true;
settings.ShowFrequencyLabels = true;
settings.ShowTimeLabels = true;
settings.TimeScale = 75f;
settings.MaxFrequencyDisplay = 18000f;

// Validate settings
bool isValid = settings.IsValid();
```

### Public Properties

- `Theme` - Color theme applied to waveform and spectrogram views. Defaults to `VisualizerTheme.Presets.Classic`.
- `ColorScheme` - Preset color scheme applied to the visualizer. Setting this property also updates `Theme` to the scheme's underlying `ColorScheme.Theme`. Defaults to `null` (no scheme override; uses `Theme` directly).
- `Id` - Unique settings identifier.
- `WaveformSettings` - Waveform rendering settings.
- `SpectrumSettings` - Spectrum rendering settings.
- `SpectrogramSettings` - Spectrogram rendering settings.
- `RenderingQuality` - General rendering quality (0-100).
- `TargetFPS` - Target frames per second for visualization updates.
- `EnableAntiAliasing` - Whether to enable anti-aliasing.
- `BackgroundColor` - Background color (ARGB format).
- `ShowGrid` - Whether to show grid lines.
- `ShowFrequencyLabels` - Whether to show frequency labels.
- `ShowTimeLabels` - Whether to show time labels.
- `TimeScale` - Display scale: how many pixels per second of audio.
- `MaxFrequencyDisplay` - Maximum frequency to display (Hz).

### Public Methods

- `IsValid()` - Validates the settings are valid (checks rendering quality, target FPS, time scale, and max frequency display).
- `ToString()` - Returns a summary of the top-level scalar visualization settings.

### Nested Classes

#### WaveformRenderingSettings

- `LineColor` - Waveform line color (ARGB format).
- `LineThickness` - Line thickness in pixels.
- `ShowStereoSeparate` - Whether to show stereo channels separately.
- `AmplitudeZoom` - Vertical zoom level for waveform amplitude (0.1 to 10.0).
- `DownsamplingFactor` - Downsampling factor for performance.
- `ShowPeakIndicators` - Whether to show peak indicators.
- `ToString()` - Returns a string representation of the WaveformRenderingSettings.

#### SpectrumRenderingSettings

- `BarColor` - Spectrum bar color (ARGB format).
- `UseLogFrequencyScale` - Whether to use logarithmic frequency scale.
- `UseLogMagnitudeScale` - Whether to use logarithmic magnitude scale (dB).
- `FrequencySmoothing` - Frequency smoothing amount (0-10).
- `TemporalSmoothing` - Temporal smoothing amount (0-10).
- `ShowFrequencyGrid` - Whether to show frequency grid.
- `BarGap` - Bar gap size in pixels.
- `ToString()` - Returns a string representation of the SpectrumRenderingSettings.

#### SpectrogramRenderingSettings

- `Colormap` - Colormap type for spectrogram visualization.
- `UseLogFrequencyScale` - Whether to use logarithmic frequency scale.
- `UseLogMagnitudeScale` - Whether to use logarithmic magnitude scale.
- `TimeWindowSeconds` - Time window size in seconds for spectrogram.
- `Brightness` - Brightness adjustment (0.1 to 3.0).
- `Contrast` - Contrast adjustment (0.5 to 2.0).
- `ShowIntensityScale` - Whether to show intensity scale bar.
- `ToString()` - Returns a string representation of the SpectrogramRenderingSettings.

## License

This project is licensed under the MIT License. See the [LICENSE](LICENSE) file for details.
