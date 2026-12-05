using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CtrlDesk;

internal static class SettingsScreens
{
    [STAThread]static int Main(string[] args)
    {
        try
        {
            var root=Path.Combine(args[0],"settings-screens");
            Directory.CreateDirectory(root);
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var prefs=new DesktopPreferences(Path.Combine(root,"layout.json"));
            var store=new PlannerStore(Path.Combine(root,"schedule.json"));
            using(var cloud=new CloudLibrary(app.Dispatcher,root))
            using(var ai=new AiAssistant(Path.Combine(root,"assistant.dat")))
            using(var account=new AccountWindow(cloud,prefs))
            using(var settings=new AppearanceWindow(prefs,account.Open,ai.OpenSettings,cloud,store,new FolderArchive(Path.Combine(root,"이력"))))
            {
                WindowProbe.Isolate(settings);
                settings.Open();
                foreach(var label in new[]{"달력 보기","화면 배치","서비스 연결","프로그램","생활·출장","백업·복원"})
                {
                    var b=WindowProbe.All<Button>(settings).FirstOrDefault(x=>Equals(x.Content,label));
                    if(b==null)throw new InvalidOperationException("Missing settings page: "+label);
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    WindowProbe.Snap(settings,root,label);
                    var done=WindowProbe.All<Button>(settings).Single(x=>Equals(x.Content,"완료"));
                    if(!WindowProbe.InClientArea(settings,done))throw new InvalidOperationException("Unreachable footer: "+label);
                    var reset=WindowProbe.All<Button>(settings).FirstOrDefault(x=>Equals(x.Content,"배치 기본값 복원"));
                    if((reset!=null && reset.IsVisible)!=(label=="화면 배치"))throw new InvalidOperationException("Reset on wrong page");
                }
                settings.Width=settings.MinWidth;
                settings.Height=365;
                foreach(var name in new[]{"화면 배치","생활·출장"}) {
                    WindowProbe.Click(settings,name);
                    WindowProbe.Snap(settings,root,name+"-좁은 창");
                    if(!WindowProbe.InClientArea(settings,WindowProbe.All<Button>(settings).Single(x=>Equals(x.Content,"완료"))))
                        throw new InvalidOperationException("Settings footer clipped: "+name);
                }
                var city=WindowProbe.Named<TextBox>(settings,"기본 지역 검색");
                city.Text="박닌";
                WindowProbe.Named<ListBox>(settings,"기본 지역 검색 결과").SelectedIndex=0;
                WindowProbe.Click(settings,"완료");
                if(settings.IsVisible || prefs.Size.HomeCity!=WeatherCity.Search("박닌").First().Id)
                    throw new InvalidOperationException("Done did not save the selected city");
                WindowProbe.Isolate(account);
                account.Open();
                account.Left=-4800;
                WindowProbe.Snap(account,root,"Google-Calendar");
                if(WindowProbe.All<Button>(account).Any(x=>x.IsVisible && Equals(x.Content,"연결")))throw new InvalidOperationException("Sign-in offered before file selection");
                account.Hide();
                var field=new AiSettingsWindow(ai,QueryMode.Claude);
                WindowProbe.Isolate(field);
                field.Show();
                var chooser=WindowProbe.All<ComboBox>(field).First(c=>AutomationProperties.GetName(c)=="AI 서비스");
                for(int i=0;i<chooser.Items.Count;i++){chooser.SelectedIndex=i;WindowProbe.Snap(field,root,"AI-"+AiProviders.Choices[i]);}
                field.Width=Math.Min(field.Width,400);
                field.Height=350;
                chooser.SelectedIndex=0;
                WindowProbe.Snap(field,root,"AI-narrow");
                var save=WindowProbe.All<Button>(field).Single(x=>Equals(x.Content,"연결 정보 저장"));
                if(!WindowProbe.InClientArea(field,save))throw new InvalidOperationException("Save clipped in narrow AI settings");
                field.Close();
                var chat=new AiAnswerWindow(ai,QueryMode.Claude);
                WindowProbe.Isolate(chat);
                chat.Show();
                WindowProbe.Snap(chat,root,"질문");
                chat.Close();
                var calculator=new CalculatorWindow(Path.Combine(root,"worksheet.json"));
                WindowProbe.Isolate(calculator);
                calculator.Show();
                var tabs=(TabControl)calculator.Content;
                foreach(var tab in tabs.Items.Cast<TabItem>()){tabs.SelectedItem=tab;WindowProbe.Snap(calculator,root,"계산-"+tab.Header.ToString().Replace("/","-"));}
                calculator.Close();
                using(var search=new SearchWindow(cloud,store,new PlannerEditor(store,prefs),prefs))
                {
                    search.ArchiveRoot=Path.Combine(root,"자료");
                    WindowProbe.Isolate(search);
                    search.Open("");
                    search.Left=-4800;
                    WindowProbe.Snap(search,root,"통합 검색");
                    search.Hide();
                }
                foreach(var update in new[]{false,true})
                {
                    var setup=(SetupWindow)Activator.CreateInstance(typeof(SetupWindow),
                        System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance,null,new object[]{update},null);
                    WindowProbe.Isolate(setup);
                    setup.Topmost=false;
                    setup.Show();
                    WindowProbe.Snap(setup,root,update?"설치 업데이트":"첫 설치");
                    setup.Close();
                }
                using(var tray=new System.Windows.Forms.NotifyIcon())
                using(var clock=new ReminderClock(Path.Combine(root,"reminders.json"),store,cloud,tray))
                using(var menu=clock.Menu())
                {
                    var choices=menu.DropDownItems.OfType<System.Windows.Forms.ToolStripMenuItem>().Where(b=>b.Tag is int).ToArray();
                    choices.Single(b=>(int)b.Tag==15).PerformClick();
                    if(choices.Count(b=>b.Checked)!=1 || clock.Settings.Lead!=15)throw new InvalidOperationException("Tray lead selection");
                    using(var drop=menu.DropDown)
                    {
                        drop.Show(-4800,20);
                        using(var bitmap=new System.Drawing.Bitmap(drop.Width,drop.Height))
                        {
                            drop.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,drop.Width,drop.Height));
                            bitmap.Save(Path.Combine(root,"일정 알림.png"));
                        }
                        drop.Hide();
                        Console.WriteLine("Opened 일정 알림");
                    }
                }
            }
            app.Shutdown();
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
