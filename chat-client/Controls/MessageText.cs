using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AiChatClient.Controls;

/// <summary>
/// 消息气泡里的文字：把括号里的动作 / 心理描写画成斜体、暗一点。
///
/// 角色扮演里「（打开柜子找杯子）」是戏，「你回来了」是台词，
/// 两者混在同一种字里读起来很累。
///
/// 做法：整段拆成「括号外」和「括号内」两种 Run。
/// 支持全角（）和半角 ()，不处理嵌套——真人很少那么写。
/// </summary>
public sealed class MessageText : TextBlock
{
    private static readonly Regex ParenPattern = new(
        @"（[^）]*）|\([^)]*\)",
        RegexOptions.Compiled);

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source),
        typeof(string),
        typeof(MessageText),
        new PropertyMetadata("", OnSourceChanged));

    /// <summary>要显示的文字（跟原来的 Text 绑定一样用）。</summary>
    public string Source
    {
        get => (string)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>括号里的字用的颜色；不设就跟正文同色。</summary>
    public static readonly DependencyProperty ActionBrushProperty = DependencyProperty.Register(
        nameof(ActionBrush),
        typeof(Brush),
        typeof(MessageText),
        new PropertyMetadata(null, OnSourceChanged));

    public Brush? ActionBrush
    {
        get => (Brush?)GetValue(ActionBrushProperty);
        set => SetValue(ActionBrushProperty, value);
    }

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MessageText control)
        {
            control.Rebuild();
        }
    }

    private void Rebuild()
    {
        Inlines.Clear();

        var text = Source ?? "";
        if (text.Length == 0)
        {
            return;
        }

        var actionBrush = ActionBrush ?? Foreground;
        var position = 0;

        foreach (Match match in ParenPattern.Matches(text))
        {
            if (match.Index > position)
            {
                Inlines.Add(new Run(text[position..match.Index]));
            }

            // Run 沒有 Opacity，用帶透明度的筆刷達到「暗一點」的效果
            Inlines.Add(new Run(match.Value)
            {
                FontStyle = FontStyles.Italic,
                Foreground = actionBrush
            });

            position = match.Index + match.Length;
        }

        if (position < text.Length)
        {
            Inlines.Add(new Run(text[position..]));
        }
    }
}
