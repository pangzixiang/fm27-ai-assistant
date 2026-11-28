#!/usr/bin/env python3
"""Live verification client for the FM27 AI Assistant plugin HTTP bridge (127.0.0.1:5727)."""

import argparse
import json
import sys
import time
import urllib.error
import urllib.request


def request_json(base_url: str, path: str, method: str = "GET", payload: dict | None = None, timeout: int = 45) -> dict:
    url = base_url.rstrip("/") + path
    data = json.dumps(payload).encode("utf-8") if payload is not None else None
    headers = {"Content-Type": "application/json"} if data is not None else {}
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return json.loads(resp.read().decode("utf-8"))


def main() -> int:
    parser = argparse.ArgumentParser(description="Verify running FM27 AI Assistant plugin + DGX integration.")
    parser.add_argument("--base-url", default="http://127.0.0.1:5727")
    parser.add_argument("--open-ui", action="store_true", help="Open the native in-game UI drawer")
    parser.add_argument("--test-llm", action="store_true", help="Run live DGX /models connectivity check via plugin")
    parser.add_argument("--chat", default="", help="Send a live prompt through FM27 plugin -> DGX and measure latency")
    parser.add_argument("--wait-seconds", type=int, default=0, help="Wait up to N seconds for bridge to come online")
    args = parser.parse_args()

    deadline = time.time() + max(0, args.wait_seconds)
    health = None
    while True:
        try:
            health = request_json(args.base_url, "/health", timeout=10)
            break
        except Exception as exc:
            if time.time() >= deadline:
                print(f"ERROR: Could not reach {args.base_url}/health: {exc}", file=sys.stderr)
                return 2
            time.sleep(2)

    print("=== /health ===")
    print(json.dumps(health, ensure_ascii=False, indent=2))

    snapshot = request_json(args.base_url, "/snapshot", timeout=15)
    print("=== /snapshot summary ===")
    summary = {
        "save": snapshot.get("save"),
        "currentDate": snapshot.get("currentDate"),
        "continueFlowState": snapshot.get("continueFlowState"),
        "duringMatch": snapshot.get("match", {}).get("isDuringMatch"),
        "tacticName": snapshot.get("tactic", {}).get("tacticName"),
        "squadCount": len(snapshot.get("squad", [])),
        "availableTweaks": [t.get("tweakId") for t in snapshot.get("match", {}).get("availableTeamTweaks", [])],
        "activeTweaks": snapshot.get("match", {}).get("activeTeamTweaks", []),
        "pendingTweaks": snapshot.get("match", {}).get("pendingTeamTweaks", []),
    }
    print(json.dumps(summary, ensure_ascii=False, indent=2))

    if args.open_ui:
        ui_res = request_json(args.base_url, "/ui/open", method="POST", payload={})
        print("=== /ui/open ===")
        print(json.dumps(ui_res, ensure_ascii=False, indent=2))

    if args.test_llm:
        llm_res = request_json(args.base_url, "/llm/test", timeout=20)
        print("=== /llm/test ===")
        print(json.dumps(llm_res, ensure_ascii=False, indent=2))

    if args.chat:
        t0 = time.monotonic()
        chat_res = request_json(
            args.base_url,
            "/chat",
            method="POST",
            payload={"userMessage": args.chat, "topicHint": "auto"},
            timeout=60,
        )
        elapsed_ms = int((time.monotonic() - t0) * 1000)
        print(f"=== /chat (wall={elapsed_ms}ms, pluginLatency={chat_res.get('latencyMs')}ms) ===")
        print(json.dumps(chat_res, ensure_ascii=False, indent=2))

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
