using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Streams;

namespace CtrlDesk
{
    internal sealed class PinnedPdfWindow : Window
    {
        private readonly MeetingEvidence evidence;
        private readonly TextBox pageInput;
        private readonly TextBlock total = Ui.Text("", 12, Ui.Dim);
        private readonly TextBlock message = Ui.Text("", 12, Ui.Ink);
        private readonly Image drawing = new Image { Stretch = Stretch.Uniform };
        private readonly Button previous, next, open;
        private PdfDocument pdf;
        private FileStream guard;
        private IRandomAccessStream pdfStream;
        private int current, renderGeneration;
        private bool closed;
        internal Task Ready { get; private set; }

        internal PinnedPdfWindow(MeetingEvidence item, FileStream verified = null)
        {
            evidence = item;
            guard = verified;
            Title = "CtrlDesk · " + item.FileName;
            Width = Math.Min(1020, SystemParameters.WorkArea.Width);
            Height = Math.Min(760, SystemParameters.WorkArea.Height);
            MinWidth = Math.Min(370, Width);
            MinHeight = Math.Min(280, Height);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Ui.Surface;
            FontFamily = Ui.Typeface;
            var layout = new DockPanel { Margin = new Thickness(16,12,16,12) };
            var head = new StackPanel();
            var name = Ui.Text(item.FileName, 17, Ui.Ink, true);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            head.Children.Add(name);
            var locator = String.Join("   ·   ", new[] {item.Revision, item.Location}.Where(s => !String.IsNullOrWhiteSpace(s)));
            if (locator.Length > 0) head.Children.Add(Ui.Text(locator, 12, Ui.Dim));
            var bar = new WrapPanel { Margin = new Thickness(0,8,0,8) };
            previous = Ui.Button("이전 쪽", async delegate { await ShowPage(current - 1); }, Ui.Raised);
            next = Ui.Button("다음 쪽", async delegate { await ShowPage(current + 1); }, Ui.Raised);
            previous.IsEnabled = next.IsEnabled = false;
            pageInput = CalculatorUi.Input("PDF 쪽", "");
            pageInput.Width = 46;
            pageInput.IsEnabled = false;
            pageInput.Margin = new Thickness(6,0,4,0);
            total.Margin = new Thickness(0,0,8,0);
            total.VerticalAlignment = VerticalAlignment.Center;
            pageInput.KeyDown += async delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                int n;
                if (Int32.TryParse(pageInput.Text, out n)) await ShowPage(n);
                else message.Text = "열 쪽 번호를 입력하세요.";
            };
            open = Ui.Button("기본 PDF 앱", delegate
            {
                try { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(evidence.ArchivedPath) { UseShellExecute = true })) { } }
                catch (Exception ex) { message.Text = ex.Message; }
            }, null, Ui.Accent);
            open.IsEnabled = false;
            open.Margin = new Thickness(10,0,0,0);
            bar.Children.Add(previous);
            bar.Children.Add(pageInput);
            bar.Children.Add(total);
            bar.Children.Add(next);
            bar.Children.Add(open);
            head.Children.Add(bar);
            DockPanel.SetDock(head, Dock.Top);
            layout.Children.Add(head);
            message.TextWrapping = TextWrapping.Wrap;
            message.Margin = new Thickness(0,7,0,0);
            DockPanel.SetDock(message, Dock.Bottom);
            layout.Children.Add(message);
            AutomationProperties.SetName(drawing, "고정 판본 도면");
            layout.Children.Add(new Border { Background = Ui.Raised, Child = drawing, Padding = new Thickness(3) });
            Content = layout;
            Ui.UseSoftwareRendering(this);
            PreviewKeyDown += async delegate(object sender, KeyEventArgs e)
            {
                if (pdf == null) return;
                if (e.Key == Key.PageUp || e.Key == Key.PageDown)
                { e.Handled = true; await ShowPage(current + (e.Key == Key.PageUp ? -1 : 1)); }
                else if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            };
            Loaded += delegate { if (Ready == null) Ready = LoadDrawing(); };
            Closed += delegate {
                closed = true;
                renderGeneration++;
                pdf = null;
                drawing.Source = null;
                if (pdfStream != null) pdfStream.Dispose();
                if (guard != null) guard.Dispose();
            };
        }

        internal static int RequestedPage(MeetingEvidence item)
        {
            if (item.PdfPage.HasValue && item.PdfPage.Value > 0) return item.PdfPage.Value;
            var match = Regex.Match(item.Location ?? "", @"(?:\bPDF\s*(?:p(?:age)?\.?\s*)?|\bp(?:age)?\.?\s*)(?<n>\d+)\b|(?<n>\d+)\s*(?:쪽|페이지)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            int number;
            return match.Success && Int32.TryParse(match.Groups["n"].Value, out number) && number > 0 ? number : 1;
        }

        private async Task LoadDrawing()
        {
            try
            {
                message.Text = "고정한 판본을 확인하는 중…";
                if (guard == null)
                {
                    guard = File.OpenRead(evidence.ArchivedPath);
                    var hash = await Task.Run(() => ProjectDesk.Digest(evidence.ArchivedPath));
                    if (closed) return;
                    if (!String.Equals(hash, evidence.Digest, StringComparison.OrdinalIgnoreCase))
                    { message.Text = "보관 파일의 내용이 회의 당시 판본과 다릅니다. 이력 폴더에서 사본을 확인하세요."; return; }
                }
                open.IsEnabled = true;
                var file = await Complete(StorageFile.GetFileFromPathAsync(evidence.ArchivedPath));
                if (closed) return;
                var stream = await Complete(file.OpenAsync(FileAccessMode.Read));
                if (closed) { stream.Dispose(); return; }
                pdfStream = stream;
                var loaded = await Complete(PdfDocument.LoadFromStreamAsync(pdfStream));
                if (closed) return;
                pdf = loaded;
                if (pdf.PageCount == 0) { message.Text = "표시할 PDF 쪽이 없습니다."; return; }
                pageInput.IsEnabled = true;
                total.Text = "/ " + pdf.PageCount + "쪽";
                var requested = RequestedPage(evidence);
                await ShowPage(requested > pdf.PageCount ? 1 : requested);
                if (!closed && requested > pdf.PageCount && current == 1)
                    message.Text = "고정한 " + requested + "쪽이 없습니다. 전체 " + pdf.PageCount + "쪽 중 1쪽을 표시합니다.";
            }
            catch (Exception ex) { if (!closed) message.Text = "도면을 열 수 없습니다. " + ex.Message; }
        }

        private async Task ShowPage(int number)
        {
            if (pdf == null || closed) return;
            if (number <= 0 || number > pdf.PageCount)
            { pageInput.Text = current.ToString(); message.Text = "1~" + pdf.PageCount + " 사이의 쪽을 입력하세요."; return; }
            var generation = ++renderGeneration;
            try
            {
                using (var page = pdf.GetPage((uint)(number - 1)))
                using (var buffer = new InMemoryRandomAccessStream())
                {
                    var scale = Math.Min(2000 / Math.Max(1, page.Size.Width), 2400 / Math.Max(1, page.Size.Height));
                    var options = new PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(1, Math.Round(page.Size.Width * scale)) };
                    await Complete(page.RenderToStreamAsync(buffer, options));
                    if (closed || generation != renderGeneration) return;
                    using (var reader = new DataReader(buffer.GetInputStreamAt(0)))
                    {
                        var n = await Complete<uint>(reader.LoadAsync(checked((uint)buffer.Size)));
                        if (closed || generation != renderGeneration) return;
                        var bytes = new byte[n];
                        reader.ReadBytes(bytes);
                        var image = new BitmapImage();
                        using (var input = new MemoryStream(bytes))
                        {
                            image.BeginInit();
                            image.CacheOption = BitmapCacheOption.OnLoad;
                            image.StreamSource = input;
                            image.EndInit();
                            image.Freeze();
                        }
                        drawing.Source = image;
                    }
                }
                current = number;
                pageInput.Text = number.ToString(CultureInfo.InvariantCulture);
                previous.IsEnabled = current > 1;
                next.IsEnabled = current < pdf.PageCount;
                message.Text = "회의 당시 판본과 일치합니다.   " + current + " / " + pdf.PageCount + "쪽";
            }
            catch (Exception ex) { if (!closed && generation == renderGeneration) message.Text = "도면을 표시할 수 없습니다. " + ex.Message; }
        }

        private static Task<T> Complete<T>(IAsyncOperation<T> operation)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (op, state) => { try { done.TrySetResult(op.GetResults()); } catch (Exception e) { done.TrySetException(e); } };
            return done.Task;
        }

        private static Task Complete(IAsyncAction action)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            action.Completed = (op, state) => { try { op.GetResults(); done.TrySetResult(true); } catch (Exception e) { done.TrySetException(e); } };
            return done.Task;
        }
    }
}
