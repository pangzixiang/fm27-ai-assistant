"""Read-only board built from the current Hermes career snapshot."""
import json
import re
from html import escape


SHAPE = r"(?<![0-9-])(?:[1-9]-){1,5}[1-9](?![0-9-])"


def phases(text):
    """Use only phase-labelled shapes. A tactic's display name may differ."""
    text = text.upper().replace("–", "-").replace("－", "-")
    both = re.search(r"(?:IP\s*/\s*OOP|有球\s*[/／]\s*无球)\s*[:：=]?\s*(" + SHAPE + ")", text)
    if both:
        found = [both[1], both[1]]
    else:
        found = []
        for label in ("IP|有球", "OOP|无球"):
            suffix = re.search("(" + SHAPE + r")[^()/／，,;；\d]{0,20}[(（](?:" + label + r")[)）]", text)
            prefix = re.search(r"(?<![A-Z])(?:" + label + r")\s*[:：=]?\s*(" + SHAPE + ")", text)
            match = suffix or prefix
            found.append(match[1] if match else "")
    return [s if s and sum(map(int, s.split("-"))) == 10 else "" for s in found]


def pitch(shape):
    if not shape:
        return '<p class="pitch-empty">此阶段尚无可辨认的阵型记录。</p>'
    lines = [1] + list(map(int, shape.split("-")))
    players = []
    for i, count in enumerate(lines):
        x = 30 + i * 340 / (len(lines) - 1)
        for j in range(count):
            y = 112 if count == 1 else 28 + j * 168 / (count - 1)
            players.append(f'<circle class="player-dot" cx="{x:g}" cy="{y:g}" r="6.5"/>')
    return (
        f'<svg class="formation-pitch" role="img" aria-label="{shape}，从左向右进攻，含门将十一人" viewBox="0 0 400 224">'
        '<rect class="turf" width="400" height="224" rx="5"/>'
        '<g class="markings"><rect x="7" y="7" width="386" height="210"/>'
        '<path d="M200 7v210 M7 53h53v118H7 M393 53h-53v118h53 M7 86h19v52H7 M393 86h-19v52h19"/>'
        '<circle cx="200" cy="112" r="29"/></g>' + "".join(players) + "</svg>"
    )


def formation_panel(key, title, desc, pair):
    parts = []
    for phase, label, shape in zip(("ip", "oop"), ("有球", "无球"), pair):
        parts.append(f'<div data-phase="{phase}"><div class="pitch-label"><strong>{label} · {shape or "未记录"}</strong>'
                     '<span>进攻方向 →</span></div>' + pitch(shape) + '</div>')
    return (f'<section data-slot="{key}"><h3>{escape(title)}</h3><p class="slot-source">{escape(desc)}</p>'
            + "".join(parts) + '</section>')


def board_html(db):
    row = db.execute("SELECT value FROM meta WHERE name='coaching_board'").fetchone()
    snapshot = json.loads(row[0]) if row else {}
    tactic = snapshot.get("tactic", {})
    slots = {}
    for key, description in tactic.items():
        slot = re.fullmatch(r"slot_?([1-3])(?:_home|_away)?", key)
        if slot and isinstance(description, str) and description.strip():
            slots[slot[1]] = description
    if not slots:
        return '<p class="note">当前生涯尚未记录战术槽。完成备战并同步后可查看站位。</p>'
    active = str(tactic.get("active_slot", ""))
    options, panels = [], []
    for key, desc in sorted(slots.items()):
        title = f"战术槽 {key}" + (" · 记录中启用" if key == active else "")
        selected = " selected" if key == active else ""
        options.append(f'<option value="{key}"{selected}>{title}</option>')
        pair = phases(desc)
        if key == active or len(slots) == 1:
            for i, label in enumerate(("ip", "oop")):
                explicit = tactic.get(label)
                if isinstance(explicit, str):
                    pair[i] = phases(label + " " + explicit)[i] or pair[i]
        panels.append(formation_panel(key, title, desc, pair))
    options.append('<option value="trial">试阵示例 · 双前锋</option>')
    panels.append(formation_panel("trial", "试阵示例 · 双前锋", "对手深守且两名前锋适配时，可在空槽准备 4-4-2。一人回接、一人攻击身后；若中路接连被打穿，回到熟练阵。", ["4-4-2", "4-4-2"]))
    next_game = snapshot.get("next", {})
    def field(obj, key):
        return escape(str(obj.get(key) or ""))
    next_text = " · ".join(filter(None, [field(next_game, k) for k in ("date", "venue", "opponent")]))
    aside = '<div class="board-notes">'
    if next_text:
        aside += '<h3>下场备战</h3><strong>' + next_text + '</strong><p>' + field(next_game, "note") + '</p>'
    if tactic.get("in_match"):
        aside += '<h3>临场观察点</h3><p>' + field(tactic, "in_match") + '</p>'
    return (
        '<section class="coaching-board"><h2>阵型与变阵</h2><p class="note">'
        + field(snapshot, "club") + ' · ' + field(snapshot, "day") + ' · Hermes 生涯记录</p>'
        + '<div class="board-controls" hidden><label>查看方案 <select data-slot-choice>'
        + "".join(options) + '</select></label><label>比赛阶段 <select data-phase-choice>'
        + '<option value="ip">有球</option><option value="oop">无球</option></select></label></div>'
        + '<div class="board-layout"><div>' + "".join(panels) + '</div>' + aside + '</div></div></section>'
    )
