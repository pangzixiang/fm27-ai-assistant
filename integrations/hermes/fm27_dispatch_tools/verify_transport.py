"""Run only in a disposable Hermes container with no network or data mounts."""

import asyncio
import json
import os
import shutil
import socket
import sqlite3
import subprocess
import sys
import time
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock

HOME = Path("/opt/data/profiles/fm27")
RPC = "plugin.fm27_dispatch_tools.check_connection"
SERVER = """
import json
from pathlib import Path
from mcp.server.mcpserver import Context, MCPServer
from mcp.types import ToolAnnotations

mcp = MCPServer('FM27 transport fixture')
read_only = ToolAnnotations(read_only_hint=True)
policies = {}

@mcp.tool(annotations=read_only)
def get_status(ctx: Context) -> str:
    key = ctx.request_context.request.headers['mcp-session-id']
    scope, revision = policies.get(key, (None, 0))
    return json.dumps(dict(
        stateEpoch='game', saveBranchKey='career', currentDate='2035-10-17', clubName='Club',
        gameplayPaused=False, blockingIssueId=None, busyTool=None, activeProposalId=None,
        policyScope='mcp_session', policyRevision=revision, requestScope=scope,
        autonomyPolicy='full_auto' if scope else 'assisted', directActionsEnabled=bool(scope),
        autoCheckpointBeforeMatch=False,
    ))

@mcp.tool(annotations=read_only)
def get_game_flow_state() -> str:
    return json.dumps(dict(stage='Conversation', activeConversationType='PressConference',
                           isSaving=False, isProcessing=False, activeDialog=None))

@mcp.tool(annotations=read_only)
def get_active_conversation() -> str:
    return json.dumps(dict(isActive=True, conversationKey='question', options=['answer']))

@mcp.tool()
def set_autonomy_policy(ctx: Context, request_scope: str, policy: str = 'full_auto',
                        auto_checkpoint_before_match: bool = False) -> str:
    key = ctx.request_context.request.headers['mcp-session-id']
    assert policy == 'full_auto' and not auto_checkpoint_before_match
    with Path('/tmp/policies').open('a') as log:
        print(request_scope, file=log)
    revision = policies.get(key, (None, 0))[1] + 1
    policies[key] = request_scope, revision
    return json.dumps(dict(policyScope='mcp_session', policyRevision=revision,
                           requestScope=request_scope, policy=policy,
                           autoCheckpointBeforeMatch=False))

mcp.run(transport='streamable-http', host='127.0.0.1', port=5728, stateless_http=False)
"""


def start():
    proc = subprocess.Popen([sys.executable, "-c", SERVER], stdout=subprocess.DEVNULL)
    for _ in range(160):
        assert proc.poll() is None
        try:
            with socket.create_connection(("127.0.0.1", 5728), 0.1):
                return proc
        except OSError:
            time.sleep(0.1)
    proc.kill()
    proc.wait(5)
    raise TimeoutError("fixture did not start")


def verify_double_disconnect(server, disconnect):
    """Exercise the registered handlers, including Hermes' one retry for reads."""
    from tools.registry import registry

    def call(name, **args):
        entry = registry.get_entry("mcp__fm27__" + name)
        assert entry is not None
        reply = json.loads(entry.handler(args))
        assert "result" in reply and "error" not in reply, reply
        return json.loads(reply["result"])

    scope = "a" * 32

    def grant(revision):
        receipt = call(
            "set_autonomy_policy",
            policy="full_auto",
            request_scope=scope,
            auto_checkpoint_before_match=False,
        )
        assert receipt == {
            "policyScope": "mcp_session",
            "requestScope": scope,
            "policyRevision": revision,
            "policy": "full_auto",
            "autoCheckpointBeforeMatch": False,
        }

    # The preflight test left one grant on this connection. Establish and
    # independently verify the current round before allowing any recovery.
    grant(2)
    original = call("get_status")
    assert original["requestScope"] == scope and original["policyRevision"] == 2
    assert (
        original["autonomyPolicy"] == "full_auto" and original["directActionsEnabled"]
    )
    assert original["autoCheckpointBeforeMatch"] is False
    assert not any(
        original[key]
        for key in ("gameplayPaused", "blockingIssueId", "busyTool", "activeProposalId")
    )
    flow = call("get_game_flow_state")
    target = call("get_active_conversation")
    assert flow["stage"] == "Conversation" and target["isActive"]
    fresh = dict(
        original,
        autonomyPolicy="assisted",
        directActionsEnabled=False,
        requestScope=None,
        policyRevision=0,
    )

    # Simulate a transport loss during a question and another just before
    # the first independent readback. Only the fixture transport restarts.
    first = server.session
    disconnect()
    assert call("get_active_conversation") == target
    assert server.session is not None and server.session is not first
    status = call("get_status")
    for attempt in range(2):
        assert status == fresh
        session = server.session
        assert call("get_game_flow_state") == flow
        assert call("get_active_conversation") == target
        assert server.session is session
        grant(1)
        assert server.session is session
        if attempt == 0:
            disconnect()
        status = call("get_status")
        if attempt == 0:
            assert server.session is not None and server.session is not session
        else:
            assert server.session is session

    assert status == dict(original, policyRevision=1)
    assert call("get_game_flow_state") == flow
    assert call("get_active_conversation") == target
    assert server.session is session
    assert (
        Path("/tmp/policies").read_text().splitlines() == ["old", "new"] + [scope] * 3
    )
    print(
        "Two handler reconnects, no inherited grant, two explicit recoveries verified"
    )


def verify():
    from gateway.run import _profile_runtime_scope
    from gateway.session_plugin_rpc import call_plugin_rpc, resolve_plugin_rpc
    from hermes_cli.plugins import discover_plugins
    from tools.mcp import manager, models, runtime

    home = HOME
    plugin = home / "plugins" / "fm27_dispatch_tools"
    plugin.mkdir(parents=True, exist_ok=False)
    for name in ("__init__.py", "plugin.yaml"):
        shutil.copyfile(Path(__file__).with_name(name), plugin / name)
    (home / "config.yaml").write_text(
        "plugins:\n  enabled: [fm27_dispatch_tools]\n"
        "mcp_servers:\n  fm27:\n    url: http://127.0.0.1:5728/mcp\n"
        "    protocol: handshake\n    lazy: false\n    keepalive_interval: 600\n"
    )
    with sqlite3.connect(home / "state.db") as db:
        db.executescript("""
            CREATE TABLE sessions(id,chat_id,source,created_source,ended_at,end_reason,archived);
            INSERT INTO sessions VALUES('prev','owner','local','desktop',1,'session_reset',0);
            INSERT INTO sessions VALUES('turn','owner','gui','desktop',2,'ws_orphan_reap',0);
            CREATE TABLE state_meta(key PRIMARY KEY,value);
            INSERT INTO state_meta VALUES ('gateway.local_policy.v1:owner',
                '{"session_id":"owner","entry":{"session_id":"turn","suspended":false}}');
            CREATE TABLE session_admissions(seq,target_session_id,status,outcome);
            INSERT INTO session_admissions VALUES(10,'owner','terminal','completed');
        """)
    connection = SimpleNamespace(
        authority=SimpleNamespace(authorize=Mock()), actor=object()
    )
    ref = SimpleNamespace(session_id="owner")

    async def check(repair):
        handler = await resolve_plugin_rpc(connection, RPC)
        assert handler is not None
        params = {"session_id": "owner", "repair": repair, "source": 10}
        return await call_plugin_rpc(connection, ref, RPC, handler, params)

    with _profile_runtime_scope(home):
        discover_plugins()
        scope = models._mcp_registry_scope()
        assert scope
        proc = start()
        try:
            manager.discover_mcp_tools()
            (server,) = runtime.live_mcp_servers_in_scope(["fm27"], scope)
            store = models.get_runtime_store()

            def call(name, **args):
                result = asyncio.run_coroutine_threadsafe(
                    server.session.call_tool(name, args), store.loop
                ).result(8)
                assert not result.is_error
                reply = json.loads(result.content[0].text)
                return reply["requestScope"] or reply["autonomyPolicy"]

            def disconnect():
                nonlocal proc
                previous = server.session
                proc.kill()
                proc.wait(5)
                proc = start()
                assert server.session is previous and server._ready.is_set()

            assert asyncio.run(check(False)) == "ready"
            with sqlite3.connect(home / "state.db") as db:
                assert db.execute(
                    "SELECT ended_at,end_reason FROM sessions WHERE id='turn'"
                ).fetchone() == (2, "ws_orphan_reap")
                db.execute(
                    "UPDATE sessions SET end_reason='session_reset' WHERE id='turn'"
                )
            assert asyncio.run(check(True)) == "waiting"
            with sqlite3.connect(home / "state.db") as db:
                db.execute(
                    "INSERT INTO sessions VALUES('next','owner','local','desktop',NULL,NULL,0)"
                )
                db.execute(
                    "UPDATE state_meta SET value=json_set(value,'$.entry.session_id','next')"
                )
            assert asyncio.run(check(False)) == "ready"
            print(
                "Reaped viewer verified read-only, retired target refused, reset target ready"
            )
            assert call("set_autonomy_policy", request_scope="old") == "old"
            assert call("get_status") == "old"
            original = server.session
            disconnect()
            # The game has forgotten our ID. The catalogue still looks healthy.
            assert "mcp__fm27__set_autonomy_policy" in server._registered_tool_names
            assert asyncio.run(check(False)) == "waiting"
            assert server.session is original and not server._reconnect_event.is_set()
            assert asyncio.run(check(True)) == "reconnecting"
            for _ in range(200):
                if (
                    server.session is not None
                    and server.session is not original
                    and server._ready.is_set()
                ):
                    break
                time.sleep(0.1)
            assert server.session is not original
            assert asyncio.run(check(False)) == "ready"
            assert call("get_status") == "assisted"
            assert call("set_autonomy_policy", request_scope="new") == "new"
            assert call("get_status") == "new"
            assert Path("/tmp/policies").read_text().splitlines() == ["old", "new"]
            print(
                "Stale session detected, probe passive, handshake renewed, no write replay"
            )
            verify_double_disconnect(server, disconnect)
        finally:
            runtime.shutdown_mcp_servers(scope=scope)
            proc.kill()
            proc.wait(5)


if __name__ == "__main__":
    if set(os.listdir("/sys/class/net")) != {"lo"} or HOME.exists():
        raise SystemExit("Use a clean, network-isolated Hermes container")
    verify()
