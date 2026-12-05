using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CtrlDesk
{
    internal sealed class DeviceSyncPanel : StackPanel
    {
        private readonly DeviceSyncService devices;
        private readonly TextBlock message = Ui.Text("",12,Ui.Warning);
        private readonly StackPanel controls = new StackPanel();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private string link;
        internal Action<string> CopyText { private get; set; }
        private bool watching, showingAddress;
        internal DeviceSyncPanel(DeviceSyncService devices)
        {
            this.devices = devices;
            CopyText = Clipboard.SetText;
            Children.Add(CalculatorUi.Paragraph("같은 네트워크에서 업무 일정과 할 일을 보고, 선택한 텍스트를 주고받습니다.",12,Ui.Dim));
            Children.Add(controls);
            Children.Add(message);
            Loaded += delegate {
                if (!watching) { devices.Changed += Refresh; watching = true; }
                devices.RefreshNetwork();
                Render();
            };
            Unloaded += delegate { devices.Changed -= Refresh; watching = false; CloseLink(); };
            IsVisibleChanged += delegate { if (!IsVisible && (link != null || showingAddress)) { CloseLink(); Render(); } };
            timer.Tick += delegate { if (!devices.IsPairLink(link)) { CloseLink(); Render(); } };
            Render();
        }
        private void CloseLink()
        {
            if (link != null) devices.CancelLink(link);
            link = null;
            showingAddress = false;
            timer.Stop();
        }
        private void Refresh(object sender,EventArgs e)
        {
            if (!devices.Enabled || link != null && !devices.IsPairLink(link)) CloseLink();
            Render();
        }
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
            var peers = devices.Peers();
            var addresses = devices.Addresses();
            bool enabled = devices.Enabled;
            if (enabled)
            {
                controls.Children.Add(CalculatorUi.Paragraph("연결 중 · " + devices.Host + " · TCP " + devices.Port,12,Ui.Dim));
                var actions = new WrapPanel();
                controls.Children.Add(actions);
                if (peers.Length > 0) actions.Children.Add(Button("기존 기기 주소 갱신",delegate {
                    CloseLink(); showingAddress = true; Render();
                }));
                actions.Children.Add(Button(link == null ? "새 기기 등록" : "등록 코드 재발급",delegate {
                    CloseLink(); link = devices.NewLink(); timer.Start(); Render();
                }));
                string shown = showingAddress ? devices.ReconnectLink() : (devices.IsPairLink(link) ? link : null);
                if (shown != null)
                {
                    controls.Children.Add(CalculatorUi.Paragraph(showingAddress ?
                        "이미 등록한 기기에서 이 QR을 열면 새 PC 주소를 확인합니다." :
                        "처음 연결하는 기기에서 등록하세요. " + devices.PairExpiry.ToLocalTime().ToString("HH:mm") + "까지 한 번 사용할 수 있습니다.",
                        12,Ui.Ink));
                    controls.Children.Add(new Image { Source = Qr(shown), Width=160, Height=160, HorizontalAlignment=HorizontalAlignment.Left,
                        Margin=new Thickness(0,6,0,3), SnapsToDevicePixels=true });
                    var links = new WrapPanel();
                    controls.Children.Add(links);
                    links.Children.Add(Button(showingAddress ? "주소 갱신 링크 복사" : "등록 링크 복사",delegate {
                        bool current = showingAddress ? shown == devices.ReconnectLink() : devices.IsPairLink(shown);
                        if (!current) { CloseLink(); Render(); return; }
                        CopyText(shown); message.Text="링크를 복사했습니다.";
                    }));
                    links.Children.Add(Button("닫기",delegate { CloseLink(); Render(); }));
                }
            }
            else if (!String.IsNullOrEmpty(devices.Problem))
                controls.Children.Add(CalculatorUi.Paragraph(devices.Problem,12,Ui.Warning));

            if (!enabled || addresses.Length > 1)
            {
                var addressRow = new WrapPanel();
                controls.Children.Add(addressRow);
                var field = new Grid { MinWidth=152, Margin=new Thickness(0,4,8,4) };
                var network = CalculatorUi.Choice("연결할 PC 주소",-1);
                network.ItemsSource=addresses;
                field.Children.Add(network);
                var hint=Ui.Text("PC 주소 선택",12,Ui.Dim);
                hint.Margin=new Thickness(8,0,26,0);
                hint.VerticalAlignment=VerticalAlignment.Center;
                hint.IsHitTestVisible=false;
                field.Children.Add(hint);
                addressRow.Children.Add(field);
                var apply = Button(devices.Requested ? "선택한 주소 적용" : "기기 연결 켜기",delegate {
                    devices.Enable((IPAddress)network.SelectedItem,devices.Port);
                    CloseLink(); showingAddress = peers.Length > 0; Render();
                });
                apply.IsEnabled = false;
                network.SelectionChanged += delegate {
                    hint.Visibility=network.SelectedItem==null?Visibility.Visible:Visibility.Collapsed;
                    apply.IsEnabled = network.SelectedItem != null && (!enabled || network.SelectedItem.ToString() != devices.Host);
                };
                network.SelectedItem = addresses.FirstOrDefault(ip => ip.ToString() == devices.Host);
                if (!devices.Requested && network.SelectedItem == null && addresses.Length == 1) network.SelectedIndex=0;
                addressRow.Children.Add(apply);
                if (addresses.Length == 0)
                {
                    controls.Children.Add(CalculatorUi.Paragraph("사설 Wi-Fi 또는 유선 네트워크에 연결하세요.",12,Ui.Dim));
                    addressRow.Children.Add(Button("주소 새로고침",delegate { devices.RefreshNetwork(); Render(); }));
                }
            }
            if (devices.Requested)
            {
                var stop = Button("연결 끄기",delegate { devices.Disable(); CloseLink(); Render(); });
                stop.HorizontalAlignment=HorizontalAlignment.Left;
                controls.Children.Add(stop);
            }
            foreach (var peer in peers)
            {
                var chosen=peer;
                var row=new DockPanel { LastChildFill=true };
                var remove=Button("해제",delegate { devices.RemovePeer(chosen.Id); });
                DockPanel.SetDock(remove,Dock.Right);
                row.Children.Add(remove);
                if (devices.Enabled)
                {
                    var send=Button("텍스트 보내기",delegate { Compose(Window.GetWindow(this), devices, "",chosen.Id); });
                    DockPanel.SetDock(send,Dock.Right);
                    row.Children.Add(send);
                }
                row.Children.Add(Ui.Text(chosen.Name,13,Ui.Ink));
                controls.Children.Add(row);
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
                    preview.IsReadOnly=true;
                    preview.TextWrapping=TextWrapping.Wrap;
                    preview.MaxHeight=90;
                    preview.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                    controls.Children.Add(preview);
                    var buttons=new WrapPanel();
                    controls.Children.Add(buttons);
                    buttons.Children.Add(Button("복사",delegate { CopyText(note.Text); message.Text="텍스트를 복사했습니다."; }));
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
                var image=new BitmapImage();
                image.BeginInit();
                image.CacheOption=BitmapCacheOption.OnLoad;
                image.StreamSource=input;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        internal static void Compose(Window owner, DeviceSyncService devices, string selectedText, string preferred = null)
        {
            var dialog = new Window { Title="내 기기로 보내기", Width=420, Height=340, MinWidth=330, MinHeight=280,
                Background=Ui.Surface, FontFamily=Ui.Typeface, WindowStartupLocation=WindowStartupLocation.CenterOwner };
            if (owner != null && owner.IsVisible) dialog.Owner=owner;
            var form=new DockPanel { Margin=new Thickness(18) };
            dialog.Content=form;
            var top=new StackPanel();
            DockPanel.SetDock(top,Dock.Top);
            form.Children.Add(top);
            var peers=devices == null ? new DevicePeer[0] : devices.Peers();
            var list=CalculatorUi.Choice("받을 기기",-1);
            list.ItemsSource=peers;
            list.DisplayMemberPath="Name";
            list.Margin=new Thickness(0,4,0,8);
            list.SelectedItem=peers.FirstOrDefault(p=>p.Id==preferred) ?? peers.FirstOrDefault();
            top.Children.Add(CalculatorUi.Field("받을 기기",list));
            top.Children.Add(CalculatorUi.Paragraph("보낼 텍스트",12,Ui.Dim));

            var actions=new StackPanel { Margin=new Thickness(0,8,0,0) };
            DockPanel.SetDock(actions,Dock.Bottom);
            form.Children.Add(actions);
            var status=CalculatorUi.Paragraph("",12,Ui.Dim);
            actions.Children.Add(status);
            var buttons=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right, Margin=new Thickness(0,4,0,0) };
            actions.Children.Add(buttons);
            var cancel=Ui.Button("취소",null,null,Ui.Dim);
            cancel.IsCancel=true;
            buttons.Children.Add(cancel);
            var send=Ui.Button("보내기",null,Ui.Accent,Ui.AccentInk);
            buttons.Children.Add(send);

            var input=CalculatorUi.Input("보낼 텍스트",selectedText ?? "");
            input.AcceptsReturn=true;
            input.TextWrapping=TextWrapping.Wrap;
            input.Height=Double.NaN;
            input.MaxLength=0;
            input.VerticalContentAlignment=VerticalAlignment.Top;
            input.Padding=new Thickness(9,7,9,7);
            input.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            form.Children.Add(input);
            Action validate=delegate {
                send.IsEnabled=devices!=null && devices.Enabled && list.SelectedItem!=null && !String.IsNullOrWhiteSpace(input.Text) && input.Text.Length<=4000;
                status.Text=devices==null || !devices.Enabled || list.SelectedItem==null ?
                    "설정 → 서비스 연결 → 내 기기 연결에서 받을 기기를 등록하세요." :
                    input.Text.Length > 4000 ? (input.Text.Length-4000).ToString("N0")+"자를 줄이면 보낼 수 있습니다." :
                    input.Text.Length.ToString("N0")+" / 4,000자 · 받는 기기에 24시간 보관";
            };
            input.TextChanged+=delegate {validate();};
            list.SelectionChanged+=delegate {validate();};
            send.Click+=delegate {
                try { devices.SendText(((DevicePeer)list.SelectedItem).Id,input.Text); dialog.Close(); }
                catch (DeviceSyncError ex) {status.Text=ex.Status==429?"해당 기기의 수신함이 가득 찼습니다.":"텍스트 길이와 내용을 확인하세요.";}
                catch (Exception) {status.Text="기기 연결과 저장 상태를 확인하세요.";}
            };
            validate();
            dialog.ShowDialog();
        }
    }
}
