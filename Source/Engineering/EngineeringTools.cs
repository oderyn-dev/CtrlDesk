using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorkCalendar
{
    internal static class DesktopLink
    {
        internal static Uri GoogleQuery(string query)
        {
            query = (query ?? "").Trim();
            if (query.Length == 0) throw new PlannerInputException("Google에 검색할 내용을 입력하세요.");
            if (query.Length > 2048) throw new PlannerInputException("검색어는 2,048자까지 입력할 수 있어요.");
            return new Uri("https://www.google.com/search?q=" + Uri.EscapeDataString(query));
        }

        internal static void Open(Uri address)
        {
            try { Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true }); }
            catch (Win32Exception) { throw new PlannerInputException("Windows 기본 브라우저를 열 수 없어요."); }
            catch (InvalidOperationException) { throw new PlannerInputException("Windows 기본 브라우저를 열 수 없어요."); }
        }
    }

    internal sealed class DeskCalculator
    {
        private static readonly Regex Number = new Regex(@"\G(?:(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]*)?|\.[0-9]+)");
        private readonly string expression;
        private int position;

        private DeskCalculator(string expression) { this.expression = expression; }

        internal static decimal Evaluate(string input)
        {
            if (String.IsNullOrWhiteSpace(input) || input.Length > 256)
                throw new PlannerInputException("256자 이내의 계산식을 입력하세요.");
            var text = input.Normalize(NormalizationForm.FormKC).Replace('×', '*').Replace('÷', '/')
                .Replace('−', '-').Replace('x', '*').Replace('X', '*');
            var parser = new DeskCalculator(text);
            try
            {
                var value = parser.Sum();
                parser.SkipSpaces();
                if (parser.position != text.Length) throw SyntaxError();
                return value;
            }
            catch (DivideByZeroException) { throw new PlannerInputException("0으로 나눌 수 없어요."); }
            catch (OverflowException) { throw new PlannerInputException("계산 범위를 넘었어요."); }
        }

        private decimal Sum()
        {
            var value = Product();
            while (true)
            {
                if (Take('+')) value += Product();
                else if (Take('-')) value -= Product();
                else return value;
            }
        }

        private decimal Product()
        {
            var value = Factor();
            while (true)
            {
                if (Take('*')) value *= Factor();
                else if (Take('/')) value /= Factor();
                else return value;
            }
        }

        private decimal Factor()
        {
            if (Take('-')) return -Factor();
            if (Take('+')) return Factor();
            decimal value;
            if (Take('('))
            {
                value = Sum();
                if (!Take(')')) throw SyntaxError();
            }
            else
            {
                var token = Number.Match(expression, position);
                if (!token.Success) throw SyntaxError();
                value = Decimal.Parse(token.Value, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture);
                position += token.Length;
            }
            return Take('%') ? value / 100m : value;
        }

        private bool Take(char symbol)
        {
            SkipSpaces();
            if (position == expression.Length || expression[position] != symbol) return false;
            position++;
            return true;
        }

        private void SkipSpaces()
        {
            while (position < expression.Length && Char.IsWhiteSpace(expression[position])) position++;
        }

        private static PlannerInputException SyntaxError()
        {
            return new PlannerInputException("숫자, 사칙연산, 괄호 또는 %로 계산식을 입력하세요.");
        }
    }

    internal static class WireGauge
    {
        internal const int Largest = -3; // 4/0
        internal const int Smallest = 40;
        private const string GaugeToken = @"(?<g>[1-4]\s*/\s*0|0{1,4}|[1-9][0-9]?)";
        private const string AreaToken = @"(?<a>(?:[0-9]+(?:\.[0-9]+)?|\.[0-9]+))";
        private const string AreaUnit = @"(?:sq|mm\s*(?:\^?2)|스퀘어)";
        private static readonly Regex Gauge = new Regex(@"^(?:awg\s*#?\s*" + GaugeToken + @"|#?\s*" + GaugeToken + @"(?:\s*awg)?)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Area = new Regex(@"^(?:" + AreaUnit + @"\s*" + AreaToken + "|" + AreaToken + @"\s*" + AreaUnit + ")$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static double SquareMillimeters(int gauge)
        {
            // NBS Copper Wire Tables, American Wire Gauge diameter series (in millimeters).
            var diameter = 0.127 * Math.Pow(92, (36 - gauge) / 39.0);
            return Math.PI * diameter * diameter / 4;
        }

        internal static string GaugeLabel(int gauge)
        {
            return GaugeNumber(gauge) + " AWG";
        }

        private static string GaugeNumber(int gauge)
        {
            return gauge > 0 ? gauge.ToString(CultureInfo.InvariantCulture) :
                (1 - gauge).ToString(CultureInfo.InvariantCulture) + "/0";
        }

        internal static string GaugeRange(decimal squareMillimeters)
        {
            if ((double)squareMillimeters > SquareMillimeters(Largest)) return GaugeLabel(Largest) + " 초과";
            int smaller, larger;
            Bracket(squareMillimeters.ToString(CultureInfo.InvariantCulture), out smaller, out larger);
            return smaller == larger ? GaugeLabel(larger) : GaugeNumber(larger) + "–" + GaugeLabel(smaller) + " 사이";
        }

        internal static string AreaLabel(int gauge)
        {
            var area = SquareMillimeters(gauge);
            return area.ToString(area >= 100 ? "0.#" : area >= 1 ? "0.##" : area >= .1 ? "0.000" : "0.0000",
                CultureInfo.InvariantCulture);
        }

        internal static int ParseGauge(string input)
        {
            var text = (input ?? "").Trim().Normalize(NormalizationForm.FormKC);
            var match = Gauge.Match(text);
            if (match.Success)
            {
                var token = match.Groups["g"].Value;
                var gauge = token.Contains("/") ? 1 - (token[0] - '0') :
                    token[0] == '0' ? 1 - token.Length : Int32.Parse(token, CultureInfo.InvariantCulture);
                if (gauge >= Largest && gauge <= Smallest)
                    return gauge;
            }
            throw new PlannerInputException("40~4/0 범위의 AWG 호수를 입력하세요.");
        }

        internal static void Bracket(string input, out int smaller, out int larger)
        {
            var text = (input ?? "").Trim().Normalize(NormalizationForm.FormKC);
            var area = Area.Match(text);
            if (!area.Success) area = Area.Match(text + " SQ");
            double target;
            if (!area.Success || !Double.TryParse(area.Groups["a"].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out target)) throw new PlannerInputException("SQ 단면적을 숫자로 입력하세요.");
            // Match the displayed, rounded value too, so a forwards lookup can be reversed.
            for (var gauge = Smallest; gauge >= Largest; gauge--)
            {
                if (Double.Parse(AreaLabel(gauge), CultureInfo.InvariantCulture) == target)
                {
                    smaller = larger = gauge;
                    return;
                }
            }
            for (var gauge = Smallest; gauge > Largest; gauge--)
            {
                if (SquareMillimeters(gauge) <= target && target <= SquareMillimeters(gauge - 1))
                {
                    smaller = gauge;
                    larger = gauge - 1;
                    return;
                }
            }
            throw new PlannerInputException("조회 범위는 " + AreaLabel(Smallest) + "~" + AreaLabel(Largest) + " SQ예요.");
        }
    }
}
