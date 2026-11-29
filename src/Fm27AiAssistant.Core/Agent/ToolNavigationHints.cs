namespace Fm27AiAssistant.Core.Agent;

/// <summary>
/// Standard, player-facing navigation hints for the few reads/writes that still need a native FM27 screen.
/// Tools return these as structured data; the assistant must never invent screen contents.
/// </summary>
public static class ToolNavigationHints
{
    public const string RecruitmentScreen = "Recruitment";
    public const string TrainingScreen = "Training";
    public const string StaffScreen = "Staff";
    public const string PortalScreen = "Portal";
    public const string PlayerReportScreen = "PlayerReport";

    public static object ForMissingScreen(string screen, string message) => new
    {
        screen,
        action = "click_to_open",
        message,
        silentNavigation = false
    };

    public static object Recruitment(bool isEnglish) => ForMissingScreen(RecruitmentScreen, isEnglish
        ? "Open Recruitment > Players only when you need the full external database. Squad and visible candidate omniscient profiles already work without switching pages."
        : "仅在需要浏览完整外部球员库时，由玩家点击打开「招募 > 球员」。队内球员和当前可见候选的全知档案无需切页即可读取。");

    public static object Training(bool isEnglish) => ForMissingScreen(TrainingScreen, isEnglish
        ? "Open the Training calendar to edit a weekly slot. Match/recovery/locked slots must be preserved; the assistant never switches pages silently."
        : "需要修改周课表时，由玩家点击打开「训练日历」。比赛/恢复/锁定时段必须保留；助教不会静默切换页面。");

    public static object Staff(bool isEnglish) => ForMissingScreen(StaffScreen, isEnglish
        ? "Open Staff > Responsibilities or the staff database for the full candidate list; current staff coverage is already read globally."
        : "需要查看完整职员候选时，由玩家点击打开「职员 > 职责」或职员库；当前职员覆盖已可免切页读取。");

    public static object Portal(bool isEnglish) => ForMissingScreen(PortalScreen, isEnglish
        ? "Open the Portal inbox to read message bodies. Unread counts and alert lists are read globally without switching pages."
        : "需要阅读消息正文时，由玩家点击打开「门户收件箱」。未读计数与预警名单已可免切页读取。");

    public static object PlayerReport(bool isEnglish) => ForMissingScreen(PlayerReportScreen, isEnglish
        ? "Open a player report only for scouted ranges that the game hides from the global binding layer. Omniscient squad attributes already work without opening a card."
        : "仅在需要查看游戏全局绑定层未开放的球探区间时，由玩家点击打开球员档案。队内球员全知属性无需打开档案即可读取。");
}
