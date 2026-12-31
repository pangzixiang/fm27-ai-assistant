import React, { useEffect, useRef, useState } from "react";
import { Pause, Play, CalendarDays, History, ShieldCheck } from "lucide-react";
import { Panel, Link, Empty } from "./common";
import "./dispatch.css";

const labels = {
  queued: "已排队",
  waiting: "等待核对",
  sending: "正在分发",
  running: "执行中",
  blocked: "核对未通过",
  issue: "已报障",
  issue_pending: "待核实工单",
  maintenance: "维护",
  finished: "已存档",
  done: "已结束",
  pause: "暂停",
  resume: "恢复",
  recheck: "重新核对",
  accepted: "已接收",
};
const time = (at) =>
  at
    ? new Intl.DateTimeFormat("zh-CN", {
        month: "2-digit",
        day: "2-digit",
        hour: "2-digit",
        minute: "2-digit",
        second: "2-digit",
        hour12: false,
        timeZone: "Asia/Hong_Kong",
      }).format(new Date(at))
    : "尚无记录";
const terminal = (j) => !j || ["blocked", "done", "finished"].includes(j.phase);
export function Dispatch({ d, gamePending, onControlChange }) {
  const [data, set] = useState(d),
    [busy, setBusy] = useState(false),
    [error, fail] = useState(""),
    [notice, setNotice] = useState(null);
  const active = useRef(null);
  const { job, enabled, online, events } = data;
  const executing = ["running", "sending"].includes(job?.phase);
  const rechecking = job?.phase === "blocked" && enabled;
  const historical =
    job && !rechecking && (!online || (!enabled && !executing));
  const status = !job
    ? "尚未接入"
    : ["done", "finished"].includes(job.phase)
      ? labels[job.phase]
      : !enabled
        ? executing
          ? "本轮结束后暂停"
          : "自动续接已暂停"
        : !online
          ? "后台未更新"
          : rechecking
            ? "正在重新核对"
            : labels[job.phase];
  async function update(command) {
    if (!command && active.current) return;
    active.current?.abort();
    const controller = new AbortController();
    active.current = controller;
    if (command) {
      setBusy(true);
      setNotice(null);
    }
    try {
      const r = await fetch(command ? "./dispatch" : "./api?view=dispatch", {
        signal: controller.signal,
        ...(command
          ? {
              method: "POST",
              body: new URLSearchParams({
                revision: data.revision,
                action: data.action,
                csrf: data.csrf,
              }),
            }
          : {}),
      });
      if (
        r.redirected ||
        !r.headers.get("content-type")?.includes("application/json")
      )
        throw Error("登录已过期或服务不可用，请刷新。");
      const latest = await r.json();
      if (!r.ok) throw Error(latest.error || "请刷新核对。");
      if (active.current !== controller) return;
      set(latest);
      fail("");
      if (command) {
        onControlChange(latest.revision);
        setNotice({ revision: latest.revision, enabled: latest.enabled });
      }
    } catch (e) {
      if (e.name !== "AbortError")
        fail(
          command
            ? "操作结果需核对，请刷新后查看。" + e.message
            : "状态暂时无法更新，正在显示上次记录。",
        );
    } finally {
      if (active.current === controller) {
        active.current = null;
        if (command) setBusy(false);
      }
    }
  }
  useEffect(() => {
    function poll() {
      if (!document.hidden) update(false);
    }
    const timer = setInterval(poll, 5000);
    document.addEventListener("visibilitychange", poll);
    return () => {
      clearInterval(timer);
      document.removeEventListener("visibilitychange", poll);
      active.current?.abort();
    };
  }, []);
  return (
    <div className="dispatch">
      <Panel className="dispatchCurrent">
        <div className="dispatchControl">
          <div>
            <p className="dispatchScope">
              {job ? (
                <>
                  <span>
                    <CalendarDays size={16} /> 起始游戏日 {job.day}
                  </span>
                  <span>{job.club === "Unemployed" ? "自由身" : job.club}</span>
                  <span>任务 {job.id}</span>
                  {job.generation != null && (
                    <span>Hermes 第 {job.generation} 轮</span>
                  )}
                </>
              ) : (
                "生涯进度"
              )}
            </p>
            <h2 aria-live="polite">
              <i
                data-tone={
                  job?.phase === "blocked" || !online
                    ? "warn"
                    : enabled
                      ? "go"
                      : "off"
                }
              />
              {status}
            </h2>
            {historical && (
              <p className="dispatchClock">
                {job.phase === "blocked" ? "上次核对未通过" : "上次任务记录"}
                {job.updated && (
                  <time dateTime={job.updated}>{time(job.updated)}</time>
                )}
              </p>
            )}
            <p>
              {rechecking
                ? "已提交复核。后台将核对原会话和正式存档。"
                : job?.reason || "等待导入已核对的正式存档。"}
            </p>
          </div>
          {job && (!terminal(job) || enabled || data.action === "recheck") && (
            <button
              className={enabled ? "" : "primary"}
              disabled={busy || (!enabled && gamePending)}
              onClick={() => update(true)}
            >
              {enabled ? <Pause size={17} /> : <Play size={17} />}
              {busy
                ? "正在提交…"
                : enabled
                  ? "暂停续接"
                  : data.action === "recheck"
                    ? "核实后恢复"
                    : "恢复续接"}
            </button>
          )}
        </div>
        {!online && (
          <p className="dispatchWarning">
            分发服务尚未上报或已超过 90 秒没有更新。
          </p>
        )}
        {error && (
          <p className="dispatchWarning" role="alert">
            {error}
          </p>
        )}
        <span className="dispatchNotice" role="status">
          {!rechecking &&
            notice?.revision === data.revision &&
            notice?.enabled === enabled &&
            (enabled ? "已允许后台续接。" : "已暂停发放新回合。")}
        </span>
        <div className="dispatchRules">
          <ShieldCheck size={18} />
          <span>
            暂停后不再派发新任务，已接收的任务会收尾。手动进度以 Hermes
            原会话为准。恢复时先核对正式存档和原会话，再按
            <Link to="goals">执教目标</Link>继续。
          </span>
        </div>
      </Panel>
      <Panel
        title="续接记录"
        aside={
          <span className="dispatchClock">
            <History size={15} /> 服务心跳 {time(data.heartbeat)}
          </span>
        }
      >
        {events.length ? (
          <ol className="dispatchLog">
            {events.map((e, i) => (
              <li key={e.at + ":" + i}>
                <time dateTime={e.at}>{time(e.at)}</time>
                <strong data-kind={e.kind}>{labels[e.kind] || e.kind}</strong>
                <span>{e.reason}</span>
                <small>
                  {e.job && "任务 " + e.job}
                  {e.day && " · 起始日 " + e.day}
                </small>
              </li>
            ))}
          </ol>
        ) : (
          <Empty>尚无续接记录。</Empty>
        )}
      </Panel>
    </div>
  );
}
