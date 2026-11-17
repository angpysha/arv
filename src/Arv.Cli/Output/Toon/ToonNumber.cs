using System.Globalization;
using System.Text;

namespace Arv.Cli.Output.Toon;

/// <summary>Canonical number text (TOON spec v4.4 §2, §3).</summary>
internal static class ToonNumber
{
    public static string Format(long value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Shortest round-trip digits; plain decimal for 0 and 1e-6 ≤ |n| &lt; 1e21, otherwise
    /// exponent form with lowercase <c>e</c> and an explicit sign (<c>1e-7</c>, <c>1e+21</c>).
    /// NaN and ±Infinity give <c>null</c>; -0 gives <c>0</c>.
    /// </summary>
    public static string Format(double value)
    {
        if (!double.IsFinite(value))
        {
            return "null";
        }

        if (value == 0)
        {
            return "0";
        }

        var negative = value < 0;
        var (digits, pointPos) = Decompose(value.ToString("R", CultureInfo.InvariantCulture));
        var abs = Math.Abs(value);
        var sb = new StringBuilder(digits.Length + 8);
        if (negative)
        {
            sb.Append('-');
        }

        if (abs >= 1e-6 && abs < 1e21)
        {
            if (pointPos <= 0)
            {
                sb.Append("0.").Append('0', -pointPos).Append(digits);
            }
            else if (pointPos >= digits.Length)
            {
                sb.Append(digits).Append('0', pointPos - digits.Length);
            }
            else
            {
                sb.Append(digits, 0, pointPos).Append('.').Append(digits, pointPos, digits.Length - pointPos);
            }
        }
        else
        {
            var exponent = pointPos - 1;
            sb.Append(digits[0]);
            if (digits.Length > 1)
            {
                sb.Append('.').Append(digits, 1, digits.Length - 1);
            }

            sb.Append('e').Append(exponent < 0 ? '-' : '+')
                .Append(Math.Abs(exponent).ToString(CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Splits round-trip text (e.g. <c>-1.5E+300</c>, <c>0.0001</c>, <c>123.45</c>) into significant
    /// digits without leading or trailing zeros and the position of the decimal point relative to
    /// them: value = 0.<i>digits</i> × 10^<i>pointPos</i>.
    /// </summary>
    private static (string Digits, int PointPos) Decompose(string text)
    {
        var start = text[0] is '-' or '+' ? 1 : 0;
        var ePos = text.IndexOfAny(['E', 'e']);
        var exponent = 0;
        var mantissaEnd = text.Length;
        if (ePos >= 0)
        {
            exponent = int.Parse(text.AsSpan(ePos + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            mantissaEnd = ePos;
        }

        var raw = new StringBuilder(mantissaEnd - start);
        var intDigits = -1;
        for (var i = start; i < mantissaEnd; i++)
        {
            var c = text[i];
            if (c == '.')
            {
                intDigits = raw.Length;
            }
            else
            {
                raw.Append(c);
            }
        }

        if (intDigits < 0)
        {
            intDigits = raw.Length;
        }

        var all = raw.ToString();
        var lead = 0;
        while (lead < all.Length - 1 && all[lead] == '0')
        {
            lead++;
        }

        var end = all.Length;
        while (end > lead + 1 && all[end - 1] == '0')
        {
            end--;
        }

        return (all[lead..end], intDigits - lead + exponent);
    }
}
