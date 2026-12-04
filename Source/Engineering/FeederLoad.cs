using System;
using System.Collections.Generic;
using System.Linq;

namespace WorkCalendar
{
    internal enum PowerBasis { InputKw, InputKva, OutputKw }
    internal enum Circuit { Dc, SinglePhase, ThreePhase }

    internal sealed class FeederScenario
    {
        internal decimal Rating, Pf, Demand, Diversity, Safety, Length, DropLimit;
        internal int Supply;
        internal bool Apparent;
        internal FeederResult Calculate()
        {
            return FeederLoad.Design(FeederLoad.Quick(Rating,Apparent && Supply!=3,Supply==3?1:Pf,Demand),Diversity,Safety,Supply,null);
        }
    }

    internal sealed class EquipmentLoad
    {
        public string Name { get; set; }
        public PowerBasis Basis { get; set; }
        public decimal Rating { get; set; }
        public decimal Quantity { get; set; }
        public decimal PowerFactor { get; set; }
        public decimal Efficiency { get; set; }
        public decimal Demand { get; set; }
    }

    internal sealed class BreakerRating
    {
        internal readonly string Model;
        internal readonly decimal Icu, Ics;
        internal readonly int[] Trips;
        internal BreakerRating(string model, decimal icu, decimal ics, int[] trips)
        { Model = model; Icu = icu; Ics = ics; Trips = trips; }
    }

    internal sealed class FeederResult
    {
        internal decimal TotalKva, TotalKw, DemandKva, DemandKw, PeakKva, PeakKw, DesignAmps, PowerFactor;
        internal decimal TotalAmps, DemandAmps, PeakAmps, Volts;
        internal Circuit Phase;
        internal int Trip;
        internal BreakerRating Breaker;
    }

    internal static class FeederLoad
    {
        internal const decimal RootThree = 1.732050807568877293527446342m;
        internal const string Catalog = "https://dl.mitsubishielectric.com/dl/fa/document/catalog/lvcb/yn-c-0720/y0720j2309.pdf#page=22";
        private static readonly int[] Small = {3,4,5,6,10,15,16,20,25,30,32,40,50,60,63};
        private static readonly int[] Medium = {15,16,20,30,32,40,50,60,63,75,80,100,125};
        private static readonly int[] Large = {125,150,160,175,200,225,250};

        // WS-V catalog, fixed trips, pp. 2-5 to 2-10. For 220 V use the 230 V AC column.
        private static BreakerRating[] Ratings(bool at380)
        {
            return new[] {
                new BreakerRating("NF63-SV", at380 ? 7.5m : 15, at380 ? 7.5m : 15, Small),
                new BreakerRating("NF125-SV", at380 ? 30 : 50, at380 ? 30 : 50, Medium),
                new BreakerRating("NF250-SV", at380 ? 36 : 85, at380 ? 36 : 85, Large),
                new BreakerRating("NF400-SW", at380 ? 50 : 85, at380 ? 50 : 85, new[] {250,300,350,400}),
                new BreakerRating("NF630-SW", at380 ? 50 : 85, at380 ? 50 : 85, new[] {500,600,630}),
                new BreakerRating("NF63-HV", at380 ? 10 : 25, at380 ? 8 : 19, new[] {10,15,16,20,25,30,32,40,50,60,63}),
                new BreakerRating("NF125-HV", at380 ? 50 : 100, at380 ? 38 : 75, Medium),
                new BreakerRating("NF250-HV", at380 ? 75 : 100, at380 ? 75 : 100, Large)
            };
        }

        internal static FeederResult Quick(decimal rating, bool apparent, decimal pf, decimal demand)
        {
            Range(rating, 0, 100000, "설비 합계");
            Factor(pf, "역률");
            Range(demand, 0, 100, "수용률");
            var kva = apparent ? rating : rating / pf;
            return new FeederResult { TotalKva = kva, TotalKw = kva * pf, DemandKva = kva * demand / 100,
                DemandKw = kva * pf * demand / 100, PowerFactor = pf };
        }

        internal static FeederResult Equipment(IEnumerable<EquipmentLoad> rows)
        {
            decimal p = 0, q = 0, demandP = 0, demandQ = 0;
            foreach (var row in rows)
            {
                var label = String.IsNullOrWhiteSpace(row.Name) ? "부하" : row.Name;
                Range(row.Rating, 0, 100000, label + " 정격");
                Range(row.Quantity, 1, 10000, label + " 수량");
                if (row.Quantity != Decimal.Truncate(row.Quantity)) throw new PlannerInputException(label + " 수량은 정수로 입력하세요.");
                Factor(row.PowerFactor, label + " 역률");
                Range(row.Demand, 0, 100, label + " 수용률");
                decimal kw = row.Rating * row.Quantity;
                if (row.Basis == PowerBasis.OutputKw)
                {
                    Range(row.Efficiency, .01m, 100, label + " 효율(%)");
                    kw = kw * 100 / row.Efficiency;
                }
                if (row.Basis == PowerBasis.InputKva) kw *= row.PowerFactor;
                var kvar = kw * Sine(row.PowerFactor) / row.PowerFactor;
                p += kw;
                q += kvar;
                demandP += kw * row.Demand / 100;
                demandQ += kvar * row.Demand / 100;
            }
            var demand = Magnitude(demandP, demandQ);
            return new FeederResult { TotalKva = Magnitude(p,q), TotalKw = p, DemandKva = demand, DemandKw = demandP,
                PowerFactor = demand == 0 ? 1 : Math.Min(1, demandP / demand) };
        }

        internal static FeederResult Design(FeederResult load, decimal diversity, decimal margin, int supply, decimal? faultKa, decimal? lineVolts = null)
        {
            Range(diversity, 1, 10, "부등률");
            Range(margin, 1, 5, "안전율");
            if (supply < 0 || supply > 3) throw new PlannerInputException("계통 전압을 선택하세요.");
            if (faultKa.HasValue) Range(faultKa.Value, .001m, 1000, "예상 단락전류(kA)");
            load.Volts = supply == 3 ? 24 : supply == 0 ? 380 : 220;
            if (lineVolts.HasValue) { Range(lineVolts.Value,1,1000,"계통 전압 V"); load.Volts=lineVolts.Value; }
            load.Phase = supply == 3 ? Circuit.Dc : supply == 2 ? Circuit.SinglePhase : Circuit.ThreePhase;
            var divisor = load.Volts * (load.Phase == Circuit.ThreePhase ? RootThree : 1);
            load.PeakKva = load.DemandKva / diversity;
            load.PeakKw = load.DemandKw / diversity;
            load.TotalAmps = load.TotalKva * 1000 / divisor;
            load.DemandAmps = load.DemandKva * 1000 / divisor;
            load.PeakAmps = load.PeakKva * 1000 / divisor;
            load.DesignAmps = load.PeakAmps * margin;
            var catalog = Ratings(load.Volts == 380);
            load.Trip=0;
            load.Breaker=null;
            if (load.DesignAmps > 0 && load.Phase != Circuit.Dc)
            {
                load.Trip = catalog.SelectMany(x => x.Trips).Where(x => x >= load.DesignAmps).DefaultIfEmpty(0).Min();
                // A higher fault duty must never silently raise the protective trip setting.
                if (load.Volts == 220 || load.Volts == 380) load.Breaker = catalog.Where(x => Array.IndexOf(x.Trips, load.Trip) >= 0 && (!faultKa.HasValue || x.Icu >= faultKa))
                    .OrderBy(x => x.Icu).FirstOrDefault();
            }
            return load;
        }

        private static decimal Magnitude(decimal x, decimal y)
        { return y == 0 ? x : (decimal)Math.Sqrt(Math.Pow((double)x, 2) + Math.Pow((double)y, 2)); }

        internal static decimal Sine(decimal pf) { return (decimal)Math.Sqrt((double)(1 - pf * pf)); }
        internal static void Factor(decimal value, string label)
        { if (value <= 0 || value > 1) throw new PlannerInputException(label + "은 0 초과 1 이하로 입력하세요."); }
        internal static void Range(decimal value, decimal min, decimal max, string label)
        { if (value < min || value > max) throw new PlannerInputException(label + " 범위는 " + min + " ~ " + max + "입니다."); }
    }
}
