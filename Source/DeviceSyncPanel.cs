using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WorkCalendar
{
    internal sealed class DeviceSyncPanel : StackPanel
    {
        private readonly DeviceSyncService devices;
        private readonly TextBlock message = Ui.Text("",12,Ui.Warning);
        private readonly StackPanel controls = new StackPanel();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private string link;
        private bool watching;
        internal DeviceSyncPanel(DeviceSyncService devices)
        {
            this.devices = devices;
            Children.Add(CalculatorUi.Paragraph("같은 네트워크에서 업무 일정과 할 일을 보고, 선택한 텍스트를 주고받습니다.",12,Ui.Dim));
            Children.Add(controls); Children.Add(message);
            Loaded += delegate {
                if (!watching) { devices.Changed += Refresh; watching = true; }
                Render();
            };
            Unloaded += delegate {
                devices.Changed -= Refresh; watching = false; timer.Stop();
                if (link != null) { devices.CancelLink(); link = null; }
            };
            IsVisibleChanged += delegate { if (!IsVisible && link != null) { devices.CancelLink(); link = null; timer.Stop(); Render(); } };
            timer.Tick += delegate { if (!devices.PairAvailable) { link = null; timer.Stop(); Render(); } };
            Render();
        }
        private void Refresh(object sender,EventArgs e) { if (!devices.PairAvailable) link=null; Render(); }
        private Button Button(string name,Action action)
        {
            var button = Ui.Button(name,delegate { Run(action); },Ui.Raised);
            button.Margin = new Thickness(0,3,6,3);
            return button;
        }
        private void Run(Action action)
        {
            try { message.Text = ""; action(); }
            catch (Exception ex)
            {
                var failure = ex as DeviceSyncError;
                message.Text = failure != null && failure.Status == 429 ? "수신함이 가득 찼습니다. 메시지를 정리한 뒤 다시 보내세요." :
                    "연결을 변경하지 못했습니다. Wi-Fi 주소와 기기 상태를 확인하세요.";
            }
        }
        private void Render()
        {
            controls.Children.Clear();
            if (!String.IsNullOrEmpty(devices.Problem)) message.Text = devices.Problem;
            if (!devices.Enabled)
            {
                var addresses = DeviceSyncService.Addresses().Select(a => a.ToString()).ToArray();
                var network = new ComboBox { ItemsSource = addresses, MinWidth = 132, Margin = new Thickness(0,4,8,4) };
                if (addresses.Length > 0) network.SelectedIndex = Math.Max(0,Array.IndexOf(addresses,devices.Host));
                var actions = new WrapPanel(); controls.Children.Add(actions); actions.Children.Add(network);
                var enable = Button("기기 연결 켜기",delegate { devices.Enable(IPAddress.Parse((string)network.SelectedItem)); });
                enable.IsEnabled = addresses.Length != 0; actions.Children.Add(enable);
                if (devices.Requested) actions.Children.Add(Button("연결 끄기",devices.Disable));
                if (!enable.IsEnabled) controls.Children.Add(CalculatorUi.Paragraph("사설 Wi-Fi 또는 유선 네트워크에 연결하세요.",12,Ui.Dim));
            }
            else
            {
                var row = new WrapPanel(); controls.Children.Add(row);
                row.Children.Add(Button(link == null ? "새 기기 등록" : "새 코드",delegate { link = devices.NewLink(); Render(); timer.Start(); }));
                row.Children.Add(Button("연결 끄기",delegate { devices.Disable(); link = null; Render(); }));
                controls.Children.Add(CalculatorUi.Paragraph(devices.Host + " · TCP " + devices.Port,11,Ui.Dim));
                if (link != null && devices.PairAvailable)
                {
                    controls.Children.Add(new Image { Source = Qr(link), Width=174,Height=174, HorizontalAlignment=HorizontalAlignment.Left,
                        Margin=new Thickness(0,6,0,3), SnapsToDevicePixels=true });
                    var actions = new WrapPanel(); controls.Children.Add(actions);
                    actions.Children.Add(Button("등록 링크 복사",delegate { Clipboard.SetText(link); message.Text="등록 링크를 복사했습니다."; }));
                    actions.Children.Add(Button("취소",delegate { devices.CancelLink(); link=null; timer.Stop(); Render(); }));
                    controls.Children.Add(CalculatorUi.Paragraph("폰이나 Mac의 CtrlDesk에서 등록하세요. " +
                        devices.PairExpiry.ToLocalTime().ToString("HH:mm") + "까지 한 번 사용할 수 있습니다.",12,Ui.Dim));
                }
            }
            var peers = devices.Peers();
            foreach (var peer in peers)
            {
                var chosen=peer;
                var row=new DockPanel { LastChildFill=true };
                var remove=Button("해제",delegate { devices.RemovePeer(chosen.Id); });
                DockPanel.SetDock(remove,Dock.Right); row.Children.Add(remove);
                if (devices.Enabled)
                {
                    var send=Button("텍스트 보내기",delegate { Compose(Window.GetWindow(this), devices, "",chosen.Id); });
                    DockPanel.SetDock(send,Dock.Right); row.Children.Add(send);
                }
                row.Children.Add(Ui.Text(chosen.Name,13,Ui.Ink)); controls.Children.Add(row);
            }
            var packets = devices.Inbox();
            if (packets.Length > 0)
            {
                controls.Children.Add(Ui.Text("받은 텍스트",14,Ui.Ink,true));
                foreach (var packet in packets)
                {
                    var note=packet;
                    var peer=peers.FirstOrDefault(p=>p.Id==note.Device);
                    controls.Children.Add(CalculatorUi.Paragraph((peer==null?"기기":peer.Name)+" · "+
                        new DateTime(note.Utc,DateTimeKind.Utc).ToLocalTime().ToString("M/d HH:mm"),11,Ui.Dim));
                    var preview=CalculatorUi.Input("수신 텍스트",note.Text);
                    preview.IsReadOnly=true; preview.TextWrapping=TextWrapping.Wrap; preview.MaxHeight=90;
                    preview.VerticalScrollBarVisibility=ScrollBarVisibility.Auto; controls.Children.Add(preview);
                    var buttons=new WrapPanel(); controls.Children.Add(buttons);
                    buttons.Children.Add(Button("복사",delegate { Clipboard.SetText(note.Text); message.Text="텍스트를 복사했습니다."; }));
                    buttons.Children.Add(Button("보관함에서 지우기",delegate {devices.DismissText(note.Device,note.Id);}));
                }
            }
        }

        private static BitmapImage Qr(string text)
        {
            CalendarLibraries.Load();
            return EncodeQr(text);
        }
        private static BitmapImage EncodeQr(string text)
        {
            using (var encoder=new QRCoder.QRCodeGenerator())
            using (var code=encoder.CreateQrCode(text,QRCoder.QRCodeGenerator.ECCLevel.M))
            using (var png=new QRCoder.PngByteQRCode(code))
            using (var input=new MemoryStream(png.GetGraphic(6)))
            {
                var image=new BitmapImage(); image.BeginInit(); image.CacheOption=BitmapCacheOption.OnLoad;
                image.StreamSource=input; image.EndInit(); image.Freeze(); return image;
            }
        }

        internal static void Compose(Window owner, DeviceSyncService devices, string selectedText, string preferred = null)
        {
            var dialog = new Window { Title="내 기기로 보내기", Width=420, Height=340, MinWidth=330, MinHeight=280,
                Background=Ui.Surface, FontFamily=Ui.Typeface, WindowStartupLocation=WindowStartupLocation.CenterOwner };
            if (owner != null && owner.IsVisible) dialog.Owner=owner;
            var form=new DockPanel { Margin=new Thickness(18) }; dialog.Content=form;
            var top=new StackPanel(); DockPanel.SetDock(top,Dock.Top); form.Children.Add(top);
            var peers=devices == null ? new DevicePeer[0] : devices.Peers();
            var list=CalculatorUi.Choice("받을 기기",-1);
            list.ItemsSource=peers;
            list.DisplayMemberPath="Name";
            list.Margin=new Thickness(0,4,0,8);
            list.SelectedItem=peers.FirstOrDefault(p=>p.Id==preferred) ?? peers.FirstOrDefault();
            top.Children.Add(CalculatorUi.Field("받을 기기",list));
            top.Children.Add(CalculatorUi.Paragraph("보낼 텍스트",12,Ui.Dim));

            var actions=new StackPanel { Margin=new Thickness(0,8,0,0) };
            DockPanel.SetDock(actions,Dock.Bottom); form.Children.Add(actions);
            var status=CalculatorUi.Paragraph("",12,Ui.Dim); actions.Children.Add(status);
            var buttons=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right, Margin=new Thickness(0,4,0,0) };
            actions.Children.Add(buttons);
            var cancel=Ui.Button("취소",null,null,Ui.Dim); cancel.IsCancel=true;
            buttons.Children.Add(cancel);
            var send=Ui.Button("보내기",null,Ui.Accent,Ui.AccentInk); buttons.Children.Add(send);

            var input=CalculatorUi.Input("보낼 텍스트",selectedText ?? "");
            input.AcceptsReturn=true; input.TextWrapping=TextWrapping.Wrap;
            input.Height=Double.NaN; input.MaxLength=0; input.VerticalContentAlignment=VerticalAlignment.Top;
            input.Padding=new Thickness(9,7,9,7); input.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            form.Children.Add(input);
            Action validate=delegate {
                send.IsEnabled=devices!=null && devices.Enabled && list.SelectedItem!=null && !String.IsNullOrWhiteSpace(input.Text) && input.Text.Length<=4000;
                status.Text=devices==null || !devices.Enabled || list.SelectedItem==null ?
                    "설정 → 서비스 연결 → 내 기기 연결에서 받을 기기를 등록하세요." :
                    input.Text.Length > 4000 ? (input.Text.Length-4000).ToString("N0")+"자를 줄이면 보낼 수 있습니다." :
                    input.Text.Length.ToString("N0")+" / 4,000자 · 받는 기기에 24시간 보관";
            };
            input.TextChanged+=delegate {validate();}; list.SelectionChanged+=delegate {validate();};
            send.Click+=delegate {
                try { devices.SendText(((DevicePeer)list.SelectedItem).Id,input.Text); dialog.Close(); }
                catch (DeviceSyncError ex) {status.Text=ex.Status==429?"해당 기기의 수신함이 가득 찼습니다.":"텍스트 길이와 내용을 확인하세요.";}
                catch (Exception) {status.Text="기기 연결과 저장 상태를 확인하세요.";}
            };
            validate(); dialog.ShowDialog();
        }
    }
}
