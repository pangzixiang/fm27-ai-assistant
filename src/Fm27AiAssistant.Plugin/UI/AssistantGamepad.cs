using SI.Input;
using InputManager = SI.Input.InputManager;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Fm27AiAssistant.Plugin.UI;

/// <summary>Owns FM27's native input while the drawer is opened with a gamepad.</summary>
internal sealed class AssistantGamepad
{
    private readonly InputRequestKey _request = new(new Il2CppSystem.Object(), "FM27AiAssistant");
    private InputManager? _input;
    private Gamepad? _gamepad;
    private VisualElement? _drawer;
    private VisualElement? _focusRing;
    private VisualElement? _previousFocus;
    private Vector2 _lastDirection;
    private long _nextMove;
    private int _shortcutDeviceId = -1;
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

    internal bool Captured => _gamepad is not null;

    internal Gamepad? OpeningPad()
    {
        var pad = Gamepad.current;
        // FM27's UI can tick in a different update phase than the native Input System.
        // Track the held gesture across our frames so a press isn't tied to either update phase.
        var held = pad is { enabled: true } && pad.leftStickButton.isPressed && pad.rightStickButton.isPressed;
        var id = held ? pad!.deviceId : -1;
        var activated = held && id != _shortcutDeviceId;
        _shortcutDeviceId = id;
        return activated ? pad : null;
    }

    internal bool Capture(Gamepad pad, VisualElement drawer, VisualElement focus)
    {
        var manager = InputManager.Instance;
        if (manager is null || manager.IsExclusiveInputActive) return false;
        var previous = drawer.focusController?.focusedElement?.TryCast<VisualElement>();
        manager.BlockInput(_request);
        _input = manager;
        _previousFocus = previous is not null && !drawer.Contains(previous) ? previous : null;
        _gamepad = pad;
        _previousButtons = ReadButtons(pad);
        _drawer = drawer;
        _lastDirection = Vector2.zero;
        _nextMove = 0;

        _focusRing = new VisualElement { pickingMode = PickingMode.Ignore, focusable = false };
        _focusRing.style.position = Position.Absolute;
        _focusRing.style.borderTopWidth = _focusRing.style.borderRightWidth =
            _focusRing.style.borderBottomWidth = _focusRing.style.borderLeftWidth = 2;
        _focusRing.style.borderTopColor = _focusRing.style.borderRightColor =
            _focusRing.style.borderBottomColor = _focusRing.style.borderLeftColor = new Color(1f, 0.82f, 0.36f);
        drawer.Add(_focusRing);
        focus.Focus();
        return true;
    }

    internal void Release()
    {
        if (_gamepad is null) return;
        var drawer = _drawer;
        var previous = _previousFocus;
        _gamepad = null;
        _drawer = null;
        _previousFocus = null;
        _focusRing?.RemoveFromHierarchy();
        _focusRing = null;
        try
        {
            _input?.UnblockInput(_request);
        }
        finally
        {
            _input = null;
            if (previous?.panel is not null && previous.enabledInHierarchy)
                previous.Focus();
            else if (drawer?.focusController?.focusedElement is { } focused)
                focused.Blur();
        }
    }

    internal void Tick(VisualElement activeTab, Button tabButton, ScrollView? scroll,
        Action<int> switchTab, Action close)
    {
        if (_gamepad is not { } pad || _drawer is not { } drawer) return;
        if (!pad.added || !pad.enabled || drawer.panel is null || !Application.isFocused)
        {
            Release();
            return;
        }
        var buttons = ReadButtons(pad);
        var pressed = buttons & ~_previousButtons;
        _previousButtons = buttons;
        var closeShortcut = OpeningPad() is not null;
        if ((pressed & Buttons.Back) != 0 || closeShortcut)
        {
            close();
            return;
        }
        if ((pressed & (Buttons.PreviousTab | Buttons.NextTab)) != 0)
        {
            switchTab((pressed & Buttons.PreviousTab) != 0 ? -1 : 1);
            return;
        }

        if (scroll is not null)
        {
            var y = pad.rightStick.ReadValue().y;
            if (Mathf.Abs(y) > 0.22f)
            {
                var scroller = scroll.verticalScroller;
                scroller.value = Mathf.Clamp(scroller.value - y * Time.unscaledDeltaTime * 600f,
                    scroller.lowValue, scroller.highValue);
            }
        }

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
