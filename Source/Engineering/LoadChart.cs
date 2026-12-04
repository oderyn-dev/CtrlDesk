using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace CtrlDesk
{
    internal sealed class LoadChart : Grid
    {
        private readonly string[] names = {"설비 총부하","수용 부하","피크 부하","설계 전류","차단기 정격"};
        private readonly Grid[] tracks = new Grid[5];
        private readonly TextBlock[] numbers = new TextBlock[5], ticks = new TextBlock[5];
        private readonly Canvas tickLine = new Canvas { Height = 19 };
        internal LoadChart()
        {
            Brush[] colors = { DesignUi.Paint(129,170,218), DesignUi.Paint(151,164,213), DesignUi.Mint, DesignUi.Paint(190,216,148), DesignUi.Paint(236,221,181) };
            ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(82)});
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(72)});
            for(int i=0;i<5;i++) RowDefinitions.Add(new RowDefinition {Height=new GridLength(24)});
            RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            var guides=new Grid {IsHitTestVisible=false};
            for(int i=0;i<4;i++)
            {
                guides.ColumnDefinitions.Add(new ColumnDefinition());
                var rule=new Border {BorderBrush=DesignUi.Edge,BorderThickness=new Thickness(1,0,i==3?1:0,0)};
                Grid.SetColumn(rule,i);
                guides.Children.Add(rule);
            }
            Put(guides,0,1);
            Grid.SetRowSpan(guides,5);
            for(int i=0;i<names.Length;i++)
            {
                Put(Ui.Text(names[i],12,DesignUi.Muted),i,0);
                var track=new Grid { Background=Brushes.Transparent, Margin=new Thickness(0,1,0,1) };
                track.ColumnDefinitions.Add(new ColumnDefinition());
                track.ColumnDefinitions.Add(new ColumnDefinition());
                track.Children.Add(new Border { Background=colors[i], Height=11, CornerRadius=new CornerRadius(0,5,5,0),
                    VerticalAlignment=VerticalAlignment.Center });
                tracks[i]=track;
                Put(track,i,1);
                numbers[i]=Ui.Text("",13,DesignUi.Paper,true);
                numbers[i].TextAlignment=TextAlignment.Right;
                Put(numbers[i],i,2);
            }
            Put(tickLine,5,1);
            tickLine.SizeChanged+=delegate { PlaceTicks(); };
            for(int i=0;i<ticks.Length;i++)
            { ticks[i]=Ui.Text("",10,DesignUi.Muted);ticks[i].FontFamily=DesignUi.Digits;tickLine.Children.Add(ticks[i]); }
            Set(null);
        }
        private void Put(UIElement child,int row,int col) { Grid.SetRow(child,row);Grid.SetColumn(child,col);Children.Add(child); }
        private void PlaceTicks()
        {
            for(int i=0;i<ticks.Length;i++)
            {
                var t=ticks[i];
                if(t==null) continue;
                t.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
                var x=tickLine.ActualWidth*i/4;
                Canvas.SetLeft(t,x-(i==0?0:i==4?t.DesiredSize.Width:t.DesiredSize.Width/2));
                Canvas.SetTop(t,2);
            }
        }
        internal void Set(FeederResult r)
        {
            decimal[] values = r==null ? new decimal[5] : new[] { r.TotalAmps,r.DemandAmps,r.PeakAmps,r.DesignAmps,r.Breaker==null?0:r.Trip };
            var top=(double)values.Max();
            var step=1d;
            if(top>0)
            {
                var power=Math.Pow(10,Math.Floor(Math.Log10(top/4)));
                step=new[] {1d,2,2.5,5,10}.First(x=>x*power*4>=top-1e-12*top)*power;
            }
            var powerUnit=r!=null&&r.Phase==Circuit.Dc?" kW":" kVA";
            string[] notes = r==null ? new string[5] : new[] {
                DesignUi.F(r.TotalKva)+powerUnit+" · 설치 부하", DesignUi.F(r.DemandKva)+powerUnit+" · 수용률 반영",
                DesignUi.F(r.PeakKva)+powerUnit+" · 부등률 반영", "피크 전류 × 안전율",
                r.Breaker==null ? "조건을 만족하는 제품표 후보 없음" : r.Breaker.Model+" · 정격전류 AT" };
            for(int i=0;i<values.Length;i++)
            {
                var share=Math.Min(1,(double)values[i]/(4*step));
                tracks[i].ColumnDefinitions[0].Width=new GridLength(share,GridUnitType.Star);
                tracks[i].ColumnDefinitions[1].Width=new GridLength(1-share,GridUnitType.Star);
                bool available=r!=null && (i!=4 || r.Breaker!=null);
                numbers[i].Text=available?DesignUi.F(values[i],i==4?"#,##0":"#,##0.0")+" A":"—";
                var tip=names[i]+"  "+numbers[i].Text+"\n"+notes[i];
                tracks[i].ToolTip=tip;
                numbers[i].ToolTip=tip;
                AutomationProperties.SetName(tracks[i],tip);
                ticks[i].Text=(step*i).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+(i==4?" A":"");
            }
            PlaceTicks();
        }
    }
}
