using System.Collections.Concurrent;
using UnityEngine;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Marshals Unity / IL2CPP game reads and writes onto FM27's main thread.
/// </summary>
public sealed class MainThreadDispatcher : MonoBehaviour
{
    private static readonly ConcurrentQueue<Action> Queue = new();
    private bool _backgroundConfigured;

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
        Queue.Enqueue(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetCanceled(cancellationToken);
                return;
            }

            try
            {
                tcs.TrySetResult(work());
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
        }

        LiveMatchEventWatcher.TickOnMainThread();
    }
}
