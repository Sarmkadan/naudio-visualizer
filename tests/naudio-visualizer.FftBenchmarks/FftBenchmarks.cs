#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using NAudioVisualizer.Constants;
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Services;

namespace NAudioVisualizer.FftBenchmarks;

/// <summary>
/// Benchmark class for FFT operations in SpectrumAnalyzer.
/// Tests FFT performance at various sizes: 256, 1024, 4096, and 16384.
/// </summary>
[MemoryDiagnoser]
[SimpleJob]
public class FftBenchmarks
{
    private SpectrumAnalyzer _analyzer = null!;
    private float[] _samples256 = null!;
    private float[] _samples1024 = null!;
    private float[] _samples4096 = null!;
    private float[] _samples16384 = null!;
    private AudioFrame _frame256 = null!;
    private AudioFrame _frame1024 = null!;
    private AudioFrame _frame4096 = null!;
    private AudioFrame _frame16384 = null!;

    /// <summary>
    /// Initializes the benchmark by creating a SpectrumAnalyzer instance and generating test audio frames.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        _analyzer = new SpectrumAnalyzer();

        // Generate test samples with a known frequency pattern (440 Hz sine wave)
        var random = new Random(42);
        const int sampleRate = AudioConstants.SAMPLE_RATE_44100;
        const float frequency = 440f; // A4 note
        const float amplitude = 0.5f;

        _samples256 = GenerateSineWave(256, sampleRate, frequency, amplitude, random);
        _samples1024 = GenerateSineWave(1024, sampleRate, frequency, amplitude, random);
        _samples4096 = GenerateSineWave(4096, sampleRate, frequency, amplitude, random);
        _samples16384 = GenerateSineWave(16384, sampleRate, frequency, amplitude, random);

        _frame256 = new AudioFrame(_samples256, 1, sampleRate, 0);
        _frame1024 = new AudioFrame(_samples1024, 1, sampleRate, 0);
        _frame4096 = new AudioFrame(_samples4096, 1, sampleRate, 0);
        _frame16384 = new AudioFrame(_samples16384, 1, sampleRate, 0);
    }

    /// <summary>
    /// Generates a sine wave with the specified parameters.
    /// </summary>
    private static float[] GenerateSineWave(int length, int sampleRate, float frequency, float amplitude, Random random)
    {
        var samples = new float[length];
        float phase = 0f;
        float phaseIncrement = (float)(2 * Math.PI * frequency / sampleRate);

        for (int i = 0; i < length; i++)
        {
            samples[i] = amplitude * (float)Math.Sin(phase) + (float)(random.NextDouble() * 0.01 - 0.005); // Add tiny noise
            phase += phaseIncrement;
            if (phase >= 2 * Math.PI) phase -= (float)(2 * Math.PI);
        }

        return samples;
    }

    /// <summary>
    /// Benchmarks FFT at size 256.
    /// </summary>
    [Benchmark(Baseline = true)]
    public SpectrumData Fft_256() => _analyzer.AnalyzeSpectrum(_frame256, 256);

    /// <summary>
    /// Benchmarks FFT at size 1024.
    /// </summary>
    [Benchmark]
    public SpectrumData Fft_1024() => _analyzer.AnalyzeSpectrum(_frame1024, 1024);

    /// <summary>
    /// Benchmarks FFT at size 4096.
    /// </summary>
    [Benchmark]
    public SpectrumData Fft_4096() => _analyzer.AnalyzeSpectrum(_frame4096, 4096);

    /// <summary>
    /// Benchmarks FFT at size 16384.
    /// </summary>
    [Benchmark]
    public SpectrumData Fft_16384() => _analyzer.AnalyzeSpectrum(_frame16384, 16384);
}

/// <summary>
/// The main program class to run the benchmarks.
/// </summary>
public class Program
{
    /// <summary>
    /// Runs the FFT benchmarks.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    public static void Main(string[] args)
    {
        BenchmarkRunner.Run<FftBenchmarks>();
    }
}
