using System;
using System.Globalization;

namespace CtrlDesk
{
    internal sealed class MachineResult
    {
        internal readonly string Value, Detail;
        internal MachineResult(string value, string detail) { Value = value; Detail = detail; }
    }

    internal static class MachineSizing
    {
        internal const string SupplyGuide = "https://www.ia.omron.com/products/family/3178/lineup.html";
        internal const string ServoGuide = "https://dl.mitsubishielectric.com/dl/fa/document/catalog/servo/l03058/l03058engk.pdf";
        internal const string ServoCalculation = "https://dl.mitsubishielectric.com/dl/fa/document/catalog/servo/l03086/l03086engh.pdf";
        internal const string PhotoGuide = "https://www.ia.omron.com/products/family/407/specification.html";
        internal const string AnalogGuide = "https://www.ia.omron.com/products/family/3107/specification.html";
        internal const string SafetyGuide = "https://www.ia.omron.com/product/cautions/10/precautions_for_correct_use.html";
        internal static string F(double n) {return n.ToString("#,0.####",CultureInfo.InvariantCulture);}

        internal static MachineResult Supply(double plc, double sensors, double sensorMa, double coils, double coilW, double other, double margin, double available)
        {
            if(sensors != Math.Floor(sensors) || coils != Math.Floor(coils))throw new PlannerInputException("장치 수량은 정수로 입력하세요.");
            if((sensors>0 && sensorMa<=0)||(coils>0 && coilW<=0))throw new PlannerInputException("수량을 적은 장치의 소비전류 또는 전력을 입력하세요.");
            var steady=plc+sensors*sensorMa/1000+coils*coilW/24+other;
            if(steady<=0 || available<=0 || available>100)throw new PlannerInputException("부하와 사용 가능 출력률(0 초과 100% 이하)을 확인하세요.");
            var rated=steady*(1+margin/100)*100/available;
            var powers=new[]{15,30,60,120,240,480};
            var amps=new[]{.65,1.3,2.5,5,10,20};
            var i=Array.FindIndex(amps,a=>a>=rated);
            var name=i<0?"단일 480 W 표 범위 초과":"S8VK-G"+powers[i].ToString("000")+"24 · "+powers[i]+" W";
            return new MachineResult(name,"24 V 동시 부하 "+F(steady)+" A / "+F(steady*24)+" W\n필요 정격 "+F(rated)+" A"+
                (i<0?"":" · 후보 정격 "+F(amps[i])+" A"));
        }

        // Manufacturer HG-KR 200 V table, without a brake. J values are in 10^-4 kg m².
        private sealed class Motor
        {
            internal string Model;
            internal int Watts;
            internal double Rated, Peak, J, Ratio;
            internal Motor(string id,int w,double rated,double peak,double j,double ratio)
            { Model=id;Watts=w;Rated=rated;Peak=peak;J=j;Ratio=ratio; }
        }
        private static readonly Motor[] Motors = {
            new Motor("HG-KR053",50,.16,.56,.045,17),new Motor("HG-KR13",100,.32,1.1,.0777,17),
            new Motor("HG-KR23",200,.64,2.2,.221,26),new Motor("HG-KR43",400,1.3,4.5,.371,25),
            new Motor("HG-KR73",750,2.4,8.4,1.26,17)
        };

        internal static MachineResult Servo(double loadTorque,double reflectedJ,double rpm,double ta,double run,double td,double idle,double margin)
        {
            if(rpm<=0 || ta<=0 || td<=0)throw new PlannerInputException("회전수 및 가감속 시간은 0보다 커야 합니다.");
            if(rpm>3000)throw new PlannerInputException("이 후보표는 정격속도 3,000 rpm 이하의 수평축에 적용합니다.");
            var omega=rpm*2*Math.PI/60;
            var reserve=1+margin/100;
            foreach(var motor in Motors)
            {
                var inertia=(reflectedJ+motor.J)*.0001;
                var accelerating=loadTorque+inertia*omega/ta;
                var decelerating=loadTorque-inertia*omega/td;
                var peak=Math.Max(accelerating,Math.Abs(decelerating));
                var rms=Math.Sqrt((accelerating*accelerating*ta+loadTorque*loadTorque*run+decelerating*decelerating*td)/(ta+run+td+idle));
                if(rms*reserve>motor.Rated || peak*reserve>motor.Peak || reflectedJ/motor.J>motor.Ratio)continue;
                return new MachineResult(motor.Model+" · "+motor.Watts+" W",
                    "여유율 포함 실효 "+F(rms*reserve)+" / 정격 "+F(motor.Rated)+" N·m\n피크 "+F(peak*reserve)+" / 최대 "+F(motor.Peak)+
                    " N·m\n부하/모터 관성비 "+F(reflectedJ/motor.J)+" / 권장 상한 "+motor.Ratio);
            }
            return new MachineResult("50–750 W 후보 없음","입력한 운전 사이클의 실효·피크 토크 또는 관성비가 HG-KR 후보 범위를 벗어납니다.");
        }

        internal static MachineResult Roll(double tension,double diameter,double speed,double reduction,double efficiency)
        {
            CheckDrive(diameter,reduction,efficiency);
            var torque=tension*diameter/2000/(reduction*efficiency/100);
            var rpm=speed/(Math.PI*diameter/1000)*reduction;
            return new MachineResult(F(torque)+" N·m  /  "+F(rpm)+" rpm","모터축 정속 토크·회전수 · 롤축 토크 "+F(tension*diameter/2000)+" N·m");
        }
        internal static MachineResult Screw(double force,double lead,double velocity,double reduction,double efficiency)
        {
            CheckDrive(lead,reduction,efficiency);
            var torque=force*lead/1000/(2*Math.PI*reduction*efficiency/100);
            return new MachineResult(F(torque)+" N·m  /  "+F(velocity*60/lead*reduction)+" rpm","입력 추력 기준 모터축 정속값 · 가감속 관성은 서보 용량에서 반영");
        }
        private static void CheckDrive(double dimension,double reduction,double efficiency)
        {
            if(dimension<=0 || reduction<=0 || efficiency<=0 || efficiency>100)throw new PlannerInputException("기구 치수·감속비와 효율(0 초과 100% 이하)을 확인하세요.");
        }
        internal static MachineResult Detection(double width,double gap,double speed,double ton,double toff,double filter,double scan)
        {
            if(width<=0 || gap<=0 || speed<=0 || scan<=0 || ton<=0 || toff<=0)
                throw new PlannerInputException("워크 치수·속도, 센서 ON/OFF 응답과 PLC 입력 주기는 0보다 커야 합니다.");
            var mmPerMs=speed/60;
            var on=width/mmPerMs;
            var off=gap/mmPerMs;
            var onMargin=on-ton-filter-scan;
            var offMargin=off-toff-filter-scan;
            return new MachineResult(onMargin>0 && offMargin>0?"ON·OFF 시간 여유 있음":"검출 누락 가능",
                "워크 통과 "+F(on)+" ms · ON 여유 "+F(onMargin)+" ms\n워크 간격 "+F(off)+" ms · OFF 여유 "+F(offMargin)+" ms");
        }
        internal static MachineResult Analog(double sample,double low,double high,double near,double far,double rawMin,double rawMax)
        {
            if(high==low || near==far || rawMin==rawMax)throw new PlannerInputException("신호·거리·PLC 양 끝값은 서로 달라야 합니다.");
            var fraction=(sample-low)/(high-low);
            if(fraction<0 || fraction>1)throw new PlannerInputException("측정 신호가 설정한 교정 범위를 벗어났습니다.");
            var raw=rawMin+(rawMax-rawMin)*fraction;
            return new MachineResult(F(near+(far-near)*fraction)+" mm","PLC 환산 "+F(Math.Round(raw,MidpointRounding.AwayFromZero))+" count · 스팬 "+F(fraction*100)+"%");
        }
        internal static MachineResult Safety(double sensor,double logic,double output,double machine)
        {
            if(sensor<=0 || logic<=0 || machine<=0)throw new PlannerInputException("센서·로직 최악 시간과 기계 실측 정지시간을 입력하세요.");
            var total=sensor+logic+output+machine;
            return new MachineResult(F(total)+" ms","전체 정지시간 "+F(total/1000)+" s\n신호 체인 "+F(sensor+logic+output)+" ms + 기계 정지 "+F(machine)+" ms");
        }
    }
}
