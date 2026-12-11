// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using FluentAssertions;
using NAudioVisualizer.Domain.Models;
using NAudioVisualizer.Services;
using Xunit;

namespace NAudioVisualizer.Tests;

/// <summary>
/// Tests for the WaveformService class.
/// </summary>
public class WaveformServiceTests
{
    private readonly WaveformService _service;

    /// <summary>
    /// Initializes a new instance of the <see cref="WaveformServiceTests"/> class.
    /// </summary>
    public WaveformServiceTests()
    {
        _service = new WaveformService();
    }

    /// <summary>
    /// Verifies that DownsampleSamples returns the correct length and averages.
    /// </summary>
    [Fact]
    public void DownsampleSamples_ReturnsCorrectLengthAndAverages()
    {
        // Arrange
        var samples = new float[] { 0.1f, 0.2f, 0.3f, 0.4f };
        int factor = 2;

        // Act
        var result = _service.DownsampleSamples(samples, factor);

        // Assert
        result.Should().HaveCount(2);
        result[0].Should().BeApproximately(0.15f, 0.0001f); // (0.1+0.2)/2
        result[1].Should().BeApproximately(0.35f, 0.0001f); // (0.3+0.4)/2
    }

    /// <summary>
    /// Verifies that CalculatePeakValues returns the correct peaks.
    /// </summary>
    [Fact]
    public void CalculatePeakValues_ReturnsCorrectPeaks()
    {
        // Arrange
        var samples = new float[] { 0.1f, 0.8f, 0.2f, 0.5f };
        int peakCount = 2;

        // Act
        var result = _service.CalculatePeakValues(samples, peakCount);

        // Assert
        result.Should().HaveCount(2);
        result[0].Should().Be(0.8f); // Max of {0.1, 0.8}
        result[1].Should().Be(0.5f); // Max of {0.2, 0.5}
    }

    /// <summary>
    /// Verifies that CalculatePeakValues throws an ArgumentException when the peak count is invalid.
    /// </summary>
    [Fact]
    public void CalculatePeakValues_InvalidPeakCount_ThrowsArgumentException()
    {
        // Arrange
        var samples = new float[] { 0.1f, 0.2f };
        int peakCount = 0;

        // Act
        Action act = () => _service.CalculatePeakValues(samples, peakCount);

        // Assert
        act.Should().Throw<ArgumentException>()
           .WithMessage("*Peak count must be positive*");
    }

    /// <summary>
    /// Verifies that ApplySmoothingFilter smooths the signal.
    /// </summary>
    [Fact]
    public void ApplySmoothingFilter_SmoothesSignal()
    {
        // Arrange
        var samples = new float[] { 0.0f, 1.0f, 0.0f };
        int windowSize = 3;

        // Act
        var result = _service.ApplySmoothingFilter(samples, windowSize);

        // Assert
        result.Should().HaveCount(3);
        // (0.0+1.0)/2 = 0.5
        // (0.0+1.0+0.0)/3 = 0.333
        // (1.0+0.0)/2 = 0.5
        result[0].Should().BeApproximately(0.5f, 0.001f);
        result[1].Should().BeApproximately(0.333f, 0.001f);
        result[2].Should().BeApproximately(0.5f, 0.001f);
    }

    /// <summary>
    /// Verifies that CalculateFrameEnergy returns the correct RMS.
    /// </summary>
    [Fact]
    public void CalculateFrameEnergy_ReturnsCorrectRms()
    {
        // Arrange
        var samples = new float[] { 0.5f, 0.5f, 0.5f, 0.5f };
        int frameCount = 2;

        // Act
        var result = _service.CalculateFrameEnergy(samples, frameCount);

        // Assert
        result.Should().HaveCount(2);
        // Segment 1: {0.5, 0.5}, RMS = sqrt((0.25+0.25)/2) = sqrt(0.25) = 0.5
        result[0].Should().BeApproximately(0.5f, 0.0001f);
        result[1].Should().BeApproximately(0.5f, 0.0001f);
    }

    /// <summary>
    /// Verifies that DownsampleMinMax returns the correct min and max values.
    /// </summary>
    [Fact]
    public void DownsampleMinMax_ReturnsCorrectMinMax()
    {
        // Arrange
        var samples = new float[] { -0.5f, 0.2f, 0.8f, -0.1f };
        int targetBuckets = 2;

        // Act
        var result = _service.DownsampleMinMax(samples, targetBuckets);

        // Assert
        result.Should().HaveCount(2);
        result[0].Should().Be((-0.5f, 0.2f));
        result[1].Should().Be((-0.1f, 0.8f));
    }

    /// <summary>
    /// Verifies that DownsampleMinMax handles empty input gracefully.
    /// </summary>
    [Fact]
    public void DownsampleMinMax_EmptyInput_ReturnsEmpty()
    {
        // Arrange
        var samples = Array.Empty<float>();
        int targetBuckets = 10;

        // Act
        var result = _service.DownsampleMinMax(samples, targetBuckets);

        // Assert
        result.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that CountZeroCrossings returns the correct count.
    /// </summary>
    [Fact]
    public void CountZeroCrossings_ReturnsCorrectCount()
    {
        // Arrange
        var samples = new float[] { -0.1f, 0.1f, -0.1f, 0.1f };

        // Act
        var count = _service.CountZeroCrossings(samples);

        // Assert
        count.Should().Be(3); // -0.1 -> 0.1, 0.1 -> -0.1, -0.1 -> 0.1
    }

    /// <summary>
    /// Verifies that repeated ZoomIn calls keep the requested centre sample in the middle of the
    /// window and never shrink the window below the two-sample minimum.
    /// </summary>
    [Fact]
    public void ZoomIn_Repeatedly_NeverShorterThanTwoSamplesAndStaysCentred()
    {
        // Arrange
        var waveform = CreateWaveform(1000);
        const float centreValue = 500f; // Sample values equal their original index

        // Act & Assert
        while (waveform.GetData().Length > 2)
        {
            float[] before = waveform.GetData();
            long localCentre = (long)(centreValue - before[0]);

            _service.ZoomIn(waveform, localCentre);

            float[] after = waveform.GetData();
            after.Length.Should().BeGreaterThanOrEqualTo(2);
            after.Length.Should().BeLessThan(before.Length);
            after[after.Length / 2].Should().Be(centreValue);
        }

        waveform.GetData().Length.Should().Be(2);
    }

    /// <summary>
    /// Verifies that ZoomOut on a full-length waveform leaves all samples in place.
    /// </summary>
    [Fact]
    public void ZoomOut_AtFullLength_KeepsWholeWaveform()
    {
        // Arrange
        var waveform = CreateWaveform(100);

        // Act
        _service.ZoomOut(waveform);
        _service.ZoomOut(waveform);
        _service.ZoomOut(waveform);

        // Assert
        var data = waveform.GetData();
        data.Should().HaveCount(100);
        data[0].Should().Be(0f);
        data[99].Should().Be(99f);
    }

    /// <summary>
    /// Verifies that ZoomOut past the current data clamps the window to [0, total] of the current data.
    /// </summary>
    [Fact]
    public void ZoomOut_PastCurrentDataLength_ClampsToZeroAndTotal()
    {
        // Arrange
        var waveform = CreateWaveform(100);
        _service.ZoomIn(waveform, 50); // Window becomes [25, 75)

        // Act
        _service.ZoomOut(waveform, 0);

        // Assert
        var data = waveform.GetData();
        data.Should().HaveCount(50);
        data[0].Should().Be(25f);
        data[49].Should().Be(74f);
    }

    /// <summary>
    /// Verifies that ApplyZoomWindow clamps a start index beyond the sample count to the last sample.
    /// </summary>
    [Fact]
    public void ApplyZoomWindow_StartBeyondSampleCount_ClampsToLastSample()
    {
        // Arrange
        var waveform = CreateWaveform(10);

        // Act
        _service.ApplyZoomWindow(waveform, 25, 5);

        // Assert
        waveform.GetData().Should().Equal(9f);
    }

    /// <summary>
    /// Verifies that ApplyZoomWindow rejects a non-positive window length.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ApplyZoomWindow_NonPositiveLength_ThrowsArgumentOutOfRangeException(long lengthSamples)
    {
        // Arrange
        var waveform = CreateWaveform(10);

        // Act
        Action act = () => _service.ApplyZoomWindow(waveform, 0, lengthSamples);

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Verifies that GetZoomWindow reports no active zoom before any zoom has been applied.
    /// </summary>
    [Fact]
    public void GetZoomWindow_BeforeAnyZoom_ReturnsFalseWithFullWindow()
    {
        // Arrange
        var frame = new AudioFrame(CreateSamples(10), 1, 44100, 0);
        var waveform = _service.GenerateWaveform(frame, 1);

        // Act
        bool isZoomed = _service.GetZoomWindow(waveform, out long startSample, out long lengthSamples);

        // Assert
        isZoomed.Should().BeFalse();
        startSample.Should().Be(0);
        lengthSamples.Should().Be(10);
    }

    /// <summary>
    /// Verifies that DownsampleMinMax yields one bucket per sample when the target exceeds the sample count.
    /// </summary>
    [Fact]
    public void DownsampleMinMax_TargetBucketsExceedSampleCount_OneBucketPerSample()
    {
        // Arrange
        var samples = new float[] { 0.5f, -0.2f, 0.1f };

        // Act
        var result = _service.DownsampleMinMax(samples, 10);

        // Assert
        result.Should().HaveCount(3);
        result[0].Should().Be((0.5f, 0.5f));
        result[1].Should().Be((-0.2f, -0.2f));
        result[2].Should().Be((0.1f, 0.1f));
    }

    /// <summary>
    /// Verifies that DownsampleMinMax assigns the tail samples of an uneven split to the last bucket.
    /// </summary>
    [Fact]
    public void DownsampleMinMax_OddRemainder_LastBucketIncludesTailSamples()
    {
        // Arrange
        var samples = CreateSamples(10); // 0..9

        // Act
        var result = _service.DownsampleMinMax(samples, 3);

        // Assert
        result.Should().HaveCount(3);
        result[0].Should().Be((0f, 2f));
        result[1].Should().Be((3f, 5f));
        result[2].Should().Be((6f, 9f)); // Includes the remainder samples 6..9
    }

    private static float[] CreateSamples(int length)
    {
        var samples = new float[length];
        for (int i = 0; i < length; i++)
        {
            samples[i] = i;
        }

        return samples;
    }

    private static WaveformData CreateWaveform(int length)
    {
        return new WaveformData(CreateSamples(length), 1, 44100);
    }
}
