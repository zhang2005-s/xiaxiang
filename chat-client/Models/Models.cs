using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AiChatClient.Models;

public enum MessageRole
{
    User,
    Assistant,
    System
}

public class ChatMessage : INotifyPropertyChanged
{
    private string _text = "";
    private bool _isPending;
    private string _usage = "";

    /// <summary>资料库主键；尚未写入时为空字串。</summary>
    public string Id { get; set; } = "";

    public MessageRole Role { get; init; }
    public DateTime Time { get; init; } = DateTime.Now;

    public string Text
    {
        get => _text;
        set { _text = value; OnPropertyChanged(); }
    }

    public bool IsPending
    {
        get => _isPending;
        set { _isPending = value; OnPropertyChanged(); }
    }

    /// <summary>用量小字，例如「1,234 tok · 快取 1,000」；空白就不显示。</summary>
    public string UsageText
    {
        get => _usage;
        set
        {
            _usage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasUsage));
        }
    }

    public bool HasUsage => _usage.Length > 0;

    public string TimeLabel => Time.ToString("HH:mm");

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>供应商预设：把用户调好的一组连线设定存起来，之后一键切回。</summary>
public record ProviderPreset(
    string Id,
    string Name,
    string Provider,
    string Endpoint,
    string ModelId,
    string ApiKey);
/// <summary>用户的身份（人设）。角色是「她」，身份是「你」。</summary>
/// <summary>世界书：一组可被角色卡绑定的设定条目。</summary>
public record WorldBook(string Id, string Name, string Note);

/// <summary>一条记忆。ChatId 为空表示角色级（所有对话共享），有值表示只属于那条对话。</summary>
public record MemoryItem(
    string Id,
    string CharacterId,
    string? ChatId,
    string Content,
    bool Pinned,
    bool Enabled,
    string Source,
    long CreatedAt,
    long UpdatedAt,
    string? SourceMessageId = null)
{
    public string ScopeLabel => ChatId is null ? "角色" : "对话";
}

/// <summary>世界书条目：按关键字命中才注入；always = 无条件注入。</summary>
public record WorldEntry(string Id, string Keys, string Content, bool Enabled, bool Always, int Priority, int Position = 1);

public record Persona(string Id, string Name, string Description, string AvatarPath, bool IsDefault);
public class CharacterProfile : INotifyPropertyChanged
{
    private string _name = "新角色";

    public string Name
    {
        get => _name;
        set { _name = value; OnPropertyChanged(); }
    }

    public string AvatarPath { get; set; } = "";
    public string Description { get; set; } = "";
    public string Personality { get; set; } = "";
    public string Scenario { get; set; } = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>推論檔位的四個值，以及對應的 reasoning_effort。</summary>
public static class ReasoningLevels
{
    public const string Off = "off";
    public const string Low = "low";
    public const string Medium = "medium";
    public const string High = "high";

    /// <summary>「关」送 minimal——多数厂商认这个表示最省；认不得的会忽略。</summary>
    public static string ToEffort(string? level) => level switch
    {
        Off => "minimal",
        Low => "low",
        High => "high",
        _ => "medium"
    };

    public static string Normalize(string? level) => level switch
    {
        Off => Off,
        Low => Low,
        High => High,
        _ => Medium
    };
}
public class GenSettings : INotifyPropertyChanged
{
    private string _model = "DeepSeek · Flash";
    private string _apiKey = "";
    private string _endpoint = "https://api.deepseek.com";
    private string _modelId = "deepseek-flash";
    private int _contextLength = 8192;
    private int _maxReplyTokens = 800;
    private bool _stream = true;
    private double _temperature = 1.0;
    private double _topP = 1.0;
    private double _frequencyPenalty;
    private double _presencePenalty;
    private string _stopWords = "";
    private string _reasoningLevel = ReasoningLevels.Medium;
    private string _personaName = "我";
    private string _personaDescription = "";

    /// <summary>目前选的模型显示名（Flash / Pro / 自订），实际送出的是 ModelId。</summary>
    public string Model
    {
        get => _model;
        set { _model = value; OnPropertyChanged(); }
    }

    /// <summary>API 端点，OpenAI 相容即可。预设 DeepSeek。</summary>
    public string Endpoint
    {
        get => _endpoint;
        set { _endpoint = value; OnPropertyChanged(); }
    }

    /// <summary>实际送出的模型名称，例如 deepseek-flash。</summary>
    public string ModelId
    {
        get => _modelId;
        set { _modelId = value; OnPropertyChanged(); }
    }

    public string ApiKey
    {
        get => _apiKey;
        set { _apiKey = value; OnPropertyChanged(); }
    }

    public int ContextLength
    {
        get => _contextLength;
        set { _contextLength = value; OnPropertyChanged(); }
    }

    public int MaxReplyTokens
    {
        get => _maxReplyTokens;
        set { _maxReplyTokens = value; OnPropertyChanged(); }
    }

    public bool Stream
    {
        get => _stream;
        set { _stream = value; OnPropertyChanged(); }
    }

    public double Temperature
    {
        get => _temperature;
        set { _temperature = value; OnPropertyChanged(); }
    }

    /// <summary>核采样：只考虑累积机率前 P 的字。1 = 关闭。</summary>
    public double TopP
    {
        get => _topP;
        set { _topP = value; OnPropertyChanged(); }
    }

    /// <summary>频率惩罚：越常出现的词越不想再用（压口头禅）。</summary>
    public double FrequencyPenalty
    {
        get => _frequencyPenalty;
        set { _frequencyPenalty = value; OnPropertyChanged(); }
    }

    /// <summary>存在惩罚：已提过的主题就少提一点（防鬼打墙）。</summary>
    public double PresencePenalty
    {
        get => _presencePenalty;
        set { _presencePenalty = value; OnPropertyChanged(); }
    }

    /// <summary>停止词，一行一个；模型碰到就停。</summary>
    public string StopWords
    {
        get => _stopWords;
        set { _stopWords = value; OnPropertyChanged(); }
    }

    public string PersonaName
    {
        get => _personaName;
        set { _personaName = value; OnPropertyChanged(); }
    }

    /// <summary>预设身份的自我描述，会一起送进提示词。</summary>
    public string PersonaDescription
    {
        get => _personaDescription;
        set { _personaDescription = value; OnPropertyChanged(); }
    }

    /// <summary>
    /// 推論檔位：off / low / medium / high。
    /// 各家参数名不一样，送出時走 <see cref="ReasoningLevels.ToEffort"/> 映射；
    /// 认不出的厂商由「额外请求参数」兜底。
    /// </summary>
    public string ReasoningLevel
    {
        get => _reasoningLevel;
        set { _reasoningLevel = value; OnPropertyChanged(); }
    }

    /// <summary>额外请求参数（JSON），原样并进请求体，用来补各家的奇奇怪怪字段。</summary>
    public string ExtraParams { get; set; } = "";

    /// <summary>true = 多句一答（一次回复可以拆成几条消息）。</summary>

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
