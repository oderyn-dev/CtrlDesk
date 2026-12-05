using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CtrlDesk
{
    internal enum CircuitTarget { Amps, Power, Volts }
    internal enum CircuitUnit { W, KW, VA, KVA }

    internal sealed class CircuitReading
    {
        internal decimal Amps, Volts, Va;
        internal decimal? Watts;
        internal decimal Power(CircuitUnit unit)
        {
            bool active = unit == CircuitUnit.W || unit == CircuitUnit.KW;
            if (active && !Watts.HasValue) throw new PlannerInputException("유효전력 W를 구하려면 실제 역률을 입력하세요.");
            return (active ? Watts.Value : Va) / (unit == CircuitUnit.KW || unit == CircuitUnit.KVA ? 1000m : 1m);
        }
    }

    internal static class CircuitCurrents
    {
        internal const string ServoManual = "https://dl.mitsubishielectric.com/dl/fa/document/manual/servo/sh030106/sh030106t.pdf";
        internal const string MotorMatch = "https://dl.mitsubishielectric.com/dl/fa/document/catalog/servo/l03127/l03127enge.pdf#page=601";
        internal const string HfManual = "https://www.mitsubishielectric.com/dl/fa/document/manual/servo/sh030041/sh030041l.pdf";
        internal const string EatonCatalog = "https://www.eaton.com/content/dam/eaton/products/electrical-circuit-protection/molded-case-circuit-breakers/emea---nzm-moulded-case-circuit-braker/documentation/en/eaton-digital-nzm-catalog-ca013003en-en-us.pdf";
        // Fixed-trip NZMB1-AF...-NA, 20–125 A. This comparison concerns trip amperes only.
        internal static readonly decimal[] MainTrips = {20,25,30,35,40,45,50,60,70,80,90,100,110,125};

        internal static decimal Between(decimal value, decimal low, decimal high, string field)
        {
            if (value < low || value > high)
                throw new PlannerInputException(field + " 범위는 " + DesignUi.F(low,"0.######") + " ~ " + DesignUi.F(high) + "입니다.");
            return value;
        }

        internal static CircuitReading Solve(Circuit phase, CircuitTarget target, CircuitUnit unit,
            decimal volts, decimal amps, decimal power, decimal? pf)
        {
            bool active = unit == CircuitUnit.W || unit == CircuitUnit.KW;
            if (phase == Circuit.Dc) pf = 1;
            if (pf.HasValue) Between(pf.Value, .0001m, 1, "역률");
            if (active && !pf.HasValue) throw new PlannerInputException("교류의 W를 계산하려면 역률을 입력하세요. VA는 역률 없이 계산할 수 있습니다.");
            decimal factor = phase == Circuit.ThreePhase ? FeederLoad.RootThree : 1m;
            if (target != CircuitTarget.Volts) Between(volts,.000001m,1000000,"전압 (V)");
            if (target != CircuitTarget.Amps) Between(amps,target == CircuitTarget.Volts ? .000001m : 0m,1000000,"전류 (A)");
            if (target == CircuitTarget.Power)
            {
                decimal apparent = factor * volts * amps;
                return new CircuitReading { Volts=volts, Amps=amps, Va=apparent, Watts=apparent * pf };
            }
            Between(power,target == CircuitTarget.Volts ? .000001m : 0m,100000000,"전력");
            decimal scaled = power * (unit == CircuitUnit.KW || unit == CircuitUnit.KVA ? 1000m : 1m);
            decimal va = active ? scaled / pf.Value : scaled;
            if (target == CircuitTarget.Amps) amps = va / (factor * volts);
            else volts = va / (factor * amps);
            return new CircuitReading { Volts=volts, Amps=amps, Va=va, Watts=active ? scaled : va * pf };
        }

        internal static decimal DesignCurrent(decimal amps, decimal reservePercent)
        {
            Between(amps,0,1000000,"부하 전류 (A)");
            Between(reservePercent,0,400,"설계 여유 (%)");
            return amps * (1m + reservePercent / 100m);
        }

        internal static decimal? NextTrip(IEnumerable<decimal> ratings, decimal design, decimal? ceiling)
        {
            if (ceiling.HasValue) Between(ceiling.Value,.000001m,1000000,"허용 상한 (A)");
            if (design <= 0) return null;
            foreach (var trip in ratings.OrderBy(a => a))
                if (trip >= design && (!ceiling.HasValue || trip <= ceiling.Value)) return trip;
            return null;
        }

        internal static decimal[] Stock(string text)
        {
            var entries = (text ?? "").Split(new[]{',',' ',';'},StringSplitOptions.RemoveEmptyEntries);
            if (entries.Length == 0 || entries.Length > 70) throw new PlannerInputException("보유 CP 정격을 1, 2, 3처럼 입력하세요.");
            var ratings = new List<decimal>();
            foreach (var entry in entries)
            {
                decimal amp;
                if (!Decimal.TryParse(entry,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out amp) || amp <= 0 || amp > 10000)
                    throw new PlannerInputException("보유 CP 정격에는 0보다 큰 A 값을 입력하세요.");
                ratings.Add(amp);
            }
            return ratings.Distinct().OrderBy(a => a).ToArray();
        }
    }

    internal sealed class DrawingAxis
    {
        internal readonly string Motor, Amplifier;
        internal readonly decimal ShaftKw, DriveKw, InputA, OutputA, WithoutReactor, WithReactor;
        internal DrawingAxis(string motor, string amplifier, decimal shaftKw, decimal driveKw, decimal inputA, decimal outputA,
            decimal noReactor, decimal reactor)
        {
            Motor=motor;
            Amplifier=amplifier;
            ShaftKw=shaftKw;
            DriveKw=driveKw;
            InputA=inputA;
            OutputA=outputA;
            WithoutReactor=noReactor;
            WithReactor=reactor;
        }
        // SH(NA)030106-T 1-13, 11-76 (3-phase main input).
        internal static readonly DrawingAxis[] Models = {
            new DrawingAxis("HF-SP152B","MR-J4-200B",1.5m,2,10.5m,11,20,20),
            new DrawingAxis("HF-SP702B","MR-J4-700B",7,7,28.9m,37,75,60),
            new DrawingAxis("HG-KR73B","MR-J4-70B",.75m,.75m,3.8m,5.8m,15,10),
            new DrawingAxis("HF-SP102B","MR-J4-100B",1,1,5,6,15,10),
            new DrawingAxis("HF-SP202B","MR-J4-200B",2,2,10.5m,11,20,20),
            new DrawingAxis("HF-SP352B","MR-J4-350B",3.5m,3.5m,16,17,30,30),
            new DrawingAxis("HF-SP502B","MR-J4-500B",5,5,21.7m,28,50,50),
            new DrawingAxis("HG-KR053B","MR-J4-10B",.05m,.1m,.9m,1.1m,5,5),
            new DrawingAxis("HG-KR13B","MR-J4-10B",.1m,.1m,.9m,1.1m,5,5),
            new DrawingAxis("HG-KR23B","MR-J4-20B",.2m,.2m,1.5m,1.5m,5,5),
            new DrawingAxis("HG-KR43B","MR-J4-40B",.4m,.4m,2.6m,2.8m,10,5)
        };
    }

    internal sealed class DcBranch
    {
        public string Name { get; set; }
        public string Value { get; set; }
        public bool InAmps { get; set; }
        public decimal? DrawingCp { get; set; }
        public string Limit { get; set; }

        internal static DcBranch Row(string name, decimal? cp=null, string watts="")
        { return new DcBranch {Name=name, DrawingCp=cp, Value=watts, Limit=""}; }
        internal decimal? Current()
        {
            if (String.IsNullOrWhiteSpace(Value)) return null;
            decimal value = Parse(Value,"분기 소비값",0,1000000);
            return InAmps ? value : value / 24m;
        }
        internal static decimal Parse(string text, string label, decimal low, decimal high)
        {
            decimal n;
            if (!Decimal.TryParse((text ?? "").Trim().Normalize(System.Text.NormalizationForm.FormKC),
                NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n))
                throw new PlannerInputException(label+"에 숫자를 입력하세요.");
            return CircuitCurrents.Between(n,low,high,label);
        }
    }

    internal sealed class DcSupplySheet
    {
        public string Name { get; set; }
        public string Rated { get; set; }
        public List<DcBranch> Rows { get; set; }
        private static DcSupplySheet Make(string name, string rated, params DcBranch[] rows)
        { return new DcSupplySheet { Name=name, Rated=rated, Rows=rows.ToList() }; }
        internal static DcSupplySheet[] Examples()
        {
            return new[] {
                Make("연습 · 24 V 제어전원","",DcBranch.Row("PLC",null,"12"),DcBranch.Row("센서",null,"2.4"),DcBranch.Row("표시기")),
                Make("직접 구성 · 24 V 전원","",DcBranch.Row("PLC"),DcBranch.Row("센서"),DcBranch.Row("밸브 / 코일"))
            };
        }
    }
}
