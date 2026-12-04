using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace CtrlDesk
{
    internal sealed class MachinePanel : StackPanel
    {
        private sealed class Field
        {
            internal string Label, Initial, Example;
            internal bool Signed;
            internal Field(string label,string initial,string example,bool signed=false)
            {Label=label;Initial=initial;Example=example;Signed=signed;}
        }

        private readonly List<string> titles=new List<string>();
        private readonly List<UIElement> forms=new List<UIElement>();
        internal MachinePanel()
        {
            Add("24 V 제어전원 · SMPS 용량","PLC·HMI와 기타 부하는 각각 합계값입니다. 코일은 동시에 켜지는 수량을 사용하세요. 출력률은 온도·설치 조건별 제조사 곡선을 적용하며 돌입전류는 별도 확인하세요.",
                MachineSizing.SupplyGuide,v=>MachineSizing.Supply(v[0],v[2],v[3],v[4],v[5],v[1],v[6],v[7]),
                new Field("PLC·HMI 합계 (A)","0","1.2"),new Field("기타 동시 부하 (A)","0","0.4"),
                new Field("센서 수량","0","24"),new Field("센서당 소비전류 (mA)","0","30"),
                new Field("동시 여자 코일 수","0","8"),new Field("코일당 전력 (W)","0","2.4"),
                new Field("설계 여유율 (%)","20","20"),new Field("사용 가능 출력률 (%)","100","100"));
            Add("미쓰비시 서보 · 용량 선정","무브레이크 HG-KR 수평축, 정지→가속→정속→감속→정지 사이클입니다. 정지 중 유지토크는 0으로 봅니다. 최종 모델은 앰프 조합, 속도별 토크 곡선과 회생 용량을 확인하세요.",
                MachineSizing.ServoGuide,v=>MachineSizing.Servo(v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7]),
                new Field("모터축 정속 부하 (N·m)","","0.3"),new Field("환산 부하 관성 (×10⁻⁴ kg·m²)","","1"),
                new Field("목표 회전수 (rpm)","","2000"),new Field("가속 시간 (s)","","0.15"),
                new Field("정속 시간 (s)","","1"),new Field("감속 시간 (s)","","0.15"),
                new Field("정지 시간 (s)","0","0.2"),new Field("토크 여유율 (%)","20","20"));
            Add("라미 롤 · 장력과 권취축","웹의 접선 장력과 현재 롤 외경을 사용합니다. 감속비는 모터 회전수 ÷ 롤 회전수입니다. 최대·최소 외경을 각각 검토하세요.",
                MachineSizing.ServoCalculation,v=>MachineSizing.Roll(v[0],v[1],v[2],v[3],v[4]),
                new Field("웹 장력 (N)","","40"),new Field("권취 외경 (mm)","","200"),new Field("라인 속도 (m/min)","","30"),
                new Field("감속비","1","5"),new Field("전달 효율 (%)","","90"));
            Add("볼스크루 · 이송축","추력과 리드를 모터축 토크·속도로 환산합니다. 감속비는 모터 회전수 ÷ 스크루 회전수입니다.",
                MachineSizing.ServoCalculation,v=>MachineSizing.Screw(v[0],v[1],v[2],v[3],v[4]),
                new Field("요구 추력 (N)","","150"),new Field("리드 (mm/rev)","","10"),new Field("이송 속도 (mm/s)","","200"),
                new Field("감속비","1","1"),new Field("전달 효율 (%)","","90"));
            Add("광센서 · PLC 검출 시간","워크와 빈 간격 모두에서 센서 응답, 입력 필터, PLC 입력 갱신까지의 최악 시간을 확보하는지 비교합니다. 예시의 1 ms는 OMRON E3Z 일부 모델 사양입니다. 실제 광점과 소재도 확인하세요.",
                MachineSizing.PhotoGuide,v=>MachineSizing.Detection(v[0],v[1],v[2],v[3],v[4],v[5],v[6]),
                new Field("워크 검출 폭 (mm)","","8"),new Field("워크 사이 간격 (mm)","","5"),
                new Field("이송 속도 (m/min)","","30"),new Field("센서 ON 최악 (ms)","","1"),
                new Field("센서 OFF 최악 (ms)","","1"),new Field("입력 필터 최악 (ms)","","2"),
                new Field("PLC 최악 입력 주기 (ms)","","4"));
            Add("거리센서 · PLC 아날로그 환산","센서 교정 양 끝의 거리와 PLC 모듈의 원시값 범위를 입력합니다. 역방향 거리 설정도 지원합니다. 신호 단위는 같은 단위로 맞추세요.",
                MachineSizing.AnalogGuide,v=>MachineSizing.Analog(v[0],v[1],v[2],v[3],v[4],v[5],v[6]),
                new Field("측정 신호 (mA 또는 V)","","12",true),new Field("신호 시작값","4","4",true),
                new Field("신호 끝값","20","20",true),new Field("시작 거리 (mm)","","50",true),
                new Field("끝 거리 (mm)","","150",true),new Field("PLC 시작 count","0","0",true),new Field("PLC 끝 count","","4000",true));
            Add("세이프티 · 정지시간 합산","검출부터 정지까지 겹치지 않는 구간을 합산합니다. 기계 정지시간은 최종 차단 출력 이후에 실측한 최악값입니다. 설치 안전거리와 안전등급은 해당 안전기기 매뉴얼·검증 절차로 결정하세요.",
                MachineSizing.SafetyGuide,v=>MachineSizing.Safety(v[0],v[1],v[2],v[3]),
                new Field("안전센서 응답 (ms)","","15"),new Field("안전 PLC·통신 (ms)","","12"),
                new Field("최종 출력·STO 지연 (ms)","","8"),new Field("차단 후 실측 정지 (ms)","","150"));
            var picker=CalculatorUi.Choice("장비 계산 종류",0,titles.ToArray());
            Children.Add(CalculatorUi.Field("장비 계산",picker));
            var body=new ContentControl{Content=forms[0],Margin=new Thickness(0,10,0,0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            picker.SelectionChanged+=delegate {if(picker.SelectedIndex>=0)body.Content=forms[picker.SelectedIndex];};
            Children.Add(body);
        }

        private void Add(string name,string note,string source,Func<double[],MachineResult> calculate,params Field[] inputs)
        {
            var panel=new StackPanel();
            var boxes=new TextBox[inputs.Length];
            var fields=new List<UIElement>();
            for(int i=0;i<inputs.Length;i++)
            {
                boxes[i]=CalculatorUi.Input(inputs[i].Label,inputs[i].Initial);
                fields.Add(CalculatorUi.Field(inputs[i].Label,boxes[i]));
            }
            for(int i=0;i<fields.Count;i+=2)
                panel.Children.Add(i+1<fields.Count?CalculatorUi.Row(fields[i],fields[i+1]):CalculatorUi.Row(fields[i]));
            var summary=Ui.Text("",19,Ui.Accent,true);
            summary.TextWrapping=TextWrapping.Wrap;
            var detail=CalculatorUi.Paragraph("",12,Ui.Ink);
            var result=new StackPanel();
            result.Children.Add(summary);
            result.Children.Add(detail);
            panel.Children.Add(new Border{Child=result,Background=Ui.Raised,Padding=new Thickness(10),CornerRadius=new CornerRadius(7)});
            panel.Children.Add(CalculatorUi.Paragraph(note,11,Ui.Dim));
            var options=new DockPanel();
            var sample=Ui.Button("예시 입력",delegate {for(var i=0;i<inputs.Length;i++)boxes[i].Text=inputs[i].Example;},null,Ui.Accent);
            DockPanel.SetDock(sample,Dock.Right);
            options.Children.Add(sample);
            var link=Ui.Button("제조사 자료 ↗",delegate {try{DesktopLink.Open(new Uri(source));}catch(PlannerInputException e){detail.Text=e.Message;}},null,Ui.Dim);
            link.HorizontalAlignment=HorizontalAlignment.Left;
            options.Children.Add(link);
            panel.Children.Add(options);
            Action update=delegate {
                summary.Foreground=Ui.Accent;
                summary.Text="—";
                detail.Text="장비 값을 입력하세요.";
                var values=new double[boxes.Length];
                for(var i=0;i<boxes.Length;i++)
                {
                    var input=boxes[i].Text.Trim().Normalize(NormalizationForm.FormKC);
                    if(input.Length==0)return;
                    if(!Double.TryParse(input,NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out values[i])||
                        Double.IsNaN(values[i])||Double.IsInfinity(values[i])||Math.Abs(values[i])>1e9||(!inputs[i].Signed && values[i]<0))
                    {detail.Text=inputs[i].Label+" 값을 확인하세요.";return;}
                }
                try{var output=calculate(values);summary.Text=output.Value;detail.Text=output.Detail;}
                catch(PlannerInputException e){detail.Text=e.Message;}
            };
            foreach(var box in boxes)box.TextChanged+=delegate {update();};
            update();
            titles.Add(name);
            forms.Add(panel);
        }
    }
}
