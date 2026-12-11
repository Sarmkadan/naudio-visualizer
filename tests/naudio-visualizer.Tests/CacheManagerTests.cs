#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Threading;
using FluentAssertions;
using NAudioVisualizer.Caching;
using Xunit;

namespace NAudioVisualizer.Tests;

/// <summary>
/// Unit tests for <see cref="CacheManager{TKey, TValue}"/>, covering hit/miss and eviction statistics,
/// expiration, LRU eviction order, and constructor validation.
/// </summary>
public class CacheManagerTests
{
    private static readonly TimeSpan TinyExpiration = TimeSpan.FromMilliseconds(1);

    [Fact]
    public void TryGetValue_StoredKey_CountsHit()
    {
        // Arrange
        var cache = new CacheManager<string, int>();
        cache.Set("a", 1);

        // Act
        var found = cache.TryGetValue("a", out var value);

        // Assert
        found.Should().BeTrue();
        value.Should().Be(1);
        var stats = cache.GetStatistics();
        stats.Hits.Should().Be(1);
        stats.Misses.Should().Be(0);
    }

    [Fact]
    public void TryGetValue_MissingKey_CountsMiss()
    {
        // Arrange
        var cache = new CacheManager<string, int>();

        // Act
        var found = cache.TryGetValue("missing", out _);

        // Assert
        found.Should().BeFalse();
        var stats = cache.GetStatistics();
        stats.Hits.Should().Be(0);
        stats.Misses.Should().Be(1);
    }

    [Fact]
    public void TryGetValue_ExpiredEntry_CountsMissAndExpirationAndRemovesEntry()
    {
        // Arrange
        var cache = new CacheManager<string, int>();
        cache.Set("a", 1, TinyExpiration);
        Thread.Sleep(20);

        // Act
        var found = cache.TryGetValue("a", out _);

        // Assert
        found.Should().BeFalse();
        var stats = cache.GetStatistics();
        stats.Misses.Should().Be(1);
        stats.Expirations.Should().Be(1);
        stats.CurrentSize.Should().Be(0);
    }

    [Fact]
    public void Contains_ExpiredKey_ReturnsFalseAndIncrementsExpirations()
    {
        // Arrange
        var cache = new CacheManager<string, int>();
        cache.Set("a", 1, TinyExpiration);
        Thread.Sleep(20);

        // Act
        var contains = cache.Contains("a");

        // Assert
        contains.Should().BeFalse();
        cache.GetStatistics().Expirations.Should().Be(1);
        cache.GetSize().Should().Be(0);
    }

    [Fact]
    public void Set_AtCapacity_EvictsLeastRecentlyUsedEntry()
    {
        // Arrange
        var cache = new CacheManager<string, int>(maxSize: 2);
        cache.Set("A", 1);
        cache.Set("B", 2);
        cache.TryGetValue("A", out _);

        // Act
        cache.Set("C", 3);

        // Assert
        cache.GetStatistics().Evictions.Should().Be(1);
        cache.Contains("B").Should().BeFalse();
        cache.Contains("A").Should().BeTrue();
        cache.Contains("C").Should().BeTrue();
        cache.GetSize().Should().Be(2);
    }

    [Fact]
    public void Set_ExistingKeyAtCapacity_DoesNotEvict()
    {
        // Arrange
        var cache = new CacheManager<string, int>(maxSize: 2);
        cache.Set("A", 1);
        cache.Set("B", 2);

        // Act
        cache.Set("A", 10);

        // Assert
        cache.GetStatistics().Evictions.Should().Be(0);
        cache.GetSize().Should().Be(2);
        cache.TryGetValue("A", out var a).Should().BeTrue();
        a.Should().Be(10);
        cache.TryGetValue("B", out var b).Should().BeTrue();
        b.Should().Be(2);
    }

    [Fact]
    public void RemoveExpiredEntries_MixedEntries_ReturnsRemovedCount()
    {
        // Arrange
        var cache = new CacheManager<string, int>();
        cache.Set("expired1", 1, TinyExpiration);
        cache.Set("expired2", 2, TinyExpiration);
        cache.Set("live", 3);
        Thread.Sleep(20);

        // Act
        var removed = cache.RemoveExpiredEntries();

        // Assert
        removed.Should().Be(2);
        cache.GetSize().Should().Be(1);
        cache.Contains("live").Should().BeTrue();
        cache.GetStatistics().Expirations.Should().Be(2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_NonPositiveMaxSize_ThrowsArgumentException(int maxSize)
    {
        // Act
        var act = () => new CacheManager<string, int>(maxSize);

        // Assert
        act.Should().Throw<ArgumentException>().And.ParamName.Should().Be("maxSize");
    }

    [Fact]
    public void HitRate_NoLookups_IsZero()
    {
        // Arrange
        var cache = new CacheManager<string, int>();

        // Act
        var hitRate = cache.GetStatistics().HitRate;

        // Assert
        hitRate.Should().Be(0);
    }
}
