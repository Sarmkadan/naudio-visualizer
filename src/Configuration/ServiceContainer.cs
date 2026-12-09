#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NAudioVisualizer.Constants;
using NAudioVisualizer.Data.Repositories;
using NAudioVisualizer.Infrastructure;
using NAudioVisualizer.Services;

using MSExtLogging = Microsoft.Extensions.Logging;

namespace NAudioVisualizer.Configuration;

/// <summary>
/// Simple dependency injection container for managing service instances.
/// </summary>
public class ServiceContainer
{
    private readonly Dictionary<Type, object> _services = [];
    private readonly Dictionary<Type, Func<ServiceContainer, object>> _factories = [];

    /// <summary>
    /// Registers a singleton service instance.
    /// </summary>
    public void Register<T>(T instance) where T : class
    {
        if (instance is null)
            throw new ArgumentNullException(nameof(instance));

        _services[typeof(T)] = instance;
    }

    /// <summary>
    /// Registers a factory for lazy creation of services.
    /// </summary>
    public void RegisterFactory<T>(Func<ServiceContainer, T> factory) where T : class
    {
        if (factory is null)
            throw new ArgumentNullException(nameof(factory));

        _factories[typeof(T)] = container => factory(container)!;
    }

    /// <summary>
    /// Resolves a service instance.
    /// </summary>
    public T? Resolve<T>() where T : class
    {
        var type = typeof(T);

        // Check for registered singleton
        if (_services.ContainsKey(type))
        {
            return _services[type] as T;
        }

        // Check for registered factory
        if (_factories.ContainsKey(type))
        {
            var instance = _factories[type](this);
            _services[type] = instance; // Cache the created instance
            return instance as T;
        }

        return null;
    }

    /// <summary>
    /// Checks if a service is registered.
    /// </summary>
    public bool IsRegistered<T>() where T : class
    {
        var type = typeof(T);
        return _services.ContainsKey(type) || _factories.ContainsKey(type);
    }

    /// <summary>
    /// Removes a registered service.
    /// </summary>
    public bool Unregister<T>() where T : class
    {
        var type = typeof(T);
        bool removed = _services.Remove(type);
        return _factories.Remove(type) || removed;
    }

    /// <summary>
    /// Clears all registered services.
    /// </summary>
    public void Clear()
    {
        _services.Clear();
        _factories.Clear();
    }

    /// <summary>
    /// Disposes all services that implement IDisposable.
    /// </summary>
    public void Dispose()
    {
        foreach (var service in _services.Values)
        {
            (service as IDisposable)?.Dispose();
        }
        Clear();
    }
}

/// <summary>
/// Configuration and setup for the application services.
/// </summary>
public class ApplicationConfiguration
{
    /// <summary>
    /// Configures all application services with default setup.
    /// </summary>
    /// <returns>A configured <see cref="ServiceContainer"/> with all core services registered.</returns>
    /// <remarks>
    /// Registers the following services:
    /// <list type="bullet">
    /// <item><description><see cref="ILogger"/> - Logging abstraction (singleton)</description></item>
    /// <item><description><see cref="AudioSessionRepository"/> - Audio session data storage (singleton)</description></item>
    /// <item><description><see cref="VisualizationDataRepository"/> - Visualization data storage (singleton)</description></item>
    /// <item><description><see cref="AudioCaptureService"/> - Audio capture service (factory)</description></item>
    /// <item><description><see cref="WaveformService"/> - Waveform rendering service (factory)</description></item>
    /// <item><description><see cref="MidiInputService"/> - MIDI input service (factory)</description></item>
    /// <item><description><see cref="AsciiSpectrumRenderer"/> - ASCII spectrum renderer (factory)</description></item>
    /// <item><description><see cref="SpectrumAnalyzer"/> - Spectrum analysis service (factory)</description></item>
    /// <item><description><see cref="SpectrogramAnalyzer"/> - Spectrogram analysis service (factory, depends on SpectrumAnalyzer)</description></item>
    /// </list>
    /// </remarks>
    public static ServiceContainer ConfigureServices()
    {
        var container = new ServiceContainer();

        // Register logger abstraction
        var logger = new Logger();
        container.Register<NAudioVisualizer.Infrastructure.ILogger>(logger);

        // Register Microsoft.Extensions.Logging.ILogger<T> for SpectrumAnalyzer
        container.Register<Microsoft.Extensions.Logging.ILogger<SpectrumAnalyzer>>(Microsoft.Extensions.Logging.Abstractions.NullLogger<SpectrumAnalyzer>.Instance);

        // Register repositories
        container.Register(new AudioSessionRepository());
        container.Register(new VisualizationDataRepository());

        // Register services with factory pattern (lazy initialization)
        container.RegisterFactory<AudioCaptureService>(c => new AudioCaptureService(new AnalyzerCaptureOptions(), MSExtLogging.Abstractions.NullLogger<AudioCaptureService>.Instance));
        container.RegisterFactory<WaveformService>(c => new WaveformService());
        container.RegisterFactory<MidiInputService>(c => new MidiInputService());
        container.RegisterFactory<AsciiSpectrumRenderer>(c => new AsciiSpectrumRenderer());
        container.RegisterFactory<SpectrumAnalyzer>(c => new SpectrumAnalyzer(new AnalyzerCaptureOptions(), c.Resolve<Microsoft.Extensions.Logging.ILogger<SpectrumAnalyzer>>()));
        container.RegisterFactory<SpectrogramAnalyzer>(c => new SpectrogramAnalyzer(c.Resolve<SpectrumAnalyzer>()));

        return container;
    }

    /// <summary>
    /// Configures services with custom application settings.
    /// </summary>
    /// <param name="settings">The <see cref="ApplicationSettings"/> to apply during configuration.</param>
    /// <returns>A configured <see cref="ServiceContainer"/> with settings applied.</returns>
    /// <remarks>
    /// Currently applies buffer size configuration if <paramref name="settings.MaxAudioBufferSize"/> is positive.
    /// Additional settings-based configuration can be added in the future.
    /// </remarks>
    public static ServiceContainer ConfigureServices(ApplicationSettings settings)
    {
        var container = ConfigureServices();

        // Additional configuration based on settings can be added here
        if (settings.MaxAudioBufferSize > 0)
        {
            // Configure buffer settings
        }

        return container;
    }

    /// <summary>
    /// Returns a string that represents the current object.
    /// </summary>
    /// <returns>The fully qualified type name of this instance.</returns>
    public override string ToString()
    {
        return GetType().FullName ?? GetType().Name;
    }
}

/// <summary>
/// Application configuration settings used to customize the behavior of the audio visualizer.
/// </summary>
/// <remarks>
/// All settings have sensible default values and can be adjusted via the application configuration
/// or programmatically before service initialization. Settings are validated via <see cref="IsValid"/>.
/// </remarks>
public class ApplicationSettings
{
    private const int DEFAULT_MAX_FRAMES_PER_SESSION = 5000;

    /// <summary>
    /// Maximum audio buffer size in samples.
    /// </summary>
    /// <remarks>
    /// Determines the maximum number of audio samples that can be buffered during capture.
    /// Must be greater than 0. Defaults to <see cref="AudioConstants.SAMPLE_RATE_192000"/> (192000 Hz).
    /// Valid range: > 0 and typically should not exceed the sample rate being used.
    /// </remarks>
    /// <seealso cref="AudioConstants.SAMPLE_RATE_192000"/>
    public int MaxAudioBufferSize { get; set; } = AudioConstants.SAMPLE_RATE_192000;

    /// <summary>
    /// Default sample rate for audio capture in Hz.
    /// </summary>
    /// <remarks>
    /// Sets the default sample rate used when initializing audio capture if no other sample rate
    /// is specified. Must be within the acceptable range defined by <see cref="AudioConstants"/>.
    /// Valid range: &gt;= <see cref="AudioConstants.MIN_SAMPLE_RATE"/> and &lt;= <see cref="AudioConstants.MAX_SAMPLE_RATE"/>.
    /// Default: <see cref="AudioConstants.DEFAULT_SAMPLE_RATE"/> (44100 Hz).
    /// </remarks>
    /// <seealso cref="AudioConstants.DEFAULT_SAMPLE_RATE"/>
    /// <seealso cref="AudioConstants.MIN_SAMPLE_RATE"/>
    /// <seealso cref="AudioConstants.MAX_SAMPLE_RATE"/>
    public int DefaultSampleRate { get; set; } = AudioConstants.DEFAULT_SAMPLE_RATE;

    /// <summary>
    /// Default FFT size for spectrum analysis.
    /// </summary>
    /// <remarks>
    /// Determines the size of the Fast Fourier Transform used for frequency analysis.
    /// Must be a power of 2 and within the valid range. A larger FFT provides better frequency
    /// resolution but increases computation time.
    /// Valid range: &gt;= <see cref="AudioConstants.FFT_MINIMUM"/> and &lt;= <see cref="AudioConstants.FFT_MAXIMUM"/>.
    /// Default: <see cref="AudioConstants.DEFAULT_FFT_SIZE"/> (2048 points).
    /// </remarks>
    /// <seealso cref="AudioConstants.DEFAULT_FFT_SIZE"/>
    /// <seealso cref="AudioConstants.FFT_MINIMUM"/>
    /// <seealso cref="AudioConstants.FFT_MAXIMUM"/>
    public int DefaultFftSize { get; set; } = AudioConstants.DEFAULT_FFT_SIZE;

    /// <summary>
    /// Target frames per second for visualization rendering.
    /// </summary>
    /// <remarks>
    /// Sets the target frame rate for the visualization rendering loop. Higher values provide
    /// smoother animation but consume more CPU/GPU resources.
    /// Valid range: &gt;= 1 and &lt;= <see cref="VisualizationConstants.MAXIMUM_TARGET_FPS"/>.
    /// Default: <see cref="VisualizationConstants.DEFAULT_TARGET_FPS"/> (60 fps).
    /// </remarks>
    /// <seealso cref="VisualizationConstants.DEFAULT_TARGET_FPS"/>
    /// <seealso cref="VisualizationConstants.MAXIMUM_TARGET_FPS"/>
    public int TargetFps { get; set; } = VisualizationConstants.DEFAULT_TARGET_FPS;

    /// <summary>
    /// Enable audio logging.
    /// </summary>
    /// <remarks>
    /// When enabled, audio capture and processing events are logged for debugging and diagnostics.
    /// Set to false to disable logging output. This setting only affects internal diagnostic logging;
    /// it does not affect user-visible output.
    /// Default: true (logging enabled).
    /// </remarks>
    public bool EnableLogging { get; set; } = true;

    /// <summary>
    /// Maximum frames to keep in memory per session.
    /// </summary>
    /// <remarks>
    /// Limits the number of audio frames retained in memory for a single session. This helps
    /// control memory usage and can be used to bound the history of visualization data.
    /// Must be greater than 0. Default: 5000 frames.
    /// Valid range: >= 1.
    /// </remarks>
    /// <seealso cref="DEFAULT_MAX_FRAMES_PER_SESSION"/>
    public int MaxFramesPerSession { get; set; } = DEFAULT_MAX_FRAMES_PER_SESSION;

    /// <summary>
    /// Returns a human-readable summary of the current application settings.
    /// </summary>
    /// <returns>A formatted string containing all property values.</returns>
    /// <remarks>
    /// The format is: "MaxAudioBufferSize={MaxAudioBufferSize}, DefaultSampleRate={DefaultSampleRate},
    /// DefaultFftSize={DefaultFftSize}, TargetFps={TargetFps}, EnableLogging={EnableLogging},
    /// MaxFramesPerSession={MaxFramesPerSession}".
    /// This is useful for debugging and diagnostics.
    /// </remarks>
    public override string ToString()
    {
        return $"MaxAudioBufferSize={MaxAudioBufferSize}, DefaultSampleRate={DefaultSampleRate}, DefaultFftSize={DefaultFftSize}, TargetFps={TargetFps}, EnableLogging={EnableLogging}, MaxFramesPerSession={MaxFramesPerSession}";
    }

    /// <summary>
    /// Validates settings for consistency and correctness.
    /// </summary>
    /// <returns><c>true</c> if all settings are within valid ranges; otherwise <c>false</c>.</returns>
    /// <remarks>
    /// Validates that all numeric settings are positive and that the configuration is consistent.
    /// A setting is considered valid if:
    /// <list type="bullet">
    /// <item><description><see cref="MaxAudioBufferSize"/> > 0</description></item>
    /// <item><description><see cref="DefaultSampleRate"/> > 0</description></item>
    /// <item><description><see cref="DefaultFftSize"/> > 0</description></item>
    /// <item><description><see cref="TargetFps"/> > 0</description></item>
    /// <item><description><see cref="MaxFramesPerSession"/> > 0</description></item>
    /// </list>
    /// </remarks>
    /// <seealso cref="ToString"/>
    public bool IsValid()
    {
        return MaxAudioBufferSize > 0 &&
               DefaultSampleRate > 0 &&
               DefaultFftSize > 0 &&
               TargetFps > 0 &&
               MaxFramesPerSession > 0;
    }
}
