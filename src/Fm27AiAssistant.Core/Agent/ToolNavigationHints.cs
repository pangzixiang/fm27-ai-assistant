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
    public const string TacticsScreen = "Tactics";
    public const string SetPiecesScreen = "SetPieces";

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
        ? "Open Training to see the native calendar when it cannot be read from the current screen."
        : "当前无法读取周课表时，可打开「训练」查看原生日历。");

    public static object Staff(bool isEnglish) => ForMissingScreen(StaffScreen, isEnglish
        ? "Open the Staff Database to see staff candidates."
        : "打开「职员库」查看职员候选。");

    public static object Portal(bool isEnglish) => ForMissingScreen(PortalScreen, isEnglish
        ? "Open the Portal inbox to read message bodies. Unread counts and alert lists are read globally without switching pages."
        : "需要阅读消息正文时，由玩家点击打开「门户收件箱」。未读计数与预警名单已可免切页读取。");

    public static object Tactics(bool isEnglish) => ForMissingScreen(TacticsScreen, isEnglish
        ? "Open Tactics to read or change the tactic's style, mentality, slot lifecycle or saved tactic files."
        : "需要修改战术风格、心态、战术槽或战术文件时，由玩家打开「战术」页面。");

    public static object SetPieces(bool isEnglish) => ForMissingScreen(SetPiecesScreen, isEnglish
        ? "Open Match Day > Set Pieces (or the match tactics panel) to read or change set-piece routines."
        : "需要读取或修改定位球 routine 时，由玩家打开「比赛日 > 定位球」（或比赛内战术面板）。");

    public static object PlayerReport(bool isEnglish) => ForMissingScreen(PlayerReportScreen, isEnglish
        ? "Open a player report only for scouted ranges that the game hides from the global binding layer. Omniscient squad attributes already work without opening a card."
        : "仅在需要查看游戏全局绑定层未开放的球探区间时，由玩家点击打开球员档案。队内球员全知属性无需打开档案即可读取。");
}
