using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CtrlDesk
{
    internal sealed class LoadSchedule : StackPanel
    {
        private sealed class Editor
        {
            internal TextBox Name, Rating, Quantity, Pf, Efficiency, Demand;
            internal ComboBox Basis;
            internal Grid Row;
        }
        private readonly List<Editor> rows=new List<Editor>();
        private readonly StackPanel table=new StackPanel();
        private bool dc;
        internal event Action Changed;
        internal LoadSchedule()
        {
            var scroller=new ScrollViewer {HorizontalScrollBarVisibility=ScrollBarVisibility.Auto, VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,
                Content=table,Margin=new Thickness(0,5,0,3)};
            Children.Add(scroller);
            var header=TableRow();
            table.Children.Add(header);
            var names=new[]{"부하명","정격 기준","정격","수량","역률","효율 %","수용 %",""};
            for(int i=0;i<names.Length;i++) Put(header,DesignUi.Hint(names[i]),i);
            var actions=new WrapPanel();
            foreach(var name in new[]{"모터","히터","SMPS","조명"})
            {
                var kind=name;
                var add=DesignUi.Action("+ "+name,delegate { AddExample(kind); });
                add.Margin=new Thickness(0,4,6,2);
                actions.Children.Add(add);
            }
            Children.Add(actions);
            Children.Add(DesignUi.Hint("추가한 값은 예시입니다. 명판의 입력·출력 구분, 효율과 역률을 확인하세요. 수용률은 각 행에 한 번 적용합니다."));
            ToolTip="교류는 기본파 지상부하의 유효·무효전력을 합산합니다. 인버터·정류기 등 비선형 부하는 제조사의 입력전류 및 고조파 조건을 확인하세요.";
            AddExample("모터");
            AddExample("히터");
            AddExample("SMPS");
        }
        private static Grid TableRow()
        {
            var row=new Grid { MinWidth=565, Margin=new Thickness(0,2,0,2) };
            foreach(var width in new[]{1.4,1.42,.93,.65,.72,.74,.79,.38})
                row.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(width,GridUnitType.Star)});
            return row;
        }
        private static void Put(Grid grid,FrameworkElement item,int column)
        { item.Margin=new Thickness(0,0,4,0);Grid.SetColumn(item,column);grid.Children.Add(item); }
        private static TextBox Number(string name,decimal value) { return DesignUi.Box(name,DesignUi.F(value)); }
        private void AddExample(string kind)
        {
            var p=new EquipmentLoad { Name=kind, Basis=PowerBasis.InputKw, Quantity=1, Rating=1, PowerFactor=1, Efficiency=100, Demand=100 };
            switch(kind) {
                case "모터": p.Basis=PowerBasis.OutputKw;
                p.Rating=7.5m;
                p.PowerFactor=.85m;
                p.Efficiency=90;
                break;
                case "히터": p.Rating=5;
                break;
                case "SMPS": p.Basis=PowerBasis.OutputKw;
                p.Rating=.48m;
                p.PowerFactor=.95m;
                p.Efficiency=90;
                break;
                case "조명": p.Rating=.1m;
                p.PowerFactor=.9m;
                break;
            }
            Add(p);
        }
        internal void Add(EquipmentLoad p)
        {
            var e=new Editor {Row=TableRow(),Name=DesignUi.Box("부하명",p.Name), Rating=Number("부하 정격",p.Rating),
                Quantity=Number("부하 수량",p.Quantity),Pf=Number("부하 역률",p.PowerFactor),Efficiency=Number("부하 효율",p.Efficiency),
                Demand=Number("부하 수용률",p.Demand),Basis=CalculatorUi.Choice("부하 정격 기준",(int)p.Basis,"입력 kW","입력 kVA","출력 kW")};
            e.Name.FontFamily=Ui.Typeface;
            e.Basis.Height=29;
            e.Basis.FontSize=12;
            var remove=Ui.Button("×",delegate {rows.Remove(e);table.Children.Remove(e.Row);Notify();},null,DesignUi.Muted);
            AutomationProperties.SetName(remove,"부하 행 삭제");
            remove.Padding=new Thickness(0);
            FrameworkElement[] cells={e.Name,e.Basis,e.Rating,e.Quantity,e.Pf,e.Efficiency,e.Demand,remove};
            for(int i=0;i<cells.Length;i++) Put(e.Row,cells[i],i);
            rows.Add(e);
            table.Children.Add(e.Row);
            SetEnabled(e);
            foreach(var box in new[]{e.Name,e.Rating,e.Quantity,e.Pf,e.Efficiency,e.Demand}) box.TextChanged+=delegate{Notify();};
            e.Basis.SelectionChanged+=delegate{SetEnabled(e);Notify();};
            Notify();
        }
        private void SetEnabled(Editor e)
        { e.Efficiency.IsEnabled=e.Basis.SelectedIndex==(int)PowerBasis.OutputKw; e.Pf.IsEnabled=!dc; }
        internal void SetDc(bool value) {dc=value;foreach(var e in rows) SetEnabled(e);}
        internal EquipmentLoad[] Read()
        {
            return rows.Select(e=>new EquipmentLoad {Name=e.Name.Text.Trim(),Basis=(PowerBasis)e.Basis.SelectedIndex,
                Rating=DesignUi.Read(e.Rating),Quantity=DesignUi.Read(e.Quantity),PowerFactor=dc?1:DesignUi.Read(e.Pf),
                Efficiency=e.Efficiency.IsEnabled?DesignUi.Read(e.Efficiency):100,Demand=DesignUi.Read(e.Demand)}).ToArray();
        }
        private void Notify() { if(Changed!=null) Changed(); }
    }
}
