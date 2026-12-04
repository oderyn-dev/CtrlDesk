using System;
using System.Device.Location;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CtrlDesk
{
    internal sealed class WeatherCard : StackPanel, IDisposable
    {
        private readonly DesktopPreferences preferences;
        private readonly WeatherForecasts forecasts;
        private readonly Button choose;
        private readonly TextBlock rain=Ui.Text("",11,Ui.Dim),source=Ui.Text("",10,Ui.Faint);
        private GeoCoordinateWatcher watcher;
        private WeatherCity nearby,active;
        private bool closed,loading;
        private long minute=-1;
        private int version;
        private string mode,home,trip,until;

        internal WeatherCard(DesktopPreferences preferences,WeatherForecasts forecasts,Action settings)
        {
            this.preferences=preferences;
            this.forecasts=forecasts;
            Margin=new Thickness(0,3,0,6);
            choose=Ui.Button("날씨 지역 선택",delegate {if(settings!=null)settings();},null,Ui.Ink);
            choose.Padding=new Thickness(0,2,0,2);
            choose.HorizontalContentAlignment=HorizontalAlignment.Left;
            AutomationProperties.SetName(choose,"날씨 지역 설정");
            Children.Add(choose);
            Children.Add(rain);
            Children.Add(source);
            preferences.Changed+=Changed;
            Apply(true);
        }
        private void Changed(object sender,EventArgs args){Apply(false);}
        private void Apply(bool first)
        {
            var s=preferences.Size;
            if(!first && s.WeatherMode==mode && s.HomeCity==home && s.TravelCity==trip && s.TravelUntil==until)return;
            mode=s.WeatherMode;
            home=s.HomeCity;
            trip=s.TravelCity;
            until=s.TravelUntil;
            if(mode!="auto" && watcher!=null){watcher.Stop();watcher.Dispose();watcher=null;nearby=null;}
            if(mode=="auto" && watcher==null)
            {
                var location=new GeoCoordinateWatcher(GeoPositionAccuracy.Default){MovementThreshold=8000};
                watcher=location;
                location.PositionChanged+=delegate(object sender,GeoPositionChangedEventArgs<GeoCoordinate> e) {
                    if(!closed && watcher==location && e.Position!=null && !e.Position.Location.IsUnknown)
                        Dispatcher.BeginInvoke(new Action(delegate {
                            if(closed||watcher!=location)return;
                            nearby=WeatherCity.Nearest(e.Position.Location.Latitude,e.Position.Location.Longitude);Reload();
                        }));
                };
                location.StatusChanged+=delegate(object sender,GeoPositionStatusChangedEventArgs e) {
                    if(e.Status==GeoPositionStatus.Disabled || e.Status==GeoPositionStatus.NoData)
                        Dispatcher.BeginInvoke(new Action(delegate {if(!closed && watcher==location){nearby=null;Reload();}}));
                };
                try{location.Start(false);}catch(InvalidOperationException){}catch(UnauthorizedAccessException){}
            }
            Reload();
        }
        private void Reload(){version++;loading=false;minute=-1;Tick(DateTimeOffset.UtcNow);}
        internal static bool OnTrip(DesktopSize size,DateTime date)
        {
            DateTime last;
            return size.WeatherMode=="trip" && (String.IsNullOrEmpty(size.TravelUntil) ||
                DateTime.TryParseExact(size.TravelUntil,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out last) && date.Date<=last.Date);
        }
        internal async void Tick(DateTimeOffset now)
        {
            if(closed || loading || minute==now.ToUnixTimeSeconds()/60)return;
            minute=now.ToUnixTimeSeconds()/60;
            var s=preferences.Size;
            Visibility=mode=="off"?Visibility.Collapsed:Visibility.Visible;
            if(mode==null || mode=="off"){active=null;choose.Content="날씨 지역 선택";ShowLines("","");return;}
            var tripCity=mode=="trip"?WeatherCity.Find(trip):null;
            var onTrip=OnTrip(s,tripCity==null?now.LocalDateTime:tripCity.Local(now));
            var city=mode=="auto"&&nearby!=null?nearby:onTrip?tripCity:WeatherCity.Find(home);
            active=city;
            var label=mode=="auto"?(nearby==null?"위치 미확인 · 기본 지역":"현재 위치"):onTrip?"출장지":"";
            if(city==null){choose.Content="날씨 지역 선택";ShowLines(mode=="auto"?"Windows 위치를 확인하거나 도시를 선택하세요.":"","");return;}
            var request=version;
            var old=forecasts.Cached(city);
            Display(city,old,now,label,false);
            loading=true;
            try
            {
                var data=await forecasts.Get(city,now);
                if(!closed && request==version && active==city)Display(city,data,now,label,false);
            }
            catch(Exception)
            {
                if(!closed && request==version && active==city)Display(city,old,now,label,true);
            }
            finally{if(request==version)loading=false;}
        }
        private void Display(WeatherCity city,CityForecast data,DateTimeOffset now,string label,bool failed)
        {
            var at=now.ToUnixTimeSeconds();
            var hour=data==null?null:data.Now(at);
            choose.Content=city.Name+" 날씨"+(hour!=null && hour.Celsius.HasValue?"   "+hour.Celsius.Value.ToString("0.#",CultureInfo.InvariantCulture)+" °C":"")+"   ›";
            var status=data==null?failed?"날씨를 불러오지 못했습니다.":"예보 조회 중…":data.Rain(city,at);
            var stamp=data==null?"":city.Local(DateTimeOffset.FromUnixTimeSeconds(data.Issued)).ToString("M/d HH:mm",CultureInfo.InvariantCulture);
            var credit=data==null?"":(failed || data.NextCheck<=at?"저장 예보 · ":"")+stamp+" 현지 · MET Norway";
            choose.ToolTip=city+" · "+city.Zone+"\n"+(label.Length>0?label+" · ":"")+"지역 변경";
            ShowLines(status,String.Join(" · ",new[]{label,credit}.Where(x=>!String.IsNullOrEmpty(x))));
        }
        private void ShowLines(string detail,string attribution)
        {
            rain.Text=detail;
            source.Text=attribution;
            rain.TextWrapping=source.TextWrapping=TextWrapping.Wrap;
            rain.Visibility=detail.Length==0?Visibility.Collapsed:Visibility.Visible;
            source.Visibility=attribution.Length==0?Visibility.Collapsed:Visibility.Visible;
            source.ToolTip="MET Norway · CC BY 4.0 · api.met.no";
        }
        public void Dispose()
        {closed=true;preferences.Changed-=Changed;if(watcher!=null){watcher.Stop();watcher.Dispose();watcher=null;}}
    }
}
