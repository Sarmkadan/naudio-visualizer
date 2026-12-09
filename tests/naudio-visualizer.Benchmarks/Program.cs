using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Infrastructure;
using NAudioVisualizer.Services;

namespace NAudioVisualizer.Benchmarks;

/// <summary>
/// Benchmark class for WaveformService.
/// </summary>
[MemoryDiagnoser]
public class WaveformServiceBenchmarks
{
    private WaveformService _service = null!;
    private AudioFrame _frame = null!;
    private float[] _samples = null!;

    /// <summary>
    /// Initializes the benchmark by creating a WaveformService instance and generating a random audio frame.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        _service = new WaveformService();
        _samples = new float[44100]; // 1 second of audio
        var random = new Random(42);
        for (int i = 0; i < _samples.Length; i++)
        {
            _samples[i] = (float)(random.NextDouble() * 2 - 1);
        }
        _frame = new AudioFrame(_samples, 1, 44100, 0);
    }

    /// <summary>
    /// Generates a waveform for the given audio frame with the specified resolution.
    /// </summary>
    /// <returns>The generated waveform.</returns>
    [Benchmark]
    public WaveformData GenerateWaveform() => _service.GenerateWaveform(_frame, 4);

    /// <summary>
    /// Downsamples the given samples by the specified factor.
    /// </summary>
    /// <returns>The downsampled samples.</returns>
    [Benchmark]
    public float[] DownsampleSamples() => _service.DownsampleSamples(_samples, 4);

    /// <summary>
    /// Calculates the peak values for the given samples with the specified window size.
    /// </summary>
    /// <returns>The peak values.</returns>
    [Benchmark]
    public float[] CalculatePeakValues() => _service.CalculatePeakValues(_samples, 512);

    /// <summary>
    /// Applies a smoothing filter to the given samples with the specified filter size.
    /// </summary>
    /// <returns>The filtered samples.</returns>
    [Benchmark]
    public float[] ApplySmoothingFilter() => _service.ApplySmoothingFilter(_samples, 3);
}

/// <summary>
/// Benchmark class for AudioDataConverter byte-to-float and float-to-byte conversions.
/// </summary>
[MemoryDiagnoser]
public class AudioDataConverterBenchmarks
{
    private float[] _samples4096 = null!;
    private float[] _samples65536 = null!;
    private byte[] _bytes16Bit4096 = null!;
    private byte[] _bytes16Bit65536 = null!;
    private Random _random = null!;

    /// <summary>
    /// Initializes the benchmark by generating test data for different buffer sizes.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        _random = new Random(42);

        // 4096 samples
        _samples4096 = new float[4096];
        for (int i = 0; i < _samples4096.Length; i++)
        {
            _samples4096[i] = (float)(_random.NextDouble() * 2 - 1);
        }
        _bytes16Bit4096 = AudioDataConverter.FloatToInt16Pcm(_samples4096);

        // 65536 samples
        _samples65536 = new float[65536];
        for (int i = 0; i < _samples65536.Length; i++)
        {
            _samples65536[i] = (float)(_random.NextDouble() * 2 - 1);
        }
        _bytes16Bit65536 = AudioDataConverter.FloatToInt16Pcm(_samples65536);
    }

    /// <summary>
    /// Converts 16-bit PCM byte array to float samples (4096 samples).
    /// </summary>
    [Benchmark]
    public float[] Int16PcmToFloat_4096() => AudioDataConverter.Int16PcmToFloat(_bytes16Bit4096);

    /// <summary>
    /// Converts 16-bit PCM byte array to float samples (65536 samples).
    /// </summary>
    [Benchmark]
    public float[] Int16PcmToFloat_65536() => AudioDataConverter.Int16PcmToFloat(_bytes16Bit65536);

    /// <summary>
    /// Converts float samples to 16-bit PCM byte array (4096 samples).
    /// </summary>
    [Benchmark]
    public byte[] FloatToInt16Pcm_4096() => AudioDataConverter.FloatToInt16Pcm(_samples4096);

    /// <summary>
    /// Converts float samples to 16-bit PCM byte array (65536 samples).
    /// </summary>
    [Benchmark]
    public byte[] FloatToInt16Pcm_65536() => AudioDataConverter.FloatToInt16Pcm(_samples65536);

    /// <summary>
    /// Calculates RMS level (4096 samples).
    /// </summary>
    [Benchmark]
    public float CalculateRmsLevel_4096() => AudioDataConverter.CalculateRmsLevel(_samples4096);

    /// <summary>
    /// Calculates RMS level (65536 samples).
    /// </summary>
    [Benchmark]
    public float CalculateRmsLevel_65536() => AudioDataConverter.CalculateRmsLevel(_samples65536);

    /// <summary>
    /// Calculates peak level (4096 samples).
    /// </summary>
    [Benchmark]
    public float CalculatePeakLevel_4096() => AudioDataConverter.CalculatePeakLevel(_samples4096);

    /// <summary>
    /// Calculates peak level (65536 samples).
    /// </summary>
    [Benchmark]
    public float CalculatePeakLevel_65536() => AudioDataConverter.CalculatePeakLevel(_samples65536);

    /// <summary>
    /// Normalizes samples (4096 samples).
    /// </summary>
    [Benchmark]
    public float[] NormalizeSamples_4096() => AudioDataConverter.NormalizeSamples(_samples4096);

    /// <summary>
    /// Normalizes samples (65536 samples).
    /// </summary>
    [Benchmark]
    public float[] NormalizeSamples_65536() => AudioDataConverter.NormalizeSamples(_samples65536);

    /// <summary>
    /// Applies gain (4096 samples).
    /// </summary>
    [Benchmark]
    public float[] ApplyGain_4096() => AudioDataConverter.ApplyGain(_samples4096, 6f);

    /// <summary>
    /// Applies gain (65536 samples).
    /// </summary>
    [Benchmark]
    public float[] ApplyGain_65536() => AudioDataConverter.ApplyGain(_samples65536, 6f);
}

/// <summary>
/// The main program class.
/// </summary>
public class Program
{
    /// <summary>
    /// Runs the benchmark.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    public static void Main(string[] args)
    {
        BenchmarkRunner.Run<WaveformServiceBenchmarks>();
        BenchmarkRunner.Run<AudioDataConverterBenchmarks>();
    }
}
