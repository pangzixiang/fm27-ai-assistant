using System.Collections.Concurrent;
using Stopwatch = System.Diagnostics.Stopwatch;
using Fm27AiAssistant.Core.Actions;
using UnityEngine;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Marshals Unity / IL2CPP game reads and writes onto FM27's main thread.
/// </summary>
public sealed class MainThreadDispatcher : MonoBehaviour
{
    private static readonly ConcurrentQueue<Action> Queue = new();
    private bool _backgroundConfigured;
    private static readonly AsyncLocal<DispatchTiming?> Timing = new();

    private sealed class DispatchTiming
    {
        public long QueueTicks;
        public long WorkTicks;
    }

    public static async Task<GameActionApplyResult> MeasureActionAsync(Func<Task<GameActionApplyResult>> run)
    {
        var previous = Timing.Value;
        var timing = new DispatchTiming();
        Timing.Value = timing;
        try
        {
            var result = await run();
            return result with
            {
                MainThreadQueueMs = Interlocked.Read(ref timing.QueueTicks) * 1000 / Stopwatch.Frequency,
                MainThreadWorkMs = Interlocked.Read(ref timing.WorkTicks) * 1000 / Stopwatch.Frequency
            };
        }
        finally { Timing.Value = previous; }
    }

    public MainThreadDispatcher(IntPtr pointer) : base(pointer)
    {
    }

    public static void Post(Action action)
    {
        Queue.Enqueue(action);
    }

    public static Task<T> RunAsync<T>(Func<T> work, CancellationToken cancellationToken = default)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var timing = Timing.Value;
        var enqueued = timing is null ? 0 : Stopwatch.GetTimestamp();
        Queue.Enqueue(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
                return;
            }

            var started = timing is null ? 0 : Stopwatch.GetTimestamp();
            try
            {
                var result = work();
                if (timing is not null)
                {
                    Interlocked.Add(ref timing.QueueTicks, started - enqueued);
                    Interlocked.Add(ref timing.WorkTicks, Stopwatch.GetTimestamp() - started);
                }
                tcs.TrySetResult(result);
            }
            catch (Exception ex)
            {
                AssistantDiagnostics.Failure("main-thread.request-failed", ex);
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task.WaitAsync(cancellationToken);
    }

    public static Task RunAsync(Action work, CancellationToken cancellationToken = default) =>
        RunAsync(() =>
        {
            work();
            return true;
        }, cancellationToken);

    public void Update()
    {
        if (!_backgroundConfigured)
        {
            _backgroundConfigured = true;
            try
            {
                if (!Application.runInBackground)
                {
                    Application.runInBackground = true;
                }
            }
            catch
            {
                // Ignore if early boot disallows setting runInBackground.
            }
        }

        // Let Unity render between queued operations when a single read or write runs long.
        var started = Queue.IsEmpty ? 0 : Stopwatch.GetTimestamp();
        var processed = 0;
        while (processed < 64 && Queue.TryDequeue(out var action))
        {
            processed++;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                AssistantDiagnostics.Failure("main-thread.action-failed", ex);
            }
            if (Stopwatch.GetTimestamp() - started >= Stopwatch.Frequency / 500) break;
        }

        NativeAdvanceLimit.TickOnMainThread();
        LiveMatchEventWatcher.TickOnMainThread();
    }
}
