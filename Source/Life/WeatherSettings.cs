using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace CtrlDesk
{
    internal sealed class CityPicker : StackPanel
    {
        internal WeatherCity Selected {get;private set;}
        internal event Action Edited;
        private void Changed(){if(Edited!=null)Edited();}
        internal CityPicker(string label,string current)
        {
            Selected=WeatherCity.Find(current);
            var query=CalculatorUi.Input(label+" 검색","");
            Children.Add(CalculatorUi.Field(label+" · 도시명 검색",query));
            var result=new ListBox {Height=90,Background=Ui.Raised,Foreground=Ui.Ink,BorderBrush=Ui.Line,
                Margin=new Thickness(0,3,0,2)};
            AutomationProperties.SetName(result,label+" 검색 결과");
            Children.Add(result);
            var chosen=Ui.Text("",12,Ui.Accent,true);
            Children.Add(chosen);
            Action redraw=delegate {chosen.Text=Selected==null?"도시를 선택하세요.":"선택한 도시   "+Selected;};
            Action search=delegate {
                var values=WeatherCity.Search(query.Text);
                result.ItemsSource=values;
                if(Selected!=null && values.Contains(Selected))result.SelectedItem=Selected;
                if(values.Length==0)chosen.Text="검색 결과 없음 · 영문 도시명도 입력할 수 있습니다.";
                else redraw();
            };
            result.SelectionChanged+=delegate {if(result.SelectedItem is WeatherCity){Selected=(WeatherCity)result.SelectedItem;redraw();Changed();}};
            query.TextChanged+=delegate {Selected=null;search();Changed();};
            query.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {if((e.Key==Key.Enter||e.Key==Key.Down)&&result.Items.Count>0)
                {result.SelectedIndex=0;result.Focus();e.Handled=true;}};
            search();
        }
    }
    internal sealed class WeatherSettings : StackPanel
    {
        internal bool Edited { get; private set; }
        internal readonly Func<bool> ApplyChanges;
        internal WeatherSettings(DesktopPreferences prefs)
        {
            var s=prefs.Size;
            var mode=CalculatorUi.Choice("날씨 표시 방식",s.WeatherMode=="trip"?1:s.WeatherMode=="auto"?2:s.WeatherMode=="off"?3:0,
                "기본 지역","출장지","Windows 현재 위치","표시 안 함");
            Children.Add(CalculatorUi.Field("표시할 지역",mode));
            var home=new CityPicker("기본 지역",s.HomeCity){Margin=new Thickness(0,10,0,0)};
            var trip=new CityPicker("출장지",s.TravelCity){Margin=new Thickness(0,10,0,0)};
            Children.Add(home);
            Children.Add(trip);
            var until=FormControls.Date(null);
            until.Width=180;
            until.HorizontalAlignment=HorizontalAlignment.Left;
            DateTime date;
            if(DateTime.TryParseExact(s.TravelUntil,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))until.SelectedDate=date;
            AutomationProperties.SetName(until,"출장 마지막 날");
            var dateField=CalculatorUi.Field("출장 마지막 날 · 이후 기본 지역으로 복귀",until);
            dateField.Margin=new Thickness(0,8,0,0);
            Children.Add(dateField);
            var locationNote=CalculatorUi.Paragraph("Windows가 위치를 제공하면 가장 가까운 도시의 날씨를 표시합니다. 위치를 확인할 수 없을 때는 기본 지역을 사용합니다.",12,Ui.Dim);
            Children.Add(locationNote);
            Action sync=delegate {
                home.Visibility=mode.SelectedIndex==3?Visibility.Collapsed:Visibility.Visible;
                dateField.Visibility=trip.Visibility=mode.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
                locationNote.Visibility=mode.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;
            };mode.SelectionChanged+=delegate {sync();};sync();
            var status=Ui.Text("",12,Ui.Dim);
            status.TextWrapping=TextWrapping.Wrap;
            home.Edited += delegate { Edited=true; };
            trip.Edited += delegate { Edited=true; };
            mode.SelectionChanged += delegate { Edited=true; };
            until.SelectedDateChanged += delegate { Edited=true; };
            ApplyChanges = delegate {
                var m=mode.SelectedIndex;
                if((m==0 || m==1) && home.Selected==null){status.Text="먼저 기본 도시를 선택하세요.";return false;}
                if(m==1 && trip.Selected==null){status.Text="출장지를 선택하세요.";return false;}
                if(m==1 && until.SelectedDate.HasValue && until.SelectedDate.Value.Date<trip.Selected.Local(DateTimeOffset.UtcNow).Date)
                    {status.Text="출장 마지막 날을 확인하세요.";return false;}
                var next=prefs.Size.Copy();
                next.WeatherMode=new[]{"home","trip","auto","off"}[m];
                next.HomeCity=home.Selected==null?null:home.Selected.Id;
                next.TravelCity=trip.Selected==null?null:trip.Selected.Id;
                next.TravelUntil=until.SelectedDate.HasValue?until.SelectedDate.Value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):null;
                prefs.Apply(next);
                bool saved=prefs.Save();
                status.Text=saved?"날씨 설정을 저장했습니다.":"현재 설정은 적용했지만 파일에 저장하지 못했습니다.";
                Edited=!saved;
                return saved;
            };
            var apply=Ui.Button("날씨 설정 적용",delegate { ApplyChanges(); },Ui.Accent,Ui.AccentInk);
            apply.HorizontalAlignment=HorizontalAlignment.Left;
            apply.Margin=new Thickness(0,10,0,6);
            Children.Add(apply);
            Children.Add(status);
        }
    }
}
