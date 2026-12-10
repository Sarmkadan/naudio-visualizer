#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NAudioVisualizer.Infrastructure;

namespace NAudioVisualizer.Workers;

/// <summary>
/// Background worker for processing audio frames and generating visualization data.
/// Runs asynchronously on a dedicated thread to avoid blocking the UI.
/// </summary>
public sealed class AudioProcessingWorker : IDisposable
{
    private readonly ILogger? _logger;
    private readonly Queue<ProcessingTask> _taskQueue;
    private CancellationTokenSource? _cancellationTokenSource;
    private Task? _workerTask;
    private bool _isRunning;
    private bool _disposed;
    private readonly object _lockObject = new();
    /// <summary>
    /// Interval in milliseconds for polling when no tasks are available.
    /// </summary>
    private const int PollingIntervalMs = 10;

    /// <summary>
    /// Initializes a new instance of the audio processing worker.
    /// </summary>
    public AudioProcessingWorker(ILogger? logger = null)
    {
        _logger = logger;
        _taskQueue = new Queue<ProcessingTask>();
    }

    /// <summary>
    /// Starts the background worker.
    /// </summary>
    public void Start()
    {
        lock (_lockObject)
        {
            if (_isRunning)
                return;

            _isRunning = true;
            _cancellationTokenSource = new CancellationTokenSource();
            _workerTask = ProcessQueueAsync(_cancellationTokenSource.Token);

            if (_logger is not null)
                _logger.Info($"AudioProcessingWorker started (state=running, pollingInterval={PollingIntervalMs}ms).");
        }
    }

    /// <summary>
    /// Stops the background worker gracefully.
    /// </summary>
    public async Task StopAsync()
    {
        lock (_lockObject)
        {
            if (!_isRunning)
                return;

            _isRunning = false;
            _cancellationTokenSource?.Cancel();
        }

        if (_workerTask is not null)
        {
            try
            {
                await _workerTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when cancellation is requested
            }
        }

        if (_logger is not null)
            _logger.Info("AudioProcessingWorker stopped (state=stopped).");
    }

    /// <summary>
    /// Enqueues a processing task.
    /// </summary>
    public void EnqueueTask(ProcessingTask task)
    {
        if (task is null)
            throw new ArgumentNullException(nameof(task));

        lock (_taskQueue)
        {
            _taskQueue.Enqueue(task);
        }
    }

    /// <summary>
    /// Gets the current queue depth.
    /// </summary>
    public int GetQueueDepth()
    {
        lock (_taskQueue)
        {
            return _taskQueue.Count;
        }
    }

    /// <summary>
    /// Clears all pending tasks from the queue.
    /// </summary>
    public int ClearQueue()
    {
        lock (_taskQueue)
        {
            int count = _taskQueue.Count;
            _taskQueue.Clear();

            if (count > 0 && _logger is not null)
                _logger.Warn($"AudioProcessingWorker cleared pending queue (state={(_isRunning ? "running" : "stopped")}, droppedTasks={count}).");

            return count;
        }
    }

    /// <summary>
    /// Main processing loop for the background worker.
    /// </summary>
    private async Task ProcessQueueAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            ProcessingTask? task = null;

            lock (_taskQueue)
            {
                if (_taskQueue.Count > 0)
                    task = _taskQueue.Dequeue();
            }

            if (task is not null)
            {
                try
                {
                    await ExecuteTaskAsync(task, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (_logger is not null)
                        _logger.Error($"AudioProcessingWorker processing cycle failed (state={(_isRunning ? "running" : "stopped")}, task='{task.Name}').", ex);
                }
            }
            else
            {
                // No tasks, wait briefly to avoid busy waiting
                await Task.Delay(PollingIntervalMs, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Executes a single processing task.
    /// </summary>
    private async Task ExecuteTaskAsync(ProcessingTask task, CancellationToken cancellationToken)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            await task.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The worker is stopping; this is not a task failure, so OnError is not invoked.
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();

            if (_logger is not null)
                _logger.Error($"AudioProcessingWorker processing cycle failed (state={(_isRunning ? "running" : "stopped")}, task='{task.Name}', elapsed={stopwatch.ElapsedMilliseconds}ms).", ex);

            // Call error handler if provided
            task.OnError?.Invoke(ex);
            return;
        }

        stopwatch.Stop();

        if (_logger is not null)
            _logger.Debug($"AudioProcessingWorker task completed (state={(_isRunning ? "running" : "stopped")}, task='{task.Name}', elapsed={stopwatch.ElapsedMilliseconds}ms).");

        // Completion callback runs outside the failure path; its exceptions are logged, not reported as task failures.
        try
        {
            task.OnComplete?.Invoke();
        }
        catch (Exception ex)
        {
            if (_logger is not null)
                _logger.Error($"AudioProcessingWorker OnComplete callback failed (state={(_isRunning ? "running" : "stopped")}, task='{task.Name}').", ex);
        }
    }

    /// <summary>
    /// Stops the worker (waiting up to 5 seconds) and releases its cancellation source.
    /// Idempotent: calls after the first one are no-ops.
    /// </summary>
    public void Dispose()
    {
        lock (_lockObject)
        {
            if (_disposed)
                return;

            _disposed = true;
        }

        StopAsync().Wait(TimeSpan.FromSeconds(5));
        _cancellationTokenSource?.Dispose();

        if (_logger is not null)
            _logger.Info("AudioProcessingWorker disposed (state=disposed).");
    }
}

/// <summary>
/// Represents a processing task to be executed by the worker.
/// </summary>
public sealed class ProcessingTask
{
    /// <summary>Gets the display name of the task.</summary>
    public required string Name { get; init; }
    /// <summary>Gets the delegate that performs the work of the task.</summary>
    public required Func<CancellationToken, Task> ExecuteAsync { get; init; }
    /// <summary>Gets an optional callback invoked when the task throws.</summary>
    public Action<Exception>? OnError { get; init; }
    /// <summary>Gets an optional callback invoked when the task completes.</summary>
    public Action? OnComplete { get; init; }
    /// <summary>Gets the UTC time at which the task was created.</summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>Returns the name of the task.</summary>
    public override string ToString()
    {
        return $"{Name} (CreatedAt: {CreatedAt:O})";
    }
}
