using System.Text.RegularExpressions;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
using Fm27AiAssistant.Core.Localization;
using Fm27AiAssistant.Core.Models;
using Fm27AiAssistant.Core.Orchestration;
using Fm27AiAssistant.Plugin.Runtime;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using TextElement = UnityEngine.UIElements.TextElement;

namespace Fm27AiAssistant.Plugin.UI;

/// <summary>
/// Native in-game FM27 AI Assistant UI built directly with Unity UI Toolkit (VisualElement).
/// Supports Simplified Chinese, English, and Auto (following FM27's display language) with live switching,
/// draggable right-edge handle, and in-dialogue stage-aware recommended conversation cards.
/// </summary>
internal sealed class InGameAssistantUi
{
    private const string RootElementName = "fm27-ai-assistant-overlay";
    private const float DrawerCompactWidthPx = 540f;
    private const float DrawerWideWidthPx = 740f;
    private const float DrawerRightMarginPx = 8f;
    private const float TopSafeInsetPx = 54f;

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

    private readonly AssistantSession _session;

    private UIDocument? _attachedDoc;
    private VisualElement? _overlayRoot;
    private VisualElement? _drawer;
    private VisualElement? _edgeHandle;
    private Label? _edgeHandleLabel;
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
    private Button? _proposalsTabBtn;
    private Button? _memoryTabBtn;
    private Button? _settingsTabBtn;

    private VisualElement? _chatTabView;
    private VisualElement? _proposalsTabView;
    private VisualElement? _memoryTabView;
    private VisualElement? _settingsTabView;

    private ScrollView? _chatScroll;
    private VisualElement? _recommendationsBlock;
    private Label? _recommendationsHeader;
    private VisualElement? _recommendationsList;
    private Label? _chatThinkingLabel;
    private TextField? _chatInput;
    private Button? _sendButton;

    private Label? _proposalsHintLabel;
    private ScrollView? _proposalsScroll;

    private ScrollView? _memoryScroll;
    private TextField? _prefKeyField;
    private TextField? _prefValField;
    private Button? _savePrefButton;

    private TextField? _baseUrlField;
    private TextField? _modelField;
    private TextField? _apiKeyField;
    private TextField? _timeoutField;
    private TextField? _recommendedCountField;
    private Label? _settingsThinkingLabel;
    private Label? _settingsLanguageLabel;
    private Button? _saveSettingsBtn;
    private Button? _testConnBtn;
    private Button? _checkUpdateBtn;
    private Button? _applyUpdateBtn;
    private Label? _versionLabel;
    private Label? _settingsStatusLabel;
    private bool _updateAvailable;

    private string _settingsThinkingMode = "off";
    private string _chatThinkingMode = "off";
    private string _settingsLanguage = AssistantLanguage.Auto;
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
                return $"handle=({b.x:0},{b.y:0} {b.width:0}x{b.height:0}) drawer=({d.x:0},{d.y:0} {d.width:0}x{d.height:0}) fontApplied={_fontApplied} font={_resolvedFontName} lang={ActiveLanguageCode}";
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

    public void TickOnMainThread()
    {
        try
        {
            if (Input.GetKeyDown(KeyCode.F8))
            {
                ToggleDrawer();
            }
        }
        catch
        {
        }

        var now = Environment.TickCount64;
        if (now - _lastAttachCheckMs < 1500)
        {
            return;
        }

        _lastAttachCheckMs = now;
        EnsureAttached();
    }

    public void SetDrawerOpen(bool open)
    {
        EnsureAttached();
        _isOpen = open;
        if (_drawer is not null)
        {
            _drawer.style.display = _isOpen ? DisplayStyle.Flex : DisplayStyle.None;
        }

        UpdateEdgeHandlePlacement();

        if (_isOpen)
        {
            _ = RefreshContextAsync();
        }
    }

    public void ToggleDrawer() => SetDrawerOpen(!_isOpen);

    public void SwitchTab(string tab)
    {
        _activeTab = tab;
        if (_chatTabView is not null) _chatTabView.style.display = tab == "chat" ? DisplayStyle.Flex : DisplayStyle.None;
        if (_proposalsTabView is not null) _proposalsTabView.style.display = tab == "proposals" ? DisplayStyle.Flex : DisplayStyle.None;
        if (_memoryTabView is not null) _memoryTabView.style.display = tab == "memory" ? DisplayStyle.Flex : DisplayStyle.None;
        if (_settingsTabView is not null) _settingsTabView.style.display = tab == "settings" ? DisplayStyle.Flex : DisplayStyle.None;

        UpdateTabButtonStyles();

        if (tab == "settings")
        {
            PopulateSettingsFields();
        }
        else if (tab is "proposals" or "memory")
        {
            RenderProposals();
            RenderMemory();
        }
    }

    private void UpdateTabButtonStyles()
    {
        var activeBg = new Color(0.12f, 0.42f, 0.30f, 1f);
        var inactiveBg = new Color(0.14f, 0.18f, 0.25f, 1f);
        if (_chatTabBtn is not null) _chatTabBtn.style.backgroundColor = _activeTab == "chat" ? activeBg : inactiveBg;
        if (_proposalsTabBtn is not null) _proposalsTabBtn.style.backgroundColor = _activeTab == "proposals" ? activeBg : inactiveBg;
        if (_memoryTabBtn is not null) _memoryTabBtn.style.backgroundColor = _activeTab == "memory" ? activeBg : inactiveBg;
        if (_settingsTabBtn is not null) _settingsTabBtn.style.backgroundColor = _activeTab == "settings" ? activeBg : inactiveBg;
    }

    private float CurrentDrawerWidthPx()
    {
        var hostWidth = _attachedDoc?.rootVisualElement?.worldBound.width ?? 1280f;
        var target = _isWideDrawer ? DrawerWideWidthPx : DrawerCompactWidthPx;
        var maxSafe = hostWidth >= 640f ? Mathf.Max(440f, hostWidth * 0.64f) : target;
        return Mathf.Min(target, maxSafe);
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
            _hasUserSpoken = true;
            _lastLatencyMs = response.LatencyMs;
            if (response.ContextMetrics is not null) _lastContextMetrics = response.ContextMetrics;
            AppendChatBubble(T("玩家", "You"), userPrompt, isUser: true);
            var thinkLabel = AssistantConfig.FormatThinkingModeLabel(response.ThinkingModeUsed, IsEn);
            var sender = response.Success
                ? T($"AI 助教 ({response.ModelUsed} · 思考:{thinkLabel} · {response.LatencyMs}ms)",
                    $"AI Assistant ({response.ModelUsed} · Think:{thinkLabel} · {response.LatencyMs}ms)")
                : T("AI 助教 (离线保护)", "AI Assistant (Offline Fallback)");
            AppendChatBubble(sender, response.AssistantText, isUser: false, reasoningText: response.ReasoningContent, proposals: response.Proposals);
            UpdateContextStatsText();
            _ = RefreshContextAsync();
        });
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
        if (_edgeHandleLabel is not null)
        {
            _edgeHandleLabel.text = _isOpen
                ? T(">\n收\n起", ">\n×")
                : T("<\nA\nI\n助\n教", "<\nA\nI");
        }
    }

    private void EnsureAttached()
    {
        try
        {
            if (_overlayRoot is not null && _overlayRoot.panel is not null && _attachedDoc is not null && _attachedDoc.gameObject.activeInHierarchy)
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
                if (doc is null || !doc.gameObject.activeInHierarchy || doc.rootVisualElement is null || doc.rootVisualElement.panel is null)
                {
                    continue;
                }

                var rect = doc.rootVisualElement.worldBound;
                if (rect.width < 640 || rect.height < 360)
                {
                    continue;
                }

                var hasText = HasVisibleTextElement(doc.rootVisualElement);
                var score = (hasText ? 10000f : 0f) + doc.sortingOrder;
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

            var existing = bestDoc.rootVisualElement.Q<VisualElement>(RootElementName);
            existing?.RemoveFromHierarchy();

            _attachedDoc = bestDoc;
            BuildOverlay(bestDoc.rootVisualElement);
            _fontApplied = ResolveAndApplyCjkFont(_overlayRoot!);
            var bound = bestDoc.rootVisualElement.worldBound;
            Plugin.Log?.LogInfo($"[Fm27AiAssistant] Attached native UI Toolkit overlay to UIDocument '{bestDoc.name}' (sort={bestDoc.sortingOrder}, rect={bound.width:0}x{bound.height:0}, fontApplied={_fontApplied}, font={_resolvedFontName}).");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[Fm27AiAssistant] UI attach skipped: {ex.Message}");
        }
    }

    private void BuildOverlay(VisualElement hostRoot)
    {
        _overlayRoot = new VisualElement { name = RootElementName };
        _overlayRoot.pickingMode = PickingMode.Ignore;
        _overlayRoot.style.position = Position.Absolute;
        _overlayRoot.style.left = 0;
        _overlayRoot.style.top = 0;
        _overlayRoot.style.right = 0;
        _overlayRoot.style.bottom = 0;

        // Slim vertically draggable right-edge handle (never blocks top bar or Continue button)
        var hostHeight = hostRoot.worldBound.height;
        var savedTop = _session.GetConfig(redacted: true).HandleTopPx;
        var maxHandleTop = Mathf.Max(TopSafeInsetPx + 40f, (hostHeight >= 360f ? hostHeight : 760f) - 140f);
        _handleTopPx = savedTop >= TopSafeInsetPx
            ? Mathf.Clamp(savedTop, TopSafeInsetPx, maxHandleTop)
            : Mathf.Clamp((hostHeight >= 360f ? hostHeight : 760f) * 0.42f, TopSafeInsetPx + 20f, maxHandleTop);

        _edgeHandle = new VisualElement { name = "fm27-ai-edge-handle" };
        _edgeHandle.style.position = Position.Absolute;
        _edgeHandle.style.top = _handleTopPx;
        _edgeHandle.style.right = _isOpen ? CurrentDrawerWidthPx() + DrawerRightMarginPx : 0f;
        _edgeHandle.style.width = 28;
        _edgeHandle.style.height = 96;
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
        UpdateEdgeHandlePlacement();

        _edgeHandle.RegisterCallback<PointerDownEvent>((Action<PointerDownEvent>)(evt =>
        {
            if (evt.button != 0) return;
            _isDraggingHandle = true;
            _handleDragged = false;
            _dragStartPointerY = evt.position.y;
            _dragStartTop = _handleTopPx;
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
                var curHostHeight = _attachedDoc?.rootVisualElement?.worldBound.height ?? 760f;
                var limit = Mathf.Max(TopSafeInsetPx + 40f, curHostHeight - 140f);
                _handleTopPx = Mathf.Clamp(_dragStartTop + deltaY, TopSafeInsetPx, limit);
                _edgeHandle.style.top = _handleTopPx;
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

        _overlayRoot.Add(_edgeHandle);

        // Collapsible right-side drawer positioned cleanly below FM27's top bar
        var drawerHeight = hostHeight >= 500 ? Mathf.Clamp(hostHeight - (TopSafeInsetPx + 20f), 420f, 860f) : 620f;
        _drawer = new VisualElement();
        _drawer.style.position = Position.Absolute;
        _drawer.style.top = TopSafeInsetPx;
        _drawer.style.right = DrawerRightMarginPx;
        _drawer.style.height = drawerHeight;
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
        _chatTabBtn = CreateTabButton(string.Empty, () => SwitchTab("chat"));
        _proposalsTabBtn = CreateTabButton(string.Empty, () => SwitchTab("proposals"));
        _memoryTabBtn = CreateTabButton(string.Empty, () => SwitchTab("memory"));
        _settingsTabBtn = CreateTabButton(string.Empty, () => SwitchTab("settings"));
        tabs.Add(_chatTabBtn);
        tabs.Add(_proposalsTabBtn);
        tabs.Add(_memoryTabBtn);
        tabs.Add(_settingsTabBtn);
        _drawer.Add(tabs);

        _chatTabView = BuildChatTab();
        _proposalsTabView = BuildProposalsTab();
        _memoryTabView = BuildMemoryTab();
        _settingsTabView = BuildSettingsTab();

        _drawer.Add(_chatTabView);
        _drawer.Add(_proposalsTabView);
        _drawer.Add(_memoryTabView);
        _drawer.Add(_settingsTabView);

        _overlayRoot.Add(_drawer);
        hostRoot.Add(_overlayRoot);

        ApplyLocalizedLabels();
        SwitchTab(_activeTab);
    }

    private VisualElement BuildChatTab()
    {
        var panel = new VisualElement();
        panel.style.flexGrow = 1;
        panel.style.flexShrink = 1;
        panel.style.minHeight = 0;
        panel.style.overflow = Overflow.Hidden;
        panel.style.flexDirection = FlexDirection.Column;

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
        panel.Add(_chatScroll);

        // Stage-aware recommendations rendered INSIDE the dialogue area (_chatScroll)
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
        _chatInput.style.flexShrink = 1;
        _chatInput.style.minHeight = 32;
        _chatInput.style.marginRight = 6;
        GuardTextFieldInput(_chatInput, onEnter: () => SendCurrentChat("auto"));
        inputRow.Add(_chatInput);

        _sendButton = CreateSmallButton(string.Empty, () => SendCurrentChat("auto"), new Color(0.13f, 0.45f, 0.30f, 1f));
        _sendButton.style.minHeight = 30;
        _sendButton.style.minWidth = 58;
        _sendButton.style.marginRight = 0;
        inputRow.Add(_sendButton);
        panel.Add(inputRow);

        AppendChatBubble(
            T("系统", "System"),
            T("已接入 FM27 实机上下文。你可以直接点击下方推荐对话，或输入任何战术/阵容/训练问题；所有游戏修改均会先预览并经你确认后再应用。",
              "Connected to live FM27 context. Click any suggested conversation below or type your own question; every in-game change is previewed and confirmed before applying."),
            isUser: false);
        RenderRecommendations();
        return panel;
    }

    private VisualElement BuildProposalsTab()
    {
        var panel = new VisualElement();
        panel.style.flexGrow = 1;
        panel.style.flexShrink = 1;
        panel.style.minHeight = 0;
        panel.style.overflow = Overflow.Hidden;
        panel.style.flexDirection = FlexDirection.Column;

        _proposalsHintLabel = new Label();
        _proposalsHintLabel.style.color = new Color(0.75f, 0.80f, 0.88f, 1f);
        _proposalsHintLabel.style.fontSize = 11;
        _proposalsHintLabel.style.whiteSpace = WhiteSpace.Normal;
        _proposalsHintLabel.style.flexShrink = 0;
        _proposalsHintLabel.style.marginBottom = 6;
        panel.Add(_proposalsHintLabel);

        _proposalsScroll = new ScrollView(ScrollViewMode.Vertical);
        _proposalsScroll.style.flexGrow = 1;
        _proposalsScroll.style.flexShrink = 1;
        _proposalsScroll.style.minHeight = 0;
        _proposalsScroll.style.overflow = Overflow.Hidden;
        StyleSlimScrollView(_proposalsScroll);
        panel.Add(_proposalsScroll);
        return panel;
    }

    private VisualElement BuildMemoryTab()
    {
        var panel = new VisualElement();
        panel.style.flexGrow = 1;
        panel.style.flexShrink = 1;
        panel.style.minHeight = 0;
        panel.style.overflow = Overflow.Hidden;
        panel.style.flexDirection = FlexDirection.Column;

        var prefRow = new VisualElement();
        prefRow.style.flexDirection = FlexDirection.Row;
        prefRow.style.flexShrink = 0;
        prefRow.style.marginBottom = 6;

        _prefKeyField = new TextField(T("偏好项", "Key")) { value = T("战术偏好", "Tactical Preference") };
        _prefKeyField.style.flexGrow = 1;
        GuardTextFieldInput(_prefKeyField, null);

        _prefValField = new TextField(T("内容", "Value")) { value = T("领先65分钟后优先稳守降逼抢", "Ease off pressing after 65' when leading") };
        _prefValField.style.flexGrow = 1;
        GuardTextFieldInput(_prefValField, null);

        _savePrefButton = CreateSmallButton(string.Empty, () =>
        {
            var k = _prefKeyField?.value?.Trim() ?? string.Empty;
            var v = _prefValField?.value?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(k) || string.IsNullOrWhiteSpace(v))
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                await _session.SetPreferenceAsync(k, v);
                await RefreshContextAsync();
            });
        }, new Color(0.13f, 0.45f, 0.30f, 1f));

        prefRow.Add(_prefKeyField);
        prefRow.Add(_prefValField);
        prefRow.Add(_savePrefButton);
        panel.Add(prefRow);

        _memoryScroll = new ScrollView(ScrollViewMode.Vertical);
        _memoryScroll.style.flexGrow = 1;
        _memoryScroll.style.flexShrink = 1;
        _memoryScroll.style.minHeight = 0;
        _memoryScroll.style.overflow = Overflow.Hidden;
        StyleSlimScrollView(_memoryScroll);
        panel.Add(_memoryScroll);
        return panel;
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
        _apiKeyField = new TextField { isPasswordField = true, maskChar = '*' };
        _timeoutField = new TextField();
        _recommendedCountField = new TextField();

        GuardTextFieldInput(_baseUrlField, null);
        GuardTextFieldInput(_modelField, null);
        GuardTextFieldInput(_apiKeyField, null);
        GuardTextFieldInput(_timeoutField, null);
        GuardTextFieldInput(_recommendedCountField, null);

        panel.Add(_baseUrlField);
        panel.Add(_modelField);
        panel.Add(_apiKeyField);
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

        var btnRow = new VisualElement();
        btnRow.style.flexDirection = FlexDirection.Row;
        btnRow.style.marginTop = 10;
        _saveSettingsBtn = CreateSmallButton(string.Empty, SaveSettingsFromUi, new Color(0.13f, 0.45f, 0.30f, 1f));
        _testConnBtn = CreateSmallButton(string.Empty, () => _ = TestConnectionAsync(), new Color(0.18f, 0.32f, 0.52f, 1f));
        btnRow.Add(_saveSettingsBtn);
        btnRow.Add(_testConnBtn);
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

        if (_chatTabBtn is not null) _chatTabBtn.text = T("对话", "Chat");
        if (_proposalsTabBtn is not null) _proposalsTabBtn.text = T("预览与确认", "Confirm");
        if (_memoryTabBtn is not null) _memoryTabBtn.text = T("存档记忆", "Memory");
        if (_settingsTabBtn is not null) _settingsTabBtn.text = T("模型设置", "Settings");

        if (_chatThinkingLabel is not null) _chatThinkingLabel.text = T("思考模式：", "Thinking:");
        if (_sendButton is not null) _sendButton.text = T("发送", "Send");

        if (_proposalsHintLabel is not null)
        {
            _proposalsHintLabel.text = T(
                "所有赛前、临场和训练修改均先预览前后对比，经你点击「确认应用」后再写入并回读 FM27 实际状态。",
                "Every pre-match, live-match, and training edit is previewed first. Changes are only applied after you click Confirm & Apply and are verified by live readback.");
        }

        if (_prefKeyField is not null) _prefKeyField.label = T("偏好项", "Key");
        if (_prefValField is not null) _prefValField.label = T("内容", "Value");
        if (_savePrefButton is not null) _savePrefButton.text = T("保存", "Save");

        if (_baseUrlField is not null) _baseUrlField.label = T("API 地址 (OpenAI 兼容)", "API Base URL (OpenAI)");
        if (_modelField is not null) _modelField.label = T("模型 ID", "Model ID");
        if (_apiKeyField is not null) _apiKeyField.label = "API Key";
        if (_timeoutField is not null) _timeoutField.label = T("超时秒数", "Timeout (s)");
        if (_recommendedCountField is not null) _recommendedCountField.label = T("推荐对话数量 (0-8)", "Suggested Prompts (0-8)");
        if (_settingsThinkingLabel is not null) _settingsThinkingLabel.text = T("默认思考模式：", "Default Thinking:");
        if (_settingsLanguageLabel is not null) _settingsLanguageLabel.text = T("界面语言：", "Language:");
        if (_saveSettingsBtn is not null) _saveSettingsBtn.text = T("保存配置", "Save Settings");
        if (_testConnBtn is not null) _testConnBtn.text = T("测试连接", "Test Connection");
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
        }

        foreach (var (code, zh, en) in LanguageOptions)
        {
            if (_languageButtons.TryGetValue(code, out var lb)) lb.text = IsEn ? en : zh;
        }

        UpdateThinkingButtonStyles(_chatThinkingButtons, _chatThinkingMode);
        UpdateThinkingButtonStyles(_settingsThinkingButtons, _settingsThinkingMode);
        UpdateLanguageButtonStyles();
        UpdateContextBadgeText();
        RenderRecommendations();
        RenderProposals();
        RenderMemory();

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
        UpdateThinkingButtonStyles(_settingsThinkingButtons, _settingsThinkingMode);
        UpdateLanguageButtonStyles();
    }

    private void SaveSettingsFromUi()
    {
        var existing = _session.GetConfig(redacted: false);
        var updated = existing.Clone();
        updated.BaseUrl = _baseUrlField?.value?.Trim() ?? existing.BaseUrl;
        updated.Model = _modelField?.value?.Trim() ?? existing.Model;
        updated.ApiKey = _apiKeyField?.value?.Trim() ?? string.Empty;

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

        var errs = _session.UpdateConfig(updated);
        if (errs.Count == 0)
        {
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

    private async Task TestConnectionAsync()
    {
        SetBanner(T("正在测试模型接口连接...", "Testing model API connection..."));
        var result = await Task.Run(() => _session.TestConnectionAsync());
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

    private void SendCurrentChat(string topicHint)
    {
        var text = _chatInput?.value?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text) || _isBusy)
        {
            return;
        }

        if (_chatInput is not null)
        {
            _chatInput.value = string.Empty;
        }

        TriggerChatPrompt(topicHint, text);
    }

    private void TriggerChatPrompt(string topicHint, string prompt)
    {
        if (_isBusy)
        {
            return;
        }

        _isBusy = true;
        _hasUserSpoken = true;
        var selectedThinkingMode = _chatThinkingMode;
        AppendChatBubble(T("玩家", "You"), prompt, isUser: true);
        SetBanner(T(
            $"正在请求模型建议（思考：{AssistantConfig.FormatThinkingModeLabel(selectedThinkingMode, false)}，比赛与界面保持可操作）...",
            $"Requesting advice (Thinking: {AssistantConfig.FormatThinkingModeLabel(selectedThinkingMode, true)}; FM27 stays responsive)..."));

        // Insert a live streaming / thinking indicator card immediately so the user sees live progress & reasoning.
        var (liveCard, liveHeader, liveReasonLbl, liveBodyLbl) = CreateLiveStreamingCard(selectedThinkingMode);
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
                    onStreamProgress: (reasoningSoFar, contentSoFar) =>
                    {
                        MainThreadDispatcher.Post(() =>
                        {
                            if (finished) return;
                            if (!string.IsNullOrEmpty(reasoningSoFar))
                            {
                                hasStreamedText = true;
                                liveReasonLbl.style.display = DisplayStyle.Flex;
                                var preview = reasoningSoFar.Length > 900 ? "…" + reasoningSoFar[^900..] : reasoningSoFar;
                                liveReasonLbl.text = T($"💭 思考过程：\n{preview}", $"💭 Reasoning:\n{preview}");
                            }

                            if (!string.IsNullOrEmpty(contentSoFar))
                            {
                                hasStreamedText = true;
                                liveBodyLbl.style.display = DisplayStyle.Flex;
                                var cleanPreview = Regex.Replace(contentSoFar, @"```fm27-proposals[\s\S]*$", T("\n[正在整理可确认提案...]", "\n[Preparing action proposal...]"), RegexOptions.IgnoreCase);
                                liveBodyLbl.text = cleanPreview;
                            }

                            ScrollChatToBottom();
                        });
                    });

                MainThreadDispatcher.Post(() =>
                {
                    finished = true;
                    timerItem?.Pause();
                    liveCard.RemoveFromHierarchy();
                    _isBusy = false;
                    _lastLatencyMs = response.LatencyMs;
                    if (response.ContextMetrics is not null) _lastContextMetrics = response.ContextMetrics;
                    var thinkLabel = AssistantConfig.FormatThinkingModeLabel(response.ThinkingModeUsed, IsEn);
                    var sender = response.Success
                        ? T($"AI 助教 ({response.ModelUsed} · 思考:{thinkLabel} · {response.LatencyMs}ms)",
                            $"AI Assistant ({response.ModelUsed} · Think:{thinkLabel} · {response.LatencyMs}ms)")
                        : T("AI 助教 (离线保护)", "AI Assistant (Offline Fallback)");
                    AppendChatBubble(sender, response.AssistantText, isUser: false, reasoningText: response.ReasoningContent, proposals: response.Proposals);
                    UpdateContextStatsText();

                    if (response.Proposals.Count > 0)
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
                _lastSnapshot = snap;
                _lastMemory = mem;
                var nowEn = _session.ResolveIsEnglish(_lastSnapshot);

                if (prevEn != nowEn)
                {
                    ApplyLocalizedLabels();
                }
                else
                {
                    UpdateContextBadgeText();
                    RenderRecommendations();
                    RenderProposals();
                    RenderMemory();
                }
            });
        }
        catch (Exception ex)
        {
            MainThreadDispatcher.Post(() => SetBanner(T($"刷新上下文失败：{ex.Message}", $"Context refresh failed: {ex.Message}")));
        }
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
        var pendingCount = _lastMemory?.PendingProposals.Count ?? 0;
        var matchStr = snap.Match.IsDuringMatch
            ? T($"比赛中 {snap.Match.HomeTeam} {snap.Match.HomeScore}-{snap.Match.AwayScore} {snap.Match.AwayTeam} ({snap.Match.Minute}')",
                $"Live {snap.Match.HomeTeam} {snap.Match.HomeScore}-{snap.Match.AwayScore} {snap.Match.AwayTeam} ({snap.Match.Minute}')")
            : T($"状态:{snap.ContinueFlowState}", $"State:{snap.ContinueFlowState}");
        var latStr = _lastLatencyMs > 0 ? $" | {_lastLatencyMs}ms" : string.Empty;
        var clubLabel = snap.Save.IsLoaded ? snap.Save.ClubName : T("未加载存档", "No save loaded");
        _contextBadge.text = T(
            $"{clubLabel} | {snap.CurrentDate} | {matchStr} | 待确认:{pendingCount}{latStr}",
            $"{clubLabel} | {snap.CurrentDate} | {matchStr} | Pending:{pendingCount}{latStr}");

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

    /// <summary>
    /// Renders clickable stage-based recommended conversation cards directly INSIDE _chatScroll.
    /// </summary>
    private void RenderRecommendations()
    {
        if (_chatScroll is null || _recommendationsBlock is null || _recommendationsHeader is null || _recommendationsList is null)
        {
            return;
        }

        var snapshot = _lastSnapshot ?? new GameSnapshot();
        var recSet = _session.GetRecommendationsFromCached(snapshot, _lastMemory);

        // Always keep the recommendation card block positioned cleanly at the bottom of the chat stream.
        if (_recommendationsBlock.parent is not null)
        {
            _recommendationsBlock.RemoveFromHierarchy();
        }

        if (recSet.Prompts.Count == 0)
        {
            return;
        }

        _recommendationsHeader.text = _hasUserSpoken
            ? T($"继续聊聊 · {recSet.StageLabel}（点击直接发送）", $"Suggested Next · {recSet.StageLabel} (click to ask)")
            : T($"推荐对话 · {recSet.StageLabel}（点击直接开始）", $"Suggested Prompts · {recSet.StageLabel} (click to start)");

        _recommendationsList.Clear();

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

        _chatScroll.Add(_recommendationsBlock);
        ApplyFontRecursive(_recommendationsBlock);
    }

    private void RenderProposals()
    {
        if (_proposalsScroll is null)
        {
            return;
        }

        _proposalsScroll.Clear();

        if (_lastSnapshot?.Match.IsDuringMatch == true && _lastSnapshot.Match.AvailableTeamTweaks.Count > 0)
        {
            var quickBox = new VisualElement();
            quickBox.style.marginBottom = 8;
            quickBox.style.paddingBottom = 6;
            quickBox.style.borderBottomWidth = 1;
            quickBox.style.borderBottomColor = new Color(0.22f, 0.28f, 0.36f, 1f);

            var quickTitle = new Label(T("临场快捷微调预览（生成待确认提案）：", "Quick Live Tweak Preview (stages a confirmable proposal):"));
            quickTitle.style.color = new Color(0.75f, 0.90f, 0.80f, 1f);
            quickTitle.style.fontSize = 11;
            quickBox.Add(quickTitle);

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            foreach (var tw in _lastSnapshot.Match.AvailableTeamTweaks.Take(6))
            {
                var isActive = _lastSnapshot.Match.ActiveTeamTweaks.Contains(tw.TweakId, StringComparer.OrdinalIgnoreCase);
                var label = isActive
                    ? T($"取消 {tw.DisplayName}", $"Cancel {tw.DisplayName}")
                    : T($"预览 {tw.DisplayName}", $"Preview {tw.DisplayName}");
                var captured = tw;
                var capturedOff = isActive;
                row.Add(CreateSmallButton(label, () =>
                {
                    if (_lastSnapshot is null) return;
                    var prop = LiveMatchAnalyzer.BuildTweakProposal(
                        _lastSnapshot,
                        captured.TweakId,
                        turnOff: capturedOff,
                        rationale: capturedOff
                            ? T("玩家主动请求停用该临场微调。", "Player requested to disable this live tweak.")
                            : T("玩家从比赛日面板发起临场微调预览。", "Player staged a live tweak preview from matchday UI."));
                    _ = Task.Run(async () =>
                    {
                        await _session.StageProposalAsync(prop);
                        await RefreshContextAsync();
                    });
                }, isActive ? new Color(0.45f, 0.25f, 0.16f, 1f) : new Color(0.16f, 0.30f, 0.42f, 1f)));
            }

            quickBox.Add(row);
            _proposalsScroll.Add(quickBox);
        }

        var proposals = _lastMemory?.PendingProposals ?? new List<ActionProposal>();
        if (proposals.Count == 0)
        {
            var empty = new Label(T("当前存档暂无待确认的修改提案。", "No pending action proposals for this save branch."));
            empty.style.color = new Color(0.62f, 0.68f, 0.76f, 1f);
            empty.style.fontSize = 12;
            _proposalsScroll.Add(empty);
            ApplyFontRecursive(_proposalsScroll);
            return;
        }

        foreach (var proposal in proposals)
        {
            var card = new VisualElement();
            card.style.backgroundColor = new Color(0.12f, 0.15f, 0.21f, 0.95f);
            card.style.paddingLeft = 8;
            card.style.paddingRight = 8;
            card.style.paddingTop = 6;
            card.style.paddingBottom = 6;
            card.style.marginBottom = 8;
            card.style.borderTopLeftRadius = 6;
            card.style.borderTopRightRadius = 6;
            card.style.borderBottomLeftRadius = 6;
            card.style.borderBottomRightRadius = 6;

            var header = new Label($"[{proposal.Category}] {proposal.Title} ({proposal.Status})");
            header.style.color = Color.white;
            header.style.fontSize = 13;
            header.style.unityFontStyleAndWeight = FontStyle.Bold;
            header.style.whiteSpace = WhiteSpace.Normal;
            card.Add(header);

            if (!string.IsNullOrWhiteSpace(proposal.Rationale))
            {
                var rat = new Label(T($"理由：{proposal.Rationale}", $"Rationale: {proposal.Rationale}"));
                rat.style.color = new Color(0.80f, 0.85f, 0.92f, 1f);
                rat.style.fontSize = 11;
                rat.style.whiteSpace = WhiteSpace.Normal;
                card.Add(rat);
            }

            foreach (var step in proposal.Steps)
            {
                var diff = new Label(T(
                    $"• {step.Title} | 当前：{step.Diff.Before} -> 拟改：{step.Diff.After}",
                    $"- {step.Title} | Now: {step.Diff.Before} -> Proposed: {step.Diff.After}"));
                diff.style.color = new Color(0.68f, 0.92f, 0.78f, 1f);
                diff.style.fontSize = 11;
                diff.style.whiteSpace = WhiteSpace.Normal;
                card.Add(diff);
            }

            foreach (var warn in proposal.PreApplyWarnings)
            {
                var w = new Label($"! {warn}");
                w.style.color = new Color(0.98f, 0.78f, 0.35f, 1f);
                w.style.fontSize = 11;
                w.style.whiteSpace = WhiteSpace.Normal;
                card.Add(w);
            }

            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.marginTop = 6;

            var pid = proposal.ProposalId;
            actions.Add(CreateSmallButton(T("确认应用", "Confirm & Apply"), () => ConfirmProposalFromUi(pid), new Color(0.12f, 0.48f, 0.28f, 1f)));
            actions.Add(CreateSmallButton(T("回读核对", "Recheck"), () => RecheckProposalFromUi(pid), new Color(0.45f, 0.36f, 0.14f, 1f)));
            actions.Add(CreateSmallButton(T("取消", "Cancel"), () =>
            {
                _ = Task.Run(async () =>
                {
                    await _session.CancelProposalAsync(pid);
                    await RefreshContextAsync();
                });
            }, new Color(0.30f, 0.20f, 0.22f, 1f)));

            card.Add(actions);
            _proposalsScroll.Add(card);
        }

        ApplyFontRecursive(_proposalsScroll);
    }

    private void ConfirmProposalFromUi(string proposalId)
    {
        SetBanner(T("正在核对实机状态并应用变更...", "Checking live state and applying changes..."));
        _ = Task.Run(async () =>
        {
            var res = await _session.ConfirmProposalAsync(proposalId);
            MainThreadDispatcher.Post(() =>
            {
                SetBanner($"[{res.OverallStatus}] {res.Summary}");
                AppendChatBubble(T("应用回读", "Apply Readback"), $"[{res.OverallStatus}] {res.Summary}", isUser: false);
                _ = RefreshContextAsync();
            });
        });
    }

    private void RecheckProposalFromUi(string proposalId)
    {
        SetBanner(T("正在回读 FM27 实际状态...", "Reading back live FM27 state..."));
        _ = Task.Run(async () =>
        {
            var res = await _session.RecheckProposalAsync(proposalId);
            MainThreadDispatcher.Post(() =>
            {
                SetBanner($"[{T("回读", "Readback")}:{res.OverallStatus}] {res.Summary}");
                _ = RefreshContextAsync();
            });
        });
    }

    private void RenderMemory()
    {
        if (_memoryScroll is null || _lastMemory is null)
        {
            return;
        }

        _memoryScroll.Clear();
        AddMemoryLine(
            T($"存档分支 Key：{_lastMemory.SaveBranchKey}（俱乐部：{_lastMemory.Identity.ClubName}，文件：{_lastMemory.Identity.SaveFileName}）",
              $"Save Branch Key: {_lastMemory.SaveBranchKey} (Club: {_lastMemory.Identity.ClubName}, File: {_lastMemory.Identity.SaveFileName})"),
            bold: true);

        AddMemoryLine(T($"— 执教偏好（{_lastMemory.Preferences.Count}）—", $"-- Coaching Preferences ({_lastMemory.Preferences.Count}) --"), bold: true);
        foreach (var p in _lastMemory.Preferences)
        {
            AddMemoryLine($"- {p.Key} = {p.Value}");
        }

        AddMemoryLine(T($"— 已应用操作与回读（{_lastMemory.AppliedActions.Count}）—", $"-- Applied Actions & Readbacks ({_lastMemory.AppliedActions.Count}) --"), bold: true);
        foreach (var a in _lastMemory.AppliedActions.TakeLast(10).Reverse())
        {
            var minText = a.MatchMinute.HasValue ? $" {a.MatchMinute}'" : string.Empty;
            AddMemoryLine($"- [{a.GameDate}{minText}] {a.Title} -> {a.Status} ({a.ReadbackSummary})");
        }

        AddMemoryLine(T($"— 青训 / 外租 / 续约跟踪（{_lastMemory.DevelopmentWatchlist.Count}）—", $"-- Youth / Loan / Contract Watchlist ({_lastMemory.DevelopmentWatchlist.Count}) --"), bold: true);
        foreach (var w in _lastMemory.DevelopmentWatchlist.TakeLast(12))
        {
            AddMemoryLine($"- [{w.Category}] {w.PlayerName}: {w.StatusSummary} | {w.RecommendedAction}");
        }

        if (!string.IsNullOrWhiteSpace(_lastMemory.RollingSummary))
        {
            AddMemoryLine(T($"— 当前对话压缩摘要（已压缩 {_lastMemory.RollingSummaryTurnCount} 轮）—", $"-- Active Rolling Summary ({_lastMemory.RollingSummaryTurnCount} condensed turns) --"), bold: true);
            AddMemoryLine(_lastMemory.RollingSummary.Trim());
        }
    }

    private void AddMemoryLine(string text, bool bold = false)
    {
        if (_memoryScroll is null) return;
        var lbl = new Label(text);
        lbl.style.color = bold ? new Color(0.85f, 0.94f, 0.98f, 1f) : new Color(0.75f, 0.80f, 0.88f, 1f);
        lbl.style.fontSize = 11;
        lbl.style.whiteSpace = WhiteSpace.Normal;
        lbl.style.marginBottom = 3;
        if (bold) lbl.style.unityFontStyleAndWeight = FontStyle.Bold;
        if (_fontApplied && _resolvedFontDef is not null) lbl.style.unityFontDefinition = _resolvedFontDef;
        _memoryScroll.Add(lbl);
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
        if (_chatScroll is null) return;
        _chatScroll.Clear();
        _hasUserSpoken = false;
        AppendChatBubble(
            T("系统", "System"),
            T("已开启新对话窗口（本存档的执教偏好、已确认方案与青训/合同跟踪均已保留）。你可以直接点击下方推荐对话或输入新问题。",
              "New conversation started (preferences, confirmed plans & watchlist are preserved). Click a suggested prompt or ask a new question."),
            isUser: false);
        RenderRecommendations();
    }

    private (VisualElement Card, Label Header, Label ReasonLabel, Label BodyLabel) CreateLiveStreamingCard(string thinkingMode)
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

        return (card, header, reasonLbl, bodyLbl);
    }

    private void InsertIntoChatStream(VisualElement element)
    {
        if (_chatScroll is null) return;
        if (_recommendationsBlock is not null && _recommendationsBlock.parent == _chatScroll.contentContainer)
        {
            var recIndex = _chatScroll.contentContainer.IndexOf(_recommendationsBlock);
            if (recIndex >= 0)
            {
                _chatScroll.Insert(recIndex, element);
            }
            else
            {
                _chatScroll.Add(element);
            }
        }
        else
        {
            _chatScroll.Add(element);
        }

        ApplyFontRecursive(element);
    }

    private void ScrollChatToBottom()
    {
        if (_chatScroll is null) return;
        void DoScroll()
        {
            try
            {
                var scroller = _chatScroll.verticalScroller;
                if (scroller is not null)
                {
                    scroller.value = scroller.highValue;
                }

                _chatScroll.scrollOffset = new Vector2(0f, Math.Max(0f, _chatScroll.contentContainer.layout.height));
            }
            catch { }
        }

        DoScroll();
        _chatScroll.schedule.Execute((Action)DoScroll).ExecuteLater(50);
        _chatScroll.schedule.Execute((Action)DoScroll).ExecuteLater(160);
    }

    private void AppendChatBubble(
        string sender,
        string text,
        bool isUser,
        string? reasoningText = null,
        IReadOnlyList<ActionProposal>? proposals = null)
    {
        if (_chatScroll is null)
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
            RenderMarkdownInto(box, text);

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
            resultLbl.text = $"[{res.OverallStatus}] {res.Summary}";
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
            }
            else
            {
                statusLbl.text = res.OverallStatus == VerificationStatus.Stale
                    ? T("已过期", "Stale")
                    : T("未应用", res.OverallStatus.ToString());
                statusLbl.style.color = new Color(0.98f, 0.56f, 0.45f, 1f);
                if (confirmBtn is not null) confirmBtn.SetEnabled(true);
            }

            SetBanner($"[{res.OverallStatus}] {res.Summary}");
            ApplyFontRecursive(card);
            ScrollChatToBottom();
        }

        confirmBtn = CreateSmallButton(T("✓ 确认并应用", "✓ Confirm & Apply"), () =>
        {
            if (inFlight) return;
            inFlight = true;
            confirmBtn?.SetEnabled(false);
            statusLbl.text = T("应用中...", "Applying...");
            statusLbl.style.color = new Color(0.98f, 0.86f, 0.45f, 1f);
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

        // Strip raw fm27-proposals JSON fenced blocks from visible chat and show a clean clickable badge instead.
        var hasProposalBlock = false;
        var cleaned = Regex.Replace(
            rawText,
            @"```fm27-proposals\s*[\s\S]*?```",
            _ =>
            {
                hasProposalBlock = true;
                return string.Empty;
            },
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

        if (hasProposalBlock)
        {
            var chip = CreateSmallButton(
                T("✓ 已生成待确认提案 — 点此前往「预览与确认」", "✓ Action proposal staged — open Confirm tab"),
                () => SwitchTab("proposals"),
                new Color(0.11f, 0.42f, 0.27f, 0.95f));
            chip.style.marginTop = 6;
            chip.style.marginRight = 0;
            chip.style.paddingTop = 6;
            chip.style.paddingBottom = 6;
            chip.style.fontSize = 12;
            container.Add(chip);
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
        btn.style.flexGrow = 1;
        btn.style.flexShrink = 0;
        btn.style.minHeight = 28;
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

    private static void GuardTextFieldInput(TextField field, Action? onEnter)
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

        // 1. TrickleDown: ONLY intercept Enter so normal typing keys flow down into Unity's inner TextElement!
        if (onEnter is not null)
        {
            field.RegisterCallback<KeyDownEvent>((Action<KeyDownEvent>)(evt =>
            {
                if (evt.keyCode is KeyCode.Return or KeyCode.KeypadEnter || evt.character is '\n' or '\r')
                {
                    evt.StopImmediatePropagation();
                    evt.PreventDefault();
                    onEnter();
                }
            }), TrickleDown.TrickleDown);
        }

        // 2. BubbleUp (default): AFTER TextField handles typing, stop propagation so keys never leak to FM27 hotkeys (e.g. Space).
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
        try
        {
            _overlayRoot?.RemoveFromHierarchy();
        }
        catch
        {
        }

        _overlayRoot = null;
        _attachedDoc = null;
    }
}
