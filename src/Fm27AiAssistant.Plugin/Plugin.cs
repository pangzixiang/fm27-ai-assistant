using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Llm;
using Fm27AiAssistant.Core.Memory;
using Fm27AiAssistant.Core.Orchestration;
using Fm27AiAssistant.Plugin.Bridge;
using Fm27AiAssistant.Plugin.Runtime;
using Fm27AiAssistant.Plugin.UI;
using UnityEngine;

namespace Fm27AiAssistant.Plugin;

[BepInPlugin(PluginGuid, Name, Version)]
public sealed class Plugin : BasePlugin
{
    public const string PluginGuid = "com.fm27ai.assistant";
    public const string Name = "FM27 AI Assistant";
    public const string Version = "0.4.3";

    internal static new ManualLogSource? Log { get; private set; }

    private OpenAiCompatibleLlmClient? _llmClient;
    private InGameAssistantUi? _ui;
    private LocalHttpBridge? _bridge;
    private bool _diagnosticsStarted;

    public override void Load()
    {
        Log = base.Log;
        Log.LogInfo($"[{Name}] Loading v{Version}...");
        AssistantDiagnostics.Start(Application.version, Application.unityVersion);
        _diagnosticsStarted = true;
        try
        {
            StartAssistant();
        }
        catch (Exception ex)
        {
            AssistantDiagnostics.Failure("session.load-failed", ex);
            Shutdown();
            throw;
        }
    }

    private void StartAssistant()
    {
        var configStore = new ConfigStore();
        var config = configStore.Load();
        GameStateReader.IgeReadsEnabled = config.EnableIgeReads;
        var memoryStore = new SaveMemoryStore();
        _llmClient = new OpenAiCompatibleLlmClient();
        var gateway = new Fm27GameGateway();
        var pluginDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        var session = new AssistantSession(configStore, memoryStore, _llmClient, gateway, Version, pluginDir);

        _ui = new InGameAssistantUi(session);

        AddComponent<MainThreadDispatcher>();
        MainThreadDispatcher.SetFrameTick(() => _ui?.TickOnMainThread());

        try
        {
            _bridge = new LocalHttpBridge(config.BridgePort, session, _ui);
            _bridge.Start();
            AssistantDiagnostics.Record("bridge.ready");
        }
        catch (Exception ex)
        {
            AssistantDiagnostics.Failure("bridge.start-failed", ex);
            Log?.LogWarning($"[{Name}] Local HTTP bridge could not bind port {config.BridgePort}: {ex.GetType().Name}");
        }

        Application.quitting += (Action)(() =>
        {
            Log?.LogInfo($"[{Name}] Application quitting; shutting down bridge and UI.");
            Shutdown();
        });

        AssistantDiagnostics.Record("session.ready");
        Log?.LogInfo($"[{Name}] Ready. Press F8 or click 'AI 助教 (F8)' inside FM27. Config: {configStore.ConfigPath}");
    }

    public override bool Unload()
    {
        Shutdown();
        return base.Unload();
    }

    private void Shutdown()
    {
        MainThreadDispatcher.SetFrameTick(null);
        _bridge?.Dispose();
        _bridge = null;
        _ui?.Dispose();
        _ui = null;
        _llmClient?.Dispose();
        _llmClient = null;
        if (_diagnosticsStarted)
        {
            AssistantDiagnostics.Stop();
            _diagnosticsStarted = false;
        }
    }
}
