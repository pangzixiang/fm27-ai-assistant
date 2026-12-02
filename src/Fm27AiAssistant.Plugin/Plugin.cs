using System.Diagnostics;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Fm27AiAssistant.Core.Bridge;
using Fm27AiAssistant.Plugin.Runtime;
using UnityEngine;

namespace Fm27AiAssistant.Plugin;

[BepInPlugin(PluginGuid, Name, Version)]
public sealed class Plugin : BasePlugin
{
    public const string PluginGuid = "com.fm27ai.assistant";
    public const string Name = "FM27 AI Assistant";
    public const string Version = "2.0.10";

    internal static new ManualLogSource? Log { get; private set; }

    private readonly object _lifecycle = new();
    private readonly CancellationTokenSource _shutdown = new();
    private GamePipeServer? _bridge;
    private bool _stopping;
    private Action? _onQuitting;

    public override void Load()
    {
        Log = base.Log;
        if (AppDomain.CurrentDomain.GetData("Fm27AiAssistant.VerifiedSteamBuild") is not string)
        {
            Log.LogWarning("FM27 compatibility was not checked by the packaged entry point. The interface remains disabled.");
            return;
        }
        try
        {
            AssistantDiagnostics.Start(Application.version, Application.unityVersion);
            _onQuitting = Shutdown;
            Application.quitting += _onQuitting;
            AddComponent<MainThreadDispatcher>();
            _ = StartCompanionAsync(_shutdown.Token);
        }
        catch (Exception ex)
        {
            AssistantDiagnostics.Failure("mcp.interface-start-failed", ex);
            Shutdown();
        }
    }

    private async Task StartCompanionAsync(CancellationToken cancellationToken)
    {
        try
        {
            // The first dispatcher frame proves we can reach Unity, even when Steam starts FM in the background.
            await MainThreadDispatcher.RunAsync(static () => { }, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var executable = Path.Combine(Paths.BepInExRootPath, "fm27-mcp", "Fm27AiAssistant.Mcp.exe");
            if (!File.Exists(executable)) throw new FileNotFoundException("The FM27 MCP companion is missing.", executable);

            using var owner = Process.GetCurrentProcess();
            var pipeName = $"fm27-ai-{owner.Id}-{Guid.NewGuid():N}";
            var start = new ProcessStartInfo(executable)
            {
                WorkingDirectory = Path.GetDirectoryName(executable)!,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            start.ArgumentList.Add(pipeName);
            start.ArgumentList.Add(owner.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            start.ArgumentList.Add(owner.StartTime.ToUniversalTime().Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));

            var bridge = new GamePipeServer(pipeName, new Fm27GameGateway(),
                ex => AssistantDiagnostics.Failure("mcp.bridge", ex));
            lock (_lifecycle)
            {
                if (_stopping)
                {
                    bridge.Dispose();
                    return;
                }
                _bridge = bridge;
            }
            cancellationToken.ThrowIfCancellationRequested();
            using var companion = Process.Start(start) ?? throw new InvalidOperationException("Unable to start the FM27 MCP companion.");
            AssistantDiagnostics.Record("mcp.started", $"pid={companion.Id}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            lock (_lifecycle)
            {
                _bridge?.Dispose();
                _bridge = null;
            }
            AssistantDiagnostics.Failure("mcp.start-failed", ex);
            Log?.LogWarning($"FM27 MCP could not start: {ex.Message}");
        }
    }

    public override bool Unload()
    {
        Shutdown();
        return base.Unload();
    }

    private void Shutdown()
    {
        GamePipeServer? bridge;
        lock (_lifecycle)
        {
            if (_stopping) return;
            _stopping = true;
            bridge = _bridge;
            _bridge = null;
        }
        _shutdown.Cancel();
        bridge?.Dispose();
        if (_onQuitting is { } handler)
        {
            Application.quitting -= handler;
            _onQuitting = null;
        }
        AssistantDiagnostics.Stop();
    }
}
