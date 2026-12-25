#!/usr/bin/env python3
"""Direct, pinned Windows-MCP client. Never automatically retry a command."""

import argparse
import http.client
import ipaddress
import json
import os
import platform
import re
import socket
import ssl
import subprocess
import sys
import time
from pathlib import Path

VERSION = "2025-11-25"
PROCESS = re.compile(r"[1-9][0-9]{0,9}-[1-9][0-9]{0,18}")
SCREEN = (
    "screen-status",
    "screen-wake",
    "screen-black",
    "screen-stop",
    "screen-auto1",
    "screen-auto3",
    "screen-auto5",
    "screen-auto10",
)
SCREEN_STATE = re.compile(
    r"normal|changed|(?:black|other)(?:0|1|3|5|10)|waiting(?:1|3|5|10)"
)
HOST = "shawn"
PORT = 5729


def resolve():
    # Windows DNS can use the LAN name even when WSL gets a synthetic proxy address.
    if "microsoft" in platform.release().lower():
        output = subprocess.check_output(
            [
                "powershell.exe",
                "-NoProfile",
                "-NonInteractive",
                "-Command",
                f"([Net.Dns]::GetHostAddresses('{HOST}') | Where-Object AddressFamily -EQ InterNetwork).IPAddressToString",
            ],
            timeout=5,
            stdin=subprocess.DEVNULL,
            text=True,
        )
        results = output.split()
    elif os.environ.get("CREDENTIALS_DIRECTORY"):
        # systemd-resolved does not forward single-label questions on this host.
        import dns.resolver

        resolver = dns.resolver.Resolver(configure=False)
        resolver.nameservers = [os.environ["LAN_DNS"]]
        results = [str(rr) for rr in resolver.resolve(HOST + ".", "A", lifetime=3)]
    else:
        results = socket.gethostbyname_ex(HOST)[2]
    addresses = set(map(ipaddress.IPv4Address, results))
    networks = [
        ipaddress.ip_network(n)
        for n in ("192.168.0.0/16", "10.0.0.0/8", "172.16.0.0/12")
    ]
    if len(addresses) != 1 or not any(next(iter(addresses)) in net for net in networks):
        raise RuntimeError("Expected one LAN address for the game PC")
    return str(addresses.pop())


class DesktopConnection(http.client.HTTPSConnection):
    """Connect only to the resolved LAN address but verify the hostname and pinned certificate."""

    def __init__(self, address, tls):
        self.address = address
        self.tls = tls
        super().__init__(HOST, PORT, timeout=5, context=tls)

    def connect(self):
        sock = socket.create_connection((self.address, PORT), timeout=self.timeout)
        try:
            self.sock = self.tls.wrap_socket(sock, server_hostname=HOST)
        except BaseException:
            sock.close()
            raise


class PC:
    def __init__(self):
        folder = Path(
            os.environ.get("CREDENTIALS_DIRECTORY", Path.home() / ".config/winpc")
        )
        self.address = resolve()
        self.tls = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
        self.tls.load_verify_locations(cafile=str(folder / "server.pem"))
        self.tls.minimum_version = ssl.TLSVersion.TLSv1_2
        self.token = (folder / "token").read_text(encoding="ascii").strip()
        if not re.fullmatch("[a-f0-9]{64}", self.token):
            raise ValueError("Invalid client credential")
        self.conn = DesktopConnection(self.address, self.tls)
        self.seq = 0

    def rpc(self, method, params, timeout=5):
        self.seq += 1
        payload = {"jsonrpc": "2.0", "method": method, "params": params}
        notification = method.startswith("notifications/")
        if not notification:
            payload["id"] = self.seq
        headers = {
            "Authorization": "Bearer " + self.token,
            "MCP-Protocol-Version": VERSION,
            "Content-Type": "application/json",
            "Accept": "application/json, text/event-stream",
        }
        if self.conn.sock:
            self.conn.sock.settimeout(timeout)
        self.conn.request("POST", "/mcp", json.dumps(payload).encode(), headers)
        response = self.conn.getresponse()
        if response.status not in ((200, 202) if notification else (200,)):
            raise RuntimeError(f"Windows-MCP HTTP {response.status}")
        if response.getheader("Mcp-Session-Id"):
            raise RuntimeError("Expected stateless Windows-MCP")
        limit = 24 * 1024 * 1024
        raw = response.read(limit + 1)
        if len(raw) > limit:
            raise RuntimeError("Response too large")
        if notification:
            return
        if response.headers.get_content_type() == "text/event-stream":
            events = [
                json.loads(line[5:])
                for line in raw.splitlines()
                if line.startswith(b"data:") and line[5:].strip()
            ]
        else:
            events = [json.loads(raw)]
        matches = [
            m for m in events if m.get("jsonrpc") == "2.0" and m.get("id") == self.seq
        ]
        if (
            len(matches) != 1
            or "error" in matches[0]
            or not isinstance(matches[0].get("result"), dict)
        ):
            raise RuntimeError("Invalid or failed Windows-MCP response")
        return matches[0]["result"]

    def __enter__(self):
        reply = self.rpc(
            "initialize",
            {
                "protocolVersion": VERSION,
                "capabilities": {},
                "clientInfo": {"name": "winpc", "version": "1.0"},
            },
        )
        if (
            reply["protocolVersion"] != VERSION
            or reply["serverInfo"]["name"] != "windows-mcp"
        ):
            raise RuntimeError("Unexpected Windows-MCP identity")
        self.rpc("notifications/initialized", {})
        return self

    def __exit__(self, *args):
        self.conn.close()

    def call(self, name, arguments, timeout=40):
        result = self.rpc("tools/call", {"name": name, "arguments": arguments}, timeout)
        if result.get("isError"):
            raise RuntimeError(f"Windows-MCP {name} failed")
        return result["content"]

    def ps(self, command, timeout=30):
        parts = self.call(
            "PowerShell", {"command": command, "timeout": timeout}, timeout + 4
        )
        match = re.fullmatch(
            r"Response: (.*)\r?\nStatus Code: 0", parts[0]["text"], re.DOTALL
        )
        if not match or len(parts) != 1:
            raise RuntimeError("PowerShell did not confirm success")
        return match[1].strip()

    def game(self, action, expires, target=""):
        if action in ("exit", "startup") or action in SCREEN:
            if not PROCESS.fullmatch(target):
                raise ValueError("Invalid game process")
        elif action not in ("status", "start", "power-check", "shutdown") or target:
            raise ValueError("Unsupported game request")
        if type(expires) is not int or not time.time() <= expires <= time.time() + 30:
            raise ValueError("Expired request")
        if action in SCREEN:
            command = (
                r'$ErrorActionPreference = "Stop"; '
                r'[void][Reflection.Assembly]::LoadFrom("$env:LOCALAPPDATA\Windows-MCP\FmScreen.exe"); '
                f"[FmScreen]::Request('{action[7:]}','{target}',{expires})"
            )
            reply = self.ps(command, 8)
            if not SCREEN_STATE.fullmatch(reply):
                raise RuntimeError("Invalid screen status")
            return reply
        command = (
            r'& "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" '
            r"-NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned "
            r'-File "$env:LOCALAPPDATA\Windows-MCP\fm27-game.ps1" '
            f"-Action {action} -Expires {expires}"
            + (f" -Target {target}" if target else "")
            + "; exit $LASTEXITCODE"
        )
        reply = self.ps(command, 8)
        if action == "status":
            if reply not in ("off", "busy", "signedout") and not PROCESS.fullmatch(
                reply
            ):
                raise RuntimeError("Invalid FM27 status")
        elif action == "startup":
            if not re.fullmatch(
                r"unknown|changed|activation|unsupported-[1-9][0-9]{0,9}", reply
            ):
                raise RuntimeError("Invalid FM27 startup status")
        elif reply != ("ready" if action == "power-check" else "sent"):
            raise RuntimeError("Desktop changed or request rejected")
        return reply


LIVE = "/run/fm27-live/control.sock"
DASHBOARD = "/run/fm27-career-relay/windows.sock"
HERMES = "/var/lib/server-maintain/hermes/fm27-windows.sock"


def parse_request(path, data):
    # The socket path, not a caller field, determines the allowed actions.
    match = re.fullmatch(
        r"(status|start|startup|exit|power-check|shutdown|screen-[a-z0-9]{4,6})(?: ([0-9-]{3,30}))? ([1-9][0-9]{9})\n",
        data,
    )
    if not match:
        raise ValueError("Bad request")
    action, target, expires = match.groups()
    allowed = {
        DASHBOARD: ("status", "start", "startup", "exit", *SCREEN),
        HERMES: ("status", "start", "power-check", "shutdown"),
    }
    if action not in allowed.get(path, ()):
        raise ValueError("Not available on this socket")
    targeted = action in ("exit", "startup") or action in SCREEN
    if (targeted and not PROCESS.fullmatch(target or "")) or (not targeted and target):
        raise ValueError("Invalid target")
    if not time.time() <= int(expires) <= time.time() + 30:
        raise ValueError("Stale request")
    return action, int(expires), target or ""


def live_request(path, data):
    # A different socket from both desktop control and Hermes. Never accept
    # a window, media URL, command line, or path from the caller.
    m = re.fullmatch(
        r"(hd|low|full|smooth|keep|stop|check) ([0-9-]{3,30}) ([a-f0-9]{32}) ([1-9][0-9]{9})\n", data
    )
    if path != LIVE or not m or not PROCESS.fullmatch(m[2]):
        raise ValueError("Bad viewing request")
    action, target, viewer, expires = m.groups()
    if not time.time() <= int(expires) <= time.time() + 30:
        raise ValueError("Stale viewing request")
    command = (
        r'$ErrorActionPreference = "Stop"; '
        r'[void][Reflection.Assembly]::LoadFrom("$env:LOCALAPPDATA\FM27-Live\FmLive.exe"); '
        f"[FmLive]::Request('{action}','{target}','{viewer}',{expires})"
    )
    with PC() as pc:
        result = pc.ps(command, 13)
    allowed = ("ok", "invalid", "gone", "unavailable", "busy")
    if action in ("hd", "low", "full", "smooth"):
        allowed += ("no-frames",)
    if action == "check":
        allowed += ("locked", "desktop", "minimized", "background")
    if result not in allowed:
        raise RuntimeError("Unexpected viewing response")
    return result


def bridge():
    # Socket-activated with one request per process. Never deserialize shell input.
    try:
        with socket.fromfd(0, socket.AF_UNIX, socket.SOCK_STREAM) as stream:
            path = stream.getsockname()
        if path == LIVE:
            receipt = live_request(path, sys.stdin.buffer.readline(96).decode("ascii"))
        else:
            action, expires, target = parse_request(
                path, sys.stdin.buffer.readline(64).decode("ascii")
            )
            with PC() as pc:
                receipt = pc.game(action, expires, target)
    except Exception as exc:  # noqa: BLE001 - do not leak PowerShell responses into systemd
        print(type(exc).__name__, file=sys.stderr)
        receipt = "error"
    print(receipt, flush=True)


def main():
    if sys.argv[1:] == ["bridge"] and "CREDENTIALS_DIRECTORY" in os.environ:
        return bridge()
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    for action in ("tools", "status", "start", "power-check"):
        commands.add_parser(action)
    commands.add_parser("shutdown").add_argument(
        "--confirm", action="store_true", required=True
    )
    ps = commands.add_parser("ps")
    ps.add_argument("command", help="PowerShell command or - for stdin")
    call = commands.add_parser("call")
    call.add_argument("name")
    call.add_argument("arguments", nargs="?", default="{}")
    args = parser.parse_args()
    with PC() as pc:
        if args.action == "tools":
            print(*[t["name"] for t in pc.rpc("tools/list", {})["tools"]], sep="\n")
        elif args.action == "call":
            print(
                json.dumps(
                    pc.call(args.name, json.loads(args.arguments)), ensure_ascii=False
                )
            )
        elif args.action == "ps":
            print(pc.ps(sys.stdin.read() if args.command == "-" else args.command))
        else:
            print(pc.game(args.action, int(time.time()) + 15))


if __name__ == "__main__":
    main()
