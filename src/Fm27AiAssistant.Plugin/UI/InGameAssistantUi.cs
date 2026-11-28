using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Domain;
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
/// Inherits FM27's active CJK font definition so Simplified Chinese renders crisply inside the game.
/// </summary>
internal sealed class InGameAssistantUi
{
    private const string RootElementName = "fm27-ai-assistant-overlay";

    private readonly AssistantSession _session;

    private UIDocument? _attachedDoc;
    private VisualElement? _overlayRoot;
    private VisualElement? _drawer;
    private VisualElement? _edgeHandle;
    private Label? _edgeHandleLabel;
    private Label? _contextBadge;
    private Label? _statusBanner;
    private float _handleTopPx = -1f;
    private bool _isDraggingHandle;
    private bool _handleDragged;
    private float _dragStartPointerY;
    private float _dragStartTop;
    private const float DrawerWidthPx = 460f;
    private const float DrawerRightMarginPx = 8f;
    private const float TopSafeInsetPx = 54f;

    private VisualElement? _chatTabView;
    private VisualElement? _proposalsTabView;
    private VisualElement? _memoryTabView;
    private VisualElement? _settingsTabView;

    private ScrollView? _chatScroll;
    private VisualElement? _recommendationsContainer;
    private Label? _recommendationsHeader;
    private VisualElement? _recommendationsButtons;
    private TextField? _chatInput;
    private Button? _sendButton;

    private ScrollView? _proposalsScroll;
    private ScrollView? _memoryScroll;
    private TextField? _prefKeyField;
    private TextField? _prefValField;

    private TextField? _baseUrlField;
    private TextField? _modelField;
    private TextField? _apiKeyField;
    private TextField? _timeoutField;
    private TextField? _recommendedCountField;
    private Label? _settingsStatusLabel;

    private string _settingsThinkingMode = "off";
    private string _chatThinkingMode = "off";
    private readonly Dictionary<string, Button> _settingsThinkingButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _chatThinkingButtons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly (string Mode, string Label)[] ThinkingModeOptions =
    {
        ("off", "关闭"),
        ("low", "低"),
        ("high", "高"),
        ("max", "极高")
    };

    private bool _isOpen;
    private bool _isBusy;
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
    public string OverlayRectSummary
    {
        get
        {
            if (_edgeHandle is null || _drawer is null) return "none";
            try
            {
                var b = _edgeHandle.worldBound;
                var d = _drawer.worldBound;
                return $"handle=({b.x:0},{b.y:0} {b.width:0}x{b.height:0}) drawer=({d.x:0},{d.y:0} {d.width:0}x{d.height:0}) fontApplied={_fontApplied} font={_resolvedFontName}";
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
        // F8 shortcut toggles the native in-game panel cleanly.
        try
        {
            if (Input.GetKeyDown(KeyCode.F8))
            {
                ToggleDrawer();
            }
        }
        catch
        {
            // Ignore if legacy input is unavailable during scene transition.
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

    private void UpdateEdgeHandlePlacement()
    {
        if (_edgeHandle is null)
        {
            return;
        }

        _edgeHandle.style.right = _isOpen ? DrawerWidthPx + DrawerRightMarginPx : 0f;
        if (_edgeHandleLabel is not null)
        {
            _edgeHandleLabel.text = _isOpen ? ">\n收\n起" : "<\nA\nI\n助\n教";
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

    public void NotifyExternalTurnCompleted(string userPrompt, AssistantTurnResponse response)
    {
        MainThreadDispatcher.Post(() =>
        {
            _lastLatencyMs = response.LatencyMs;
            AppendChatBubble("玩家", userPrompt, isUser: true);
            AppendChatBubble(
                response.Success ? $"AI 助教 ({response.ModelUsed} · {response.LatencyMs}ms)" : "AI 助教 (离线降级)",
                response.AssistantText,
                isUser: false);
            _ = RefreshContextAsync();
        });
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
                // Skip 0-height helper documents (e.g., VirtualMouseSubsystem 1680x0).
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

            // Avoid duplicating if already present.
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

        // Slim collapsible right-edge vertical handle: never blocks top bar, Continue button, or match header.
        // Supports vertical drag-to-reposition along the right edge and click-to-toggle (plus F8 hotkey).
        var hostHeight = hostRoot.worldBound.height;
        var savedTop = _session.GetConfig(redacted: true).HandleTopPx;
        var maxHandleTop = Mathf.Max(TopSafeInsetPx + 40f, (hostHeight >= 360f ? hostHeight : 760f) - 140f);
        _handleTopPx = savedTop >= TopSafeInsetPx
            ? Mathf.Clamp(savedTop, TopSafeInsetPx, maxHandleTop)
            : Mathf.Clamp((hostHeight >= 360f ? hostHeight : 760f) * 0.42f, TopSafeInsetPx + 20f, maxHandleTop);

        _edgeHandle = new VisualElement { name = "fm27-ai-edge-handle" };
        _edgeHandle.style.position = Position.Absolute;
        _edgeHandle.style.top = _handleTopPx;
        _edgeHandle.style.right = _isOpen ? DrawerWidthPx + DrawerRightMarginPx : 0f;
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

        _edgeHandleLabel = new Label(_isOpen ? ">\n收\n起" : "<\nA\nI\n助\n教");
        _edgeHandleLabel.style.color = Color.white;
        _edgeHandleLabel.style.fontSize = 11;
        _edgeHandleLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
        _edgeHandleLabel.pickingMode = PickingMode.Ignore;
        _edgeHandle.Add(_edgeHandleLabel);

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

        // Collapsible right-side drawer positioned cleanly below FM27's top bar (top >= 54px)
        var drawerHeight = hostHeight >= 500 ? Mathf.Clamp(hostHeight - (TopSafeInsetPx + 20f), 420f, 860f) : 620f;
        _drawer = new VisualElement();
        _drawer.style.position = Position.Absolute;
        _drawer.style.top = TopSafeInsetPx;
        _drawer.style.right = DrawerRightMarginPx;
        _drawer.style.height = drawerHeight;
        _drawer.style.width = DrawerWidthPx;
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
        header.style.marginBottom = 6;

        var title = new Label("FM27 AI 助教");
        title.style.color = new Color(0.95f, 0.97f, 1f, 1f);
        title.style.fontSize = 16;
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        header.Add(title);

        var headerActions = new VisualElement();
        headerActions.style.flexDirection = FlexDirection.Row;
        headerActions.Add(CreateSmallButton("刷新状态", () => _ = RefreshContextAsync(), new Color(0.18f, 0.24f, 0.34f, 1f)));
        headerActions.Add(CreateSmallButton("关闭", () => SetDrawerOpen(false), new Color(0.32f, 0.16f, 0.18f, 1f)));
        header.Add(headerActions);
        _drawer.Add(header);

        // Context badge
        _contextBadge = new Label("正在读取 FM27 存档与比赛状态...");
        _contextBadge.style.color = new Color(0.72f, 0.87f, 0.80f, 1f);
        _contextBadge.style.fontSize = 11;
        _contextBadge.style.whiteSpace = WhiteSpace.Normal;
        _contextBadge.style.marginBottom = 6;
        _drawer.Add(_contextBadge);

        // Status banner
        _statusBanner = new Label(string.Empty);
        _statusBanner.style.color = new Color(0.98f, 0.86f, 0.45f, 1f);
        _statusBanner.style.fontSize = 11;
        _statusBanner.style.whiteSpace = WhiteSpace.Normal;
        _statusBanner.style.marginBottom = 6;
        _statusBanner.style.display = DisplayStyle.None;
        _drawer.Add(_statusBanner);

        // Tabs bar
        var tabs = new VisualElement();
        tabs.style.flexDirection = FlexDirection.Row;
        tabs.style.marginBottom = 8;
        tabs.Add(CreateTabButton("对话", () => SwitchTab("chat")));
        tabs.Add(CreateTabButton("预览与确认", () => SwitchTab("proposals")));
        tabs.Add(CreateTabButton("存档记忆", () => SwitchTab("memory")));
        tabs.Add(CreateTabButton("模型设置", () => SwitchTab("settings")));
        _drawer.Add(tabs);

        // Tab containers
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

        SwitchTab(_activeTab);
    }

    private VisualElement BuildChatTab()
    {
        var panel = new VisualElement();
        panel.style.flexGrow = 1;
        panel.style.flexDirection = FlexDirection.Column;

        _recommendationsContainer = new VisualElement();
        _recommendationsContainer.style.flexDirection = FlexDirection.Column;
        _recommendationsContainer.style.marginBottom = 6;
        _recommendationsContainer.style.paddingBottom = 4;
        _recommendationsContainer.style.borderBottomWidth = 1;
        _recommendationsContainer.style.borderBottomColor = new Color(0.18f, 0.24f, 0.34f, 0.9f);

        _recommendationsHeader = new Label("当前阶段推荐对话（点击直接开始）：");
        _recommendationsHeader.style.color = new Color(0.68f, 0.88f, 0.78f, 1f);
        _recommendationsHeader.style.fontSize = 11;
        _recommendationsHeader.style.marginBottom = 4;
        _recommendationsContainer.Add(_recommendationsHeader);

        _recommendationsButtons = new VisualElement();
        _recommendationsButtons.style.flexDirection = FlexDirection.Row;
        _recommendationsButtons.style.flexWrap = Wrap.Wrap;
        _recommendationsContainer.Add(_recommendationsButtons);
        panel.Add(_recommendationsContainer);
        RenderRecommendations();

        _chatScroll = new ScrollView();
        _chatScroll.style.flexGrow = 1;
        _chatScroll.style.backgroundColor = new Color(0.05f, 0.07f, 0.10f, 0.9f);
        _chatScroll.style.paddingLeft = 8;
        _chatScroll.style.paddingRight = 8;
        _chatScroll.style.paddingTop = 6;
        _chatScroll.style.paddingBottom = 6;
        _chatScroll.style.marginBottom = 6;
        panel.Add(_chatScroll);

        // Per-chat thinking mode selector (defaults to Settings thinking mode)
        _chatThinkingMode = _session.GetConfig(redacted: true).EffectiveThinkingMode;
        var chatThinkingRow = BuildThinkingModeSelector("思考模式：", _chatThinkingButtons, _chatThinkingMode, mode =>
        {
            _chatThinkingMode = mode;
            UpdateThinkingButtonStyles(_chatThinkingButtons, _chatThinkingMode);
        });
        chatThinkingRow.style.marginBottom = 6;
        panel.Add(chatThinkingRow);

        var inputRow = new VisualElement();
        inputRow.style.flexDirection = FlexDirection.Row;
        inputRow.style.alignItems = Align.Center;

        _chatInput = new TextField { multiline = false };
        _chatInput.style.flexGrow = 1;
        _chatInput.style.marginRight = 6;
        GuardTextFieldInput(_chatInput, onEnter: () => SendCurrentChat("auto"));
        inputRow.Add(_chatInput);

        _sendButton = CreateSmallButton("发送", () => SendCurrentChat("auto"), new Color(0.13f, 0.45f, 0.30f, 1f));
        inputRow.Add(_sendButton);
        panel.Add(inputRow);

        AppendChatBubble("系统", "已接入 FM27 实机上下文。点击上方快捷场景或输入问题开始与 AI 助教对话；任何改动都会先在「预览与确认」展示并经你确认后再应用。", isUser: false);
        return panel;
    }

    private VisualElement BuildProposalsTab()
    {
        var panel = new VisualElement();
        panel.style.flexGrow = 1;
        panel.style.flexDirection = FlexDirection.Column;

        var hint = new Label("所有赛前、临场和训练修改均先预览前后对比，经你点击「确认应用」后再写入并回读 FM27 实际状态。");
        hint.style.color = new Color(0.75f, 0.80f, 0.88f, 1f);
        hint.style.fontSize = 11;
        hint.style.whiteSpace = WhiteSpace.Normal;
        hint.style.marginBottom = 6;
        panel.Add(hint);

        _proposalsScroll = new ScrollView();
        _proposalsScroll.style.flexGrow = 1;
        panel.Add(_proposalsScroll);
        return panel;
    }

    private VisualElement BuildMemoryTab()
    {
        var panel = new VisualElement();
        panel.style.flexGrow = 1;
        panel.style.flexDirection = FlexDirection.Column;

        var prefRow = new VisualElement();
        prefRow.style.flexDirection = FlexDirection.Row;
        prefRow.style.marginBottom = 6;

        _prefKeyField = new TextField("偏好项") { value = "战术偏好" };
        _prefKeyField.style.flexGrow = 1;
        GuardTextFieldInput(_prefKeyField, null);

        _prefValField = new TextField("内容") { value = "领先65分钟后优先稳守降逼抢" };
        _prefValField.style.flexGrow = 1;
        GuardTextFieldInput(_prefValField, null);

        var savePrefBtn = CreateSmallButton("保存", () =>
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
        prefRow.Add(savePrefBtn);
        panel.Add(prefRow);

        _memoryScroll = new ScrollView();
        _memoryScroll.style.flexGrow = 1;
        panel.Add(_memoryScroll);
        return panel;
    }

    private VisualElement BuildSettingsTab()
    {
        var panel = new VisualElement();
        panel.style.flexGrow = 1;
        panel.style.flexDirection = FlexDirection.Column;

        _baseUrlField = new TextField("API 地址 (OpenAI 兼容)");
        _modelField = new TextField("模型 ID");
        _apiKeyField = new TextField("API Key") { isPasswordField = true, maskChar = '*' };
        _timeoutField = new TextField("超时秒数");
        _recommendedCountField = new TextField("推荐对话数量 (0-8)");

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

        var thinkingRow = BuildThinkingModeSelector("默认思考模式：", _settingsThinkingButtons, _settingsThinkingMode, mode =>
        {
            _settingsThinkingMode = mode;
            UpdateThinkingButtonStyles(_settingsThinkingButtons, _settingsThinkingMode);
        });
        thinkingRow.style.marginTop = 8;
        panel.Add(thinkingRow);

        var btnRow = new VisualElement();
        btnRow.style.flexDirection = FlexDirection.Row;
        btnRow.style.marginTop = 10;
        btnRow.Add(CreateSmallButton("保存配置", SaveSettingsFromUi, new Color(0.13f, 0.45f, 0.30f, 1f)));
        btnRow.Add(CreateSmallButton("测试连接", () => _ = TestConnectionAsync(), new Color(0.18f, 0.32f, 0.52f, 1f)));
        panel.Add(btnRow);

        _settingsStatusLabel = new Label("配置仅保存在本机 %LOCALAPPDATA%\\FM27AiAssistant\\config.json，不写入游戏存档。");
        _settingsStatusLabel.style.color = new Color(0.76f, 0.84f, 0.92f, 1f);
        _settingsStatusLabel.style.fontSize = 11;
        _settingsStatusLabel.style.whiteSpace = WhiteSpace.Normal;
        _settingsStatusLabel.style.marginTop = 8;
        panel.Add(_settingsStatusLabel);

        PopulateSettingsFields();
        return panel;
    }

    private VisualElement BuildThinkingModeSelector(
        string titleText,
        Dictionary<string, Button> buttonMap,
        string initialMode,
        Action<string> onSelected)
    {
        buttonMap.Clear();
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;

        var label = new Label(titleText);
        label.style.color = new Color(0.84f, 0.89f, 0.96f, 1f);
        label.style.fontSize = 12;
        label.style.marginRight = 6;
        row.Add(label);

        foreach (var (mode, text) in ThinkingModeOptions)
        {
            var capturedMode = mode;
            var btn = CreateSmallButton(text, () => onSelected(capturedMode), new Color(0.15f, 0.19f, 0.26f, 1f));
            btn.style.fontSize = 11;
            btn.style.minWidth = 44;
            buttonMap[mode] = btn;
            row.Add(btn);
        }

        UpdateThinkingButtonStyles(buttonMap, initialMode);
        return row;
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
        // Load full config into password-masked field so an already-configured API Key displays mask characters.
        var cfg = _session.GetConfig(redacted: false);
        if (_baseUrlField is not null) _baseUrlField.value = cfg.BaseUrl;
        if (_modelField is not null) _modelField.value = cfg.Model;
        if (_apiKeyField is not null) _apiKeyField.value = cfg.ApiKey ?? string.Empty;
        if (_timeoutField is not null) _timeoutField.value = cfg.TimeoutSeconds.ToString();
        if (_recommendedCountField is not null) _recommendedCountField.value = cfg.RecommendedPromptCount.ToString();
        _settingsThinkingMode = cfg.EffectiveThinkingMode;
        UpdateThinkingButtonStyles(_settingsThinkingButtons, _settingsThinkingMode);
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

        var errs = _session.UpdateConfig(updated);
        if (errs.Count == 0)
        {
            _chatThinkingMode = updated.EffectiveThinkingMode;
            UpdateThinkingButtonStyles(_chatThinkingButtons, _chatThinkingMode);
            RenderRecommendations();
        }

        if (_settingsStatusLabel is not null)
        {
            var keyStatus = updated.HasApiKey ? $"已设置（{updated.MaskedApiKey()}）" : "未设置";
            _settingsStatusLabel.text = errs.Count == 0
                ? $"已保存配置（API Key：{keyStatus}，默认思考：{AssistantConfig.FormatThinkingModeLabel(updated.EffectiveThinkingMode)}，推荐对话：{updated.RecommendedPromptCount} 条）。"
                : "配置无效：" + string.Join(" ", errs);
        }
    }

    private async Task TestConnectionAsync()
    {
        SetBanner("正在测试模型接口连接...");
        var result = await Task.Run(() => _session.TestConnectionAsync());
        MainThreadDispatcher.Post(() =>
        {
            _lastLatencyMs = result.LatencyMs;
            if (_settingsStatusLabel is not null)
            {
                _settingsStatusLabel.text = result.Message;
            }

            SetBanner(result.Reachable ? $"连接成功：{result.Message}" : $"连接失败：{result.Message}");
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
        var selectedThinkingMode = _chatThinkingMode;
        AppendChatBubble("玩家", prompt, isUser: true);
        SetBanner($"正在请求模型建议（思考：{AssistantConfig.FormatThinkingModeLabel(selectedThinkingMode)}，比赛与界面保持可操作）...");

        _ = Task.Run(async () =>
        {
            try
            {
                var response = await _session.AskAsync(new AssistantTurnRequest
                {
                    UserMessage = prompt,
                    TopicHint = topicHint,
                    ThinkingMode = selectedThinkingMode
                });

                MainThreadDispatcher.Post(() =>
                {
                    _isBusy = false;
                    _lastLatencyMs = response.LatencyMs;
                    var thinkLabel = AssistantConfig.FormatThinkingModeLabel(response.ThinkingModeUsed);
                    AppendChatBubble(
                        response.Success ? $"AI 助教 ({response.ModelUsed} · 思考:{thinkLabel} · {response.LatencyMs}ms)" : "AI 助教 (离线保护)",
                        response.AssistantText,
                        isUser: false);

                    if (response.Proposals.Count > 0)
                    {
                        SetBanner($"已生成 {response.Proposals.Count} 条待确认修改建议，请切换到「预览与确认」核对。");
                    }
                    else
                    {
                        SetBanner(response.Success ? $"答复完成（耗时 {response.LatencyMs} ms）" : (response.ErrorMessage ?? "模型暂不可用"));
                    }

                    _ = RefreshContextAsync();
                });
            }
            catch (Exception ex)
            {
                MainThreadDispatcher.Post(() =>
                {
                    _isBusy = false;
                    SetBanner($"问答异常：{ex.Message}");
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
                _lastSnapshot = snap;
                _lastMemory = mem;

                if (_contextBadge is not null)
                {
                    var matchStr = snap.Match.IsDuringMatch
                        ? $"比赛中 {snap.Match.HomeTeam} {snap.Match.HomeScore}-{snap.Match.AwayScore} {snap.Match.AwayTeam} ({snap.Match.Minute}')"
                        : $"状态:{snap.ContinueFlowState}";
                    var latStr = _lastLatencyMs > 0 ? $" | DGX:{_lastLatencyMs}ms" : string.Empty;
                    _contextBadge.text =
                        $"{(snap.Save.IsLoaded ? snap.Save.ClubName : "未加载存档")} | {snap.CurrentDate} | {matchStr} | 待确认:{mem.PendingProposals.Count}{latStr}";
                }

                RenderRecommendations();
                RenderProposals();
                RenderMemory();
            });
        }
        catch (Exception ex)
        {
            MainThreadDispatcher.Post(() => SetBanner($"刷新上下文失败：{ex.Message}"));
        }
    }

    private void RenderRecommendations()
    {
        if (_recommendationsContainer is null || _recommendationsHeader is null || _recommendationsButtons is null)
        {
            return;
        }

        var snapshot = _lastSnapshot ?? new GameSnapshot();
        var recSet = _session.GetRecommendationsFromCached(snapshot, _lastMemory);
        if (recSet.Prompts.Count == 0)
        {
            _recommendationsContainer.style.display = DisplayStyle.None;
            return;
        }

        _recommendationsContainer.style.display = DisplayStyle.Flex;
        _recommendationsHeader.text = $"推荐对话 · {recSet.StageLabel}（点击直接开始）";
        _recommendationsButtons.Clear();

        foreach (var rec in recSet.Prompts)
        {
            var captured = rec;
            var btn = CreateSmallButton(captured.Title, () => TriggerChatPrompt(captured.TopicHint, captured.Prompt), new Color(0.13f, 0.24f, 0.32f, 1f));
            btn.style.fontSize = 11;
            btn.style.marginBottom = 4;
            btn.style.borderTopWidth = 1;
            btn.style.borderBottomWidth = 1;
            btn.style.borderLeftWidth = 1;
            btn.style.borderRightWidth = 1;
            var bColor = new Color(0.24f, 0.42f, 0.54f, 0.9f);
            btn.style.borderTopColor = bColor;
            btn.style.borderBottomColor = bColor;
            btn.style.borderLeftColor = bColor;
            btn.style.borderRightColor = bColor;
            _recommendationsButtons.Add(btn);
        }

        ApplyFontRecursive(_recommendationsContainer);
    }

    private void RenderProposals()
    {
        if (_proposalsScroll is null)
        {
            return;
        }

        _proposalsScroll.Clear();

        // Quick native match tweak staging buttons when in a match!
        if (_lastSnapshot?.Match.IsDuringMatch == true && _lastSnapshot.Match.AvailableTeamTweaks.Count > 0)
        {
            var quickBox = new VisualElement();
            quickBox.style.marginBottom = 8;
            quickBox.style.paddingBottom = 6;
            quickBox.style.borderBottomWidth = 1;
            quickBox.style.borderBottomColor = new Color(0.22f, 0.28f, 0.36f, 1f);

            var quickTitle = new Label("临场快捷微调预览（生成待确认提案）：");
            quickTitle.style.color = new Color(0.75f, 0.90f, 0.80f, 1f);
            quickTitle.style.fontSize = 11;
            quickBox.Add(quickTitle);

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            foreach (var tw in _lastSnapshot.Match.AvailableTeamTweaks.Take(6))
            {
                var isActive = _lastSnapshot.Match.ActiveTeamTweaks.Contains(tw.TweakId, StringComparer.OrdinalIgnoreCase);
                var label = isActive ? $"取消 {tw.DisplayName}" : $"预览 {tw.DisplayName}";
                var captured = tw;
                var capturedOff = isActive;
                row.Add(CreateSmallButton(label, () =>
                {
                    if (_lastSnapshot is null) return;
                    var prop = LiveMatchAnalyzer.BuildTweakProposal(
                        _lastSnapshot,
                        captured.TweakId,
                        turnOff: capturedOff,
                        rationale: capturedOff ? "玩家主动请求停用该临场微调。" : "玩家从比赛日面板发起临场微调预览。");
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
            var empty = new Label("当前存档暂无待确认的修改提案。");
            empty.style.color = new Color(0.62f, 0.68f, 0.76f, 1f);
            empty.style.fontSize = 12;
            _proposalsScroll.Add(empty);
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

            var header = new Label($"[{proposal.Category}] {proposal.Title}（状态：{proposal.Status}）");
            header.style.color = Color.white;
            header.style.fontSize = 13;
            header.style.unityFontStyleAndWeight = FontStyle.Bold;
            header.style.whiteSpace = WhiteSpace.Normal;
            card.Add(header);

            if (!string.IsNullOrWhiteSpace(proposal.Rationale))
            {
                var rat = new Label($"理由：{proposal.Rationale}");
                rat.style.color = new Color(0.80f, 0.85f, 0.92f, 1f);
                rat.style.fontSize = 11;
                rat.style.whiteSpace = WhiteSpace.Normal;
                card.Add(rat);
            }

            foreach (var step in proposal.Steps)
            {
                var diff = new Label($"• {step.Title} | 当前：{step.Diff.Before} -> 拟改：{step.Diff.After}");
                diff.style.color = new Color(0.68f, 0.92f, 0.78f, 1f);
                diff.style.fontSize = 11;
                diff.style.whiteSpace = WhiteSpace.Normal;
                card.Add(diff);
            }

            foreach (var warn in proposal.PreApplyWarnings)
            {
                var w = new Label($"⚠ {warn}");
                w.style.color = new Color(0.98f, 0.78f, 0.35f, 1f);
                w.style.fontSize = 11;
                w.style.whiteSpace = WhiteSpace.Normal;
                card.Add(w);
            }

            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.marginTop = 6;

            var pid = proposal.ProposalId;
            actions.Add(CreateSmallButton("确认应用", () => ConfirmProposalFromUi(pid), new Color(0.12f, 0.48f, 0.28f, 1f)));
            actions.Add(CreateSmallButton("回读核对", () => RecheckProposalFromUi(pid), new Color(0.45f, 0.36f, 0.14f, 1f)));
            actions.Add(CreateSmallButton("取消", () =>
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
        SetBanner("正在核对实机状态并应用变更...");
        _ = Task.Run(async () =>
        {
            var res = await _session.ConfirmProposalAsync(proposalId);
            MainThreadDispatcher.Post(() =>
            {
                SetBanner($"[{res.OverallStatus}] {res.Summary}");
                AppendChatBubble("应用回读", $"[{res.OverallStatus}] {res.Summary}", isUser: false);
                _ = RefreshContextAsync();
            });
        });
    }

    private void RecheckProposalFromUi(string proposalId)
    {
        SetBanner("正在回读 FM27 实际状态...");
        _ = Task.Run(async () =>
        {
            var res = await _session.RecheckProposalAsync(proposalId);
            MainThreadDispatcher.Post(() =>
            {
                SetBanner($"[回读:{res.OverallStatus}] {res.Summary}");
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
        AddMemoryLine($"存档分支 Key：{_lastMemory.SaveBranchKey}（俱乐部：{_lastMemory.Identity.ClubName}，文件：{_lastMemory.Identity.SaveFileName}）", bold: true);

        AddMemoryLine($"— 执教偏好（{_lastMemory.Preferences.Count}）—", bold: true);
        foreach (var p in _lastMemory.Preferences)
        {
            AddMemoryLine($"• {p.Key} = {p.Value}");
        }

        AddMemoryLine($"— 已应用操作与回读（{_lastMemory.AppliedActions.Count}）—", bold: true);
        foreach (var a in _lastMemory.AppliedActions.TakeLast(10).Reverse())
        {
            var minText = a.MatchMinute.HasValue ? $" 第{a.MatchMinute}'" : string.Empty;
            AddMemoryLine($"• [{a.GameDate}{minText}] {a.Title} -> {a.Status} ({a.ReadbackSummary})");
        }

        AddMemoryLine($"— 青训 / 外租 / 续约跟踪（{_lastMemory.DevelopmentWatchlist.Count}）—", bold: true);
        foreach (var w in _lastMemory.DevelopmentWatchlist.TakeLast(12))
        {
            AddMemoryLine($"• [{w.Category}] {w.PlayerName}: {w.StatusSummary} | 建议：{w.RecommendedAction}");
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

    private void AppendChatBubble(string sender, string text, bool isUser)
    {
        if (_chatScroll is null)
        {
            return;
        }

        var box = new VisualElement();
        box.style.backgroundColor = isUser
            ? new Color(0.13f, 0.25f, 0.36f, 0.92f)
            : new Color(0.11f, 0.15f, 0.20f, 0.92f);
        box.style.paddingLeft = 8;
        box.style.paddingRight = 8;
        box.style.paddingTop = 5;
        box.style.paddingBottom = 5;
        box.style.marginBottom = 6;
        box.style.borderTopLeftRadius = 6;
        box.style.borderTopRightRadius = 6;
        box.style.borderBottomLeftRadius = 6;
        box.style.borderBottomRightRadius = 6;

        var title = new Label(sender);
        title.style.color = isUser ? new Color(0.68f, 0.88f, 1f, 1f) : new Color(0.55f, 0.92f, 0.72f, 1f);
        title.style.fontSize = 11;
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        box.Add(title);

        var body = new Label(text);
        body.style.color = new Color(0.93f, 0.95f, 0.98f, 1f);
        body.style.fontSize = 12;
        body.style.whiteSpace = WhiteSpace.Normal;
        box.Add(body);

        _chatScroll.Add(box);
        ApplyFontRecursive(box);
    }

    private void SetBanner(string message)
    {
        if (_statusBanner is null) return;
        _statusBanner.text = message;
        _statusBanner.style.display = string.IsNullOrWhiteSpace(message) ? DisplayStyle.None : DisplayStyle.Flex;
    }

    private Button CreateTabButton(string label, Action onClick)
    {
        var btn = CreateSmallButton(label, onClick, new Color(0.16f, 0.20f, 0.28f, 1f));
        btn.style.flexGrow = 1;
        return btn;
    }

    private Button CreateChip(string label, string topicHint, string prompt)
    {
        var btn = CreateSmallButton(label, () => TriggerChatPrompt(topicHint, prompt), new Color(0.14f, 0.24f, 0.30f, 1f));
        btn.style.fontSize = 11;
        btn.style.marginBottom = 4;
        return btn;
    }

    private static Button CreateSmallButton(string label, Action onClick, Color bg)
    {
        var btn = new Button(onClick) { text = label };
        btn.style.backgroundColor = bg;
        btn.style.color = Color.white;
        btn.style.fontSize = 12;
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
        try
        {
            var inputBox = field.Q<VisualElement>("unity-text-input");
            if (inputBox is not null)
            {
                inputBox.style.backgroundColor = new Color(0.11f, 0.14f, 0.20f, 1f);
                inputBox.style.color = new Color(0.95f, 0.97f, 1f, 1f);
                var border = new Color(0.28f, 0.36f, 0.48f, 1f);
                inputBox.style.borderTopColor = border;
                inputBox.style.borderBottomColor = border;
                inputBox.style.borderLeftColor = border;
                inputBox.style.borderRightColor = border;
                inputBox.style.borderTopWidth = 1;
                inputBox.style.borderBottomWidth = 1;
                inputBox.style.borderLeftWidth = 1;
                inputBox.style.borderRightWidth = 1;
                inputBox.style.paddingLeft = 6;
                inputBox.style.paddingRight = 6;
                inputBox.style.paddingTop = 4;
                inputBox.style.paddingBottom = 4;
            }
        }
        catch
        {
        }

        field.RegisterCallback<KeyDownEvent>((Action<KeyDownEvent>)(evt =>
        {
            if (evt.keyCode is KeyCode.Return or KeyCode.KeypadEnter && onEnter is not null)
            {
                evt.StopPropagation();
                onEnter();
                return;
            }

            // Prevent Space / arrows / hotkeys from leaking into FM27 while typing.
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

    /// <summary>
    /// Resolves a verified CJK-capable SDF FontAsset (1: live FM27 CJK TextElement, 2: loaded FM27 CJK FontAsset,
    /// 3: Windows OS dynamic Microsoft YaHei SDF FontAsset) and applies it recursively to the entire overlay tree.
    /// </summary>
    private bool ResolveAndApplyCjkFont(VisualElement targetRoot)
    {
        // Tier 1: Find a live FM27 TextElement that actually displays Chinese text and verify its FontAsset.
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

        // Tier 2: Search all loaded FM27 FontAsset objects for one supporting Simplified Chinese + ASCII.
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

        // Tier 3: Guaranteed Windows OS dynamic SDF FontAsset (Microsoft YaHei / SimHei).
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
