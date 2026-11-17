using System.Globalization;
using System.Text;

namespace Arv.Cli.Output.Toon;

/// <summary>
/// TOON encoder for spec v4.4 (tag <c>v4.4.0</c> of toon-format/spec). The form of every value
/// follows from its shape and position (§1.4): inline, tabular (with nested field groups), keyed
/// tabular, or list form. Output uses LF only, no trailing newline, no BOM (§12).
/// </summary>
public static class ToonEncoder
{
    /// <summary>
    /// Encodes <paramref name="root"/> as a TOON document without a trailing newline.
    /// Throws <see cref="ArgumentException"/> for an unpaired surrogate in a string or key, an
    /// unsupported delimiter or an indent size below 1.
    /// </summary>
    public static string Encode(ToonValue root, ToonOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        options ??= ToonOptions.Default;
        if (options.IndentSize < 1)
        {
            throw new ArgumentException("IndentSize must be at least 1.", nameof(options));
        }

        if (options.Delimiter is not (',' or '\t' or '|'))
        {
            throw new ArgumentException("Delimiter must be ',', '\\t' or '|'.", nameof(options));
        }

        var writer = new Writer(options.IndentSize, options.Delimiter);
        writer.WriteRoot(root);
        return writer.ToString();
    }

    /// <summary>A column schema node: a leaf field, or a field with a nested field group.</summary>
    private sealed class Field(string key, Field[]? children)
    {
        public string Key { get; } = key;

        public Field[]? Children { get; } = children;
    }

    private sealed class Writer(int indentSize, char delimiter)
    {
        private readonly StringBuilder _sb = new();
        private bool _any;

        public override string ToString() => _sb.ToString();

        public void WriteRoot(ToonValue root)
        {
            switch (root)
            {
                case ToonPrimitive p:
                    Line(0, EncodePrimitive(p, isRoot: true));
                    break;
                case ToonObject o:
                    if (KeyedSchema(o) is { } keyed)
                    {
                        WriteKeyed(0, string.Empty, string.Empty, o, keyed, 1);
                    }
                    else
                    {
                        WriteFields(o, 0, 0);
                    }

                    break;
                case ToonArray a:
                    WriteArray(0, string.Empty, string.Empty, a, 1, isRoot: true);
                    break;
                default:
                    throw new ArgumentException("Unknown TOON value.", nameof(root));
            }
        }

        /// <summary>Writes the fields of <paramref name="o"/> from index <paramref name="from"/> at <paramref name="depth"/>.</summary>
        private void WriteFields(ToonObject o, int from, int depth)
        {
            var fields = o.Fields;
            for (var i = from; i < fields.Count; i++)
            {
                WriteField(depth, string.Empty, fields[i].Key, fields[i].Value, depth + 1);
            }
        }

        /// <summary>
        /// Writes one object field whose line stands at <paramref name="lineDepth"/> after
        /// <paramref name="prefix"/> (<c>""</c>, or <c>"- "</c> for a list item's first field);
        /// a scope it opens has its content at <paramref name="contentDepth"/> (§8, §10).
        /// </summary>
        private void WriteField(int lineDepth, string prefix, string key, ToonValue value, int contentDepth)
        {
            var encodedKey = EncodeKey(key);
            switch (value)
            {
                case ToonPrimitive p:
                    Line(lineDepth, prefix + encodedKey + ": " + EncodePrimitive(p, isRoot: false));
                    break;
                case ToonObject o:
                    if (KeyedSchema(o) is { } keyed)
                    {
                        WriteKeyed(lineDepth, prefix, encodedKey, o, keyed, contentDepth);
                    }
                    else
                    {
                        Line(lineDepth, prefix + encodedKey + ":");
                        WriteFields(o, 0, contentDepth);
                    }

                    break;
                case ToonArray a:
                    WriteArray(lineDepth, prefix, encodedKey, a, contentDepth, isRoot: false);
                    break;
                default:
                    throw new ArgumentException("Unknown TOON value.", nameof(value));
            }
        }

        /// <summary>Keyed tabular form (§9.5): <c>key[N:]{f}:</c> and entry rows <c>entrykey: c1,c2</c>.</summary>
        private void WriteKeyed(int lineDepth, string prefix, string encodedKey, ToonObject o, Field[] schema, int contentDepth)
        {
            var header = new StringBuilder(prefix).Append(encodedKey).Append('[')
                .Append(o.Fields.Count.ToString(CultureInfo.InvariantCulture)).Append(':');
            AppendDelimiterSymbol(header);
            header.Append(']');
            AppendFieldList(header, schema);
            header.Append(':');
            Line(lineDepth, header.ToString());
            foreach (var entry in o.Fields)
            {
                var row = new StringBuilder(EncodeKey(entry.Key)).Append(": ");
                AppendCells(row, (ToonObject)entry.Value, schema, first: true);
                Line(contentDepth, row.ToString());
            }
        }

        /// <summary>
        /// Writes an array: <c>key: []</c> / <c>[]</c> / <c>- [0]:</c> when empty; inline when all items
        /// are primitives (§9.1); tabular when eligible and allowed (§9.3); otherwise list form (§9.2, §9.4).
        /// </summary>
        private void WriteArray(int lineDepth, string prefix, string encodedKey, ToonArray a, int contentDepth, bool isRoot)
        {
            var items = a.Items;
            var keyless = encodedKey.Length == 0;
            if (items.Count == 0)
            {
                if (!keyless)
                {
                    Line(lineDepth, prefix + encodedKey + ": []");
                }
                else if (isRoot)
                {
                    Line(lineDepth, "[]");
                }
                else
                {
                    Line(lineDepth, prefix + Bracket(0) + ":");
                }

                return;
            }

            if (AllPrimitives(items))
            {
                var line = new StringBuilder(prefix).Append(encodedKey).Append(Bracket(items.Count)).Append(": ");
                for (var i = 0; i < items.Count; i++)
                {
                    if (i > 0)
                    {
                        line.Append(delimiter);
                    }

                    line.Append(EncodePrimitive((ToonPrimitive)items[i], isRoot: false));
                }

                Line(lineDepth, line.ToString());
                return;
            }

            // A keyless fields-bearing header is valid only at the root (§6, §9.4).
            var tabularAllowed = !keyless || isRoot;
            if (tabularAllowed && Schema(items) is { } schema)
            {
                var header = new StringBuilder(prefix).Append(encodedKey).Append(Bracket(items.Count));
                AppendFieldList(header, schema);
                header.Append(':');
                Line(lineDepth, header.ToString());
                foreach (var item in items)
                {
                    var row = new StringBuilder();
                    AppendCells(row, (ToonObject)item, schema, first: true);
                    Line(contentDepth, row.ToString());
                }

                return;
            }

            Line(lineDepth, prefix + encodedKey + Bracket(items.Count) + ":");
            foreach (var item in items)
            {
                WriteListItem(contentDepth, item);
            }
        }

        /// <summary>One list item at depth <paramref name="d"/> (§9.4, §10).</summary>
        private void WriteListItem(int d, ToonValue item)
        {
            switch (item)
            {
                case ToonPrimitive p:
                    Line(d, "- " + EncodePrimitive(p, isRoot: false));
                    break;
                case ToonArray a:
                    WriteArray(d, "- ", string.Empty, a, d + 1, isRoot: false);
                    break;
                case ToonObject o:
                    if (o.Fields.Count == 0)
                    {
                        Line(d, "-");
                        break;
                    }

                    var first = o.Fields[0];
                    WriteField(d, "- ", first.Key, first.Value, d + 2);
                    WriteFields(o, 1, d + 1);
                    break;
                default:
                    throw new ArgumentException("Unknown TOON value.", nameof(item));
            }
        }

        private string Bracket(int count)
        {
            var sb = new StringBuilder("[").Append(count.ToString(CultureInfo.InvariantCulture));
            AppendDelimiterSymbol(sb);
            return sb.Append(']').ToString();
        }

        private void AppendDelimiterSymbol(StringBuilder sb)
        {
            if (delimiter != ',')
            {
                sb.Append(delimiter);
            }
        }

        private void AppendFieldList(StringBuilder sb, Field[] schema)
        {
            sb.Append('{');
            for (var i = 0; i < schema.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(delimiter);
                }

                sb.Append(EncodeKey(schema[i].Key));
                if (schema[i].Children is { } children)
                {
                    AppendFieldList(sb, children);
                }
            }

            sb.Append('}');
        }

        /// <summary>Appends leaf values in depth-first pre-order of the field list; returns whether nothing was written yet.</summary>
        private bool AppendCells(StringBuilder sb, ToonObject o, Field[] schema, bool first)
        {
            foreach (var field in schema)
            {
                o.TryGet(field.Key, out var value);
                if (field.Children is { } children)
                {
                    first = AppendCells(sb, (ToonObject)value, children, first);
                    continue;
                }

                if (!first)
                {
                    sb.Append(delimiter);
                }

                sb.Append(EncodePrimitive((ToonPrimitive)value, isRoot: false));
                first = false;
            }

            return first;
        }

        private string EncodePrimitive(ToonPrimitive p, bool isRoot) => p.Kind switch
        {
            ToonPrimitiveKind.Null => "null",
            ToonPrimitiveKind.Boolean => p.BooleanValue ? "true" : "false",
            ToonPrimitiveKind.Integer => ToonNumber.Format(p.Int64Value),
            ToonPrimitiveKind.Double => ToonNumber.Format(p.DoubleValue),
            _ => EncodeString(p.StringValue, delimiter, isRoot),
        };

        private void Line(int depth, string content)
        {
            if (_any)
            {
                _sb.Append('\n');
            }

            _any = true;
            _sb.Append(' ', depth * indentSize).Append(content);
        }
    }

    private static bool AllPrimitives(IReadOnlyList<ToonValue> items)
    {
        foreach (var item in items)
        {
            if (item is not ToonPrimitive)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Keyed tabular detection (§9.5): ≥ 2 entries whose values are uniform objects.</summary>
    private static Field[]? KeyedSchema(ToonObject o)
    {
        if (o.Fields.Count < 2)
        {
            return null;
        }

        var values = new ToonValue[o.Fields.Count];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = o.Fields[i].Value;
        }

        return Schema(values);
    }

    /// <summary>
    /// Tabular detection (§9.3): every value is a non-empty object, all with the same key set, and
    /// every column is uniform-primitive or nested-uniform (recursively). Field order is the first
    /// object's encounter order. Returns <c>null</c> when not eligible.
    /// </summary>
    private static Field[]? Schema(IReadOnlyList<ToonValue> values)
    {
        if (values.Count == 0 || values[0] is not ToonObject first || first.Fields.Count == 0)
        {
            return null;
        }

        foreach (var value in values)
        {
            if (value is not ToonObject o || o.Fields.Count != first.Fields.Count)
            {
                return null;
            }

            foreach (var field in first.Fields)
            {
                if (!o.TryGet(field.Key, out _))
                {
                    return null;
                }
            }
        }

        var schema = new Field[first.Fields.Count];
        var column = new ToonValue[values.Count];
        for (var f = 0; f < schema.Length; f++)
        {
            var key = first.Fields[f].Key;
            var allPrimitive = true;
            for (var i = 0; i < values.Count; i++)
            {
                ((ToonObject)values[i]).TryGet(key, out column[i]);
                allPrimitive &= column[i] is ToonPrimitive;
            }

            if (allPrimitive)
            {
                schema[f] = new Field(key, null);
                continue;
            }

            var nested = Schema(column);
            if (nested is null)
            {
                return null;
            }

            schema[f] = new Field(key, nested);
        }

        return schema;
    }

    /// <summary>Encodes a key or field name (§7.3): bare when it matches <c>^[A-Za-z_][A-Za-z0-9_.]*$</c>, otherwise quoted.</summary>
    internal static string EncodeKey(string key)
    {
        RequireScalarValues(key);
        return IsBareKey(key) ? key : Quote(key);
    }

    private static bool IsBareKey(string key)
    {
        if (key.Length == 0 || !(char.IsAsciiLetter(key[0]) || key[0] == '_'))
        {
            return false;
        }

        foreach (var c in key)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Encodes a string value (§7.2, §7.1) against the document <paramref name="delimiter"/>.</summary>
    internal static string EncodeString(string value, char delimiter, bool isRoot)
    {
        RequireScalarValues(value);
        return NeedsQuotes(value, delimiter, isRoot) ? Quote(value) : value;
    }

    private static void RequireScalarValues(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                i++;
                continue;
            }

            if (char.IsSurrogate(c))
            {
                throw new ArgumentException(
                    $"String contains an unpaired surrogate U+{((int)c).ToString("X4", CultureInfo.InvariantCulture)} at index {i.ToString(CultureInfo.InvariantCulture)}; TOON cannot represent it.");
            }
        }
    }

    private static bool NeedsQuotes(string value, char delimiter, bool isRoot)
    {
        if (value.Length == 0)
        {
            return true;
        }

        if (value[0] is ' ' or '\t' || value[^1] is ' ' or '\t')
        {
            return true;
        }

        if (value is "true" or "false" or "null")
        {
            return true;
        }

        if (value[0] is '-' or '#')
        {
            return true;
        }

        if (isRoot && value[0] == '﻿')
        {
            return true;
        }

        foreach (var c in value)
        {
            if (c is ':' or '"' or '\\' or '[' or ']' or '{' or '}' || c < 0x20 || c == delimiter)
            {
                return true;
            }
        }

        return LooksNumeric(value);
    }

    /// <summary>Matches <c>^[+-]?[0-9]+(\.[0-9]+)?(e[+-]?[0-9]+)?$</c>, case-insensitive.</summary>
    private static bool LooksNumeric(string s)
    {
        var i = 0;
        if (s[i] is '+' or '-')
        {
            i++;
        }

        if (!Digits(s, ref i))
        {
            return false;
        }

        if (i < s.Length && s[i] == '.')
        {
            i++;
            if (!Digits(s, ref i))
            {
                return false;
            }
        }

        if (i < s.Length && s[i] is 'e' or 'E')
        {
            i++;
            if (i < s.Length && s[i] is '+' or '-')
            {
                i++;
            }

            if (!Digits(s, ref i))
            {
                return false;
            }
        }

        return i == s.Length;
    }

    private static bool Digits(string s, ref int i)
    {
        var start = i;
        while (i < s.Length && char.IsAsciiDigit(s[i]))
        {
            i++;
        }

        return i > start;
    }

    /// <summary>Quotes and escapes per §7.1: <c>\\ \" \n \r \t</c>, other controls as lowercase <c>\u00xx</c>.</summary>
    private static string Quote(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }
}
