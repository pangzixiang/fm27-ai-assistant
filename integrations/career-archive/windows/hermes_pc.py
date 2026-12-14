"""Narrow stdio tools for the game owner's Hermes profile. No remote shell or token."""

import re
import socket
import time

from mcp.server.mcpserver import MCPServer

server = MCPServer(
    "gamepc",
    instructions="Only use for the player's explicit game PC requests. Never shut down during an automatic career round.",
)
SOCKET = "/opt/data/fm27-windows.sock"


def send(action):
    with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as conn:
        conn.settimeout(20)
        conn.connect(SOCKET)
        conn.sendall(f"{action} {int(time.time()) + 15}\n".encode("ascii"))
        with conn.makefile("rb") as stream:
            raw = stream.readline(64)
    if not raw.endswith(b"\n") or raw == b"error\n":
        raise RuntimeError(
            "Game PC unavailable, busy, or result unknown. Check status, do not repeat."
        )
    return raw[:-1].decode("ascii")


@server.tool()
def game_pc_status() -> str:
    """Check the signed-in Windows desktop and Steam FM27 process without launching anything."""
    result = send("status")
    if result == "off":
        return "Windows online. FM27 is not running."
    if re.fullmatch("[1-9][0-9]{0,9}-[1-9][0-9]{0,18}", result):
        return "Windows online. FM27 running. Check the game MCP for readiness."
    return "Desktop or game is not ready."


@server.tool()
def start_fm27() -> str:
    """On explicit request, launch FM27 via Steam. No save load or auto-resume. Wait for the FM27 MCP and check status."""
    if send("start") != "sent":
        raise RuntimeError("Launch not confirmed. Read game_pc_status.")
    return "Steam launch requested. Verify with game_pc_status and FM27 get_status."


@server.tool()
def shutdown_game_pc(confirm: bool = False) -> str:
    """Default is preflight ONLY. Use confirm=true only when player explicitly requests powering off Shawn now, after normal game exit. Never force-close apps."""
    if not confirm:
        if send("power-check") != "ready":
            raise RuntimeError("Power preflight failed.")
        return "Shutdown preflight passed. No shutdown issued."
    if send("shutdown") != "sent":
        raise RuntimeError("Power request unknown. Do not retry.")
    return "Shutdown requested. Completion not yet verified."


if __name__ == "__main__":
    server.run()
