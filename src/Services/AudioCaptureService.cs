#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NAudio.Wave;
using NAudioVisualizer.Configuration;
using NAudioVisualizer.Constants;
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Exceptions;

namespace NAudioVisualizer.Services;

/// <summary>
/// Service for capturing audio from input devices and managing the audio stream.
/// </summary>
public sealed class AudioCaptureService : IDisposable
{
    private const int DefaultBitDepth = 16;
    private const int BytesPerSample = 2; // 16 bits = 2 bytes
    /// <summary>
    /// Interval in milliseconds to poll for stop recording.
    /// </summary>
    private const int StopPollIntervalMs = 50;
    private static readonly int[] CommonSampleRates = { AudioConstants.SAMPLE_RATE_44100, AudioConstants.SAMPLE_RATE_48000, AudioConstants.SAMPLE_RATE_96000, AudioConstants.SAMPLE_RATE_192000 };

    private WaveInEvent? _waveInput;
    private WaveFileWriter? _waveFileWriter;
    private AudioBuffer? _audioBuffer;
    private CancellationTokenSource? _cancellationTokenSource;
    private Task? _captureTask;
    private AudioMetadata? _currentMetadata;
    private readonly List<AudioDevice> _availableDevices = [];
    private bool _isDisposed;
    private bool _isRecording;

    private readonly ILogger<AudioCaptureService> _logger;

    /// <summary>Raised for every frame of audio captured from the device.</summary>
    public event EventHandler<AudioFrameEventArgs>? FrameCaptured;
    /// <summary>Raised when the status of the capture device changes.</summary>
    public event EventHandler<AudioDeviceEventArgs>? DeviceStatusChanged;

    /// <summary>
    /// Initializes a new capture service with default <see cref="AnalyzerCaptureOptions"/>.
    /// </summary>
    public AudioCaptureService() : this(new AnalyzerCaptureOptions(), Microsoft.Extensions.Logging.Abstractions.NullLogger<AudioCaptureService>.Instance)
    {
    }

    /// <summary>
    /// Initializes a new capture service with the specified options and logger.
    /// </summary>
    /// <param name="options">The capture options. Validated immediately.</param>
    /// <param name="logger">The logger instance. Defaults to <see cref="Microsoft.Extensions.Logging.Abstractions.NullLogger{T}"/> if not provided.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when one or more option values are invalid. The message lists every problem.</exception>
    public AudioCaptureService(AnalyzerCaptureOptions options, ILogger<AudioCaptureService>? logger = null)
    {
        options.EnsureValid();
        Options = options;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<AudioCaptureService>.Instance;
    }

    /// <summary>
    /// Gets the validated options this service was constructed with.
    /// </summary>
    public AnalyzerCaptureOptions Options { get; }

    // LoggerMessage delegates for hot paths (structured logging without allocation)
    private static readonly Action<ILogger, int, int, int, Exception?> _logDeviceInitialized =
        LoggerMessage.Define<int, int, int>(
            LogLevel.Information,
            new EventId(1, nameof(Initialize)),
            "Audio device initialized: deviceIndex={DeviceIndex}, sampleRate={SampleRate}, channelCount={ChannelCount}");

    private static readonly Action<ILogger, int, Exception?> _logDeviceSelected =
        LoggerMessage.Define<int>(
            LogLevel.Information,
            new EventId(2, nameof(GetAvailableDevices)),
            "Audio device selected: deviceIndex={DeviceIndex}");

    private static readonly Action<ILogger, Exception?> _logRecordingStarted =
        LoggerMessage.Define(
            LogLevel.Information,
            new EventId(3, nameof(StartRecordingAsync)),
            "Audio recording started");

    private static readonly Action<ILogger, Exception?> _logRecordingStopped =
        LoggerMessage.Define(
            LogLevel.Information,
            new EventId(4, nameof(StopRecordingAsync)),
            "Audio recording stopped");

    private static readonly Action<ILogger, int, Exception?> _logBufferOverrun =
        LoggerMessage.Define<int>(
            LogLevel.Warning,
            new EventId(5, "BufferOverrun"),
            "Audio buffer overrun detected: samplesDropped={SamplesDropped}");

    private static readonly Action<ILogger, Exception, Exception?> _logCaptureError =
        LoggerMessage.Define<Exception>(
            LogLevel.Error,
            new EventId(6, "CaptureError"),
            "Audio capture error: {Exception}");

    private static readonly Action<ILogger, Exception, Exception?> _logInitializationError =
        LoggerMessage.Define<Exception>(
            LogLevel.Error,
            new EventId(7, "InitializationError"),
            "Failed to initialize audio device: {Exception}");

    private static readonly Action<ILogger, Exception, Exception?> _logStartRecordingError =
        LoggerMessage.Define<Exception>(
            LogLevel.Error,
            new EventId(8, "StartRecordingError"),
            "Failed to start recording: {Exception}");

    private static readonly Action<ILogger, Exception, Exception?> _logStopRecordingError =
        LoggerMessage.Define<Exception>(
            LogLevel.Error,
            new EventId(9, "StopRecordingError"),
            "Failed to stop recording: {Exception}");

    /// <summary>
    /// Gets all available audio input devices.
    /// </summary>
    /// <returns>A read-only list of available audio input devices.</returns>
    public IReadOnlyList<AudioDevice> GetAvailableDevices()
    {
        UpdateDeviceList();
        if (_availableDevices.Count > 0)
        {
            _logDeviceSelected(_logger, 0, null); // Log default device selection
        }
        return _availableDevices.AsReadOnly();
    }

    /// <summary>
    /// Initializes audio capture on the specified device.
    /// </summary>
    /// <param name="deviceIndex">Zero-based index of the audio input device.</param>
    /// <param name="sampleRate">Desired sample rate in Hz (e.g. 44100, 48000).</param>
    /// <param name="channelCount">Number of audio channels (1 = mono, 2 = stereo).</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="deviceIndex"/> is negative,
    /// <paramref name="sampleRate"/> is not a supported value,
    /// or <paramref name="channelCount"/> is outside the 1-2 range.
    /// </exception>
    /// <exception cref="AudioDeviceException">
    /// Thrown when the target device cannot be initialized with the requested parameters.
    /// </exception>
    public void Initialize(int deviceIndex, int sampleRate, int channelCount)
    {
        ThrowIfDisposed();
        ValidateInitializationParameters(deviceIndex, sampleRate, channelCount);

        try
        {
            InitializeWaveInput(deviceIndex, sampleRate, channelCount);
            InitializeAudioBuffer(sampleRate, channelCount);
            InitializeMetadata(sampleRate, channelCount);

            _logDeviceInitialized(_logger, deviceIndex, sampleRate, channelCount, null);
        }
        catch (InvalidOperationException ex)
        {
            _logInitializationError(_logger, ex, null);
            Cleanup();
            throw new AudioDeviceException(
                $"Failed to initialize audio device {deviceIndex}: {ex.Message}",
                deviceIndex,
                ex
            );
        }
    }

    private void ValidateInitializationParameters(int deviceIndex, int sampleRate, int channelCount)
    {
        if (deviceIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(deviceIndex), deviceIndex, "Device index must be non-negative.");

        if (sampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "Sample rate must be a positive value.");

        if (channelCount < 1 || channelCount > 2)
            throw new ArgumentOutOfRangeException(nameof(channelCount), channelCount, "Channel count must be 1 (mono) or 2 (stereo).");
    }

    private void InitializeWaveInput(int deviceIndex, int sampleRate, int channelCount)
    {
        _waveInput = new WaveInEvent
        {
            DeviceNumber = deviceIndex,
            WaveFormat = new WaveFormat(sampleRate, DefaultBitDepth, channelCount)
        };

        _waveInput.DataAvailable += OnDataAvailable;
        _waveInput.RecordingStopped += OnRecordingStopped;
    }

    private void InitializeAudioBuffer(int sampleRate, int channelCount)
    {
        // Initialize audio buffer with 2 seconds of audio
        int bufferSize = sampleRate * channelCount * BytesPerSample;
        _audioBuffer = new AudioBuffer(bufferSize, sampleRate, channelCount);
    }

    private void InitializeMetadata(int sampleRate, int channelCount)
    {
        _currentMetadata = new AudioMetadata
        {
            SampleRate = sampleRate,
            ChannelCount = channelCount,
            BitDepth = DefaultBitDepth
        };
    }

    /// <summary>
    /// Starts recording audio from the configured device.
    /// </summary>
    public async Task StartRecordingAsync()
    {
        ThrowIfDisposed();

        if (_waveInput is null)
            throw new InvalidOperationException("Audio device not initialized. Call Initialize() first.");

        if (_isRecording)
            return;

        _cancellationTokenSource = new CancellationTokenSource();

        try
        {
            _waveInput.StartRecording();
            _isRecording = true;

            _captureTask = Task.Run(async () =>
            {
                while (!_cancellationTokenSource.Token.IsCancellationRequested)
                {
                    await Task.Delay(50).ConfigureAwait(false);
                }
            }, _cancellationTokenSource.Token);

            if (_currentMetadata is not null)
            {
                _currentMetadata.IsCapturing = true;
            }

            _logRecordingStarted(_logger, null);

            await Task.CompletedTask;
        }
        catch (InvalidOperationException ex)
        {
            _logStartRecordingError(_logger, ex, null);
            // Ensure resources are cleaned up and event handlers are detached on failure
            Cleanup();
            throw new AudioStreamException(
                $"Failed to start recording: {ex.Message}",
                AudioStreamErrorCode.InitializationFailed,
                ex
            );
        }
    }

    /// <summary>
    /// Stops recording audio.
    /// </summary>
    public async Task StopRecordingAsync()
    {
        ThrowIfDisposed();

        if (_waveInput is null || !_isRecording)
            return;

        try
        {
            _waveInput.StopRecording();
            _isRecording = false;
            _cancellationTokenSource?.Cancel();

            if (_captureTask is not null)
            {
                await _captureTask;
            }

            if (_currentMetadata is not null)
            {
                _currentMetadata.IsCapturing = false;
            }

            _logRecordingStopped(_logger, null);

            // Clean up resources and detach event handlers after stopping
            Cleanup();
        }
        catch (InvalidOperationException ex)
        {
            _logStopRecordingError(_logger, ex, null);
            throw new AudioStreamException(
                $"Failed to stop recording: {ex.Message}",
                AudioStreamErrorCode.Unknown,
                ex
            );
        }
    }

    /// <summary>
    /// Gets the current audio metadata.
    /// </summary>
    /// <returns>The current audio metadata, or null if not initialized.</returns>
    public AudioMetadata? GetCurrentMetadata()
    {
        return _currentMetadata;
    }

    /// <summary>
    /// Gets a copy of buffered audio data.
    /// </summary>
    /// <returns>A copy of the buffered audio data as float array, or null if buffer is not initialized.</returns>
    public float[]? GetBufferedAudio()
    {
        return _audioBuffer?.GetAll();
    }

    /// <summary>
    /// Gets the current audio buffer.
    /// </summary>
    /// <returns>The current audio buffer, or null if not initialized.</returns>
    public AudioBuffer? GetAudioBuffer()
    {
        return _audioBuffer;
    }

    /// <summary>
    /// Clears the audio buffer.
    /// </summary>
    public void ClearBuffer()
    {
        _audioBuffer?.Clear();
    }

    /// <summary>
    /// Updates the list of available audio devices.
    /// </summary>
    private void UpdateDeviceList()
    {
        _availableDevices.Clear();

        for (int i = 0; i < WaveInEvent.DeviceCount; i++)
        {
            var capabilities = WaveInEvent.GetCapabilities(i);
            var device = new AudioDevice(capabilities.ProductName, i, capabilities.Channels)
            {
                IsDefault = i == 0
            };

            // Add common sample rates
            foreach (int rate in CommonSampleRates)
            {
                device.AddSupportedSampleRate(rate);
            }

            _availableDevices.Add(device);
        }
    }

    /// <summary>
    /// Handles raw audio data from the capture device.
    /// </summary>
    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (_audioBuffer is null || _currentMetadata is null || e.BytesRecorded == 0)
            return;

        try
        {
            ProcessAudioData(e.Buffer, e.BytesRecorded);
        }
        catch (InvalidOperationException ex)
        {
            _logCaptureError(_logger, ex, null);
            OnRecordingError(ex);
        }
    }

    private void ProcessAudioData(byte[] buffer, int bytesRecorded)
    {
        // Snapshot the fields: the compiler cannot keep their null-state across calls.
        var audioBuffer = _audioBuffer;
        var metadata = _currentMetadata;
        if (audioBuffer is null || metadata is null)
            return;

        var samples = ConvertBytesToFloatSamples(buffer, bytesRecorded);
        int samplesDropped = audioBuffer.Write(samples);

        if (samplesDropped > 0)
        {
            _logBufferOverrun(_logger, samplesDropped, null);
        }

        UpdateAudioMetadata(metadata, samples.Length);

        float rmsLevel = CalculateRmsLevel(samples);
        metadata.UpdateLevelMetrics(rmsLevel);

        var frame = CreateAudioFrame(metadata, samples);
        FrameCaptured?.Invoke(this, new AudioFrameEventArgs { Frame = frame });
    }

    private float[] ConvertBytesToFloatSamples(byte[] buffer, int bytesRecorded)
    {
        int sampleCount = bytesRecorded / BytesPerSample;
        var samples = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            short sample = BitConverter.ToInt16(buffer, i * BytesPerSample);
            samples[i] = sample / MaxSampleValue;
        }

        return samples;
    }

    private static void UpdateAudioMetadata(AudioMetadata metadata, int samplesAdded)
    {
        metadata.TotalSamplesCaptured += samplesAdded;
        metadata.TotalFramesProcessed++;
        metadata.UpdateDuration();
    }

    private static AudioFrame CreateAudioFrame(AudioMetadata metadata, float[] samples)
    {
        return new AudioFrame(
            samples,
            metadata.ChannelCount,
            metadata.SampleRate,
            metadata.TotalFramesProcessed
        );
    }

    private const float MaxSampleValue = 32768f;

    /// <summary>
    /// Calculates RMS (Root Mean Square) level of audio samples.
    /// </summary>
    private float CalculateRmsLevel(float[] samples)
    {
        if (samples.Length == 0)
            return 0f;

        double sumSquares = 0;
        foreach (var sample in samples)
        {
            sumSquares += sample * sample;
        }

        return (float)Math.Sqrt(sumSquares / samples.Length);
    }

    /// <summary>
    /// Handles recording stopped event.
    /// </summary>
    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null)
        {
            OnRecordingError(e.Exception);
        }

        if (_currentMetadata is not null)
        {
            _currentMetadata.IsCapturing = false;
        }
    }

    /// <summary>
    /// Handles recording errors.
    /// </summary>
    private void OnRecordingError(Exception exception)
    {
        DeviceStatusChanged?.Invoke(
            this,
            new AudioDeviceEventArgs
            {
                IsAvailable = false,
                Exception = exception
            }
        );
    }

    /// <summary>
    /// Detaches event handlers from the WaveInEvent instance to avoid memory leaks.
    /// </summary>
    private void DetachEventHandlers()
    {
        if (_waveInput != null)
        {
            _waveInput.DataAvailable -= OnDataAvailable;
            _waveInput.RecordingStopped -= OnRecordingStopped;
        }
    }

    /// <summary>
    /// Cleans up resources.
    /// </summary>
    private void Cleanup()
    {
        // Detach event handlers before disposing
        DetachEventHandlers();

        _waveInput?.Dispose();
        _waveInput = null;
        _waveFileWriter?.Dispose();
        _waveFileWriter = null;
        _audioBuffer = null;
        _cancellationTokenSource?.Dispose();
        _cancellationTokenSource = null;
    }

    /// <summary>
    /// Throws if the service is disposed.
    /// </summary>
    private void ThrowIfDisposed()
    {
        if (_isDisposed)
            throw new ObjectDisposedException(GetType().Name);
    }

    /// <summary>Stops any active capture and releases the underlying resources.</summary>
    public void Dispose()
    {
        if (_isDisposed)
            return;

        if (_isRecording)
        {
            _waveInput?.StopRecording();
            _isRecording = false;
        }

        _cancellationTokenSource?.Cancel();

        Cleanup();
        _isDisposed = true;
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Event args for audio frame captured event.
/// </summary>
public sealed class AudioFrameEventArgs : EventArgs
{
    /// <summary>
    /// Gets or sets the captured audio frame.
    /// </summary>
    public AudioFrame? Frame { get; set; }

    /// <summary>
    /// Returns a string representation of the event args.
    /// </summary>
    /// <returns>A string with the Frame value or null if Frame is null.</returns>
    public override string ToString()
    {
        return Frame?.ToString() ?? "Frame=null";
    }
}

/// <summary>
/// Event args for audio device status changed event.
/// </summary>
public sealed class AudioDeviceEventArgs : EventArgs
{
    /// <summary>
    /// Gets or sets a value indicating whether the audio device is available.
    /// </summary>
    public bool IsAvailable { get; set; }

    /// <summary>
    /// Gets or sets the exception that occurred, if any.
    /// </summary>
    public Exception? Exception { get; set; }

    /// <summary>
    /// Returns a string representation of the event args.
    /// </summary>
    /// <returns>A string with the IsAvailable and Exception values.</returns>
    public override string ToString()
    {
        return $"IsAvailable={IsAvailable}, Exception={(Exception != null ? Exception.Message : "null")}";
    }
}
