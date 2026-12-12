// Keep the native result authoritative. Only attach short, explicit annotations from a
// corroborating title. Never use the report narrative to decide a score or promotion.
use regex::Regex;
use serde_json::{Value, json};
use std::sync::LazyLock;

static ROUND: LazyLock<Regex> = LazyLock::new(|| {
    Regex::new(r"第[0-9一二三四五六七八九十百]{1,4}轮|首轮|(?:1/[248]|1/16|四分之一|八分之一|十六分之一|半)?决赛|附加赛|资格赛").unwrap()
});
static PENALTIES: LazyLock<Regex> =
    LazyLock::new(|| Regex::new(r"点球(?:大战)?-?([0-9]{1,2})-([0-9]{1,2})(?:[^0-9]|$)").unwrap());

static OUTCOME: LazyLock<Regex> = LazyLock::new(|| {
    Regex::new(r"(?:[（(·，,]|点球(?:大战)?-?[0-9]{1,2}-[0-9]{1,2})(晋级|出局|夺冠)[）)。]*$")
        .unwrap()
});

fn compact(s: &str) -> String {
    s.chars()
        .filter(|c| !c.is_whitespace() && *c != '*')
        .map(|c| match c {
            '–' | '—' | ':' | '：' | '∶' => '-',
            _ => c,
        })
        .collect()
}

pub fn annotation(heading: &str, day: &str, competition: &str, score: &str) -> Value {
    let title = compact(heading);
    let name = compact(competition);
    let result = compact(score);
    if day.is_empty()
        || name.is_empty()
        || result.is_empty()
        || !title.starts_with('#')
        || !title.contains(day)
        || !title.contains(&result)
    {
        return Value::Null;
    }
    // Ignore text inside the team names, and don't infer a round from the fixture count.
    let context = title.replace(&result, " ");
    if !context.contains(&name) {
        return Value::Null;
    }
    let phase = ["联赛阶段", "小组赛"]
        .into_iter()
        .find(|s| context.contains(s));
    let round = ROUND.find(&context).map(|m| m.as_str());
    let penalties = PENALTIES
        .captures(&context)
        .and_then(|c| (c[1] != c[2]).then(|| format!("{}-{}", &c[1], &c[2])));
    let outcome = OUTCOME.captures(&context).map(|c| c[1].to_owned());
    if phase.is_none() && round.is_none() && penalties.is_none() && outcome.is_none() {
        return Value::Null;
    }
    json!({"phase":phase,"round":round,"penalties":penalties,"outcome":outcome})
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn stage_and_shootout_require_a_matching_report() {
        let read = |text| annotation(text, "2032-10-20", "欧冠联赛", "甲 1-1 乙");
        let a = read("# 2032-10-20 欧冠联赛阶段第 3 轮 · 甲 1–1 乙（客场）");
        assert_eq!(a["phase"], "联赛阶段");
        assert_eq!(a["round"], "第3轮");
        assert!(a["outcome"].is_null());
        let undecided = read("# 2032-10-20 欧冠联赛半决赛 甲 1-1 乙（暂未晋级）");
        assert_eq!(undecided["round"], "半决赛");
        assert!(undecided["outcome"].is_null());
        assert!(undecided["phase"].is_null());
        for wrong in [
            "# 2032-10-20 意甲联赛第3轮 甲 1-1 乙",
            "# 2032-10-20 欧冠联赛第3轮 乙 1-1 甲",
            "# 2032-10-21 欧冠联赛第3轮 甲 1-1 乙",
            "# 2032-10-20 欧冠联赛第3轮 甲 2-1 乙",
        ] {
            assert!(read(wrong).is_null());
        }
        let cup = annotation(
            "# 2031-01-15 国王杯第4轮 · 甲 2-2 乙（点球 3-4 出局）",
            "2031-01-15",
            "国王杯",
            "甲 2-2 乙",
        );
        assert_eq!(cup["penalties"], "3-4");
        assert_eq!(cup["outcome"], "出局");
        assert!(cup["phase"].is_null());
    }
}
