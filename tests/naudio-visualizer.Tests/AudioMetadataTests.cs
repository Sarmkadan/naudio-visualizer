#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using FluentAssertions;
using NAudioVisualizer.Domain.Models;
using Xunit;

namespace NAudioVisualizer.Tests;

/// <summary>
/// Contains unit tests for the <see cref="AudioMetadata"/> class, covering duration calculation
/// from captured interleaved samples.
/// </summary>
public class AudioMetadataTests
{
    /// <summary>
    /// Tests that stereo duration divides the interleaved sample count by sample rate and channel count.
    /// </summary>
    [Fact]
    public void UpdateDuration_StereoInterleavedSamples_DividesByChannelCount()
    {
        var metadata = new AudioMetadata
        {
            SampleRate = 44100,
            ChannelCount = 2,
            TotalSamplesCaptured = 88200 // 44100 frames = 1.0 seconds
        };

        metadata.UpdateDuration();

        metadata.CurrentDurationSeconds.Should().BeApproximately(1.0, precision: 0.001);
    }

    /// <summary>
    /// Tests that duration is zero when the channel count is not positive, instead of Infinity or NaN.
    /// </summary>
    [Fact]
    public void UpdateDuration_ZeroChannelCount_ReturnsZero()
    {
        var metadata = new AudioMetadata
        {
            SampleRate = 44100,
            ChannelCount = 0,
            TotalSamplesCaptured = 88200
        };

        metadata.UpdateDuration();

        metadata.CurrentDurationSeconds.Should().Be(0);
    }

    /// <summary>
    /// Tests that duration is zero when the sample rate is not positive, instead of Infinity or NaN.
    /// </summary>
    [Fact]
    public void UpdateDuration_ZeroSampleRate_ReturnsZero()
    {
        var metadata = new AudioMetadata
        {
            SampleRate = 0,
            ChannelCount = 2,
            TotalSamplesCaptured = 88200
        };

        metadata.UpdateDuration();

        metadata.CurrentDurationSeconds.Should().Be(0);
    }
}
