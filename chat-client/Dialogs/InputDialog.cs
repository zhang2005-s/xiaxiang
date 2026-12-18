using System.Windows;
using System.Windows.Automation;
using AiChatClient.Localization;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AiChatClient.Dialogs;

/// <summary>
/// 一个最小的文字输入视窗。WPF 没有内建的 InputBox，
/// 而为了一个改名去开外部套件不值得。
/// </summary>
public class InputDialog : Window
{
    private readonly TextBox _box;

    public string Value => _box.Text.Trim();

    public InputDialog(string title, string label, string initial, string? confirmText = null, bool multiline = false)
    {
        Title = title;
        AutomationProperties.SetName(this, title);
        Width = multiline ? 560 : 440;
        Height = multiline ? 420 : 210;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.Transparent;
        AllowsTransparency = true;

        // 颜色一律走主题资源，否则浅色界面里会冒出一块黑的
        var card = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(22)
        };
        card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        card.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                    // 太快放开，忽略
                }
            }
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleBar = new Grid();
        var titleText = new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        titleBar.Children.Add(titleText);

        var close = new Button
        {
            Content = "✕",
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(6, 0, 0, 0),
            Style = Application.Current.TryFindResource("GhostButton") as Style
        };
        close.Click += (_, _) => DialogResult = false;
        titleBar.Children.Add(close);
        root.Children.Add(titleBar);

        var body = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        var labelText = new TextBlock
        {
            Text = label,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        };
        labelText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        body.Children.Add(labelText);

        _box = new TextBox
        {
            Text = initial,
            MinHeight = 36,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
            Height = multiline ? 260 : double.NaN,
            VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled
        };
        body.Children.Add(_box);
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };

        var cancel = new Button
        {
            Content = Loc.Instance.T("Cancel"),
            MinWidth = 78,
            Margin = new Thickness(0, 0, 8, 0),
            Style = Application.Current.TryFindResource("GhostButton") as Style
        };
        cancel.Click += (_, _) => DialogResult = false;

        var ok = new Button
        {
            Content = string.IsNullOrWhiteSpace(confirmText) ? Loc.Instance.Pick("确定", "确定") : confirmText,
            MinWidth = 78,
            IsDefault = true,
            Style = Application.Current.TryFindResource("PrimaryButton") as Style
        };
        ok.Click += (_, _) => DialogResult = true;

        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);

        card.Child = root;
        Content = card;

        Loaded += (_, _) =>
        {
            _box.Focus();
            _box.SelectAll();
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
            }
        };
    }
}
