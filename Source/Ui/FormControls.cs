using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

namespace WorkCalendar
{
    internal static class FormControls
    {
        private const string Presentation = " xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
        private static readonly ControlTemplate DateTemplate = (ControlTemplate)XamlReader.Parse(
            "<ControlTemplate" + Presentation + @" TargetType='DatePicker'>
              <Grid x:Name='PART_Root'>
                <Border x:Name='Frame' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='3'>
                  <Grid><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='32'/></Grid.ColumnDefinitions>
                    <DatePickerTextBox x:Name='PART_TextBox' Grid.Column='0' Foreground='{TemplateBinding Foreground}'
                      CaretBrush='{TemplateBinding Foreground}' SelectionBrush='#568477' VerticalContentAlignment='Center'>
                      <DatePickerTextBox.Template><ControlTemplate TargetType='DatePickerTextBox'>
                        <ScrollViewer x:Name='PART_ContentHost' Margin='8,3' VerticalAlignment='Center'/>
                      </ControlTemplate></DatePickerTextBox.Template>
                    </DatePickerTextBox>
                    <Button x:Name='PART_Button' Grid.Column='1' Focusable='False' ToolTip='달력 열기' AutomationProperties.Name='달력 열기'>
                      <Button.Template><ControlTemplate TargetType='Button'>
                        <Border x:Name='Pick' Background='Transparent' CornerRadius='2'>
                          <TextBlock Text='&#xE787;' Foreground='#B3C2D6' FontFamily='Segoe MDL2 Assets' FontSize='15' HorizontalAlignment='Center' VerticalAlignment='Center'/>
                        </Border><ControlTemplate.Triggers>
                          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Pick' Property='Background' Value='#374447'/></Trigger>
                        </ControlTemplate.Triggers>
                      </ControlTemplate></Button.Template>
                    </Button>
                  </Grid>
                </Border>
                <Popup x:Name='PART_Popup' Placement='Bottom' StaysOpen='False' AllowsTransparency='True'/>
              </Grid>
              <ControlTemplate.Triggers>
                <Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='Frame' Property='BorderBrush' Value='#97E8D1'/></Trigger>
                <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Frame' Property='Opacity' Value='0.52'/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>");
        private static readonly Style ScrollStyle = (Style)XamlReader.Parse(
            "<Style" + Presentation + @" TargetType='ScrollBar'>
              <Setter Property='Width' Value='15'/><Setter Property='MinHeight' Value='16'/>
              <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
                <Grid Background='Transparent'>
                  <Track x:Name='PART_Track' Orientation='{TemplateBinding Orientation}' IsDirectionReversed='True'>
                    <Track.DecreaseRepeatButton><RepeatButton x:Name='Before' Command='ScrollBar.PageUpCommand' Focusable='False'>
                      <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>
                    </RepeatButton></Track.DecreaseRepeatButton>
                    <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
                      <Border x:Name='Grip' Margin='3' Background='#69767A' CornerRadius='4'/>
                      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='Grip' Property='Background' Value='#9DAEAF'/></Trigger></ControlTemplate.Triggers>
                    </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                    <Track.IncreaseRepeatButton><RepeatButton x:Name='After' Command='ScrollBar.PageDownCommand' Focusable='False'>
                      <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>
                    </RepeatButton></Track.IncreaseRepeatButton>
                  </Track>
                </Grid>
                <ControlTemplate.Triggers><Trigger Property='Orientation' Value='Horizontal'>
                  <Setter TargetName='PART_Track' Property='IsDirectionReversed' Value='False'/>
                  <Setter TargetName='Before' Property='Command' Value='ScrollBar.PageLeftCommand'/>
                  <Setter TargetName='After' Property='Command' Value='ScrollBar.PageRightCommand'/>
                </Trigger></ControlTemplate.Triggers>
              </ControlTemplate></Setter.Value></Setter>
              <Style.Triggers><Trigger Property='Orientation' Value='Horizontal'>
                <Setter Property='Width' Value='Auto'/><Setter Property='Height' Value='15'/><Setter Property='MinHeight' Value='0'/>
              </Trigger></Style.Triggers>
            </Style>");

        internal static void StyleScrolling(FrameworkElement view)
        {
            if (!SystemParameters.HighContrast) view.Resources[typeof(ScrollBar)] = ScrollStyle;
        }

        internal static DatePicker Date(DateTime? selected)
        {
            var picker = new DatePicker { SelectedDate = selected, FontSize = 13, Height = 32,
                VerticalContentAlignment = VerticalAlignment.Center };
            if (!SystemParameters.HighContrast)
            {
                picker.Template = DateTemplate;
                picker.Background = Ui.Raised;
                picker.Foreground = Ui.Ink;
                picker.BorderBrush = Ui.Line;
            }
            return picker;
        }
    }
}
