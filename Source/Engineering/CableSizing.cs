using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;

namespace WorkCalendar
{
    internal enum CableRoute { B1, B2, Wall, OpenTray }
    internal enum LoadInput { Amps, DcPower, SinglePhasePower, ThreePhasePower }
    internal enum DropCable { Hookup, Multicore, Metric }

    internal sealed class CableCandidate
    {
        internal string Size, AlternateSize;
        internal decimal Required, Permitted, BaseRating, Resistance20, VoltageLimit;
    }

    internal static class CableSizing
    {
        // IEC 60204-1 table 6, power conductors, 70 °C PVC copper at 40 °C.
        // Columns: mm², B1, B2, C, E, then IEC 60228 class 5 plain copper maximum ohms/km at 20 °C.
        private static readonly decimal[,] Metric = {
            { .75m, 8.6m, 8.5m, 9.8m, 10.4m,26 }, { 1, 10.3m, 10.1m, 11.7m, 12.4m,19.5m },
            { 1.5m, 13.5m, 13.1m, 15.2m, 16.1m,13.3m }, { 2.5m, 18.3m, 17.4m, 21, 22,7.98m },
            { 4, 24, 23, 28, 30,4.95m }, { 6, 31, 30, 36, 37,3.30m }, { 10, 44, 40, 50, 52,1.91m },
            { 16, 59, 54, 66, 70,1.21m }, { 25, 77, 70, 84, 88,.780m }, { 35, 96, 86, 104, 110,.554m },
            { 50, 117, 103, 125, 133,.386m }, { 70, 149, 130, 160, 171,.272m }, { 95, 180, 156, 194, 207,.206m },
            { 120, 208, 179, 225, 240,.161m }
        };
        private static readonly decimal[] TemperatureFactors = { 1.15m, 1.08m, 1m, .91m, .82m, .71m, .58m };

        // UL 508A table 28.1, panel power circuits, copper only. Gauge, 60 °C and 75 °C columns.
        // A zero means the source gives no value for that combination.
        private static readonly int[,] Panel = {
            { 14, 15, 15 }, { 12, 20, 20 }, { 10, 30, 30 }, { 8, 40, 50 }, { 6, 55, 65 },
            { 4, 70, 85 }, { 3, 85, 100 }, { 2, 95, 115 }, { 1, 110, 130 },
            { 0, 0, 150 }, { -1, 0, 175 }, { -2, 0, 200 }, { -3, 0, 230 }
        };

        // ONAMBA UL 1015. The catalog supplies both the nominal stranded cross-section
        // and the reference current at 30 °C. These are specific to this product.
        private static readonly decimal[,] Onamba1015 = {
            { 22, .34m, 11.1m,57.5m }, { 20, .52m, 14.4m,36.8m }, { 18, .83m, 19.2m,23.4m },
            { 16, 1.31m, 26,14.1m }, { 14, 2.08m, 34.8m,8.93m }, { 12, 3.45m, 46.4m,6.06m }, { 10, 5.52m, 58.5m,3.8m }
        };

        // KURAMO KVC-36 (unshielded), catalog p. 48. Columns are the physical
        // core counts. A zero denotes a combination the manufacturer does not list.
        internal static readonly int[] MulticoreCounts = {
            2, 3, 4, 5, 6, 7, 8, 10, 12, 14, 15, 16, 20, 24, 25, 26, 30, 36, 40, 50, 60, 64
        };
        private static readonly decimal[] MulticoreAreas = { .1m, .2m, .3m, .5m };
        private static readonly int[] MulticoreGauges = { 28, 25, 23, 20 };
        private static readonly decimal[] MulticoreResistance20 = { 231, 113, 62.3m, 34.3m };
        private static readonly int[,] MulticoreAmps = {
            { 3,3,3,3,2,2,2,2,2,2,2,2,2,1,0,0,1,1,1,1,1,1 },
            { 5,4,4,4,4,3,3,3,3,3,3,3,2,2,0,0,2,2,2,2,2,2 },
            { 7,6,6,5,5,5,5,4,4,4,4,4,4,3,0,0,3,3,3,3,2,2 },
            { 10,9,8,7,7,7,6,6,6,5,5,5,5,5,4,4,4,0,4,4,3,0 }
        };
        private static readonly decimal[] MulticoreTemperatureFactors = { 1, .97m, .93m, .89m, .86m, .82m, .77m };

        internal static CableCandidate HookupSize(decimal amps, decimal installationFactor)
        {
            Validate(amps, installationFactor);
            return FirstRated(HookupOptions(installationFactor), amps, "이 부하를 만족하는 규격이 ONAMBA UL 1015 표(22~10 AWG)에 없습니다.");
        }

        internal static IEnumerable<CableCandidate> HookupOptions(decimal factor)
        {
            Validate(1, factor);
            for (var row = 0; row < Onamba1015.GetLength(0); row++)
                yield return new CableCandidate { Size = WireGauge.GaugeLabel((int)Onamba1015[row,0]),
                    AlternateSize = Onamba1015[row,1].ToString("0.##", CultureInfo.InvariantCulture) + " SQ",
                    BaseRating = Onamba1015[row,2], Permitted = Onamba1015[row,2] * factor, Resistance20 = Onamba1015[row,3] };
        }

        internal static CableCandidate MulticoreSize(decimal ampsPerCore, int cores, int ambient, decimal installationFactor)
        {
            Validate(ampsPerCore, installationFactor);
            return FirstRated(MulticoreOptions(cores, ambient, installationFactor), ampsPerCore,
                "이 심수·온도에서 입력 전류를 만족하는 KVC-36 규격이 없습니다.");
        }

        internal static IEnumerable<CableCandidate> MulticoreOptions(int cores, int ambient, decimal installationFactor)
        {
            Validate(1, installationFactor);
            var column = Array.IndexOf(MulticoreCounts, cores);
            if (column < 0 || ambient < 30 || ambient > 60 || (ambient - 30) % 5 != 0)
                throw new PlannerInputException("제조사 표에서 심수와 주위 온도를 선택하세요.");
            var factor = MulticoreTemperatureFactors[(ambient - 30) / 5] * installationFactor;
            for (var row = 0; row < MulticoreAreas.Length; row++)
            {
                var rating = MulticoreAmps[row, column];
                if (rating > 0)
                    yield return new CableCandidate { Size = cores + "심 × " + MulticoreAreas[row].ToString("0.0", CultureInfo.InvariantCulture) + " SQ",
                        AlternateSize = WireGauge.GaugeLabel(MulticoreGauges[row]),
                        BaseRating = rating, Permitted = rating * factor, Resistance20 = MulticoreResistance20[row],
                        VoltageLimit = MulticoreAreas[row] == .5m ? 300 : 150 };
            }
        }

        internal static decimal LoadAmps(LoadInput mode, decimal amount, decimal volts, decimal powerFactor)
        {
            if (amount <= 0) throw new PlannerInputException("0보다 큰 부하 값을 입력하세요.");
            if (mode == LoadInput.Amps) return amount;
            if (volts <= 0) throw new PlannerInputException("전압은 0보다 커야 합니다.");
            if (mode == LoadInput.DcPower) powerFactor = 1;
            if (powerFactor <= 0 || powerFactor > 1) throw new PlannerInputException("역률은 0 초과 1 이하로 입력하세요.");
            decimal phase = mode == LoadInput.ThreePhasePower ? FeederLoad.RootThree : 1;
            return amount * 1000m / volts / powerFactor / phase;
        }

        internal static CableCandidate MetricSize(decimal amps, CableRoute route, int ambient, decimal grouping)
        {
            Validate(amps, grouping);
            return FirstRated(MetricOptions(route, ambient, grouping), amps, "이 조건에서는 120 SQ까지의 표 범위를 초과합니다.");
        }

        internal static IEnumerable<CableCandidate> MetricOptions(CableRoute route, int ambient, decimal grouping)
        {
            Validate(1, grouping);
            if (ambient < 30 || ambient > 60 || (ambient - 30) % 5 != 0 || !Enum.IsDefined(typeof(CableRoute), route))
                throw new PlannerInputException("표에 수록된 온도와 포설 방식을 선택하세요.");
            var factor = TemperatureFactors[(ambient - 30) / 5] * grouping;
            for (var row = 0; row < Metric.GetLength(0); row++)
            {
                var rating = Metric[row, (int)route + 1];
                yield return new CableCandidate { Size = Metric[row, 0].ToString("0.##", CultureInfo.InvariantCulture) + " SQ",
                    AlternateSize = WireGauge.GaugeRange(Metric[row, 0]), Resistance20 = Metric[row,5],
                    BaseRating = rating, Permitted = rating * factor };
            }
        }

        private static CableCandidate FirstRated(IEnumerable<CableCandidate> options, decimal amps, string problem)
        {
            var choice = options.FirstOrDefault(x => x.Permitted >= amps);
            if (choice == null) throw new PlannerInputException(problem);
            choice.Required = amps;
            return choice;
        }

        internal static CableCandidate PanelSize(decimal amps, int terminal, decimal installationFactor)
        {
            Validate(amps, installationFactor);
            if (terminal != 60 && terminal != 75) throw new PlannerInputException("단자와 전선의 온도 정격을 확인하세요.");
            var required = amps * 1.25m; // single continuous power load
            var column = terminal == 60 ? 1 : 2;
            for (var row = 0; row < Panel.GetLength(0); row++)
            {
                var rating = Panel[row, column];
                if (rating * installationFactor >= required)
                    return new CableCandidate { Size = WireGauge.GaugeLabel(Panel[row, 0]), BaseRating = rating,
                        AlternateSize = "약 " + WireGauge.AreaLabel(Panel[row, 0]) + " SQ",
                        Permitted = rating * installationFactor, Required = required };
            }
            throw new PlannerInputException("이 조건에서는 " + (terminal == 60 ? "1 AWG" : "4/0 AWG") + "까지의 표 범위를 초과합니다.");
        }

        private static void Validate(decimal amps, decimal factor)
        {
            if (amps <= 0) throw new PlannerInputException("0보다 큰 부하 전류를 입력하세요.");
            if (factor <= 0 || factor > 1) throw new PlannerInputException("보정계수는 0 초과 1 이하로 입력하세요.");
        }
    }
}
