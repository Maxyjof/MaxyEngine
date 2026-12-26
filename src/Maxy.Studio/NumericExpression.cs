using System.Globalization;

namespace Maxy.Studio;

/// <summary>Bounded arithmetic grammar for numeric controls. Never invokes C# or project code.</summary>
internal static class NumericExpression
{
    public const string Hint = "支持表达式，例如 360/8、x*2、+=0.5。x 是每个对象的原值。";
    public const string Error = "数值表达式无效。请检查括号、除数、函数和结果范围。";

    public static bool TryFloat(string? text, float initial, out float value)
    {
        value = default;
        if (!TryDouble(text, initial, out var result)) return false;
        value = (float)result;
        return float.IsFinite(value);
    }

    public static bool TryInt(string? text, int initial, out int value)
    {
        value = default;
        if (!TryDouble(text, initial, out var result) || result is < int.MinValue or > int.MaxValue ||
            Math.Truncate(result) != result) return false;
        value = (int)result;
        return true;
    }

    public static bool TryDouble(string? text, double initial, out double value)
    {
        value = default;
        if (text is not { Length: > 0 and <= 512 }) return false;
        var source = text.AsSpan().Trim();
        char operation = '\0';
        if (source.Length >= 2 && source[1] == '=' && source[0] is '+' or '-' or '*' or '/')
        {
            operation = source[0];
            source = source[2..];
        }
        var parser = new Parser(source, initial);
        double operand = parser.Sum();
        if (!parser.AtEnd || !double.IsFinite(operand)) return false;
        value = operation switch
        {
            '+' => initial + operand,
            '-' => initial - operand,
            '*' => initial * operand,
            '/' => initial / operand,
            _ => operand
        };
        return double.IsFinite(value);
    }

    // NaN signals a parse or domain error. Check operands before applying a function
    // or exponent, as e.g. Math.Pow(NaN, 0) would otherwise silently succeed.
    ref struct Parser(ReadOnlySpan<char> text, double initial)
    {
        readonly ReadOnlySpan<char> input = text;
        readonly double original = initial;
        int pos, depth;
        char Current => pos < input.Length ? input[pos] : '\0';
        void Skip() { while (char.IsWhiteSpace(Current)) pos++; }
        public bool AtEnd { get { Skip(); return pos == input.Length; } }
        bool Eat(char token)
        {
            Skip();
            if (Current != token) return false;
            pos++;
            return true;
        }

        public double Sum()
        {
            double a = Product();
            while (double.IsFinite(a))
            {
                if (Eat('+')) a += Product();
                else if (Eat('-')) a -= Product();
                else break;
            }
            return a;
        }

        double Product()
        {
            double a = Unary();
            while (double.IsFinite(a))
            {
                if (Eat('*') || Eat('×')) a *= Unary();
                else if (Eat('/') || Eat('÷'))
                {
                    double b = Unary();
                    if (!double.IsFinite(b) || b == 0) return double.NaN;
                    a /= b;
                }
                else if (Eat('%'))
                {
                    double b = Unary();
                    if (!double.IsFinite(b) || b == 0) return double.NaN;
                    a %= b;
                }
                else break;
            }
            return a;
        }

        double Unary()
        {
            if (depth >= 32) return double.NaN;
            depth++;
            double a;
            if (Eat('-')) a = -Unary();
            else if (Eat('+')) a = Unary();
            else
            {
                a = Primary();
                if (double.IsFinite(a) && Eat('^'))
                {
                    double exponent = Unary();
                    a = double.IsFinite(exponent) ? Math.Pow(a, exponent) : double.NaN;
                }
            }
            depth--;
            return double.IsFinite(a) ? a : double.NaN;
        }

        double Primary()
        {
            if (Eat('('))
            {
                double value = Sum();
                return Eat(')') ? value : double.NaN;
            }
            if (Eat('π')) return Math.PI;
            int start = pos;
            if (char.IsAsciiLetter(Current))
            {
                while (char.IsAsciiLetterOrDigit(Current)) pos++;
                var name = input[start..pos].ToString().ToLowerInvariant();
                if (name == "x") return original;
                if (name == "pi") return Math.PI;
                if (name == "e") return Math.E;
                if (!Eat('(')) return double.NaN;
                double a = Sum();
                if (!double.IsFinite(a)) return double.NaN;
                if (Eat(','))
                {
                    double b = Sum();
                    if (!double.IsFinite(b) || !Eat(')')) return double.NaN;
                    return name switch
                    {
                        "min" => Math.Min(a, b), "max" => Math.Max(a, b), "pow" => Math.Pow(a, b),
                        "atan2" => Math.Atan2(a, b), _ => double.NaN
                    };
                }
                if (!Eat(')')) return double.NaN;
                return name switch
                {
                    "sqrt" => Math.Sqrt(a), "abs" => Math.Abs(a), "floor" => Math.Floor(a),
                    "ceil" => Math.Ceiling(a), "round" => Math.Round(a, MidpointRounding.AwayFromZero),
                    "sin" => Math.Sin(a), "cos" => Math.Cos(a), "tan" => Math.Tan(a),
                    "asin" => Math.Asin(a), "acos" => Math.Acos(a), "atan" => Math.Atan(a),
                    "rad" => a * (Math.PI / 180), "deg" => a * (180 / Math.PI),
                    "log" => Math.Log(a), "log10" => Math.Log10(a), "exp" => Math.Exp(a),
                    _ => double.NaN
                };
            }
            while (char.IsAsciiDigit(Current)) pos++;
            if (Current == '.')
            {
                pos++;
                while (char.IsAsciiDigit(Current)) pos++;
            }
            if (Current is 'e' or 'E')
            {
                pos++;
                if (Current is '+' or '-') pos++;
                while (char.IsAsciiDigit(Current)) pos++;
            }
            return double.TryParse(input[start..pos], NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                ? number : double.NaN;
        }
    }
}
