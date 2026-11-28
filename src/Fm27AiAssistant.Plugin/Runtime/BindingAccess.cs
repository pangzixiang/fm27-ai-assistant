using System.Reflection;
using System.Runtime.InteropServices;
using FM.GamePlugin;
using Il2CppInterop.Runtime;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;

namespace Fm27AiAssistant.Plugin.Runtime;

/// <summary>
/// Safe access layer to FM27's SI.Bindable tree, EventSubsystem, GameInteropSubsystem, and UIEventQueue.
/// Must be called from the Unity main thread via MainThreadDispatcher.
/// </summary>
internal static class BindingAccess
{
    private const ulong FnvOffsetBasis = 0xcbf29ce484222325;
    private const ulong FnvPrime = 0x100000001B3;
    private const ulong FMix64Multiplier = 0xff51afd7ed558ccd;

    private static readonly Il2CppSystem.Object BindingOwner = new();
    private static Bindings.ValueChangedCallback? _noOpCallback;
    private static readonly Dictionary<string, IntPtr> KeptPathSpans = new(StringComparer.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeCharSpan
    {
        public IntPtr Pointer;
        public int Length;
    }

    public static BindingSubsystem? Bindings => GetSubsystem<BindingSubsystem>();
    public static EventSubsystem? Events => GetSubsystem<EventSubsystem>();
    public static GameInteropSubsystem? Interop => GetSubsystem<GameInteropSubsystem>();
    public static UIEventQueue? UiEvents => GetSubsystem<UIEventQueue>();

    private static Bindings.ValueChangedCallback NoOp =>
        _noOpCallback ??= DelegateSupport.ConvertDelegate<Bindings.ValueChangedCallback>(
            (Action<Bindings.Key, TypedValue>)((_, _) => { }))!;

    private static T? GetSubsystem<T>() where T : Il2CppSystem.Object
    {
        try
        {
            var all = GameSubsystems.s_subsystems;
            if (all is null)
            {
                return null;
            }

            foreach (var item in all)
            {
                if (item is null)
                {
                    continue;
                }

                var typed = new Il2CppSystem.Object(item.Pointer).TryCast<T>();
                if (typed is not null)
                {
                    return typed;
                }
            }
        }
        catch
        {
            // Boot not ready yet.
        }

        return null;
    }

    public static Bindings.Key KeyOf(string path)
    {
        var acc = SI.Bindable.Bindings.RootKey.m_key;
        foreach (var segment in path.Split('.'))
        {
            if (segment.Length == 0)
            {
                continue;
            }

            var segmentHash = FnvOffsetBasis;
            foreach (var c in segment)
            {
                var lowered = c is >= 'A' and <= 'Z' ? (char)(c + 32) : char.ToLowerInvariant(c);
                segmentHash = (segmentHash ^ lowered) * FnvPrime;
            }

            var mixed = (segmentHash ^ acc) * FMix64Multiplier;
            acc = mixed ^ (mixed >> 32);
        }

        return new Bindings.Key(acc);
    }

    public static TypedValue? TryGetValue(string path)
    {
        var b = Bindings;
        if (b is null || string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var key = KeyOf(path.TrimStart('.'));
            if (!b.Exists(ref key))
            {
                return null;
            }

            var v = b.Get(ref key);
            return v is null || v.IsNull ? null : v;
        }
        catch
        {
            return null;
        }
    }

    public static string? TryReadString(string path)
    {
        var value = TryGetValue(path);
        return value is null ? null : FormatTypedValue(value);
    }

    public static bool TryBindPath(string path)
    {
        var b = Bindings;
        if (b is null || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var field = typeof(SI.Bindable.Bindings).GetField(
                "NativeMethodInfoPtr_Bind_Public_Key_byref_ReadOnlySpan_1_Char_Object_ValueChangedCallback_0",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (field is null)
            {
                return false;
            }

            var method = (IntPtr)field.GetValue(null)!;
            var cleanPath = path.TrimStart('.');
            if (!KeptPathSpans.TryGetValue(cleanPath, out var buffer))
            {
                buffer = Marshal.AllocHGlobal((cleanPath.Length + 1) * 2);
                for (var i = 0; i < cleanPath.Length; i++)
                {
                    Marshal.WriteInt16(buffer, i * 2, cleanPath[i]);
                }

                Marshal.WriteInt16(buffer, cleanPath.Length * 2, 0);
                KeptPathSpans[cleanPath] = buffer;
            }

            unsafe
            {
                var span = new NativeCharSpan { Pointer = buffer, Length = cleanPath.Length };
                var args = stackalloc void*[3];
                args[0] = &span;
                args[1] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(BindingOwner);
                args[2] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(NoOp);
                var exc = IntPtr.Zero;
                IL2CPP.il2cpp_runtime_invoke(method, IL2CPP.Il2CppObjectBaseToPtrNotNull(b), args, ref exc);
                return exc == IntPtr.Zero;
            }
        }
        catch
        {
            return false;
        }
    }

    public static bool TrySetValue(string path, TypedValue value)
    {
        var b = Bindings;
        if (b is null || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var key = KeyOf(path.TrimStart('.'));
            if (!b.Exists(ref key))
            {
                return false;
            }

            b.Set(ref key, value, SI.Bindable.Bindings.SetFlags.UpdateHandler);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static IEnumerable<(string Path, IReadOnlyNode Node)> WalkTree(int maxNodes = 25000)
    {
        var b = Bindings;
        if (b?.RootNode is null)
        {
            yield break;
        }

        var stack = new Stack<(IReadOnlyNode Node, string Path)>();
        stack.Push((b.RootNode, string.Empty));
        var seen = 0;

        while (stack.Count > 0 && seen < maxNodes)
        {
            var (node, path) = stack.Pop();
            seen++;

            if (!string.IsNullOrEmpty(path))
            {
                yield return (path, node);
            }

            for (var c = node.FirstChild; c is not null; c = c.NextSibling)
            {
                var childName = c.Name ?? string.Empty;
                if (childName == "fmcli" || childName == "fm27ai")
                {
                    continue;
                }

                var childPath = string.IsNullOrEmpty(path) ? childName : $"{path}.{childName}";
                stack.Push((c, childPath));
            }
        }
    }

    public static Dictionary<string, string> ReadImmediateChildFields(IReadOnlyNode node)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var c = node.FirstChild; c is not null; c = c.NextSibling)
        {
            if (string.IsNullOrEmpty(c.Name) || c.Value is null || c.Value.IsNull)
            {
                continue;
            }

            var text = FormatTypedValue(c.Value);
            if (!string.IsNullOrWhiteSpace(text))
            {
                result[c.Name] = text;
            }
        }

        return result;
    }

    public static string PropertyNameOf(PropertyID id)
    {
        try
        {
            if (PropertyIdentifierSet.Instance is { } set && set.HasID(id.ID))
            {
                return set.GetInfo(id.ID)?.Name ?? $"#{id.ID}";
            }
        }
        catch
        {
        }

        return $"#{id.ID}";
    }

    public static uint? TryGetIdentifierId(string name)
    {
        try
        {
            foreach (var pair in PropertyIdentifierSet.Instance.m_idToInfo)
            {
                if (string.Equals(pair.Value?.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Key;
                }
            }

            foreach (var pair in ReferenceIdentifierSet.Instance.m_idToInfo)
            {
                if (string.Equals(pair.Value?.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Key;
                }
            }

            foreach (var pair in ContextIdentifierSet.Instance.m_idToInfo)
            {
                if (string.Equals(pair.Value?.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Key;
                }
            }
        }
        catch
        {
        }

        return null;
    }

    public static Dictionary<string, string> ReadDynamicRecordFields(DynamicReference record)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var keys = new Il2CppSystem.Collections.Generic.List<PropertyID>();
            record.GetProperties(keys);
            foreach (var key in keys)
            {
                var name = PropertyNameOf(key);
                var val = record[key.ID];
                if (val is not null && !val.IsNull)
                {
                    map[name] = FormatTypedValue(val);
                }
            }
        }
        catch
        {
        }

        return map;
    }

    public static string FormatTypedValue(TypedValue? value)
    {
        if (value is null || value.IsNull)
        {
            return string.Empty;
        }

        try
        {
            var raw = value.AsString() ?? string.Empty;
            return CleanRichText(raw);
        }
        catch
        {
            return string.Empty;
        }
    }

    public static string CleanRichText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        // Strip FM27 binary/base64 entity-link headers: \x01<metadata>\x02<visible text>\x01
        var unlinked = new System.Text.StringBuilder(text.Length);
        var inLinkHeader = false;
        foreach (var ch in text)
        {
            if (ch == '\u0001')
            {
                inLinkHeader = !inLinkHeader;
                continue;
            }

            if (ch == '\u0002')
            {
                inLinkHeader = false;
                continue;
            }

            if (!inLinkHeader)
            {
                unlinked.Append(ch);
            }
        }

        var cleaned = unlinked.ToString();

        // Strip Unity UI rich text tags (<color=...>, <b>, <link=...>) for clean model/UI text.
        var sb = new System.Text.StringBuilder(cleaned.Length);
        var inTag = false;
        foreach (var ch in cleaned)
        {
            if (ch == '<')
            {
                inTag = true;
                continue;
            }

            if (ch == '>')
            {
                inTag = false;
                continue;
            }

            if (!inTag)
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Trim();
    }

    public static (System.DateTime Day, int Clock)? ParsePackedDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var idx = text.IndexOf("Data1 = ", StringComparison.Ordinal);
        if (idx < 0)
        {
            return null;
        }

        var digits = new System.Text.StringBuilder();
        for (var i = idx + 8; i < text.Length && char.IsDigit(text[i]); i++)
        {
            digits.Append(text[i]);
        }

        if (!long.TryParse(digits.ToString(), out var packed))
        {
            return null;
        }

        var year = (int)(packed >> 17);
        var dayOfYear = (int)((packed >> 8) & 0x1FF);
        if (year < 1900 || year > 2200 || dayOfYear < 1 || dayOfYear > 366)
        {
            return null;
        }

        return (new System.DateTime(year, 1, 1).AddDays(dayOfYear - 1), (int)(packed & 0xFF));
    }
}
