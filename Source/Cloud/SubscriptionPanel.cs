using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CtrlDesk
{
    internal sealed class SubscriptionPanel : StackPanel
    {
        private static readonly string[] Views = { "전체에서만", "업무", "생활" };
        private static readonly string[] Attachments = { "제외", "바쁜 시간만", "제목·장소" };
        private readonly CloudLibrary cloud;
        private readonly TextBlock message;
        private readonly StackPanel sources = new StackPanel();
        private string catalog;

        internal SubscriptionPanel(CloudLibrary cloud)
        {
            this.cloud = cloud;
            Children.Add(CalculatorUi.Paragraph("‘바쁜 시간만’을 선택하면 AI에 날짜와 시간만 보냅니다.", 12, Ui.Dim));
            Children.Add(sources);
            message = CalculatorUi.Paragraph("", 11, Ui.Warning);
            Children.Add(message);
            Refresh();
        }

        internal void Refresh()
        {
            var next = String.Join("\n", cloud.Sources.Select(s => s.Key + "\t" + s.Name));
            if (next == catalog) return;
            catalog = next;
            sources.Children.Clear();
            message.Text = cloud.Policy.LoadProblem ?? "";
            if (cloud.Sources.Length == 0)
                sources.Children.Add(CalculatorUi.Paragraph("Google Calendar를 연결하거나 ICS 주소를 구독하면 여기에 표시됩니다.", 12, Ui.Dim));
            foreach (var source in cloud.Sources) AddSource(source);
        }

        private void AddSource(CalendarSource source)
        {
            bool duplicate = cloud.Sources.Count(s => s.Name == source.Name && s.Provider == source.Provider) > 1;
            string name = duplicate && source.AddressHint != null ? source.Name + " · " + source.AddressHint : source.Name;
            var caption = CalculatorUi.Paragraph(name + "  ·  " + source.Provider, 13, Ui.Ink);
            caption.FontWeight = FontWeights.SemiBold;
            caption.Margin = new Thickness(0, 9, 0, 2);
            sources.Children.Add(caption);
            var choice = cloud.Policy.Get(source.Key);
            var view = CalculatorUi.Choice(name + " 달력 표시", (int)choice.View, Views);
            var ai = CalculatorUi.Choice(name + " AI 첨부", (int)choice.AI, Options(choice.View));
            var controls = new WrapPanel();
            foreach (var field in new[] { CalculatorUi.Field("달력 표시", view), CalculatorUi.Field("AI 첨부", ai) })
            {
                field.Width = 120;
                field.Margin = new Thickness(0, 0, 8, 5);
                controls.Children.Add(field);
            }
            sources.Children.Add(controls);
            bool changing = false;
            SelectionChangedEventHandler save = delegate(object sender, SelectionChangedEventArgs args) {
                if (changing || view.SelectedIndex < 0 || ai.SelectedIndex < 0) return;
                changing = true;
                try
                {
                    var next = SubscriptionChoice.Valid(new SubscriptionChoice {
                        View = (SubscriptionView)view.SelectedIndex, AI = (CalendarAttachment)ai.SelectedIndex });
                    cloud.SetSubscription(source.Key, next.View, next.AI);
                    choice = next;
                    message.Foreground = Ui.Dim;
                    message.Text = name + " 설정을 저장했습니다.";
                }
                catch (Exception)
                { message.Foreground = Ui.Warning; message.Text = "설정을 저장하지 못했습니다. 폴더 권한을 확인하고 다시 선택하세요."; }
                finally
                {
                    view.SelectedIndex = (int)choice.View;
                    ai.ItemsSource = Options(choice.View);
                    ai.SelectedIndex = (int)choice.AI;
                    changing = false;
                }
            };
            view.SelectionChanged += save;
            ai.SelectionChanged += save;
        }

        private static string[] Options(SubscriptionView view)
        { return view == SubscriptionView.Work ? Attachments : new[] { Attachments[0], Attachments[1] }; }
    }
}
