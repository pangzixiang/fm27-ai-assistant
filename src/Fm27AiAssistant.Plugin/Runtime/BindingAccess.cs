using System.Reflection;
using System.Runtime.InteropServices;
using Fm27AiAssistant.Core.Models;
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
    private static readonly HashSet<string> BoundPaths = new(StringComparer.OrdinalIgnoreCase);

    public static void ResetBoundTracking() => BoundPaths.Clear();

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

    public static TypedValue? TryGetOrBindValue(string path, ref bool newlyBound)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var clean = path.TrimStart('.');
        var value = TryGetValue(clean);
        if (value is not null)
        {
            return value;
        }

        if (BoundPaths.Add(clean) && TryBindPath(clean))
        {
            newlyBound = true;
        }

        return TryGetValue(clean);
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

    public static string? TryReadOrBindString(string path, ref bool boundAny)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var clean = path.TrimStart('.');
        var value = TryGetValue(clean);
        if (value is not null)
        {
            return FormatTypedValue(value);
        }

        if (BoundPaths.Add(clean))
        {
            if (TryBindPath(clean))
            {
                boundAny = true;
            }
        }

        var immediate = TryGetValue(clean);
        return immediate is null ? null : FormatTypedValue(immediate);
    }

    /// <summary>
    /// Reads a binding list of scalar values (recent-form codes and similar sequences) as plain strings.
    /// FM27 stores them as Il2Cpp generic lists, so the list is unpacked entry by entry: formatting the list
    /// itself would only leak a type name, and an entry that is not a readable value is dropped instead.
    /// </summary>
    public static List<string> TryReadOrBindStringList(string path, ref bool boundAny)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(path))
        {
            return results;
        }

        var value = TryGetOrBindValue(path, ref boundAny);
        if (value is null)
        {
            return results;
        }

        var entries = TryGetValueList(value);
        if (entries is null)
        {
            return results;
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry is null || entry.IsNull)
            {
                continue;
            }

            var text = FormatTypedValue(entry);
            if (string.IsNullOrWhiteSpace(text) || IsTypeName(text))
            {
                continue;
            }

            results.Add(text);
        }

        return results;
    }

    /// <summary>True for the text a type prints instead of a value (a list, a null or a dynamic reference).</summary>
    private static bool IsTypeName(string text) =>
        text.Contains("System.Collections", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Il2CppSystem", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("DynamicReference", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("NullReference", StringComparison.OrdinalIgnoreCase);

    public static bool TrySetNode(string path, TypedValue value)
    {
        var b = Bindings;
        if (b is null || string.IsNullOrWhiteSpace(path) || value is null || value.IsNull)
        {
            return false;
        }

        try
        {
            var field = typeof(SI.Bindable.Bindings).GetField(
                "NativeMethodInfoPtr_Set_Public_Key_byref_ReadOnlySpan_1_Char_TypedValue_NodeFlags_SetFlags_0",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (field is null)
            {
                return false;
            }

            var method = (IntPtr)field.GetValue(null)!;
            var cleanPath = path.TrimStart('.');
            var buffer = GetOrAllocPathBuffer(cleanPath);
            var nodeFlags = (byte)SI.Bindable.Bindings.NodeFlags.Default;
            var setFlags = (int)SI.Bindable.Bindings.SetFlags.Default;

            unsafe
            {
                var span = new NativeCharSpan { Pointer = buffer, Length = cleanPath.Length };
                var args = stackalloc void*[4];
                args[0] = &span;
                args[1] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(value);
                args[2] = &nodeFlags;
                args[3] = &setFlags;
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

    public static bool TryCopyNode(string toPath, string fromPath, ref bool boundAny)
    {
        var source = TryGetValue(fromPath);
        if (source is null)
        {
            var cleanFrom = fromPath.TrimStart('.');
            if (BoundPaths.Add(cleanFrom) && TryBindPath(cleanFrom))
            {
                boundAny = true;
            }

            source = TryGetValue(cleanFrom);
            if (source is null)
            {
                return false;
            }
        }

        return TrySetNode(toPath, source);
    }

    public static bool TrySetIntNode(string toPath, int number)
    {
        try
        {
            TypedValue? tv = null;
            var common = TypedValue.s_commonInts;
            if (common is not null && number >= -1 && number + 1 < common.Length)
            {
                tv = common[number + 1];
            }

            tv ??= TypedValue.Create(number);
            return tv is not null && TrySetNode(toPath, tv);
        }
        catch
        {
            return false;
        }
    }

    public static List<Dictionary<string, string>> TryPullList(
        string listPath,
        string targetRoot,
        IReadOnlyList<string> props,
        ref bool boundAny,
        IReadOnlyDictionary<string, string>? contextFromPaths = null,
        IReadOnlyDictionary<string, int>? contextInts = null,
        int maxItems = 40, System.Action<int>? reportCount = null)
    {
        var results = new List<Dictionary<string, string>>();
        if (string.IsNullOrWhiteSpace(listPath) || string.IsNullOrWhiteSpace(targetRoot))
        {
            return results;
        }

        if (contextFromPaths is not null)
        {
            foreach (var kv in contextFromPaths)
            {
                TryCopyNode($"{targetRoot}.{kv.Key}", kv.Value, ref boundAny);
            }
        }

        if (contextInts is not null)
        {
            foreach (var kv in contextInts)
            {
                TrySetIntNode($"{targetRoot}.{kv.Key}", kv.Value);
            }
        }

        var cleanListPath = listPath.TrimStart('.');
        var listVal = TryGetValue(cleanListPath);
        if (listVal is null)
        {
            if (BoundPaths.Add(cleanListPath) && TryBindPath(cleanListPath))
            {
                boundAny = true;
            }

            listVal = TryGetValue(cleanListPath);
            if (listVal is null)
            {
                return results;
            }
        }

        var entries = TryGetValueList(listVal);

        if (entries is null)
        {
            return results;
        }

        // An observed zero distinguishes an empty list from a missing or unresolved binding.
        reportCount?.Invoke(entries.Count);
        var count = Math.Min(entries.Count, maxItems);
        for (var i = 0; i < count; i++)
        {
            var entry = entries[i];
            if (entry is null || entry.IsNull)
            {
                continue;
            }

            var rowPath = $"{targetRoot}.{i}";
            if (TryGetValue(rowPath)?.Pointer != entry.Pointer)
            {
                if (TrySetNode(rowPath, entry))
                {
                    boundAny = true;
                }
            }

            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["_row"] = rowPath
            };

            foreach (var prop in props)
            {
                var text = TryReadOrBindString($"{rowPath}.{prop}", ref boundAny);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    fields[prop] = text;
                }
            }

            results.Add(fields);
        }

        return results;
    }

    public static Il2CppSystem.Collections.Generic.List<TypedValue>? TryGetValueList(TypedValue? value)
    {
        try
        {
            return value?.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
        }
        catch
        {
            return null;
        }
    }

    private static IntPtr GetOrAllocPathBuffer(string cleanPath)
    {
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

        return buffer;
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
            var buffer = GetOrAllocPathBuffer(cleanPath);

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

    public static IEnumerable<string> EnumeratePaths(int maxNodes = 50000) =>
        WalkTree(maxNodes).Select(entry => entry.Path);

    public static IEnumerable<(string Path, IReadOnlyNode Node)> WalkTree(int maxNodes = 50000)
    {
        var b = Bindings;
        IReadOnlyNode? root = null;
        try
        {
            if (b is not null)
            {
                var rootKey = SI.Bindable.Bindings.RootKey;
                root = b.GetNode(ref rootKey) ?? b.RootNode;
            }
        }
        catch
        {
            root = b?.RootNode;
        }

        if (root is null)
        {
            yield break;
        }

        // BFS (breadth-first) so active screen roots are always reached before deep subtrees exhaust maxNodes.
        var queue = new Queue<(IReadOnlyNode Node, string Path)>();
        queue.Enqueue((root, string.Empty));
        var seen = 0;

        while (queue.Count > 0 && seen < maxNodes)
        {
            var (node, path) = queue.Dequeue();
            seen++;

            if (!string.IsNullOrEmpty(path))
            {
                yield return (path, node);
            }

            for (var c = node.FirstChild; c is not null; c = c.NextSibling)
            {
                var childName = c.Name ?? string.Empty;
                if (string.IsNullOrEmpty(path) && (childName == "fmcli" || childName == "fm27ai"))
                {
                    continue;
                }

                var childPath = string.IsNullOrEmpty(path) ? childName : $"{path}.{childName}";
                queue.Enqueue((c, childPath));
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

    public static int? ReadNumericValue(TypedValue? value)
    {
        if (value is null || value.IsNull)
        {
            return null;
        }

        try
        {
            var text = value.AsString();
            if (!string.IsNullOrWhiteSpace(text) && int.TryParse(text.Trim(), out var parsed))
            {
                return parsed;
            }
        }
        catch
        {
        }

        try
        {
            return value.Get<int>();
        }
        catch
        {
        }

        try
        {
            return (int)Math.Round(value.Get<float>());
        }
        catch
        {
        }

        return null;
    }

    public static long? ReadLongValue(TypedValue? value)
    {
        if (value is null || value.IsNull)
        {
            return null;
        }

        try
        {
            var text = value.AsString();
            if (!string.IsNullOrWhiteSpace(text) && long.TryParse(text.Trim(), out var parsed))
            {
                return parsed;
            }
        }
        catch
        {
        }

        try
        {
            return value.Get<long>();
        }
        catch
        {
        }

        try
        {
            return (long)Math.Round(value.Get<double>());
        }
        catch
        {
        }

        return null;
    }

    public static bool TrySetNumericNode(string path, long number)
    {
        // FM27 property types vary between signed/unsigned 32/64-bit values. Try the likely
        // representations in order, verifying the readback each time so a type mismatch never
        // leaves a half-written binding.
        foreach (var candidate in new Func<TypedValue>[]
                 {
                     () => TypedValue.Create(number),
                     () => TypedValue.Create(unchecked((ulong)number)),
                     () => TypedValue.Create(unchecked((int)number)),
                     () => TypedValue.Create(unchecked((uint)number))
                 })
        {
            try
            {
                var value = candidate();
                if (!TrySetValue(path, value))
                {
                    continue;
                }

                var readback = ReadLongValue(TryGetValue(path));
                if (readback == number)
                {
                    return true;
                }
            }
            catch
            {
            }
        }

        return false;
    }

    public static AttributeValue? ReadAttributeValue(TypedValue? value, string name)
    {
        if (value is null || value.IsNull)
        {
            return null;
        }

        try
        {
            if (value.Get()?.TryCast<DynamicReference>() is { } record)
            {
                var fields = ReadDynamicRecordFields(record);
                var exact = FirstInt(fields, "PropertyValue", "Value", "CurrentValue", "IntValue", "NumberValue");
                var min = FirstInt(fields, "AttributeMinValue", "MinValue", "Min");
                var max = FirstInt(fields, "AttributeMaxValue", "MaxValue", "Max");
                var display = FirstText(fields, "DisplayValue", "Text", "Description", "String");
                if (exact is null && display is not null && int.TryParse(display, out var parsedDisplay))
                {
                    exact = parsedDisplay;
                }

                if (exact is not null || min is not null || max is not null || !string.IsNullOrWhiteSpace(display))
                {
                    return new AttributeValue
                    {
                        Name = name,
                        Exact = exact,
                        Min = min,
                        Max = max,
                        TextDescription = string.IsNullOrWhiteSpace(display) || display.Contains("DynamicReference", StringComparison.OrdinalIgnoreCase)
                            ? null
                            : display
                    };
                }
            }

            var numeric = ReadNumericValue(value);
            if (numeric is not null)
            {
                return new AttributeValue { Name = name, Exact = numeric };
            }

            var text = FormatTypedValue(value);
            if (!string.IsNullOrWhiteSpace(text) && !text.Contains("DynamicReference", StringComparison.OrdinalIgnoreCase))
            {
                return new AttributeValue { Name = name, TextDescription = text };
            }
        }
        catch
        {
        }

        return null;
    }

    private static int? FirstInt(IReadOnlyDictionary<string, string> fields, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (fields.TryGetValue(key, out var text) && int.TryParse(text.Trim(), out var parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    private static string? FirstText(IReadOnlyDictionary<string, string> fields, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (fields.TryGetValue(key, out var text) && !string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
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

    public static TypedValue? TryGetDynamicProperty(DynamicReference record, string propertyName)
    {
        try
        {
            var keys = new Il2CppSystem.Collections.Generic.List<PropertyID>();
            record.GetProperties(keys);
            foreach (var key in keys)
            {
                var name = PropertyNameOf(key);
                if (string.Equals(name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    var val = record[key.ID];
                    return val is not null && !val.IsNull ? val : null;
                }
            }
        }
        catch
        {
        }

        return null;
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

    private delegate string TranslationReader(ref SI.Translation.TranslationID id);

    private static class TranslationApi
    {
        // 27.2.0 exposes a method; the previous Steam build had a property getter.
        private static readonly Type IdType = typeof(SI.Translation.TranslationID);
        internal static readonly TranslationReader? Read =
            (IdType.GetMethod("GetTranslatedString", Type.EmptyTypes) ??
             IdType.GetMethod("get_TranslatedString", Type.EmptyTypes))?.CreateDelegate<TranslationReader>();
    }

    internal static string ReadTranslation(SI.Translation.TranslationID id) =>
        CleanRichText(TranslationApi.Read?.Invoke(ref id) ?? string.Empty);

    public static string CleanRichText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        // FM27 encloses a link as <start>metadata<separator>label<end>. The opening
        // and closing markers share a value, so track whether the label has begun.
        var unlinked = new System.Text.StringBuilder(text.Length);
        var inLinkHeader = false;
        var inLinkLabel = false;
        foreach (var ch in text)
        {
            if (ch == '\u0001')
            {
                if (inLinkLabel)
                    inLinkLabel = false;
                else
                    inLinkHeader = true;
                continue;
            }

            if (ch == '\u0002')
            {
                inLinkHeader = false;
                inLinkLabel = true;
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

            if (!inTag && ch != '\u200b' && ch != '\ufeff')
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
