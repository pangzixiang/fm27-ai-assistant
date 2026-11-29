using System.Collections.Concurrent;
using UnityEngine;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Marshals all Unity / IL2CPP game-tree reads, writes, and UI Toolkit updates onto FM27's main thread.
/// </summary>
public sealed class MainThreadDispatcher : MonoBehaviour
{
    private static readonly ConcurrentQueue<Action> Queue = new();
    private static Action? _onFrameTick;
    private static long _lastKeepAliveMs;

    public MainThreadDispatcher(IntPtr pointer) : base(pointer)
    {
    }

    public static void SetFrameTick(Action? tick)
    {
        _onFrameTick = tick;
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
        return tcs.Task;
    }

    public static Task RunAsync(Action work, CancellationToken cancellationToken = default) =>
        RunAsync(() =>
        {
            work();
            return true;
        }, cancellationToken);

    public void Update()
    {
        var now = Environment.TickCount64;
        if (now - _lastKeepAliveMs > 2000)
        {
            _lastKeepAliveMs = now;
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

        try
        {
            _onFrameTick?.Invoke();
        }
        catch (Exception ex)
        {
            AssistantDiagnostics.Failure("main-thread.frame-failed", ex);
        }
    }
}
