# 网页报告字段

输入是 UTF-8 JSON 对象。运行时使用当前游戏和球探取数。报告只写足球证据，保留估价区间和来源日期。

| 字段 | 内容 |
|---|---|
| branch, club, day | 必须与本次项目 STATE.json 的分支、球队、游戏日期一致。 |
| coverage | 哪些队籍、日期、赛事与预算已经检查，哪些未覆盖。 |
| people | 以游戏球员 ID 字符串为键，每人有 name、evidence；记录可见角色、可用性和来源。同日重新核实的档案可附原始 positionalAbilities 对象，保留游戏位置代码和数值。 |
| plans | 每套包含唯一 name、ip 和 oop 阵型、source、roles。每个 roles 条目是同一球员的 position、ip 与 oop 职责、按偏好排序的 eligible（队内可用球员 ID 字符串数组）。完整十一席，包含门将。资料不足的席位可留空数组并在 coverage 说明。 |
| needs | 每个缺口或待核实问题包含 role、plans（本报告阵型名数组）、finding、decision、options。阵容充足亦可记录维持现状的比较。 |
| options | 每个选项含 name、route（队内/青训/召回/租借/买入等）、fit、limits（限制或待查）、fee、wage、status、source。无外部目标时只列内部方案及下一步球探任务；未知字段写「待核实」。 |

脚本输出的 assigned 是一种可行排法，free 为同一阵型未占用的直接候选。多个席位显示同一替补时，只能同时替一个。单人缺阵支持连锁调位；报告按当前覆盖范围表述人数风险。报告位于项目的 `reports/recruitment/<branch>/<day>.json`，同日原子更新，不修改游戏。
