using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CtrlDesk
{
    internal sealed class DcWorksheetFile
    {
        public DcSupplySheet[] Supplies { get; set; }
        public string Stock { get; set; }
        public string Reserve { get; set; }
    }

    internal sealed class DcBranchPanel : StackPanel
    {
        private readonly string path;
        private readonly DispatcherTimer saveTimer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(650)};
        private readonly TextBox rating=DesignUi.Box("SMPS 출력 정격",""), reserve=DesignUi.Box("CP 설계 여유","25"),
            stock=DesignUi.Box("보유 CP 정격","1, 2, 3, 5, 6, 10");
        private readonly TextBlock amount=DesignUi.Hint(""),detail=DesignUi.Hint(""),balance=DesignUi.Hint(""),status=DesignUi.Hint("");
        private readonly StackPanel table=new StackPanel();
        private readonly List<TextBlock> candidates=new List<TextBlock>();
        private readonly ComboBox bank;
        private DcSupplySheet[] sheets=DcSupplySheet.Examples();
        private bool binding,dirty,readFailed;
        private DcSupplySheet Active {get {return sheets[bank.SelectedIndex];}}

        internal DcBranchPanel(string worksheetPath)
        {
            path=worksheetPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WorkCalendar","dc-circuits.json");
            ReadSaved();
            bank=CalculatorUi.Choice("24 V 전원 선택",0,sheets.Select(s=>s.Name).ToArray());
            AutomationProperties.SetName(amount,"입력된 DC 부하 소계");
            Children.Add(CircuitDesk.Result(DesignUi.Hint("선택한 24 V 전원의 부하 소계"),amount,detail));
            var setup=new StackPanel();
            setup.Children.Add(CircuitDesk.Row(CalculatorUi.Field("전원 / 도면",bank),CalculatorUi.Field("SMPS 사용 가능 출력 (A)",rating)));
            setup.Children.Add(CircuitDesk.Row(CalculatorUi.Field("분기 설계 여유 (%)",DesignUi.Locked(reserve)),CalculatorUi.Field("보유 CP 정격 (A)",stock)));
            balance.Margin=new Thickness(0,10,0,0);
            setup.Children.Add(balance);
            Children.Add(CircuitDesk.Section("DC 전원",setup));
            var branches=new StackPanel();
            branches.Children.Add(table);
            var note=DesignUi.Hint("소비값은 분기 전체의 동시 부하입니다. 도면 CP는 기존 기입값이며, 후보는 입력한 여유와 보유 규격으로 계산합니다. 상한에는 전선·기기가 허용하는 최대 A를 입력하세요.");
            note.Margin=new Thickness(0,10,0,2);
            branches.Children.Add(note);
            branches.Children.Add(DesignUi.Hint("DC 차단 정격, SMPS 전류제한과 보호기 트립곡선, 돌입전류를 대조해야 보호 동작을 확인할 수 있습니다."));
            Children.Add(CircuitDesk.Section("분기별 부하와 CP",branches));
            Children.Add(status);
            rating.TextChanged+=delegate {if(!binding){Active.Rated=rating.Text;Changed();}};
            reserve.TextChanged+=delegate {if(!binding)Changed();};
            stock.TextChanged+=delegate {if(!binding)Changed();};
            bank.SelectionChanged+=delegate {ShowSheet();};
            saveTimer.Tick+=delegate {Flush();};
            Unloaded+=delegate {Flush();};
            ShowSheet();
        }
        private void ReadSaved()
        {
            try
            {
                if (!File.Exists(path)) return;
                var saved=CloudJson.Read<DcWorksheetFile>(File.ReadAllText(path));
                if (saved==null || saved.Supplies==null || saved.Supplies.Length==0 || saved.Supplies.Length>100)
                    throw new InvalidDataException();
                foreach (var s in saved.Supplies)
                {
                    if(s==null || String.IsNullOrWhiteSpace(s.Name) || s.Rows==null || s.Rows.Count>100 || s.Rows.Any(b=>b==null))
                        throw new InvalidDataException();
                }
                sheets=saved.Supplies;
                reserve.Text=saved.Reserve??"25";
                stock.Text=saved.Stock??stock.Text;
            }
            catch(Exception)
            {
                readFailed=true;
                status.Text="기존 분기표를 읽을 수 없어 예시를 열었습니다. 기존 파일을 보존하기 위해 이번 열기에서는 자동 저장을 쉽니다.";
                status.Foreground=Ui.Warning;
            }
        }
        private void Changed()
        {
            Refresh();
            if(readFailed)return;
            dirty=true;
            saveTimer.Stop();
            saveTimer.Start();
        }
        private void Flush()
        {
            saveTimer.Stop();
            if(!dirty || readFailed)return;
            try {
                LocalFile.Write(path,new DcWorksheetFile{Supplies=sheets,Stock=stock.Text,Reserve=reserve.Text});
                dirty=false;
                status.Text="";
            }catch(Exception){status.Text="분기표를 저장하지 못했습니다. 이 창의 입력값은 유지됩니다.";
            status.Foreground=Ui.Warning;}
        }
        private static Grid GridRow()
        {
            var g=new Grid {Margin=new Thickness(0,5,0,0)};
            foreach(var n in new[]{2.5,1.15,.92,.75,.95,1.08})
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(n,GridUnitType.Star)});
            return g;
        }
        private static void Cell(Grid grid,int index,FrameworkElement item)
        {Grid.SetColumn(item,index);item.Margin=new Thickness(0,0,5,0);grid.Children.Add(item);}
        private void ShowSheet()
        {
            binding=true;
            try {
                rating.Text=Active.Rated;
                table.Children.Clear();
                candidates.Clear();
                bool custom=bank.SelectedIndex==sheets.Length-1;
                var head=GridRow();
                string[] names={"기기 / 분기","소비값","단위","도면 CP","상한 A","전류 후보"};
                for(int i=0;i<names.Length;i++)Cell(head,i,DesignUi.Hint(names[i]));
                table.Children.Add(head);
                foreach(var row in Active.Rows) AddRow(row,custom);
                if(custom)
                {
                    var add=DesignUi.Action("+ 분기 추가",delegate {
                        if(Active.Rows.Count>=100)return;Active.Rows.Add(DcBranch.Row(""));ShowSheet();Changed();
                    });
                    add.IsEnabled=Active.Rows.Count<100;
                    add.HorizontalAlignment=HorizontalAlignment.Left;
                    add.Margin=new Thickness(0,8,0,0);
                    table.Children.Add(add);
                }
            }finally {binding=false;}
            Refresh();
        }
        private void AddRow(DcBranch row,bool custom)
        {
            var grid=GridRow();
            string id=row.Name;
            if(custom)
            {
                var left=new DockPanel();
                var remove=Ui.Button("×",delegate {Active.Rows.Remove(row);ShowSheet();Changed();},null,DesignUi.Muted);
                AutomationProperties.SetName(remove,"이 직접 입력 분기 삭제");
                remove.Padding=new Thickness(2,0,4,0);
                DockPanel.SetDock(remove,Dock.Right);
                left.Children.Add(remove);
                var name=DesignUi.Box("분기 이름",row.Name??"");
                name.MaxLength=80;
                name.TextChanged+=delegate {row.Name=name.Text;Changed();};
                left.Children.Add(name);
                Cell(grid,0,left);
            }
            else Cell(grid,0,DesignUi.Hint(id));
            var load=DesignUi.Box(id+" 소비값",row.Value??"");
            var units=CalculatorUi.Choice(id+" 소비 단위",row.InAmps?1:0,"W","A");
            units.Height=29;
            var limit=DesignUi.Box(id+" 상한",row.Limit??"");
            var trip=DesignUi.Hint("");
            trip.Foreground=DesignUi.Mint;
            candidates.Add(trip);
            Cell(grid,1,load);
            Cell(grid,2,units);
            Cell(grid,3,DesignUi.Hint(row.DrawingCp.HasValue?CircuitDesk.A(row.DrawingCp.Value):"—"));
            Cell(grid,4,limit);
            Cell(grid,5,trip);
            table.Children.Add(grid);
            load.TextChanged+=delegate {row.Value=load.Text;Changed();};
            limit.TextChanged+=delegate {row.Limit=limit.Text;Changed();};
            units.SelectionChanged+=delegate {
                bool inAmps=units.SelectedIndex==1;
                decimal? oldCurrent;
                try {oldCurrent=row.Current();}catch(PlannerInputException){oldCurrent=null;}
                row.InAmps=inAmps;
                if(oldCurrent.HasValue) load.Text=CircuitDesk.InputNumber(inAmps?oldCurrent.Value:oldCurrent.Value*24);
                Changed();
            };
        }
        internal void SelectSupply() {bank.SelectedIndex=0;}
        private void Refresh()
        {
            if(binding)return;
            decimal total=0;
            int unknown=0;
            decimal? margin=null;
            decimal[] ratings=null;
            string ratingError=null;
            try {
                margin=CircuitCurrents.Between(DesignUi.Read(reserve),0,400,"CP 설계 여유");
                ratings=CircuitCurrents.Stock(stock.Text);
            } catch(PlannerInputException ex){ratingError=ex.Message;}
            for(int i=0;i<Active.Rows.Count;i++)
            {
                var row=Active.Rows[i];
                var result=candidates[i];
                result.Foreground=DesignUi.Muted;
                result.ToolTip=null;
                decimal? current;
                try {current=row.Current();}
                catch(PlannerInputException ex){unknown++;result.Text="입력 확인";result.Foreground=Ui.Warning;result.ToolTip=ex.Message;continue;}
                if(!current.HasValue){unknown++;result.Text="미입력";continue;}
                total+=current.Value;
                if(ratingError!=null){result.Text="조건 확인";continue;}
                try {
                    decimal? ceiling=String.IsNullOrWhiteSpace(row.Limit)?(decimal?)null:DcBranch.Parse(row.Limit,"분기 상한",.000001m,1000000);
                    var design=CircuitCurrents.DesignCurrent(current.Value,margin.Value);
                    var trip=CircuitCurrents.NextTrip(ratings,design,ceiling);
                    result.Text=trip.HasValue?CircuitDesk.A(trip.Value):(design==0?"부하 0":"후보 없음");
                    result.ToolTip="입력 부하 "+CircuitDesk.A(current.Value)+" · 여유 반영 "+CircuitDesk.A(design);
                    result.Foreground=trip.HasValue?DesignUi.Mint:DesignUi.Muted;
                } catch(PlannerInputException ex){result.Text="상한 확인";
                result.ToolTip=ex.Message;
                result.Foreground=Ui.Warning;}
            }
            int filled=Active.Rows.Count-unknown;
            amount.Text=filled==0?"부하 입력 대기":CircuitDesk.A(total)+"   ·   "+DesignUi.F(total*24,"0.###")+" W";
            detail.Foreground=DesignUi.Paper;
            detail.Text="소비값 입력 "+filled+" / "+Active.Rows.Count+"개 분기"+
                (unknown>0?"   ·   나머지 "+unknown+"개 확인 필요":"");
            try
            {
                if(ratingError!=null)throw new PlannerInputException(ratingError);
                decimal rated=CircuitCurrents.Between(DesignUi.Read(rating),.000001m,1000000,"SMPS 출력 정격");
                balance.Foreground=DesignUi.Muted;
                if(total>rated){balance.Text="입력된 부하만으로 출력 정격을 "+CircuitDesk.A(total-rated)+" 초과합니다.";balance.Foreground=Ui.Warning;}
                else if(unknown>0 || filled==0)balance.Text="전원 출력 "+CircuitDesk.A(rated)+"   ·   전체 부하 입력 후 잔여 용량을 표시합니다.";
                else {balance.Text="동시 부하 기준 잔여 출력   "+CircuitDesk.A(rated-total);balance.Foreground=DesignUi.Mint;}
            }catch(PlannerInputException ex){balance.Text=ex.Message;
            balance.Foreground=Ui.Warning;}
        }
    }
}
