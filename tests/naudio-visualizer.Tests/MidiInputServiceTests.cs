// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using FluentAssertions;
using NAudio.Midi;
using NAudioVisualizer.Services;
using Xunit;

namespace NAudioVisualizer.Tests;

/// <summary>
/// Tests for the held-note bookkeeping and note decoding in <see cref="MidiInputService"/>.
/// </summary>
public class MidiInputServiceTests : IDisposable
{
    private readonly MidiInputService _service;
    private readonly List<IReadOnlyList<string>> _raised = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="MidiInputServiceTests"/> class.
    /// </summary>
    public MidiInputServiceTests()
    {
        _service = new MidiInputService();
        _service.HeldNotesChanged += (_, e) => _raised.Add(e.NoteNames);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _service.Dispose();
    }

    private static NoteOnEvent NoteOn(int noteNumber, int velocity = 100, int channel = 1) =>
        new(0, channel, noteNumber, velocity, 0);

    private static NoteEvent NoteOff(int noteNumber, int channel = 1) =>
        new(0, channel, MidiCommandCode.NoteOff, noteNumber, 0);

    /// <summary>
    /// Verifies that a NoteOn followed by a NoteOff raises one event per change and ends with no held notes.
    /// </summary>
    [Fact]
    public void ProcessMidiMessage_NoteOnThenNoteOff_RaisesEventPerChange()
    {
        // Act
        _service.ProcessMidiMessage(NoteOn(60));
        _service.ProcessMidiMessage(NoteOff(60));

        // Assert
        _raised.Should().HaveCount(2);
        _raised[0].Should().Equal("C4");
        _raised[1].Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that a second press of an already held note does not raise HeldNotesChanged.
    /// </summary>
    [Fact]
    public void ProcessMidiMessage_RepeatedNoteOn_RaisesOnlyOnFirstPress()
    {
        // Act
        _service.ProcessMidiMessage(NoteOn(60));
        _service.ProcessMidiMessage(NoteOn(60));

        // Assert
        _raised.Should().HaveCount(1);
    }

    /// <summary>
    /// Verifies that a NoteOn with velocity 0 is decoded as a NoteOff.
    /// </summary>
    [Fact]
    public void ProcessMidiMessage_NoteOnWithZeroVelocity_ActsAsNoteOff()
    {
        // Arrange
        _service.ProcessMidiMessage(NoteOn(60));

        // Act
        _service.ProcessMidiMessage(NoteOn(60, velocity: 0));

        // Assert
        _raised.Should().HaveCount(2);
        _raised[1].Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that a NoteOff for a note that is not held raises no event.
    /// </summary>
    [Fact]
    public void ProcessMidiMessage_NoteOffWhenNotHeld_RaisesNothing()
    {
        // Act
        _service.ProcessMidiMessage(NoteOff(60));

        // Assert
        _raised.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that a note pressed twice stays held until both presses are released.
    /// </summary>
    [Fact]
    public void UpdateHeldNotes_TwoPressesOfSameNote_StaysHeldUntilBothReleased()
    {
        // Act
        _service.UpdateHeldNotes(1, 60, isNoteOn: true);
        _service.UpdateHeldNotes(1, 60, isNoteOn: true);
        var afterFirstRelease = _service.UpdateHeldNotes(1, 60, isNoteOn: false);
        var afterSecondRelease = _service.UpdateHeldNotes(1, 60, isNoteOn: false);

        // Assert
        afterFirstRelease.Should().BeNull();
        afterSecondRelease.Should().NotBeNull().And.BeEmpty();
    }

    /// <summary>
    /// Verifies that held note names are ordered by pitch rather than alphabetically.
    /// </summary>
    [Fact]
    public void UpdateHeldNotes_MultipleNotes_OrdersByPitch()
    {
        // Act
        _service.UpdateHeldNotes(1, 61, isNoteOn: true);
        _service.UpdateHeldNotes(1, 60, isNoteOn: true);
        var names = _service.UpdateHeldNotes(1, 48, isNoteOn: true);

        // Assert
        names.Should().Equal("C3", "C4", "C#4");
    }

    /// <summary>
    /// Verifies that ClearHeldNotes forgets held notes and reports the change only once.
    /// </summary>
    [Fact]
    public void ClearHeldNotes_WhenNotesHeld_ReturnsEmptyAndForgetsThem()
    {
        // Arrange
        _service.UpdateHeldNotes(1, 60, isNoteOn: true);

        // Act
        var first = _service.ClearHeldNotes();
        var second = _service.ClearHeldNotes();

        // Assert
        first.Should().NotBeNull().And.BeEmpty();
        second.Should().BeNull();
    }

    /// <summary>
    /// Verifies that ClearHeldNotes reports no change when nothing is held.
    /// </summary>
    [Fact]
    public void ClearHeldNotes_WhenNoneHeld_ReturnsNull()
    {
        // Act
        var result = _service.ClearHeldNotes();

        // Assert
        result.Should().BeNull();
    }

    /// <summary>
    /// Verifies that disposing the service releases held notes and raises a final empty change.
    /// </summary>
    [Fact]
    public void Dispose_WhenNotesHeld_RaisesEmptyHeldNotesChanged()
    {
        // Arrange
        _service.ProcessMidiMessage(NoteOn(60));

        // Act
        _service.Dispose();

        // Assert
        _raised.Should().HaveCount(2);
        _raised[1].Should().BeEmpty();
    }
}
