using Fm27AiAssistant.Plugin.Runtime;
using SI.Input;
using InputManager = SI.Input.InputManager;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.UI;

/// <summary>Routes gamepad focus to the drawer while leaving FM27's native cursor switch active.</summary>
internal sealed class AssistantGamepad
{
    private const int ShortcutHoldMs = 650;
    private const string ToggleVirtualMouseAction = "Global/ToggleVirtualMouse";
    private const string NativeScrollAction = "Navigation/Scroll";
    private readonly List<InputAction> _blockedActions = new();
    private readonly InputRequestKey _request = new(new Il2CppSystem.Object(), "FM27AiAssistant");
    private InputManager? _input;
    private InputManager? _cursorInput;
    private InputAction? _cursorScroll;
    private Gamepad? _gamepad;
    private VisualElement? _drawer;
    private VisualElement? _focusRing;
    private VisualElement? _previousFocus;
    private Vector2 _lastDirection;
    private long _nextMove;
    private int _shortcutDeviceId = -1;
    private long _shortcutAt;
    private bool _closing;
    private Buttons _previousButtons;

    [Flags]
    private enum Buttons
    {
        None = 0,
        Confirm = 1,
        Back = 2,
        PreviousTab = 4,
        NextTab = 8
    }

    internal Gamepad? ShortcutPad(Gamepad? pad)
    {
        pad = pad is null ? null : _gamepad ?? pad;
        if (pad is not { added: true, enabled: true } || !pad.rightStickButton.isPressed)
        {
            _shortcutDeviceId = -1;
            return null;
        }

        var now = Environment.TickCount64;
        if (_shortcutDeviceId != pad.deviceId)
        {
            _shortcutDeviceId = pad.deviceId;
            // FM uses R3 in views such as tactics and tables. Let an active FM
            // binding keep the entire press, including a long hold.
            _shortcutAt = HasNativeBinding(pad.rightStickButton) ? long.MaxValue : now + ShortcutHoldMs;
        }
        if (now < _shortcutAt) return null;
        _shortcutAt = long.MaxValue;
        return pad;
    }

    private static bool HasNativeBinding(InputControl button)
    {
        if (InputManager.Instance?.m_asset is not { } asset) return true;
        foreach (var map in asset.actionMaps)
            foreach (var action in map.actions)
                if (action.enabled)
                    foreach (var control in action.controls)
                        if (control.Pointer == button.Pointer) return true;

        return false;
    }

    internal void Capture(Gamepad pad, VisualElement drawer, VisualElement focus)
    {
        var manager = InputManager.Instance;
        if (manager?.m_asset is not { } asset || manager.IsExclusiveInputActive ||
            manager.m_inputBlockRequests.Count != 0 || drawer.panel is null) return;
        var toggleCursor = manager.GetAction(ToggleVirtualMouseAction);
        if (toggleCursor is null) return;

        var previous = drawer.focusController?.focusedElement?.TryCast<VisualElement>();
        _input = manager;
        _previousFocus = previous is not null && !drawer.Contains(previous) ? previous : null;
        _gamepad = pad;
        _previousButtons = ReadButtons(pad);
        _drawer = drawer;
        _lastDirection = Vector2.zero;
        _nextMove = 0;

        try
        {
            // FM's blanket BlockInput also disables Global/ToggleVirtualMouse.
            // Keep that switch and pointer input active for the cursor path.
            foreach (var map in asset.actionMaps)
                foreach (var action in map.actions)
                {
                    if (action.Pointer == toggleCursor.Pointer || InputManager.IsPointerAction(action)) continue;
                    _blockedActions.Add(action);
                    manager.BlockInputAction(_request, action);
                }

            _focusRing = new VisualElement { pickingMode = PickingMode.Ignore, focusable = false };
            _focusRing.style.position = Position.Absolute;
            _focusRing.style.borderTopWidth = _focusRing.style.borderRightWidth =
                _focusRing.style.borderBottomWidth = _focusRing.style.borderLeftWidth = 2;
            _focusRing.style.borderTopColor = _focusRing.style.borderRightColor =
                _focusRing.style.borderBottomColor = _focusRing.style.borderLeftColor = new Color(1f, 0.82f, 0.36f);
            drawer.Add(_focusRing);
            if (previous?.TryCast<Button>() is { enabledInHierarchy: true } selected &&
                drawer.Contains(selected) && IsVisible(selected, drawer))
                selected.Focus();
            else
                focus.Focus();
            AssistantDiagnostics.Record("controller.captured");
        }
        catch
        {
            Release();
            throw;
        }
    }

    internal void Close()
    {
        ReleaseCursorScroll();
        if (_gamepad is not { } pad) return;
        // Let the closing press end before re-enabling FM's own Cancel/Submit.
        _closing = (ReadButtons(pad) & (Buttons.Back | Buttons.Confirm)) != 0;
        if (!_closing) Release();
    }

    internal bool MaintainCapture(bool focused, InputType mode)
    {
        if (_gamepad is not { } pad) return false;
        var available = pad.added && pad.enabled && _drawer?.panel is not null;
        var gameBlocked = _input?.IsExclusiveInputActive == true || _input?.m_inputBlockRequests.Count != 0;
        var focus = _drawer?.focusController?.focusedElement?.TryCast<VisualElement>();
        var focusMovedToGame = mode is InputType.Mouse or InputType.Keyboard &&
            focus is not null && _drawer?.Contains(focus) == false;
        if (!available || !focused || mode == InputType.MouseEmulation || focusMovedToGame || gameBlocked ||
            (_closing && (ReadButtons(pad) & (Buttons.Back | Buttons.Confirm)) == 0))
        {
            Release($"mode={mode} available={available} focused={focused} gameBlocked={gameBlocked} closing={_closing}");
            return false;
        }
        return true;
    }

    internal void Release(string detail = "")
    {
        ReleaseCursorScroll();
        if (_gamepad is null) return;
        var drawer = _drawer;
        var previous = _previousFocus;
        _gamepad = null;
        _drawer = null;
        _previousFocus = null;
        _closing = false;
        try
        {
            foreach (var action in _blockedActions)
                _input?.UnblockInputAction(_request, action);
        }
        finally
        {
            _blockedActions.Clear();
            _input = null;
            _focusRing?.RemoveFromHierarchy();
            _focusRing = null;
            var focused = drawer?.focusController?.focusedElement?.TryCast<VisualElement>();
            if (focused is null || drawer!.Contains(focused))
            {
                if (previous?.panel is not null && previous.enabledInHierarchy)
                    previous.Focus();
                else
                    focused?.Blur();
            }
            AssistantDiagnostics.Record("controller.released", detail);
        }
    }

    internal void TickCursor(Gamepad? pad, ScrollView? scroll)
    {
        if (pad is not { added: true, enabled: true } || scroll?.panel is not { } panel)
        {
            ReleaseCursorScroll();
            return;
        }

        var pointer = PointerId.mousePointerId;
        var pointerPanel = PointerDeviceState.GetPanel(pointer, ContextType.Player);
        var position = (Vector2)PointerDeviceState.GetPointerPosition(pointer, ContextType.Player);
        if (pointerPanel?.Pointer != panel.Pointer || !scroll.contentViewport.worldBound.Contains(position) ||
            panel.Pick(position) is not { } hovered || !scroll.Contains(hovered))
        {
            ReleaseCursorScroll();
            return;
        }

        // The cursor's native scroll action only searches FM's own UI. While
        // hovering the assistant, give the right stick to this scroll view.
        if (_cursorScroll is null && InputManager.Instance is { } input &&
            input.GetAction(NativeScrollAction) is { } nativeScroll)
        {
            input.BlockInputAction(_request, nativeScroll);
            _cursorInput = input;
            _cursorScroll = nativeScroll;
        }
        Scroll(scroll, pad.rightStick.ReadValue().y);
    }

    private void ReleaseCursorScroll()
    {
        if (_cursorScroll is not { } action) return;
        var input = _cursorInput;
        _cursorInput = null;
        _cursorScroll = null;
        input?.UnblockInputAction(_request, action);
    }

    internal void Tick(VisualElement activeTab, Button tabButton, ScrollView? scroll,
        Action<int> switchTab, Action close)
    {
        if (_gamepad is not { } pad || _drawer is not { } drawer || _closing) return;
        var buttons = ReadButtons(pad);
        var pressed = buttons & ~_previousButtons;
        _previousButtons = buttons;
        if ((pressed & Buttons.Back) != 0)
        {
            close();
            return;
        }
        if ((pressed & (Buttons.PreviousTab | Buttons.NextTab)) != 0)
        {
            switchTab((pressed & Buttons.PreviousTab) != 0 ? -1 : 1);
            return;
        }

        if (scroll is not null) Scroll(scroll, pad.rightStick.ReadValue().y);

        var focused = drawer.focusController?.focusedElement?.TryCast<VisualElement>();
        if (focused is null || !drawer.Contains(focused) || !IsVisible(focused, drawer))
        {
            focused = tabButton;
            focused.Focus();
        }

        var direction = pad.dpad.ReadValue();
        if (direction == Vector2.zero)
            direction = pad.leftStick.ReadValue();
        direction = Mathf.Abs(direction.x) >= Mathf.Abs(direction.y)
            ? new Vector2(Mathf.Abs(direction.x) >= 0.55f ? Mathf.Sign(direction.x) : 0, 0)
            : new Vector2(0, Mathf.Abs(direction.y) >= 0.55f ? -Mathf.Sign(direction.y) : 0);
        var now = Environment.TickCount64;
        if (direction != Vector2.zero && (direction != _lastDirection || now >= _nextMove))
        {
            _nextMove = now + (direction != _lastDirection ? 290 : 100);
            var next = FindNext(drawer, focused, direction);
            if (next is not null)
            {
                if (activeTab.Contains(next))
                    next.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(next);
                focused = next;
                focused.Focus();
            }
        }
        _lastDirection = direction;

        var bounds = focused.worldBound;
        var viewport = focused.GetFirstAncestorOfType<ScrollView>()?.contentViewport;
        var visible = viewport is null || viewport.worldBound.Overlaps(bounds);
        if (visible && (pressed & Buttons.Confirm) != 0 && focused.TryCast<Button>() is { } button)
        {
            var submit = NavigationSubmitEvent.GetPooled();
            try { button.SendEvent(submit); }
            finally { submit.Dispose(); }
        }

        if (_focusRing is not { } ring) return;
        ring.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        if (!visible) return;
        var topLeft = drawer.WorldToLocal(bounds.position);
        ring.style.left = topLeft.x;
        ring.style.top = topLeft.y;
        ring.style.width = bounds.width;
        ring.style.height = bounds.height;
    }

    private static void Scroll(ScrollView scroll, float y)
    {
        if (Mathf.Abs(y) <= 0.22f) return;
        var scroller = scroll.verticalScroller;
        scroller.value = Mathf.Clamp(scroller.value - y * Time.unscaledDeltaTime * 600f,
            scroller.lowValue, scroller.highValue);
    }

    private static Buttons ReadButtons(Gamepad pad) =>
        (pad.buttonSouth.isPressed ? Buttons.Confirm : Buttons.None) |
        (pad.buttonEast.isPressed ? Buttons.Back : Buttons.None) |
        (pad.leftShoulder.isPressed ? Buttons.PreviousTab : Buttons.None) |
        (pad.rightShoulder.isPressed ? Buttons.NextTab : Buttons.None);

    private static VisualElement? FindNext(VisualElement drawer, VisualElement current, Vector2 direction)
    {
        var origin = current.worldBound.center;
        var bestScore = float.MaxValue;
        VisualElement? nearest = null;
        var pending = new Stack<VisualElement>();
        pending.Push(drawer);
        while (pending.TryPop(out var element))
        {
            if (!IsVisible(element, drawer)) continue;
            if (element.Pointer != current.Pointer && element.enabledInHierarchy && element.TryCast<Button>() is not null)
            {
                var delta = element.worldBound.center - origin;
                var forward = Vector2.Dot(delta, direction);
                var cross = Mathf.Abs(delta.x * direction.y - delta.y * direction.x);
                var score = forward + cross * 2.5f;
                if (forward > 2f && score < bestScore)
                    (nearest, bestScore) = (element, score);
            }
            for (var i = 0; i < element.hierarchy.childCount; i++)
                pending.Push(element.hierarchy.ElementAt(i));
        }
        return nearest;
    }

    private static bool IsVisible(VisualElement element, VisualElement drawer)
    {
        for (var cursor = element; cursor is not null; cursor = cursor.parent)
        {
            if (cursor.resolvedStyle.display == DisplayStyle.None || !cursor.visible) return false;
            if (cursor.Pointer == drawer.Pointer) return true;
        }
        return false;
    }
}
