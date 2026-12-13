namespace AiChatClient.Models;

/// <summary>
/// 左侧栏的一列：角色，或角色底下的某一条对话。
/// 清单是摊平的，靠 Caret 与缩排表现阶层，比 TreeView 好控制。
/// </summary>
public record SidebarItem(
    bool IsChat,
    string CharacterId,
    string ChatId,
    string Name,
    string Initial,
    string TimeLabel,
    string Caret,
    bool Pinned);
