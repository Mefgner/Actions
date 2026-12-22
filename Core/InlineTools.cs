using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Actions;

internal sealed record InlineResult(string DisplayValue, string CopyValue, string Label);

/// <summary>Evaluates formulas, percentages, unit conversions, hex, colors and UUIDs typed into the palette.</summary>
/// <remarks>
/// Runs before command search, so a pattern that is too broad hijacks ordinary commands and app names.
/// </remarks>
internal static class InlineTools
{
    static readonly Regex HasMathSignal = new(
        @"[+\-*/^()%]|\b(?:sqrt|abs|round|floor|ceil|sin|cos|tan|log|ln|min|max|pi)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Regex PercentOf = new(
        @"^\s*([0-9]+(?:[.,][0-9]+)?)\s*%\s*(?:of|от)\s*([0-9]+(?:[.,][0-9]+)?)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Regex AddSubPercent = new(
        @"^\s*([0-9]+(?:[.,][0-9]+)?)\s*([+\-])\s*([0-9]+(?:[.,][0-9]+)?)\s*%\s*$",
        RegexOptions.Compiled);

    static readonly Regex HexToDec = new(
        @"^0x([0-9a-f]{1,15})$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Regex DecToHex = new(
        @"^(\d{1,15})\s+(?:to|in|в)\s+hex$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Regex UnitConv = new(
        @"^\s*(-?[0-9]+(?:[.,][0-9]+)?)\s*([a-zа-я°]+)\s+(?:to|in|в)\s+([a-zа-я°]+)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Regex HexColor = new(
        @"^#([0-9a-f]{6})$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static InlineResult? TryEvaluate(string rawInput)
    {
        var input = rawInput.Trim();
        if (input.Length < 2) return null;

        // 1. UUID generator ("uuid" / "guid")
        if (input.Equals("uuid", StringComparison.OrdinalIgnoreCase) ||
            input.Equals("guid", StringComparison.OrdinalIgnoreCase))
        {
            var id = Guid.NewGuid().ToString("D");
            return new InlineResult(id, id, "UUID");
        }

        // 2. Hex color -> RGB ("#6744EB")
        var colorMatch = HexColor.Match(input);
        if (colorMatch.Success)
        {
            var hex = colorMatch.Groups[1].Value;
            int r = Convert.ToInt32(hex[0..2], 16);
            int g = Convert.ToInt32(hex[2..4], 16);
            int b = Convert.ToInt32(hex[4..6], 16);
            string rgb = $"rgb({r}, {g}, {b})";
            return new InlineResult(rgb, rgb, $"#{hex.ToUpperInvariant()}");
        }

        // 3. Hex <-> Dec ("0xff", "255 to hex")
        var hexMatch = HexToDec.Match(input);
        if (hexMatch.Success && long.TryParse(hexMatch.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long decVal))
        {
            string s = decVal.ToString(CultureInfo.InvariantCulture);
            return new InlineResult($"= {s}", s, "Hex → Dec");
        }
        var decHexMatch = DecToHex.Match(input);
        if (decHexMatch.Success && long.TryParse(decHexMatch.Groups[1].Value, CultureInfo.InvariantCulture, out long numVal))
        {
            string hex = "0x" + numVal.ToString("X", CultureInfo.InvariantCulture);
            return new InlineResult($"= {hex}", hex, "Dec → Hex");
        }

        // 4. Unit conversions ("120 km to mi", "72 f to c", "2.5 gb to mb")
        var unitResult = TryConvertUnit(input);
        if (unitResult != null) return unitResult;

        // 5. Natural percentage shorthands ("20% of 3200", "450 + 15%")
        var pctOf = PercentOf.Match(input);
        if (pctOf.Success && TryParseDouble(pctOf.Groups[1].Value, out double p) && TryParseDouble(pctOf.Groups[2].Value, out double total))
        {
            double val = total * (p / 100.0);
            var formatted = FormatNumber(val);
            return new InlineResult($"= {formatted}", formatted, $"{FormatNumber(p)}% × {FormatNumber(total)}");
        }

        var addPct = AddSubPercent.Match(input);
        if (addPct.Success && TryParseDouble(addPct.Groups[1].Value, out double baseVal) && TryParseDouble(addPct.Groups[3].Value, out double pct))
        {
            double delta = baseVal * (pct / 100.0);
            double val = addPct.Groups[2].Value == "+" ? baseVal + delta : baseVal - delta;
            var formatted = FormatNumber(val);
            return new InlineResult($"= {formatted}", formatted, input);
        }

        // 6. General math formula (must contain an operator/function and valid math characters only).
        if (!HasMathSignal.IsMatch(input)) return null;
        if (TryEvalMath(input, out double result) && double.IsFinite(result))
        {
            // Avoid echoing bare negative numbers like "-1" or "-42".
            if (Regex.IsMatch(input, @"^\s*[+\-]?\s*[0-9]+(?:[.,][0-9]+)?\s*$")) return null;
            var formatted = FormatNumber(result);
            return new InlineResult($"= {formatted}", formatted, input);
        }

        return null;
    }

    static InlineResult? TryConvertUnit(string input)
    {
        var m = UnitConv.Match(input);
        if (!m.Success || !TryParseDouble(m.Groups[1].Value, out double val)) return null;
        string from = NormalizeUnit(m.Groups[2].Value);
        string to = NormalizeUnit(m.Groups[3].Value);
        if (from == to) return null;

        // Temperature
        if (from is "c" or "f" or "k" && to is "c" or "f" or "k")
        {
            double c = from switch { "c" => val, "f" => (val - 32.0) * 5.0 / 9.0, _ => val - 273.15 };
            double res = to switch { "c" => c, "f" => c * 9.0 / 5.0 + 32.0, _ => c + 273.15 };
            string fmt = FormatNumber(res);
            string unitLabel = to == "k" ? "K" : $"°{to.ToUpperInvariant()}";
            return new InlineResult($"= {fmt} {unitLabel}", fmt, $"{FormatNumber(val)} {from.ToUpperInvariant()} → {unitLabel}");
        }

        // Linear factor tables (all relative to base unit in category)
        var categories = new Dictionary<string, double>[]
        {
            new() { ["mm"] = 0.001, ["cm"] = 0.01, ["m"] = 1, ["km"] = 1000, ["in"] = 0.0254, ["ft"] = 0.3048, ["yd"] = 0.9144, ["mi"] = 1609.344 },
            new() { ["mg"] = 0.001, ["g"] = 1, ["kg"] = 1000, ["oz"] = 28.349523125, ["lb"] = 453.59237 },
            new() { ["b"] = 1, ["kb"] = 1024, ["mb"] = 1048576, ["gb"] = 1073741824, ["tb"] = 1099511627776 },
            new() { ["ms"] = 0.001, ["s"] = 1, ["min"] = 60, ["h"] = 3600, ["d"] = 86400 }
        };

        foreach (var table in categories)
        {
            if (table.TryGetValue(from, out double f1) && table.TryGetValue(to, out double f2))
            {
                double res = val * f1 / f2;
                string fmt = FormatNumber(res);
                return new InlineResult($"= {fmt} {to}", fmt, $"{FormatNumber(val)} {from} → {to}");
            }
        }
        return null;
    }

    static string NormalizeUnit(string raw) => raw.Trim().ToLowerInvariant().TrimStart('°') switch
    {
        "мм" => "mm", "см" => "cm", "м" => "m", "км" => "km", "дюйм" or "дюймов" or "inch" or "inches" => "in",
        "фут" or "футов" or "feet" => "ft", "миль" or "мили" or "mile" or "miles" => "mi",
        "г" or "гр" => "g", "кг" => "kg", "фунт" or "фунтов" or "lbs" => "lb",
        "кб" => "kb", "мб" => "mb", "гб" => "gb", "тб" => "tb",
        "сек" or "sec" => "s", "мин" => "min", "ч" or "hr" or "hrs" or "hours" => "h", "дн" or "days" => "d",
        "celsius" or "ц" => "c", "fahrenheit" => "f", "kelvin" => "k",
        var other => other
    };

    static bool TryParseDouble(string s, out double value) =>
        double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    static string FormatNumber(double val)
    {
        if (Math.Abs(val) < 1e-12) val = 0;
        double rounded = Math.Round(val, 6);
        if (Math.Abs(rounded - Math.Round(rounded)) < 1e-9 && Math.Abs(rounded) < 1e15)
            return ((long)Math.Round(rounded)).ToString(CultureInfo.InvariantCulture);
        return rounded.ToString("0.######", CultureInfo.InvariantCulture);
    }

    static bool TryEvalMath(string expr, out double result)
    {
        result = 0;
        try
        {
            var parser = new MathParser(expr.Replace('×', '*').Replace('÷', '/').Replace('−', '-'));
            double val = parser.ParseExpression();
            if (!parser.AtEnd) return false;
            result = val;
            return true;
        }
        catch { return false; }
    }

    ref struct MathParser(string text)
    {
        readonly string s = text;
        int pos = 0;

        public bool AtEnd { get { SkipWs(); return pos >= s.Length; } }

        void SkipWs() { while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++; }

        char Peek() { SkipWs(); return pos < s.Length ? s[pos] : '\0'; }

        public double ParseExpression()
        {
            double left = ParseTerm();
            while (true)
            {
                char c = Peek();
                if (c == '+') { pos++; left += ParseTerm(); }
                else if (c == '-') { pos++; left -= ParseTerm(); }
                else break;
            }
            return left;
        }

        double ParseTerm()
        {
            double left = ParsePower();
            while (true)
            {
                char c = Peek();
                if (c == '*') { pos++; left *= ParsePower(); }
                else if (c == '/') { pos++; double r = ParsePower(); if (r == 0) throw new DivideByZeroException(); left /= r; }
                else if (c == '%') { pos++; double r = ParsePower(); if (r == 0) throw new DivideByZeroException(); left %= r; }
                else break;
            }
            return left;
        }

        double ParsePower()
        {
            double left = ParseUnary();
            if (Peek() == '^') { pos++; return Math.Pow(left, ParsePower()); }
            return left;
        }

        double ParseUnary()
        {
            char c = Peek();
            if (c == '+') { pos++; return ParseUnary(); }
            if (c == '-') { pos++; return -ParseUnary(); }
            return ParsePrimary();
        }

        double ParsePrimary()
        {
            char c = Peek();
            if (c == '(')
            {
                pos++;
                double val = ParseExpression();
                if (Peek() != ')') throw new FormatException();
                pos++;
                return val;
            }
            if (char.IsDigit(c) || c == '.')
                return ParseNumber();
            if (char.IsLetter(c))
                return ParseIdent();
            throw new FormatException();
        }

        double ParseNumber()
        {
            SkipWs();
            int start = pos;
            bool hasSep = false;
            while (pos < s.Length)
            {
                char ch = s[pos];
                if (char.IsDigit(ch)) { pos++; continue; }
                // Allow '.' or ',' as decimal separator (unless ',' is a function argument separator inside ident(...))
                if ((ch == '.' || ch == ',') && !hasSep && pos + 1 < s.Length && char.IsDigit(s[pos + 1]))
                {
                    hasSep = true;
                    pos++;
                    continue;
                }
                break;
            }
            string num = s[start..pos].Replace(',', '.');
            if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                throw new FormatException();
            return v;
        }

        double ParseIdent()
        {
            SkipWs();
            int start = pos;
            while (pos < s.Length && char.IsLetter(s[pos])) pos++;
            string name = s[start..pos].ToLowerInvariant();
            if (name == "pi") return Math.PI;
            if (name == "e") return Math.E;
            if (Peek() != '(') throw new FormatException();
            pos++;
            var args = new List<double> { ParseExpression() };
            while (Peek() == ',' || Peek() == ';')
            {
                pos++;
                args.Add(ParseExpression());
            }
            if (Peek() != ')') throw new FormatException();
            pos++;

            return (name, args.Count) switch
            {
                ("sqrt", 1) => Math.Sqrt(args[0]),
                ("abs", 1) => Math.Abs(args[0]),
                ("round", 1) => Math.Round(args[0]),
                ("round", 2) => Math.Round(args[0], (int)args[1]),
                ("floor", 1) => Math.Floor(args[0]),
                ("ceil", 1) => Math.Ceiling(args[0]),
                ("sin", 1) => Math.Sin(args[0]),
                ("cos", 1) => Math.Cos(args[0]),
                ("tan", 1) => Math.Tan(args[0]),
                ("log", 1) => Math.Log10(args[0]),
                ("ln", 1) => Math.Log(args[0]),
                ("min", >= 2) => Min(args),
                ("max", >= 2) => Max(args),
                _ => throw new FormatException()
            };
        }

        static double Min(List<double> list) { double m = list[0]; for (int i = 1; i < list.Count; i++) if (list[i] < m) m = list[i]; return m; }
        static double Max(List<double> list) { double m = list[0]; for (int i = 1; i < list.Count; i++) if (list[i] > m) m = list[i]; return m; }
    }
}
