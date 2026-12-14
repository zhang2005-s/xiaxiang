using System;
using System.Windows;

namespace AiChatClient.Services;

/// <summary>
/// 主题切换：把 App.xaml 里合并的主题字典换掉。
///
/// 界面里所有颜色都用 DynamicResource 引用，所以换字典是即时生效的，
/// 不需要重建窗口。这一点是这次改造的前提——StaticResource 换了不会跟着变。
/// </summary>
public static class ThemeService
{
    public const string Dark = "dark";
    public const string Light = "light";

    /// <summary>当前的键（存进设置里用）。</summary>
    public static string Current { get; private set; } = Dark;

    /// <summary>把设置里的值收敛成合法值。</summary>
    public static string Normalize(string? value) =>
        string.Equals(value, Light, StringComparison.OrdinalIgnoreCase) ? Light : Dark;

    /// <summary>套用主题。字典固定放在 MergedDictionaries 的第 0 位。</summary>
    public static void Apply(string? theme)
    {
        Current = Normalize(theme);

        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var path = Current == Light ? "Themes/Light.xaml" : "Themes/Dark.xaml";
        var dictionary = new ResourceDictionary { Source = new Uri(path, UriKind.Relative) };

        var merged = app.Resources.MergedDictionaries;
        if (merged.Count == 0)
        {
            merged.Add(dictionary);
        }
        else
        {
            merged[0] = dictionary;
        }
    }
}