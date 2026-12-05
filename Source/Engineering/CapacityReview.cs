using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CtrlDesk
{
    internal sealed class CapacityConditions
    {
        internal int Supply;              // 0 = 380 V 3상, 1 = 220 V 3상, 2 = 220 V 단상
        internal decimal Diversity = 1, Safety = 1.25m, Length = 30, DropLimit = 3;
        internal decimal? FaultKa;
        internal decimal? LineVolts;
        internal CableRoute Route = CableRoute.B2;
        internal int Ambient = 40;

        internal string Label
        {
            get
            {
                return (LineVolts.HasValue ? DesignUi.F(LineVolts.Value) + (Supply == 2 ? " V 단상" : " V 3상") :
                    Supply == 0 ? "380 V 3상" : Supply == 1 ? "220 V 3상" : "220 V 단상") + " · 부등률 " + DesignUi.F(Diversity) +
                    " · 안전율 " + DesignUi.F(Safety);
            }
        }
    }

    internal sealed class PastedLoads
    {
        internal EquipmentLoad[] Rows;
        internal string[] Notes;
    }

    internal sealed class CapacityResult
    {
        internal FeederResult Load;
        internal DropResult Drop;
        internal CableCandidate[] Cables;
        internal string[] Notes;
        internal CableCandidate Cable { get { return Drop == null || Drop.Choice == null ? null : Drop.Choice.Wire; } }
    }

    internal sealed class LocalFigures
    {
        internal decimal? Kw, Amps, Trip, CableSq, DropPercent;
        internal string KwBasis;
        internal bool Any { get { return Kw.HasValue || Amps.HasValue || Trip.HasValue || CableSq.HasValue || DropPercent.HasValue; } }
    }

    internal sealed class ReviewFinding
    {
        internal string Item, Mine, Theirs, Note;
        internal bool Differs;
        internal bool Incomparable;
    }

    // Pasted load list → feeder load → main breaker → cable and voltage drop, then a side-by-side check of the
    // local team's figures. Only differences are flagged, each with the reason a reviewer would write back.
    internal static class CapacityReview
    {
        internal const string Example = "부하명\t정격 kW\t수량\t역률\t효율 %\t수용률 %\n" +
            "메인 컨베이어 모터\t7.5\t2\t0.85\t90\t80\n히터\t5\t3\t1\t\t100\n제어반 SMPS\t0.48\t2\t0.95\t90\t100\n조명\t0.1\t6\t0.9\t\t100";

        private static readonly Regex Number = new Regex(@"[-+]?\d+(?:\.\d+)?");

        internal static PastedLoads Parse(string text, decimal fallbackPf = .9m)
        {
            var notes = new List<string>();
            var rows = new List<EquipmentLoad>();
            var lines = (text ?? "").Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToArray();
            if (lines.Length == 0) return new PastedLoads { Rows = new EquipmentLoad[0], Notes = new[] { "부하 목록을 붙여 넣으세요." } };
            var tabbed = lines.Any(l => l.IndexOf('\t') >= 0);
            Func<string, string[]> split = l => tabbed ? l.Split('\t') : l.Split(new[] { ',', ';' });
            int name = 0, rating = 1, qty = 2, pf = 3, eff = 4, demand = 5;
            var apparentColumn = false;
            var outputColumn = false;
            var wattColumn = false;
            var first = split(lines[0]).Select(c => c.Trim().ToLowerInvariant().Replace(" ", "")).ToArray();
            var header = first.Length > 0 && first.Count(c => c.Length > 0 && !Number.IsMatch(c)) == first.Count(c => c.Length > 0);
            if (header)
            {
                name = rating = qty = pf = eff = demand = -1;
                for (var i = 0; i < first.Length; i++)
                {
                    var h = first[i];
                    if (h.Length == 0) continue;
                    if (h.Contains("kva") && rating < 0) { rating = i; apparentColumn = true; }
                    else if (h.Contains("역률") || h == "pf" || h.Contains("cos")) pf = i;
                    else if (h.Contains("효율") || h.StartsWith("eff")) eff = i;
                    else if (h.Contains("수용") || h.Contains("demand")) demand = i;
                    else if (h.Contains("수량") || h.Contains("qty") || h == "ea" || h.Contains("대수") || h.Contains("quantity")) qty = i;
                    else if (rating < 0 && (h.Contains("kw") || h.Contains("정격") || h.Contains("용량") || h.Contains("출력") || h.Contains("power") || h.Contains("rating") || h == "w" || h.Contains("(w)")))
                    { rating = i; outputColumn = h.Contains("출력") || h.Contains("output"); wattColumn = !h.Contains("kw") && (h == "w" || h.Contains("(w)")); }
                    else if (name < 0 && (h.Contains("부하") || h.Contains("명") || h.Contains("name") || h.Contains("item") || h.Contains("설비") || h.Contains("장비") || h.Contains("description")))
                        name = i;
                }
                if (rating < 0) return new PastedLoads { Rows = new EquipmentLoad[0], Notes = new[] { "제목 줄에서 정격(kW 또는 kVA) 열을 찾지 못했어요." } };
                if (name < 0) name = rating == 0 ? -1 : 0;
                lines = lines.Skip(1).ToArray();
            }
            else if (first.Length > 0 && Number.IsMatch(first[0]) && !Regex.IsMatch(first[0], "[가-힣a-df-z]"))
            {
                // No header and no load names: the first column is already the rating.
                name = -1;
                rating = 0;
                qty = 1;
                pf = 2;
                eff = 3;
                demand = 4;
            }
            int missingPf = 0, skipped = 0, fractionDemand = 0;
            foreach (var line in lines)
            {
                var cells = split(line).Select(c => c.Trim()).ToArray();
                Func<int, string> cell = i => i >= 0 && i < cells.Length ? cells[i] : "";
                var rated = Read(cell(rating), tabbed);
                if (!rated.HasValue || rated.Value <= 0) { skipped++; continue; }
                var raw = cell(rating).ToLowerInvariant();
                var load = new EquipmentLoad
                {
                    Name = name >= 0 && name != rating && cell(name).Length > 0 ? cell(name) : "부하 " + (rows.Count + 1),
                    Basis = apparentColumn || raw.Contains("kva") ? PowerBasis.InputKva : PowerBasis.InputKw,
                    Rating = wattColumn || raw.EndsWith("w") && !raw.EndsWith("kw") && !raw.Contains("kva") ? rated.Value / 1000 : rated.Value,
                    Quantity = 1, PowerFactor = fallbackPf, Efficiency = 100, Demand = 100
                };
                var q = Read(cell(qty), tabbed);
                if (q.HasValue && q.Value >= 1) load.Quantity = Decimal.Round(q.Value);
                var p = Read(cell(pf), tabbed);
                if (p.HasValue && p.Value > 0) load.PowerFactor = p.Value > 1 ? p.Value / 100 : p.Value;
                else missingPf++;
                if (load.PowerFactor > 1) load.PowerFactor = 1;
                var e = Read(cell(eff), tabbed);
                if (e.HasValue && e.Value > 0)
                {
                    var percent = e.Value <= 1 ? e.Value * 100 : e.Value;
                    if (percent < 100 || outputColumn) { load.Basis = load.Basis == PowerBasis.InputKva ? load.Basis : PowerBasis.OutputKw; load.Efficiency = Math.Min(100, percent); }
                }
                var d = Read(cell(demand), tabbed);
                if (d.HasValue && d.Value > 0) { if (d.Value <= 1) { fractionDemand++; load.Demand = d.Value * 100; } else load.Demand = Math.Min(100, d.Value); }
                rows.Add(load);
            }
            if (missingPf > 0) notes.Add("역률이 없는 " + missingPf + "행은 " + DesignUi.F(fallbackPf) + "로 가정했어요.");
            if (fractionDemand > 0) notes.Add("수용률 1 이하 값 " + fractionDemand + "개는 비율로 보고 %로 바꿨어요.");
            if (skipped > 0) notes.Add("정격을 읽을 수 없는 " + skipped + "행은 뺐어요.");
            if (rows.Count == 0) notes.Add("계산할 부하가 없어요. 부하명·정격 kW 순서로 붙여 넣으세요.");
            return new PastedLoads { Rows = rows.ToArray(), Notes = notes.ToArray() };
        }

        private static decimal? Read(string text, bool tabbed)
        {
            if (String.IsNullOrWhiteSpace(text)) return null;
            var clean = text.Normalize(NormalizationForm.FormKC);
            clean = tabbed ? clean.Replace(",", "") : clean;
            var m = Number.Match(clean);
            decimal value;
            if (!m.Success || !Decimal.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return null;
            return value;
        }

        internal static CapacityResult Evaluate(EquipmentLoad[] rows, CapacityConditions c)
        {
            if (rows == null || rows.Length == 0) throw new PlannerInputException("계산할 부하가 없어요.");
            if (c.Supply < 0 || c.Supply > 2) throw new PlannerInputException("계통을 선택하세요.");
            var notes = new List<string>();
            var load = FeederLoad.Design(FeederLoad.Equipment(rows), c.Diversity, c.Safety, c.Supply, c.FaultKa,c.LineVolts);
            if (load.Trip == 0) notes.Add("설계전류가 WS-V 고정 트립 표(630 A)를 넘거나 0이에요. 메인 차단기는 따로 선정하세요.");
            else if (load.Breaker == null) notes.Add(load.Volts != 220 && load.Volts != 380 ? "직접 입력 전압에서 AT는 전류표 후보입니다. 해당 전압의 Icu·품번을 확인하세요." : "입력한 단락전류를 견디는 같은 정격의 WS-V 기종이 없어요.");
            var input = new DropInputs { Circuit = load.Phase, Cable = DropCable.Metric, Volts = load.Volts, Amps = load.DesignAmps,
                Length = c.Length, Limit = c.DropLimit, PowerFactor = load.PowerFactor <= 0 ? 1 : load.PowerFactor, Reactance = .08m,
                ConductorTemp = 70, Derating = 1, ProtectionAmps = load.Trip, Route = c.Route, Ambient = c.Ambient };
            var cables = input.Options();
            DropResult drop = null;
            if (load.DesignAmps > 0)
            {
                drop = VoltageDrop.Check(input, cables, -1);
                if (drop.Choice == null) notes.Add("120 SQ까지의 표 범위로는 허용전류와 전압강하를 함께 만족하지 못해요. 병렬 포설이나 다른 표를 검토하세요.");
            }
            return new CapacityResult { Load = load, Drop = drop, Cables = cables, Notes = notes.ToArray() };
        }

        private static DropInputs Inputs(CapacityResult r, CapacityConditions c, decimal protection)
        {
            return new DropInputs { Circuit = r.Load.Phase, Cable = DropCable.Metric, Volts = r.Load.Volts, Amps = r.Load.DesignAmps,
                Length = c.Length, Limit = c.DropLimit, PowerFactor = r.Load.PowerFactor <= 0 ? 1 : r.Load.PowerFactor, Reactance = .08m,
                ConductorTemp = 70, Derating = 1, ProtectionAmps = protection, Route = c.Route, Ambient = c.Ambient };
        }

        internal static decimal? Area(string size)
        {
            if (String.IsNullOrWhiteSpace(size)) return null;
            var m = Number.Match(size);
            decimal value;
            return m.Success && Decimal.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : (decimal?)null;
        }

        private static bool Near(decimal a, decimal b, decimal relative)
        {
            var scale = Math.Max(Math.Abs(a), Math.Abs(b));
            return scale == 0 || Math.Abs(a - b) <= scale * relative;
        }

        internal static ReviewFinding[] Compare(CapacityResult mine, LocalFigures theirs, CapacityConditions c)
        {
            var list = new List<ReviewFinding>();
            if (mine == null || theirs == null) return list.ToArray();
            var load = mine.Load;
            if (theirs.Kw.HasValue)
            {
                var canConvert = theirs.KwBasis == "convert" && load.TotalKw > 0;
                var comparable = canConvert || theirs.KwBasis == "peak";
                var value = canConvert ? theirs.Kw.Value * load.PeakKw / load.TotalKw : theirs.Kw.Value;
                var ok = Near(value,load.PeakKw,.05m);
                list.Add(new ReviewFinding { Item = "부하 전력", Mine = DesignUi.F(load.PeakKw, "0.##") + " kW 피크", Theirs = DesignUi.F(theirs.Kw.Value) + " kW 원문",
                    Incomparable = !comparable, Differs = comparable && !ok,
                    Note = !comparable ? "기준 확인 필요" : (canConvert ? "동일 부하 구성으로 환산 " + DesignUi.F(value) + " kW · " : "") + (ok ? "일치 (±5%)" : "피크 값 차이") });
            }
            if (theirs.Amps.HasValue)
            {
                var ok = Near(theirs.Amps.Value, load.DesignAmps, .05m);
                list.Add(new ReviewFinding { Item = "설계전류", Mine = DesignUi.F(load.DesignAmps, "0.#") + " A", Theirs = DesignUi.F(theirs.Amps.Value) + " A",
                    Differs = !ok, Note = ok ? "일치 (±5%)" : theirs.Amps.Value < load.DesignAmps ? "작게 잡음 · 안전율 " + DesignUi.F(c.Safety) + " 포함 여부 확인" : "크게 잡음 · 여유 근거 확인" });
            }
            if (theirs.Trip.HasValue)
            {
                var trip = theirs.Trip.Value;
                string note;
                var differs = true;
                if (trip < load.DesignAmps) note = "설계전류 " + DesignUi.F(load.DesignAmps, "0.#") + " A보다 작아 부족";
                else if (load.Trip > 0 && trip == load.Trip) { note = "일치"; differs = false; }
                else if (load.Trip > 0 && trip > load.Trip) note = "내 후보 " + load.Trip + " AT보다 큼 · 케이블 보호 협조 확인";
                else note = "표준 정격과 다름 · 제조사 표 확인";
                list.Add(new ReviewFinding { Item = "메인 차단기", Mine = load.Trip > 0 ? load.Trip + " AT" + (load.Breaker != null ? " (" + load.Breaker.Model + ")" : "") : "선정 불가",
                    Theirs = DesignUi.F(trip) + " AT", Differs = differs, Note = note });
            }
            if (theirs.CableSq.HasValue && mine.Cables.Length > 0)
            {
                var index = Array.FindIndex(mine.Cables, x => Area(x.Size) == theirs.CableSq.Value);
                var mineCable = mine.Cable;
                var mineText = mineCable == null ? "표 범위 초과" : mineCable.Size;
                if (index < 0)
                    list.Add(new ReviewFinding { Item = "케이블", Mine = mineText, Theirs = DesignUi.F(theirs.CableSq.Value) + " SQ", Differs = true,
                        Note = "IEC 표준 단면적이 아니에요 · 규격 확인" });
                else
                {
                    var protection = theirs.Trip.HasValue && theirs.Trip.Value >= load.DesignAmps ? theirs.Trip.Value : load.Trip;
                    var reading = load.DesignAmps > 0 ? VoltageDrop.Check(Inputs(mine, c, protection), mine.Cables, index).Start : null;
                    var problems = new List<string>();
                    if (reading != null && !reading.MeetsCurrent)
                        problems.Add("허용전류 " + DesignUi.F(reading.Wire.Permitted, "0.#") + " A < " + (protection > load.DesignAmps ? "차단기 " + DesignUi.F(protection) + " A" : "설계전류 " + DesignUi.F(load.DesignAmps, "0.#") + " A"));
                    if (reading != null && !reading.MeetsDrop)
                        problems.Add("전압강하 " + DesignUi.F(reading.Percent, "0.##") + "% > 허용 " + DesignUi.F(c.DropLimit) + "%");
                    var same = mineCable != null && Area(mineCable.Size) == theirs.CableSq.Value;
                    string note;
                    if (problems.Count > 0) note = String.Join(" · ", problems);
                    else if (same) note = "일치";
                    else note = "조건은 만족 · 내 후보보다 " + (mineCable != null && Area(mineCable.Size) < theirs.CableSq.Value ? "굵음 (여유 근거 확인)" : "가늚");
                    list.Add(new ReviewFinding { Item = "케이블", Mine = mineText, Theirs = DesignUi.F(theirs.CableSq.Value) + " SQ" +
                        (reading != null ? " · " + DesignUi.F(reading.Percent, "0.##") + "%" : ""), Differs = !same || problems.Count > 0, Note = note });
                }
            }
            if (theirs.DropPercent.HasValue && mine.Drop != null && mine.Drop.Choice != null)
            {
                var my = mine.Drop.Choice.Percent;
                var ok = Math.Abs(theirs.DropPercent.Value - my) <= .3m;
                list.Add(new ReviewFinding { Item = "전압강하", Mine = DesignUi.F(my, "0.##") + "%", Theirs = DesignUi.F(theirs.DropPercent.Value) + "%",
                    Differs = !ok || theirs.DropPercent.Value > c.DropLimit,
                    Note = theirs.DropPercent.Value > c.DropLimit ? "허용 " + DesignUi.F(c.DropLimit) + "% 초과" : ok ? "일치 (±0.3%p)" : "길이·케이블 조건 차이 확인" });
            }
            return list.ToArray();
        }

        internal static string Summary(PastedLoads loads, CapacityResult r, CapacityConditions c, ReviewFinding[] findings)
        {
            var text = new StringBuilder();
            text.AppendLine("[용량 검토] " + c.Label);
            if (r == null) { text.AppendLine("계산 결과 없음"); return text.ToString(); }
            var l = r.Load;
            text.AppendLine("부하 " + loads.Rows.Length + "건 · 설비 " + DesignUi.F(l.TotalKva, "0.#") + " kVA · 최대 " + DesignUi.F(l.PeakKw, "0.#") +
                " kW / " + DesignUi.F(l.PeakKva, "0.#") + " kVA · 역률 " + DesignUi.F(l.PowerFactor, "0.00"));
            text.AppendLine("설계전류 " + DesignUi.F(l.DesignAmps, "0.#") + " A → 메인 차단기 " +
                (l.Trip > 0 ? l.Trip + " AT" + (l.Breaker != null ? " (" + l.Breaker.Model + ", Icu " + DesignUi.F(l.Breaker.Icu) + " kA)" : "") : "선정 불가"));
            if (r.Drop != null && r.Drop.Choice != null)
                text.AppendLine("케이블 " + r.Drop.Choice.Wire.Size + " (" + c.Route + ", " + c.Ambient + " °C, 편도 " + DesignUi.F(c.Length) + " m) · 강하 " +
                    DesignUi.F(r.Drop.Choice.Percent, "0.##") + "% / 허용 " + DesignUi.F(c.DropLimit) + "%");
            var flagged = findings == null ? new ReviewFinding[0] : findings.Where(f => f.Differs).ToArray();
            if (findings != null && findings.Length > 0)
            {
                text.AppendLine("비교한 항목 " + findings.Count(f=>!f.Incomparable) + " / 5 · 검토 의견 (" + flagged.Length + "건)");
                foreach (var f in findings) text.AppendLine("- " + f.Item + "  현지 " + f.Theirs + " / 검토 " + f.Mine + " · " + f.Note);
            }
            foreach (var note in loads.Notes.Concat(r.Notes)) text.AppendLine("※ " + note);
            text.AppendLine("※ 기준: WS-V 고정 트립 정격표, IEC 60204-1 70 °C PVC 구리 허용전류. 기동전류·단락 협조·고객 시방은 별도 확인.");
            return text.ToString().TrimEnd();
        }
    }
}
