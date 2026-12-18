#!/usr/bin/env python3
"""Run an extracted package in temporary state without installing a service."""

import http.cookiejar
import json
from pathlib import Path
import secrets
import socket
import subprocess
import sys
import tempfile
import time
import urllib.request


def unused_ports():
    with socket.socket() as game, socket.socket() as health, socket.socket() as admin:
        for listener in (game, health, admin):
            listener.bind(("127.0.0.1", 0))
        return tuple(listener.getsockname()[1] for listener in (game, health, admin))


def wait_for_http(url, process, log_path):
    for _ in range(100):
        if process.poll() is not None:
            raise RuntimeError(log_path.read_text())
        try:
            with urllib.request.urlopen(url, timeout=2) as response:
                return response.read()
        except OSError:
            time.sleep(0.1)
    raise RuntimeError(f"Listener did not become ready: {url}\n{log_path.read_text()}")


def smoke(payload):
    game, health, admin = unused_ports()
    password = secrets.token_hex(24)
    with tempfile.TemporaryDirectory(prefix="opentw-installer-smoke-") as directory:
        state = Path(directory)
        config = state / "opentw.env"
        config.touch(mode=0o600)
        config.write_text(
            f"OPENTW_PORT={game}\nOPENTW_HEALTH_PORT={health}\nOPENTW_ADMIN_PORT={admin}\n"
            f"OPENTW_ADMIN_PASSWORD={password}\nOPENTW_ADMIN_BIND_ADDRESS=127.0.0.1\n"
            "OPENTW_SHUTDOWN_DELAY_SECONDS=0\n",
            encoding="ascii",
        )
        log_path = state / "server.log"
        with log_path.open("w") as log, subprocess.Popen(
            [str(payload / "start-server.sh"), str(config), directory],
            cwd=directory,
            stdout=log,
            stderr=subprocess.STDOUT,
        ) as process:
            try:
                health_url = f"http://127.0.0.1:{health}/healthz"
                assert json.loads(wait_for_http(health_url, process, log_path))["status"] == "ok"
                base = f"http://127.0.0.1:{admin}"
                markup = wait_for_http(base, process, log_path)
                assert b'OpenTW Admin' in markup and b'class="brand-emblem"' in markup
                browser = urllib.request.build_opener(
                    urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar())
                )
                request = urllib.request.Request(
                    base + "/admin/auth/login",
                    json.dumps({"userName": "admin", "password": password}).encode("ascii"),
                    {"Content-Type": "application/json"},
                )
                with browser.open(request, timeout=5) as response:
                    assert json.load(response)["authenticated"]
                with browser.open(base + "/admin/api/games", timeout=5) as response:
                    assert response.status == 200 and response.read()
                with browser.open(base + "/assets/opentw-warp-icon.png", timeout=5) as response:
                    assert response.read(8) == b"\x89PNG\r\n\x1a\n"
                with socket.create_connection(("127.0.0.1", game), timeout=5) as client:
                    assert client.recv(1024)
            finally:
                if process.poll() is None:
                    process.terminate()
                    try:
                        process.wait(timeout=15)
                    except subprocess.TimeoutExpired:
                        process.kill()
                        process.wait()
            assert process.returncode == 0, log_path.read_text()
        assert (state / "state.json").exists(), "graceful shutdown did not persist state"
    print("PASS extracted payload: game listener, health, authenticated admin, branding, and state save")


if __name__ == "__main__":
    smoke(Path(sys.argv[1]).resolve())
