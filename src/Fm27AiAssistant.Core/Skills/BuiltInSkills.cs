namespace Fm27AiAssistant.Core.Skills;

internal static class BuiltInSkills
{
    internal static IReadOnlyList<Skill> All { get; } = new Skill[]
    {
        new("new-save-onboarding", "新档体检", "New-save audit",
            "先读预算、职员编制、球队深度和到期合同。列出最急的人员缺口与预算约束。核实战术和定位球是否已建立，确需初始化时说明预期改动，再暂存对应向导。保留玩家已有战术。",
            "Read budgets, staff capacity, squad depth and expiring contracts. Prioritize urgent gaps within the budget. Check whether tactics and set pieces are initialized. Explain the expected changes before staging the relevant wizard. Preserve existing settings."),
        new("prematch-prep", "赛前排阵", "Pre-match setup",
            "读战术、阵容与对手情报。核对有球和无球职责、资格、体能和伤停，给出首发、替补顺序及理由。明确对手报告缺失项，为领先和落后各准备一个可观察的临场触发条件。",
            "Read tactics, squad and opponent intel. Check IP/OOP roles, eligibility, fitness and injuries. Explain starters and bench order. Flag gaps in the scout report and specify observable triggers for protecting a lead and chasing a goal."),
        new("live-match-director", "临场微调", "Live match direction",
            "先读当前比分、分钟和微调可用项。优先标记黄牌和体能低于 70% 的球员。核对已启用、待生效和互斥项。优先提出一项最小可逆调整，比分、场上阵容或比赛页面变化后重新读数并生成提案。",
            "Read score, minute and available tweaks. Flag booked players and condition below 70%. Check active, pending and conflicting tweaks. Prefer one reversible adjustment. Refresh and regenerate when the score, lineup or match screen changes."),
        new("training-load-manager", "训练负荷", "Training workload",
            "同时读取赛程和训练表，识别季前负荷与一周双赛。保留比赛、恢复及锁定训练时段，查明训练是否委托职员。按上场时间、角色熟练度与伤病情况优化个人训练。",
            "Read fixtures and the training calendar together to identify preseason load and double gameweeks. Preserve match, recovery and locked slots and check staff delegation. Tailor individual training to minutes, role familiarity and injury status."),
        new("squad-and-contracts", "阵容与合同", "Squad and contracts",
            "核对阵容深度、工资、到期合同、青训和外租。按角色缺口、到期时间和替代成本分级，与职员编制和球探数据一起说明证据与未知项。明确建议的复查日期。",
            "Check squad depth, wages, expiry dates, youth and loans. Prioritize by role gaps, expiry and replacement cost. Tie staff and recruitment advice to available evidence and list unknowns. Set concrete review dates."),
        new("postmatch-review", "赛后时间线", "Post-match timeline",
            "读上场比赛报告和存档记忆；按比赛 ID 将已应用调整与进球、红牌、换人合并排序。同一时段的变化标为并发因素，结合可读到的射门和机会数据，给出可复查的下场备战目标。",
            "Read the last report and save memory. Join applied adjustments with goals, red cards and substitutions by match ID and minute. Mark concurrent events, use available shot and chance evidence, and give next-match checkpoints that can be verified.")
    };
}
