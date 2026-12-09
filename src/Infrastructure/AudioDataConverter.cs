#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using NAudioVisualizer.Domain.Models;

namespace NAudioVisualizer.Infrastructure;

/// <summary>
/// Utility class for converting and formatting audio data.
/// </summary>
public class AudioDataConverter
{
    private const int Int16MaxValue = 32767;
    private const int HzPerKilohertz = 1000;
    private const int PercentScale = 100;

    /// <summary>
    /// Converts decibels to linear amplitude.
    /// </summary>
    public static float DbToLinear(float db, float referenceLevel = 1f)
        => referenceLevel * (float)Math.Pow(10f, db / 20f);

    /// <summary>
    /// Converts linear amplitude to decibels.
    /// </summary>
    public static float LinearToDb(float linear, float referenceLevel = 1f)
    {
        if (linear <= 0)
            return float.NegativeInfinity;

        return 20f * (float)Math.Log10(linear / referenceLevel);
    }

    /// <summary>
    /// Formats a frequency value as a human-readable string.
    /// </summary>
    public static string FormatFrequency(float frequencyHz)
        => frequencyHz < HzPerKilohertz
            ? $"{frequencyHz:F1} Hz"
            : $"{frequencyHz / HzPerKilohertz:F2} kHz";

    /// <summary>
    /// Formats a time duration as a human-readable string.
    /// </summary>
    public static string FormatDuration(double seconds)
        => seconds < 60
            ? $"{seconds:F2}s"
            : TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss");

    /// <summary>
    /// Formats an audio level as a percentage string.
    /// </summary>
    public static string FormatAudioLevel(float level)
        => $"{Math.Clamp(level * PercentScale, 0, PercentScale):F1}%";

    /// <summary>
    /// Formats an audio level in decibels.
    /// </summary>
    public static string FormatAudioLevelDb(float linear)
    {
        float db = LinearToDb(linear);
        return float.IsNegativeInfinity(db)
            ? "-∞ dB"
            : $"{db:F2} dB";
    }

    /// <summary>
    /// Converts float samples to 16-bit PCM byte array.
    /// </summary>
    public static byte[] FloatToInt16Pcm(float[] samples)
    {
        if (samples is null)
            throw new ArgumentNullException(nameof(samples));

        var bytes = new byte[samples.Length * 2];
        FloatToInt16Pcm(samples, bytes);
        return bytes;
    }

    /// <summary>
    /// Converts float samples to 16-bit little-endian PCM, writing into <paramref name="destination"/>.
    /// Samples are clamped to -1.0 to 1.0 before conversion.
    /// </summary>
    /// <param name="samples">The source samples.</param>
    /// <param name="destination">The buffer to write into; must hold at least <c>samples.Length * 2</c> bytes.</param>
    /// <returns>The number of bytes written.</returns>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is too small.</exception>
    public static int FloatToInt16Pcm(ReadOnlySpan<float> samples, Span<byte> destination)
    {
        int byteCount = samples.Length * 2;
        if (destination.Length < byteCount)
            throw new ArgumentException("Destination is too small for the converted samples.", nameof(destination));

        int i = 0;
        if (CanVectorize)
        {
            Span<short> pcm = MemoryMarshal.Cast<byte, short>(destination.Slice(0, byteCount));
            int step = Vector<short>.Count;

            for (; i + step <= samples.Length; i += step)
            {
                var lo = new Vector<float>(samples.Slice(i));
                var hi = new Vector<float>(samples.Slice(i + Vector<float>.Count));

                // Vector min/max do not propagate NaN the way Math.Clamp does; keep such blocks on the scalar path.
                if (!Vector.EqualsAll(lo, lo) || !Vector.EqualsAll(hi, hi))
                {
                    WriteScalarInt16(samples, destination, i, i + step);
                    continue;
                }

                var min = new Vector<float>(-1f);
                var max = new Vector<float>(1f);
                var scale = new Vector<float>(Int16MaxValue);

                // Values are within [-32767, 32767] after clamping, so truncation and narrowing never overflow.
                Vector<int> loInt = Vector.ConvertToInt32(Vector.Min(Vector.Max(lo, min), max) * scale);
                Vector<int> hiInt = Vector.ConvertToInt32(Vector.Min(Vector.Max(hi, min), max) * scale);
                Vector.Narrow(loInt, hiInt).CopyTo(pcm.Slice(i));
            }
        }

        WriteScalarInt16(samples, destination, i, samples.Length);
        return byteCount;
    }

    /// <summary>
    /// Converts 16-bit PCM byte array to float samples.
    /// </summary>
    public static float[] Int16PcmToFloat(byte[] bytes)
    {
        if (bytes is null)
            throw new ArgumentNullException(nameof(bytes));

        var samples = new float[bytes.Length / 2];
        Int16PcmToFloat(bytes, samples);
        return samples;
    }

    /// <summary>
    /// Converts 16-bit little-endian PCM to float samples in the range -1.0 to 1.0, writing into <paramref name="destination"/>.
    /// A trailing odd byte is ignored.
    /// </summary>
    /// <param name="bytes">The 16-bit PCM data.</param>
    /// <param name="destination">The buffer to write into; must hold at least <c>bytes.Length / 2</c> samples.</param>
    /// <returns>The number of samples written.</returns>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is too small.</exception>
    public static int Int16PcmToFloat(ReadOnlySpan<byte> bytes, Span<float> destination)
    {
        int sampleCount = bytes.Length / 2;
        if (destination.Length < sampleCount)
            throw new ArgumentException("Destination is too small for the converted samples.", nameof(destination));

        int i = 0;
        if (CanVectorize)
        {
            ReadOnlySpan<short> pcm = MemoryMarshal.Cast<byte, short>(bytes.Slice(0, sampleCount * 2));
            int step = Vector<short>.Count;
            var scale = new Vector<float>(32768f);

            for (; i + step <= sampleCount; i += step)
            {
                // Widening keeps every int16 value exact, and division by a power of two is exact in float,
                // so the result matches the scalar `value / 32768f` bit for bit.
                Vector.Widen(new Vector<short>(pcm.Slice(i)), out Vector<int> lo, out Vector<int> hi);
                (Vector.ConvertToSingle(lo) / scale).CopyTo(destination.Slice(i));
                (Vector.ConvertToSingle(hi) / scale).CopyTo(destination.Slice(i + Vector<float>.Count));
            }
        }

        for (; i < sampleCount; i++)
        {
            short value = BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(i * 2));
            destination[i] = value / 32768f;
        }

        return sampleCount;
    }

    /// <summary>
    /// True when the vectorized 16-bit paths can be used: SIMD is available and the platform is little-endian,
    /// so the in-memory layout of <c>short</c> matches the PCM byte order.
    /// </summary>
    private static bool CanVectorize => Vector.IsHardwareAccelerated && BitConverter.IsLittleEndian;

    private static void WriteScalarInt16(ReadOnlySpan<float> samples, Span<byte> destination, int start, int end)
    {
        for (int k = start; k < end; k++)
        {
            // Clamp to -1.0 to 1.0, then convert to 16-bit little-endian
            short value = (short)(Math.Clamp(samples[k], -1f, 1f) * Int16MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(k * 2), value);
        }
    }

    /// <summary>
    /// Extracts a single channel from interleaved multi-channel audio.
    /// </summary>
    public static float[] ExtractChannel(float[] interleavedSamples, int channelIndex, int channelCount)
    {
        if (interleavedSamples is null)
            throw new ArgumentNullException(nameof(interleavedSamples));

        if (channelIndex < 0 || channelIndex >= channelCount)
            throw new ArgumentOutOfRangeException(nameof(channelIndex));

        int sampleCount = interleavedSamples.Length / channelCount;
        var channelData = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            channelData[i] = interleavedSamples[i * channelCount + channelIndex];
        }

        return channelData;
    }

    /// <summary>
    /// Interleaves multiple channel arrays into a single sample array.
    /// </summary>
    public static float[] InterleaveChannels(float[][] channels)
    {
        if (channels is null || channels.Length == 0)
            throw new ArgumentException("Channels array cannot be null or empty", nameof(channels));

        int samplesPerChannel = channels[0].Length;
        int totalSamples = samplesPerChannel * channels.Length;
        var interleavedSamples = new float[totalSamples];

        for (int i = 0; i < samplesPerChannel; i++)
        {
            for (int c = 0; c < channels.Length; c++)
            {
                interleavedSamples[i * channels.Length + c] = channels[c][i];
            }
        }

        return interleavedSamples;
    }

    /// <summary>
    /// Calculates RMS (Root Mean Square) level of audio samples.
    /// </summary>
    public static float CalculateRmsLevel(float[] samples)
    {
        if (samples is null || samples.Length == 0)
            return 0f;

        double sumSquares = 0;
        foreach (var sample in samples)
        {
            sumSquares += sample * sample;
        }

        return (float)Math.Sqrt(sumSquares / samples.Length);
    }

    /// <summary>
    /// Calculates peak (maximum absolute value) of audio samples.
    /// </summary>
    public static float CalculatePeakLevel(float[] samples)
    {
        if (samples is null || samples.Length == 0)
            return 0f;

        float peak = 0f;
        foreach (var sample in samples)
        {
            float abs = Math.Abs(sample);
            if (abs > peak)
                peak = abs;
        }

        return peak;
    }

    /// <summary>
    /// Normalizes audio samples to prevent clipping.
    /// </summary>
    public static float[] NormalizeSamples(float[] samples)
    {
        if (samples is null || samples.Length == 0)
            return samples ?? [];

        float peak = CalculatePeakLevel(samples);
        if (peak == 0 || peak >= 1f)
            return samples;

        var normalized = new float[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            normalized[i] = samples[i] / peak;
        }

        return normalized;
    }

    /// <summary>
    /// Applies gain (amplification) to audio samples.
    /// </summary>
    public static float[] ApplyGain(float[] samples, float gainDb)
    {
        if (samples is null || samples.Length == 0)
            return samples ?? [];

        float gainLinear = DbToLinear(gainDb);
        var gainedSamples = new float[samples.Length];

        for (int i = 0; i < samples.Length; i++)
        {
            gainedSamples[i] = Math.Clamp(samples[i] * gainLinear, -1f, 1f);
        }

        return gainedSamples;
    }
}
