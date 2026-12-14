using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AiChatClient.Localization;

namespace AiChatClient.Dialogs;

/// <summary>「模型上限」弹窗的结局。</summary>
public enum ContextCapOutcome
{
    /// <summary>用户填了值。</summary>
    Saved,

    /// <summary>不填，先按设置里的值发。</summary>
    SkipWithDefault,

    /// <summary>用户连这条消息都不想发了。</summary>
    CancelSend
}

/// <summary>
/// 问一个模型的上下文上限。给几个常见档位，也可以自己填。
/// 选完回传 token 数（不是 K）。
/// </summary>
public class ContextCapDialog : Window
{
    private static readonly (string Label, int Tokens)[] Presets =
    {
        ("8K", 8 * 1024),
        ("32K", 32 * 1024),
        ("128K", 128 * 1024),
        ("256K", 256 * 1024),
        ("1M", 1024 * 1024)
    };

    private readonly TextBox _other;

    /// <summary>用户选定的 token 数；没选就是 0。</summary>
    public int ResultTokens { get; private set; }

    /// <summary>弹窗怎么结束的：存了值 / 先按默认值发送 / 干脆不发。</summary>
    public ContextCapOutcome Outcome { get; private set; } = ContextCapOutcome.SkipWithDefault;

    public ContextCapDialog(string modelId, int currentTokens)
    {
        Title = Loc.Instance.T("ModelContextTitle");
        AutomationProperties.SetName(this, Title);
        Width = 470;
        Height = 300;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.Transparent;
        AllowsTransparency = true;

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

        var root = new StackPanel();

        // 标题 + 关闭
        var titleBar = new Grid();
        var titleText = new TextBlock
        {
            Text = Title,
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
        close.Click += (_, _) =>
        {
            Outcome = ContextCapOutcome.CancelSend;
            DialogResult = false;
        };
        titleBar.Children.Add(close);
        root.Children.Add(titleBar);

        // 问句
        var question = new TextBlock
        {
            Text = Loc.Instance.T("ModelContextQuestion"),
            FontSize = 13,
            Margin = new Thickness(0, 14, 0, 2)
        };
        question.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        root.Children.Add(question);

        var modelLine = new TextBlock
        {
            Text = modelId,
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 10)
        };
        modelLine.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        root.Children.Add(modelLine);

        // 常见档位
        var pills = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        RadioButton? first = null;

        foreach (var (label, tokens) in Presets)
        {
            var pill = new RadioButton
            {
                Content = label,
                GroupName = "ctxCap",
                Style = Application.Current.TryFindResource("Pill") as Style,
                Tag = tokens,
                Margin = new Thickness(0, 0, 8, 8),
                IsChecked = tokens == currentTokens
            };

            pill.Checked += (_, _) =>
            {
                if (_other is not null)
                {
                    _other.Clear();
                }
            };

            first ??= pill;
            pills.Children.Add(pill);
        }

        root.Children.Add(pills);

        // 其他
        var otherRow = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        otherRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        otherRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var otherLabel = new TextBlock
        {
            Text = Loc.Instance.T("ModelContextOther"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        otherLabel.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Grid.SetColumn(otherLabel, 0);

        _other = new TextBox { Height = 40, VerticalContentAlignment = VerticalAlignment.Center };
        _other.GotKeyboardFocus += (_, _) =>
        {
            // 一手填「其他」，档位就取消勾选
            foreach (var child in pills.Children)
            {
                if (child is RadioButton rb)
                {
                    rb.IsChecked = false;
                }
            }
        };
        Grid.SetColumn(_other, 1);

        otherRow.Children.Add(otherLabel);
        otherRow.Children.Add(_other);
        root.Children.Add(otherRow);

        // 按钮
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };

        // 三个出口：不发了 / 不知道但先发 / 填了再发
        var cancel = new Button
        {
            Content = Loc.Instance.T("Cancel"),
            MinWidth = 78,
            Margin = new Thickness(0, 0, 8, 0),
            Style = Application.Current.TryFindResource("GhostButton") as Style
        };
        cancel.Click += (_, _) =>
        {
            Outcome = ContextCapOutcome.CancelSend;
            DialogResult = false;
        };

        var skip = new Button
        {
            Content = Loc.Instance.T("SendWithDefault"),
            MinWidth = 110,
            Margin = new Thickness(0, 0, 8, 0),
            Style = Application.Current.TryFindResource("GhostButton") as Style
        };
        skip.Click += (_, _) =>
        {
            Outcome = ContextCapOutcome.SkipWithDefault;
            DialogResult = true;
        };

        var ok = new Button
        {
            Content = Loc.Instance.T("Save"),
            MinWidth = 78,
            IsDefault = true,
            Style = Application.Current.TryFindResource("PrimaryButton") as Style
        };
        ok.Click += (_, _) => Accept(pills);

        buttons.Children.Add(cancel);
        buttons.Children.Add(skip);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);

        card.Child = root;
        Content = card;

        Loaded += (_, _) =>
        {
            first?.Focus();
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Outcome = ContextCapOutcome.CancelSend;
                DialogResult = false;
            }
        };
    }

    /// <summary>确定：优先「其他」里填的数，没填就看选了哪个档位。</summary>
    private void Accept(WrapPanel pills)
    {
        var typed = (_other.Text ?? "").Trim();
        if (typed.Length > 0)
        {
            var tokens = ParseTokens(typed);
            if (tokens > 0)
            {
                ResultTokens = tokens;
                Outcome = ContextCapOutcome.Saved;
                DialogResult = true;
            }

            return;
        }

        foreach (var child in pills.Children)
        {
            if (child is RadioButton { IsChecked: true, Tag: int tokens })
            {
                ResultTokens = tokens;
                Outcome = ContextCapOutcome.Saved;
                DialogResult = true;
                return;
            }
        }

        // 什么都没选也没填：当没回答
        DialogResult = false;
    }

    /// <summary>「128」当 128K，「131072」当 token 数本身。</summary>
    private static int ParseTokens(string input)
    {
        var text = input.Trim().ToLowerInvariant().Replace(" ", "");
        var isK = text.EndsWith("k");
        if (isK)
        {
            text = text[..^1];
        }

        if (!double.TryParse(text, out var value) || value <= 0)
        {
            return 0;
        }

        var tokens = isK || value < 1000 ? value * 1024 : value;
        return (int)Math.Round(tokens);
    }
}