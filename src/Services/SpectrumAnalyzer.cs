#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================


using System;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NAudio.Dsp;
using NAudioVisualizer.Configuration;
using NAudioVisualizer.Constants;
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Exceptions;

namespace NAudioVisualizer.Services;

/// <summary>
/// Service for performing FFT and frequency spectrum analysis on audio data.
/// </summary>
/// <remarks>
/// The frequency for each bin is calculated as <c>frequency = binIndex * (sampleRate / fftSize)</c>,
/// where <c>binIndex</c> is the index of the bin (0-based), <c>sampleRate</c> is the audio sample rate in Hz,
/// and <c>fftSize</c> is the FFT window size.
/// </remarks>
/// <example>
/// <code>
/// var analyzer = new SpectrumAnalyzer { PeakHoldDecayDbPerSecond = 10f };
/// SpectrumData spectrum = analyzer.AnalyzeSpectrum(audioFrame, fftSize: 2048);
/// analyzer.ConvertToLogScale(spectrum);
/// analyzer.UpdatePeakHolds(spectrum, elapsedSeconds: 1.0 / 60);
/// float[]? peaks = analyzer.GetPeakHolds();
/// </code>
/// </example>
public sealed class SpectrumAnalyzer
{
    /// <summary>
    /// Default window size for spectrum smoothing.
    /// </summary>
    private const int DefaultSmoothingWindowSize = 3;

    /// <summary>
    /// Default number of bands for band energy calculation.
    /// </summary>
    private const int DefaultBandCount = 8;

    /// <summary>
    /// Maximum frequency for bass band in Hz.
    /// </summary>
    private const float BassMaxFrequency = 250f;

    /// <summary>
    /// Maximum frequency for midrange band in Hz.
    /// </summary>
    private const float MidMaxFrequency = 4000f;

    /// <summary>
    /// Minimum frequency for treble band in Hz.
    /// </summary>
    private const float TrebleMinFrequency = 4000f;

    /// <summary>
    /// Default reference amplitude for dB conversion (0 dBFS).
    /// </summary>
    private const float DefaultReferenceValue = 1f;

    /// <summary>
    /// Peak-hold magnitude values (in the same scale as the current spectrum data).
    /// Indexed by frequency bin. Null until the first call to <see cref="UpdatePeakHolds"/>.
    /// </summary>
    private float[]? _peakHolds;

    private readonly ILogger<SpectrumAnalyzer> _logger;

    /// <summary>
    /// Rate at which peak-hold bars decay, expressed in dB per second.
    /// Defaults to <see cref="DefaultPeakHoldDecayDbPerSecond"/> dB/s, which is suitable for general music monitoring.
    /// Set a lower value (e.g. 5–10 dB/s) for transient peak monitoring,
    /// or a higher value (e.g. 40–60 dB/s) for real-time speech analysis.
    /// </summary>
    public float PeakHoldDecayDbPerSecond { get; set; } = DefaultPeakHoldDecayDbPerSecond;

    /// <summary>
    /// Default peak-hold decay rate in dB per second.
    /// </summary>
    public const float DefaultPeakHoldDecayDbPerSecond = 20f;

    /// <summary>
    /// Initializes a new analyzer with default <see cref="AnalyzerCaptureOptions"/>.
    /// </summary>
    public SpectrumAnalyzer() : this(new AnalyzerCaptureOptions(), Microsoft.Extensions.Logging.Abstractions.NullLogger<SpectrumAnalyzer>.Instance)
    {
    }

    /// <summary>
    /// Initializes a new analyzer with the specified options and logger.
    /// </summary>
    /// <param name="options">The analyzer options. Validated immediately.</param>
    /// <param name="logger">The logger instance. Defaults to <see cref="Microsoft.Extensions.Logging.Abstractions.NullLogger{T}"/> if not provided.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when one or more option values are invalid. The message lists every problem.</exception>
    public SpectrumAnalyzer(AnalyzerCaptureOptions options, ILogger<SpectrumAnalyzer>? logger = null)
    {
        options.EnsureValid();
        Options = options;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<SpectrumAnalyzer>.Instance;

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("SpectrumAnalyzer initialized: FFT size={FftSize}, Window={WindowType}, SampleRate={SampleRate}",
                Options.FftSize, WindowType.Hann, Options.SampleRate);
        }
    }

    /// <summary>
    /// Gets the validated options this analyzer was constructed with.
    /// </summary>
    public AnalyzerCaptureOptions Options { get; }

    /// <summary>
    /// Generates a frequency magnitude spectrum from an audio frame using FFT.
    /// A Hann window is applied to the samples before transformation to reduce
    /// spectral leakage.
    /// </summary>
    /// <param name="frame">
    /// The captured audio frame. Must pass <see cref="AudioFrame.IsValid()"/>.
    /// </param>
    /// <param name="fftSize">
    /// FFT window size in samples, in the range
    /// [<see cref="AudioConstants.FFT_MINIMUM"/>, <see cref="AudioConstants.FFT_MAXIMUM"/>].
    /// Values outside this range are silently clamped to
    /// <see cref="AudioConstants.DEFAULT_FFT_SIZE"/> (2048). Values inside the range that are not
    /// a power of two are rounded up to the next power of two (e.g. 1000 becomes 1024); the
    /// effective size is reported in <see cref="SpectrumData.FftSize"/>. Common values: 512, 1024, 2048, 4096.
    /// </param>
    /// <returns>
    /// A <see cref="SpectrumData"/> containing <c>fftSize / 2</c> linear magnitude bins.
    /// Call <see cref="ConvertToLogScale"/> to convert to dB before rendering.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="frame"/> is null.</exception>
    /// <exception cref="VisualizationException">Thrown when FFT processing fails.</exception>
    public SpectrumData AnalyzeSpectrum(AudioFrame frame, int fftSize = AudioConstants.DEFAULT_FFT_SIZE)
    {
        if (frame is null)
            throw new ArgumentNullException(nameof(frame));

        if (!frame.IsValid())
            throw new VisualizationException("Audio frame is invalid", "Spectrum");

        var stopwatch = _logger.IsEnabled(LogLevel.Trace) ? Stopwatch.StartNew() : null;

        try
        {
            fftSize = ValidateFftSize(fftSize);

            var windowedAndPadded = ApplyWindowFunction(frame.Samples, fftSize);
            var magnitudes = ComputeMagnitudeSpectrum(windowedAndPadded);
            var frequencies = GenerateFrequencyBins(frame.SampleRate, fftSize);

            var spectrum = new SpectrumData(magnitudes, frequencies, frame.SampleRate, fftSize)
            {
                SourceFrame = frame,
                WindowType = WindowType.Hann
            };

            if (stopwatch is not null)
            {
                stopwatch.Stop();
                if (_logger.IsEnabled(LogLevel.Trace))
                {
                    _logger.LogTrace("AnalyzeSpectrum completed in {ElapsedMs}ms: FFT size={FftSize}, SampleRate={SampleRate}, Bins={BinCount}",
                        stopwatch.Elapsed.TotalMilliseconds, fftSize, frame.SampleRate, magnitudes.Length);
                }
            }

            return spectrum;
        }
        catch (InvalidOperationException ex)
        {
            if (_logger.IsEnabled(LogLevel.Error))
            {
                _logger.LogError(ex, "Failed to analyze spectrum: FFT size={FftSize}, SampleRate={SampleRate}", fftSize, frame.SampleRate);
            }
            throw new VisualizationException(
                $"Failed to analyze spectrum: {ex.Message}",
                "Spectrum",
                ex
            );
        }
    }

    private int ValidateFftSize(int fftSize)
    {
        if (fftSize < AudioConstants.FFT_MINIMUM || fftSize > AudioConstants.FFT_MAXIMUM)
            return AudioConstants.DEFAULT_FFT_SIZE;

        // Round up to a power of two so the radix-2 FFT covers the whole window and bin spacing stays sampleRate / fftSize.
        return (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)fftSize);
    }

    /// <summary>
    /// Applies Hann window function to samples for better FFT results.
    /// </summary>
    private Complex[] ApplyWindowFunction(float[] samples, int fftSize)
    {
        var windowed = new Complex[fftSize];

        for (int i = 0; i < fftSize; i++)
        {
            if (i < samples.Length)
            {
                float window = CalculateHannWindow(i, fftSize);
                windowed[i].X = samples[i] * window;
                windowed[i].Y = 0;
            }
            // else: default(Complex) has X=0, Y=0 already
        }

        return windowed;
    }

    private float CalculateHannWindow(int index, int windowSize)
    {
        return 0.5f * (1 - (float)Math.Cos(2 * Math.PI * index / (windowSize - 1)));
    }

    /// <summary>
    /// Computes magnitude spectrum using NAudio's Fast Fourier Transform.
    /// </summary>
    private float[] ComputeMagnitudeSpectrum(Complex[] samples)
    {
        FastFourierTransform.FFT(true, System.Numerics.BitOperations.Log2((uint)samples.Length), samples);

        var magnitudes = new float[samples.Length / 2];
        for (int i = 0; i < samples.Length / 2; i++)
        {
            magnitudes[i] = (float)Math.Sqrt(samples[i].X * samples[i].X + samples[i].Y * samples[i].Y);
        }

        return magnitudes;
    }

    /// <summary>
    /// Generates frequency bin values for the spectrum.
    /// </summary>
    private float[] GenerateFrequencyBins(int sampleRate, int fftSize)
    {
        int binCount = fftSize / 2;
        var frequencies = new float[binCount];
        float frequencyPerBin = (float)sampleRate / fftSize;

        for (int i = 0; i < binCount; i++)
        {
            frequencies[i] = i * frequencyPerBin;
        }

        return frequencies;
    }

    /// <summary>
    /// Converts magnitude values in <paramref name="spectrum"/> to logarithmic dB scale
    /// using the formula <c>20 × log₁₀(|magnitude| / referenceValue)</c>.
    /// After conversion, <see cref="SpectrumData.IsLogScale"/> is set to <c>true</c> and
    /// subsequent calls are no-ops.
    /// </summary>
    /// <param name="spectrum">The spectrum data to convert in place.</param>
    /// <param name="referenceValue">
    /// Reference amplitude level corresponding to 0 dBFS. Defaults to 1.0 (full scale).
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="spectrum"/> is null.</exception>
    public void ConvertToLogScale(SpectrumData spectrum, float referenceValue = 1f)
    {
        if (spectrum is null)
            throw new ArgumentNullException(nameof(spectrum));

        spectrum.ConvertToLogScale(referenceValue);
    }

    /// <summary>
    /// Applies a moving-average smoothing pass to the magnitude bins of
    /// <paramref name="spectrum"/> to reduce visual noise between frames.
    /// </summary>
    /// <param name="spectrum">The spectrum data to smooth in place.</param>
    /// <param name="windowSize">
    /// Number of adjacent bins to average. Must be ≥ 2 and less than the number of bins.
    /// Defaults to 3.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="spectrum"/> is null.</exception>
    public void SmoothSpectrum(SpectrumData spectrum, int windowSize = 3)
    {
        if (spectrum is null)
            throw new ArgumentNullException(nameof(spectrum));

        spectrum.SmoothSpectrum(windowSize);
    }

    /// <summary>
    /// Returns the frequency (in Hz) of the highest-magnitude bin in <paramref name="spectrum"/>.
    /// </summary>
    /// <param name="spectrum">The spectrum data to search.</param>
    /// <returns>Dominant frequency in Hz, or 0 when the spectrum has no bins.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="spectrum"/> is null.</exception>
    public float FindDominantFrequency(SpectrumData spectrum)
    {
        if (spectrum is null)
            throw new ArgumentNullException(nameof(spectrum));

        return spectrum.PeakFrequency;
    }

    /// <summary>
    /// Calculates the spectral centroid (center of mass) of the frequency spectrum.
    /// The centroid is a perceptual brightness measure: higher values indicate
    /// brighter, treble-heavy content.
    /// </summary>
    /// <param name="spectrum">The spectrum data to analyse.</param>
    /// <returns>Spectral centroid in Hz, or 0 when the total magnitude is zero.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="spectrum"/> is null.</exception>
    public float CalculateSpectralCentroid(SpectrumData spectrum)
    {
        if (spectrum is null)
            throw new ArgumentNullException(nameof(spectrum));

        var magnitudes = spectrum.GetData();
        var frequencies = spectrum.GetFrequencies();

        if (magnitudes.Length == 0 || frequencies.Length == 0)
            return 0f;

        return CalculateCentroidFromData(magnitudes, frequencies);
    }

    /// <summary>
    /// Groups the magnitude bins in <paramref name="spectrum"/> into logarithmically
    /// spaced frequency bands and returns the average magnitude of each band.
    /// </summary>
    /// <param name="spectrum">The spectrum data to group into bands.</param>
    /// <param name="bandCount">
    /// Number of logarithmic bands to produce. Must be at least 1 and no greater
    /// than the number of magnitude bins. Defaults to 8.
    /// </param>
    /// <returns>An array containing the average magnitude for each frequency band.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="spectrum"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="bandCount"/> is less than 1 or greater than the number of bins.
    /// </exception>
    /// <example>
    /// <code>
    /// var analyzer = new SpectrumAnalyzer();
    /// SpectrumData spectrum = analyzer.AnalyzeSpectrum(audioFrame);
    /// float[] bandEnergies = analyzer.CalculateBandEnergies(spectrum, bandCount: 8);
    /// </code>
    /// </example>
    public float[] CalculateBandEnergies(SpectrumData spectrum, int bandCount = 8)
    {
        if (spectrum is null)
            throw new ArgumentNullException(nameof(spectrum));

        var magnitudes = spectrum.GetData();
        if (bandCount < 1 || bandCount > magnitudes.Length)
            throw new ArgumentOutOfRangeException(nameof(bandCount),
                "Band count must be at least 1 and no greater than the number of bins.");

        var bandEnergies = new float[bandCount];
        int startBin = 0;

        for (int band = 0; band < bandCount; band++)
        {
            double logarithmicBoundary = Math.Pow(magnitudes.Length + 1, (double)(band + 1) / bandCount) - 1;
            int remainingBands = bandCount - band - 1;
            int endBin = band == bandCount - 1
                ? magnitudes.Length
                : Math.Clamp((int)Math.Round(logarithmicBoundary), startBin + 1,
                    magnitudes.Length - remainingBands);

            float sum = 0f;
            for (int bin = startBin; bin < endBin; bin++)
            {
                sum += magnitudes[bin];
            }

            bandEnergies[band] = sum / (endBin - startBin);
            startBin = endBin;
        }

        return bandEnergies;
    }

    private float CalculateCentroidFromData(float[] magnitudes, float[] frequencies)
    {
        double weightedSum = 0;
        double magnitudeSum = 0;

        for (int i = 0; i < magnitudes.Length; i++)
        {
            weightedSum += magnitudes[i] * frequencies[i];
            magnitudeSum += magnitudes[i];
        }

        return magnitudeSum > 0 ? (float)(weightedSum / magnitudeSum) : 0f;
    }

    /// <summary>
    /// Partitions the spectrum into bass (0–250 Hz), mid (250–4000 Hz), and treble
    /// (>4000 Hz) bands and returns the normalized energy contribution of each.
    /// The three <see cref="FrequencyBands"/> values always sum to 1.0 when total energy
    /// is non-zero.
    /// </summary>
    /// <param name="spectrum">The spectrum data to partition.</param>
    /// <returns>
    /// A <see cref="FrequencyBands"/> instance with normalized energy ratios in [0, 1].
    /// All values are 0 when the total energy is zero.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="spectrum"/> is null.</exception>
    public FrequencyBands ExtractFrequencyBands(SpectrumData spectrum)
    {
        if (spectrum is null)
            throw new ArgumentNullException(nameof(spectrum));

        var magnitudes = spectrum.GetData();
        var frequencies = spectrum.GetFrequencies();
        var bands = new FrequencyBands();

        foreach (var (frequency, magnitude) in IterateFrequencyData(frequencies, magnitudes))
        {
            if (frequency < BassMaxFrequency)
                bands.BassEnergy += magnitude;
            else if (frequency < MidMaxFrequency)
                bands.MidEnergy += magnitude;
            else if (frequency >= TrebleMinFrequency)
                bands.TrebleEnergy += magnitude;
        }

        NormalizeFrequencyBands(bands);
        return bands;
    }

    private static IEnumerable<(float freq, float mag)> IterateFrequencyData(
        float[] frequencies, float[] magnitudes)
    {
        int count = Math.Min(frequencies.Length, magnitudes.Length);
        for (int i = 0; i < count; i++)
        {
            yield return (frequencies[i], magnitudes[i]);
        }
    }

    private void NormalizeFrequencyBands(FrequencyBands bands)
    {
        float totalEnergy = bands.BassEnergy + bands.MidEnergy + bands.TrebleEnergy;
        if (totalEnergy > 0)
        {
            bands.BassEnergy /= totalEnergy;
            bands.MidEnergy /= totalEnergy;
            bands.TrebleEnergy /= totalEnergy;
        }
    }

    /// <summary>
    /// Normalizes the magnitude values of <paramref name="spectrum"/> to the [0, 1] range
    /// by dividing each value by the observed maximum magnitude.
    /// After normalization, <see cref="VisualizationData.IsNormalized"/> is <c>true</c>
    /// and subsequent calls are no-ops.
    /// </summary>
    /// <param name="spectrum">The spectrum data to normalize in place.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="spectrum"/> is null.</exception>
    public void NormalizeSpectrum(SpectrumData spectrum)
    {
        if (spectrum is null)
            throw new ArgumentNullException(nameof(spectrum));

        spectrum.Normalize();
    }

    /// <summary>
    /// Updates peak-hold values for each frequency bin using the current spectrum frame.
    /// Peaks rise instantly and decay at <see cref="PeakHoldDecayDbPerSecond"/> dB per second,
    /// normalized against the actual elapsed time so the decay is frame-rate independent.
    /// The decay is always applied in the dB domain: log-scale values are reduced by the dB amount,
    /// while linear magnitudes are multiplied by <c>10^(-dB / 20)</c>.
    /// </summary>
    /// <param name="spectrum">The current spectrum frame to compare against held peaks.</param>
    /// <param name="elapsedSeconds">
    /// Elapsed time since the previous call, in seconds (e.g. 1.0/60 for a 60 fps render loop).
    /// Must be greater than zero.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="spectrum"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="elapsedSeconds"/> is not positive.</exception>
    public void UpdatePeakHolds(SpectrumData spectrum, double elapsedSeconds)
    {
        if (spectrum is null)
            throw new ArgumentNullException(nameof(spectrum));

        if (elapsedSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds), "Elapsed time must be positive.");

        var magnitudes = spectrum.GetData();

        if (_peakHolds is null || _peakHolds.Length != magnitudes.Length)
        {
            _peakHolds = (float[])magnitudes.Clone();
            return;
        }

        float decayDb = PeakHoldDecayDbPerSecond * (float)elapsedSeconds;
        float linearDecayFactor = (float)Math.Pow(10, -decayDb / 20.0);
        bool isLogScale = spectrum.IsLogScale;

        for (int i = 0; i < magnitudes.Length; i++)
        {
            if (magnitudes[i] >= _peakHolds[i])
            {
                _peakHolds[i] = magnitudes[i];
            }
            else
            {
                float decayed = isLogScale
                    ? _peakHolds[i] - decayDb
                    : _peakHolds[i] * linearDecayFactor;
                _peakHolds[i] = Math.Max(decayed, magnitudes[i]);
            }
        }
    }

    /// <summary>
    /// Returns a snapshot of the current peak-hold values, or <c>null</c> if
    /// <see cref="UpdatePeakHolds"/> has not been called yet.
    /// </summary>
    public float[]? GetPeakHolds() => _peakHolds is null ? null : (float[])_peakHolds.Clone();

    /// <summary>
    /// Resets all peak-hold values.
    /// </summary>
    public void ResetPeakHolds() => _peakHolds = null;
}

/// <summary>
/// Represents normalized energy values for the bass, midrange, and treble frequency bands.
/// </summary>
public sealed class FrequencyBands
{
    /// <summary>
    /// Gets or sets the normalized energy in the bass frequency band.
    /// </summary>
    public float BassEnergy { get; set; }

    /// <summary>
    /// Gets or sets the normalized energy in the midrange frequency band.
    /// </summary>
    public float MidEnergy { get; set; }

    /// <summary>
    /// Gets or sets the normalized energy in the treble frequency band.
    /// </summary>
    public float TrebleEnergy { get; set; }

    /// <inheritdoc/>
    public override string ToString() =>
        $"BassEnergy: {BassEnergy:F3}, MidEnergy: {MidEnergy:F3}, TrebleEnergy: {TrebleEnergy:F3}";
}
