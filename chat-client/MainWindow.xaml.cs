using System;
using AiChatClient.Services.Tts;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using AiChatClient.Data;
using AiChatClient.Dialogs;
using AiChatClient.Localization;
using AiChatClient.Models;
using AiChatClient.Services;

namespace AiChatClient;

public partial class MainWindow : Window
{
    private const string DemoCharacterId = "demo-xiaoxue";

    /// <summary>DeepSeek 旧的模型别名 → 现在 /models 清单上的名字。</summary>
    private static readonly Dictionary<string, string> LegacyModelIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["deepseek-chat"] = "deepseek-flash",
        ["deepseek-reasoner"] = "deepseek-v4-pro"
    };

    private readonly ObservableCollection<ChatMessage> _messages = new();
    private readonly ObservableCollection<SidebarItem> _sidebar = new();
    private readonly HashSet<string> _expanded = new();
    private readonly CharacterProfile _character = new();
    private readonly GenSettings _settings = new();
    private readonly Db _db = new();
    private readonly ChatEngine _engine;
    private readonly MemoryRunner _memoryRunner;

    private readonly LlmClient _llm = new();

    private CharacterRecord? _card;
    private string _chatId = "";

    /// <summary>朗读：引擎可换，窗口这边只认 TtsService。</summary>
    private readonly TtsService _tts;
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _suppressSelection;
    private bool _suppressProviderChecked;
    private bool _fetchingModels;
    private bool _loadingPreset;
    private bool _maximized;
    private bool _fullscreen;
    private Rect _fullscreenRestore;
    private bool _testing;
    private bool _onboardingClosePending;
    private Rect? _restoreBounds;
    private CharacterSummary? _menuTarget;
    private ChatMessage? _menuMessage;
    private string _menuChatId = "";
    private string _menuCharId = "";
    private string _menuChatTitle = "";

    public MainWindow()
    {
        InitializeComponent();

        DataContext = new { Character = _character, Settings = _settings };
        MessageList.ItemsSource = _messages;
        CharacterList.ItemsSource = _sidebar;
        _messages.CollectionChanged += (_, _) => UpdateTailAffordance();

        _db.Init();
        _engine = new ChatEngine(_db, _llm);
        _memoryRunner = new MemoryRunner(_db);
        _tts = new TtsService(_db);

        // 主题要在窗口渲染前套用，否则会先闪一下深色
        ThemeService.Apply(_db.GetSetting("theme"));
        _db.MigrateSecrets();   // 旧版明文 Key 就地加密
        LoadSettingsIntoUi();
        LoadExpanded();
        LoadSidebar();
        LoadPersonas();
        LoadProviderPresets();

        // 左栏收合状态沿用上次
        ApplyPersonaCollapsed(_db.GetSetting("personas_collapsed") == "1");
        ApplyCharactersCollapsed(_db.GetSetting("characters_collapsed") == "1");

        LoadStartupCharacter();


        TempSlider.ValueChanged += (_, e) =>
        {
            TempBox.Text = e.NewValue.ToString("0.00");
            _settings.Temperature = e.NewValue;
        };
        TempBox.LostFocus += (_, _) =>
        {
            if (double.TryParse(TempBox.Text, out var v))
            {
                TempSlider.Value = Math.Clamp(v, 0, 2);
            }

            TempBox.Text = TempSlider.Value.ToString("0.00");
        };
        TopPSlider.ValueChanged += (_, e) =>
        {
            TopPBox.Text = e.NewValue.ToString("0.00");
            _settings.TopP = e.NewValue;
        };
        TopPBox.LostFocus += (_, _) =>
        {
            if (double.TryParse(TopPBox.Text, out var v))
            {
                TopPSlider.Value = Math.Clamp(v, 0.1, 1);
            }

            TopPBox.Text = TopPSlider.Value.ToString("0.00");
        };

        FreqSlider.ValueChanged += (_, e) =>
        {
            FreqBox.Text = e.NewValue.ToString("0.0");
            _settings.FrequencyPenalty = e.NewValue;
        };
        FreqBox.LostFocus += (_, _) =>
        {
            if (double.TryParse(FreqBox.Text, out var v))
            {
                FreqSlider.Value = Math.Clamp(v, 0, 2);
            }

            FreqBox.Text = FreqSlider.Value.ToString("0.0");
        };

        PresSlider.ValueChanged += (_, e) =>
        {
            PresBox.Text = e.NewValue.ToString("0.0");
            _settings.PresencePenalty = e.NewValue;
        };
        PresBox.LostFocus += (_, _) =>
        {
            if (double.TryParse(PresBox.Text, out var v))
            {
                PresSlider.Value = Math.Clamp(v, 0, 2);
            }

            PresBox.Text = PresSlider.Value.ToString("0.0");
        };

        StopWordsBox.LostFocus += (_, _) => _settings.StopWords = StopWordsBox.Text;

        StreamCheck.Checked += (_, _) => _settings.Stream = true;
        StreamCheck.Unchecked += (_, _) => _settings.Stream = false;
        ContextBox.LostFocus += (_, _) => ApplyContextLength();
        MaxReplyBox.LostFocus += (_, _) => _settings.MaxReplyTokens = ParseInt(MaxReplyBox.Text, 800);
        EndpointBox.LostFocus += (_, _) => _settings.Endpoint = EndpointBox.Text.Trim();
        ModelIdBox.LostFocus += (_, _) => _settings.ModelId = ModelIdBox.Text.Trim();

        // 改了金钥／端点／模型，状态灯就回到「尚未测试」，避免显示过期的绿灯
        KeyBox.PasswordChanged += (_, _) => ResetConnState();
        EndpointBox.TextChanged += (_, _) => ResetConnState();
        ModelIdBox.TextChanged += (_, _) => ResetConnState();
        Closing += (_, _) => SaveSettingsFromUi();
        Closed += (_, _) => _tts.Dispose();

        FitToWorkArea();
        ApplySavedSidebarWidth();
        DataPathBox.Text = _db.DataDirectory;
        SidebarSplitter.DragCompleted += (_, _) =>
            _db.SetSetting("sidebar_width", SidebarColumn.Width.Value.ToString("0"));
        InfoSplitter.DragCompleted += (_, _) =>
            _db.SetSetting("info_width", InfoColumn.Width.Value.ToString("0"));

        // 窗口变窄时收一收右侧面板，否则各列下限加起来撑爆窗口，
        // 标题栏会被挤出可视区——右上角按钮就“不见了”
        SizeChanged += (_, _) => ClampInfoWidth();
        ClampInfoWidth();

        LoadTtsSettings();

        // 設定是晚於 LoadChat 載入的，所以這裡再刷一次狀態行，
        // 否則啟動時會顯示預設模型名
        UpdateUsageStrip(null, 0);
        UpdateSendState();

        MaybeShowOnboarding();
        InputBox.Focus();
    }

    /// <summary>
    /// 第一次启动只引导一件事：填 API Key。
    /// 填好、测过一次就记住，之后不再自动开设置。
    /// </summary>
    private void MaybeShowOnboarding()
    {
        if (_db.GetSetting("onboarded") == "1")
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(_settings.ApiKey))
        {
            _db.SetSetting("onboarded", "1");
            return;
        }

        ShowKeyPrompt(Loc.Instance.T("KeyFirst"), Loc.Instance.T("KeyFirstHint"));
    }

    /// <summary>把用户带到金钥输入框；动作只有一个，不做多步向导。</summary>
    private void ShowKeyPrompt(string title, string detail)
    {
        if (ConnPanel is null)
        {
            return;
        }

        ShowLayer(DrawerLayer);
        NavConn.IsChecked = true;
        _onboardingClosePending = true;
        SetConnState(ConnState.Unknown, title, detail);
        KeyBox.Focus();
        KeyBox.SelectAll();
    }

    /// <summary>
    /// 标题列那个版本标签。直接读程序集版本，免得每次发版都要来改一个字串。
    /// </summary>
    private void UpdatePreviewLabel()
    {
        if (PreviewText is null)
        {
            return;
        }

        var version = typeof(MainWindow).Assembly.GetName().Version;
        var text = version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        PreviewText.Text = $"v{text} {Loc.Instance.Pick("预览", "預覽")}";
    }
    private void ApplySavedSidebarWidth()
    {
        if (double.TryParse(_db.GetSetting("sidebar_width"), out var width))
        {
            SidebarColumn.Width = new GridLength(
                Math.Clamp(width, SidebarColumn.MinWidth, SidebarColumn.MaxWidth));
        }
    }

    /// <summary>
    /// 视窗尺寸用装置无关单位，遇到 DPI 缩放（例如 150%）时，
    /// 820 高会变成 1230 实际像素，比工作区还高，底部就被工作列盖住。
    /// 所以开场先依工作区把尺寸与位置夹回来。
    /// </summary>
    /// <summary>
    /// 右侧面板的上限跟着窗口宽度走。
    /// 各列下限（侧栏 240 + 聊天 260）已经占掉一截，窗口再窄就得让面板让位，
    /// 不然内容比窗口宽，标题栏连同最小化/关闭按钮都会被挤出可视区。
    /// </summary>
    private void ClampInfoWidth()
    {
        if (InfoColumn is null || SidebarColumn is null || CharacterPanel is null || ChatColumn is null)
        {
            return;
        }

        if (CharacterPanel.Visibility != Visibility.Visible)
        {
            return;
        }

        var sidebar = SidebarColumn.ActualWidth > 0 ? SidebarColumn.ActualWidth : SidebarColumn.Width.Value;
        var room = ActualWidth - sidebar - ChatColumn.MinWidth - 20;
        var max = Math.Max(260, Math.Min(520, room));

        InfoColumn.MaxWidth = max;

        if (InfoColumn.Width.Value > max)
        {
            InfoColumn.Width = new GridLength(max);
        }
    }

    private void FitToWorkArea()
    {
        var work = SystemParameters.WorkArea;

        Width = Math.Min(Width, work.Width * 0.95);
        Height = Math.Min(Height, work.Height * 0.95);

        if (Width < MinWidth)
        {
            Width = MinWidth;
        }

        if (Height < MinHeight)
        {
            Height = MinHeight;
        }

        Left = work.Left + (work.Width - Width) / 2;
        Top = work.Top + (work.Height - Height) / 2;
    }

    // ── 角色栏 ───────────────────────────────────────────

    private void LoadExpanded()
    {
        var saved = _db.GetSetting("expanded_chars");
        if (string.IsNullOrWhiteSpace(saved))
        {
            return;
        }

        foreach (var id in saved.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            _expanded.Add(id);
        }
    }

    private void SaveExpanded() =>
        _db.SetSetting("expanded_chars", string.Join(",", _expanded));

    private void LoadSidebar()
    {
        var keepChat = _chatId;
        var keepCharacter = _card?.Id;

        _suppressSelection = true;
        _sidebar.Clear();

        foreach (var character in _db.GetCharacterSummaries())
        {
            var chats = _db.GetChats(character.Id);
            var expanded = _expanded.Contains(character.Id);

            _sidebar.Add(new SidebarItem(
                false,
                character.Id,
                "",
                character.Name,
                character.Initial,
                character.Pinned ? "📌 " + character.TimeLabel : character.TimeLabel,
                chats.Count > 0 ? (expanded ? "▾" : "▸") : "",
                character.Pinned));

            if (!expanded)
            {
                continue;
            }

            foreach (var chat in chats)
            {
                _sidebar.Add(new SidebarItem(true, character.Id, chat.Id, chat.Display, "", chat.TimeLabel, "", false));
            }
        }

        var target = _sidebar.FirstOrDefault(i => i.IsChat && i.ChatId == keepChat && i.CharacterId == keepCharacter)
                     ?? _sidebar.FirstOrDefault(i => !i.IsChat && i.CharacterId == keepCharacter)
                     ?? _sidebar.FirstOrDefault();

        CharacterList.SelectedItem = target;
        _suppressSelection = false;
    }

    private void CharacterList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || CharacterList.SelectedItem is not SidebarItem item)
        {
            return;
        }

        if (item.IsChat)
        {
            OpenChat(item.CharacterId, item.ChatId);
            return;
        }

        OpenCharacter(item.CharacterId);
    }

    private void OpenCharacter(string characterId)
    {
        var record = _db.GetCharacter(characterId);
        if (record is null || record.Id == _card?.Id)
        {
            return;
        }

        ApplyCharacter(record);
    }

    private void OpenChat(string characterId, string chatId)
    {
        if (_card?.Id != characterId)
        {
            var record = _db.GetCharacter(characterId);
            if (record is null)
            {
                return;
            }

            ApplyCharacter(record, chatId);
            return;
        }

        if (_chatId == chatId)
        {
            return;
        }

        LoadChat(chatId);
    }

    private void ToggleExpand_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SidebarItem item || item.IsChat)
        {
            return;
        }

        if (!_expanded.Add(item.CharacterId))
        {
            _expanded.Remove(item.CharacterId);
        }

        SaveExpanded();
        LoadSidebar();
    }

    private void CharacterList_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (System.Windows.Controls.ItemsControl.ContainerFromElement(
                CharacterList, e.OriginalSource as DependencyObject) is not System.Windows.Controls.ListBoxItem row)
        {
            return;
        }

        if (row.DataContext is not SidebarItem item)
        {
            return;
        }

        e.Handled = true;

        if (item.IsChat)
        {
            _menuChatId = item.ChatId;
            _menuCharId = item.CharacterId;
            _menuChatTitle = item.Name;

            var chatMenu = (ContextMenu)FindResource("ChatMenu");
            chatMenu.PlacementTarget = row;
            chatMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            chatMenu.IsOpen = true;
            return;
        }

        _menuTarget = new CharacterSummary(item.CharacterId, item.Name, "", item.Initial, 0, item.Pinned);

        var menu = (ContextMenu)FindResource("CharacterMenu");
        if (menu.Items[1] is MenuItem pinItem)
        {
            pinItem.Header = item.Pinned ? Loc.Instance.T("Unpin") : Loc.Instance.T("Pin");
        }

        menu.PlacementTarget = row;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private void TogglePin_Click(object sender, RoutedEventArgs e)
    {
        if (_menuTarget is null)
        {
            return;
        }

        _db.SetPinned(_menuTarget.Id, !_menuTarget.Pinned);
        LoadSidebar();
    }

    /// <summary>右键重命名：开一个跟设置同款深色输入窗口。</summary>
    private void RenameCharacter_Click(object sender, RoutedEventArgs e)
    {
        if (_menuTarget is null)
        {
            return;
        }

        var dialog = new Dialogs.InputDialog(
            Loc.Instance.T("Rename"),
            Loc.Instance.T("Name"),
            _menuTarget.Name,
            Loc.Instance.T("Save"))
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true || dialog.Value.Length == 0)
        {
            return;
        }

        _db.RenameCharacter(_menuTarget.Id, dialog.Value);

        // 改的是目前开着的角色时，标题与右侧面板一起更新
        if (_card is not null && _card.Id == _menuTarget.Id)
        {
            _card = _card with { Name = dialog.Value };
            _character.Name = dialog.Value;
            AvatarInitial.Text = dialog.Value.Length > 0 ? dialog.Value[..1] : "?";

            if (CharacterPanel.Visibility == Visibility.Visible)
            {
                FillCharacterPanel();
            }
        }

        LoadSidebar();
    }

    /// <summary>
    /// 汇入酒馆聊天记录（.jsonl / .json）：开 𫔭一条新对话，把消息按原时间倒进去。
    /// </summary>
    // ── 移动对话到另一个角色 ───────────────────────────

    private void MoveChat_Click(object sender, RoutedEventArgs e)
    {
        if (_menuChatId.Length == 0)
        {
            return;
        }

        var owner = _db.GetChatCharacterId(_menuChatId);
        var characters = _db.GetAllCharacters()
            .Where(c => c.Id != owner)
            .ToList();

        if (characters.Count == 0)
        {
            MessageBox.Show(
                Loc.Instance.Pick("只有一个角色，没有可以移动的目标。", "只有一個角色，沒有可以移動的目標。"),
                Loc.Instance.Pick("移动到角色", "移動到角色"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        MoveChatList.ItemsSource = null;
        MoveChatList.ItemsSource = characters;
        MoveChatList.SelectedIndex = 0;
        ShowLayer(MoveChatLayer);
    }

    private void CloseMoveChat_Click(object sender, RoutedEventArgs e)
    {
        MoveChatLayer.Visibility = Visibility.Collapsed;
    }

    private void ConfirmMoveChat_Click(object sender, RoutedEventArgs e)
    {
        if (MoveChatList.SelectedItem is not CharacterSummary target || _menuChatId.Length == 0)
        {
            return;
        }

        var chatId = _menuChatId;
        var wasOpen = chatId == _chatId;

        _db.MoveChat(chatId, target.Id);

        // 目标角色展开 𫔭，并记住这条对话
        _expanded.Add(target.Id);
        SaveExpanded();
        _db.SetSetting("last_chat_" + target.Id, chatId);

        MoveChatLayer.Visibility = Visibility.Collapsed;

        var record = _db.GetCharacter(target.Id);
        if (record is not null)
        {
            ApplyCharacter(record, wasOpen ? chatId : null);
        }

        LoadSidebar();
        AddSystemNotice(Loc.Instance.Pick(
            $"对话已移动到「{target.Name}」。",
            $"對話已移動到「{target.Name}」。"));
    }
    private void ImportChatLog_Click(object sender, RoutedEventArgs e)
    {
        if (_menuTarget is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Instance.Pick("导入对话记录", "匯入對話記錄"),
            Filter = Loc.Instance.Pick("聊天记录 (*.jsonl;*.json)|*.jsonl;*.json|所有文件 (*.*)|*.*", "聊天記錄 (*.jsonl;*.json)|*.jsonl;*.json|所有檔案 (*.*)|*.*")
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        List<Services.ChatLogImporter.Entry> entries;
        try
        {
            entries = Services.ChatLogImporter.ParseFile(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Loc.Instance.Pick("导入对话记录", "匯入對話記錄"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (entries.Count == 0)
        {
            MessageBox.Show(
                Loc.Instance.Pick("这个文件里没有可导入的消息。", "這個檔案裡沒有可匯入的訊息。"),
                Loc.Instance.Pick("导入对话记录", "匯入對話記錄"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        WriteChatLog(_menuTarget.Id, entries, Path.GetFileNameWithoutExtension(dialog.FileName));
    }

    /// <summary>
    /// 左栏入口：不指定角色。先按档名找同名角色，没有就建一个只有名字的空角色再汇入。
    /// </summary>
    private void ImportChatLogToolbar_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Instance.Pick("导入对话记录", "匯入對話記錄"),
            Filter = Loc.Instance.Pick("聊天记录 (*.jsonl;*.json)|*.jsonl;*.json|所有文件 (*.*)|*.*", "聊天記錄 (*.jsonl;*.json)|*.jsonl;*.json|所有檔案 (*.*)|*.*")
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        List<Services.ChatLogImporter.Entry> entries;
        try
        {
            entries = Services.ChatLogImporter.ParseFile(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Loc.Instance.Pick("导入对话记录", "匯入對話記錄"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (entries.Count == 0)
        {
            MessageBox.Show(
                Loc.Instance.Pick("这个文件里没有可导入的消息。", "這個檔案裡沒有可匯入的訊息。"),
                Loc.Instance.Pick("导入对话记录", "匯入對話記錄"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var name = Path.GetFileNameWithoutExtension(dialog.FileName);

        // 找同名角色；没有就建一个空壳（只有名字，设定之后可以补）
        var existing = _db.GetAllCharacters().FirstOrDefault(c => c.Name == name);
        string characterId;
        if (existing is null)
        {
            var record = new CharacterRecord(
                Guid.NewGuid().ToString("N"),
                name,
                "",
                "",
                "",
                "",
                "",
                "",
                "{}");

            _db.SaveCharacter(record);
            characterId = record.Id;
        }
        else
        {
            characterId = existing.Id;
        }

        var record2 = _db.GetCharacter(characterId);
        if (record2 is not null)
        {
            ApplyCharacter(record2);
        }

        WriteChatLog(characterId, entries, name);
    }

    /// <summary>把解析好的记录写成一条新对话，并切过去。</summary>
    private void WriteChatLog(string characterId, List<Services.ChatLogImporter.Entry> entries, string title)
    {
        var chatId = _db.CreateChat(characterId);

        foreach (var entry in entries)
        {
            _db.AddMessageAt(chatId, entry.Role, entry.Content, entry.CreatedAt);
        }

        _db.RenameChat(chatId, title);

        _expanded.Add(characterId);
        SaveExpanded();
        _db.SetSetting("last_character", characterId);
        _db.SetSetting("last_chat_" + characterId, chatId);

        var record = _db.GetCharacter(characterId);
        if (record is not null)
        {
            ApplyCharacter(record, chatId);
        }

        LoadSidebar();
        AddSystemNotice(Loc.Instance.Pick(
            $"已导入 {entries.Count} 条消息。",
            $"已匯入 {entries.Count} 則訊息。"));
    }
    private void ClearChat_Click(object sender, RoutedEventArgs e)
    {
        if (_menuTarget is null)
        {
            return;
        }

        var answer = MessageBox.Show(
            Loc.Instance.Pick($"清空「{_menuTarget.Name}」的这段对话？\n角色本身保留，这段对话不能复原。", $"清空「{_menuTarget.Name}」的這段對話？\n角色本身保留，這段對話不能復原。"),
            Loc.Instance.T("ClearChatTitle"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        var record = _db.GetCharacter(_menuTarget.Id);
        if (record is null)
        {
            return;
        }

        // 清的是「这个角色目前开着的那条」，没开着就清最新的一条
        var chatId = _card?.Id == record.Id && _chatId.Length > 0
            ? _chatId
            : _db.GetChats(record.Id).FirstOrDefault()?.Id;

        if (chatId is null)
        {
            return;
        }

        _db.ClearChat(chatId);

        if (_card?.Id == record.Id)
        {
            LoadChat(chatId);
        }

        LoadSidebar();
    }

    private void NewChat_Click(object sender, RoutedEventArgs e)
    {
        if (_menuTarget is null)
        {
            return;
        }

        var record = _db.GetCharacter(_menuTarget.Id);
        if (record is null)
        {
            return;
        }

        var chatId = _db.CreateChat(record.Id);
        _expanded.Add(record.Id);
        ApplyCharacter(record, chatId);
        LoadSidebar();
    }

    private void RenameChat_Click(object sender, RoutedEventArgs e)
    {
        if (_menuChatId.Length == 0)
        {
            return;
        }

        var dialog = new Dialogs.InputDialog(Loc.Instance.T("RenameChat"), Loc.Instance.T("RenamingChat"), _menuChatTitle, Loc.Instance.T("Save"))
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true || dialog.Value.Length == 0)
        {
            return;
        }

        _db.RenameChat(_menuChatId, dialog.Value);
        LoadSidebar();
    }

    private void DeleteChat_Click(object sender, RoutedEventArgs e)
    {
        if (_menuChatId.Length == 0)
        {
            return;
        }

        var answer = MessageBox.Show(
            Loc.Instance.T("ConfirmDeleteChat"),
            Loc.Instance.T("DeleteChatTitle"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        var wasCurrent = _chatId == _menuChatId;
        _db.DeleteChat(_menuChatId);

        if (wasCurrent)
        {
            _chatId = "";
            var record = _card is null ? null : _db.GetCharacter(_card.Id);
            if (record is not null)
            {
                ApplyCharacter(record);
            }
        }

        LoadSidebar();
    }

    private void DeleteCharacter_Click(object sender, RoutedEventArgs e)
    {
        if (_menuTarget is null)
        {
            return;
        }

        var summary = _menuTarget;
        var answer = MessageBox.Show(
            Loc.Instance.Pick(
                $"删除角色「{summary.Name}」？\n它的对话也会一起删掉，不能复原。",
                $"刪除角色「{summary.Name}」？\n它的對話也會一起刪掉，不能復原。"),
            Loc.Instance.T("DeleteCharacter"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        _db.DeleteCharacter(summary.Id);

        if (summary.Id == _card?.Id)
        {
            _card = null;
            _messages.Clear();
            _chatId = "";
        }

        LoadSidebar();

        if (_sidebar.Count == 0)
        {
            CreateDemoCharacter();
            LoadSidebar();
        }

        if (_card is null && CharacterList.SelectedItem is CharacterSummary next)
        {
            var record = _db.GetCharacter(next.Id);
            if (record is not null)
            {
                ApplyCharacter(record);
            }
        }
    }


    /// <summary>上次拖出来的左栏宽度，收起来时记住，展开时还原。</summary>
    private double _sidebarWidthBeforeHide = 248;

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
    {
        var show = Sidebar.Visibility != Visibility.Visible;

        if (show)
        {
            Sidebar.Visibility = Visibility.Visible;
            SidebarSplitter.Visibility = Visibility.Visible;

            // 栏宽要一起还原，否则只把内容显示回来、栏位仍是 0
            SidebarColumn.MinWidth = 240;   // 还原最小宽度
            SidebarColumn.Width = new GridLength(_sidebarWidthBeforeHide);
            return;
        }

        _sidebarWidthBeforeHide = Math.Max(SidebarColumn.Width.Value, SidebarColumn.MinWidth);
        Sidebar.Visibility = Visibility.Collapsed;
        SidebarSplitter.Visibility = Visibility.Collapsed;

        // 光把 Border 藏起来，栏位还占着空间，聊天区不会补过去
        // MinWidth 会压过 Width=0，必须先放掉，否则栏位仍占着 240
        SidebarColumn.MinWidth = 0;
        SidebarColumn.Width = new GridLength(0);
    }

    // ── 启动 ─────────────────────────────────────────────

    private void LoadSettingsIntoUi()
    {
        // 记忆整理用哪个模型（这项在设置里，不在记忆页）
        MemoryModelCheck.IsChecked = _db.GetSetting("memory_model_enabled") == "1";
        MemoryModelBox.Text = _db.GetSetting("memory_model_id") ?? "";
        MemoryEndpointBox.Text = _db.GetSetting("memory_model_endpoint") ?? "";
        MemoryKeyBox.Password = _db.GetSecret("memory_model_key");
        // 语言要先套用，后面拼出来的文字才会是对的
        _loadingLanguage = true;

        // 存的是哪個就套哪個；「跟隨系統」存的是 auto，第一次啟動（沒有紀錄）也走偵測
        var saved = _db.GetSetting("language");
        var language = saved switch
        {
            Loc.Traditional => Loc.Traditional,
            Loc.English => Loc.English,
            Loc.Simplified => Loc.Simplified,
            _ => Loc.DetectFromSystem()
        };

        Loc.Instance.Language = language;
        LangHans.IsChecked = language == Loc.Simplified;
        LangHant.IsChecked = language == Loc.Traditional;
        LangEn.IsChecked = language == Loc.English;
        LangAuto.IsChecked = string.IsNullOrEmpty(saved) || saved == "auto";
        _loadingLanguage = false;

        SyncThemePills();

        UpdatePreviewLabel();

        var model = _db.GetSetting("model");
        if (!string.IsNullOrEmpty(model))
        {
            _settings.Model = model;
        }

        _settings.Endpoint = _db.GetSetting("endpoint") is { Length: > 0 } ep ? ep : _settings.Endpoint;
        _settings.ModelId = _db.GetSetting("model_id") is { Length: > 0 } mi ? mi : _settings.ModelId;

        // 服务商：资料库存 provider 代号，旧资料就从端点猜
        _suppressProviderChecked = true;
        var provider = _db.GetSetting("provider");
        if (string.IsNullOrWhiteSpace(provider))
        {
            provider = _settings.Endpoint.Contains("openrouter", StringComparison.OrdinalIgnoreCase) ? "openrouter"
                : _settings.Endpoint.Contains("openai.com", StringComparison.OrdinalIgnoreCase) ? "openai"
                : _settings.Endpoint.Contains("deepseek", StringComparison.OrdinalIgnoreCase) ? "deepseek"
                : "custom";
        }

        ProviderDeepSeek.IsChecked = provider == "deepseek";
        ProviderOpenAi.IsChecked = provider == "openai";
        ProviderOpenRouter.IsChecked = provider == "openrouter";
        ProviderCustom.IsChecked = provider is not ("deepseek" or "openai" or "openrouter");
        _settings.Model = provider;
        _suppressProviderChecked = false;
        if (double.TryParse(_db.GetSetting("temperature"), out var t))
        {
            _settings.Temperature = Math.Clamp(t, 0, 2);
        }

        _settings.ContextLength = ParseInt(_db.GetSetting("context_length"), 8192);
        _settings.MaxReplyTokens = ParseInt(_db.GetSetting("max_reply"), 800);
        _settings.Stream = _db.GetSetting("stream") != "0";
        _settings.PersonaName = _db.GetSetting("persona") is { Length: > 0 } p ? p : "我";

        var key = _db.GetSecret("api_key");
        if (!string.IsNullOrEmpty(key))
        {
            KeyBox.Password = key;
            _settings.ApiKey = key;
        }

        TempSlider.Value = _settings.Temperature;
        TempBox.Text = _settings.Temperature.ToString("0.00");

        if (double.TryParse(_db.GetSetting("top_p"), out var topP))
        {
            _settings.TopP = Math.Clamp(topP, 0.1, 1);
        }

        if (double.TryParse(_db.GetSetting("frequency_penalty"), out var freq))
        {
            _settings.FrequencyPenalty = Math.Clamp(freq, 0, 2);
        }

        if (double.TryParse(_db.GetSetting("presence_penalty"), out var pres))
        {
            _settings.PresencePenalty = Math.Clamp(pres, 0, 2);
        }

        _settings.StopWords = _db.GetSetting("stop_words") ?? "";

        _loadingPreset = true;
        TopPSlider.Value = _settings.TopP;
        TopPBox.Text = _settings.TopP.ToString("0.00");
        FreqSlider.Value = _settings.FrequencyPenalty;
        FreqBox.Text = _settings.FrequencyPenalty.ToString("0.0");
        PresSlider.Value = _settings.PresencePenalty;
        PresBox.Text = _settings.PresencePenalty.ToString("0.0");
        StopWordsBox.Text = _settings.StopWords;
        _loadingPreset = false;

        ContextBox.Text = _settings.ContextLength.ToString();
        ApplyContextLength();
        MaxReplyBox.Text = _settings.MaxReplyTokens.ToString();
        StreamCheck.IsChecked = _settings.Stream;
        EndpointBox.Text = _settings.Endpoint;
        ModelIdBox.Text = _settings.ModelId;
        LoadCachedModels();
    }

    /// <summary>上下文长度上限 1 000 000；超过 32k 开始提示「越大越慢越贵」。</summary>
    private const int ContextMax = 1_000_000;
    private const int ContextWarnFrom = 32_768;

    /// <summary>把输入框的值收进设定，顺便检查范围和显示提示。</summary>
    private void ApplyContextLength()
    {
        var typed = ParseInt(ContextBox.Text, 8192);
        var value = Math.Clamp(typed, 1024, ContextMax);

        ContextBox.Text = value.ToString();
        _settings.ContextLength = value;

        if (typed > ContextMax)
        {
            ContextWarn.Text = Loc.Instance.T("ContextWarnClamp");
            ContextWarn.Visibility = Visibility.Visible;
        }
        else if (value > ContextWarnFrom)
        {
            ContextWarn.Text = Loc.Instance.T("ContextWarnBig");
            ContextWarn.Visibility = Visibility.Visible;
        }
        else
        {
            ContextWarn.Visibility = Visibility.Collapsed;
        }
    }
    private void SaveSettingsFromUi()
    {
        _settings.ApiKey = KeyBox.Password;
        _db.SetSetting("model", _settings.Model);
        _db.SetSetting("provider", _settings.Model);
        _db.SetSecret("api_key", _settings.ApiKey);
        _db.SetSetting("endpoint", _settings.Endpoint);
        _db.SetSetting("model_id", _settings.ModelId);
        _db.SetSetting("temperature", _settings.Temperature.ToString("0.###"));
        _db.SetSetting("top_p", _settings.TopP.ToString("0.###"));
        _db.SetSetting("frequency_penalty", _settings.FrequencyPenalty.ToString("0.###"));
        _db.SetSetting("presence_penalty", _settings.PresencePenalty.ToString("0.###"));
        _db.SetSetting("stop_words", _settings.StopWords);
        _db.SetSetting("context_length", _settings.ContextLength.ToString());
        _db.SetSetting("max_reply", _settings.MaxReplyTokens.ToString());
        _db.SetSetting("stream", _settings.Stream ? "1" : "0");
        _db.SetSetting("persona", _settings.PersonaName);
        _db.SetSetting("language", Loc.Instance.Language);
    }

    private void LoadStartupCharacter()
    {
        var last = _db.GetLastCharacter();

        // 只有「一个角色都没有」才建示例角色。原本只要没有「上次角色」就建，
        // 结果导入了一堆卡但还没点开的库，会凭空多出一个示例角色。
        if (last is null && _db.GetAllCharacters().Count == 0)
        {
            CreateDemoCharacter();
            last = _db.GetCharacter(DemoCharacterId);
        }

        // 库里有角色却没有 last_character 记录时（迁移、换版、导入），
        // 以前会一条都不加载，界面空着像坏了；退而求其次先开第一张卡
        last ??= _db.GetAllCharacters().FirstOrDefault();

        if (last is not null)
        {
            ApplyCharacter(last);
        }

        LoadSidebar();
    }

    private void CreateDemoCharacter()
    {
        var record = new CharacterRecord(
            DemoCharacterId,
            Loc.Instance.Pick("示例角色", "示例角色"),
            "",
            Loc.Instance.Pick(
                "这是一个示例角色，让你第一次打开时不至于一片空白。可以在人物设定里改掉，或者删掉换成自己的卡。",
                "這是一個示例角色，讓你第一次打開時不至於一片空白。可以在人物設定裡改掉，或者刪掉換成自己的卡。"),
            "",
            "",
            Loc.Instance.Pick("（空房间，灯还没开）", "（空房間，燈還沒開）"),
            "",
            "");
        _db.SaveCharacter(record);
    }

    /// <summary>切到某个角色；chatId 给空就接续上次那条对话。</summary>
    private void ApplyCharacter(CharacterRecord record, string? chatId = null)
    {
        _card = record;
        _character.Name = record.Name;
        _character.Description = record.Description;
        _character.Personality = record.Personality;
        _character.Scenario = record.Scenario;

        AvatarInitial.Text = record.Name.Length > 0 ? record.Name[..1] : "?";
        ShowAvatar(record.AvatarPath);

        var target = chatId ?? LastChatFor(record.Id) ?? _db.GetChats(record.Id).FirstOrDefault()?.Id;
        if (string.IsNullOrEmpty(target))
        {
            target = _db.CreateChat(record.Id);
        }

        _expanded.Add(record.Id);
        SaveExpanded();
        _db.SetSetting("last_character", record.Id);
        LoadChat(target);

        // 人物设定面板开着时，跟着换到新角色，否则会停留在上一个角色的资料
        if (CharacterPanel is not null && CharacterPanel.Visibility == Visibility.Visible)
        {
            FillCharacterPanel();
        }
    }

    /// <summary>上次在这个角色用的是哪一条对话（找不到就回 null）。</summary>
    private string? LastChatFor(string characterId)
    {
        var saved = _db.GetSetting("last_chat_" + characterId);
        if (string.IsNullOrEmpty(saved))
        {
            return null;
        }

        return _db.GetChats(characterId).Any(c => c.Id == saved) ? saved : null;
    }

    /// <summary>把某一条对话的消息载进画面。</summary>
    private void LoadChat(string chatId)
    {
        _chatId = chatId;
        _messages.Clear();

        foreach (var (id, role, content, createdAt, usage) in _db.GetMessages(_chatId))
        {
            _messages.Add(new ChatMessage
            {
                Id = id,
                Role = role == "user" ? MessageRole.User : MessageRole.Assistant,
                Text = content,
                UsageText = FormatUsage(usage),
                Time = DateTimeOffset.FromUnixTimeMilliseconds(createdAt).LocalDateTime
            });
        }

        // 切對話時狀態行也要跟上：拿最後一條帶用量的訊息來顯示
        var lastUsage = _messages
            .Select(m => ParseUsage(m.UsageText))
            .LastOrDefault(u => u is not null);

        UpdateUsageStrip(lastUsage, 0);

        if (_messages.Count == 0 && _card is not null && !string.IsNullOrWhiteSpace(_card.FirstMessage))
        {
            var id = _db.AddMessage(_chatId, "assistant", _card.FirstMessage);
            _messages.Add(new ChatMessage
            {
                Id = id,
                Role = MessageRole.Assistant,
                Text = _card.FirstMessage
            });
        }

        if (_card is not null)
        {
            _db.SetSetting("last_chat_" + _card.Id, _chatId);
        }

        ScrollToBottom();
        UpdateTailAffordance();
    }

    /// <summary>
    /// 圆形头像：把图塞进 Border 的 Background（ImageBrush），
    /// 而不是塞 Image——Border 的 CornerRadius 不会裁切子元素，Image 会露出方形边角。
    /// </summary>
    private static bool ApplyRoundAvatar(Border border, TextBlock initial, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();

            border.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
            initial.Visibility = Visibility.Collapsed;
            return true;
        }

        // 用 SetResourceReference 而不是 null：保留動態資源，換主題才會跟著變
        border.SetResourceReference(Border.BackgroundProperty, "AvatarBrush");
        initial.Visibility = Visibility.Visible;
        return false;
    }
    private void ShowAvatar(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            HeaderAvatarBorder.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
            AvatarInitial.Visibility = Visibility.Collapsed;
        }
        else
        {
            HeaderAvatarBorder.SetResourceReference(Border.BackgroundProperty, "AvatarBrush");
            AvatarInitial.Visibility = Visibility.Visible;
        }
    }

    // ── 汇入角色卡 ───────────────────────────────────────

    private void ImportCard_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Instance.Pick("选择角色卡", "選擇角色卡"),
            Filter = Loc.Instance.Pick(
                "角色卡 (*.png;*.json)|*.png;*.json|所有文件 (*.*)|*.*",
                "角色卡 (*.png;*.json)|*.png;*.json|所有檔案 (*.*)|*.*")
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        ImportCard(dialog.FileName);
    }

    private void ImportCard(string path)
    {
        try
        {
            var card = CardImporter.FromFile(path);
            var id = Guid.NewGuid().ToString("N");
            string? avatarPath = null;
            var avatarBytes = 0;

            if (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
            {
                avatarPath = Path.Combine(_db.DataDirectory, "avatars", id + ".png");
                File.Copy(path, avatarPath, overwrite: true);
                avatarBytes = (int)new FileInfo(avatarPath).Length;
            }

            var record = new CharacterRecord(
                id,
                card.Name,
                avatarPath ?? "",
                card.Description,
                card.Personality,
                card.Scenario,
                card.FirstMessage,
                card.ExampleDialogue,
                card.RawJson);

            _db.SaveCharacter(record, avatarPath, avatarBytes);
            ApplyCharacter(record);
            LoadSidebar();

            AddSystemNotice(Loc.Instance.T("Imported") + $"{card.Name}」（{card.Spec}）");
            DrawerLayer.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            AddSystemNotice(Loc.Instance.T("ImportFailed") + ex.Message);
            ShowLayer(DrawerLayer);
        }
    }

    // ── 连接测试 ─────────────────────────────────────────

    private enum ConnState
    {
        Unknown,
        Testing,
        Ok,
        Warning,
        Failed
    }

    private void SetConnState(ConnState state, string text, string detail)
    {
        var color = state switch
        {
            ConnState.Ok => Color.FromRgb(0x5F, 0xBF, 0x7F),
            ConnState.Warning => Color.FromRgb(0xD9, 0xA2, 0x5F),
            ConnState.Failed => Color.FromRgb(0xE0, 0x70, 0x70),
            ConnState.Testing => Color.FromRgb(0xD9, 0xA2, 0x5F),
            _ => Color.FromRgb(0x6B, 0x72, 0x80)
        };

        StatusDot.Fill = new SolidColorBrush(color);
        StatusText.Text = text;
        StatusDetail.Text = detail;
    }

    private async void TestConnection_Click(object sender, RoutedEventArgs e)
    {
        if (_testing)
        {
            return;
        }

        _settings.ApiKey = KeyBox.Password;
        _settings.Endpoint = EndpointBox.Text.Trim();
        _settings.ModelId = ModelIdBox.Text.Trim();

        _testing = true;
        TestButton.IsEnabled = false;
        SetConnState(ConnState.Testing, Loc.Instance.T("Testing"), Loc.Instance.T("TestingNow") + _settings.Endpoint);

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var result = await _llm.TestAsync(_settings.Endpoint, _settings.ApiKey, _settings.ModelId, cts.Token);

            if (result.Ok && result.Warning)
            {
                SetConnState(ConnState.Warning, Loc.Instance.T("ConnectedWarn"), result.Message);
            }
            else if (result.Ok)
            {
                SetConnState(ConnState.Ok, Loc.Instance.T("Connected"), result.Message);
            }
            else
            {
                SetConnState(ConnState.Failed, Loc.Instance.T("ConnectFailed"), result.Message);
            }

            if (result.Ok)
            {
                _db.SetSetting("onboarded", "1");

                // 首次引导：绿灯后自己关掉，别让人还要去按关闭
                if (_onboardingClosePending)
                {
                    _onboardingClosePending = false;
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                    timer.Tick += (_, _) =>
                    {
                        timer.Stop();
                        if (!_testing)
                        {
                            if (MoveChatLayer.Visibility == Visibility.Visible)
            {
                MoveChatLayer.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }

            if (WorldLayer.Visibility == Visibility.Visible)
            {
                CloseWorldBook_Click(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            CloseDrawer();
                        }
                    };
                    timer.Start();
                }
            }
        }
        catch (OperationCanceledException)
        {
            SetConnState(ConnState.Failed, Loc.Instance.Pick("连接超时", "連線逾時"), Loc.Instance.Pick("20 秒内没有回应，检查网络或端点", "20 秒內沒有回應，檢查網路或端點"));
        }
        catch (Exception ex)
        {
            SetConnState(ConnState.Failed, Loc.Instance.T("TestError"), ex.Message);
        }
        finally
        {
            _testing = false;
            TestButton.IsEnabled = true;
        }
    }

    private void ResetConnState()
    {
        if (!_testing)
        {
            SetConnState(ConnState.Unknown, Loc.Instance.T("Untested"), Loc.Instance.T("SettingsChanged"));
        }
    }

    // ── 消息操作 ─────────────────────────────────────────

    private void MessageList_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var message = FindMessage(e.OriginalSource as DependencyObject);
        if (message is null || _busy)
        {
            return;
        }

        e.Handled = true;
        _menuMessage = message;

        var menu = (ContextMenu)FindResource("MessageMenu");
        var isLastAssistant = message.Role == MessageRole.Assistant && _messages.LastOrDefault() == message;
        if (menu.Items[1] is MenuItem regenerate)
        {
            regenerate.IsEnabled = isLastAssistant;
        }

        menu.PlacementTarget = sender as UIElement;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private static ChatMessage? FindMessage(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is FrameworkElement { DataContext: ChatMessage message })
            {
                return message;
            }

            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }

    private void CopyMessage_Click(object sender, RoutedEventArgs e)
    {
        if (_menuMessage is null || string.IsNullOrEmpty(_menuMessage.Text))
        {
            return;
        }

        try
        {
            Clipboard.SetText(_menuMessage.Text);
        }
        catch (Exception)
        {
            AddSystemNotice(Loc.Instance.Pick("复制失败，剪贴板被其他程序占用", "複製失敗，剪貼簿被其他程式占用"));
        }
    }

    private async void RegenerateMessage_Click(object sender, RoutedEventArgs e)
    {
        if (_menuMessage is null || _busy)
        {
            return;
        }

        var last = _messages.LastOrDefault();
        if (last is null || last.Role != MessageRole.Assistant)
        {
            return;
        }

        if (!string.IsNullOrEmpty(last.Id))
        {
            _db.DeleteMessage(last.Id);
        }

        _messages.Remove(last);
        await GenerateReplyAsync();
    }

    /// <summary>
    /// 从这条消息处开分支：把它及之前的消息复制到一条新对话，然后切过去。
    /// 原来的对话原封不动，所以可以从同一处分出好几条。
    /// </summary>
    private void BranchMessage_Click(object sender, RoutedEventArgs e)
    {
        if (_menuMessage is null || _card is null || string.IsNullOrEmpty(_menuMessage.Id))
        {
            return;
        }

        var current = _db.GetChats(_card.Id).FirstOrDefault(c => c.Id == _chatId);
        var baseTitle = current?.Title;
        if (string.IsNullOrWhiteSpace(baseTitle))
        {
            baseTitle = Loc.Instance.Pick("对话", "對話");
        }

        var title = baseTitle + Loc.Instance.Pick(" · 分支", " · 分支");

        try
        {
            var newChatId = _db.ForkChat(_chatId, _menuMessage.Id, title);
            _expanded.Add(_card.Id);
            SaveExpanded();
            LoadSidebar();
            LoadChat(newChatId);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Loc.Instance.T("ImportFailed") + ex.Message,
                Loc.Instance.T("BranchFromHere"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }
    private void DeleteMessage_Click(object sender, RoutedEventArgs e)
    {
        if (_menuMessage is null)
        {
            return;
        }

        var answer = MessageBox.Show(
            Loc.Instance.T("ConfirmDeleteMessage"),
            Loc.Instance.T("DeleteMessageTitle"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        if (!string.IsNullOrEmpty(_menuMessage.Id))
        {
            _db.DeleteMessage(_menuMessage.Id);
        }

        _messages.Remove(_menuMessage);
        _menuMessage = null;
    }

    private async void RegenerateTail_Click(object sender, RoutedEventArgs e)
    {
        await GenerateReplyAsync();
    }

    /// <summary>最后一条是自己的消息、而且没有在生成时，才显示「重新生成回复」。</summary>
    private void UpdateTailAffordance()
    {
        if (TailRegenerateButton is null)
        {
            return;
        }

        var show = !_busy && _messages.Count > 0 && _messages[^1].Role == MessageRole.User;
        TailRegenerateButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── 汇出与备份 ───────────────────────────────────────

    private void ExportCurrentChat_Click(object sender, RoutedEventArgs e)
    {
        if (_card is null || _chatId.Length == 0)
        {
            return;
        }

        var chat = _db.GetChats(_card.Id).FirstOrDefault(c => c.Id == _chatId);
        if (chat is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.Instance.T("ExportThis"),
            FileName = $"{_card.Name}-{DateTime.Now:yyyyMMdd-HHmm}.md",
            Filter = "Markdown (*.md)|*.md|所有檔案 (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var text = DataExport.ChatToMarkdown(_card, chat, _db.GetMessages(_chatId));
        File.WriteAllText(dialog.FileName, text, new UTF8Encoding(true));
    }

    private void ExportAllChats_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.Instance.T("ExportAll"),
            FileName = $"chats-{DateTime.Now:yyyyMMdd-HHmm}.md",
            Filter = "Markdown (*.md)|*.md|所有檔案 (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, DataExport.AllToMarkdown(_db), new UTF8Encoding(true));
    }

    private void Backup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.Instance.T("BackupButton"),
            FileName = $"chat-backup-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            Filter = "Zip (*.zip)|*.zip"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            DataExport.BackupTo(_db, dialog.FileName);
            MessageBox.Show(
                Loc.Instance.Pick("备份完成：\n", "備份完成：\n") + dialog.FileName,
                Loc.Instance.T("BackupButton"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Loc.Instance.T("BackupButton"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Instance.T("RestoreTitle"),
            Filter = "Zip (*.zip)|*.zip|所有檔案 (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var confirm = MessageBox.Show(
            Loc.Instance.T("RestoreConfirm"),
            Loc.Instance.T("RestoreTitle"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        if (confirm != MessageBoxResult.OK)
        {
            return;
        }

        try
        {
            var safety = DataExport.RestoreFrom(_db, dialog.FileName);

            MessageBox.Show(
                Loc.Instance.T("RestoreDone") + safety + "\n\n" + Loc.Instance.T("RestoreNeedRestart"),
                Loc.Instance.T("RestoreTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true });
            }

            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Loc.Instance.T("RestoreTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _db.DataDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AddSystemNotice(ex.Message);
        }
    }
    // ── 人物设定面板 ─────────────────────────────────────

    private void OpenCharacterInfo_Click(object sender, RoutedEventArgs e)
    {
        if (_card is null)
        {
            return;
        }


        // 清掉身份那一行的选中状态：否则再点同一个身份时
        // SelectionChanged 不会触发，身份面板就打不开
        PersonaList.SelectedItem = null;
        _persona = null;
        IdentityPanel.Visibility = Visibility.Collapsed;

        FillCharacterPanel();
        ShowCharacterPanel(true);
    }

    /// <summary>把目前角色的资料填进面板：头像／名字／标签，以及三个页签的内容。</summary>
    // ── 左栏分页：角色 / 世界书 ──────────────────────────


    // ── 标题列导航 ──────────────────────────────────────


    private void ShowSidebar(bool show)
    {
        if (show)
        {
            var width = Math.Max(_sidebarWidthBeforeHide, 240);
            SidebarColumn.MinWidth = 240;
            SidebarColumn.Width = new GridLength(width);
            Sidebar.Visibility = Visibility.Visible;
            SidebarSplitter.Visibility = Visibility.Visible;
            return;
        }

        _sidebarWidthBeforeHide = Math.Max(SidebarColumn.Width.Value, 240);
        SidebarColumn.MinWidth = 0;
        SidebarColumn.Width = new GridLength(0);
        Sidebar.Visibility = Visibility.Collapsed;
        SidebarSplitter.Visibility = Visibility.Collapsed;
    }








    // ── 世界书（覆盖层）────────────────────────────────

    private WorldBook? _wbBook;
    private WorldEntry? _wbEntry;

    private void NavWorlds_Click(object sender, RoutedEventArgs e)
    {
        ShowLayer(WorldLayer);
        WbLoadBooks();

        if (WbPositionCombo.SelectedIndex < 0)
        {
            WbPositionCombo.SelectedIndex = 1;
        }
    }

    private void CloseWorldBook_Click(object sender, RoutedEventArgs e)
    {
        WorldLayer.Visibility = Visibility.Collapsed;
        BuildWorldBindings();
    }

    private void WbLoadBooks(string? selectId = null)
    {
        var books = _db.GetWorldBooks();
        WbBookList.ItemsSource = null;
        WbBookList.ItemsSource = books;

        if (books.Count == 0)
        {
            _wbBook = null;
            WbBookNameBox.Text = "";
            WbEntryList.ItemsSource = null;
            return;
        }

        var target = selectId is not null
            ? books.FirstOrDefault(b => b.Id == selectId) ?? books[0]
            : books.FirstOrDefault(b => b.Id == _wbBook?.Id) ?? books[0];

        WbBookList.SelectedItem = target;
    }

    private void WbBookList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WbBookList.SelectedItem is not WorldBook book)
        {
            return;
        }

        _wbBook = book;
        WbBookNameBox.Text = book.Name;
        WbLoadEntries();
    }

    private void WbLoadEntries(string? selectId = null)
    {
        if (_wbBook is null)
        {
            WbEntryList.ItemsSource = null;
            return;
        }

        var rows = _db.GetWorldEntries(_wbBook.Id).Select(x => new WorldEntryRow(x)).ToList();
        WbEntryList.ItemsSource = null;
        WbEntryList.ItemsSource = rows;

        if (selectId is not null)
        {
            WbEntryList.SelectedItem = rows.FirstOrDefault(x => x.Entry.Id == selectId);
        }
    }

    private void WbEntryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WbEntryList.SelectedItem is not WorldEntryRow row)
        {
            return;
        }

        _wbEntry = row.Entry;
        WbKeysBox.Text = row.Entry.Keys;
        WbContentBox.Text = row.Entry.Content;
        WbAlwaysCheck.IsChecked = row.Entry.Always;
        WbPositionCombo.SelectedIndex = Math.Clamp(row.Entry.Position, 0, 2);
    }

    private void WbAddBook_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Dialogs.InputDialog(
            Loc.Instance.Pick("新建世界书", "新建世界書"),
            Loc.Instance.Pick("书名", "書名"),
            Loc.Instance.Pick("新世界", "新世界"),
            Loc.Instance.Pick("创建", "建立")) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Value.Length == 0)
        {
            return;
        }

        var id = _db.SaveWorldBook(new WorldBook("", dialog.Value, ""));
        WbLoadBooks(id);
        WbHint.Text = Loc.Instance.Pick("已建好，接着加条目。", "已建好，接著加條目。");
    }

    private void WbImportBook_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Instance.Pick("导入世界书", "匯入世界書"),
            Filter = Loc.Instance.Pick("世界书 (*.json)|*.json|所有文件 (*.*)|*.*", "世界書 (*.json)|*.json|所有檔案 (*.*)|*.*")
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var id = WorldBookImporter.ImportFile(_db, dialog.FileName);
            WbLoadBooks(id);
            WbHint.Text = Loc.Instance.Pick("已导入。", "已匯入。");
        }
        catch (Exception ex)
        {
            WbWarn(ex.Message);
        }
    }

    private void WbSaveBookName_Click(object sender, RoutedEventArgs e)
    {
        if (_wbBook is null)
        {
            WbWarn(Loc.Instance.Pick("先建一本书，或从左边选一本。", "先建一本書，或從左邊選一本。"));
            return;
        }

        var name = WbBookNameBox.Text.Trim();
        if (name.Length == 0)
        {
            WbWarn(Loc.Instance.Pick("书名不能为空。", "書名不能為空。"));
            return;
        }

        _db.SaveWorldBook(_wbBook with { Name = name });
        WbLoadBooks(_wbBook.Id);
        WbHint.Text = Loc.Instance.Pick("书名已保存。", "書名已儲存。");
    }

    private void WbDeleteBook_Click(object sender, RoutedEventArgs e)
    {
        if (_wbBook is null)
        {
            return;
        }

        var confirm = MessageBox.Show(
            Loc.Instance.Pick(
                $"删除「{_wbBook.Name}」和它的所有条目？\n已经绑定它的角色会一起解除绑定。",
                $"刪除「{_wbBook.Name}」和它的所有條目？\n已經綁定它的角色會一起解除綁定。"),
            Loc.Instance.Pick("删除世界书", "刪除世界書"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        if (confirm != MessageBoxResult.OK)
        {
            return;
        }

        _db.DeleteWorldBook(_wbBook.Id);
        _wbBook = null;
        WbLoadBooks();
        WbHint.Text = Loc.Instance.Pick("已删除。", "已刪除。");
    }

    private void WbNewEntry_Click(object sender, RoutedEventArgs e)
    {
        _wbEntry = null;
        WbEntryList.SelectedItem = null;
        WbKeysBox.Text = "";
        WbContentBox.Text = "";
        WbAlwaysCheck.IsChecked = false;
        WbPositionCombo.SelectedIndex = 1;
        WbKeysBox.Focus();
        WbHint.Text = Loc.Instance.Pick("填关键字和内容，然后按保存条目。", "填關鍵字和內容，然後按儲存條目。");
    }

    private void WbSaveEntry_Click(object sender, RoutedEventArgs e)
    {
        if (_wbBook is null)
        {
            WbWarn(Loc.Instance.Pick("先建一本书，或从左边选一本。", "先建一本書，或從左邊選一本。"));
            return;
        }

        if (string.IsNullOrWhiteSpace(WbKeysBox.Text) && WbAlwaysCheck.IsChecked != true)
        {
            WbWarn(Loc.Instance.Pick("关键字和「无条件注入」至少填一个，否则这条永远用不上。", "關鍵字和「無條件注入」至少填一個，否則這條永遠用不上。"));
            WbKeysBox.Focus();
            return;
        }

        var content = WbContentBox.Text.Trim();
        if (content.Length == 0)
        {
            WbWarn(Loc.Instance.Pick("「内容」不能为空——关键字只是触发条件，真正喂给模型的是内容。", "「內容」不能為空——關鍵字只是觸發條件，真正餵給模型的是內容。"));
            WbContentBox.Focus();
            return;
        }

        var entry = (_wbEntry ?? new WorldEntry("", "", "", true, false, 0)) with
        {
            Keys = WbKeysBox.Text.Trim(),
            Content = content,
            Always = WbAlwaysCheck.IsChecked == true,
            Enabled = true,
            Position = Math.Clamp(WbPositionCombo.SelectedIndex, 0, 2)
        };

        var id = _db.SaveWorldEntry(_wbBook.Id, entry);
        WbLoadEntries(id);
        _wbEntry = _db.GetWorldEntries(_wbBook.Id).FirstOrDefault(x => x.Id == id);
        WbHint.Text = Loc.Instance.Pick("已保存。", "已儲存。");
    }

    private void WbDeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if (_wbEntry is null)
        {
            return;
        }

        _db.DeleteWorldEntry(_wbEntry.Id);
        _wbEntry = null;
        WbKeysBox.Text = "";
        WbContentBox.Text = "";
        WbHint.Text = Loc.Instance.Pick("条目已删除。", "條目已刪除。");
        WbLoadEntries();
    }

    /// <summary>出错时用对话框：只写在底部小字里，用户会以为「按了没反应」。</summary>
    private void WbWarn(string message)
    {
        WbHint.Text = message;
        MessageBox.Show(message, Loc.Instance.Pick("世界书", "世界書"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>清单显示用：关键字 + 内容开 𫔭头。</summary>
    private sealed class WorldEntryRow
    {
        public WorldEntryRow(WorldEntry entry) => Entry = entry;

        public WorldEntry Entry { get; }

        /// <summary>列表只显示关键字就够了，内容留到下面编辑区看。</summary>
        public string Display
        {
            get
            {
                var keys = string.IsNullOrWhiteSpace(Entry.Keys) ? Loc.Instance.Pick("（无条件）", "（無條件）") : Entry.Keys;
                return Entry.Always && !string.IsNullOrWhiteSpace(Entry.Keys)
                ? keys + Loc.Instance.Pick("  · 常驻", "  · 常駐")
                : keys;
            }
        }
    }

    /// <summary>配置页签：列出所有世界书，勾选即绑定到这张卡。</summary>
    private void BuildWorldBindings()
    {
        if (WorldBindingsPanel is null || _card is null)
        {
            return;
        }

        WorldBindingsPanel.Children.Clear();

        var books = _db.GetWorldBooks();
        var bound = _db.GetBoundWorldBooks(_card.Id);

        if (books.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = Loc.Instance.Pick("还没有世界书。", "還沒有世界書。"),
                FontSize = 12,
                Foreground = (Brush)FindResource("MutedBrush")
            };
            WorldBindingsPanel.Children.Add(empty);
        }

        foreach (var book in books)
        {
            var check = new CheckBox
            {
                Content = book.Name,
                Margin = new Thickness(0, 0, 0, 6),
                IsChecked = bound.Contains(book.Id),
                Tag = book.Id
            };

            check.Checked += (_, _) => SaveWorldBindings();
            check.Unchecked += (_, _) => SaveWorldBindings();
            WorldBindingsPanel.Children.Add(check);
        }

        var manage = new Button
        {
            Content = Loc.Instance.Pick("管理世界书", "管理世界書"),
            Style = (Style)FindResource("GhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0)
        };
        manage.Click += ManageWorldBooks_Click;
        WorldBindingsPanel.Children.Add(manage);
    }

    private void SaveWorldBindings()
    {
        if (_card is null)
        {
            return;
        }

        var ids = WorldBindingsPanel.Children
            .OfType<CheckBox>()
            .Where(c => c.IsChecked == true && c.Tag is string)
            .Select(c => (string)c.Tag)
            .ToList();

        _db.SetBoundWorldBooks(_card.Id, ids);
    }

    private void ManageWorldBooks_Click(object sender, RoutedEventArgs e)
    {
        ShowLayer(WorldLayer);
        WbLoadBooks();
    }
    private void FillCharacterPanel()
    {
        if (_card is null)
        {
            return;
        }

        PageName.Text = _card.Name;
        PageAvatarInitial.Text = _card.Name.Length > 0 ? _card.Name[..1] : "?";

        if (!string.IsNullOrWhiteSpace(_card.AvatarPath) && File.Exists(_card.AvatarPath))
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(_card.AvatarPath);
            bmp.EndInit();
            PageAvatarBorder.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
            PageAvatarInitial.Visibility = Visibility.Collapsed;
        }
        else
        {
            PageAvatarBorder.SetResourceReference(Border.BackgroundProperty, "AvatarBrush");
            PageAvatarInitial.Visibility = Visibility.Visible;
        }

        var (author, version, tags) = ReadCardMeta(_card.RawJson);
        var meta = string.Join(" · ", new[]
        {
            string.IsNullOrWhiteSpace(author) ? "" : Loc.Instance.Pick("作者 ", "作者 ") + author,
            string.IsNullOrWhiteSpace(version) ? "" : Loc.Instance.Pick("版本 ", "版本 ") + version
        }.Where(s => s.Length > 0));

        PageTags.Text = tags.Count > 0
            ? (meta.Length > 0 ? meta + "\n" : "") + "· " + string.Join("  ·  ", tags)
            : meta;

        PageOpeningText.Text = string.IsNullOrWhiteSpace(_card.FirstMessage)
            ? Loc.Instance.T("EmptyField")
            : _card.FirstMessage.Trim();

        PageChatList.ItemsSource = _db.GetChats(_card.Id);

        PageNameBox.Text = _card.Name;
        PageDescriptionBox.Text = _card.Description;
        PagePersonalityBox.Text = _card.Personality;
        PageScenarioBox.Text = _card.Scenario;
        PageFirstMessageBox.Text = _card.FirstMessage;
        PageExampleBox.Text = _card.ExampleDialogue;
        PageTagsBox.Text = string.Join(", ", tags);
        PageSaveHint.Text = "";

        BuildWorldBindings();

        PageConfigText.Text = Loc.Instance.Pick(
            "需要新增书或条目？按「管理世界书」。",
            "需要新增書或條目？按「管理世界書」。");
        UpdateRestoreAvatarButton();
    }
    /// <summary>把标签写回原始卡的 JSON；没有原始资料就建一份最小结构。</summary>
    private static string WriteTags(string rawJson, string name, List<string> tags)
    {
        JsonObject root;
        try
        {
            root = string.IsNullOrWhiteSpace(rawJson)
                ? new JsonObject { ["spec"] = "chara_card_v2", ["data"] = new JsonObject() }
                : JsonNode.Parse(rawJson) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            root = new JsonObject { ["spec"] = "chara_card_v2", ["data"] = new JsonObject() };
        }

        if (root["data"] is not JsonObject data)
        {
            data = new JsonObject();
            root["data"] = data;
        }

        data["name"] = name;
        data["tags"] = new JsonArray(tags.Select(t => (JsonNode)JsonValue.Create(t)!).ToArray());

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    private void CloseCharacterInfo_Click(object sender, RoutedEventArgs e) => ShowCharacterPanel(false);

    /// <summary>切换右侧人物设定面板；宽度沿用上次拖的，没拖过就用 340。</summary>
    private void ShowCharacterPanel(bool show)
    {
        if (show)
        {
            var width = double.TryParse(_db.GetSetting("info_width"), out var saved)
                ? Math.Clamp(saved, 260, 520)
                : 340;

            InfoColumn.MinWidth = 260;
            InfoColumn.Width = new GridLength(width);
            ClampInfoWidth();

            // 身份面板可能占着这个位置，先让回来，否则人物设定会「点不开」
            if (IdentityPanel is not null)
            {
                IdentityPanel.Visibility = Visibility.Collapsed;
            }

            CharacterPanel.Visibility = Visibility.Visible;
            return;
        }

        if (IdentityPanel is not null && IdentityPanel.Visibility == Visibility.Visible)
        {
            return; // 身份面板还在用这个位置
        }

        CharacterPanel.Visibility = Visibility.Collapsed;
        InfoColumn.Width = new GridLength(0);
        InfoColumn.MinWidth = 0;
    }

    private static (string Author, string Version, List<string> Tags) ReadCardMeta(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return ("", "", new List<string>());
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var data = doc.RootElement.TryGetProperty("data", out var d) ? d : doc.RootElement;

            string Read(string name) =>
                data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString() ?? ""
                    : "";

            var tags = new List<string>();
            if (data.TryGetProperty("tags", out var tagArray) && tagArray.ValueKind == JsonValueKind.Array)
            {
                tags.AddRange(tagArray.EnumerateArray()
                    .Where(t => t.ValueKind == JsonValueKind.String)
                    .Select(t => t.GetString() ?? "")
                    .Where(t => t.Length > 0));
            }

            return (Read("creator"), Read("character_version"), tags);
        }
        catch (JsonException)
        {
            return ("", "", new List<string>());
        }
    }

    // ── 对话 ─────────────────────────────────────────────

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendAsync();

    /// <summary>
    /// 输入框有没有字，决定发送键的颜色：没字是浅蓝，有字是亮蓝。
    /// 空输入时顺便禁用，点了也发不出去。
    /// </summary>
    private void InputBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateSendState();

    /// <summary>刷新发送键状态。空输入、或者正在生成，都算不可用。</summary>
    private void UpdateSendState()
    {
        if (SendButton is null || InputBox is null)
        {
            return;
        }

        SendButton.IsEnabled = !_busy && !string.IsNullOrWhiteSpace(InputBox.Text);
    }
    private async void InputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            await SendAsync();
        }
    }

    private async Task SendAsync()
    {
        if (_busy || _card is null)
        {
            return;
        }

        var text = InputBox.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        // 没金钥就不送出去挨一次错误，直接把要填的那一格打开
        if (string.IsNullOrWhiteSpace(KeyBox.Password))
        {
            ShowKeyPrompt(Loc.Instance.T("KeyMissing"), Loc.Instance.T("KeyMissingHint"));
            return;
        }

        _settings.ApiKey = KeyBox.Password;

        var userId = _db.AddMessage(_chatId, "user", text);
        _messages.Add(new ChatMessage { Id = userId, Role = MessageRole.User, Text = text });
        InputBox.Clear();
        ScrollToBottom();

        await GenerateReplyAsync();
    }

    /// <summary>这条对话还没有标题时，用第一句话当标题。</summary>
    private void EnsureChatTitle(string firstUserText)
    {
        if (_card is null)
        {
            return;
        }

        var current = _db.GetChats(_card.Id).FirstOrDefault(c => c.Id == _chatId);
        if (current is null || !string.IsNullOrWhiteSpace(current.Title))
        {
            return;
        }

        var title = firstUserText.Trim().Replace("\n", " ");
        if (title.Length > 14)
        {
            title = title[..14] + "…";
        }

        _db.RenameChat(_chatId, title);
        LoadSidebar();
    }

    /// <summary>用目前的消息历史请模型回一段；重新生成也走这里。</summary>
    private async Task GenerateReplyAsync()
    {
        if (_card is null || _busy)
        {
            return;
        }

        var history = _messages
            .Where(m => m.Role != MessageRole.System)
            .Select(m => (m.Role, m.Text))
            .ToList();

        // 有内容即将被挤出上下文时，先把它压进记忆再发
        await ComposeBeforeTruncationAsync();

        // 提示词组装搬进 ChatEngine 了：世界书命中、记忆挑选、预算切分都在那边，
        // 这里只负责把结果送去 UI。
        var turns = _engine.BuildTurns(_card, _settings, _chatId, history);

        var reply = new ChatMessage { Role = MessageRole.Assistant, Text = "" };
        _messages.Add(reply);

        SetBusy(true);
        _cts = new CancellationTokenSource();

        ChatEngine.ChatRun run;
        try
        {
            run = await _engine.RunAsync(
                _settings,
                turns,
                text =>
                {
                    reply.Text = text.TrimEnd();
                    ScrollToBottom();
                },
                _cts.Token);
        }
        finally
        {
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }

        // 停止：有内容就把它留下（后面补一句「已停止」），没内容就把空气泡收掉
        if (run.Cancelled)
        {
            if (reply.Text.Length == 0)
            {
                _messages.Remove(reply);
            }
            else
            {
                reply.Text += "\n\n" + Loc.Instance.T("Stopped");
            }

            return;
        }

        if (!run.Ok)
        {
            _messages.Remove(reply);
            AddSystemNotice(run.Error!);
            return;
        }

        var finalText = run.Text.Trim();
        reply.Text = finalText;
        reply.UsageText = FormatUsage(run.Usage);
        reply.Id = _engine.SaveAssistant(_chatId, finalText, run.Usage);

        UpdateUsageStrip(run.Usage, _engine.LastTokensPerSecond);

        ScrollToBottom();
        await MaybeAutoComposeMemory();
        AutoSpeakReply(reply.Text);
    }

    // ── 状态行：速度 / 缓存 / 上下文 / 模型 ─────────────────

    /// <summary>
    /// 更新输入框上方那行小字。
    /// 速度靠计时算，缓存与上下文直接取 usage；模型名一直显示。
    /// </summary>
    private void UpdateUsageStrip(Usage? usage, double tokensPerSecond)
    {
        if (UsageStrip is null)
        {
            return;
        }

        var parts = new List<string>();

        if (tokensPerSecond > 0)
        {
            parts.Add(string.Format(Loc.Instance.T("UsageSpeed"), tokensPerSecond));
        }

        if (usage is not null && usage.PromptTokens > 0)
        {
            // 缓存命中率：命中 ÷ (命中 + 未命中)。有些服务不给这两个数，就不显示
            var total = usage.CacheHit + usage.CacheMiss;
            if (total > 0)
            {
                parts.Add(string.Format(Loc.Instance.T("UsageCache"), usage.CacheHit * 100.0 / total));
            }

            // 上下文占用：这次的 prompt 占设定的上下文多少
            var cap = _settings.ContextLength;
            if (cap > 0)
            {
                parts.Add(string.Format(Loc.Instance.T("UsageContext"), usage.PromptTokens * 100.0 / cap));
            }
        }

        var model = string.IsNullOrWhiteSpace(_settings.ModelId) ? "—" : _settings.ModelId;
        parts.Add(model);

        UsageStrip.Text = parts.Count > 0 ? string.Join("  ·  ", parts) : Loc.Instance.T("UsageNoData");
    }
    /// <summary>把存起来的用量 JSON 解回来；解不出来当没有。</summary>
    private static Usage? ParseUsage(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var usage = System.Text.Json.JsonSerializer.Deserialize<Usage>(json);
            return usage is { TotalTokens: > 0 } ? usage : null;
        }
        catch
        {
            return null;
        }
    }
    /// <summary>把用量格式化成一行小字；没有资料就回空字串。</summary>
    private static string FormatUsage(Usage? usage)
    {
        if (usage is null || usage.TotalTokens <= 0)
        {
            return "";
        }

        var text = $"{usage.TotalTokens:N0} tok";
        if (usage.CacheHit > 0)
        {
            text += " · " + Loc.Instance.T("CacheHit") + $" {usage.CacheHit:N0}";
        }

        return text;
    }

    private static string FormatUsage(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return "";
        }

        try
        {
            return FormatUsage(JsonSerializer.Deserialize<Usage>(stored));
        }
        catch (JsonException)
        {
            return "";
        }
    }

    private void CharTab_Checked(object sender, RoutedEventArgs e)
    {
        if (PageChatsPanel is null || PageSettingsPanel is null || PageConfigPanel is null)
        {
            return;
        }

        var isSettings = ReferenceEquals(sender, CharTabSettings);
        var isConfig = ReferenceEquals(sender, CharTabConfig);
        var isMemory = ReferenceEquals(sender, CharTabMemory);

        PageChatsPanel.Visibility = !isSettings && !isConfig && !isMemory ? Visibility.Visible : Visibility.Collapsed;
        PageSettingsPanel.Visibility = isSettings ? Visibility.Visible : Visibility.Collapsed;
        PageConfigPanel.Visibility = isConfig ? Visibility.Visible : Visibility.Collapsed;

        if (PageMemoryPanel is not null)
        {
            PageMemoryPanel.Visibility = isMemory ? Visibility.Visible : Visibility.Collapsed;
        }

        FadeIn(isMemory ? PageMemoryPanel : isConfig ? PageConfigPanel
            : isSettings ? PageSettingsPanel : PageChatsPanel);

        if (isMemory)
        {
            LoadMemories();
        }
    }

    // ── 头像备份与还原 ─────────────────────────────────

    /// <summary>原图备份放在同一个文件夹，档名后面加 .orig。</summary>
    private static string OriginalAvatarBackupPath(string avatarPath) => avatarPath + ".orig.png";

    /// <summary>第一次换头像前，先把卡片原本的图留一份。</summary>
    private void BackupOriginalAvatar(string target)
    {
        var backup = OriginalAvatarBackupPath(target);
        if (File.Exists(target) && !File.Exists(backup))
        {
            File.Copy(target, backup, true);
        }
    }

    private void UpdateRestoreAvatarButton()
    {
        if (RestoreAvatarButton is null || _card is null)
        {
            return;
        }

        var backup = OriginalAvatarBackupPath(Path.Combine(_db.DataDirectory, "avatars", _card.Id + ".png"));
        RestoreAvatarButton.Visibility = File.Exists(backup) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>把第一次换头像前的图还原回来。</summary>
    private void RestoreAvatar_Click(object sender, RoutedEventArgs e)
    {
        if (_card is null)
        {
            return;
        }

        var target = Path.Combine(_db.DataDirectory, "avatars", _card.Id + ".png");
        var backup = OriginalAvatarBackupPath(target);

        if (!File.Exists(backup))
        {
            return;
        }

        try
        {
            File.Copy(backup, target, true);

            _db.UpdateCharacterAvatar(_card.Id, target, (int)new FileInfo(target).Length);
            _card = _card with { AvatarPath = target };

            FillCharacterPanel();
            LoadSidebar();
            ApplyHeaderAvatar();
        }
        catch (Exception ex)
        {
            PageSaveHint.Text = ex.Message;
        }
    }
    /// <summary>点人物设定面板的头像换一张；复制到 avatars 底下，资料库只记路径。</summary>
    private void CharacterAvatar_Click(object sender, MouseButtonEventArgs e)
    {
        if (_card is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Instance.T("ChangeAvatar"),
            Filter = Loc.Instance.Pick(
                "图片 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg|所有文件 (*.*)|*.*",
                "圖片 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg|所有檔案 (*.*)|*.*")
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var crop = new CropDialog(dialog.FileName) { Owner = this };
        if (crop.ShowDialog() != true || crop.Result is null)
        {
            return;
        }

        try
        {
            var dir = Path.Combine(_db.DataDirectory, "avatars");
            Directory.CreateDirectory(dir);

            var target = Path.Combine(dir, _card.Id + ".png");
            BackupOriginalAvatar(target);

            File.WriteAllBytes(target, crop.Result);

            _db.UpdateCharacterAvatar(_card.Id, target, crop.Result.Length);
            _card = _card with { AvatarPath = target };

            FillCharacterPanel();
            LoadSidebar();
            ApplyHeaderAvatar();
            UpdateRestoreAvatarButton();
        }
        catch (Exception ex)
        {
            PageSaveHint.Text = ex.Message;
        }
    }

    /// <summary>把目前角色的头像套到标题列；没有就用名字第一个字。</summary>
    private void ApplyHeaderAvatar()
    {
        if (_card is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(_card.AvatarPath) && File.Exists(_card.AvatarPath))
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(_card.AvatarPath);
            bmp.EndInit();

            HeaderAvatarBorder.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
            AvatarInitial.Visibility = Visibility.Collapsed;
            return;
        }

        HeaderAvatarBorder.SetResourceReference(Border.BackgroundProperty, "AvatarBrush");
        AvatarInitial.Visibility = Visibility.Visible;
    }
    private void PageContinue_Click(object sender, RoutedEventArgs e)
    {
        if (_card is null || _chatId.Length == 0)
        {
            return;
        }

        ShowCharacterPanel(false);
        LoadChat(_chatId);
        LoadSidebar();
    }

    /// <summary>用这张卡的开场白开一条新对话：建立 → 塞开场白 → 切过去。</summary>
    private void PageStartWithOpening_Click(object sender, RoutedEventArgs e)
    {
        if (_card is null)
        {
            return;
        }

        var chatId = _db.CreateChat(_card.Id);
        if (!string.IsNullOrWhiteSpace(_card.FirstMessage))
        {
            _db.AddMessage(chatId, "assistant", _card.FirstMessage);
        }

        _expanded.Add(_card.Id);
        SaveExpanded();

        ShowCharacterPanel(false);
        LoadChat(chatId);
        LoadSidebar();
    }

    private void PageChatList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_card is null || PageChatList.SelectedItem is not ChatSummary chat)
        {
            return;
        }

        ShowCharacterPanel(false);
        LoadChat(chat.Id);
        LoadSidebar();
    }

    private void PageSave_Click(object sender, RoutedEventArgs e)
    {
        if (_card is null)
        {
            return;
        }

        var name = PageNameBox.Text.Trim();
        if (name.Length == 0)
        {
            PageSaveHint.Text = Loc.Instance.T("NameEmpty");
            return;
        }

        var tags = PageTagsBox.Text
            .Split(new[] { ',', '，', '、' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .ToList();

        var updated = _card with
        {
            Name = name,
            Description = PageDescriptionBox.Text.Trim(),
            Personality = PagePersonalityBox.Text.Trim(),
            Scenario = PageScenarioBox.Text.Trim(),
            FirstMessage = PageFirstMessageBox.Text.Trim(),
            ExampleDialogue = PageExampleBox.Text.Trim(),
            RawJson = WriteTags(_card.RawJson, name, tags)
        };

        _db.UpdateCharacter(updated);
        _card = updated;

        _character.Name = updated.Name;
        AvatarInitial.Text = updated.Name.Length > 0 ? updated.Name[..1] : "?";
        LoadSidebar();

        PageName.Text = updated.Name;
        PageAvatarInitial.Text = updated.Name.Length > 0 ? updated.Name[..1] : "?";
        PageTags.Text = tags.Count > 0 ? "· " + string.Join("  ·  ", tags) : "";
        PageOpeningText.Text = string.IsNullOrWhiteSpace(updated.FirstMessage)
            ? Loc.Instance.T("EmptyField")
            : updated.FirstMessage.Trim();
        PageSaveHint.Text = Loc.Instance.T("Saved");
    }

    // ── 供应商预设（最多 7 个）────────────────────────────

    private const int MaxPresets = 7;
    private List<ProviderPreset> _presets = new();

    private void LoadProviderPresets()
    {
        var json = _db.GetSecret("provider_presets");
        try
        {
            _presets = string.IsNullOrWhiteSpace(json)
                ? new List<ProviderPreset>()
                : JsonSerializer.Deserialize<List<ProviderPreset>>(json) ?? new List<ProviderPreset>();
        }
        catch (JsonException)
        {
            _presets = new List<ProviderPreset>();
        }

        RenderProviderPresets();
    }

    private void SaveProviderPresets()
    {
        _db.SetSecret("provider_presets", JsonSerializer.Serialize(_presets));
    }

    private void RenderProviderPresets()
    {
        if (ProviderPresetChips is null)
        {
            return;
        }

        ProviderPresetChips.Children.Clear();

        foreach (var preset in _presets)
        {
            var chip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 6) };

            var apply = new Button
            {
                Content = preset.Name,
                Style = (Style)FindResource("GhostButton"),
                Tag = preset
            };
            apply.Click += (_, _) => ApplyProviderPreset(preset);

            var remove = new Button
            {
                Content = "✕",
                Style = (Style)FindResource("GhostButton"),
                Padding = new Thickness(6, 2, 6, 2),
                FontSize = 11,
                Margin = new Thickness(2, 0, 0, 0),
                Tag = preset
            };
            remove.Click += (_, _) => DeleteProviderPreset(preset);

            chip.Children.Add(apply);
            chip.Children.Add(remove);
            ProviderPresetChips.Children.Add(chip);
        }

        if (SavePresetButton is not null)
        {
            SavePresetButton.IsEnabled = _presets.Count < MaxPresets;
        }
    }

    /// <summary>把目前这组设定存成预设；名字重复就覆盖。</summary>
    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        if (_presets.Count >= MaxPresets)
        {
            MessageBox.Show(
                Loc.Instance.T("PresetFull"),
                Loc.Instance.T("PresetsTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var dialog = new InputDialog(
            Loc.Instance.T("SavePreset"),
            Loc.Instance.T("PresetName"),
            Loc.Instance.Pick("我的预设", "我的預設"))
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var name = dialog.Value;
        if (name.Length == 0)
        {
            return;
        }

        var current = new ProviderPreset(
            _presets.FirstOrDefault(p => p.Name == name)?.Id ?? Guid.NewGuid().ToString("N"),
            name,
            _settings.Model,
            EndpointBox.Text.Trim(),
            ModelIdBox.Text.Trim(),
            KeyBox.Password);

        _presets.RemoveAll(p => p.Name == name);
        _presets.Add(current);
        SaveProviderPresets();
        RenderProviderPresets();
    }

    private void ApplyProviderPreset(ProviderPreset preset)
    {
        _settings.Model = preset.Provider;
        _settings.Endpoint = preset.Endpoint;
        _settings.ModelId = preset.ModelId;
        _settings.ApiKey = preset.ApiKey;

        _suppressProviderChecked = true;
        ProviderDeepSeek.IsChecked = preset.Provider == "deepseek";
        ProviderOpenAi.IsChecked = preset.Provider == "openai";
        ProviderOpenRouter.IsChecked = preset.Provider == "openrouter";
        ProviderCustom.IsChecked = preset.Provider is not ("deepseek" or "openai" or "openrouter");
        _suppressProviderChecked = false;

        EndpointBox.Text = preset.Endpoint;
        ModelIdBox.Text = preset.ModelId;
        KeyBox.Password = preset.ApiKey;

        ShowModelChips(Array.Empty<string>());
        ResetConnState();

        _db.SetSetting("provider", preset.Provider);
        _db.SetSetting("endpoint", preset.Endpoint);
        _db.SetSetting("model_id", preset.ModelId);
        _db.SetSecret("api_key", preset.ApiKey);
    }

    private void DeleteProviderPreset(ProviderPreset preset)
    {
        _presets.RemoveAll(p => p.Id == preset.Id);
        SaveProviderPresets();
        RenderProviderPresets();
    }
    // ── 身份（用户的人设）──────────────────────────────

    private Persona? _persona;

    /// <summary>读取身份清单；第一次启动时用旧的「你的名字」建一个预设身份。</summary>
    private void LoadPersonas()
    {
        if (_db.CountPersonas() == 0)
        {
            var name = _db.GetSetting("persona");
            if (string.IsNullOrWhiteSpace(name))
            {
                name = "我";
            }

            _db.SavePersona(new Persona("", name, "", "", true));
        }

        var personas = _db.GetPersonas();
        PersonaList.ItemsSource = null;
        PersonaList.ItemsSource = personas;

        var current = personas.FirstOrDefault(p => p.IsDefault) ?? personas.FirstOrDefault();
        if (current is not null)
        {
            _settings.PersonaName = current.Name;
            _settings.PersonaDescription = current.Description;
        }
    }

    private void PersonaList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PersonaList.SelectedItem is not Persona persona)
        {
            return;
        }

        _persona = persona;
        FillIdentityPanel();
        ShowIdentityPanel(true);
        CharacterList.SelectedItem = null;
    }

    private void FillIdentityPanel()
    {
        if (_persona is null)
        {
            return;
        }

        IdentityNameBox.Text = _persona.Name;
        IdentityDescBox.Text = _persona.Description;
        IdentityDefaultCheck.IsChecked = _persona.IsDefault;
        IdentityWorldHint.Text = Loc.Instance.T("IdentityWorldHint");
        IdentitySaveHint.Text = "";
        LoadIdentityAvatar();
    }


    private void LoadIdentityAvatar()
    {
        if (_persona is null)
        {
            return;
        }

        IdentityAvatarInitial.Text = _persona.Name.Length > 0 ? _persona.Name[..1] : "我";

        if (!string.IsNullOrWhiteSpace(_persona.AvatarPath) && File.Exists(_persona.AvatarPath))
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(_persona.AvatarPath);
            bmp.EndInit();

            IdentityAvatarBorder.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
            IdentityAvatarInitial.Visibility = Visibility.Collapsed;
            return;
        }

        IdentityAvatarBorder.SetResourceReference(Border.BackgroundProperty, "AvatarBrush");
        IdentityAvatarInitial.Visibility = Visibility.Visible;
    }

    /// <summary>点头像换一张：复制到文件夹的 avatars 底下，资料库只记路径。</summary>
    private void IdentityAvatar_Click(object sender, MouseButtonEventArgs e)
    {
        if (_persona is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Instance.T("ChangeAvatar"),
            Filter = Loc.Instance.Pick(
                "图片 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg|所有文件 (*.*)|*.*",
                "圖片 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg|所有檔案 (*.*)|*.*")
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }


        var crop = new CropDialog(dialog.FileName) { Owner = this };
        if (crop.ShowDialog() != true || crop.Result is null)
        {
            return;
        }

        try
        {
            var dir = Path.Combine(_db.DataDirectory, "avatars");
            Directory.CreateDirectory(dir);

            var target = Path.Combine(dir, "persona-" + _persona.Id + ".png");

            if (File.Exists(target) && !File.Exists(target + ".orig.png"))
            {
                File.Copy(target, target + ".orig.png", true);
            }

            File.WriteAllBytes(target, crop.Result);
            var updated = _persona with { AvatarPath = target };
            _db.SavePersona(updated);
            _persona = updated;

            LoadIdentityAvatar();
            LoadPersonas();
        LoadProviderPresets();
            IdentitySaveHint.Text = Loc.Instance.T("Saved");
        }
        catch (Exception ex)
        {
            IdentitySaveHint.Text = ex.Message;
        }
    }
    private void ShowIdentityPanel(bool show)
    {
        if (show)
        {
            ShowCharacterPanel(true);
            CharacterPanel.Visibility = Visibility.Collapsed;
            IdentityPanel.Visibility = Visibility.Visible;
            return;
        }

        IdentityPanel.Visibility = Visibility.Collapsed;

        if (CharacterPanel.Visibility != Visibility.Visible)
        {
            ShowCharacterPanel(false);
        }
    }

    private void CloseIdentity_Click(object sender, RoutedEventArgs e)
    {
        PersonaList.SelectedItem = null;
        _persona = null;
        ShowIdentityPanel(false);
    }

    private void AddPersona_Click(object sender, RoutedEventArgs e)
    {
        var id = _db.SavePersona(new Persona("", Loc.Instance.Pick("新的身份", "新的身份"), "", "", false));
        LoadPersonas();
        LoadProviderPresets();

        var created = _db.GetPersonas().FirstOrDefault(p => p.Id == id);
        if (created is not null)
        {
            PersonaList.SelectedItem = created;
        }
    }

    private void SaveIdentity_Click(object sender, RoutedEventArgs e)
    {
        if (_persona is null)
        {
            return;
        }

        var name = IdentityNameBox.Text.Trim();
        if (name.Length == 0)
        {
            IdentitySaveHint.Text = Loc.Instance.T("NameEmpty");
            return;
        }

        var updated = _persona with
        {
            Name = name,
            Description = IdentityDescBox.Text.Trim(),
            IsDefault = IdentityDefaultCheck.IsChecked == true
        };

        _db.SavePersona(updated);
        _persona = updated;
        _db.SetSetting("persona", name);
        LoadPersonas();
        LoadProviderPresets();

        IdentitySaveHint.Text = Loc.Instance.T("Saved");
    }

    private void DeleteIdentity_Click(object sender, RoutedEventArgs e)
    {
        if (_persona is null)
        {
            return;
        }

        if (_db.CountPersonas() <= 1)
        {
            MessageBox.Show(
                Loc.Instance.Pick("至少要留一个身份。", "至少要留一個身份。"),
                Loc.Instance.T("DeleteIdentity"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            string.Format(Loc.Instance.T("DeleteIdentityConfirm"), _persona.Name),
            Loc.Instance.T("DeleteIdentity"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        if (confirm != MessageBoxResult.OK)
        {
            return;
        }

        _db.DeletePersona(_persona.Id);
        _persona = null;
        PersonaList.SelectedItem = null;
        LoadPersonas();
        LoadProviderPresets();
        ShowIdentityPanel(false);
    }
    // ── 左栏收合 ─────────────────────────────────────────

    private void TogglePersonaSection_Click(object sender, RoutedEventArgs e)
    {
        var collapsed = PersonaList.Visibility == Visibility.Visible;
        ApplyPersonaCollapsed(collapsed);
        _db.SetSetting("personas_collapsed", collapsed ? "1" : "0");
    }

    private void ToggleCharacterSection_Click(object sender, RoutedEventArgs e)
    {
        var collapsed = CharacterList.Visibility == Visibility.Visible;
        ApplyCharactersCollapsed(collapsed);
        _db.SetSetting("characters_collapsed", collapsed ? "1" : "0");
    }

    private void ApplyPersonaCollapsed(bool collapsed)
    {
        PersonaList.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        AddPersonaButton.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        PersonaCaretText.Text = collapsed ? "▸" : "▾";
    }

    private void ApplyCharactersCollapsed(bool collapsed)
    {
        CharacterList.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        CharacterCaretText.Text = collapsed ? "▸" : "▾";
        RowCharacters.Height = collapsed ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
    }
    private void AddSystemNotice(string text)
    {
        _messages.Add(new ChatMessage { Role = MessageRole.System, Text = text });
        ScrollToBottom();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateSendState();
        InputBox.IsEnabled = !busy;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        UpdateTailAffordance();
        if (!busy)
        {
            InputBox.Focus();
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void ScrollToBottom()
    {
        // 虚拟化之后不能再对 ScrollViewer 直接 ScrollToEnd（条目还没生成，高度是估的），
        // 让它滚到最后一条本身，容器会被按需创建
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_messages.Count > 0)
            {
                MessageList.ScrollIntoView(_messages[^1]);
            }
        });
    }

    // ── 视窗控制 ─────────────────────────────────────────

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && !(e.OriginalSource is DependencyObject src && FindAncestor<Button>(src) is not null))
        {
            SetFullscreen(!_fullscreen);
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // 放开太快时 DragMove 会抛，忽略
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    /// <summary>窗口所在显示器在「整个屏幕」范围（含任务栏），换算成 WPF 单位。</summary>
    private Rect GetMonitorBounds(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
        var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };

        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        }

        var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice
                ?? System.Windows.Media.Matrix.Identity;

        var left = info.rcMonitor.Left * m.M11;
        var top = info.rcMonitor.Top * m.M22;
        var width = (info.rcMonitor.Right - info.rcMonitor.Left) * m.M11;
        var height = (info.rcMonitor.Bottom - info.rcMonitor.Top) * m.M22;

        return new Rect(left, top, width, height);
    }
    // ── 全屏 ────────────────────────────────────────────────────────────
    // 和「最大化」不一样：最大化只铺工作区（任务栏露出来），
    // 全屏要盖住整个屏幕——壁纸软件靠这个判断该不该暂停。

    /// <summary>把窗口拉成整块屏幕（含任务栏），并藏掉自绘标题列。</summary>
    private void SetFullscreen(bool on)
    {
        if (on == _fullscreen)
        {
            return;
        }

        if (on)
        {
            _fullscreenRestore = new Rect(Left, Top, Width, Height);

            var area = GetMonitorBounds(new WindowInteropHelper(this).Handle);

            Left = area.Left;
            Top = area.Top;
            Width = area.Width;
            Height = area.Height;

            TitleBarBorder.Visibility = Visibility.Collapsed;
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0),
                UseAeroCaptionButtons = false
            });

            _fullscreen = true;
            return;
        }

        TitleBarBorder.Visibility = Visibility.Visible;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });

        Left = _fullscreenRestore.Left;
        Top = _fullscreenRestore.Top;
        Width = _fullscreenRestore.Width;
        Height = _fullscreenRestore.Height;

        _fullscreen = false;
    }

    private void TitleBar_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // 双击标题列：全屏 / 退出全屏
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        // 点在按钮上不要触发
        if (e.OriginalSource is DependencyObject src && FindAncestor<Button>(src) is not null)
        {
            return;
        }

        SetFullscreen(!_fullscreen);
        e.Handled = true;
    }

    private static T? FindAncestor<T>(DependencyObject node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T hit)
            {
                return hit;
            }

            node = VisualTreeHelper.GetParent(node);
        }

        return null;
    }
    private void ToggleMaximize()
    {
        // 自绘标题列 + WindowStyle=None 时，系统的「最大化」会盖住工作列，
        // 所以自己把视窗贴齐工作区，而不是用 WindowState.Maximized。
        if (_maximized)
        {
            if (_restoreBounds is { } bounds)
            {
                Left = bounds.Left;
                Top = bounds.Top;
                Width = bounds.Width;
                Height = bounds.Height;
            }

            _maximized = false;
            return;
        }

        _restoreBounds = new Rect(Left, Top, Width, Height);

        var work = SystemParameters.WorkArea;
        Left = work.Left;
        Top = work.Top;
        Width = work.Width;
        Height = work.Height;
        _maximized = true;
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        _onboardingClosePending = false;
        ShowLayer(DrawerLayer);
    }

    /// <summary>左侧分类切换：同一时间只显示一个面板。</summary>
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (ConnPanel is null || GenPanel is null || UiPanel is null || SettingsTitle is null)
        {
            return; // XAML 载入途中
        }

        var isGen = ReferenceEquals(sender, NavGen);
        var isTts = ReferenceEquals(sender, NavTts);
        var isUi = ReferenceEquals(sender, NavUi);
        var isData = ReferenceEquals(sender, NavData);

        ConnPanel.Visibility = !isGen && !isTts && !isUi && !isData ? Visibility.Visible : Visibility.Collapsed;
        GenPanel.Visibility = isGen ? Visibility.Visible : Visibility.Collapsed;
        TtsPanel.Visibility = isTts ? Visibility.Visible : Visibility.Collapsed;
        UiPanel.Visibility = isUi ? Visibility.Visible : Visibility.Collapsed;
        DataPanel.Visibility = isData ? Visibility.Visible : Visibility.Collapsed;

        SettingsTitle.Text = Loc.Instance.T(
            isGen ? "GenParams"
            : isTts ? "TtsSection"
            : isUi ? "Interface"
            : isData ? "Data"
            : "ConnectModel");

        // 切换分类时内容淡入，不然像画面直接闪了一下
        FadeIn(isGen ? GenPanel : isTts ? TtsPanel : isUi ? UiPanel : isData ? DataPanel : ConnPanel);
    }

    /// <summary>语言切换：立刻套用到所有绑定，并记进资料库。</summary>
    /// <summary>主题切换：存设置 + 即时换字典。</summary>
    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (_db is null || ThemeLight is null)
        {
            return;
        }

        var theme = ThemeLight.IsChecked == true ? ThemeService.Light : ThemeService.Dark;

        _db.SetSetting("theme", theme);
        ThemeService.Apply(theme);
    }

    /// <summary>把设置里的主题反映到那两个胶囊上（不触发保存）。</summary>
    private void SyncThemePills()
    {
        if (ThemeDark is null || ThemeLight is null)
        {
            return;
        }

        var light = ThemeService.Normalize(_db.GetSetting("theme")) == ThemeService.Light;

        // 先摘掉事件，免得设置状态时又回写一遍
        ThemeDark.Checked -= Theme_Checked;
        ThemeLight.Checked -= Theme_Checked;

        ThemeDark.IsChecked = !light;
        ThemeLight.IsChecked = light;

        ThemeDark.Checked += Theme_Checked;
        ThemeLight.Checked += Theme_Checked;
    }
    private void Lang_Checked(object sender, RoutedEventArgs e)
    {
        if (LangHans is null || LangHant is null || LangEn is null || LangAuto is null || _loadingLanguage)
        {
            return;
        }

        string code;
        string saved;

        if (ReferenceEquals(sender, LangAuto))
        {
            // 「跟随系统」不存具体语言，只存 auto，
            // 这样换了系统语言下次启动会重新判定
            code = Loc.DetectFromSystem();
            saved = "auto";
        }
        else
        {
            code = ReferenceEquals(sender, LangHant) ? Loc.Traditional
                 : ReferenceEquals(sender, LangEn) ? Loc.English
                 : Loc.Simplified;
            saved = code;
        }

        Loc.Instance.Language = code;
        _db.SetSetting("language", saved);

        // 介面文字是绑定，会自己更新；剩下用程式码塞进去的要重刷一遍，
        // 不然切完语言会看到一半繁体一半简体。
        SettingsTitle.Text = Loc.Instance.T(SettingsTitleKey());

        try
        {
            LoadSidebar();

            if (_card is not null)
            {
                FillCharacterPanel();
            }

            UpdateTailAffordance();
            ApplyContextLength();
            UpdatePreviewLabel();
        }
        catch
        {
            // 换语言不该因为重刷失败就把设置面板弄崩
        }
    }

    private bool _loadingLanguage;

    private string SettingsTitleKey()
    {
        if (NavGen.IsChecked == true)
        {
            return "GenParams";
        }

        if (NavUi.IsChecked == true)
        {
            return "Interface";
        }

        return NavData.IsChecked == true ? "Data" : "ConnectModel";
    }

    private void CloseSettings_Click(object sender, RoutedEventArgs e) => CloseDrawer();

    private void CloseDrawer()
    {
        _onboardingClosePending = false;
        DrawerLayer.Visibility = Visibility.Collapsed;
        InputBox.Focus();
    }

    /// <summary>三种常用组合：稳定 / 平衡 / 创意。</summary>
    private void Preset_Checked(object sender, RoutedEventArgs e)
    {
        if (_settings is null || _loadingPreset || TopPSlider is null)
        {
            return;
        }

        double temp, topP, freq, pres;

        if (ReferenceEquals(sender, PresetStable))
        {
            temp = 0.6; topP = 0.9; freq = 0.3; pres = 0.2;
        }
        else if (ReferenceEquals(sender, PresetCreative))
        {
            temp = 1.3; topP = 1.0; freq = 0; pres = 0;
        }
        else
        {
            temp = 1.0; topP = 1.0; freq = 0; pres = 0;
        }

        TempSlider.Value = temp;
        TopPSlider.Value = topP;
        FreqSlider.Value = freq;
        PresSlider.Value = pres;
    }
    private void Provider_Checked(object sender, RoutedEventArgs e)
    {
        if (_settings is null || _suppressProviderChecked || EndpointBox is null)
        {
            return;
        }

        if (ReferenceEquals(sender, ProviderDeepSeek))
        {
            _settings.Model = "deepseek";
            EndpointBox.Text = "https://api.deepseek.com";
            ModelIdBox.Text = "deepseek-flash";
        }
        else if (ReferenceEquals(sender, ProviderOpenAi))
        {
            _settings.Model = "openai";
            EndpointBox.Text = "https://api.openai.com/v1";
            ModelIdBox.Text = "gpt-4o-mini";
        }
        else if (ReferenceEquals(sender, ProviderOpenRouter))
        {
            _settings.Model = "openrouter";
            EndpointBox.Text = "https://openrouter.ai/api/v1";
            ModelIdBox.Text = "openai/gpt-4o-mini";
        }
        else
        {
            _settings.Model = "custom";
        }

        _settings.Endpoint = EndpointBox.Text.Trim();
        _settings.ModelId = ModelIdBox.Text.Trim();
        ShowModelChips(Array.Empty<string>());
        ResetConnState();
    }

    /// <summary>跟端点要模型清单，列成胶囊，点一个就填进「模型 ID」。</summary>
    private async void FetchModels_Click(object sender, RoutedEventArgs e)
    {
        if (_fetchingModels)
        {
            return;
        }

        _fetchingModels = true;
        FetchModelsButton.IsEnabled = false;
        SetConnState(ConnState.Testing, Loc.Instance.T("FetchingModels"), EndpointBox.Text.Trim());

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var models = await _llm.ListModelsAsync(EndpointBox.Text.Trim(), KeyBox.Password, cts.Token);

            if (models.Count == 0)
            {
                ShowModelChips(Array.Empty<string>());
                SetConnState(ConnState.Failed, Loc.Instance.T("NoModels"), "");
                return;
            }

            // 存下來，下次開程式直接有清單，不用重新抓
            _db.SetSetting("model_list", string.Join("\n", models));

            ShowModelChips(models);
            SetConnState(ConnState.Ok, string.Format(Loc.Instance.T("ModelsFetched"), models.Count), "");
        }
        catch (Exception ex)
        {
            ShowModelChips(Array.Empty<string>());
            SetConnState(ConnState.Failed, Loc.Instance.T("FetchFailed"), ex.Message);
        }
        finally
        {
            _fetchingModels = false;
            FetchModelsButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// 把上次抓到的模型清單填回來。快取空著就什麼都不做，
    /// 使用者按「取得模型清单」才會真的去問一次。
    /// </summary>
    private void LoadCachedModels()
    {
        if (ModelChips is null)
        {
            return;
        }

        var cached = _db.GetSetting("model_list");
        if (string.IsNullOrWhiteSpace(cached))
        {
            return;
        }

        var models = cached
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .ToList();

        if (models.Count > 0)
        {
            ShowModelChips(models);
        }
    }
    private void ShowModelChips(IReadOnlyList<string> models)
    {
        ModelChips.Children.Clear();

        foreach (var model in models)
        {
            var chip = new RadioButton
            {
                Content = model,
                GroupName = "modelChip",
                Style = (Style)FindResource("Pill"),
                Margin = new Thickness(0, 0, 6, 6),
                Tag = model
            };

            chip.Checked += (_, _) =>
            {
                ModelIdBox.Text = model;
                _settings.ModelId = model;
                _db.SetSetting("model_id", model);
                ResetConnState();
            };

            var current = ModelIdBox?.Text?.Trim() ?? "";
            if (model.Equals(current, StringComparison.OrdinalIgnoreCase))
            {
                chip.IsChecked = true;
            }

            ModelChips.Children.Add(chip);
        }

        ModelChipsScroll.Visibility = models.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }


    // ── 启动 ─────────────────────────────────────────────

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // 全屏：F11 进出，Esc 退出（全屏时标题列藏起来了，双击没法用，只能靠键）
        if (e.Key == Key.F11)
        {
            SetFullscreen(!_fullscreen);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _fullscreen)
        {
            SetFullscreen(false);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (_busy)
            {
                _cts?.Cancel();
                e.Handled = true;
                return;
            }

            if (MoveChatLayer.Visibility == Visibility.Visible)
            {
                MoveChatLayer.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }

            if (WorldLayer.Visibility == Visibility.Visible)
            {
                CloseWorldBook_Click(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            CloseDrawer();
        }
        else if (e.Key == Key.OemComma && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            DrawerLayer.Visibility = DrawerLayer.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
            e.Handled = true;
        }
        else if (e.Key == Key.I && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            e.Handled = true;
            ImportCard_Click(this, new RoutedEventArgs());
        }

        base.OnPreviewKeyDown(e);
    }

    // ── 记忆 ────────────────────────────────────────────────────────────

    /// <summary>清单显示用的包装：把作用域、置顶状态折成一行小字。</summary>
    public sealed class MemoryRow
    {
        public MemoryRow(MemoryItem item)
        {
            Item = item;
        }

        public MemoryItem Item { get; }

        public string Content => Item.Content;

        public string Meta
        {
            get
            {
                var parts = new List<string>
                {
                    Item.ChatId is null
                        ? Loc.Instance.Pick("角色级", "角色級")
                        : Loc.Instance.Pick("仅这条对话", "僅這條對話")
                };

                if (Item.Pinned)
                {
                    parts.Add(Loc.Instance.Pick("置顶", "置頂"));
                }

                if (!Item.Enabled)
                {
                    parts.Add(Loc.Instance.Pick("已停用", "已停用"));
                }

                if (!string.IsNullOrWhiteSpace(Item.Source))
                {
                    parts.Add(Item.Source);
                }

                return string.Join(" · ", parts);
            }
        }
    }

    private void LoadMemories()
    {
        if (MemoryList is null || _card is null)
        {
            return;
        }

        // 记住当前选中的那条，刷新之后还选回它——否则改完作用域光标会跳到别处
        var keepId = (MemoryList.SelectedItem as MemoryRow)?.Item.Id;

        var items = _db.GetMemories(_card.Id);

        // 只按「置顶 + 新增时间」排序。不要再按作用域排，
        // 否则一改作用域这条就跑到另一个位置，看起来像界面抽了一下。
        var rows = items
            .OrderByDescending(m => m.Pinned)
            .ThenByDescending(m => m.CreatedAt)
            .Select(m => new MemoryRow(m))
            .ToList();

        MemoryList.ItemsSource = rows;

        if (keepId is not null)
        {
            var again = rows.FirstOrDefault(r => r.Item.Id == keepId);
            if (again is not null)
            {
                MemoryList.SelectedItem = again;
            }
        }

        if (items.Count == 0)
        {
            MemoryHintText.Text = Loc.Instance.T("MemoryEmpty");
        }
        else
        {
            // 「共几条」和「每轮实际带几条」分开讲，否则用户会以为全都带上了
            var recentTexts = string.IsNullOrEmpty(_chatId)
                ? new List<string>()
                : _db.GetMessages(_chatId).Select(m => m.Content).TakeLast(8).ToList();
            var injected = MemoryMatcher.Pick(items, _chatId, MemoryMatcher.DefaultCharBudget, recentTexts).Count;
            MemoryHintText.Text = string.Format(Loc.Instance.T("MemoryCount"), items.Count, injected);
        }

        _loadingMemory = true;
        AutoMemoryCheck.IsChecked = _db.GetSetting("memory_auto") == "1";
        AutoMemoryIntervalBox.Text = ParseInt(_db.GetSetting("memory_interval"), 10).ToString();
        MemoryModelCheck.IsChecked = _db.GetSetting("memory_model_enabled") == "1";
        MemoryModelBox.Text = _db.GetSetting("memory_model_id") ?? "";
        _loadingMemory = false;
    }

    private bool _loadingMemory;

    private void AutoMemory_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingMemory)
        {
            return;
        }

        _db.SetSetting("memory_auto", AutoMemoryCheck.IsChecked == true ? "1" : "0");
        _db.SetSetting("memory_interval", ParseInt(AutoMemoryIntervalBox?.Text, 10).ToString());
    }

    private void NewMemory_Click(object sender, RoutedEventArgs e)
    {
        if (_card is null)
        {
            return;
        }

        var dialog = new Dialogs.InputDialog(
            Loc.Instance.Pick("新增记忆", "新增記憶"),
            Loc.Instance.Pick("内容", "內容"),
            "",
            Loc.Instance.Pick("保存", "儲存")) { Owner = this };

        if (dialog.ShowDialog() != true || dialog.Value.Trim().Length == 0)
        {
            return;
        }

        _db.SaveMemory(new MemoryItem("", _card.Id, null, dialog.Value.Trim(), false, true, "", 0, 0));
        LoadMemories();
    }

    private void MemoryList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (MemoryList.SelectedItem is not MemoryRow row)
        {
            return;
        }

        var dialog = new Dialogs.InputDialog(
            Loc.Instance.Pick("编辑记忆", "編輯記憶"),
            Loc.Instance.Pick("内容", "內容"),
            row.Item.Content,
            Loc.Instance.Pick("保存", "儲存")) { Owner = this };

        if (dialog.ShowDialog() != true || dialog.Value.Trim().Length == 0)
        {
            return;
        }

        _db.SaveMemory(row.Item with { Content = dialog.Value.Trim() });
        LoadMemories();
    }

    private void PinMemory_Click(object sender, RoutedEventArgs e)
    {
        if (MemoryList.SelectedItem is not MemoryRow row)
        {
            return;
        }

        _db.SaveMemory(row.Item with { Pinned = !row.Item.Pinned });
        LoadMemories();
    }

    private void MemoryScope_Click(object sender, RoutedEventArgs e)
    {
        if (MemoryList.SelectedItem is not MemoryRow row)
        {
            return;
        }

        // 角色级 → 当前这条对话级；对话级 → 角色级
        if (row.Item.ChatId is null)
        {
            if (string.IsNullOrWhiteSpace(_chatId))
            {
                MessageBox.Show(Loc.Instance.T("MemoryScopeNeedChat"), Loc.Instance.Pick("记忆", "記憶"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _db.SaveMemory(row.Item with { ChatId = _chatId });
            LoadMemories();
            return;
        }

        _db.SaveMemory(row.Item with { ChatId = null });
        LoadMemories();
    }

    private void DeleteMemory_Click(object sender, RoutedEventArgs e)
    {
        if (MemoryList.SelectedItem is not MemoryRow row)
        {
            return;
        }

        var confirm = MessageBox.Show(
            Loc.Instance.T("MemoryDeleteConfirm"),
            Loc.Instance.T("MemoryDeleteTitle"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        if (confirm != MessageBoxResult.OK)
        {
            return;
        }

        _db.DeleteMemory(row.Item.Id);
        LoadMemories();
    }

    private async void ComposeMemory_Click(object sender, RoutedEventArgs e)
    {
        if (_card is null)
        {
            return;
        }

        var history = _messages
            .Where(m => m.Role != MessageRole.System)
            .Select(m => (m.Role, m.Text))
            .ToList();

        if (history.Count == 0)
        {
            MessageBox.Show(Loc.Instance.T("MemoryNeedChat"), Loc.Instance.Pick("记忆", "記憶"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var count = Math.Min(history.Count, Services.MemoryService.WindowMessages);

        if (!await ComposeMemoryCore())
        {
            return;
        }
    }

    /// <summary>
    /// 真正去要记忆。回传 false 表示用户取消或失败（提示已经给过了）。
    /// silent = true 时不确认、不弹窗，用于自动整理。
    /// </summary>
    /// <summary>至少攒够这么多条「会被挤出、且还没整理」的消息才先整理，免得每轮都多一次调用。</summary>
    private const int TruncateComposeMinimum = 4;

    /// <summary>每次最多整理多少条；剩下的留到下一轮，免得发送前卡太久。</summary>
    private const int TruncateComposeBatch = 40;

    /// <summary>整理最多等这么久，超时就照常发送（宁可这次没整理，也别把发送堵死）。</summary>
    private static readonly TimeSpan TruncateComposeTimeout = TimeSpan.FromSeconds(45);

    /// <summary>
    /// 发送前先看一眼：这一轮会把哪几条历史挤出上下文。
    /// 如果被挤出的那几条还没进记忆，就先整理——否则它们既不在提示词里，也不在记忆里，
    /// 用户会觉得「刚聊过的事角色不认」。
    /// </summary>
    private async Task ComposeBeforeTruncationAsync()
    {
        if (_card is null || _busy || string.IsNullOrEmpty(_chatId) || !_memoryRunner.AutoEnabled)
        {
            return;
        }

        var history = _messages
            .Where(m => m.Role != MessageRole.System)
            .Select(m => (m.Role, m.Text))
            .ToList();

        var dropped = _engine.CountDropped(_card, _settings, _chatId, history);
        if (dropped <= 0)
        {
            return;
        }

        // 被挤掉的那一段里，有多少还没整理过
        var all = _messages.Where(m => m.Role != MessageRole.System).ToList();
        var start = _memoryRunner.ResolveStartIndex(_chatId, all.Select(m => (m.Id, m.Role, m.Text)).ToList());
        var pending = dropped - start;
        if (pending < TruncateComposeMinimum)
        {
            return;
        }

        // 只整理「最旧的那一小段」：一次几十条就够，其余留给下一轮
        var slice = all.Skip(start).Take(Math.Min(pending, TruncateComposeBatch)).ToList();
        var sourceId = slice[^1].Id;
        var lines = slice.Select(m => (m.Role, m.Text)).ToList();

        MemoryHintText.Text = Loc.Instance.T("MemoryComposing");

        using var cts = new CancellationTokenSource(TruncateComposeTimeout);

        try
        {
            var dual = _memoryRunner.DualBrainEnabled;
            var result = await _memoryRunner.RunAsync(
                _llm, _card, _chatId, _settings.PersonaName, lines, _settings, sourceId, dual, cts.Token);

            if (result.Error is not null || (result.Added == 0 && result.Skipped == 0))
            {
                return;
            }

            // 标记只推进到这一批的末尾，下一轮接着往下整理
            _memoryRunner.MarkComposed(_chatId, start + slice.Count, sourceId);
            LoadMemories();
        }
        catch
        {
            // 整理失败或超时不该拖垮这一轮对话，照常发送
        }
    }

    private async Task<bool> ComposeMemoryCore(bool silent = false)
    {
        if (_card is null || _busy)
        {
            return false;
        }

        // 增量：只送「上次整理之后」的那段，前面已经整理过的跳过
        var all = _messages.Where(m => m.Role != MessageRole.System).ToList();
        var startIndex = _memoryRunner.ResolveStartIndex(
            _chatId, all.Select(m => (m.Id, m.Role, m.Text)).ToList());

        var fresh = all.Skip(startIndex).ToList();

        // 没有新内容（例如刚整理完又点一次）：退回整理最近一段，否则按钮像按了没反应
        if (fresh.Count == 0 || (startIndex > 0 && fresh.Count < 2))
        {
            fresh = all.TakeLast(Math.Min(all.Count, Services.MemoryService.WindowMessages)).ToList();
            startIndex = Math.Max(0, all.Count - fresh.Count);
        }

        var history = fresh.Select(m => (m.Role, m.Text)).ToList();

        if (!silent)
        {
            var confirm = MessageBox.Show(
                string.Format(Loc.Instance.T("MemoryComposeConfirm"), fresh.Count),
                Loc.Instance.T("MemoryComposeTitle"),
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question,
                MessageBoxResult.Cancel);

            if (confirm != MessageBoxResult.OK)
            {
                return false;
            }
        }

        if (history.Count == 0)
        {
            return false;
        }

        if (!silent)
        {
            MemoryHintText.Text = Loc.Instance.T("MemoryComposing");
        }

        var sourceId = _messages.LastOrDefault(m => m.Role != MessageRole.System)?.Id;

        // 自动整理且开了双脑：副脑抽取 → 前脑审核。手动整理仍走单阶段（要召回）。
        var dual = silent && _memoryRunner.DualBrainEnabled;

        var result = await _memoryRunner.RunAsync(
            _llm, _card, _chatId, _settings.PersonaName, history, _settings, sourceId, dual,
            CancellationToken.None);

        if (result.Error is not null)
        {
            if (!silent)
            {
                MemoryHintText.Text = Loc.Instance.T("MemoryFailed") + result.Error;
            }

            return false;
        }

        if (result.Added == 0 && result.Skipped == 0)
        {
            if (!silent)
            {
                MemoryHintText.Text = Loc.Instance.T("MemoryNothing");
            }

            return false;
        }

        _memoryRunner.MarkComposed(_chatId, all.Count, all.LastOrDefault()?.Id);
        LoadMemories();

        if (!silent)
        {
            MemoryHintText.Text = result.Extracted > 0 && result.Extracted > result.Added
                ? string.Format(Loc.Instance.T("MemoryReviewed"), result.Extracted, result.Added, result.ModelId)
                : string.Format(Loc.Instance.T("MemoryComposed"), result.Added) + $" · {result.ModelId}";
        }

        return true;
    }

    /// <summary>双脑开关或模型名改了，存起来。</summary>
    private void MemoryModel_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingMemory)
        {
            return;
        }

        if (MemoryModelCheck.IsChecked == true && _db.GetSetting("memory_model_enabled") != "1")
        {
            var confirm = MessageBox.Show(
                Loc.Instance.T("DualBrainCostWarn"),
                Loc.Instance.T("DualBrainCostTitle"),
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Cancel);

            if (confirm != MessageBoxResult.OK)
            {
                _loadingMemory = true;
                MemoryModelCheck.IsChecked = false;
                _loadingMemory = false;
                return;
            }
        }

        _db.SetSetting("memory_model_enabled", MemoryModelCheck.IsChecked == true ? "1" : "0");
        _db.SetSetting("memory_model_id", (MemoryModelBox.Text ?? "").Trim());
        _db.SetSetting("memory_model_endpoint", (MemoryEndpointBox.Text ?? "").Trim());
        _db.SetSecret("memory_model_key", MemoryKeyBox.Password ?? "");
    }


    // ── 朗读 ─────────────────────────────────────────────
    // 引擎解耦：设定里三选一（系统语音 / HTTP 端点 / 本地命令行），
    // 下面这些方法只跟 TtsService 打交道，不关心背后是谁。

    /// <summary>把存起来的朗读设定套到界面上。</summary>
    private void LoadTtsSettings()
    {
        if (TtsEngineBox is null || TtsRateSlider is null)
        {
            return;
        }

        _loadingTts = true;

        // 引擎下拉：显示名跟代号一一对应
        TtsEngineBox.ItemsSource = new[]
        {
            Loc.Instance.Pick("Windows 系统语音", "Windows 系統語音"),
            Loc.Instance.Pick("HTTP 端点", "HTTP 端點"),
            Loc.Instance.Pick("本地命令行", "本機命令列")
        };
        TtsEngineBox.SelectedIndex = _tts.CurrentEngineId switch
        {
            TtsService.EngineHttp => 1,
            TtsService.EngineCli => 2,
            _ => 0
        };

        // 系统语音的音色
        var voices = _tts.Voices();
        var items = new List<string> { Loc.Instance.T("TtsSystemDefault") };
        items.AddRange(voices);
        TtsVoiceBox.ItemsSource = items;

        var savedVoice = _db.GetSetting("tts_voice") ?? "";
        TtsVoiceBox.SelectedIndex = string.IsNullOrEmpty(savedVoice) ? 0 : Math.Max(0, items.IndexOf(savedVoice));

        // HTTP 与命令行
        TtsHttpEndpointBox.Text = _db.GetSetting("tts_http_endpoint") ?? "";
        TtsHttpKeyBox.Password = _db.GetSecret("tts_http_key") ?? "";
        TtsHttpModelBox.Text = _db.GetSetting("tts_http_model") ?? "";
        TtsHttpVoiceBox.Text = _db.GetSetting("tts_http_voice") ?? "";
        TtsCliCommandBox.Text = _db.GetSetting("tts_cli_command") ?? "";
        LoadCachedCliVoices();

        // 语速
        var rate = Math.Clamp(_tts.Speed, 0.5, 2.0);
        TtsRateSlider.Value = rate;
        TtsRateBox.Text = rate.ToString("0.0");

        TtsAutoCheck.IsChecked = _db.GetSetting("tts_auto") == "1";

        _loadingTts = false;

        ApplyTtsEngineVisibility();
        DetectEdgeTts();
    }

    /// <summary>
    /// 自動發現：在使用者自己的電腦上找 edge-tts。
    /// 找到才顯示提示條——沒裝的人完全看不到，預設仍是系統語音。
    /// 使用者按過「不用」就記下來，之後不再問。
    /// </summary>
    private void DetectEdgeTts()
    {
        if (TtsAutoEdgeBanner is null)
        {
            return;
        }

        // 已經按過「不用」，或已經在用命令行引擎，就不打擾
        if (_db.GetSetting("tts_autodetect_dismissed") == "1"
            || _tts.CurrentEngineId == TtsService.EngineCli)
        {
            TtsAutoEdgeBanner.Visibility = Visibility.Collapsed;
            return;
        }

        var path = FindEdgeTts();
        _detectedEdgeTts = path;

        TtsAutoEdgeBanner.Visibility = path is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>剛偵測到的 edge-tts 路徑（按「用它」時直接用）。</summary>
    private string? _detectedEdgeTts;

    /// <summary>
    /// 找 edge-tts.exe：先看常見安裝位置，再問 PATH。
    /// 找不到回 null。
    /// </summary>
    private static string? FindEdgeTts()
    {
        var roots = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
        };

        foreach (var root in roots)
        {
            var pythonRoot = Path.Combine(root, "Programs", "Python");
            if (!Directory.Exists(pythonRoot))
            {
                pythonRoot = Path.Combine(root, "Python");
            }

            if (!Directory.Exists(pythonRoot))
            {
                continue;
            }

            foreach (var dir in Directory.GetDirectories(pythonRoot))
            {
                var candidate = Path.Combine(dir, "Scripts", "edge-tts.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        // pipx / 使用者 bin
        var pipx = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "edge-tts.exe");
        if (File.Exists(pipx))
        {
            return pipx;
        }

        // 最後問 PATH
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "where.exe",
                Arguments = "edge-tts",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            };

            using var process = System.Diagnostics.Process.Start(psi);
            if (process is not null)
            {
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit(3000);

                var first = output
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim())
                    .FirstOrDefault(x => x.EndsWith("edge-tts.exe", StringComparison.OrdinalIgnoreCase));

                if (first is not null && File.Exists(first))
                {
                    return first;
                }
            }
        }
        catch
        {
            // 問不到 PATH 就算了
        }

        return null;
    }

    /// <summary>按「用它」：切成命令行引擎並把模板填好。</summary>
    private void TtsAutoEdgeUse_Click(object sender, RoutedEventArgs e)
    {
        var path = _detectedEdgeTts ?? FindEdgeTts();
        if (string.IsNullOrWhiteSpace(path))
        {
            if (TtsAutoEdgeBanner is not null)
            {
                TtsAutoEdgeBanner.Visibility = Visibility.Collapsed;
            }

            return;
        }

        var template = $"\"{path}\" --voice zh-CN-XiaoxiaoNeural --file {{text}} --write-media {{out}} --rate={{rate}} --pitch={{pitch}}";

        _db.SetSetting("tts_engine", TtsService.EngineCli);
        _db.SetSetting("tts_cli_command", template);
        _tts.Invalidate();

        // 重刷整個朗讀頁，讓引擎下拉、模板、可見性都跟上
        LoadTtsSettings();
    }

    /// <summary>按「不用」：記下來，之後不再問。</summary>
    private void TtsAutoEdgeDismiss_Click(object sender, RoutedEventArgs e)
    {
        _db.SetSetting("tts_autodetect_dismissed", "1");

        if (TtsAutoEdgeBanner is not null)
        {
            TtsAutoEdgeBanner.Visibility = Visibility.Collapsed;
        }
    }

    private bool _loadingTts;

    /// <summary>三块参数只显示当前引擎那一块。</summary>
    private void ApplyTtsEngineVisibility()
    {
        if (TtsSapiBox is null)
        {
            return;
        }

        var engine = _tts.CurrentEngineId;
        TtsSapiBox.Visibility = engine == TtsService.EngineSapi ? Visibility.Visible : Visibility.Collapsed;
        TtsHttpBox.Visibility = engine == TtsService.EngineHttp ? Visibility.Visible : Visibility.Collapsed;
        TtsCliBox.Visibility = engine == TtsService.EngineCli ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TtsEngine_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingTts || TtsEngineBox?.SelectedIndex is null or < 0)
        {
            return;
        }

        var id = TtsEngineBox.SelectedIndex switch
        {
            1 => TtsService.EngineHttp,
            2 => TtsService.EngineCli,
            _ => TtsService.EngineSapi
        };

        _db.SetSetting("tts_engine", id);
        _tts.Invalidate();
        ApplyTtsEngineVisibility();
    }

    /// <summary>现在的语速倍率。</summary>
    private double TtsSpeed() =>
        TtsRateSlider is null ? 1.0 : Math.Clamp(TtsRateSlider.Value, 0.5, 2.0);

    /// <summary>现在选的音色；选了「系统默认」就回 null。</summary>
    private string? TtsVoice()
    {
        if (TtsVoiceBox?.SelectedItem is not string name || TtsVoiceBox.SelectedIndex <= 0)
        {
            return null;
        }

        return name;
    }

    private void Tts_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingTts || TtsAutoCheck is null)
        {
            return;
        }

        _db.SetSetting("tts_auto", TtsAutoCheck.IsChecked == true ? "1" : "0");
    }

    private void TtsVoice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingTts || TtsVoiceBox?.SelectedIndex is null or < 0)
        {
            return;
        }

        _db.SetSetting("tts_voice", TtsVoice() ?? "");
        _tts.Invalidate();
    }

    private void TtsRate_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingTts || TtsRateBox is null)
        {
            return;
        }

        TtsRateBox.Text = e.NewValue.ToString("0.0");
        _db.SetSetting("tts_rate", e.NewValue.ToString("0.00"));
        _tts.Invalidate();
    }

    private void TtsRateBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (TtsRateSlider is null || TtsRateBox is null)
        {
            return;
        }

        if (double.TryParse(TtsRateBox.Text, out var value))
        {
            TtsRateSlider.Value = Math.Clamp(value, 0.5, 2.0);
        }
        else
        {
            TtsRateBox.Text = TtsRateSlider.Value.ToString("0.0");
        }
    }

    private void TtsHttp_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingTts)
        {
            return;
        }

        _db.SetSetting("tts_http_endpoint", TtsHttpEndpointBox.Text.Trim());
        _db.SetSecret("tts_http_key", TtsHttpKeyBox.Password ?? "");
        _db.SetSetting("tts_http_model", TtsHttpModelBox.Text.Trim());
        _db.SetSetting("tts_http_voice", TtsHttpVoiceBox.Text.Trim());
        _tts.Invalidate();
    }

    private void TtsCli_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingTts)
        {
            return;
        }

        _db.SetSetting("tts_cli_command", TtsCliCommandBox.Text.Trim());
        _tts.Invalidate();
    }

    // ── 音色清單與試聽 ────────────────────────────────────

    /// <summary>
    /// 從命令模板裡的第一個可執行檔跑「列出音色」。
    /// 目前針對 edge-tts：它支援 --list-voices，輸出每行一個音色。
    /// 其他工具沒這個參數就單純失敗，不影響朗讀。
    /// </summary>
    private async void TtsFetchVoices_Click(object sender, RoutedEventArgs e)
    {
        if (TtsFetchHint is null || TtsCliVoiceBox is null || TtsCliCommandBox is null)
        {
            return;
        }

        var template = TtsCliCommandBox.Text.Trim();
        var exe = FirstQuotedOrToken(template);
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            TtsFetchHint.Text = Loc.Instance.T("TtsVoicesFailed");
            return;
        }

        TtsFetchHint.Text = Loc.Instance.T("MemoryComposing");

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = exe,
                Arguments = "--list-voices",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };

            using var process = System.Diagnostics.Process.Start(psi);
            if (process is null)
            {
                TtsFetchHint.Text = Loc.Instance.T("TtsVoicesFailed");
                return;
            }

            var output = await process.StandardOutput.ReadToEndAsync();
            await Task.Run(() => process.WaitForExit(15000));

            // 每行長這樣：zh-CN-XiaoxiaoNeural  Female  News, Novel  Warm
            var voices = output
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                .Select(line => line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct()
                .ToList();

            if (voices.Count == 0)
            {
                TtsFetchHint.Text = Loc.Instance.T("TtsVoicesFailed");
                return;
            }

            // 存下來，下次開程式直接有清單，不用再問一次
            _db.SetSetting("tts_cli_voices", string.Join("\n", voices));

            _loadingTts = true;
            TtsCliVoiceBox.ItemsSource = voices;
            var current = CurrentCliVoice(template);
            var index = current is null ? -1 : voices.IndexOf(current);
            TtsCliVoiceBox.SelectedIndex = index >= 0 ? index : 0;
            _loadingTts = false;

            TtsFetchHint.Text = string.Format(Loc.Instance.T("TtsVoicesFound"), voices.Count);
        }
        catch
        {
            TtsFetchHint.Text = Loc.Instance.T("TtsVoicesFailed");
        }
    }

    /// <summary>
    /// 把上次抓到的音色清單填回下拉。快取是空的就保持空白，
    /// 使用者按「取得音色清单」才會去跑一次。
    /// </summary>
    private void LoadCachedCliVoices()
    {
        if (TtsCliVoiceBox is null)
        {
            return;
        }

        var cached = _db.GetSetting("tts_cli_voices");
        if (string.IsNullOrWhiteSpace(cached))
        {
            return;
        }

        var voices = cached
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .ToList();

        if (voices.Count == 0)
        {
            return;
        }

        var wasLoading = _loadingTts;
        _loadingTts = true;

        TtsCliVoiceBox.ItemsSource = voices;

        var current = CurrentCliVoice(TtsCliCommandBox?.Text ?? "");
        var index = current is null ? -1 : voices.IndexOf(current);
        TtsCliVoiceBox.SelectedIndex = index >= 0 ? index : 0;

        _loadingTts = wasLoading;
    }
    /// <summary>選了音色就把模板裡的 --voice 換掉；沒有這個參數就補在命令後面。</summary>
    private void TtsCliVoice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingTts || TtsCliVoiceBox?.SelectedItem is not string voice || TtsCliCommandBox is null)
        {
            return;
        }

        var template = TtsCliCommandBox.Text;
        var replaced = System.Text.RegularExpressions.Regex.Replace(
            template, @"--voice\s+\S+", "--voice " + voice);

        if (replaced == template && !template.Contains("--voice", StringComparison.OrdinalIgnoreCase))
        {
            replaced = template.TrimEnd() + " --voice " + voice;
        }

        TtsCliCommandBox.Text = replaced;
        _db.SetSetting("tts_cli_command", replaced);
        _tts.Invalidate();
    }

    /// <summary>試聽：用現在的引擎、音色、語速念一句固定的話。</summary>
    private async void TtsPreview_Click(object sender, RoutedEventArgs e)
    {
        if (!_tts.IsAvailable)
        {
            MessageBox.Show(Loc.Instance.T("TtsUnavailable"), Loc.Instance.T("TtsPreview"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await _tts.SpeakAsync(Loc.Instance.T("TtsPreviewText"), TtsVoice());
    }

    /// <summary>模板裡第一個 token（可能是引號包起來的路徑）。</summary>
    private static string? FirstQuotedOrToken(string template)
    {
        var text = template.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (text[0] == '"')
        {
            var end = text.IndexOf('"', 1);
            return end > 1 ? text.Substring(1, end - 1) : null;
        }

        var space = text.IndexOf(' ');
        return space > 0 ? text[..space] : text;
    }

    /// <summary>模板裡現在用的 --voice 值。</summary>
    private static string? CurrentCliVoice(string template)
    {
        var match = System.Text.RegularExpressions.Regex.Match(template, @"--voice\s+(\S+)");
        return match.Success ? match.Groups[1].Value : null;
    }
    /// <summary>读这一条（右键菜单）。</summary>
    private async void SpeakMessage_Click(object sender, RoutedEventArgs e)
    {
        if (_menuMessage is null)
        {
            return;
        }

        if (!_tts.IsAvailable)
        {
            MessageBox.Show(Loc.Instance.T("TtsUnavailable"), Loc.Instance.T("Speak"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await _tts.SpeakAsync(_menuMessage.Text, TtsVoice());
    }

    /// <summary>新回复自动朗读（设置里开着才念）。</summary>
    private void AutoSpeakReply(string text)
    {
        if (_db.GetSetting("tts_auto") != "1" || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _ = _tts.SpeakAsync(text, TtsVoice(), auto: true);
    }

    private async Task MaybeAutoComposeMemory()
    {
        if (_card is null || _busy || !_memoryRunner.ShouldAutoCompose(_chatId, _messages.Count))
        {
            return;
        }

        await ComposeMemoryCore(silent: true);
    }

    // ── 动画 ────────────────────────────────────────────────────────────
    // 只动透明度和位移：这两个不触发布局，几十条消息的列表上也不会卡。

    private static readonly Duration OverlayInDuration = new(TimeSpan.FromMilliseconds(150));
    private static readonly Duration ContentInDuration = new(TimeSpan.FromMilliseconds(120));

    private static IEasingFunction Ease => new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>覆盖层出场：整层淡入，同时轻轻往上抬 8 像素。</summary>
    private void ShowLayer(FrameworkElement layer)
    {
        layer.Visibility = Visibility.Visible;

        var shift = layer.RenderTransform as TranslateTransform;
        if (shift is null)
        {
            shift = new TranslateTransform();
            layer.RenderTransform = shift;
        }

        layer.Opacity = 0;
        shift.Y = 8;

        layer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, OverlayInDuration) { EasingFunction = Ease });
        shift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(8, 0, OverlayInDuration) { EasingFunction = Ease });
    }

    /// <summary>页签内容出场：只淡入，不动位置（内容在滚动区里，位移会显得晃）。</summary>
    private static void FadeIn(FrameworkElement? content)
    {
        if (content is null)
        {
            return;
        }

        content.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, 1, ContentInDuration) { EasingFunction = Ease });
    }
    // ── 记忆导入 / 导出 ─────────────────────────────────────────────────

    private void ExportMemory_Click(object sender, RoutedEventArgs e)
    {
        if (_card is null)
        {
            return;
        }

        var memories = _db.GetMemories(_card.Id);
        if (memories.Count == 0)
        {
            MessageBox.Show(Loc.Instance.T("MemoryExportEmpty"), Loc.Instance.T("MemoryExportTitle"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.Instance.T("MemoryExportTitle"),
            Filter = Loc.Instance.Pick("记忆文件 (*.json)|*.json|所有文件 (*.*)|*.*",
                                      "記憶檔案 (*.json)|*.json|所有檔案 (*.*)|*.*"),
            FileName = $"{_card.Name}-记忆-{DateTime.Now:yyyyMMdd}.json"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var json = Services.MemoryExchange.ToJson(_card.Name, _chatId, memories);
            File.WriteAllText(dialog.FileName, json, new UTF8Encoding(false));

            MemoryHintText.Text = string.Format(Loc.Instance.T("MemoryExportDone"), memories.Count);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Loc.Instance.T("MemoryExportTitle"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ImportMemory_Click(object sender, RoutedEventArgs e)
    {
        if (_card is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Instance.T("MemoryImportTitle"),
            Filter = Loc.Instance.Pick("记忆文件 (*.json)|*.json|所有文件 (*.*)|*.*",
                                      "記憶檔案 (*.json)|*.json|所有檔案 (*.*)|*.*")
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        Services.MemoryExchange.Bundle bundle;
        try
        {
            bundle = Services.MemoryExchange.Parse(File.ReadAllText(dialog.FileName));
        }
        catch (Exception ex)
        {
            MessageBox.Show(Loc.Instance.T("MemoryImportFailed") + ex.Message,
                Loc.Instance.T("MemoryImportTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (bundle.Entries.Count == 0)
        {
            MessageBox.Show(Loc.Instance.T("MemoryExportEmpty"), Loc.Instance.T("MemoryImportTitle"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // 不是同一个角色的记忆，先问一句——免得把别人的经历塞进来
        if (!string.IsNullOrWhiteSpace(bundle.CharacterName) && bundle.CharacterName != _card.Name)
        {
            var other = MessageBox.Show(
                string.Format(Loc.Instance.T("MemoryImportOtherCharacter"), bundle.CharacterName, _card.Name),
                Loc.Instance.T("MemoryImportTitle"),
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);

            if (other != MessageBoxResult.OK)
            {
                return;
            }
        }

        var existing = _db.GetMemories(_card.Id);
        var keys = existing.Select(m => Services.MemoryExchange.DedupeKey(m.Content)).ToHashSet();

        var duplicates = bundle.Entries
            .Count(x => keys.Contains(Services.MemoryExchange.DedupeKey(x.Content)));

        var keepDuplicates = true;
        if (duplicates > 0)
        {
            var answer = MessageBox.Show(
                string.Format(Loc.Instance.T("MemoryImportDuplicate"), duplicates),
                Loc.Instance.T("MemoryImportTitle"),
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);

            if (answer == MessageBoxResult.Cancel)
            {
                return;
            }

            keepDuplicates = answer == MessageBoxResult.Yes;
        }

        var added = 0;
        var skipped = 0;

        foreach (var entry in bundle.Entries)
        {
            var key = Services.MemoryExchange.DedupeKey(entry.Content);

            if (!keepDuplicates && keys.Contains(key))
            {
                skipped++;
                continue;
            }

            // 对话级记忆：只有当这条记忆本来就属于当前对话时才保留对话级
            var belongsHere = entry.ChatScoped
                && bundle.ChatId is not null
                && bundle.ChatId == _chatId
                && !string.IsNullOrWhiteSpace(_chatId);

            _db.SaveMemory(new MemoryItem(
                "",
                _card.Id,
                belongsHere ? _chatId : null,
                entry.Content,
                entry.Pinned,
                entry.Enabled,
                Loc.Instance.Pick("导入", "匯入"),
                entry.CreatedAt,
                0,
                entry.SourceMessageId));

            keys.Add(key);
            added++;
        }

        LoadMemories();

        // 导入完直接把「进了多少条、带得动多少条」讲清楚，
        // 否则从别处搬来几百条的人会以为全都生效了
        var afterImport = _db.GetMemories(_card.Id);
        var total = afterImport.Count;
        var recentTexts = string.IsNullOrEmpty(_chatId)
            ? new List<string>()
            : _db.GetMessages(_chatId).Select(m => m.Content).TakeLast(8).ToList();
        var injectable = MemoryMatcher.Pick(afterImport, _chatId, MemoryMatcher.DefaultCharBudget, recentTexts).Count;

        MemoryHintText.Text = added > 0 && injectable < total
            ? string.Format(Loc.Instance.T("MemoryImportDoneCapped"), added, skipped, total, injectable)
            : string.Format(Loc.Instance.T("MemoryImportDone"), added, skipped);
    }

    private static int ParseInt(string? text, int fallback) =>
        int.TryParse(text, out var v) && v > 0 ? v : fallback;
}
