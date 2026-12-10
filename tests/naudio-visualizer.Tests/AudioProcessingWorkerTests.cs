// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using NAudioVisualizer.Workers;
using Xunit;

namespace NAudioVisualizer.Tests;

/// <summary>
/// Tests for the AudioProcessingWorker class.
/// </summary>
public class AudioProcessingWorkerTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Verifies that queued tasks are executed in the order they were enqueued.
    /// </summary>
    [Fact]
    public async Task Worker_TasksEnqueuedInOrder_RunInFifoOrder()
    {
        // Arrange
        using var worker = new AudioProcessingWorker();
        var executed = new List<int>();
        var allDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        const int taskCount = 5;

        for (int i = 0; i < taskCount; i++)
        {
            int index = i;
            worker.EnqueueTask(new ProcessingTask
            {
                Name = $"task-{index}",
                ExecuteAsync = _ =>
                {
                    lock (executed)
                    {
                        executed.Add(index);
                        if (executed.Count == taskCount)
                            allDone.TrySetResult();
                    }
                    return Task.CompletedTask;
                }
            });
        }

        // Act
        worker.Start();
        await allDone.Task.WaitAsync(WaitTimeout);
        await worker.StopAsync();

        // Assert
        lock (executed)
        {
            executed.Should().Equal(0, 1, 2, 3, 4);
        }
    }

    /// <summary>
    /// Verifies that a throwing task reports its exception through OnError and the next task still runs.
    /// </summary>
    [Fact]
    public async Task Worker_TaskThrows_CallsOnErrorAndRunsNextTask()
    {
        // Arrange
        using var worker = new AudioProcessingWorker();
        Exception? reported = null;
        var nextRan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var expected = new InvalidOperationException("boom");

        worker.EnqueueTask(new ProcessingTask
        {
            Name = "failing",
            ExecuteAsync = _ => throw expected,
            OnError = ex => reported = ex
        });
        worker.EnqueueTask(new ProcessingTask
        {
            Name = "next",
            ExecuteAsync = _ =>
            {
                nextRan.TrySetResult();
                return Task.CompletedTask;
            }
        });

        // Act
        worker.Start();
        await nextRan.Task.WaitAsync(WaitTimeout);
        await worker.StopAsync();

        // Assert
        reported.Should().BeSameAs(expected);
    }

    /// <summary>
    /// Verifies that stopping the worker during a long-running task does not invoke OnError for the cancellation.
    /// </summary>
    [Fact]
    public async Task StopAsync_DuringLongRunningTask_DoesNotCallOnError()
    {
        // Arrange
        using var worker = new AudioProcessingWorker();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool onErrorCalled = false;
        bool onCompleteCalled = false;

        worker.EnqueueTask(new ProcessingTask
        {
            Name = "long-running",
            ExecuteAsync = async ct =>
            {
                started.TrySetResult();
                await Task.Delay(TimeSpan.FromMinutes(1), ct);
            },
            OnError = _ => onErrorCalled = true,
            OnComplete = () => onCompleteCalled = true
        });

        worker.Start();
        await started.Task.WaitAsync(WaitTimeout);

        // Act
        Func<Task> stop = () => worker.StopAsync();

        // Assert
        await stop.Should().NotThrowAsync();
        onErrorCalled.Should().BeFalse();
        onCompleteCalled.Should().BeFalse();
    }

    /// <summary>
    /// Verifies that calling Dispose more than once does not throw.
    /// </summary>
    [Fact]
    public void Dispose_CalledTwice_DoesNotThrow()
    {
        // Arrange
        var worker = new AudioProcessingWorker();
        worker.Start();

        // Act
        Action dispose = () =>
        {
            worker.Dispose();
            worker.Dispose();
        };

        // Assert
        dispose.Should().NotThrow();
    }

    /// <summary>
    /// Verifies that ClearQueue returns the number of tasks it dropped and empties the queue.
    /// </summary>
    [Fact]
    public void ClearQueue_WithPendingTasks_ReturnsDroppedCount()
    {
        // Arrange
        using var worker = new AudioProcessingWorker();
        for (int i = 0; i < 3; i++)
        {
            worker.EnqueueTask(new ProcessingTask
            {
                Name = $"pending-{i}",
                ExecuteAsync = _ => Task.CompletedTask
            });
        }

        // Act
        int dropped = worker.ClearQueue();
        int secondClear = worker.ClearQueue();

        // Assert
        dropped.Should().Be(3);
        secondClear.Should().Be(0);
        worker.GetQueueDepth().Should().Be(0);
    }
}
