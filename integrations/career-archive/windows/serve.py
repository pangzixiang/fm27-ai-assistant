"""Windowless scheduled task entry point. Keep secrets out of arguments and subprocess environments."""

import os
import runpy
import sys
from pathlib import Path

folder = Path(__file__).resolve().parent
os.chdir(folder)
log = folder / "windows-mcp.log"
if log.exists() and log.stat().st_size > 2_000_000:
    log.replace(log.with_suffix(".previous"))
sys.stdout = sys.stderr = log.open("a", encoding="utf-8", buffering=1)
os.environ["ANONYMIZED_TELEMETRY"] = "false"
os.environ["UVICORN_PROXY_HEADERS"] = "false"
sys.argv = ["windows-mcp", "serve", "--config", str(folder / "server.toml")]
runpy.run_module("windows_mcp", run_name="__main__")
