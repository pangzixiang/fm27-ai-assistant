use crate::data::Params;
use serde_json::{Value, json};
use std::collections::{BTreeMap, HashMap};

fn text<'a>(v: &'a Value, k: &str) -> &'a str {
    v[k].as_str().unwrap_or("")
}

pub fn groups(rows: Vec<Value>) -> Vec<Vec<Value>> {
    let mut groups = Vec::<Vec<Value>>::new();
    let mut index = HashMap::new();
    for r in rows {
        let id = &r["body"]["operationId"];
        let key = if id.is_null() || id == "" {
            &r["id"]
        } else {
            id
        };
        let i = index
            .entry((r["branch"].clone(), key.clone()))
            .or_insert_with(|| {
                groups.push(Vec::new());
                groups.len() - 1
            });
        groups[*i].push(r)
    }
    // Input is sorted by UTC receipt time then id, including when a receipt
    // belongs to a proposal issued on an earlier page.
    groups.sort_by(|a, b| {
        let a = a.last().unwrap();
        let b = b.last().unwrap();
        (text(b, "at"), text(b, "id")).cmp(&(text(a, "at"), text(a, "id")))
    });
    groups
}

pub fn page(rows: Vec<Value>, params: &Params) -> Value {
    const SIZE: usize = 32;
    let mut counts = BTreeMap::new();
    let mut changes = BTreeMap::<(&str, &str), usize>::new();
    let mut selected = Vec::new();
    let term = params.q.trim().to_lowercase();
    let all = groups(rows);
    let mut total = 0;
    for group in &all {
        let first = &group[0];
        let b = &first["body"];
        let status = group.last().unwrap()["body"]["status"]
            .as_str()
            .filter(|s| !s.is_empty())
            .unwrap_or("Unverified");
        let tool = text(b, "tool");
        let has = |terms: &[&str]| {
            group.iter().any(|r| {
                terms
                    .iter()
                    .any(|term| text(&r["body"], "tool").contains(term))
            })
        };
        let include = match params.view.as_str() {
            "decisions" => group.iter().any(|r| {
                r["kind"] == "decision" || !text(&r["body"]["arguments"], "rationale").is_empty()
            }),
            "quality" => first["kind"] == "operation",
            "transfers" => has(&["transfer", "contract", "loan"]),
            "tactics" => has(&["tactic", "tweak", "substitution", "squad"]),
            _ => false,
        };
        if !include {
            continue;
        }
        if params.view == "tactics"
            && !b["minute"].is_null()
            && matches!(
                tool,
                "propose_match_substitution" | "propose_tactic_change" | "propose_match_tweak"
            )
        {
            *changes
                .entry((b["situation"].as_str().unwrap_or("比分未读回"), status))
                .or_default() += 1;
        }
        if params.view != "quality"
            || group.iter().any(|r| {
                !matches!(
                    text(&r["body"], "tool"),
                    "check_proposal" | "confirm_proposal" | "cancel_proposal"
                )
            })
        {
            *counts.entry(status).or_insert(0usize) += 1;
        }
        if !params.status.is_empty() && status != params.status {
            continue;
        }
        if !term.is_empty()
            && !group
                .iter()
                .any(|r| r.to_string().to_lowercase().contains(&term))
        {
            continue;
        }
        if total / SIZE == params.page.saturating_sub(1) {
            selected.push(group)
        }
        total += 1;
    }
    let changes: Vec<_> = changes
        .into_iter()
        .map(|((s, k), n)| json!([s, k, n]))
        .collect();
    json!({"items":selected,"counts":counts,"total":total,"changes":changes,"size":SIZE})
}

#[cfg(test)]
mod tests {
    use super::*;
    fn row(id: usize, branch: &str, tool: &str, status: &str) -> Value {
        json!({"id":id.to_string(),"at":format!("{id:04}"),"kind":"operation","branch":branch,
            "body":{"tool":tool,"operationId":"same","status":status}})
    }
    #[test]
    fn receipts_stay_with_their_branch_and_proposal() {
        let r = page(
            vec![
                row(1, "a", "propose_transfer", "Processing"),
                row(2, "b", "propose_transfer", "Rejected"),
                row(3, "a", "check_proposal", "Applied"),
            ],
            &Params {
                view: "transfers".into(),
                status: "Applied".into(),
                ..Params::default()
            },
        );
        assert_eq!(r["total"], 1);
        assert_eq!(r["items"][0].as_array().unwrap().len(), 2);
        assert_eq!(r["counts"]["Rejected"], 1);
    }
    #[test]
    fn pagination_keeps_complete_receipts() {
        let mut rows: Vec<_> = (1..=33)
            .map(|n| row(n, &n.to_string(), "propose_match_tweak", "Applied"))
            .collect();
        rows.push(row(34, "1", "check_proposal", "Applied"));
        let r = page(
            rows,
            &Params {
                view: "quality".into(),
                page: 2,
                ..Params::default()
            },
        );
        assert_eq!(r["total"], 33);
        assert_eq!(r["items"][0][0]["branch"], "2");
    }
}
