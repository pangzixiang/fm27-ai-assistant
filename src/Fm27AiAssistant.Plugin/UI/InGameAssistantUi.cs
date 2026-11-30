using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Agent;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Localization;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Orchestration;
using Fm27AiAssistant.Core.Proactive;
using Fm27AiAssistant.Plugin.Runtime;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using TextElement = UnityEngine.UIElements.TextElement;

namespace Fm27AiAssistant.Plugin.UI;

/// <summary>
/// Native in-game FM27 AI Assistant UI built directly with Unity UI Toolkit (VisualElement).
/// Supports Simplified Chinese, English, and Auto (following FM27's display language) with live switching,
/// draggable right-edge handle, and a separate tab for proactive suggestions.
/// </summary>
internal sealed class InGameAssistantUi
{
    private const string RootElementName = "fm27-ai-assistant-overlay";
    private const float DrawerCompactWidthPx = 540f;
    private const float DrawerWideWidthPx = 740f;
    private const float DrawerRightMarginPx = 8f;
    private const float TopSafeInsetPx = 54f;
    private const float EdgeHandleWidth = 28f;
    private const float EdgeHandleHeight = 96f;

    private static readonly (string Mode, string Zh, string En)[] ThinkingModeOptions =
    {
        ("off", "关闭", "Off"),
        ("low", "低", "Low"),
        ("high", "高", "High"),
        ("max", "极高", "Max")
    };

    private static readonly (string Code, string Zh, string En)[] LanguageOptions =
    {
        (AssistantLanguage.Auto, "自动", "Auto"),
        (AssistantLanguage.Chinese, "中文", "中文"),
        (AssistantLanguage.English, "English", "English")
    };

    private static readonly string[] Tabs = { "chat", "suggestions", "memory", "settings" };
    private readonly AssistantSession _session;
    private readonly AssistantGamepad _gamepad = new();
    private SI.Input.InputType _lastGamepadMode;
    private bool _focusGamepadOnOpen;

    private UIDocument? _attachedDoc;
    private UIDocument? _overlayDocument;
    private VisualElement? _overlayRoot;
    private VisualElement? _gameViewport;
    private Action<GeometryChangedEvent>? _gameViewportChanged;
    private VisualElement? _drawer;
    private VisualElement? _edgeHandle;
    private Label? _edgeHandleLabel;
    private Label? _edgeBadgeLabel;
    private Label? _titleLabel;
    private Button? _wideToggleBtn;
    private Button? _refreshButton;
    private Button? _closeButton;
    private Button? _newChatBtn;
    private Label? _contextBadge;
    private Label? _contextStatsLabel;
    private Label? _statusBanner;
    private bool _isWideDrawer;
    private ContextMetrics? _lastContextMetrics;

    private Button? _chatTabBtn;
    private Button? _suggestionsTabBtn;
    private Button? _memoryTabBtn;
    private Button? _settingsTabBtn;

    private VisualElement? _chatTabView;
    private VisualElement? _suggestionsTabView;
    private VisualElement? _memoryTabView;
    private VisualElement? _settingsTabView;
    private ScrollView? _settingsScroll;
    private ScrollView? _suggestionsScroll;
    private VisualElement? _suggestionsList;
    private Label? _suggestionsEmptyLabel;
    private Label? _suggestionsHeaderLabel;

    private ScrollView? _chatScroll;
    private VisualElement? _chatMessages;
    private bool _followChatTail = true;
    private bool _chatTailUpdateQueued;
    private float _chatScrollHigh;
    private VisualElement? _recommendationsBlock;
    private Label? _recommendationsHeader;
    private VisualElement? _recommendationsList;
    private Label? _chatThinkingLabel;
    private TextField? _chatInput;
    private Button? _sendButton;

    private ScrollView? _memoryScroll;
    private TextField? _prefKeyField;
    private TextField? _prefValField;
    private Button? _savePrefButton;
    private Button? _memorySaveScopeBtn;
    private Button? _memoryGlobalScopeBtn;
    private Button? _editGlobalMarkdownBtn;
    private TextField? _globalMarkdownField;
    private VisualElement? _globalEditorPanel;
    private Button? _saveGlobalMarkdownBtn;
    private Button? _cancelGlobalMarkdownBtn;
    private Label? _memoryStatusLabel;
    private string _memoryScope = "save";
    private bool _memoryRefreshRequested;

    private TextField? _baseUrlField;
    private TextField? _modelField;
    private TextField? _apiKeyField;
    private Button? _pasteApiKeyBtn;
    private TextField? _timeoutField;
    private TextField? _recommendedCountField;
    private Label? _settingsThinkingLabel;
    private Label? _settingsLanguageLabel;
    private Label? _skillsDirectoryLabel;
    private Button? _agentModeButton;
    private string _settingsAgentMode = "auto";
    private Button? _saveSettingsBtn;
    private Button? _testConnBtn;
    private Button? _diagnosticsBtn;
    private Button? _checkUpdateBtn;
    private Button? _applyUpdateBtn;
    private Label? _versionLabel;
    private Label? _settingsStatusLabel;
    private bool _updateAvailable;

    private string _settingsThinkingMode = "off";
    private string _chatThinkingMode = "off";
    private string _settingsLanguage = AssistantLanguage.Auto;
    private string _settingsProactiveMode = "all";
    private string _settingsProactiveThinking = "off";
    private bool _settingsProactiveToast = true;
    private bool _settingsEnableIgeReads = true;
    private Button? _proactiveModeButton;
    private Button? _proactiveToastButton;
    private Button? _igeReadsButton;
    private Label? _proactiveThinkingLabel;
    private readonly Dictionary<string, Button> _proactiveThinkingButtons = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<ProactiveSuggestionCard> _proactiveCards = new();
    private readonly Dictionary<string, ActionExecutionResult> _proactiveOutcomes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _readProactiveIds = new(StringComparer.Ordinal);
    private int _unreadProactiveCount;
    private long _lastProactiveCheckMs;
    private string _proactiveBranch = "no-save";
    private bool _proactiveCheckInFlight;
    private VisualElement? _proactiveToast;
    private Label? _proactiveToastBody;
    private Label? _proactiveToastResult;
    private IVisualElementScheduledItem? _proactiveToastTimer;
    private readonly Dictionary<string, Button> _settingsThinkingButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _chatThinkingButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _languageButtons = new(StringComparer.OrdinalIgnoreCase);

    private float _handleTopPx = -1f;
    private bool _isDraggingHandle;
    private bool _handleDragged;
    private float _dragStartPointerY;
    private float _dragStartTop;

    private bool _isOpen;
    private bool _isBusy;
    private bool _hasUserSpoken;
    private string _activeTab = "chat";
    private long _lastAttachCheckMs;
    private long _lastLatencyMs;
    private GameSnapshot? _lastSnapshot;
    private SaveMemoryDocument? _lastMemory;

    private bool _fontApplied;
    private FontDefinition? _resolvedFontDef;
    private string _resolvedFontName = "none";
    private static FontAsset? _cachedOsCjkFontAsset;

    public bool IsAttached => _overlayRoot is not null && _overlayRoot.panel is not null;
    public bool IsDrawerOpen => _isOpen;
    public string ActiveTab => _activeTab;
    public string AttachedDocumentName => _attachedDoc?.name ?? string.Empty;
    public string ActiveLanguageCode => IsEn ? "en" : "zh-CN";

    private bool IsEn => _session.ResolveIsEnglish(_lastSnapshot);
    private string T(string zh, string en) => IsEn ? en : zh;

    public string OverlayRectSummary
    {
        get
        {
            if (_edgeHandle is null || _drawer is null) return "none";
            try
            {
                var b = _edgeHandle.worldBound;
                var d = _drawer.worldBound;
                var display = _drawer.resolvedStyle.display;
                var visibility = _drawer.resolvedStyle.visibility;
                var opacity = _drawer.resolvedStyle.opacity;
                return $"handle=({b.x:0},{b.y:0} {b.width:0}x{b.height:0}) drawer=({d.x:0},{d.y:0} {d.width:0}x{d.height:0}) display={display} visibility={visibility} opacity={opacity:0.##} fontApplied={_fontApplied} font={_resolvedFontName} lang={ActiveLanguageCode}";
            }
            catch
            {
                return "unavailable";
            }
        }
    }

    public InGameAssistantUi(AssistantSession session)
    {
        _session = session;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    private static bool PressedAssistantShortcut()
    {
        const int virtualKeyF8 = 0x77;
        var nativePress = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && (GetAsyncKeyState(virtualKeyF8) & 1) != 0;
        try
        {
            return nativePress || UnityEngine.InputSystem.Keyboard.current?.f8Key?.wasPressedThisFrame == true ||
                Input.GetKeyDown(KeyCode.F8);
        }
        catch
        {
            return nativePress;
        }
    }

    public void TickOnMainThread()
    {
        if (Application.isFocused && PressedAssistantShortcut())
        {
            ToggleDrawer();
        }

        TickGamepad();

        var now = Environment.TickCount64;
        if (now - _lastAttachCheckMs < 1500)
        {
            return;
        }

        _lastAttachCheckMs = now;
        EnsureAttached();
        var header = GameStateReader.CaptureLightHeaderOnMainThread();
        SetProactiveBranch(header.Save.SaveBranchKey);
        if (_isOpen && _lastSnapshot is { } previous)
        {
            if (header.Save.SaveBranchKey != previous.Save.SaveBranchKey)
            {
                SetChatBranch(header);
                _ = RefreshContextAsync();
            }
        }

        var config = _session.GetConfig(redacted: true);
        var mode = AssistantConfig.NormalizeProactiveAdviceMode(config.ProactiveAdviceMode);
        if (mode == "off")
        {
            if (_unreadProactiveCount != 0 || _proactiveToast is not null)
            {
                _unreadProactiveCount = 0;
                HideProactiveToast();
                UpdateEdgeHandlePlacement();
            }
            return;
        }
        if (!config.ProactiveToastEnabled) HideProactiveToast();
        if (_proactiveCheckInFlight || !header.Save.IsLoaded || !header.CanApplyWrites ||
            (mode == "match" && !header.Match.IsDuringMatch)) return;

        var isFullSample = now - _lastProactiveCheckMs >= (header.Match.IsDuringMatch ? 6000 : 12000);
        if (isFullSample) _lastProactiveCheckMs = now;
        if (isFullSample || header.Match.IsDuringMatch)
            _ = CheckProactiveAsync(header, isFullSample);
    }

    private (VisualElement? View, Button? Tab, ScrollView? Scroll) ActiveGamepadTab() => _activeTab switch
    {
        "suggestions" => (_suggestionsTabView, _suggestionsTabBtn, _suggestionsScroll),
        "memory" => (_memoryTabView, _memoryTabBtn, _memoryScroll),
        "settings" => (_settingsTabView, _settingsTabBtn, _settingsScroll),
        _ => (_chatTabView, _chatTabBtn, _chatScroll)
    };

    private void TickGamepad()
    {
        var input = SI.Input.InputManager.Instance;
        var mode = input?.CurrentInputType ?? SI.Input.InputType.Invalid;
        var focusMode = mode == SI.Input.InputType.GamepadFocus;
        var enteredFocusMode = focusMode && _lastGamepadMode != mode;
        _lastGamepadMode = mode;

        var focused = Application.isFocused;
        var pad = focused ? UnityEngine.InputSystem.Gamepad.current : null;
        var shortcut = _gamepad.ShortcutPad(focusMode ? pad : null);
        var captured = _gamepad.MaintainCapture(focused, mode);
        var (view, tab, scroll) = ActiveGamepadTab();
        _gamepad.TickCursor(pad, _isOpen && mode == SI.Input.InputType.MouseEmulation ? scroll : null);
        if (_drawer?.panel is null) return;

        if (view is null || tab is null) return;
        if (shortcut is not null && (captured ||
            input is { IsExclusiveInputActive: false } && input.m_inputBlockRequests.Count == 0))
            ToggleDrawer();

        var focusOnOpen = _focusGamepadOnOpen;
        _focusGamepadOnOpen = false;
        if (captured)
        {
            if (_isOpen)
                _gamepad.Tick(view, tab, scroll, delta =>
                {
                    SwitchTab(Tabs[(Array.IndexOf(Tabs, _activeTab) + delta + Tabs.Length) % Tabs.Length]);
                    ActiveGamepadTab().Tab?.Focus();
                }, () => SetDrawerOpen(false));
            return;
        }

        // FM's virtual cursor clicks the regular overlay controls. When L3 switches
        // back to gamepad focus, the same open drawer receives directional input.
        if (_isOpen && focusMode && (focusOnOpen || enteredFocusMode) && pad is { added: true, enabled: true })
            _gamepad.Capture(pad, _drawer, tab);
    }

    private async Task CheckProactiveAsync(GameSnapshot header, bool isFullSample)
    {
        if (_proactiveCheckInFlight) return;
        _proactiveCheckInFlight = true;
        try
        {
            var sample = isFullSample
                ? await MainThreadDispatcher.RunAsync(GameStateReader.CaptureProactiveSampleOnMainThread)
                : header;
            if (sample.Save.SaveBranchKey != header.Save.SaveBranchKey) return;
            var cards = await Task.Run(() => _session.EvaluateProactiveAsync(sample, isFullSample));
            NotifyProactiveCards(cards);
        }
        catch (Exception ex)
        {
            AssistantDiagnostics.Failure("suggestions.evaluate-failed", ex);
        }
        finally
        {
            MainThreadDispatcher.Post(() => _proactiveCheckInFlight = false);
        }
    }

    private void SetProactiveBranch(string branch)
    {
        if (_proactiveBranch == branch) return;
        _session.ProactiveTriggers.ResetBranch(_proactiveBranch);
        _proactiveBranch = branch;
        _lastProactiveCheckMs = 0;
        _unreadProactiveCount = 0;
        _proactiveOutcomes.Clear();
        _readProactiveIds.Clear();
        _proactiveCards.Clear();
        HideProactiveToast();
        RenderSuggestions();
        UpdateProactiveBadges();
    }

    public void SetDrawerOpen(bool open)
    {
        EnsureAttached();
        if (!open) _gamepad.Close();
        if (open != _isOpen)
        {
            _focusGamepadOnOpen = open;
            AssistantDiagnostics.Record(open ? "ui.opened" : "ui.closed");
        }
        _isOpen = open;
        if (_drawer is not null)
        {
            _drawer.style.display = _isOpen ? DisplayStyle.Flex : DisplayStyle.None;
        }

        UpdateEdgeHandlePlacement();

        if (_isOpen)
        {
            HideProactiveToast();
            if (_activeTab == "suggestions")
            {
                MarkSuggestionsRead();
                RenderSuggestions();
            }
            UpdateProactiveBadges();
            _ = RefreshContextAsync();
        }
    }

    public void ToggleDrawer() => SetDrawerOpen(!_isOpen);

    public void SwitchTab(string tab)
    {
        if (tab is not ("chat" or "suggestions" or "memory" or "settings")) tab = "chat";
        _activeTab = tab;
        if (_chatTabView is not null) _chatTabView.style.display = tab == "chat" ? DisplayStyle.Flex : DisplayStyle.None;
        if (_suggestionsTabView is not null) _suggestionsTabView.style.display = tab == "suggestions" ? DisplayStyle.Flex : DisplayStyle.None;
        if (_memoryTabView is not null) _memoryTabView.style.display = tab == "memory" ? DisplayStyle.Flex : DisplayStyle.None;
        if (_settingsTabView is not null) _settingsTabView.style.display = tab == "settings" ? DisplayStyle.Flex : DisplayStyle.None;

        if (tab == "suggestions")
        {
            MarkSuggestionsRead();
            RenderSuggestions();
        }

        UpdateTabButtonStyles();

        if (tab == "settings")
        {
            PopulateSettingsFields();
        }
        else if (tab == "memory")
        {
            RenderMemory();
        }
    }

    private void UpdateTabButtonStyles()
    {
        var activeBg = new Color(0.12f, 0.42f, 0.30f, 1f);
        var inactiveBg = new Color(0.14f, 0.18f, 0.25f, 1f);
        if (_chatTabBtn is not null) _chatTabBtn.style.backgroundColor = _activeTab == "chat" ? activeBg : inactiveBg;
        if (_suggestionsTabBtn is not null) _suggestionsTabBtn.style.backgroundColor = _activeTab == "suggestions" ? activeBg : inactiveBg;
        if (_memoryTabBtn is not null) _memoryTabBtn.style.backgroundColor = _activeTab == "memory" ? activeBg : inactiveBg;
        if (_settingsTabBtn is not null) _settingsTabBtn.style.backgroundColor = _activeTab == "settings" ? activeBg : inactiveBg;
        UpdateTabLabels();
    }

    private void UpdateTabLabels()
    {
        if (_chatTabBtn is not null) _chatTabBtn.text = T("对话", "Chat");
        if (_memoryTabBtn is not null) _memoryTabBtn.text = T("记忆", "Memory");
        if (_settingsTabBtn is not null) _settingsTabBtn.text = T("设置", "Settings");
        if (_suggestionsTabBtn is not null)
        {
            var count = _proactiveCards.Count(card => !card.IsDismissed);
            var unread = UnreadProactiveCount();
            _suggestionsTabBtn.text = unread > 0
                ? T($"建议 {FormatBadge(unread)}", $"Suggestions {FormatBadge(unread)}")
                : count > 0 ? T($"建议 ({count})", $"Suggestions ({count})") : T("建议", "Suggestions");
        }
    }

    private int UnreadProactiveCount() =>
        _proactiveCards.Count(card => !card.IsDismissed && !_readProactiveIds.Contains(card.SuggestionId));

    private static string FormatBadge(int count) => count > 99 ? "99+" : count.ToString();

    private void MarkSuggestionsRead()
    {
        foreach (var card in _proactiveCards.Where(card => !card.IsDismissed))
        {
            _readProactiveIds.Add(card.SuggestionId);
        }

        _unreadProactiveCount = 0;
        UpdateProactiveBadges();
    }

    private void UpdateProactiveBadges()
    {
        _unreadProactiveCount = UnreadProactiveCount();
        if (_edgeBadgeLabel is not null)
        {
            _edgeBadgeLabel.text = FormatBadge(_unreadProactiveCount);
            _edgeBadgeLabel.style.display = !_isOpen && _unreadProactiveCount > 0
                ? DisplayStyle.Flex
                : DisplayStyle.None;
        }

        UpdateTabLabels();
        UpdateEdgeHandlePlacement();
    }

    private float CurrentDrawerWidthPx()
    {
        var hostWidth = _overlayRoot?.layout.width ?? float.NaN;
        var target = _isWideDrawer ? DrawerWideWidthPx : DrawerCompactWidthPx;
        if (!float.IsFinite(hostWidth) || hostWidth <= 0f) return target;

        var maxWidth = Mathf.Min(Mathf.Max(440f, hostWidth * 0.64f), hostWidth - EdgeHandleWidth - DrawerRightMarginPx);
        return Mathf.Clamp(maxWidth, 1f, target);
    }

    private void ToggleDrawerWidth()
    {
        _isWideDrawer = !_isWideDrawer;
        if (_drawer is not null)
        {
            _drawer.style.width = CurrentDrawerWidthPx();
        }

        if (_wideToggleBtn is not null)
        {
            _wideToggleBtn.text = _isWideDrawer ? T("标准", "Compact") : T("宽屏", "Wide");
        }

        UpdateEdgeHandlePlacement();
    }

    public void NotifyExternalTurnCompleted(string userPrompt, AssistantTurnResponse response)
    {
        MainThreadDispatcher.Post(() =>
        {
            var header = GameStateReader.CaptureLightHeaderOnMainThread();
            if (response.SaveBranchKey != header.Save.SaveBranchKey) return;
            SetChatBranch(header);
            _hasUserSpoken = true;
            _lastLatencyMs = response.LatencyMs;
            if (response.ContextMetrics is not null) _lastContextMetrics = response.ContextMetrics;
            AppendChatBubble(T("玩家", "You"), userPrompt, isUser: true);
            AppendAssistantReply(response);
            UpdateContextStatsText();
            _ = RefreshContextAsync();
        });
    }

    private void AppendAssistantReply(AssistantTurnResponse response)
    {
        var thinkLabel = AssistantConfig.FormatThinkingModeLabel(response.ThinkingModeUsed, IsEn);
        var sender = response.Success
            ? T($"AI 助教 ({response.ModelUsed} · 思考:{thinkLabel} · {response.LatencyMs}ms)",
                $"AI Assistant ({response.ModelUsed} · Think:{thinkLabel} · {response.LatencyMs}ms)")
            : T("AI 助教 (离线保护)", "AI Assistant (Offline Fallback)");
        if (response.OutputTruncated)
        {
            sender += T(" · 模型已截断", " · Truncated by model");
        }

        AppendChatBubble(sender, response.AssistantText, isUser: false, reasoningText: response.ReasoningContent,
            proposals: response.Proposals, toolTrace: response.ToolTrace);
    }

    public void ResetChatDisplayFromExternal()
    {
        MainThreadDispatcher.Post(() =>
        {
            ResetChatScrollVisuals();
            _ = RefreshContextAsync();
        });
    }

    private void UpdateEdgeHandlePlacement()
    {
        if (_edgeHandle is null)
        {
            return;
        }

        _edgeHandle.style.right = _isOpen ? CurrentDrawerWidthPx() + DrawerRightMarginPx : 0f;
        if (_overlayRoot is { } viewport && float.IsFinite(viewport.layout.height) && viewport.layout.height > 0f)
        {
            _edgeHandle.style.top = CurrentHandleTop(viewport.layout.height);
        }

        _edgeHandle.tooltip = _isOpen
            ? T("收起 AI 助教", "Close AI Assistant")
            : T("打开 AI 助教", "Open AI Assistant");
        if (_edgeHandleLabel is not null)
        {
            _edgeHandleLabel.text = _isOpen
                ? T(">\n收\n起", ">\n×")
                : T("<\nA\nI\n助\n教", "<\nA\nI");
        }

        if (_edgeBadgeLabel is not null)
        {
            _edgeBadgeLabel.text = FormatBadge(_unreadProactiveCount);
            _edgeBadgeLabel.style.display = !_isOpen && _unreadProactiveCount > 0
                ? DisplayStyle.Flex
                : DisplayStyle.None;
        }

        var color = !_isOpen && _unreadProactiveCount > 0
            ? new Color(0.98f, 0.74f, 0.30f, 1f)
            : new Color(0.28f, 0.42f, 0.58f, 0.95f);
        _edgeHandle.style.borderTopColor = color;
        _edgeHandle.style.borderBottomColor = color;
        _edgeHandle.style.borderLeftColor = color;
        _edgeHandle.style.borderRightColor = color;
    }

    private void EnsureAttached()
    {
        try
        {
            if (_overlayRoot is not null && _overlayRoot.panel is not null &&
                _gameViewport?.panel is not null && _overlayDocument is not null &&
                _overlayDocument.gameObject.activeInHierarchy)
            {
                if (!_fontApplied)
                {
                    _fontApplied = ResolveAndApplyCjkFont(_overlayRoot);
                }

                return;
            }

            UIDocument? bestDoc = null;
            float bestScore = float.MinValue;
            foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (doc is null || doc == _overlayDocument || !doc.gameObject.activeInHierarchy ||
                    doc.rootVisualElement is null || doc.rootVisualElement.panel is null)
                {
                    continue;
                }

                var rect = doc.rootVisualElement.worldBound;
                if (!float.IsFinite(rect.width) || !float.IsFinite(rect.height) || rect.width < 640 || rect.height < 360)
                {
                    continue;
                }

                var hasText = HasVisibleTextElement(doc.rootVisualElement);
                // FM27 has several full-screen UIDocuments with different panel scales. The document
                // that actually contains the game UI has many children; UIHighlighting only has a few
                // and can use a different scale, which pushes the assistant drawer off-screen.
                var childWeight = Mathf.Min(doc.rootVisualElement.childCount, 40) * 10f;
                var score = (hasText ? 10000f : 0f) + doc.sortingOrder + childWeight;
                if (bestDoc is null || score >= bestScore)
                {
                    bestDoc = doc;
                    bestScore = score;
                }
            }

            if (bestDoc?.rootVisualElement is null)
            {
                return;
            }

            if (bestDoc.panelSettings is null)
            {
                return;
            }

            if (_overlayDocument is null || _overlayDocument.gameObject is null)
            {
                var go = new GameObject("Fm27AiAssistantOverlayDocument");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _overlayDocument = go.AddComponent<UIDocument>();
            }

            _overlayDocument.panelSettings = bestDoc.panelSettings;
            _overlayDocument.sortingOrder = Mathf.Max(bestDoc.sortingOrder + 50, 100);
            _overlayDocument.gameObject.SetActive(true);
            _overlayDocument.enabled = true;
            var overlayRoot = _overlayDocument.rootVisualElement;
            if (overlayRoot is null)
            {
                return;
            }

            // The dedicated UIDocument root is full-screen; let pointer input reach FM27 except on
            // the actual assistant handle/drawer children.
            overlayRoot.pickingMode = PickingMode.Ignore;

            var existing = overlayRoot.Q<VisualElement>(RootElementName);
            _gamepad.Release();
            existing?.RemoveFromHierarchy();

            _attachedDoc = _overlayDocument;
            BuildOverlay(overlayRoot);
            _gameViewportChanged ??= evt => ResizeOverlayViewport(evt.newRect);
            _gameViewport?.UnregisterCallback<GeometryChangedEvent>(_gameViewportChanged);
            _gameViewport = bestDoc.rootVisualElement;
            _gameViewport.RegisterCallback<GeometryChangedEvent>(_gameViewportChanged);
            ResizeOverlayViewport(_gameViewport.layout);
            _fontApplied = ResolveAndApplyCjkFont(_overlayRoot!);
            AssistantDiagnostics.Record("ui.attached");
            var bound = overlayRoot.worldBound;
            Plugin.Log?.LogInfo($"[Fm27AiAssistant] Attached dedicated UI Toolkit overlay document (template='{bestDoc.name}', sort={_overlayDocument.sortingOrder}, rect={bound.width:0}x{bound.height:0}, fontApplied={_fontApplied}, font={_resolvedFontName}).");
        }
        catch (Exception ex)
        {
            AssistantDiagnostics.Failure("ui.attach-failed", ex);
        }
    }

    private static float ClampHandleTop(float top, float height)
    {
        var bottom = Mathf.Max(0f, height - EdgeHandleHeight - DrawerRightMarginPx);
        return Mathf.Clamp(top, Mathf.Min(TopSafeInsetPx, bottom), bottom);
    }

    private float CurrentHandleTop(float height) =>
        ClampHandleTop(_handleTopPx >= 0f ? _handleTopPx : height * 0.42f, height);

    private void ResizeOverlayViewport(Rect viewport)
    {
        if (!float.IsFinite(viewport.width) || !float.IsFinite(viewport.height) ||
            viewport.width <= 0f || viewport.height <= 0f ||
            _overlayDocument?.rootVisualElement is not { } host)
        {
            return;
        }

        // A document with only absolutely positioned children can have a zero-height root.
        // Use the native game's measured extent in this shared panel's coordinate space.
        host.style.width = viewport.width;
        host.style.height = viewport.height;
    }

    private void BuildOverlay(VisualElement hostRoot)
    {
        _overlayRoot = new VisualElement { name = RootElementName };
        _overlayRoot.pickingMode = PickingMode.Ignore;
        _overlayRoot.style.position = Position.Absolute;
        _overlayRoot.style.left = 0;
        _overlayRoot.style.top = 0;
        // The host and overlay use UI Toolkit units, which follow the game's panel scale.
        _overlayRoot.style.right = 0;
        _overlayRoot.style.bottom = 0;
        _handleTopPx = _session.GetConfig(redacted: true).HandleTopPx;

        _edgeHandle = new VisualElement { name = "fm27-ai-edge-handle" };
        _edgeHandle.style.position = Position.Absolute;
        _edgeHandle.style.top = TopSafeInsetPx;
        _edgeHandle.style.right = _isOpen ? CurrentDrawerWidthPx() + DrawerRightMarginPx : 0f;
        _edgeHandle.style.width = EdgeHandleWidth;
        _edgeHandle.style.height = EdgeHandleHeight;
        _edgeHandle.style.backgroundColor = new Color(0.10f, 0.34f, 0.24f, 0.92f);
        _edgeHandle.style.borderTopLeftRadius = 8;
        _edgeHandle.style.borderBottomLeftRadius = 8;
        _edgeHandle.style.borderTopRightRadius = 0;
        _edgeHandle.style.borderBottomRightRadius = 0;
        _edgeHandle.style.borderTopWidth = 1;
        _edgeHandle.style.borderBottomWidth = 1;
        _edgeHandle.style.borderLeftWidth = 1;
        _edgeHandle.style.borderRightWidth = 0;
        var accentBorder = new Color(0.27f, 0.78f, 0.55f, 0.9f);
        _edgeHandle.style.borderTopColor = accentBorder;
        _edgeHandle.style.borderBottomColor = accentBorder;
        _edgeHandle.style.borderLeftColor = accentBorder;
        _edgeHandle.style.justifyContent = Justify.Center;
        _edgeHandle.style.alignItems = Align.Center;

        _edgeHandleLabel = new Label();
        _edgeHandleLabel.style.color = Color.white;
        _edgeHandleLabel.style.fontSize = 11;
        _edgeHandleLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
        _edgeHandleLabel.pickingMode = PickingMode.Ignore;
        _edgeHandle.Add(_edgeHandleLabel);

        _edgeBadgeLabel = new Label();
        _edgeBadgeLabel.pickingMode = PickingMode.Ignore;
        _edgeBadgeLabel.style.position = Position.Absolute;
        _edgeBadgeLabel.style.top = 2;
        _edgeBadgeLabel.style.left = 2;
        _edgeBadgeLabel.style.right = 2;
        _edgeBadgeLabel.style.height = 16;
        _edgeBadgeLabel.style.paddingLeft = 1;
        _edgeBadgeLabel.style.paddingRight = 1;
        _edgeBadgeLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
        _edgeBadgeLabel.style.fontSize = 10;
        _edgeBadgeLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        _edgeBadgeLabel.style.color = new Color(0.12f, 0.08f, 0.03f, 1f);
        _edgeBadgeLabel.style.backgroundColor = new Color(0.98f, 0.74f, 0.30f, 1f);
        _edgeBadgeLabel.style.borderTopLeftRadius = 9;
        _edgeBadgeLabel.style.borderTopRightRadius = 9;
        _edgeBadgeLabel.style.borderBottomLeftRadius = 9;
        _edgeBadgeLabel.style.borderBottomRightRadius = 9;
        _edgeBadgeLabel.style.display = DisplayStyle.None;
        _edgeHandle.Add(_edgeBadgeLabel);
        UpdateEdgeHandlePlacement();

        _edgeHandle.RegisterCallback<PointerDownEvent>((Action<PointerDownEvent>)(evt =>
        {
            if (evt.button != 0) return;
            _isDraggingHandle = true;
            _handleDragged = false;
            _dragStartPointerY = evt.position.y;
            _dragStartTop = _edgeHandle.layout.y;
            var handler = _edgeHandle.TryCast<IEventHandler>();
            if (handler is not null) PointerCaptureHelper.CapturePointer(handler, evt.pointerId);
            evt.StopPropagation();
        }));

        _edgeHandle.RegisterCallback<PointerMoveEvent>((Action<PointerMoveEvent>)(evt =>
        {
            if (!_isDraggingHandle) return;
            var handler = _edgeHandle.TryCast<IEventHandler>();
            if (handler is not null && !PointerCaptureHelper.HasPointerCapture(handler, evt.pointerId)) return;
            var deltaY = evt.position.y - _dragStartPointerY;
            if (Mathf.Abs(deltaY) > 6f)
            {
                _handleDragged = true;
            }

            if (_handleDragged)
            {
                _handleTopPx = ClampHandleTop(_dragStartTop + deltaY, _overlayRoot.layout.height);
                _edgeHandle.style.top = _handleTopPx;
                if (_proactiveToast is not null) PositionProactiveToast(_proactiveToast);
            }

            evt.StopPropagation();
        }));

        _edgeHandle.RegisterCallback<PointerUpEvent>((Action<PointerUpEvent>)(evt =>
        {
            if (!_isDraggingHandle) return;
            _isDraggingHandle = false;
            var handler = _edgeHandle.TryCast<IEventHandler>();
            if (handler is not null && PointerCaptureHelper.HasPointerCapture(handler, evt.pointerId))
            {
                PointerCaptureHelper.ReleasePointer(handler, evt.pointerId);
            }

            if (_handleDragged)
            {
                var updated = _session.GetConfig(redacted: false);
                updated.HandleTopPx = _handleTopPx;
                _session.UpdateConfig(updated);
            }
            else
            {
                ToggleDrawer();
            }

            evt.StopPropagation();
        }));

        _edgeHandle.RegisterCallback<PointerCaptureOutEvent>((Action<PointerCaptureOutEvent>)(_ =>
            _isDraggingHandle = false));

        _overlayRoot.Add(_edgeHandle);

        _drawer = new VisualElement();
        _drawer.style.position = Position.Absolute;
        _drawer.style.top = TopSafeInsetPx;
        _drawer.style.right = DrawerRightMarginPx;
        _drawer.style.width = CurrentDrawerWidthPx();
        _drawer.style.backgroundColor = new Color(0.08f, 0.10f, 0.14f, 0.96f);
        _drawer.style.borderTopLeftRadius = 10;
        _drawer.style.borderTopRightRadius = 10;
        _drawer.style.borderBottomLeftRadius = 10;
        _drawer.style.borderBottomRightRadius = 10;
        _drawer.style.borderTopWidth = 1;
        _drawer.style.borderBottomWidth = 1;
        _drawer.style.borderLeftWidth = 1;
        _drawer.style.borderRightWidth = 1;
        var drawerBorder = new Color(0.24f, 0.31f, 0.42f, 0.95f);
        _drawer.style.borderTopColor = drawerBorder;
        _drawer.style.borderBottomColor = drawerBorder;
        _drawer.style.borderLeftColor = drawerBorder;
        _drawer.style.borderRightColor = drawerBorder;
        _drawer.style.paddingLeft = 12;
        _drawer.style.paddingRight = 12;
        _drawer.style.paddingTop = 10;
        _drawer.style.paddingBottom = 10;
        _drawer.style.flexDirection = FlexDirection.Column;
        _drawer.style.display = _isOpen ? DisplayStyle.Flex : DisplayStyle.None;

        // Header
        var header = new VisualElement();
        header.style.flexDirection = FlexDirection.Row;
        header.style.justifyContent = Justify.SpaceBetween;
        header.style.alignItems = Align.Center;
        header.style.flexShrink = 0;
        header.style.minHeight = 30;
        header.style.marginBottom = 6;

        _titleLabel = new Label();
        _titleLabel.style.color = new Color(0.95f, 0.97f, 1f, 1f);
        _titleLabel.style.fontSize = 16;
        _titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        header.Add(_titleLabel);

        var headerActions = new VisualElement();
        headerActions.style.flexDirection = FlexDirection.Row;
        _wideToggleBtn = CreateSmallButton(string.Empty, ToggleDrawerWidth, new Color(0.16f, 0.22f, 0.32f, 1f));
        _refreshButton = CreateSmallButton(string.Empty, () => _ = RefreshContextAsync(), new Color(0.18f, 0.24f, 0.34f, 1f));
        _closeButton = CreateSmallButton(string.Empty, () => SetDrawerOpen(false), new Color(0.32f, 0.16f, 0.18f, 1f));
        headerActions.Add(_wideToggleBtn);
        headerActions.Add(_refreshButton);
        headerActions.Add(_closeButton);
        header.Add(headerActions);
        _drawer.Add(header);

        // Context badge
        _contextBadge = new Label();
        _contextBadge.style.color = new Color(0.72f, 0.87f, 0.80f, 1f);
        _contextBadge.style.fontSize = 11;
        _contextBadge.style.whiteSpace = WhiteSpace.Normal;
        _contextBadge.style.flexShrink = 0;
        _contextBadge.style.marginBottom = 6;
        _drawer.Add(_contextBadge);

        // Status banner
        _statusBanner = new Label(string.Empty);
        _statusBanner.style.color = new Color(0.98f, 0.86f, 0.45f, 1f);
        _statusBanner.style.fontSize = 11;
        _statusBanner.style.whiteSpace = WhiteSpace.Normal;
        _statusBanner.style.flexShrink = 0;
        _statusBanner.style.marginBottom = 6;
        _statusBanner.style.display = DisplayStyle.None;
        _drawer.Add(_statusBanner);

        // Tabs bar
        var tabs = new VisualElement();
        tabs.style.flexDirection = FlexDirection.Row;
        tabs.style.flexShrink = 0;
        tabs.style.minHeight = 30;
        tabs.style.marginBottom = 8;
        tabs.style.flexWrap = Wrap.Wrap;
        _chatTabBtn = CreateTabButton(string.Empty, () => SwitchTab("chat"));
        _suggestionsTabBtn = CreateTabButton(string.Empty, () => SwitchTab("suggestions"));
        _memoryTabBtn = CreateTabButton(string.Empty, () => SwitchTab("memory"));
        _settingsTabBtn = CreateTabButton(string.Empty, () => SwitchTab("settings"));
        tabs.Add(_chatTabBtn);
        tabs.Add(_suggestionsTabBtn);
        tabs.Add(_memoryTabBtn);
        tabs.Add(_settingsTabBtn);
        _drawer.Add(tabs);

        _chatTabView = BuildChatTab();
        _suggestionsTabView = BuildSuggestionsTab();
        _memoryTabView = BuildMemoryTab();
        _settingsScroll = new ScrollView(ScrollViewMode.Vertical);
        _settingsScroll.style.flexGrow = 1;
        _settingsScroll.style.minHeight = 0;
        StyleSlimScrollView(_settingsScroll);
        var settings = BuildSettingsTab();
        settings.style.flexShrink = 0;
        _settingsScroll.Add(settings);
        _settingsTabView = _settingsScroll;

        _drawer.Add(_chatTabView);
        _drawer.Add(_suggestionsTabView);
        _drawer.Add(_memoryTabView);
        _drawer.Add(_settingsTabView);

        _overlayRoot.Add(_drawer);
        _overlayRoot.RegisterCallback<GeometryChangedEvent>((Action<GeometryChangedEvent>)(evt =>
        {
            if (evt.newRect.width <= 0f || evt.newRect.height <= 0f) return;
            _drawer.style.width = CurrentDrawerWidthPx();
            _drawer.style.height = Mathf.Clamp(evt.newRect.height - TopSafeInsetPx - DrawerRightMarginPx, 1f, 860f);
            UpdateEdgeHandlePlacement();
            if (_proactiveToast is not null) PositionProactiveToast(_proactiveToast);
        }));
        hostRoot.Add(_overlayRoot);

        ApplyLocalizedLabels();
        SwitchTab(_activeTab);
        RenderSuggestions();
        UpdateProactiveBadges();
    }

    private VisualElement BuildChatTab()
    {
        var panel = new VisualElement();
        panel.style.flexGrow = 1;
        panel.style.flexShrink = 1;
        panel.style.minHeight = 0;
        panel.style.overflow = Overflow.Hidden;
        panel.style.flexDirection = FlexDirection.Column;

        _chatTailUpdateQueued = false;
        _chatScroll = new ScrollView(ScrollViewMode.Vertical);
        _chatScroll.style.flexGrow = 1;
        _chatScroll.style.flexShrink = 1;
        _chatScroll.style.minHeight = 0;
        _chatScroll.style.overflow = Overflow.Hidden;
        _chatScroll.style.backgroundColor = new Color(0.05f, 0.07f, 0.10f, 0.9f);
        _chatScroll.style.paddingLeft = 8;
        _chatScroll.style.paddingRight = 6;
        _chatScroll.style.paddingTop = 6;
        _chatScroll.style.paddingBottom = 6;
        _chatScroll.style.marginBottom = 6;
        StyleSlimScrollView(_chatScroll);
        var chatScroll = _chatScroll;
        var scroller = chatScroll.verticalScroller;
        _chatScrollHigh = scroller.highValue;
        scroller.valueChanged += (Action<float>)(value =>
        {
            // Layout can clamp the value while changing the range. Only a move
            // within the current range changes the player's follow preference.
            var high = scroller.highValue;
            if (high == _chatScrollHigh)
                _followChatTail = high - value <= 4f;
            _chatScrollHigh = high;
        });
        void OnChatGeometryChanged(GeometryChangedEvent _)
        {
            _chatScrollHigh = scroller.highValue;
            ScrollChatToBottom();
        }
        chatScroll.contentContainer.RegisterCallback<GeometryChangedEvent>((Action<GeometryChangedEvent>)OnChatGeometryChanged);
        chatScroll.contentViewport.RegisterCallback<GeometryChangedEvent>((Action<GeometryChangedEvent>)OnChatGeometryChanged);
        _chatMessages = new VisualElement();
        chatScroll.Add(_chatMessages);
        BuildRecommendedTopics();
        chatScroll.Add(_recommendationsBlock);
        panel.Add(chatScroll);

        // Live context budget indicator strip
        _contextStatsLabel = new Label();
        _contextStatsLabel.style.color = new Color(0.64f, 0.78f, 0.86f, 1f);
        _contextStatsLabel.style.fontSize = 10;
        _contextStatsLabel.style.whiteSpace = WhiteSpace.Normal;
        _contextStatsLabel.style.flexShrink = 0;
        _contextStatsLabel.style.marginBottom = 4;
        panel.Add(_contextStatsLabel);

        // Per-chat thinking mode selector
        _chatThinkingMode = _session.GetConfig(redacted: true).EffectiveThinkingMode;
        var (chatThinkingRow, chatThinkingLbl) = BuildThinkingModeSelector(
            _chatThinkingButtons,
            _chatThinkingMode,
            mode =>
            {
                _chatThinkingMode = mode;
                UpdateThinkingButtonStyles(_chatThinkingButtons, _chatThinkingMode);
            });
        _chatThinkingLabel = chatThinkingLbl;
        chatThinkingRow.style.flexShrink = 0;
        chatThinkingRow.style.minHeight = 28;
        chatThinkingRow.style.marginBottom = 6;
        var thinkingSpacer = new VisualElement();
        thinkingSpacer.style.flexGrow = 1;
        chatThinkingRow.Add(thinkingSpacer);
        _newChatBtn = CreateSmallButton(string.Empty, StartNewChatFromUi, new Color(0.18f, 0.26f, 0.34f, 1f));
        _newChatBtn.style.fontSize = 11;
        _newChatBtn.style.marginRight = 0;
        chatThinkingRow.Add(_newChatBtn);
        panel.Add(chatThinkingRow);

        var inputRow = new VisualElement();
        inputRow.style.flexDirection = FlexDirection.Row;
        inputRow.style.alignItems = Align.Center;
        inputRow.style.flexShrink = 0;
        inputRow.style.minHeight = 34;

        _chatInput = new TextField { multiline = false };
        _chatInput.style.flexGrow = 1;
        _chatInput.style.minHeight = 32;
        _chatInput.style.marginRight = 6;
        GuardTextFieldInput(_chatInput);
        var input = _chatInput;
        input.RegisterCallback<KeyDownEvent>((Action<KeyDownEvent>)(evt => HandleChatInputKey(input, evt)),
            TrickleDown.TrickleDown);
        _chatInput.style.flexShrink = 1;
        _chatInput.style.minWidth = 0;
        inputRow.Add(_chatInput);

        _sendButton = CreateSmallButton(string.Empty, () => SendCurrentChat("auto"), new Color(0.13f, 0.45f, 0.30f, 1f));
        _sendButton.style.minHeight = 30;
        _sendButton.style.minWidth = 58;
        _sendButton.style.marginRight = 0;
        inputRow.Add(_sendButton);
        panel.Add(inputRow);

        AppendChatBubble(
            T("系统", "System"),
            T("已接入 FM27 实机上下文。选择一个推荐话题，或输入战术、阵容或训练问题。游戏修改会先预览，等待你确认。",
              "Connected to live FM27 context. Choose a suggested prompt or ask about tactics, squad selection or training. Game changes await your confirmation."),
            isUser: false);
        return panel;
    }

    private VisualElement BuildSuggestionsTab()
    {
        var panel = new VisualElement();
        panel.style.flexGrow = 1;
        panel.style.flexShrink = 1;
        panel.style.minHeight = 0;
        panel.style.flexDirection = FlexDirection.Column;

        var headerRow = new VisualElement();
        headerRow.style.flexDirection = FlexDirection.Row;
        headerRow.style.alignItems = Align.Center;
        headerRow.style.justifyContent = Justify.SpaceBetween;
        headerRow.style.flexShrink = 0;
        headerRow.style.marginBottom = 6;

        _suggestionsHeaderLabel = new Label();
        _suggestionsHeaderLabel.style.color = new Color(0.98f, 0.86f, 0.55f, 1f);
        _suggestionsHeaderLabel.style.fontSize = 12;
        _suggestionsHeaderLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        _suggestionsHeaderLabel.style.flexShrink = 1;
        headerRow.Add(_suggestionsHeaderLabel);

        var markReadBtn = CreateSmallButton(T("全部已读", "Mark all read"), () =>
        {
            MarkSuggestionsRead();
            RenderSuggestions();
        }, new Color(0.18f, 0.30f, 0.26f, 1f));
        markReadBtn.style.fontSize = 10;
        markReadBtn.style.flexShrink = 0;
        headerRow.Add(markReadBtn);
        panel.Add(headerRow);

        _suggestionsScroll = new ScrollView(ScrollViewMode.Vertical);
        _suggestionsScroll.style.flexGrow = 1;
        _suggestionsScroll.style.flexShrink = 1;
        _suggestionsScroll.style.minHeight = 0;
        _suggestionsScroll.style.overflow = Overflow.Hidden;
        _suggestionsScroll.style.backgroundColor = new Color(0.05f, 0.07f, 0.10f, 0.9f);
        _suggestionsScroll.style.paddingLeft = 8;
        _suggestionsScroll.style.paddingRight = 6;
        _suggestionsScroll.style.paddingTop = 6;
        _suggestionsScroll.style.paddingBottom = 6;
        StyleSlimScrollView(_suggestionsScroll);
        panel.Add(_suggestionsScroll);

        _suggestionsEmptyLabel = new Label(T(
            "暂无主动建议。比赛、伤病、收件箱、合同、外租或打开球员/招募页面时，建议会出现在这里。",
            "No proactive advice yet. Suggestions appear here for matches, injuries, inbox, contracts, loans, or when a player/recruitment page is open."));
        _suggestionsEmptyLabel.style.color = new Color(0.62f, 0.70f, 0.78f, 1f);
        _suggestionsEmptyLabel.style.fontSize = 11;
        _suggestionsEmptyLabel.style.whiteSpace = WhiteSpace.Normal;
        _suggestionsEmptyLabel.style.marginTop = 8;
        _suggestionsEmptyLabel.style.marginLeft = 2;
        _suggestionsScroll.Add(_suggestionsEmptyLabel);

        _suggestionsList = new VisualElement();
        _suggestionsList.style.flexDirection = FlexDirection.Column;
        _suggestionsScroll.Add(_suggestionsList);
        RenderSuggestions();
        return panel;
    }

    private void BuildRecommendedTopics()
    {
        _recommendationsBlock = new VisualElement();
        _recommendationsBlock.style.flexDirection = FlexDirection.Column;
        _recommendationsBlock.style.backgroundColor = new Color(0.09f, 0.13f, 0.19f, 0.92f);
        _recommendationsBlock.style.paddingLeft = 8;
        _recommendationsBlock.style.paddingRight = 8;
        _recommendationsBlock.style.paddingTop = 6;
        _recommendationsBlock.style.paddingBottom = 4;
        _recommendationsBlock.style.marginTop = 4;
        _recommendationsBlock.style.marginBottom = 6;
        _recommendationsBlock.style.borderTopLeftRadius = 6;
        _recommendationsBlock.style.borderTopRightRadius = 6;
        _recommendationsBlock.style.borderBottomLeftRadius = 6;
        _recommendationsBlock.style.borderBottomRightRadius = 6;
        _recommendationsBlock.style.borderTopWidth = 1;
        _recommendationsBlock.style.borderBottomWidth = 1;
        _recommendationsBlock.style.borderLeftWidth = 1;
        _recommendationsBlock.style.borderRightWidth = 1;
        var recBorder = new Color(0.20f, 0.34f, 0.44f, 0.9f);
        _recommendationsBlock.style.borderTopColor = recBorder;
        _recommendationsBlock.style.borderBottomColor = recBorder;
        _recommendationsBlock.style.borderLeftColor = recBorder;
        _recommendationsBlock.style.borderRightColor = recBorder;

        _recommendationsHeader = new Label();
        _recommendationsHeader.style.color = new Color(0.66f, 0.89f, 0.78f, 1f);
        _recommendationsHeader.style.fontSize = 11;
        _recommendationsHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
        _recommendationsHeader.style.marginBottom = 5;
        _recommendationsBlock.Add(_recommendationsHeader);

        _recommendationsList = new VisualElement();
        _recommendationsList.style.flexDirection = FlexDirection.Column;
        _recommendationsBlock.Add(_recommendationsList);
    }

    private void RenderSuggestions()
    {
        if (_suggestionsList is null) return;
        _suggestionsList.Clear();
        var active = _proactiveCards.Where(card => !card.IsDismissed)
            .OrderByDescending(card => card.CreatedAtUtc).ToList();
        if (_suggestionsHeaderLabel is not null)
        {
            var unread = UnreadProactiveCount();
            _suggestionsHeaderLabel.text = unread > 0
                ? T($"主动建议 · {active.Count} 条（{unread} 未读）", $"Proactive advice · {active.Count} ({unread} unread)")
                : T($"主动建议 · {active.Count} 条", $"Proactive advice · {active.Count}");
        }

        if (_suggestionsEmptyLabel is not null)
        {
            _suggestionsEmptyLabel.style.display = active.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        foreach (var card in active)
        {
            _suggestionsList.Add(BuildSuggestionCard(card));
        }
    }

    private VisualElement BuildSuggestionCard(ProactiveSuggestionCard card)
    {
        var item = new VisualElement();
        item.style.backgroundColor = new Color(0.08f, 0.12f, 0.17f, 0.96f);
        item.style.paddingLeft = 10;
        item.style.paddingRight = 10;
        item.style.paddingTop = 8;
        item.style.paddingBottom = 8;
        item.style.marginBottom = 8;
        item.style.borderTopLeftRadius = 7;
        item.style.borderTopRightRadius = 7;
        item.style.borderBottomLeftRadius = 7;
        item.style.borderBottomRightRadius = 7;
        item.style.borderTopWidth = 1;
        item.style.borderBottomWidth = 1;
        item.style.borderLeftWidth = 3;
        item.style.borderRightWidth = 1;
        var border = new Color(0.28f, 0.38f, 0.48f, 0.9f);
        item.style.borderTopColor = border;
        item.style.borderRightColor = border;
        item.style.borderBottomColor = border;
        item.style.borderLeftColor = new Color(0.98f, 0.74f, 0.30f, 1f);

        var header = new VisualElement();
        header.style.flexDirection = FlexDirection.Row;
        header.style.alignItems = Align.Center;
        header.style.justifyContent = Justify.SpaceBetween;
        header.style.marginBottom = 4;

        var title = new Label(T($"主动建议 · {card.Signal.Headline}", $"Proactive · {card.Signal.Headline}"));
        title.style.color = new Color(0.98f, 0.86f, 0.55f, 1f);
        title.style.fontSize = 12;
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        title.style.whiteSpace = WhiteSpace.Normal;
        title.style.flexGrow = 1;
        title.style.flexShrink = 1;
        header.Add(title);

        var actions = new VisualElement();
        actions.style.flexDirection = FlexDirection.Row;
        actions.style.flexShrink = 0;
        var discuss = CreateSmallButton(T("到对话继续", "Discuss in chat"), () => OpenProactiveChat(card),
            new Color(0.18f, 0.30f, 0.46f, 1f));
        discuss.name = "fm27ai-discuss-suggestion";
        discuss.style.fontSize = 10;
        actions.Add(discuss);
        var dismiss = CreateSmallButton(T("忽略", "Dismiss"), () => DismissProactiveCard(card.SuggestionId),
            new Color(0.24f, 0.18f, 0.20f, 1f));
        dismiss.style.fontSize = 10;
        actions.Add(dismiss);
        header.Add(actions);
        item.Add(header);

        var summary = new Label(card.Summary);
        summary.style.color = new Color(0.89f, 0.93f, 0.97f, 1f);
        summary.style.fontSize = 11;
        summary.style.whiteSpace = WhiteSpace.Normal;
        summary.style.marginBottom = 3;
        item.Add(summary);

        if (!string.IsNullOrWhiteSpace(card.Signal.EvidenceSummary))
        {
            var evidence = new Label(card.Signal.EvidenceSummary);
            evidence.style.color = new Color(0.68f, 0.78f, 0.86f, 1f);
            evidence.style.fontSize = 10;
            evidence.style.whiteSpace = WhiteSpace.Normal;
            evidence.style.marginBottom = 3;
            item.Add(evidence);
        }

        if (card.Proposal is { } proposal)
        {
            item.Add(_proactiveOutcomes.TryGetValue(card.SuggestionId, out var result)
                ? BuildProactiveOutcome(result)
                : BuildInlineProposalCard(proposal));
        }

        ApplyFontRecursive(item);
        return item;
    }

    private VisualElement BuildMemoryTab()
    {
        var panel = new VisualElement();
        panel.style.flexGrow = 1;
        panel.style.flexShrink = 1;
        panel.style.minHeight = 0;
        panel.style.overflow = Overflow.Hidden;
        panel.style.flexDirection = FlexDirection.Column;

        // Row 1: scope segmented control + raw AGENTS.md editor toggle.
        var scopeRow = new VisualElement();
        scopeRow.style.flexDirection = FlexDirection.Row;
        scopeRow.style.alignItems = Align.Center;
        scopeRow.style.flexShrink = 0;
        scopeRow.style.marginBottom = 5;

        _memorySaveScopeBtn = CreateSmallButton(T("当前档", "This save"), () => SetMemoryScope("save"), new Color(0.15f, 0.19f, 0.26f, 1f));
        _memoryGlobalScopeBtn = CreateSmallButton(T("全局 AGENTS.md", "Global AGENTS.md"), () => SetMemoryScope("global"), new Color(0.15f, 0.19f, 0.26f, 1f));
        _memorySaveScopeBtn.style.fontSize = 11;
        _memoryGlobalScopeBtn.style.fontSize = 11;
        scopeRow.Add(_memorySaveScopeBtn);
        scopeRow.Add(_memoryGlobalScopeBtn);

        var scopeSpacer = new VisualElement();
        scopeSpacer.style.flexGrow = 1;
        scopeRow.Add(scopeSpacer);

        _editGlobalMarkdownBtn = CreateSmallButton(T("编辑全局原文", "Edit AGENTS.md"), ToggleGlobalMarkdownEditor, new Color(0.18f, 0.26f, 0.34f, 1f));
        _editGlobalMarkdownBtn.style.fontSize = 11;
        scopeRow.Add(_editGlobalMarkdownBtn);
        panel.Add(scopeRow);

        // Row 2: preference key.
        _prefKeyField = new TextField(T("偏好项", "Key")) { value = string.Empty };
        _prefKeyField.style.flexGrow = 0;
        _prefKeyField.style.minWidth = 0;
        _prefKeyField.style.minHeight = 28;
        _prefKeyField.style.marginBottom = 4;
        GuardTextFieldInput(_prefKeyField);
        _prefKeyField.style.flexShrink = 0;
        ConstrainFieldLabel(_prefKeyField, 54f);
        panel.Add(_prefKeyField);

        // Row 3: preference value + save button.
        var valueRow = new VisualElement();
        valueRow.style.flexDirection = FlexDirection.Row;
        valueRow.style.alignItems = Align.Center;
        valueRow.style.flexShrink = 0;
        valueRow.style.marginBottom = 5;

        _prefValField = new TextField(T("内容", "Value")) { value = string.Empty };
        _prefValField.style.flexGrow = 1;
        _prefValField.style.minWidth = 0;
        _prefValField.style.marginRight = 6;
        GuardTextFieldInput(_prefValField);
        _prefValField.style.flexShrink = 1;
        ConstrainFieldLabel(_prefValField, 54f);
        valueRow.Add(_prefValField);

        _savePrefButton = CreateSmallButton(string.Empty, SavePreferenceFromUi, new Color(0.13f, 0.45f, 0.30f, 1f));
        _savePrefButton.style.minWidth = 58;
        _savePrefButton.style.marginRight = 0;
        valueRow.Add(_savePrefButton);
        panel.Add(valueRow);

        // Collapsible raw Markdown editor for AGENTS.md.
        _globalEditorPanel = new VisualElement();
        _globalEditorPanel.style.flexShrink = 0;
        _globalEditorPanel.style.display = DisplayStyle.None;
        _globalEditorPanel.style.backgroundColor = new Color(0.06f, 0.09f, 0.13f, 0.95f);
        _globalEditorPanel.style.paddingLeft = 8;
        _globalEditorPanel.style.paddingRight = 8;
        _globalEditorPanel.style.paddingTop = 6;
        _globalEditorPanel.style.paddingBottom = 6;
        _globalEditorPanel.style.marginBottom = 6;
        _globalEditorPanel.style.borderTopLeftRadius = 6;
        _globalEditorPanel.style.borderTopRightRadius = 6;
        _globalEditorPanel.style.borderBottomLeftRadius = 6;
        _globalEditorPanel.style.borderBottomRightRadius = 6;

        _globalMarkdownField = new TextField { multiline = true };
        _globalMarkdownField.style.height = 130;
        _globalMarkdownField.style.minHeight = 130;
        _globalMarkdownField.style.whiteSpace = WhiteSpace.Normal;
        GuardTextFieldInput(_globalMarkdownField);
        _globalEditorPanel.Add(_globalMarkdownField);

        var editorActions = new VisualElement();
        editorActions.style.flexDirection = FlexDirection.Row;
        editorActions.style.marginTop = 5;
        _saveGlobalMarkdownBtn = CreateSmallButton(string.Empty, SaveGlobalMarkdownFromUi, new Color(0.13f, 0.45f, 0.30f, 1f));
        _cancelGlobalMarkdownBtn = CreateSmallButton(string.Empty, () =>
        {
            if (_globalEditorPanel is not null) _globalEditorPanel.style.display = DisplayStyle.None;
        }, new Color(0.28f, 0.20f, 0.22f, 1f));
        _saveGlobalMarkdownBtn.style.fontSize = 11;
        _cancelGlobalMarkdownBtn.style.fontSize = 11;
        editorActions.Add(_saveGlobalMarkdownBtn);
        editorActions.Add(_cancelGlobalMarkdownBtn);
        _globalEditorPanel.Add(editorActions);
        panel.Add(_globalEditorPanel);

        _memoryStatusLabel = new Label();
        _memoryStatusLabel.style.color = new Color(0.76f, 0.84f, 0.92f, 1f);
        _memoryStatusLabel.style.fontSize = 10;
        _memoryStatusLabel.style.whiteSpace = WhiteSpace.Normal;
        _memoryStatusLabel.style.flexShrink = 0;
        _memoryStatusLabel.style.marginBottom = 4;
        panel.Add(_memoryStatusLabel);

        _memoryScroll = new ScrollView(ScrollViewMode.Vertical);
        _memoryScroll.style.flexGrow = 1;
        _memoryScroll.style.flexShrink = 1;
        _memoryScroll.style.minHeight = 0;
        _memoryScroll.style.overflow = Overflow.Hidden;
        _memoryScroll.style.backgroundColor = new Color(0.05f, 0.07f, 0.10f, 0.9f);
        _memoryScroll.style.paddingLeft = 8;
        _memoryScroll.style.paddingRight = 6;
        _memoryScroll.style.paddingTop = 6;
        _memoryScroll.style.paddingBottom = 6;
        _memoryScroll.style.borderTopLeftRadius = 6;
        _memoryScroll.style.borderTopRightRadius = 6;
        _memoryScroll.style.borderBottomLeftRadius = 6;
        _memoryScroll.style.borderBottomRightRadius = 6;
        StyleSlimScrollView(_memoryScroll);
        panel.Add(_memoryScroll);

        UpdateMemoryScopeStyles();
        return panel;
    }

    private void SetMemoryScope(string scope)
    {
        _memoryScope = scope == "global" ? "global" : "save";
        UpdateMemoryScopeStyles();
        if (_memoryStatusLabel is not null)
        {
            _memoryStatusLabel.text = _memoryScope == "global"
                ? T("作用域：全局 AGENTS.md（跨存档生效，优先级低于本档）", "Scope: global AGENTS.md (all saves; lower precedence than this save)")
                : T("作用域：当前存档（与全局冲突时优先）", "Scope: this save (overrides global on conflicts)");
        }
    }

    private void UpdateMemoryScopeStyles()
    {
        var activeBg = new Color(0.13f, 0.48f, 0.31f, 1f);
        var inactiveBg = new Color(0.15f, 0.19f, 0.26f, 1f);
        if (_memorySaveScopeBtn is not null) _memorySaveScopeBtn.style.backgroundColor = _memoryScope == "save" ? activeBg : inactiveBg;
        if (_memoryGlobalScopeBtn is not null) _memoryGlobalScopeBtn.style.backgroundColor = _memoryScope == "global" ? activeBg : inactiveBg;
    }

    private void SavePreferenceFromUi()
    {
        var k = _prefKeyField?.value?.Trim() ?? string.Empty;
        var v = _prefValField?.value?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(k))
        {
            SetMemoryStatus(T("请输入偏好项名称。", "Enter a preference key."));
            return;
        }

        if (string.IsNullOrWhiteSpace(v))
        {
            SetMemoryStatus(T("请输入偏好内容，或使用 × 删除该条。", "Enter a value, or use × to remove the rule."));
            return;
        }

        var scope = _memoryScope;
        _ = Task.Run(async () =>
        {
            try
            {
                await _session.SetPreferenceAsync(k, v, scope);
                MainThreadDispatcher.Post(() =>
                {
                    SetMemoryStatus(scope == "global"
                        ? T($"已写入全局 AGENTS.md：{k}", $"Global AGENTS.md updated: {k}")
                        : T($"已写入当前档偏好：{k}", $"Save preference updated: {k}"));
                    _ = RefreshContextAsync();
                });
            }
            catch (Exception ex)
            {
                MainThreadDispatcher.Post(() => SetMemoryStatus(T($"保存失败：{ex.Message}", $"Save failed: {ex.Message}")));
            }
        });
    }

    private void ToggleGlobalMarkdownEditor()
    {
        if (_globalEditorPanel is null) return;
        var showing = _globalEditorPanel.style.display.value == DisplayStyle.Flex;
        if (!showing)
        {
            if (_globalMarkdownField is not null)
            {
                _globalMarkdownField.value = _session.GlobalPreferences.LoadRawMarkdown();
            }
            _globalEditorPanel.style.display = DisplayStyle.Flex;
            _editGlobalMarkdownBtn!.text = T("收起原文", "Hide raw");
        }
        else
        {
            _globalEditorPanel.style.display = DisplayStyle.None;
            _editGlobalMarkdownBtn!.text = T("编辑全局原文", "Edit AGENTS.md");
        }
    }

    private void SaveGlobalMarkdownFromUi()
    {
        var markdown = _globalMarkdownField?.value ?? string.Empty;
        _ = Task.Run(async () =>
        {
            try
            {
                _session.SaveGlobalPreferencesMarkdown(markdown);
                await Task.CompletedTask;
                MainThreadDispatcher.Post(() =>
                {
                    SetMemoryStatus(T("全局 AGENTS.md 原文已保存。", "Global AGENTS.md saved."));
                    if (_globalEditorPanel is not null) _globalEditorPanel.style.display = DisplayStyle.None;
                    if (_editGlobalMarkdownBtn is not null) _editGlobalMarkdownBtn.text = T("编辑全局原文", "Edit AGENTS.md");
                    _ = RefreshContextAsync();
                });
            }
            catch (Exception ex)
            {
                MainThreadDispatcher.Post(() => SetMemoryStatus(T($"保存原文失败：{ex.Message}", $"Saving AGENTS.md failed: {ex.Message}")));
            }
        });
    }

    private void SetMemoryStatus(string text)
    {
        if (_memoryStatusLabel is not null) _memoryStatusLabel.text = text;
    }

    private VisualElement BuildSettingsTab()
    {
        var panel = new VisualElement();
        panel.style.flexGrow = 1;
        panel.style.flexShrink = 1;
        panel.style.minHeight = 0;
        panel.style.overflow = Overflow.Hidden;
        panel.style.flexDirection = FlexDirection.Column;

        _baseUrlField = new TextField();
        _modelField = new TextField();
        _apiKeyField = new TextField { isPasswordField = true, maskChar = '*', maxLength = -1 };
        _timeoutField = new TextField();
        _recommendedCountField = new TextField();

        GuardTextFieldInput(_baseUrlField);
        GuardTextFieldInput(_modelField);
        GuardTextFieldInput(_apiKeyField);
        GuardTextFieldInput(_timeoutField);
        GuardTextFieldInput(_recommendedCountField);

        panel.Add(_baseUrlField);
        panel.Add(_modelField);
        var apiKeyRow = new VisualElement();
        apiKeyRow.style.flexDirection = FlexDirection.Row;
        _apiKeyField.style.flexGrow = 1;
        _apiKeyField.style.flexShrink = 1;
        _apiKeyField.style.minWidth = 0;
        apiKeyRow.Add(_apiKeyField);
        _pasteApiKeyBtn = CreateSmallButton(string.Empty, () =>
        {
            var pasted = GUIUtility.systemCopyBuffer;
            if (string.IsNullOrWhiteSpace(pasted)) return;
            var key = pasted.Trim();
            if (!AssistantConfig.IsValidBearerKey(key))
            {
                SetBanner(T("剪贴板中的 API Key 含有换行、空格或无效字符。", "The clipboard API key contains whitespace or invalid characters."));
                return;
            }
            _apiKeyField.value = key;
        }, new Color(0.16f, 0.20f, 0.28f, 1f));
        apiKeyRow.Add(_pasteApiKeyBtn);
        panel.Add(apiKeyRow);
        panel.Add(_timeoutField);
        panel.Add(_recommendedCountField);

        var (thinkingRow, thinkingLbl) = BuildThinkingModeSelector(
            _settingsThinkingButtons,
            _settingsThinkingMode,
            mode =>
            {
                _settingsThinkingMode = mode;
                UpdateThinkingButtonStyles(_settingsThinkingButtons, _settingsThinkingMode);
            });
        _settingsThinkingLabel = thinkingLbl;
        thinkingRow.style.marginTop = 8;
        panel.Add(thinkingRow);

        // Language selector row (Auto / 中文 / English)
        var langRow = new VisualElement();
        langRow.style.flexDirection = FlexDirection.Row;
        langRow.style.alignItems = Align.Center;
        langRow.style.marginTop = 8;

        _settingsLanguageLabel = new Label();
        _settingsLanguageLabel.style.color = new Color(0.84f, 0.89f, 0.96f, 1f);
        _settingsLanguageLabel.style.fontSize = 12;
        _settingsLanguageLabel.style.marginRight = 6;
        langRow.Add(_settingsLanguageLabel);

        _languageButtons.Clear();
        foreach (var (code, zh, en) in LanguageOptions)
        {
            var captured = code;
            var btn = CreateSmallButton(IsEn ? en : zh, () =>
            {
                _settingsLanguage = captured;
                UpdateLanguageButtonStyles();
            }, new Color(0.15f, 0.19f, 0.26f, 1f));
            btn.style.fontSize = 11;
            btn.style.minWidth = 54;
            _languageButtons[code] = btn;
            langRow.Add(btn);
        }

        panel.Add(langRow);

        _agentModeButton = CreateSmallButton(string.Empty, () =>
        {
            _settingsAgentMode = _settingsAgentMode == "legacy" ? "auto" : "legacy";
            UpdateAgentSettingsText();
        }, new Color(0.15f, 0.27f, 0.34f, 1f));
        _agentModeButton.style.alignSelf = Align.FlexStart;
        _agentModeButton.style.marginTop = 8;
        panel.Add(_agentModeButton);

        var proactiveRow = new VisualElement();
        proactiveRow.style.flexDirection = FlexDirection.Row;
        proactiveRow.style.alignItems = Align.Center;
        proactiveRow.style.flexWrap = Wrap.Wrap;
        proactiveRow.style.marginTop = 8;

        _proactiveModeButton = CreateSmallButton(string.Empty, () =>
        {
            _settingsProactiveMode = AssistantConfig.NormalizeProactiveAdviceMode(_settingsProactiveMode) switch
            {
                "off" => "all",
                "match" => "off",
                _ => "match"
            };
            UpdateProactiveSettingsText();
        }, new Color(0.15f, 0.27f, 0.34f, 1f));
        _proactiveModeButton.style.fontSize = 11;
        proactiveRow.Add(_proactiveModeButton);

        _proactiveToastButton = CreateSmallButton(string.Empty, () =>
        {
            _settingsProactiveToast = !_settingsProactiveToast;
            UpdateProactiveSettingsText();
        }, new Color(0.15f, 0.22f, 0.30f, 1f));
        _proactiveToastButton.style.fontSize = 11;
        proactiveRow.Add(_proactiveToastButton);

        _igeReadsButton = CreateSmallButton(string.Empty, () =>
        {
            _settingsEnableIgeReads = !_settingsEnableIgeReads;
            UpdateProactiveSettingsText();
        }, new Color(0.20f, 0.25f, 0.38f, 1f));
        _igeReadsButton.style.fontSize = 11;
        proactiveRow.Add(_igeReadsButton);
        panel.Add(proactiveRow);

        var (proactiveThinkingRow, proactiveThinkingLbl) = BuildThinkingModeSelector(
            _proactiveThinkingButtons,
            _settingsProactiveThinking,
            mode =>
            {
                _settingsProactiveThinking = mode;
                UpdateThinkingButtonStyles(_proactiveThinkingButtons, _settingsProactiveThinking);
            });
        _proactiveThinkingLabel = proactiveThinkingLbl;
        proactiveThinkingRow.style.marginTop = 6;
        panel.Add(proactiveThinkingRow);

        _skillsDirectoryLabel = new Label { tooltip = _session.Skills.DirectoryPath };
        _skillsDirectoryLabel.style.whiteSpace = WhiteSpace.Normal;
        _skillsDirectoryLabel.style.color = new Color(0.76f, 0.84f, 0.92f, 1f);
        _skillsDirectoryLabel.style.fontSize = 11;
        _skillsDirectoryLabel.style.marginTop = 5;
        panel.Add(_skillsDirectoryLabel);

        var btnRow = new VisualElement();
        btnRow.style.flexDirection = FlexDirection.Row;
        btnRow.style.marginTop = 10;
        _saveSettingsBtn = CreateSmallButton(string.Empty, SaveSettingsFromUi, new Color(0.13f, 0.45f, 0.30f, 1f));
        _testConnBtn = CreateSmallButton(string.Empty, () => _ = TestConnectionAsync(), new Color(0.18f, 0.32f, 0.52f, 1f));
        btnRow.Add(_saveSettingsBtn);
        btnRow.Add(_testConnBtn);
        _diagnosticsBtn = CreateSmallButton(string.Empty, OpenDiagnosticsDirectory, new Color(0.20f, 0.26f, 0.36f, 1f));
        btnRow.Add(_diagnosticsBtn);
        panel.Add(btnRow);

        // Version & Check / One-Click Update row
        var updateRow = new VisualElement();
        updateRow.style.flexDirection = FlexDirection.Row;
        updateRow.style.alignItems = Align.Center;
        updateRow.style.marginTop = 10;
        updateRow.style.paddingTop = 8;
        updateRow.style.borderTopWidth = 1;
        updateRow.style.borderTopColor = new Color(0.20f, 0.26f, 0.36f, 1f);

        _versionLabel = new Label();
        _versionLabel.style.color = new Color(0.76f, 0.84f, 0.92f, 1f);
        _versionLabel.style.fontSize = 11;
        _versionLabel.style.marginRight = 8;
        updateRow.Add(_versionLabel);

        _checkUpdateBtn = CreateSmallButton(string.Empty, () => _ = CheckUpdatesFromUiAsync(), new Color(0.20f, 0.26f, 0.36f, 1f));
        _applyUpdateBtn = CreateSmallButton(string.Empty, () => _ = ApplyUpdateFromUiAsync(), new Color(0.14f, 0.50f, 0.32f, 1f));
        _applyUpdateBtn.style.display = DisplayStyle.None;
        updateRow.Add(_checkUpdateBtn);
        updateRow.Add(_applyUpdateBtn);
        panel.Add(updateRow);

        _settingsStatusLabel = new Label();
        _settingsStatusLabel.style.color = new Color(0.76f, 0.84f, 0.92f, 1f);
        _settingsStatusLabel.style.fontSize = 11;
        _settingsStatusLabel.style.whiteSpace = WhiteSpace.Normal;
        _settingsStatusLabel.style.marginTop = 8;
        panel.Add(_settingsStatusLabel);

        PopulateSettingsFields();
        return panel;
    }

    private (VisualElement Row, Label Label) BuildThinkingModeSelector(
        Dictionary<string, Button> buttonMap,
        string initialMode,
        Action<string> onSelected)
    {
        buttonMap.Clear();
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;

        var label = new Label();
        label.style.color = new Color(0.84f, 0.89f, 0.96f, 1f);
        label.style.fontSize = 12;
        label.style.marginRight = 6;
        row.Add(label);

        foreach (var (mode, zh, en) in ThinkingModeOptions)
        {
            var capturedMode = mode;
            var btn = CreateSmallButton(IsEn ? en : zh, () => onSelected(capturedMode), new Color(0.15f, 0.19f, 0.26f, 1f));
            btn.style.fontSize = 11;
            btn.style.minWidth = 44;
            buttonMap[mode] = btn;
            row.Add(btn);
        }

        UpdateThinkingButtonStyles(buttonMap, initialMode);
        return (row, label);
    }

    private void ApplyLocalizedLabels()
    {
        UpdateEdgeHandlePlacement();

        if (_titleLabel is not null) _titleLabel.text = T("FM27 AI 助教", "FM27 AI Assistant");
        if (_wideToggleBtn is not null) _wideToggleBtn.text = _isWideDrawer ? T("标准", "Compact") : T("宽屏", "Wide");
        if (_refreshButton is not null) _refreshButton.text = T("刷新状态", "Refresh");
        if (_closeButton is not null) _closeButton.text = T("关闭", "Close");
        if (_newChatBtn is not null) _newChatBtn.text = T("新对话", "New Chat");

        UpdateTabLabels();

        if (_chatThinkingLabel is not null) _chatThinkingLabel.text = T("思考模式：", "Thinking:");
        if (_sendButton is not null) _sendButton.text = T("发送", "Send");

        if (_prefKeyField is not null) _prefKeyField.label = T("偏好项", "Key");
        if (_prefValField is not null) _prefValField.label = T("内容", "Value");
        if (_savePrefButton is not null) _savePrefButton.text = T("保存", "Save");
        if (_memorySaveScopeBtn is not null) _memorySaveScopeBtn.text = T("当前档", "This save");
        if (_memoryGlobalScopeBtn is not null) _memoryGlobalScopeBtn.text = T("全局 AGENTS.md", "Global AGENTS.md");
        if (_editGlobalMarkdownBtn is not null) _editGlobalMarkdownBtn.text = T("编辑全局原文", "Edit AGENTS.md");
        if (_saveGlobalMarkdownBtn is not null) _saveGlobalMarkdownBtn.text = T("保存原文", "Save raw");
        if (_cancelGlobalMarkdownBtn is not null) _cancelGlobalMarkdownBtn.text = T("取消", "Cancel");
        if (_memoryStatusLabel is not null && string.IsNullOrWhiteSpace(_memoryStatusLabel.text))
        {
            _memoryStatusLabel.text = T("当前档偏好优先于全局 AGENTS.md；所有记忆仅写入本机，不改动 .fm 存档。",
                "Save preferences override global AGENTS.md; memory is stored locally and never modifies .fm saves.");
        }
        UpdateMemoryScopeStyles();

        if (_baseUrlField is not null) _baseUrlField.label = T("API 地址 (OpenAI 兼容)", "API Base URL (OpenAI)");
        if (_modelField is not null) _modelField.label = T("模型 ID", "Model ID");
        if (_apiKeyField is not null) _apiKeyField.label = "API Key";
        if (_pasteApiKeyBtn is not null) _pasteApiKeyBtn.text = T("粘贴密钥", "Paste key");
        if (_timeoutField is not null) _timeoutField.label = T("模型等待超时（秒）", "Model wait timeout (s)");
        if (_recommendedCountField is not null) _recommendedCountField.label = T("推荐对话数量 (0-8)", "Suggested Prompts (0-8)");
        if (_settingsThinkingLabel is not null) _settingsThinkingLabel.text = T("默认思考模式：", "Default Thinking:");
        if (_settingsLanguageLabel is not null) _settingsLanguageLabel.text = T("界面语言：", "Language:");
        if (_saveSettingsBtn is not null) _saveSettingsBtn.text = T("保存配置", "Save Settings");
        if (_testConnBtn is not null) _testConnBtn.text = T("测试连接", "Test Connection");
        if (_diagnosticsBtn is not null)
        {
            _diagnosticsBtn.text = T("打开诊断日志", "Open diagnostic logs");
            _diagnosticsBtn.tooltip = AssistantDiagnostics.DirectoryPath;
        }
        if (_versionLabel is not null) _versionLabel.text = T($"当前版本：v{_session.CurrentVersion}", $"Version: v{_session.CurrentVersion}");
        if (_checkUpdateBtn is not null) _checkUpdateBtn.text = T("检查更新", "Check Updates");
        if (_applyUpdateBtn is not null)
        {
            _applyUpdateBtn.text = T("一键更新", "One-Click Update");
            _applyUpdateBtn.style.display = _updateAvailable ? DisplayStyle.Flex : DisplayStyle.None;
        }

        if (_settingsStatusLabel is not null && string.IsNullOrWhiteSpace(_settingsStatusLabel.text))
        {
            _settingsStatusLabel.text = T(
                "配置仅保存在本机 %LOCALAPPDATA%\\FM27AiAssistant\\config.json，不写入游戏存档。",
                "Settings are saved locally in %LOCALAPPDATA%\\FM27AiAssistant\\config.json and never modify save files.");
        }

        foreach (var (mode, zh, en) in ThinkingModeOptions)
        {
            if (_chatThinkingButtons.TryGetValue(mode, out var cb)) cb.text = IsEn ? en : zh;
            if (_settingsThinkingButtons.TryGetValue(mode, out var sb)) sb.text = IsEn ? en : zh;
            if (_proactiveThinkingButtons.TryGetValue(mode, out var pb)) pb.text = IsEn ? en : zh;
        }

        foreach (var (code, zh, en) in LanguageOptions)
        {
            if (_languageButtons.TryGetValue(code, out var lb)) lb.text = IsEn ? en : zh;
        }

        UpdateThinkingButtonStyles(_chatThinkingButtons, _chatThinkingMode);
        UpdateThinkingButtonStyles(_settingsThinkingButtons, _settingsThinkingMode);
        UpdateThinkingButtonStyles(_proactiveThinkingButtons, _settingsProactiveThinking);
        UpdateLanguageButtonStyles();
        UpdateAgentSettingsText();
        UpdateProactiveSettingsText();
        UpdateContextBadgeText();
        RenderRecommendations();
        RenderMemory();
        RenderSuggestions();
        UpdateProactiveBadges();

        if (_overlayRoot is not null)
        {
            ApplyFontRecursive(_overlayRoot);
        }
    }

    private void UpdateLanguageButtonStyles()
    {
        var activeBg = new Color(0.13f, 0.48f, 0.31f, 1f);
        var inactiveBg = new Color(0.15f, 0.19f, 0.26f, 1f);
        var activeBorder = new Color(0.32f, 0.84f, 0.58f, 1f);
        var inactiveBorder = new Color(0.24f, 0.30f, 0.40f, 1f);

        foreach (var (code, btn) in _languageButtons)
        {
            var isSelected = string.Equals(code, AssistantLanguage.Normalize(_settingsLanguage), StringComparison.OrdinalIgnoreCase);
            btn.style.backgroundColor = isSelected ? activeBg : inactiveBg;
            btn.style.borderTopWidth = 1;
            btn.style.borderBottomWidth = 1;
            btn.style.borderLeftWidth = 1;
            btn.style.borderRightWidth = 1;
            var border = isSelected ? activeBorder : inactiveBorder;
            btn.style.borderTopColor = border;
            btn.style.borderBottomColor = border;
            btn.style.borderLeftColor = border;
            btn.style.borderRightColor = border;
        }
    }

    private static void UpdateThinkingButtonStyles(Dictionary<string, Button> buttonMap, string activeMode)
    {
        var normalized = AssistantConfig.NormalizeThinkingMode(activeMode);
        var activeBg = new Color(0.13f, 0.48f, 0.31f, 1f);
        var inactiveBg = new Color(0.15f, 0.19f, 0.26f, 1f);
        var activeBorder = new Color(0.32f, 0.84f, 0.58f, 1f);
        var inactiveBorder = new Color(0.24f, 0.30f, 0.40f, 1f);

        foreach (var (mode, btn) in buttonMap)
        {
            var isSelected = string.Equals(mode, normalized, StringComparison.OrdinalIgnoreCase);
            btn.style.backgroundColor = isSelected ? activeBg : inactiveBg;
            btn.style.borderTopWidth = 1;
            btn.style.borderBottomWidth = 1;
            btn.style.borderLeftWidth = 1;
            btn.style.borderRightWidth = 1;
            var border = isSelected ? activeBorder : inactiveBorder;
            btn.style.borderTopColor = border;
            btn.style.borderBottomColor = border;
            btn.style.borderLeftColor = border;
            btn.style.borderRightColor = border;
        }
    }

    private void PopulateSettingsFields()
    {
        var cfg = _session.GetConfig(redacted: false);
        if (_baseUrlField is not null) _baseUrlField.value = cfg.BaseUrl;
        if (_modelField is not null) _modelField.value = cfg.Model;
        if (_apiKeyField is not null) _apiKeyField.value = cfg.ApiKey ?? string.Empty;
        if (_timeoutField is not null) _timeoutField.value = cfg.TimeoutSeconds.ToString();
        if (_recommendedCountField is not null) _recommendedCountField.value = cfg.RecommendedPromptCount.ToString();
        _settingsThinkingMode = cfg.EffectiveThinkingMode;
        _settingsLanguage = AssistantLanguage.Normalize(cfg.PreferredLanguage);
        _settingsAgentMode = cfg.AgentMode;
        _settingsProactiveMode = AssistantConfig.NormalizeProactiveAdviceMode(cfg.ProactiveAdviceMode);
        _settingsProactiveThinking = AssistantConfig.NormalizeThinkingMode(cfg.ProactiveThinkingMode);
        _settingsProactiveToast = cfg.ProactiveToastEnabled;
        _settingsEnableIgeReads = cfg.EnableIgeReads;
        UpdateThinkingButtonStyles(_settingsThinkingButtons, _settingsThinkingMode);
        UpdateThinkingButtonStyles(_proactiveThinkingButtons, _settingsProactiveThinking);
        UpdateLanguageButtonStyles();
        UpdateAgentSettingsText();
        UpdateProactiveSettingsText();
    }

    private void UpdateProactiveSettingsText()
    {
        if (_proactiveModeButton is not null)
            _proactiveModeButton.text = T("主动推送 · ", "Proactive · ") +
                AssistantConfig.FormatProactiveAdviceModeLabel(_settingsProactiveMode, IsEn);
        if (_proactiveToastButton is not null)
            _proactiveToastButton.text = _settingsProactiveToast
                ? T("浮条提醒：开", "Toast: On")
                : T("浮条提醒：关", "Toast: Off");
        if (_igeReadsButton is not null)
            _igeReadsButton.text = _settingsEnableIgeReads
                ? T("IGE 隐藏数据：开", "IGE data: On")
                : T("IGE 隐藏数据：关", "IGE data: Off");
        if (_proactiveThinkingLabel is not null)
            _proactiveThinkingLabel.text = T("主动思考模式：", "Proactive thinking:");
    }

    private void UpdateAgentSettingsText()
    {
        if (_agentModeButton is not null)
            _agentModeButton.text = _settingsAgentMode switch
            {
                "legacy" => T("模式 · 兼容", "Mode · Compatible"),
                "tools" => T("模式 · 强制 Agent", "Mode · Require Agent"),
                _ => T("模式 · 自动 (Agent)", "Mode · Auto (Agent)")
            };
        if (_skillsDirectoryLabel is not null)
            _skillsDirectoryLabel.text = T("本地技能目录", "Local skills directory") + "\n" + _session.Skills.DirectoryPath;
    }

    private AssistantConfig ReadSettingsFromUi()
    {
        var existing = _session.GetConfig(redacted: false);
        var updated = existing.Clone();
        updated.BaseUrl = _baseUrlField?.value?.Trim() ?? existing.BaseUrl;
        updated.Model = _modelField?.value?.Trim() ?? existing.Model;
        updated.ApiKey = _apiKeyField?.value?.Trim() ?? existing.ApiKey;

        if (int.TryParse(_timeoutField?.value, out var timeout))
        {
            updated.TimeoutSeconds = timeout;
        }

        if (int.TryParse(_recommendedCountField?.value?.Trim(), out var recCount))
        {
            updated.RecommendedPromptCount = recCount;
        }

        updated.ThinkingMode = AssistantConfig.NormalizeThinkingMode(_settingsThinkingMode);
        updated.EnableThinking = updated.ThinkingMode != "off";
        updated.PreferredLanguage = AssistantLanguage.Normalize(_settingsLanguage);
        updated.AgentMode = _settingsAgentMode;
        updated.ProactiveAdviceMode = AssistantConfig.NormalizeProactiveAdviceMode(_settingsProactiveMode);
        updated.ProactiveThinkingMode = AssistantConfig.NormalizeThinkingMode(_settingsProactiveThinking);
        updated.ProactiveToastEnabled = _settingsProactiveToast;
        updated.EnableIgeReads = _settingsEnableIgeReads;

        return updated;
    }

    private void SaveSettingsFromUi()
    {
        var updated = ReadSettingsFromUi();
        var errs = _session.UpdateConfig(updated);
        AssistantDiagnostics.Record("settings.save", $"success={errs.Count == 0}");
        if (errs.Count == 0)
        {
            GameStateReader.IgeReadsEnabled = updated.EnableIgeReads;
            GameStateReader.ClearOmniscientCache();
            _chatThinkingMode = updated.EffectiveThinkingMode;
            ApplyLocalizedLabels();
        }

        if (_settingsStatusLabel is not null)
        {
            var keyStatus = updated.HasApiKey
                ? T($"已设置（{updated.MaskedApiKey()}）", $"Set ({updated.MaskedApiKey()})")
                : T("未设置", "Not set");
            var thinkStr = AssistantConfig.FormatThinkingModeLabel(updated.EffectiveThinkingMode, IsEn);
            var langStr = AssistantLanguage.FormatLanguageLabel(updated.PreferredLanguage, IsEn);
            _settingsStatusLabel.text = errs.Count == 0
                ? T($"已保存配置（API Key：{keyStatus}，默认思考：{thinkStr}，推荐：{updated.RecommendedPromptCount} 条，语言：{langStr}）。",
                    $"Settings saved (API Key: {keyStatus}, Thinking: {thinkStr}, Prompts: {updated.RecommendedPromptCount}, Language: {langStr}).")
                : T("配置无效：", "Invalid settings: ") + string.Join(" ", errs);
        }
    }

    private void OpenDiagnosticsDirectory()
    {
        try
        {
            Directory.CreateDirectory(AssistantDiagnostics.DirectoryPath);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = AssistantDiagnostics.DirectoryPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AssistantDiagnostics.Failure("logs.open-failed", ex);
            SetBanner(AssistantDiagnostics.DirectoryPath);
        }
    }

    private async Task TestConnectionAsync()
    {
        SetBanner(T("正在测试模型接口连接...", "Testing model API connection..."));
        var candidate = ReadSettingsFromUi();
        var result = await Task.Run(() => _session.TestConnectionAsync(candidate));
        AssistantDiagnostics.Record("settings.test-connection", $"reachable={result.Reachable} elapsedMs={result.LatencyMs}");
        MainThreadDispatcher.Post(() =>
        {
            _lastLatencyMs = result.LatencyMs;
            if (_settingsStatusLabel is not null)
            {
                _settingsStatusLabel.text = result.Message;
            }

            SetBanner(result.Reachable
                ? T($"连接成功：{result.Message}", $"Connected: {result.Message}")
                : T($"连接失败：{result.Message}", $"Connection failed: {result.Message}"));
        });
    }

    private async Task CheckUpdatesFromUiAsync()
    {
        SetBanner(T("正在检查 GitHub 最新版本...", "Checking GitHub for updates..."));
        var res = await Task.Run(() => _session.CheckForUpdatesAsync(_lastSnapshot));
        MainThreadDispatcher.Post(() =>
        {
            _updateAvailable = res.Success && res.HasUpdate;
            if (_applyUpdateBtn is not null)
            {
                _applyUpdateBtn.style.display = _updateAvailable ? DisplayStyle.Flex : DisplayStyle.None;
                _applyUpdateBtn.text = _updateAvailable
                    ? T($"一键更新到 v{res.LatestVersion}", $"Update to v{res.LatestVersion}")
                    : T("一键更新", "One-Click Update");
            }

            if (_settingsStatusLabel is not null)
            {
                _settingsStatusLabel.text = res.Message;
            }

            SetBanner(res.Message);
        });
    }

    private async Task ApplyUpdateFromUiAsync()
    {
        SetBanner(T("正在下载并校验更新包...", "Downloading & verifying update package..."));
        var res = await Task.Run(() => _session.ApplyLatestUpdateAsync(_lastSnapshot));
        MainThreadDispatcher.Post(() =>
        {
            if (_settingsStatusLabel is not null)
            {
                _settingsStatusLabel.text = res.Message;
            }

            if (res.Success && res.DeferredHelperArmed && _applyUpdateBtn is not null)
            {
                _applyUpdateBtn.text = T("已就绪（退出游戏后自动生效）", "Ready (applies on FM27 exit)");
            }

            SetBanner(res.Message);
        });
    }

    private void HandleChatInputKey(TextField input, KeyDownEvent evt)
    {
        var submit = evt.keyCode is KeyCode.Return or KeyCode.KeypadEnter || evt.character is '\n' or '\r';
        var delete = evt.keyCode is KeyCode.Backspace or KeyCode.Delete;
        if (!submit && !delete) return;

        var element = input.textInput.textElement;
        if (!element.hasFocus) return;

        var editor = element.editingManipulator?.editingUtilities;
        if (HasChatComposition(element, editor))
        {
            // Windows handles these keys in the IME. Its composition and commit events still reach Unity.
            evt.StopImmediatePropagation();
            evt.PreventDefault();
            return;
        }

        if (delete && editor is not null)
        {
            // The native editor restores the preview caret before deleting and uses the layout to map
            // both selection endpoints to UTF-16 offsets. The displayed text can include IME preview text.
            editor.RestoreCursorState();
            element.uitkTextHandle.AddToPermanentCacheAndGenerateMesh();
            var length = editor.text.Length;
            if ((uint)editor.stringCursorIndex <= (uint)length &&
                (uint)editor.stringSelectIndex <= (uint)length)
            {
                return;
            }

            evt.StopImmediatePropagation();
            evt.PreventDefault();
            ReplaceChatDraft(input, editor.text);
            AssistantDiagnostics.Record("chat.input-selection-recovered");
            return;
        }

        if (submit)
        {
            evt.StopImmediatePropagation();
            evt.PreventDefault();
            SendCurrentChat("auto");
        }
    }

    private static bool HasChatComposition(TextElement element, TextEditingUtilities? editor) =>
        editor?.isCompositionActive == true ||
        (element.hasFocus && !string.IsNullOrEmpty(GUIUtility.compositionString));

    private static void ReplaceChatDraft(TextField input, string draft)
    {
        input.textInput.textElement.editingManipulator?.editingUtilities?.RestoreCursorState();
        input.value = draft;
        input.SelectRange(0, 0);
    }

    private void SendCurrentChat(string topicHint)
    {
        if (_chatInput is not { } input || _isBusy) return;

        var element = input.textInput.textElement;
        var editor = element.editingManipulator?.editingUtilities;
        if (HasChatComposition(element, editor)) return;

        var text = (editor?.text ?? input.value)?.Trim();
        if (string.IsNullOrWhiteSpace(text)) return;

        ReplaceChatDraft(input, string.Empty);
        TriggerChatPrompt(topicHint, text);
    }

    private void TriggerChatPrompt(string topicHint, string prompt)
    {
        if (_isBusy)
        {
            return;
        }

        _isBusy = true;
        AssistantDiagnostics.Record("chat.started");
        _hasUserSpoken = true;
        var selectedThinkingMode = _chatThinkingMode;
        AppendChatBubble(T("玩家", "You"), prompt, isUser: true);
        SetBanner(T(
            $"正在请求模型建议（思考：{AssistantConfig.FormatThinkingModeLabel(selectedThinkingMode, false)}，比赛与界面保持可操作）...",
            $"Requesting advice (Thinking: {AssistantConfig.FormatThinkingModeLabel(selectedThinkingMode, true)}; FM27 stays responsive)..."));

        // Insert a live streaming / thinking indicator card immediately so the user sees live progress & reasoning.
        var (liveCard, liveHeader, liveReasonLbl, liveBodyLbl, liveTools) = CreateLiveStreamingCard(selectedThinkingMode);
        InsertIntoChatStream(liveCard);
        ScrollChatToBottom();

        var startTick = Environment.TickCount64;
        var finished = false;
        var hasStreamedText = false;
        var thinkModeLabel = AssistantConfig.FormatThinkingModeLabel(selectedThinkingMode, IsEn);

        IVisualElementScheduledItem? timerItem = null;
        timerItem = _chatScroll?.schedule.Execute((Action)(() =>
        {
            if (finished)
            {
                timerItem?.Pause();
                return;
            }

            var sec = (Environment.TickCount64 - startTick) / 1000.0;
            liveHeader.text = hasStreamedText
                ? T($"⏳ AI 助教输出中（思考:{thinkModeLabel} · {sec:0.0}s）", $"⏳ AI Assistant streaming (Think:{thinkModeLabel} · {sec:0.0}s)")
                : T($"⏳ AI 助教思考中（思考:{thinkModeLabel} · {sec:0.0}s）...", $"⏳ AI Assistant thinking (Think:{thinkModeLabel} · {sec:0.0}s)...");
        })).Every(300);

        _ = Task.Run(async () =>
        {
            try
            {
                var response = await _session.AskAsync(
                    new AssistantTurnRequest
                    {
                        UserMessage = prompt,
                        TopicHint = topicHint,
                        ThinkingMode = selectedThinkingMode
                    },
                    onAgentProgress: update =>
                    {
                        MainThreadDispatcher.Post(() =>
                        {
                            if (finished) return;
                            var reasoningSoFar = update.ReasoningSoFar;
                            var contentSoFar = update.ContentSoFar;
                            RenderToolTrace(liveTools, update.CompletedTools, update.ActiveToolNames, includeArguments: false);
                            liveReasonLbl.style.display = string.IsNullOrEmpty(reasoningSoFar) ? DisplayStyle.None : DisplayStyle.Flex;
                            liveBodyLbl.style.display = string.IsNullOrEmpty(contentSoFar) ? DisplayStyle.None : DisplayStyle.Flex;
                            if (!string.IsNullOrEmpty(reasoningSoFar))
                            {
                                hasStreamedText = true;
                                liveReasonLbl.style.display = DisplayStyle.Flex;
                                liveReasonLbl.text = T($"💭 思考过程：\n{reasoningSoFar}", $"💭 Reasoning:\n{reasoningSoFar}");
                            }

                            if (!string.IsNullOrEmpty(contentSoFar))
                            {
                                hasStreamedText = true;
                                liveBodyLbl.style.display = DisplayStyle.Flex;
                                var cleanPreview = Regex.Replace(contentSoFar, @"```fm27-proposals[\s\S]*$", T("\n[正在整理可确认提案...]", "\n[Preparing action proposal...]"), RegexOptions.IgnoreCase);
                                liveBodyLbl.text = cleanPreview;
                            }

                        });
                    });

                AssistantDiagnostics.Record("chat.completed",
                    $"success={response.Success} elapsedMs={response.LatencyMs} tools={response.ToolTrace.Count} proposals={response.Proposals.Count}");
                MainThreadDispatcher.Post(() =>
                {
                    finished = true;
                    timerItem?.Pause();
                    liveCard.RemoveFromHierarchy();
                    _isBusy = false;
                    var header = GameStateReader.CaptureLightHeaderOnMainThread();
                    SetChatBranch(header);
                    if (response.SaveBranchKey != header.Save.SaveBranchKey)
                    {
                        _ = RefreshContextAsync();
                        return;
                    }
                    _lastLatencyMs = response.LatencyMs;
                    if (response.ContextMetrics is not null) _lastContextMetrics = response.ContextMetrics;
                    AppendAssistantReply(response);
                    UpdateContextStatsText();

                    if (response.OutputTruncated)
                    {
                        SetBanner(T("模型达到输出上限，答复可能不完整。", "The model reached its output limit. The reply may be incomplete."));
                    }
                    else if (response.Proposals.Count > 0)
                    {
                        SetBanner(T(
                            $"已生成 {response.Proposals.Count} 条可执行提案，可直接在本条回复下方点「确认并应用」。",
                            $"Generated {response.Proposals.Count} proposal(s). Click Confirm & Apply directly below the reply."));
                    }
                    else
                    {
                        SetBanner(response.Success
                            ? T($"答复完成（耗时 {response.LatencyMs} ms）", $"Reply ready ({response.LatencyMs} ms)")
                            : (response.ErrorMessage ?? T("模型暂不可用", "Model unavailable")));
                    }

                    _ = RefreshContextAsync();
                });
            }
            catch (Exception ex)
            {
                AssistantDiagnostics.Failure("chat.failed", ex);
                MainThreadDispatcher.Post(() =>
                {
                    finished = true;
                    timerItem?.Pause();
                    liveCard.RemoveFromHierarchy();
                    _isBusy = false;
                    SetBanner(T($"问答异常：{ex.Message}", $"Chat error: {ex.Message}"));
                });
            }
        });
    }

    private async Task RefreshContextAsync()
    {
        try
        {
            var (snap, mem) = await _session.RefreshContextAsync();
            MainThreadDispatcher.Post(() =>
            {
                var prevEn = _lastSnapshot is not null && _session.ResolveIsEnglish(_lastSnapshot);
                if (snap.Save.SaveBranchKey != GameStateReader.CaptureLightHeaderOnMainThread().Save.SaveBranchKey) return;
                SetChatBranch(snap);
                _lastMemory = mem;
                _memoryRefreshRequested = false;
                var nowEn = _session.ResolveIsEnglish(_lastSnapshot);

                if (prevEn != nowEn)
                {
                    ApplyLocalizedLabels();
                }
                else
                {
                    UpdateContextBadgeText();
                    RenderRecommendations();
                    RenderMemory();
                }
            });
        }
        catch (Exception ex)
        {
            MainThreadDispatcher.Post(() => SetBanner(T($"刷新上下文失败：{ex.Message}", $"Context refresh failed: {ex.Message}")));
        }
    }

    private void SetChatBranch(GameSnapshot snapshot)
    {
        var previousBranch = _lastSnapshot?.Save.SaveBranchKey;
        _lastSnapshot = snapshot;
        SetProactiveBranch(snapshot.Save.SaveBranchKey);
        if (previousBranch is null || previousBranch == snapshot.Save.SaveBranchKey) return;

        _lastMemory = null;
        _memoryRefreshRequested = false;
        _lastContextMetrics = null;
        _lastLatencyMs = 0;
        _hasUserSpoken = false;
        _followChatTail = true;
        _chatMessages?.Clear();
        _memoryScroll?.Clear();
        SetBanner(string.Empty);
    }

    private void UpdateContextBadgeText()
    {
        if (_contextBadge is null)
        {
            return;
        }

        if (_lastSnapshot is null)
        {
            _contextBadge.text = T("正在读取 FM27 存档与比赛状态...", "Reading FM27 save and match context...");
            return;
        }

        var snap = _lastSnapshot;
        var matchStr = snap.Match.IsDuringMatch
            ? T($"比赛中 {snap.Match.HomeTeam} {snap.Match.HomeScore}-{snap.Match.AwayScore} {snap.Match.AwayTeam} ({snap.Match.Minute}')",
                $"Live {snap.Match.HomeTeam} {snap.Match.HomeScore}-{snap.Match.AwayScore} {snap.Match.AwayTeam} ({snap.Match.Minute}')")
            : T($"状态:{snap.ContinueFlowState}", $"State:{snap.ContinueFlowState}");
        var latStr = _lastLatencyMs > 0 ? $" | {_lastLatencyMs}ms" : string.Empty;
        var clubLabel = snap.Save.IsLoaded ? snap.Save.ClubName : T("未加载存档", "No save loaded");
        _contextBadge.text = $"{clubLabel} | {snap.CurrentDate} | {matchStr}{latStr}";

        if (_lastMemory is not null)
        {
            _lastContextMetrics = _session.EstimateCurrentContextMetrics(snap, _lastMemory, IsEn);
        }

        UpdateContextStatsText();
    }

    private void UpdateContextStatsText()
    {
        if (_contextStatsLabel is null)
        {
            return;
        }

        if (_lastContextMetrics is null)
        {
            _contextStatsLabel.text = T("上下文：待采样", "Context: awaiting snapshot");
            return;
        }

        var m = _lastContextMetrics;
        var tokStr = m.EstimatedTokens >= 1000
            ? $"{m.EstimatedTokens / 1000.0:0.0}k"
            : m.EstimatedTokens.ToString();
        var turns = m.ActiveHistoryMessageCount / 2;
        var scopeLabel = PromptBuilder.FormatFocusScopeLabel(m.FocusScope, IsEn);
        var summaryPart = m.HasRollingSummary
            ? T($" · 摘要:已压缩({m.RollingSummaryTurnCount}轮)", $" · Summary:{m.RollingSummaryTurnCount}t")
            : string.Empty;
        var largeTip = m.IsContextLarge
            ? T(" · 上下文较长，建议点「新对话」", " · Long context, consider New Chat")
            : string.Empty;

        _contextStatsLabel.text = T(
            $"上下文: ~{tokStr} tokens · 聚焦:{scopeLabel} · 历史:{turns} 轮{summaryPart}{largeTip}",
            $"Context: ~{tokStr} tokens · Scope:{scopeLabel} · History:{turns} turns{summaryPart}{largeTip}");
        _contextStatsLabel.style.color = m.IsContextLarge
            ? new Color(0.96f, 0.78f, 0.36f, 1f)
            : new Color(0.64f, 0.78f, 0.86f, 1f);
    }

    private void RenderRecommendations()
    {
        if (_recommendationsBlock is null || _recommendationsHeader is null || _recommendationsList is null)
            return;

        var snapshot = _lastSnapshot ?? new GameSnapshot();
        var recSet = _session.GetRecommendationsFromCached(snapshot, _lastMemory);
        _recommendationsList.Clear();
        _recommendationsBlock.style.display = recSet.Prompts.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        if (recSet.Prompts.Count == 0) return;

        _recommendationsHeader.text = _hasUserSpoken
            ? T($"继续聊聊 · {recSet.StageLabel}（点击直接发送）", $"Suggested Next · {recSet.StageLabel} (click to ask)")
            : T($"推荐对话 · {recSet.StageLabel}（点击直接开始）", $"Suggested Prompts · {recSet.StageLabel} (click to start)");

        foreach (var rec in recSet.Prompts)
        {
            var captured = rec;
            var btn = CreateSmallButton(
                $"{(IsEn ? ">" : "▸")} {captured.Title}",
                () => TriggerChatPrompt(captured.TopicHint, captured.Prompt),
                new Color(0.13f, 0.22f, 0.30f, 0.96f));
            btn.style.fontSize = 12;
            btn.style.marginRight = 0;
            btn.style.marginBottom = 5;
            btn.style.paddingTop = 6;
            btn.style.paddingBottom = 6;
            btn.style.paddingLeft = 10;
            btn.style.paddingRight = 10;
            btn.style.unityTextAlign = TextAnchor.MiddleLeft;
            btn.style.whiteSpace = WhiteSpace.Normal;
            btn.style.borderTopWidth = 1;
            btn.style.borderBottomWidth = 1;
            btn.style.borderLeftWidth = 1;
            btn.style.borderRightWidth = 1;
            var bColor = new Color(0.24f, 0.42f, 0.54f, 0.9f);
            btn.style.borderTopColor = bColor;
            btn.style.borderBottomColor = bColor;
            btn.style.borderLeftColor = bColor;
            btn.style.borderRightColor = bColor;
            _recommendationsList.Add(btn);
        }

        ApplyFontRecursive(_recommendationsBlock);
    }

    private void RenderMemory()
    {
        if (_memoryScroll is null)
        {
            return;
        }

        _memoryScroll.Clear();

        // Card 1 is always rendered, even on the main menu or while save memory is still loading.
        var global = _session.GlobalPreferences;
        var globalCard = AddMemoryCard(T("全局执教偏好 · AGENTS.md", "Global Coaching Preferences · AGENTS.md"), null);
        AddMemoryLineTo(globalCard, T($"路径：{global.FilePath}", $"Path: {global.FilePath}"), subtle: true);
        var globalRules = global.ParseStructuredRules();
        if (globalRules.Count == 0)
        {
            AddMemoryLineTo(globalCard, T("暂无结构化规则；可在上方「全局 AGENTS.md」作用域新增，或编辑原文。", "No structured rules yet. Add one with the Global AGENTS.md scope or edit the raw file."), subtle: true);
        }
        else
        {
            foreach (var rule in globalRules)
            {
                AddRuleRow(globalCard, rule.Key, rule.Value, "global");
            }
        }

        var globalExcerpt = global.BuildPromptExcerpt(600);
        if (!string.IsNullOrWhiteSpace(globalExcerpt))
        {
            AddMemoryLineTo(globalCard, T("原文预览（≤600 字）", "Raw preview (≤600 chars)"), bold: true);
            AddMemoryLineTo(globalCard, globalExcerpt, subtle: true);
        }

        if (_lastMemory is null)
        {
            var pendingCard = AddMemoryCard(T("当前存档记忆", "Current Save Memory"), null);
            AddMemoryLineTo(pendingCard, T("正在读取当前存档记忆…（切换存档时会自动刷新，不会显示其他分支的数据）", "Reading current save memory… (switches refresh automatically; other branches never leak here)"), subtle: true);
            if (!_memoryRefreshRequested)
            {
                _memoryRefreshRequested = true;
                _ = RefreshContextAsync();
            }
            ApplyFontRecursive(_memoryScroll);
            return;
        }

        _memoryRefreshRequested = false;
        var saveCard = AddMemoryCard(T("当前存档与本档偏好", "Current Save & Preferences"), _lastMemory.Preferences.Count);
        AddMemoryLineTo(saveCard, T($"分支 Key：{_lastMemory.SaveBranchKey}", $"Branch key: {_lastMemory.SaveBranchKey}"), subtle: true);
        AddMemoryLineTo(saveCard, T($"俱乐部：{_lastMemory.Identity.ClubName} · 文件：{_lastMemory.Identity.SaveFileName}", $"Club: {_lastMemory.Identity.ClubName} · File: {_lastMemory.Identity.SaveFileName}"), subtle: true);
        AddMemoryLineTo(saveCard, T("本档偏好与全局冲突时优先。", "This save overrides global rules on conflicts."), subtle: true);
        if (_lastMemory.Preferences.Count == 0)
        {
            AddMemoryLineTo(saveCard, T("暂无本档偏好。", "No save-scoped preferences."), subtle: true);
        }
        else
        {
            foreach (var p in _lastMemory.Preferences)
            {
                AddRuleRow(saveCard, p.Key, p.Value, "save");
            }
        }

        if (!string.IsNullOrWhiteSpace(_lastMemory.SaveNotesMarkdown))
        {
            AddMemoryLineTo(saveCard, T($"本档自由备注", "Save notes"), bold: true);
            AddMemoryLineTo(saveCard, _lastMemory.SaveNotesMarkdown.Trim(), subtle: true);
        }

        var appliedCard = AddMemoryCard(T("已应用操作与回读", "Applied Actions & Readbacks"), _lastMemory.AppliedActions.Count);
        if (_lastMemory.AppliedActions.Count == 0)
        {
            AddMemoryLineTo(appliedCard, T("暂无已应用操作。", "No applied actions yet."), subtle: true);
        }
        else
        {
            foreach (var a in _lastMemory.AppliedActions.TakeLast(10).Reverse())
            {
                var minText = a.MatchMinute.HasValue ? $" {a.MatchMinute}'" : string.Empty;
                AddMemoryLineTo(appliedCard, $"[{a.GameDate}{minText}] {a.Title} → {a.Status} ({a.ReadbackSummary})",
                    color: StatusColor(a.Status));
            }
        }

        var watchCard = AddMemoryCard(T("青训 / 外租 / 续约跟踪", "Youth / Loan / Contract Watchlist"), _lastMemory.DevelopmentWatchlist.Count);
        if (_lastMemory.DevelopmentWatchlist.Count == 0)
        {
            AddMemoryLineTo(watchCard, T("暂无跟踪事项。", "No watch items yet."), subtle: true);
        }
        else
        {
            foreach (var w in _lastMemory.DevelopmentWatchlist.TakeLast(12))
            {
                AddMemoryLineTo(watchCard, $"[{w.Category}] {w.PlayerName}: {w.StatusSummary} | {w.RecommendedAction}", subtle: false);
            }
        }

        var proposalCard = AddMemoryCard(T("提案记录与摘要", "Proposals & Summary"), _lastMemory.PendingProposals.Count);
        if (_lastMemory.PendingProposals.Count == 0)
        {
            AddMemoryLineTo(proposalCard, T("暂无待确认提案。", "No pending proposals."), subtle: true);
        }
        else
        {
            foreach (var proposal in _lastMemory.PendingProposals.TakeLast(10).Reverse())
            {
                AddMemoryLineTo(proposalCard, $"{proposal.Title} · {proposal.Status}", color: StatusColor(proposal.Status));
            }
        }

        if (!string.IsNullOrWhiteSpace(_lastMemory.RollingSummary))
        {
            AddMemoryLineTo(proposalCard, T($"当前对话压缩摘要（已压缩 {_lastMemory.RollingSummaryTurnCount} 轮）", $"Active rolling summary ({_lastMemory.RollingSummaryTurnCount} condensed turns)"), bold: true);
            AddMemoryLineTo(proposalCard, _lastMemory.RollingSummary.Trim(), subtle: true);
        }

        ApplyFontRecursive(_memoryScroll);
    }

    private VisualElement AddMemoryCard(string title, int? count)
    {
        var card = new VisualElement();
        card.style.backgroundColor = new Color(0.08f, 0.11f, 0.16f, 0.95f);
        card.style.paddingLeft = 10;
        card.style.paddingRight = 10;
        card.style.paddingTop = 8;
        card.style.paddingBottom = 8;
        card.style.marginBottom = 8;
        card.style.borderTopLeftRadius = 7;
        card.style.borderTopRightRadius = 7;
        card.style.borderBottomLeftRadius = 7;
        card.style.borderBottomRightRadius = 7;
        card.style.borderTopWidth = 1;
        card.style.borderRightWidth = 1;
        card.style.borderBottomWidth = 1;
        card.style.borderLeftWidth = 3;
        var border = new Color(0.20f, 0.30f, 0.40f, 0.85f);
        card.style.borderTopColor = border;
        card.style.borderRightColor = border;
        card.style.borderBottomColor = border;
        card.style.borderLeftColor = new Color(0.24f, 0.72f, 0.58f, 0.95f);

        var header = new Label(count.HasValue ? $"{title} · {count}" : title);
        header.style.color = new Color(0.86f, 0.95f, 0.98f, 1f);
        header.style.fontSize = 12;
        header.style.unityFontStyleAndWeight = FontStyle.Bold;
        header.style.whiteSpace = WhiteSpace.Normal;
        header.style.marginBottom = 4;
        card.Add(header);
        _memoryScroll!.Add(card);
        return card;
    }

    private void AddMemoryLineTo(VisualElement card, string text, bool bold = false, bool subtle = false, Color? color = null)
    {
        var lbl = new Label(text);
        lbl.style.color = color ?? (bold ? new Color(0.86f, 0.94f, 0.98f, 1f) : subtle ? new Color(0.66f, 0.74f, 0.82f, 1f) : new Color(0.78f, 0.85f, 0.92f, 1f));
        lbl.style.fontSize = 11;
        lbl.style.whiteSpace = WhiteSpace.Normal;
        lbl.style.marginBottom = 3;
        if (bold) lbl.style.unityFontStyleAndWeight = FontStyle.Bold;
        if (_fontApplied && _resolvedFontDef is not null) lbl.style.unityFontDefinition = _resolvedFontDef;
        card.Add(lbl);
    }

    private void AddRuleRow(VisualElement card, string key, string value, string scope)
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.marginBottom = 3;

        var lbl = new Label($"• {key} = {value}");
        lbl.style.color = new Color(0.78f, 0.88f, 0.94f, 1f);
        lbl.style.fontSize = 11;
        lbl.style.whiteSpace = WhiteSpace.Normal;
        lbl.style.flexGrow = 1;
        lbl.style.flexShrink = 1;
        lbl.style.minWidth = 0;
        row.Add(lbl);

        var edit = CreateSmallButton(T("编辑", "Edit"), () =>
        {
            if (_prefKeyField is not null) _prefKeyField.value = key;
            if (_prefValField is not null) _prefValField.value = value;
            SetMemoryScope(scope);
            SetMemoryStatus(scope == "global"
                ? T($"已载入全局规则「{key}」，修改后保存即覆盖。", $"Loaded global rule '{key}'; saving replaces it.")
                : T($"已载入本档偏好「{key}」，修改后保存即覆盖。", $"Loaded save preference '{key}'; saving replaces it."));
        }, new Color(0.16f, 0.24f, 0.34f, 1f));
        edit.style.fontSize = 10;
        edit.style.minWidth = 42;
        edit.style.marginRight = 4;
        row.Add(edit);

        var remove = CreateSmallButton("×", () => RemovePreferenceFromUi(scope, key), new Color(0.32f, 0.16f, 0.18f, 1f));
        remove.style.fontSize = 11;
        remove.style.minWidth = 24;
        remove.style.marginRight = 0;
        row.Add(remove);
        card.Add(row);
    }

    private void RemovePreferenceFromUi(string scope, string key)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var removed = await _session.RemovePreferenceAsync(key, scope);
                MainThreadDispatcher.Post(() =>
                {
                    SetMemoryStatus(removed
                        ? T($"已删除{(scope == "global" ? "全局" : "本档")}偏好：{key}", $"Removed {(scope == "global" ? "global" : "save")} preference: {key}")
                        : T($"未找到偏好：{key}", $"Preference not found: {key}"));
                    _ = RefreshContextAsync();
                });
            }
            catch (Exception ex)
            {
                MainThreadDispatcher.Post(() => SetMemoryStatus(T($"删除失败：{ex.Message}", $"Remove failed: {ex.Message}")));
            }
        });
    }

    private Color StatusColor(VerificationStatus status) => status switch
    {
        VerificationStatus.Applied => new Color(0.42f, 0.92f, 0.62f, 1f),
        VerificationStatus.PendingInGame => new Color(0.98f, 0.78f, 0.35f, 1f),
        VerificationStatus.Unverified => new Color(0.95f, 0.86f, 0.38f, 1f),
        VerificationStatus.Failed => new Color(1f, 0.48f, 0.42f, 1f),
        VerificationStatus.Stale => new Color(0.62f, 0.68f, 0.76f, 1f),
        _ => new Color(0.78f, 0.85f, 0.92f, 1f)
    };

    public void NotifyProactiveCards(IReadOnlyList<ProactiveSuggestionCard> cards)
    {
        if (cards.Count == 0) return;
        MainThreadDispatcher.Post(() =>
        {
            var current = GameStateReader.CaptureLightHeaderOnMainThread();
            SetProactiveBranch(current.Save.SaveBranchKey);
            var mode = AssistantConfig.NormalizeProactiveAdviceMode(_session.GetConfig(redacted: true).ProactiveAdviceMode);
            if (mode == "off" || (mode == "match" && !current.Match.IsDuringMatch)) return;
            foreach (var card in cards)
            {
                if (card.SaveBranchKey != _proactiveBranch || _proactiveCards.Any(c => c.SuggestionId == card.SuggestionId))
                    continue;
                _proactiveCards.Add(card);
                AssistantDiagnostics.Record("suggestion.received", $"kind={card.Signal.Kind}");
                if (_proactiveCards.Count > 12)
                {
                    var oldest = _proactiveCards[0].SuggestionId;
                    _proactiveCards.RemoveAt(0);
                    _readProactiveIds.Remove(oldest);
                    _proactiveOutcomes.Remove(oldest);
                }
                if (_isOpen && _activeTab == "suggestions")
                {
                    _readProactiveIds.Add(card.SuggestionId);
                }
                else if (!_isOpen || _activeTab != "suggestions")
                {
                    _unreadProactiveCount++;
                }

                if (!_isOpen)
                {
                    ShowProactiveToast(card);
                }
            }

            RenderSuggestions();
            UpdateProactiveBadges();
        });
    }

    public object GetUiDocumentDiagnostics() => Resources.FindObjectsOfTypeAll<UIDocument>()
        .Where(doc => doc is not null)
        .Select(doc =>
        {
            var root = doc.rootVisualElement;
            var rect = root?.worldBound ?? Rect.zero;
            return new
            {
                name = doc.name,
                sortingOrder = doc.sortingOrder,
                active = doc.gameObject.activeInHierarchy,
                attached = ReferenceEquals(doc, _attachedDoc),
                width = rect.width,
                height = rect.height,
                x = rect.x,
                y = rect.y,
                hasVisibleText = root is not null && HasVisibleTextElement(root),
                childCount = root?.childCount ?? 0,
                panelScale = doc.panelSettings?.scale ?? -1f,
                referenceWidth = doc.panelSettings?.referenceResolution.x ?? 0,
                referenceHeight = doc.panelSettings?.referenceResolution.y ?? 0,
                screenMatchMode = doc.panelSettings?.screenMatchMode.ToString() ?? string.Empty,
                match = doc.panelSettings?.match ?? -1f
            };
        })
        .OrderByDescending(doc => doc.sortingOrder)
        .ToList();

    public object GetProactiveStatus() => new
    {
        unread = UnreadProactiveCount(),
        total = _proactiveCards.Count(card => !card.IsDismissed),
        activeTab = _activeTab,
        chatBannerVisible = false,
        toastVisible = _proactiveToast is not null,
        renderedCards = _suggestionsList?.childCount ?? 0,
        cards = _proactiveCards.Select(c => new
        {
            c.SuggestionId,
            c.SaveBranchKey,
            kind = c.Signal.Kind.ToString(),
            c.Signal.Headline,
            c.Signal.Priority,
            c.Summary,
            hasProposal = c.Proposal is not null,
            proposalId = c.Proposal?.ProposalId,
            c.GeneratedByRuleFallback,
            c.IsDismissed,
            isRead = _readProactiveIds.Contains(c.SuggestionId)
        }).ToList()
    };

    public void DismissProactiveCard(string suggestionId)
    {
        var card = _proactiveCards.FirstOrDefault(c => c.SuggestionId == suggestionId && !c.IsDismissed);
        if (card is null) return;
        card.IsDismissed = true;
        _readProactiveIds.Remove(suggestionId);
        _unreadProactiveCount = Math.Max(0, _unreadProactiveCount - 1);
        if (_proactiveToastSuggestionId == suggestionId) HideProactiveToast();
        if (!_proactiveOutcomes.ContainsKey(suggestionId) && card.Proposal is { } proposal)
            _ = CancelDismissedSuggestionAsync(proposal.ProposalId);
        RenderSuggestions();
        UpdateProactiveBadges();
    }

    private async Task CancelDismissedSuggestionAsync(string proposalId)
    {
        try { await _session.CancelProposalAsync(proposalId); }
        catch (Exception ex) { Plugin.Log?.LogWarning($"Dismissed suggestion cleanup failed: {ex.GetType().Name}."); }
    }

    private void OpenProactiveChat(ProactiveSuggestionCard card)
    {
        SetDrawerOpen(true);
        SwitchTab("chat");
        if (_chatInput is not { } input) return;
        if (string.IsNullOrWhiteSpace(input.value))
        {
            ReplaceChatDraft(input, T(
                $"请展开这条建议「{card.Signal.Headline}」：{card.Summary} 说明依据和下一步，如有可执行改动，请先给我看提案。",
                $"Expand on this suggestion, “{card.Signal.Headline}”: {card.Summary} Explain the evidence and next step. Preview any available game action before applying it."));
        }
        input.Focus();
    }

    private string? _proactiveToastSuggestionId;

    private Label BuildProactiveOutcome(ActionExecutionResult result)
    {
        var detail = string.Join("\n", result.StepOutcomes.Select(step =>
            string.Join(" · ", new[] { step.Message, step.ReadbackAfter }.Where(value => !string.IsNullOrWhiteSpace(value)))));
        var label = new Label($"[{result.OverallStatus}] {result.Summary}" + (detail.Length == 0 ? "" : "\n" + detail));
        label.style.color = StatusColor(result.OverallStatus);
        label.style.whiteSpace = WhiteSpace.Normal;
        return label;
    }

    private void PositionProactiveToast(VisualElement toast)
    {
        if (_overlayRoot is null) return;

        var viewport = _overlayRoot.layout;
        toast.style.right = EdgeHandleWidth + 12f;
        toast.style.top = Mathf.Clamp(CurrentHandleTop(viewport.height), TopSafeInsetPx, Mathf.Max(TopSafeInsetPx, viewport.height - 220f));
        toast.style.width = Mathf.Clamp(viewport.width - 48f, 1f, 340f);
    }

    private void ShowProactiveToast(ProactiveSuggestionCard card)
    {
        if (!_session.GetConfig(redacted: true).ProactiveToastEnabled) return;
        EnsureAttached();
        if (_overlayRoot is null) return;
        HideProactiveToast();

        var toast = new VisualElement();
        toast.style.position = Position.Absolute;
        PositionProactiveToast(toast);
        toast.style.backgroundColor = new Color(0.08f, 0.12f, 0.17f, 0.94f);
        toast.style.paddingLeft = 10;
        toast.style.paddingRight = 10;
        toast.style.paddingTop = 8;
        toast.style.paddingBottom = 8;
        toast.style.borderTopLeftRadius = 7;
        toast.style.borderTopRightRadius = 7;
        toast.style.borderBottomLeftRadius = 7;
        toast.style.borderBottomRightRadius = 7;
        toast.style.borderTopWidth = 1;
        toast.style.borderBottomWidth = 1;
        toast.style.borderLeftWidth = 3;
        toast.style.borderRightWidth = 1;
        var border = new Color(0.32f, 0.42f, 0.50f, 0.9f);
        toast.style.borderTopColor = border;
        toast.style.borderRightColor = border;
        toast.style.borderBottomColor = border;
        toast.style.borderLeftColor = new Color(0.98f, 0.74f, 0.30f, 1f);

        var title = new Label(card.Signal.Headline);
        title.style.color = new Color(0.98f, 0.86f, 0.45f, 1f);
        title.style.fontSize = 11;
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        title.style.whiteSpace = WhiteSpace.Normal;
        title.style.marginBottom = 4;
        toast.Add(title);

        _proactiveToastBody = new Label(card.Summary);
        _proactiveToastBody.style.color = new Color(0.88f, 0.92f, 0.96f, 1f);
        _proactiveToastBody.style.fontSize = 11;
        _proactiveToastBody.style.whiteSpace = WhiteSpace.Normal;
        _proactiveToastBody.style.marginBottom = 5;
        toast.Add(_proactiveToastBody);

        if (card.Proposal?.Steps.FirstOrDefault()?.Diff is { } diff)
        {
            var changes = new Label($"{diff.Before} → {diff.After}");
            changes.style.color = new Color(0.68f, 0.91f, 0.77f, 1f);
            changes.style.fontSize = 11;
            changes.style.whiteSpace = WhiteSpace.Normal;
            toast.Add(changes);
        }

        _proactiveToastResult = new Label(string.Empty);
        _proactiveToastResult.style.color = new Color(0.76f, 0.88f, 0.82f, 1f);
        _proactiveToastResult.style.fontSize = 10;
        _proactiveToastResult.style.whiteSpace = WhiteSpace.Normal;
        _proactiveToastResult.style.display = DisplayStyle.None;
        toast.Add(_proactiveToastResult);

        var actions = new VisualElement();
        actions.style.flexDirection = FlexDirection.Row;
        actions.style.flexWrap = Wrap.Wrap;
        actions.style.marginTop = 5;

        bool applying = false;
        bool hovered = false;
        void ScheduleExpiry()
        {
            _proactiveToastTimer?.Pause();
            if (!hovered && !applying && _proactiveToast == toast)
            {
                _proactiveToastTimer = toast.schedule.Execute((Action)HideProactiveToast);
                _proactiveToastTimer.ExecuteLater(12000);
            }
        }
        toast.RegisterCallback<PointerEnterEvent>((Action<PointerEnterEvent>)(_ =>
        {
            hovered = true;
            _proactiveToastTimer?.Pause();
        }));
        toast.RegisterCallback<PointerLeaveEvent>((Action<PointerLeaveEvent>)(_ =>
        {
            hovered = false;
            ScheduleExpiry();
        }));

        var outcomeLabel = _proactiveToastResult;
        Button? confirm = null;
        confirm = CreateSmallButton(T("✓ 确认并应用", "✓ Confirm & Apply"), () =>
        {
            if (card.Proposal is null || applying) return;
            applying = true;
            confirm?.SetEnabled(false);
            _proactiveToastTimer?.Pause();
            outcomeLabel.text = T("正在核对实机状态…", "Verifying live state…");
            outcomeLabel.style.display = DisplayStyle.Flex;
            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await _session.ConfirmProposalAsync(card.Proposal.ProposalId);
                    MainThreadDispatcher.Post(() =>
                    {
                        applying = false;
                        if (_proactiveBranch != card.SaveBranchKey || card.IsDismissed) return;
                        _proactiveOutcomes[card.SuggestionId] = res;
                        RenderSuggestions();
                        if (_proactiveToast == toast)
                        {
                            var outcome = BuildProactiveOutcome(res);
                            outcomeLabel.text = outcome.text;
                            outcomeLabel.style.color = StatusColor(res.OverallStatus);
                            var canRecheck = res.OverallStatus is VerificationStatus.PendingInGame or VerificationStatus.Unverified;
                            if (confirm is not null)
                            {
                                if (canRecheck) confirm.text = T("回读核对", "Recheck");
                                confirm.SetEnabled(canRecheck);
                            }
                            ScheduleExpiry();
                        }
                        _ = RefreshContextAsync();
                    });
                }
                catch (Exception ex)
                {
                    MainThreadDispatcher.Post(() =>
                    {
                        applying = false;
                        if (_proactiveToast == toast)
                        {
                            outcomeLabel.text = ex.Message;
                            confirm?.SetEnabled(true);
                            ScheduleExpiry();
                        }
                    });
                }
            });
        }, new Color(0.12f, 0.50f, 0.30f, 1f));
        confirm.style.fontSize = 10;
        if (card.Proposal is not null) actions.Add(confirm);

        var open = CreateSmallButton(T("到对话继续", "Discuss in chat"), () => OpenProactiveChat(card),
            new Color(0.18f, 0.30f, 0.46f, 1f));
        open.style.fontSize = 10;
        actions.Add(open);

        var ignore = CreateSmallButton(T("忽略", "Ignore"), () =>
        {
            if (!applying) DismissProactiveCard(card.SuggestionId);
        }, new Color(0.28f, 0.20f, 0.22f, 1f));
        ignore.style.fontSize = 10;
        actions.Add(ignore);
        toast.Add(actions);

        _proactiveToast = toast;
        _proactiveToastSuggestionId = card.SuggestionId;
        _overlayRoot.Add(toast);
        ApplyFontRecursive(toast);
        ScheduleExpiry();
    }

    private void HideProactiveToast()
    {
        _proactiveToastTimer?.Pause();
        _proactiveToastTimer = null;
        _proactiveToast?.RemoveFromHierarchy();
        _proactiveToast = null;
        _proactiveToastSuggestionId = null;
    }

    private void StartNewChatFromUi()
    {
        if (_isBusy)
        {
            return;
        }

        ResetChatScrollVisuals();
        SetBanner(T(
            "已开启新对话：当前对话上下文已重置，本存档执教偏好、已确认方案与跟踪清单已保留。",
            "Started a new chat: active context cleared; save preferences, confirmed plans & watchlist preserved."));

        _ = Task.Run(async () =>
        {
            try
            {
                await _session.StartNewConversationAsync();
                await RefreshContextAsync();
            }
            catch (Exception ex)
            {
                MainThreadDispatcher.Post(() => SetBanner(T($"重置对话失败：{ex.Message}", $"Reset chat failed: {ex.Message}")));
            }
        });
    }

    private void ResetChatScrollVisuals()
    {
        if (_chatMessages is null) return;
        _followChatTail = true;
        _chatMessages.Clear();
        _hasUserSpoken = false;
        AppendChatBubble(
            T("系统", "System"),
            T("已开启新对话窗口（本存档的执教偏好、已确认方案与青训/合同跟踪均已保留）。你可以直接点击下方推荐对话或输入新问题。",
              "New conversation started (preferences, confirmed plans & watchlist are preserved). Click a suggested prompt or ask a new question."),
            isUser: false);
        RenderRecommendations();
    }

    private (VisualElement Card, Label Header, Label ReasonLabel, Label BodyLabel, VisualElement Tools)
        CreateLiveStreamingCard(string thinkingMode)
    {
        var card = new VisualElement();
        card.style.backgroundColor = new Color(0.08f, 0.12f, 0.17f, 0.94f);
        card.style.paddingLeft = 12;
        card.style.paddingRight = 12;
        card.style.paddingTop = 9;
        card.style.paddingBottom = 10;
        card.style.marginBottom = 10;
        card.style.borderTopLeftRadius = 8;
        card.style.borderTopRightRadius = 8;
        card.style.borderBottomLeftRadius = 8;
        card.style.borderBottomRightRadius = 8;
        card.style.borderLeftWidth = 3;
        card.style.borderLeftColor = new Color(0.95f, 0.78f, 0.32f, 0.95f);

        var thinkLabel = AssistantConfig.FormatThinkingModeLabel(thinkingMode, IsEn);
        var header = new Label(T($"⏳ AI 助教思考中（思考:{thinkLabel} · 0.0s）...", $"⏳ AI Assistant thinking (Think:{thinkLabel} · 0.0s)..."));
        header.style.color = new Color(0.98f, 0.86f, 0.45f, 1f);
        header.style.fontSize = 11;
        header.style.unityFontStyleAndWeight = FontStyle.Bold;
        header.style.marginBottom = 5;
        card.Add(header);

        var tools = new VisualElement();
        card.Add(tools);

        var reasonLbl = new Label(string.Empty);
        reasonLbl.style.color = new Color(0.74f, 0.80f, 0.88f, 0.95f);
        reasonLbl.style.backgroundColor = new Color(0.06f, 0.09f, 0.13f, 0.9f);
        reasonLbl.style.paddingLeft = 8;
        reasonLbl.style.paddingRight = 8;
        reasonLbl.style.paddingTop = 5;
        reasonLbl.style.paddingBottom = 5;
        reasonLbl.style.marginBottom = 5;
        reasonLbl.style.borderLeftWidth = 2;
        reasonLbl.style.borderLeftColor = new Color(0.55f, 0.65f, 0.82f, 0.85f);
        reasonLbl.style.fontSize = 11;
        reasonLbl.style.whiteSpace = WhiteSpace.Normal;
        reasonLbl.style.display = DisplayStyle.None;
        card.Add(reasonLbl);

        var bodyLbl = new Label(string.Empty);
        bodyLbl.style.color = new Color(0.92f, 0.95f, 0.98f, 1f);
        bodyLbl.style.fontSize = 12;
        bodyLbl.style.whiteSpace = WhiteSpace.Normal;
        bodyLbl.style.display = DisplayStyle.None;
        card.Add(bodyLbl);

        return (card, header, reasonLbl, bodyLbl, tools);
    }

    private void RenderToolTrace(VisualElement container, IReadOnlyList<AgentToolCallRecord> trace,
        IReadOnlyList<string> active, bool includeArguments)
    {
        container.Clear();
        foreach (var call in trace)
        {
            var flag = call.Success ? "✓" : "!";
            var args = includeArguments ? call.ArgumentsSummary : string.Empty;
            AddChip($"{flag} {call.ToolName}({args}) — {call.ResultSummary} ({call.DurationMs} ms)",
                call.Success ? new Color(0.60f, 0.89f, 0.80f) : new Color(1f, 0.77f, 0.54f));
        }
        foreach (var name in active)
            AddChip(T($"正在调用 {name}()…", $"Calling {name}()…"), new Color(0.98f, 0.83f, 0.49f));

        ApplyFontRecursive(container);
        void AddChip(string text, Color color)
        {
            var chip = new Label(text) { enableRichText = false };
            chip.style.color = color;
            chip.style.backgroundColor = new Color(0.10f, 0.19f, 0.23f, 0.95f);
            chip.style.whiteSpace = WhiteSpace.Normal;
            chip.style.fontSize = 11;
            chip.style.paddingLeft = 7;
            chip.style.paddingRight = 7;
            chip.style.paddingTop = 3;
            chip.style.paddingBottom = 3;
            chip.style.marginBottom = 3;
            chip.style.borderTopLeftRadius = 5;
            chip.style.borderTopRightRadius = 5;
            chip.style.borderBottomLeftRadius = 5;
            chip.style.borderBottomRightRadius = 5;
            container.Add(chip);
        }
    }

    private void InsertIntoChatStream(VisualElement element)
    {
        if (_chatMessages is null) return;
        _chatMessages.Add(element);

        ApplyFontRecursive(element);
    }

    private void ScrollChatToBottom()
    {
        if (!_followChatTail || _chatTailUpdateQueued || _chatScroll is not { } chatScroll) return;
        _chatTailUpdateQueued = true;
        chatScroll.schedule.Execute((Action)(() =>
        {
            _chatTailUpdateQueued = false;
            if (!_followChatTail || _chatScroll != chatScroll) return;
            var scroller = chatScroll.verticalScroller;
            _chatScrollHigh = scroller.highValue;
            scroller.value = _chatScrollHigh;
        }));
    }

    private void AppendChatBubble(
        string sender,
        string text,
        bool isUser,
        string? reasoningText = null,
        IReadOnlyList<ActionProposal>? proposals = null,
        IReadOnlyList<AgentToolCallRecord>? toolTrace = null)
    {
        if (_chatMessages is null)
        {
            return;
        }

        var box = new VisualElement();
        box.style.backgroundColor = isUser
            ? new Color(0.11f, 0.20f, 0.30f, 0.94f)
            : new Color(0.09f, 0.13f, 0.18f, 0.96f);
        box.style.paddingLeft = 12;
        box.style.paddingRight = 12;
        box.style.paddingTop = 9;
        box.style.paddingBottom = 10;
        box.style.marginBottom = 10;
        box.style.borderTopLeftRadius = 8;
        box.style.borderTopRightRadius = 8;
        box.style.borderBottomLeftRadius = 8;
        box.style.borderBottomRightRadius = 8;
        var outline = isUser ? new Color(0.22f, 0.42f, 0.62f, 0.65f) : new Color(0.20f, 0.27f, 0.36f, 0.75f);
        var accent = isUser ? new Color(0.36f, 0.72f, 0.96f, 1f) : new Color(0.24f, 0.78f, 0.56f, 1f);
        box.style.borderTopWidth = 1;
        box.style.borderRightWidth = 1;
        box.style.borderBottomWidth = 1;
        box.style.borderLeftWidth = 3;
        box.style.borderTopColor = outline;
        box.style.borderRightColor = outline;
        box.style.borderBottomColor = outline;
        box.style.borderLeftColor = accent;

        var title = new Label(sender);
        title.style.color = isUser ? new Color(0.66f, 0.88f, 1f, 1f) : new Color(0.50f, 0.90f, 0.72f, 1f);
        title.style.fontSize = 11;
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        title.style.marginBottom = 5;
        box.Add(title);

        if (!isUser && !string.IsNullOrWhiteSpace(reasoningText))
        {
            var expanded = false;
            var reasonWrap = new VisualElement();
            reasonWrap.style.backgroundColor = new Color(0.06f, 0.09f, 0.13f, 0.92f);
            reasonWrap.style.borderLeftWidth = 2;
            reasonWrap.style.borderLeftColor = new Color(0.52f, 0.66f, 0.88f, 0.85f);
            reasonWrap.style.paddingLeft = 8;
            reasonWrap.style.paddingRight = 8;
            reasonWrap.style.paddingTop = 4;
            reasonWrap.style.paddingBottom = 4;
            reasonWrap.style.marginBottom = 6;
            reasonWrap.style.borderTopRightRadius = 5;
            reasonWrap.style.borderBottomRightRadius = 5;

            var reasonBody = new Label(reasoningText.Trim());
            reasonBody.style.color = new Color(0.72f, 0.78f, 0.86f, 0.95f);
            reasonBody.style.fontSize = 11;
            reasonBody.style.whiteSpace = WhiteSpace.Normal;
            reasonBody.style.marginTop = 4;
            reasonBody.style.display = DisplayStyle.None;

            Button? toggleBtn = null;
            toggleBtn = CreateSmallButton(
                T($"▸ 思考过程（{reasoningText.Length} 字，点击展开）", $"▸ Reasoning ({reasoningText.Length} chars, click to expand)"),
                () =>
                {
                    expanded = !expanded;
                    reasonBody.style.display = expanded ? DisplayStyle.Flex : DisplayStyle.None;
                    if (toggleBtn is not null)
                    {
                        toggleBtn.text = expanded
                            ? T($"▾ 思考过程（{reasoningText.Length} 字，点击收起）", $"▾ Reasoning ({reasoningText.Length} chars, click to collapse)")
                            : T($"▸ 思考过程（{reasoningText.Length} 字，点击展开）", $"▸ Reasoning ({reasoningText.Length} chars, click to expand)");
                    }
                },
                new Color(0.11f, 0.15f, 0.22f, 0.9f));
            toggleBtn.style.fontSize = 11;
            toggleBtn.style.minHeight = 22;
            toggleBtn.style.marginRight = 0;
            toggleBtn.style.unityTextAlign = TextAnchor.MiddleLeft;
            reasonWrap.Add(toggleBtn);
            reasonWrap.Add(reasonBody);
            box.Add(reasonWrap);
        }

        if (isUser)
        {
            var body = new Label(text);
            body.style.color = new Color(0.95f, 0.97f, 1f, 1f);
            body.style.fontSize = 13;
            body.style.whiteSpace = WhiteSpace.Normal;
            box.Add(body);
        }
        else
        {
            if (toolTrace is { Count: > 0 })
            {
                var detail = new VisualElement();
                detail.style.display = DisplayStyle.None;
                RenderToolTrace(detail, toolTrace, Array.Empty<string>(), includeArguments: true);
                var collapsed = T($"▸ 已调用 {toolTrace.Count} 次工具", $"▸ {toolTrace.Count} tool calls");
                var expanded = T($"▾ 已调用 {toolTrace.Count} 次工具", $"▾ {toolTrace.Count} tool calls");
                Button? toggle = null;
                toggle = CreateSmallButton(collapsed, () =>
                {
                    var show = detail.style.display.value == DisplayStyle.None;
                    detail.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                    if (toggle is not null) toggle.text = show ? expanded : collapsed;
                }, new Color(0.11f, 0.19f, 0.23f, 0.95f));
                toggle.style.unityTextAlign = TextAnchor.MiddleLeft;
                toggle.style.marginBottom = 4;
                box.Add(toggle);
                box.Add(detail);
            }
            RenderMarkdownInto(box, text);
            if (toolTrace is { Count: > 0 })
            {
                var branch = _lastSnapshot?.Save.SaveBranchKey;
                foreach (var screen in toolTrace.Select(t => t.NavigationScreen).OfType<string>().Distinct())
                {
                    var label = screen switch
                    {
                        ToolNavigationHints.RecruitmentScreen => T("打开招募球员库", "Open Player Database"),
                        ToolNavigationHints.StaffScreen => T("打开职员库", "Open Staff Database"),
                        ToolNavigationHints.TrainingScreen => T("打开训练", "Open Training"),
                        ToolNavigationHints.PortalScreen => T("打开门户收件箱", "Open Portal Inbox"),
                        _ => null
                    };
                    if (label is null) continue;
                    box.Add(CreateSmallButton(label, () =>
                    {
                        if (NativeScreenNavigation.TryOpen(screen, branch))
                            SetDrawerOpen(false);
                        else
                            SetBanner(T("当前游戏画面未提供该页面入口。", "This page is unavailable from the current game screen."));
                    }, new Color(0.11f, 0.19f, 0.23f, 0.95f)));
                }
            }

            // Render interactive Confirm/Apply cards directly inside chat so players never have to switch tabs!
            if (proposals is { Count: > 0 })
            {
                foreach (var proposal in proposals)
                {
                    box.Add(BuildInlineProposalCard(proposal));
                }
            }
        }

        InsertIntoChatStream(box);
        ScrollChatToBottom();
    }

    private VisualElement BuildInlineProposalCard(ActionProposal proposal)
    {
        var card = new VisualElement();
        card.style.backgroundColor = new Color(0.07f, 0.14f, 0.17f, 0.96f);
        card.style.paddingLeft = 10;
        card.style.paddingRight = 10;
        card.style.paddingTop = 8;
        card.style.paddingBottom = 8;
        card.style.marginTop = 8;
        card.style.borderTopLeftRadius = 6;
        card.style.borderTopRightRadius = 6;
        card.style.borderBottomLeftRadius = 6;
        card.style.borderBottomRightRadius = 6;
        card.style.borderTopWidth = 1;
        card.style.borderRightWidth = 1;
        card.style.borderBottomWidth = 1;
        card.style.borderLeftWidth = 3;
        var cardBorder = new Color(0.19f, 0.44f, 0.38f, 0.85f);
        card.style.borderTopColor = cardBorder;
        card.style.borderRightColor = cardBorder;
        card.style.borderBottomColor = cardBorder;
        card.style.borderLeftColor = new Color(0.24f, 0.82f, 0.56f, 1f);

        var headerRow = new VisualElement();
        headerRow.style.flexDirection = FlexDirection.Row;
        headerRow.style.justifyContent = Justify.SpaceBetween;
        headerRow.style.alignItems = Align.Center;
        headerRow.style.marginBottom = 4;

        var titleLbl = new Label($"⚡ [{proposal.Category}] {proposal.Title}");
        titleLbl.style.color = new Color(0.92f, 0.98f, 0.95f, 1f);
        titleLbl.style.fontSize = 12;
        titleLbl.style.unityFontStyleAndWeight = FontStyle.Bold;
        titleLbl.style.whiteSpace = WhiteSpace.Normal;
        titleLbl.style.flexGrow = 1;
        titleLbl.style.flexShrink = 1;
        headerRow.Add(titleLbl);

        var statusLbl = new Label(T("待确认", "Pending"));
        statusLbl.style.color = new Color(0.98f, 0.86f, 0.45f, 1f);
        statusLbl.style.fontSize = 10;
        statusLbl.style.unityFontStyleAndWeight = FontStyle.Bold;
        statusLbl.style.marginLeft = 6;
        statusLbl.style.flexShrink = 0;
        headerRow.Add(statusLbl);
        card.Add(headerRow);

        if (!string.IsNullOrWhiteSpace(proposal.Rationale))
        {
            var rat = new Label(proposal.Rationale);
            rat.style.color = new Color(0.76f, 0.84f, 0.90f, 1f);
            rat.style.fontSize = 11;
            rat.style.whiteSpace = WhiteSpace.Normal;
            rat.style.marginBottom = 4;
            card.Add(rat);
        }

        foreach (var step in proposal.Steps)
        {
            var hasDiff = !string.IsNullOrWhiteSpace(step.Diff.Before) || !string.IsNullOrWhiteSpace(step.Diff.After);
            var diffText = hasDiff
                ? $"• {step.Title}（{step.Diff.Before} → {step.Diff.After}）"
                : $"• {step.Title}";
            var stepLbl = new Label(diffText);
            stepLbl.style.color = new Color(0.66f, 0.92f, 0.78f, 1f);
            stepLbl.style.fontSize = 11;
            stepLbl.style.whiteSpace = WhiteSpace.Normal;
            stepLbl.style.marginBottom = 2;
            card.Add(stepLbl);
        }

        foreach (var warn in proposal.PreApplyWarnings)
        {
            var warnLbl = new Label($"! {warn}");
            warnLbl.style.color = new Color(0.98f, 0.78f, 0.35f, 1f);
            warnLbl.style.fontSize = 11;
            warnLbl.style.whiteSpace = WhiteSpace.Normal;
            card.Add(warnLbl);
        }

        var resultLbl = new Label(string.Empty);
        resultLbl.style.color = new Color(0.78f, 0.92f, 0.86f, 1f);
        resultLbl.style.fontSize = 11;
        resultLbl.style.whiteSpace = WhiteSpace.Normal;
        resultLbl.style.marginTop = 5;
        resultLbl.style.display = DisplayStyle.None;
        card.Add(resultLbl);

        var actionsRow = new VisualElement();
        actionsRow.style.flexDirection = FlexDirection.Row;
        actionsRow.style.flexWrap = Wrap.Wrap;
        actionsRow.style.marginTop = 6;

        var pid = proposal.ProposalId;
        var inFlight = false;
        Button? confirmBtn = null;
        Button? recheckBtn = null;
        Button? cancelBtn = null;

        void UpdateInlineOutcome(ActionExecutionResult res)
        {
            AssistantDiagnostics.Record("proposal.readback", $"status={res.OverallStatus} steps={res.StepOutcomes.Count}");
            resultLbl.text = $"[{res.OverallStatus}] {res.Summary}" +
                string.Concat(res.StepOutcomes.Select(step => $"\n{step.Message}" +
                    (string.IsNullOrWhiteSpace(step.ReadbackAfter) ? string.Empty : $"\n{step.ReadbackAfter}")));
            resultLbl.style.display = DisplayStyle.Flex;

            if (res.OverallStatus == VerificationStatus.Applied)
            {
                statusLbl.text = T("已应用 ✓", "Applied ✓");
                statusLbl.style.color = new Color(0.36f, 0.92f, 0.62f, 1f);
                if (confirmBtn is not null) confirmBtn.style.display = DisplayStyle.None;
                if (cancelBtn is not null) cancelBtn.style.display = DisplayStyle.None;
                if (recheckBtn is not null) recheckBtn.style.display = DisplayStyle.None;
            }
            else if (res.OverallStatus is VerificationStatus.PendingInGame or VerificationStatus.Unverified)
            {
                statusLbl.text = res.OverallStatus == VerificationStatus.PendingInGame
                    ? T("待比赛生效", "Pending In-Game")
                    : T("待回读确认", "Unverified");
                statusLbl.style.color = new Color(0.52f, 0.86f, 1f, 1f);
                if (confirmBtn is not null) confirmBtn.style.display = DisplayStyle.None;
                if (recheckBtn is not null) recheckBtn.style.display = DisplayStyle.Flex;
                if (cancelBtn is not null) cancelBtn.style.display = DisplayStyle.None;
            }
            else
            {
                statusLbl.text = res.OverallStatus == VerificationStatus.Stale
                    ? T("已过期", "Stale")
                    : T("未应用", res.OverallStatus.ToString());
                statusLbl.style.color = new Color(0.98f, 0.56f, 0.45f, 1f);
                if (confirmBtn is not null) confirmBtn.SetEnabled(res.OverallStatus != VerificationStatus.Stale);
            }

            var suggestion = _proactiveCards.FirstOrDefault(candidate => candidate.Proposal?.ProposalId == pid);
            if (suggestion is not null)
            {
                _proactiveOutcomes[suggestion.SuggestionId] = res;
            }

            SetBanner($"[{res.OverallStatus}] {res.Summary}");
            ApplyFontRecursive(card);
            ScrollChatToBottom();
            if (suggestion is not null && _activeTab == "suggestions")
            {
                RenderSuggestions();
            }
        }

        confirmBtn = CreateSmallButton(T("✓ 确认并应用", "✓ Confirm & Apply"), () =>
        {
            if (inFlight) return;
            inFlight = true;
            confirmBtn?.SetEnabled(false);
            statusLbl.text = T("应用中...", "Applying...");
            statusLbl.style.color = new Color(0.98f, 0.86f, 0.45f, 1f);
            AssistantDiagnostics.Record("proposal.confirm");
            SetBanner(T("正在核对实机状态并直接应用变更...", "Verifying live state and applying changes..."));

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await _session.ConfirmProposalAsync(pid);
                    MainThreadDispatcher.Post(() =>
                    {
                        inFlight = false;
                        UpdateInlineOutcome(res);
                        _ = RefreshContextAsync();
                    });
                }
                catch (Exception ex)
                {
                    MainThreadDispatcher.Post(() =>
                    {
                        inFlight = false;
                        confirmBtn?.SetEnabled(true);
                        AssistantDiagnostics.Failure("proposal.confirm-failed", ex);
                        statusLbl.text = T("应用异常", "Error");
                        resultLbl.text = ex.Message;
                        resultLbl.style.display = DisplayStyle.Flex;
                        SetBanner(T($"应用异常：{ex.Message}", $"Apply error: {ex.Message}"));
                    });
                }
            });
        }, new Color(0.12f, 0.50f, 0.30f, 1f));
        confirmBtn.style.fontSize = 11;

        recheckBtn = CreateSmallButton(T("回读核对", "Recheck"), () =>
        {
            if (inFlight) return;
            inFlight = true;
            statusLbl.text = T("回读中...", "Rechecking...");
            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await _session.RecheckProposalAsync(pid);
                    MainThreadDispatcher.Post(() =>
                    {
                        inFlight = false;
                        UpdateInlineOutcome(res);
                        _ = RefreshContextAsync();
                    });
                }
                catch (Exception ex)
                {
                    MainThreadDispatcher.Post(() =>
                    {
                        inFlight = false;
                        resultLbl.text = ex.Message;
                        resultLbl.style.display = DisplayStyle.Flex;
                    });
                }
            });
        }, new Color(0.45f, 0.36f, 0.14f, 1f));
        recheckBtn.style.fontSize = 11;
        recheckBtn.style.display = DisplayStyle.None;

        cancelBtn = CreateSmallButton(T("取消", "Cancel"), () =>
        {
            if (inFlight) return;
            statusLbl.text = T("已取消", "Cancelled");
            statusLbl.style.color = new Color(0.62f, 0.68f, 0.76f, 1f);
            confirmBtn?.SetEnabled(false);
            if (confirmBtn is not null) confirmBtn.style.display = DisplayStyle.None;
            if (recheckBtn is not null) recheckBtn.style.display = DisplayStyle.None;
            if (cancelBtn is not null) cancelBtn.style.display = DisplayStyle.None;

            _ = Task.Run(async () =>
            {
                await _session.CancelProposalAsync(pid);
                await RefreshContextAsync();
            });
        }, new Color(0.28f, 0.20f, 0.22f, 1f));
        cancelBtn.style.fontSize = 11;

        actionsRow.Add(confirmBtn);
        actionsRow.Add(recheckBtn);
        actionsRow.Add(cancelBtn);
        card.Add(actionsRow);
        return card;
    }

    private void RenderMarkdownInto(VisualElement container, string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return;
        }

        var cleaned = Regex.Replace(
            rawText,
            @"```fm27-proposals\s*[\s\S]*?```",
            string.Empty,
            RegexOptions.IgnoreCase);

        var lines = cleaned.Replace("\r\n", "\n").Split('\n');
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (string.IsNullOrEmpty(trimmed))
            {
                i++;
                continue;
            }

            // Horizontal rule
            if (trimmed is "---" or "***" or "___")
            {
                var div = new VisualElement();
                div.style.height = 1;
                div.style.backgroundColor = new Color(0.22f, 0.30f, 0.40f, 0.7f);
                div.style.marginTop = 6;
                div.style.marginBottom = 6;
                container.Add(div);
                i++;
                continue;
            }

            // Fenced code block (non-proposal)
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                var codeLines = new List<string>();
                i++;
                while (i < lines.Length && !lines[i].Trim().StartsWith("```", StringComparison.Ordinal))
                {
                    codeLines.Add(lines[i]);
                    i++;
                }

                if (i < lines.Length) i++;
                var codeBox = new VisualElement();
                codeBox.style.backgroundColor = new Color(0.05f, 0.08f, 0.12f, 0.95f);
                codeBox.style.paddingLeft = 8;
                codeBox.style.paddingRight = 8;
                codeBox.style.paddingTop = 6;
                codeBox.style.paddingBottom = 6;
                codeBox.style.marginTop = 4;
                codeBox.style.marginBottom = 6;
                codeBox.style.borderTopLeftRadius = 5;
                codeBox.style.borderTopRightRadius = 5;
                codeBox.style.borderBottomLeftRadius = 5;
                codeBox.style.borderBottomRightRadius = 5;
                var codeLbl = new Label(string.Join("\n", codeLines));
                codeLbl.style.color = new Color(0.75f, 0.90f, 0.98f, 1f);
                codeLbl.style.fontSize = 11;
                codeLbl.style.whiteSpace = WhiteSpace.Normal;
                codeBox.Add(codeLbl);
                container.Add(codeBox);
                continue;
            }

            // Markdown Table (header row + separator row + body rows)
            if (trimmed.Contains('|') && i + 1 < lines.Length && IsMarkdownTableSeparator(lines[i + 1]))
            {
                var tableRows = new List<List<string>>();
                tableRows.Add(SplitTableRow(trimmed));
                i += 2; // skip separator
                while (i < lines.Length && lines[i].Trim().Contains('|') && !string.IsNullOrWhiteSpace(lines[i]))
                {
                    tableRows.Add(SplitTableRow(lines[i].Trim()));
                    i++;
                }

                container.Add(BuildNativeTable(tableRows));
                continue;
            }

            // Heading (# / ## / ###)
            var headingMatch = Regex.Match(trimmed, @"^(#{1,3})\s+(.+)$");
            if (headingMatch.Success)
            {
                var level = headingMatch.Groups[1].Value.Length;
                var heading = new Label(FormatInlineRichText(headingMatch.Groups[2].Value)) { enableRichText = true };
                heading.style.color = level == 1
                    ? new Color(0.98f, 0.98f, 1f, 1f)
                    : new Color(0.60f, 0.92f, 0.80f, 1f);
                heading.style.fontSize = level == 1 ? 14 : 13;
                heading.style.unityFontStyleAndWeight = FontStyle.Bold;
                heading.style.whiteSpace = WhiteSpace.Normal;
                heading.style.marginTop = container.childCount > 1 ? 9 : 2;
                heading.style.marginBottom = 4;
                heading.style.paddingBottom = 2;
                heading.style.borderBottomWidth = 1;
                heading.style.borderBottomColor = new Color(0.20f, 0.32f, 0.36f, 0.65f);
                container.Add(heading);
                i++;
                continue;
            }

            // Blockquote (> ...)
            if (trimmed.StartsWith(">", StringComparison.Ordinal))
            {
                var quoteLines = new List<string>();
                while (i < lines.Length && lines[i].Trim().StartsWith(">", StringComparison.Ordinal))
                {
                    quoteLines.Add(lines[i].Trim().TrimStart('>').Trim());
                    i++;
                }

                var callout = new VisualElement();
                callout.style.backgroundColor = new Color(0.14f, 0.16f, 0.11f, 0.85f);
                callout.style.borderLeftWidth = 3;
                callout.style.borderLeftColor = new Color(0.92f, 0.74f, 0.32f, 0.95f);
                callout.style.paddingLeft = 9;
                callout.style.paddingRight = 8;
                callout.style.paddingTop = 5;
                callout.style.paddingBottom = 5;
                callout.style.marginTop = 4;
                callout.style.marginBottom = 6;
                callout.style.borderTopRightRadius = 5;
                callout.style.borderBottomRightRadius = 5;

                var qLbl = new Label(FormatInlineRichText(string.Join("\n", quoteLines))) { enableRichText = true };
                qLbl.style.color = new Color(0.94f, 0.88f, 0.72f, 1f);
                qLbl.style.fontSize = 12;
                qLbl.style.whiteSpace = WhiteSpace.Normal;
                callout.Add(qLbl);
                container.Add(callout);
                continue;
            }

            // Bullet or numbered list item
            var listMatch = Regex.Match(trimmed, @"^([-*•]|(\d+\.))\s+(.+)$");
            if (listMatch.Success)
            {
                var markerText = listMatch.Groups[2].Success ? listMatch.Groups[2].Value : "•";
                var itemRow = new VisualElement();
                itemRow.style.flexDirection = FlexDirection.Row;
                itemRow.style.alignItems = Align.FlexStart;
                itemRow.style.marginBottom = 3;
                itemRow.style.paddingLeft = 2;

                var marker = new Label(markerText);
                marker.style.color = new Color(0.45f, 0.85f, 0.68f, 1f);
                marker.style.fontSize = 12;
                marker.style.unityFontStyleAndWeight = FontStyle.Bold;
                marker.style.minWidth = markerText.Length > 1 ? 20 : 12;
                marker.style.marginRight = 4;
                itemRow.Add(marker);

                var itemLbl = new Label(FormatInlineRichText(listMatch.Groups[3].Value)) { enableRichText = true };
                itemLbl.style.color = new Color(0.91f, 0.94f, 0.98f, 1f);
                itemLbl.style.fontSize = 12;
                itemLbl.style.whiteSpace = WhiteSpace.Normal;
                itemLbl.style.flexGrow = 1;
                itemLbl.style.flexShrink = 1;
                itemRow.Add(itemLbl);
                container.Add(itemRow);
                i++;
                continue;
            }

            // Normal paragraph (merge adjacent plain lines)
            var paraLines = new List<string> { trimmed };
            i++;
            while (i < lines.Length)
            {
                var next = lines[i].Trim();
                if (string.IsNullOrEmpty(next) ||
                    next.StartsWith("#", StringComparison.Ordinal) ||
                    next.StartsWith(">", StringComparison.Ordinal) ||
                    next.StartsWith("```", StringComparison.Ordinal) ||
                    next is "---" or "***" or "___" ||
                    Regex.IsMatch(next, @"^([-*•]|(\d+\.))\s+") ||
                    (next.Contains('|') && i + 1 < lines.Length && IsMarkdownTableSeparator(lines[i + 1])))
                {
                    break;
                }

                paraLines.Add(next);
                i++;
            }

            var pLbl = new Label(FormatInlineRichText(string.Join("\n", paraLines))) { enableRichText = true };
            pLbl.style.color = new Color(0.92f, 0.95f, 0.98f, 1f);
            pLbl.style.fontSize = 12;
            pLbl.style.whiteSpace = WhiteSpace.Normal;
            pLbl.style.marginBottom = 5;
            container.Add(pLbl);
        }

    }

    private static bool IsMarkdownTableSeparator(string line)
    {
        var t = line.Trim();
        if (!t.Contains('-')) return false;
        return Regex.IsMatch(t, @"^\|?[\s:]*-{2,}[\s:]*(\|[\s:]*-{2,}[\s:]*)+\|?$");
    }

    private static List<string> SplitTableRow(string line)
    {
        var trimmed = line.Trim().Trim('|');
        return trimmed.Split('|').Select(c => c.Trim()).ToList();
    }

    private static VisualElement BuildNativeTable(List<List<string>> rows)
    {
        var table = new VisualElement();
        table.style.flexDirection = FlexDirection.Column;
        table.style.marginTop = 5;
        table.style.marginBottom = 7;
        table.style.borderTopWidth = 1;
        table.style.borderBottomWidth = 1;
        table.style.borderLeftWidth = 1;
        table.style.borderRightWidth = 1;
        var border = new Color(0.22f, 0.30f, 0.40f, 0.9f);
        table.style.borderTopColor = border;
        table.style.borderBottomColor = border;
        table.style.borderLeftColor = border;
        table.style.borderRightColor = border;
        table.style.borderTopLeftRadius = 6;
        table.style.borderTopRightRadius = 6;
        table.style.borderBottomLeftRadius = 6;
        table.style.borderBottomRightRadius = 6;

        var colCount = rows.Max(r => r.Count);
        for (var rIdx = 0; rIdx < rows.Count; rIdx++)
        {
            var isHeader = rIdx == 0;
            var rowEl = new VisualElement();
            rowEl.style.flexDirection = FlexDirection.Row;
            rowEl.style.alignItems = Align.Stretch;
            rowEl.style.backgroundColor = isHeader
                ? new Color(0.14f, 0.21f, 0.30f, 0.98f)
                : (rIdx % 2 == 1 ? new Color(0.07f, 0.10f, 0.15f, 0.92f) : new Color(0.10f, 0.14f, 0.20f, 0.92f));
            if (rIdx > 0)
            {
                rowEl.style.borderTopWidth = 1;
                rowEl.style.borderTopColor = new Color(0.18f, 0.24f, 0.33f, 0.7f);
            }

            var cells = rows[rIdx];
            for (var cIdx = 0; cIdx < colCount; cIdx++)
            {
                var cellText = cIdx < cells.Count ? cells[cIdx] : string.Empty;
                var cell = new Label(FormatInlineRichText(cellText)) { enableRichText = true };
                cell.style.flexGrow = 1;
                cell.style.flexShrink = 1;
                cell.style.flexBasis = 0;
                cell.style.paddingLeft = 6;
                cell.style.paddingRight = 6;
                cell.style.paddingTop = 5;
                cell.style.paddingBottom = 5;
                cell.style.whiteSpace = WhiteSpace.Normal;
                cell.style.fontSize = isHeader ? 11 : 11;
                cell.style.color = isHeader ? new Color(0.74f, 0.92f, 0.86f, 1f) : new Color(0.90f, 0.93f, 0.97f, 1f);
                if (isHeader) cell.style.unityFontStyleAndWeight = FontStyle.Bold;
                if (cIdx > 0)
                {
                    cell.style.borderLeftWidth = 1;
                    cell.style.borderLeftColor = new Color(0.18f, 0.24f, 0.33f, 0.55f);
                }

                rowEl.Add(cell);
            }

            table.Add(rowEl);
        }

        return table;
    }

    private static string FormatInlineRichText(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        // Escape literal angle brackets first so game strings never break UI Toolkit rich text.
        var escaped = raw.Replace("<", "&lt;").Replace(">", "&gt;");
        // Bold: **text**
        escaped = Regex.Replace(escaped, @"\*\*(.+?)\*\*", "<b>$1</b>");
        // Inline code: `code`
        escaped = Regex.Replace(escaped, @"`([^`]+)`", "<color=#7dd3fc>$1</color>");
        return escaped;
    }

    private void SetBanner(string message)
    {
        if (_statusBanner is null) return;
        _statusBanner.text = message;
        _statusBanner.style.display = string.IsNullOrWhiteSpace(message) ? DisplayStyle.None : DisplayStyle.Flex;
    }

    private static void StyleSlimScrollView(ScrollView sv)
    {
        try
        {
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.verticalScrollerVisibility = ScrollerVisibility.Auto;
            sv.mouseWheelScrollSize = 28f;

            var vs = sv.verticalScroller;
            if (vs is not null)
            {
                vs.style.width = 7;
                vs.style.minWidth = 7;
                vs.style.maxWidth = 7;
                vs.style.backgroundColor = new Color(0.05f, 0.08f, 0.12f, 0.45f);
                vs.style.borderLeftWidth = 0;
                vs.style.borderRightWidth = 0;
                vs.style.borderTopWidth = 0;
                vs.style.borderBottomWidth = 0;

                var lowBtn = vs.Q<VisualElement>("unity-low-button");
                if (lowBtn is not null)
                {
                    lowBtn.style.display = DisplayStyle.None;
                    lowBtn.style.height = 0;
                }

                var highBtn = vs.Q<VisualElement>("unity-high-button");
                if (highBtn is not null)
                {
                    highBtn.style.display = DisplayStyle.None;
                    highBtn.style.height = 0;
                }

                var slider = vs.Q<VisualElement>("unity-slider");
                if (slider is not null)
                {
                    slider.style.width = 7;
                    slider.style.minWidth = 7;
                    slider.style.marginTop = 2;
                    slider.style.marginBottom = 2;
                    slider.style.backgroundColor = Color.clear;
                }

                var tracker = vs.Q<VisualElement>("unity-tracker");
                if (tracker is not null)
                {
                    tracker.style.backgroundColor = new Color(0.10f, 0.14f, 0.20f, 0.35f);
                    tracker.style.borderTopWidth = 0;
                    tracker.style.borderBottomWidth = 0;
                    tracker.style.borderLeftWidth = 0;
                    tracker.style.borderRightWidth = 0;
                }

                var dragger = vs.Q<VisualElement>("unity-dragger");
                if (dragger is not null)
                {
                    dragger.style.width = 5;
                    dragger.style.minWidth = 5;
                    dragger.style.left = 1;
                    dragger.style.backgroundColor = new Color(0.30f, 0.56f, 0.48f, 0.78f);
                    dragger.style.borderTopLeftRadius = 3;
                    dragger.style.borderTopRightRadius = 3;
                    dragger.style.borderBottomLeftRadius = 3;
                    dragger.style.borderBottomRightRadius = 3;
                    dragger.style.borderTopWidth = 0;
                    dragger.style.borderBottomWidth = 0;
                    dragger.style.borderLeftWidth = 0;
                    dragger.style.borderRightWidth = 0;
                }
            }
        }
        catch { }
    }

    private Button CreateTabButton(string label, Action onClick)
    {
        var btn = CreateSmallButton(label, onClick, new Color(0.16f, 0.20f, 0.28f, 1f));
        // Four tabs in a 2x2 grid stay fully visible at 540px standard width even when FM27's
        // UI panel is wider than the physical window.
        btn.style.width = Length.Percent(48f);
        btn.style.flexGrow = 0;
        btn.style.flexShrink = 0;
        btn.style.minWidth = 0;
        btn.style.minHeight = 28;
        btn.style.fontSize = 11;
        btn.style.paddingLeft = 6;
        btn.style.paddingRight = 6;
        btn.style.marginRight = 4;
        btn.style.marginBottom = 4;
        btn.style.whiteSpace = WhiteSpace.Normal;
        return btn;
    }

    private static Button CreateSmallButton(string label, Action onClick, Color bg)
    {
        var btn = new Button(onClick) { text = label };
        btn.style.backgroundColor = bg;
        btn.style.color = Color.white;
        btn.style.fontSize = 12;
        btn.style.flexShrink = 0;
        btn.style.minHeight = 26;
        btn.style.paddingLeft = 8;
        btn.style.paddingRight = 8;
        btn.style.paddingTop = 4;
        btn.style.paddingBottom = 4;
        btn.style.marginRight = 4;
        btn.style.borderTopLeftRadius = 4;
        btn.style.borderTopRightRadius = 4;
        btn.style.borderBottomLeftRadius = 4;
        btn.style.borderBottomRightRadius = 4;
        return btn;
    }

    private static void ConstrainFieldLabel(TextField field, float widthPx)
    {
        try
        {
            var lbl = field.labelElement;
            if (lbl is not null)
            {
                lbl.style.minWidth = widthPx;
                lbl.style.width = widthPx;
                lbl.style.flexShrink = 0;
                lbl.style.color = new Color(0.76f, 0.84f, 0.92f, 1f);
            }
        }
        catch
        {
        }
    }

    private static void GuardTextFieldInput(TextField field)
    {
        field.style.color = new Color(0.92f, 0.95f, 0.99f, 1f);
        field.style.flexShrink = 0;
        VisualElement? inputBox = null;
        try
        {
            inputBox = field.Q<VisualElement>("unity-text-input");
            if (inputBox is not null)
            {
                inputBox.style.backgroundColor = new Color(0.11f, 0.14f, 0.20f, 1f);
                inputBox.style.color = new Color(0.95f, 0.97f, 1f, 1f);
                inputBox.style.minHeight = 28;
                var border = new Color(0.28f, 0.36f, 0.48f, 1f);
                inputBox.style.borderTopColor = border;
                inputBox.style.borderBottomColor = border;
                inputBox.style.borderLeftColor = border;
                inputBox.style.borderRightColor = border;
                inputBox.style.borderTopWidth = 1;
                inputBox.style.borderBottomWidth = 1;
                inputBox.style.borderLeftWidth = 1;
                inputBox.style.borderRightWidth = 1;
                inputBox.style.paddingLeft = 8;
                inputBox.style.paddingRight = 8;
                inputBox.style.paddingTop = 5;
                inputBox.style.paddingBottom = 5;
            }
        }
        catch
        {
        }

        // Keep keys handled by the input from propagating to FM27 shortcuts.
        field.RegisterCallback<KeyDownEvent>((Action<KeyDownEvent>)(evt =>
        {
            evt.StopPropagation();
        }));
    }

    private static bool HasVisibleTextElement(VisualElement root)
    {
        try
        {
            var stack = new Stack<VisualElement>();
            stack.Push(root);
            var visited = 0;
            while (stack.Count > 0 && visited < 200)
            {
                var el = stack.Pop();
                visited++;
                TextElement? txt = null;
                try { txt = el.TryCast<TextElement>(); } catch { }
                if (txt is not null && !string.IsNullOrWhiteSpace(txt.text))
                {
                    return true;
                }

                var h = el.hierarchy;
                for (var i = 0; i < h.childCount; i++) stack.Push(h.ElementAt(i));
            }
        }
        catch { }

        return false;
    }

    private static bool ContainsCjk(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var ch in text)
        {
            if (ch is >= '\u4E00' and <= '\u9FFF')
            {
                return true;
            }
        }

        return false;
    }

    private static bool FontAssetSupportsCjk(FontAsset? asset)
    {
        if (asset is null) return false;
        try
        {
            return asset.HasCharacter('助', true, true)
                   && asset.HasCharacter('教', true, true)
                   && asset.HasCharacter('战', true, true)
                   && asset.HasCharacter('A', true, true);
        }
        catch
        {
            return false;
        }
    }

    private bool ResolveAndApplyCjkFont(VisualElement targetRoot)
    {
        try
        {
            foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (doc?.rootVisualElement is null || !doc.gameObject.activeInHierarchy) continue;
                var candidate = FindCjkFontAssetInVisualTree(doc.rootVisualElement, targetRoot);
                if (candidate is not null)
                {
                    _resolvedFontDef = FontDefinition.FromSDFFont(candidate);
                    _resolvedFontName = $"FM27-UI:{candidate.name}";
                    ApplyFontRecursive(targetRoot);
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[Fm27AiAssistant] Tier-1 CJK font lookup failed: {ex.Message}");
        }

        try
        {
            FontAsset? best = null;
            var bestScore = -1;
            foreach (var asset in Resources.FindObjectsOfTypeAll<FontAsset>())
            {
                if (!FontAssetSupportsCjk(asset)) continue;
                var name = asset.name ?? string.Empty;
                var score = 10;
                if (name.Contains("SC", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("ZH", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("CJK", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Hans", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Chinese", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Noto", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("YaHei", StringComparison.OrdinalIgnoreCase))
                {
                    score += 50;
                }

                if (name.Contains("Regular", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Body", StringComparison.OrdinalIgnoreCase))
                {
                    score += 10;
                }

                if (score > bestScore)
                {
                    best = asset;
                    bestScore = score;
                }
            }

            if (best is not null)
            {
                _resolvedFontDef = FontDefinition.FromSDFFont(best);
                _resolvedFontName = $"FM27-Asset:{best.name}";
                ApplyFontRecursive(targetRoot);
                return true;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[Fm27AiAssistant] Tier-2 CJK font lookup failed: {ex.Message}");
        }

        try
        {
            if (_cachedOsCjkFontAsset is null)
            {
                var osFamilies = new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "DengXian", "NSimSun" };
                foreach (var family in osFamilies)
                {
                    try
                    {
                        var created = FontAsset.CreateFontAsset(family, "Regular", 32);
                        if (created is not null && FontAssetSupportsCjk(created))
                        {
                            _cachedOsCjkFontAsset = created;
                            _resolvedFontName = $"OS-SDF:{family}";
                            break;
                        }
                    }
                    catch
                    {
                    }
                }

                if (_cachedOsCjkFontAsset is null)
                {
                    var dynFont = Font.CreateDynamicFontFromOSFont("Microsoft YaHei", 16);
                    if (dynFont is not null)
                    {
                        var created = FontAsset.CreateFontAsset(dynFont);
                        if (created is not null)
                        {
                            _cachedOsCjkFontAsset = created;
                            _resolvedFontName = "OS-DynFont:Microsoft YaHei";
                        }
                    }
                }
            }

            if (_cachedOsCjkFontAsset is not null)
            {
                _resolvedFontDef = FontDefinition.FromSDFFont(_cachedOsCjkFontAsset);
                ApplyFontRecursive(targetRoot);
                return true;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[Fm27AiAssistant] Tier-3 OS CJK font creation failed: {ex.Message}");
        }

        return false;
    }

    private static FontAsset? FindCjkFontAssetInVisualTree(VisualElement gameRoot, VisualElement skipRoot)
    {
        var stack = new Stack<VisualElement>();
        stack.Push(gameRoot);
        var visited = 0;
        while (stack.Count > 0 && visited < 600)
        {
            var el = stack.Pop();
            visited++;
            if (el == skipRoot) continue;

            TextElement? txt = null;
            try { txt = el.TryCast<TextElement>(); } catch { }
            if (txt is not null && ContainsCjk(txt.text))
            {
                var def = txt.resolvedStyle.unityFontDefinition;
                if (FontAssetSupportsCjk(def.fontAsset))
                {
                    return def.fontAsset;
                }
            }

            var h = el.hierarchy;
            for (var i = 0; i < h.childCount; i++)
            {
                stack.Push(h.ElementAt(i));
            }
        }

        return null;
    }

    private void ApplyFontRecursive(VisualElement root)
    {
        if (_resolvedFontDef is null || (_resolvedFontDef.fontAsset is null && _resolvedFontDef.font is null))
        {
            return;
        }

        var stack = new Stack<VisualElement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var el = stack.Pop();
            try
            {
                el.style.unityFontDefinition = _resolvedFontDef;
                var h = el.hierarchy;
                for (var i = 0; i < h.childCount; i++)
                {
                    stack.Push(h.ElementAt(i));
                }
            }
            catch
            {
            }
        }
    }

    public void Dispose()
    {
        _gamepad.Release();
        try
        {
            if (_gameViewportChanged is not null)
                _gameViewport?.UnregisterCallback<GeometryChangedEvent>(_gameViewportChanged);
            _overlayRoot?.RemoveFromHierarchy();
        }
        catch
        {
        }

        _overlayRoot = null;
        _gameViewport = null;
        _attachedDoc = null;
    }
}
