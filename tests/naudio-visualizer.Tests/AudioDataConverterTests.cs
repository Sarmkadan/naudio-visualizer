#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using FluentAssertions;
using NAudioVisualizer.Infrastructure;
using Xunit;

namespace NAudioVisualizer.Tests.Infrastructure;

public class AudioDataConverterTests
{
    private const int Int16MaxValue = 32767;

    [Fact]
    public void FloatToInt16Pcm_RandomAndSpecialSamples_MatchesScalarReference()
    {
        var random = new Random(12345);

        // Lengths 0..100 cover every vector/tail split for both 128- and 256-bit vectors.
        for (int length = 0; length <= 100; length++)
        {
            float[] samples = new float[length];
            for (int i = 0; i < length; i++)
            {
                samples[i] = (float)(random.NextDouble() * 3.0 - 1.5); // includes out-of-range values
            }

            if (length >= 4)
            {
                samples[0] = float.PositiveInfinity;
                samples[1] = float.NegativeInfinity;
                samples[2] = -0f;
                samples[3] = 1f;
            }

            AudioDataConverter.FloatToInt16Pcm(samples)
                .Should().Equal(ReferenceFloatToInt16Pcm(samples), because: $"length {length}");
        }
    }

    [Fact]
    public void FloatToInt16Pcm_NaNAtEveryPosition_MatchesScalarReference()
    {
        const int length = 40;

        for (int nanIndex = 0; nanIndex < length; nanIndex++)
        {
            float[] samples = new float[length];
            for (int i = 0; i < length; i++)
            {
                samples[i] = (i % 2 == 0) ? 0.25f : -0.75f;
            }

            samples[nanIndex] = float.NaN;

            AudioDataConverter.FloatToInt16Pcm(samples)
                .Should().Equal(ReferenceFloatToInt16Pcm(samples), because: $"NaN at index {nanIndex}");
        }
    }

    [Fact]
    public void Int16PcmToFloat_RandomBytes_MatchesScalarReference()
    {
        var random = new Random(54321);

        // Includes odd lengths, whose trailing byte must be ignored.
        for (int length = 0; length <= 200; length++)
        {
            byte[] bytes = new byte[length];
            random.NextBytes(bytes);

            float[] actual = AudioDataConverter.Int16PcmToFloat(bytes);

            actual.Should().HaveCount(length / 2);
            actual.Should().Equal(ReferenceInt16PcmToFloat(bytes), because: $"length {length}");
        }
    }

    [Fact]
    public void FloatToInt16Pcm_SpanRoundTrip_MatchesScalarReferenceAtEachStage()
    {
        var random = new Random(777);
        float[] samples = new float[1023];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)(random.NextDouble() * 2.0 - 1.0);
        }

        byte[] pcm = new byte[samples.Length * 2];
        int written = AudioDataConverter.FloatToInt16Pcm(samples, pcm);
        written.Should().Be(pcm.Length);
        pcm.Should().Equal(ReferenceFloatToInt16Pcm(samples));

        float[] back = new float[samples.Length];
        int read = AudioDataConverter.Int16PcmToFloat(pcm, back);
        read.Should().Be(samples.Length);
        back.Should().Equal(ReferenceInt16PcmToFloat(pcm));

        // The original encoder truncates (v/32768 * 32767 is slightly below v), so the second encode
        // is not expected to reproduce the first PCM bytes; it must match the scalar reference.
        byte[] pcmAgain = new byte[pcm.Length];
        AudioDataConverter.FloatToInt16Pcm(back, pcmAgain);
        pcmAgain.Should().Equal(ReferenceFloatToInt16Pcm(back));
    }

    [Fact]
    public void FloatToInt16Pcm_SpanWithLargerDestination_WritesOnlyRequiredBytes()
    {
        float[] samples = { 0.5f, -0.5f, 1f };
        byte[] destination = new byte[16];
        Array.Fill(destination, (byte)0xAB);

        int written = AudioDataConverter.FloatToInt16Pcm(samples, destination);

        written.Should().Be(6);
        destination.AsSpan(6).ToArray().Should().AllBeEquivalentTo((byte)0xAB);
        destination.AsSpan(0, 6).ToArray().Should().Equal(ReferenceFloatToInt16Pcm(samples));
    }

    [Fact]
    public void Int16PcmToFloat_SpanWithLargerDestination_WritesOnlyRequiredSamples()
    {
        byte[] bytes = { 0x01, 0x00, 0xFF, 0x7F };
        float[] destination = { 9f, 9f, 9f, 9f };

        int written = AudioDataConverter.Int16PcmToFloat(bytes, destination);

        written.Should().Be(2);
        destination[0].Should().Be(1f / 32768f);
        destination[1].Should().Be(32767f / 32768f);
        destination[2].Should().Be(9f);
        destination[3].Should().Be(9f);
    }

    [Fact]
    public void FloatToInt16Pcm_DestinationTooSmall_ShouldThrow()
    {
        float[] samples = new float[10];
        byte[] destination = new byte[19];

        Action act = () => AudioDataConverter.FloatToInt16Pcm(samples, destination);

        act.Should().Throw<ArgumentException>().WithParameterName("destination");
    }

    [Fact]
    public void Int16PcmToFloat_DestinationTooSmall_ShouldThrow()
    {
        byte[] bytes = new byte[20];
        float[] destination = new float[9];

        Action act = () => AudioDataConverter.Int16PcmToFloat(bytes, destination);

        act.Should().Throw<ArgumentException>().WithParameterName("destination");
    }

    [Fact]
    public void FloatToInt16Pcm_NullArray_ShouldThrow()
    {
        Action act = () => AudioDataConverter.FloatToInt16Pcm(null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("samples");
    }

    [Fact]
    public void Int16PcmToFloat_NullArray_ShouldThrow()
    {
        Action act = () => AudioDataConverter.Int16PcmToFloat(null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("bytes");
    }

    /// <summary>
    /// Verbatim copy of the original scalar implementation; the optimized code must match it bit for bit.
    /// </summary>
    private static byte[] ReferenceFloatToInt16Pcm(float[] samples)
    {
        var bytes = new byte[samples.Length * 2];

        for (int i = 0; i < samples.Length; i++)
        {
            float sample = Math.Clamp(samples[i], -1f, 1f);
            short value = (short)(sample * Int16MaxValue);
            bytes[i * 2] = (byte)(value & 0xFF);
            bytes[i * 2 + 1] = (byte)((value >> 8) & 0xFF);
        }

        return bytes;
    }

    /// <summary>
    /// Verbatim copy of the original scalar implementation; the optimized code must match it bit for bit.
    /// </summary>
    private static float[] ReferenceInt16PcmToFloat(byte[] bytes)
    {
        int sampleCount = bytes.Length / 2;
        var samples = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            short value = (short)((bytes[i * 2 + 1] << 8) | bytes[i * 2]);
            samples[i] = value / 32768f;
        }

        return samples;
    }
}
