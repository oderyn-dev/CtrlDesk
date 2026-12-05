using System;
using System.Collections.Generic;
using System.Linq;

namespace CtrlDesk
{
    internal sealed class DropInputs
    {
        internal Circuit Circuit;
        internal DropCable Cable;
        internal decimal Volts, Amps, Length, Limit, PowerFactor, Reactance, ConductorTemp, Derating, ProtectionAmps;
        internal int Cores, Ambient;
        internal CableRoute Route;

        internal CableCandidate[] Options()
        {
            IEnumerable<CableCandidate> options;
            switch (Cable)
            {
                case DropCable.Hookup: options = CableSizing.HookupOptions(Derating);
                break;
                case DropCable.Multicore: options = CableSizing.MulticoreOptions(Cores, Ambient, Derating);
                break;
                default: options = CableSizing.MetricOptions(Route, Ambient, Derating);
                break;
            }
            return options.ToArray();
        }
    }

    internal sealed class DropReading
    {
        internal CableCandidate Wire;
        internal decimal DropVolts, Percent;
        internal bool MeetsCurrent, MeetsDrop, MeetsVoltage;
        internal bool Passes { get { return MeetsCurrent && MeetsDrop && MeetsVoltage; } }
    }

    internal sealed class DropResult
    {
        internal DropReading Start, Choice;
    }

    internal static class VoltageDrop
    {
        internal const string Reference = "https://www.electrical-installation.org/enwiki/Calculation_of_voltage_drop_in_steady_load_conditions";

        // One-way metres; equal outbound and return conductors for two-wire circuits.
        internal static DropResult Check(DropInputs input, CableCandidate[] options, int start)
        {
            FeederLoad.Range(input.Amps, .000001m, 1000000, "설계전류(A)");
            FeederLoad.Range(input.Volts, .001m, 1000, "회로 전압(V)");
            FeederLoad.Range(input.Length, .001m, 100000, "편도 길이(m)");
            FeederLoad.Range(input.Limit, .001m, 100, "허용 전압강하(%)");
            if (input.ProtectionAmps != 0 && input.ProtectionAmps < input.Amps)
                throw new PlannerInputException("입력한 보호기 정격이 설계전류보다 작습니다. 보호기 정격을 확인하세요.");
            var maxTemperature = input.Cable == DropCable.Hookup ? 105 : input.Cable == DropCable.Metric ? 70 : 80;
            FeederLoad.Range(input.ConductorTemp, input.Cable == DropCable.Hookup ? 30 : input.Ambient, maxTemperature, "운전 도체온도(°C)");
            if (input.Cable == DropCable.Multicore && input.Circuit == Circuit.ThreePhase && input.Cores < 3)
                throw new PlannerInputException("평형 3상 회선에는 최소 3심이 필요합니다.");
            if (options.Length == 0 || start < -1 || start >= options.Length) throw new PlannerInputException("시작 전선 규격을 선택하세요.");
            var ac = input.Circuit != Circuit.Dc;
            var pf = ac ? input.PowerFactor : 1;
            FeederLoad.Factor(pf, "회로 역률");
            if (ac) FeederLoad.Range(input.Reactance, 0, 10, "리액턴스(Ω/km)");
            var reactanceTerm = ac ? input.Reactance * FeederLoad.Sine(pf) : 0;
            var path = (input.Circuit == Circuit.ThreePhase ? FeederLoad.RootThree : 2) * input.Length / 1000;
            var tempFactor = 1 + .00393m * (input.ConductorTemp - 20);
            var readings = options.Select(wire =>
            {
                var drop = path * input.Amps * (wire.Resistance20 * tempFactor * pf + reactanceTerm);
                var percent = 100 * drop / input.Volts;
                var maxV = input.Cable == DropCable.Hookup ? (ac ? 600 : 750) : wire.VoltageLimit;
                return new DropReading { Wire = wire, DropVolts = drop, Percent = percent, MeetsDrop = percent <= input.Limit,
                    MeetsCurrent = wire.Permitted >= Math.Max(input.Amps,input.ProtectionAmps), MeetsVoltage = maxV == 0 || input.Volts <= maxV };
            }).ToArray();
            if (start == -1)
            {
                start = Array.FindIndex(readings, r => r.MeetsCurrent && r.MeetsVoltage);
                if (start < 0) start = readings.Length - 1;
            }
            return new DropResult { Start = readings[start], Choice = readings.Skip(start).FirstOrDefault(r => r.Passes) };
        }
    }
}
