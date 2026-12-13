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
    public const string PenaltiesScreen = "Penalties";
    public const string CaptainsScreen = "Captains";
    public const string CoachAssignmentsScreen = "CoachAssignments";
    public const string MentoringScreen = "Mentoring";
    public const string PlayerTrainingScreen = "PlayerTraining";
    public const string OppositionInstructionsScreen = "OppositionInstructions";
    public const string OpponentReportScreen = "opponent_report";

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
        ? "Call navigate_to_screen(screen='set_pieces', kind=...) and check the active routine before editing."
        : "先调用 navigate_to_screen(screen='set_pieces', kind=目标类型)，确认当前套路再修改。");

    public static object PlayerReport(bool isEnglish) => ForMissingScreen(PlayerReportScreen, isEnglish
        ? "Open a player report only for scouted ranges that the game hides from the global binding layer. Omniscient squad attributes already work without opening a card."
        : "仅在需要查看游戏全局绑定层未开放的球探区间时，由玩家点击打开球员档案。队内球员全知属性无需打开档案即可读取。");

    public static object SetPieceTakers(bool isEnglish) => ForMissingScreen(SetPiecesScreen, isEnglish
        ? "Call navigate_to_screen(screen='set_piece_takers', kind=...) before reading or reordering takers."
        : "先调用 navigate_to_screen(screen='set_piece_takers', kind=目标类型)，确认 pageReady 后重读主罚顺序。");

    public static object Penalties(bool isEnglish) => ForMissingScreen(PenaltiesScreen, isEnglish
        ? "Open Match Day > Penalties to read penalty takers and the three penalty rules."
        : "请先在 FM27 打开「比赛日 > 点球」页面，再重试读取点球主罚顺序与规则。");

    public static object Captains(bool isEnglish) => ForMissingScreen(CaptainsScreen, isEnglish
        ? "Captain and vice-captain are read globally; open Squad > Dynamics > Captains to read stand-ins or change captains."
        : "队长与副队长已全局读取；如需查看顺位替补队长或调整人选，请打开「阵容 > 团队凝聚力 > 队长」。");

    public static object CoachAssignments(bool isEnglish) => ForMissingScreen(CoachAssignmentsScreen, isEnglish
        ? "Open Squad > Training > Coach Assignments to read the 9-area coach assignment matrix, workload and star ratings."
        : "请先在 FM27 打开「训练 > 教练分工」页面，再重试读取 9 个训练区分配与星级。");

    public static object Mentoring(bool isEnglish) => ForMissingScreen(MentoringScreen, isEnglish
        ? "Mentoring groups are read globally; open Squad > Training > Mentoring to create, disband or auto-assign groups."
        : "师徒小组已全局读取；如需新建、解散或让助教分配小组，请打开「训练 > 师徒指导」。");

    public static object PlayerTraining(bool isEnglish) => ForMissingScreen(PlayerTrainingScreen, isEnglish
        ? "Open the target player's Development > Training page so FM27 exposes the Actions menu for trait training."
        : "请先在 FM27 打开目标球员的「发展 > 训练」页面，以便读取习惯训练操作菜单。");

    public static object OppositionInstructions(bool isEnglish) => ForMissingScreen(OppositionInstructionsScreen, isEnglish
        ? "Open Match Day > Opposition Instructions for the next competitive match to read player instructions."
        : "请先在 FM27 打开下一场正式比赛的「比赛日 > 对手指令」页面，再重试读取。");
}
