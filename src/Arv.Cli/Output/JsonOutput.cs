using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Arv.Cli.Output;

/// <summary>
/// <c>--format json</c> output (contracts/cli.md "JSON (обидві команди)", FR-035a): one object on one
/// line, a trailing <c>\n</c>, non-ASCII text written as is (no <c>\uXXXX</c>). Built with
/// <see cref="Utf8JsonWriter"/> only, so it stays reflection-free under Native AOT. Shared by
/// <c>submit</c> and <c>show</c>; callers write the members (and any nested arrays) in contract order.
/// </summary>
public static class JsonOutput
{
    private static readonly JsonWriterOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
    };

    /// <summary>Renders <c>{…}\n</c>; <paramref name="writeMembers"/> writes the properties between the braces.</summary>
    public static string Render(Action<Utf8JsonWriter> writeMembers)
    {
        ArgumentNullException.ThrowIfNull(writeMembers);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, Options))
        {
            writer.WriteStartObject();
            writeMembers(writer);
            writer.WriteEndObject();
        }

        return UnescapeSurrogatePairs(Encoding.UTF8.GetString(buffer.WrittenSpan)) + "\n";
    }

    /// <summary>
    /// <see cref="JavaScriptEncoder.UnsafeRelaxedJsonEscaping"/> still writes characters outside the
    /// BMP (emoji) as <c>\uD83D\uDE80</c>. This turns such escaped pairs back into the characters.
    /// Other escapes are copied unchanged, and an escaped backslash (<c>\\</c>) is skipped as a unit,
    /// so text that merely looks like an escape is never touched.
    /// </summary>
    internal static string UnescapeSurrogatePairs(string json)
    {
        if (!json.Contains("\\u", StringComparison.Ordinal))
        {
            return json;
        }

        var sb = new StringBuilder(json.Length);
        var i = 0;
        while (i < json.Length)
        {
            var c = json[i];
            if (c != '\\' || i + 1 >= json.Length)
            {
                sb.Append(c);
                i++;
                continue;
            }

            if (json[i + 1] == 'u'
                && TryReadEscape(json, i, out var high) && char.IsHighSurrogate(high)
                && TryReadEscape(json, i + 6, out var low) && char.IsLowSurrogate(low))
            {
                sb.Append(high).Append(low);
                i += 12;
                continue;
            }

            sb.Append(c).Append(json[i + 1]);
            i += 2;
        }

        return sb.ToString();
    }

    /// <summary>Reads <c>\uXXXX</c> at <paramref name="start"/>.</summary>
    private static bool TryReadEscape(string json, int start, out char value)
    {
        value = default;
        if (start + 6 > json.Length || json[start] != '\\' || json[start + 1] != 'u')
        {
            return false;
        }

        if (!ushort.TryParse(json.AsSpan(start + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
        {
            return false;
        }

        value = (char)code;
        return true;
    }

    /// <summary>Writes <see cref="Render"/>'s result to <paramref name="output"/> (stdout is UTF-8 without BOM).</summary>
    public static void Write(TextWriter output, Action<Utf8JsonWriter> writeMembers)
    {
        ArgumentNullException.ThrowIfNull(output);
        output.Write(Render(writeMembers));
    }
}
