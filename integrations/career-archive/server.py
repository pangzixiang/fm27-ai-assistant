import hmac
import os
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

import goals
from archive import connect, initialize
from views import render

ROOT = Path(__file__).parent
DATABASE = os.environ.get("ARCHIVE_DB", "/data/career.sqlite")
OWNER = os.environ["ARCHIVE_OWNER"].strip().casefold()
GATEWAY = os.environ["ARCHIVE_GATEWAY_TOKEN"]
if not OWNER or len(GATEWAY) < 32:
    raise RuntimeError("Set archive owner and gateway credential")


def goal_token(base):
    return hmac.digest(
        GATEWAY.encode(), ("archive/goal-edit/" + base).encode(), "sha256"
    ).hex()


class Handler(BaseHTTPRequestHandler):
    def setup(self):
        super().setup()
        self.connection.settimeout(15)

    def reply(self, status, body=b"", mime="text/plain; charset=utf-8"):
        self.send_response(status)
        self.send_header("Content-Type", mime)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "private, no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header(
            "Content-Security-Policy",
            "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'",
        )
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def owner(self):
        trusted = hmac.compare_digest(
            self.headers.get("X-Archive-Gateway", "").encode(), GATEWAY.encode()
        )
        return (
            trusted
            and self.headers.get("X-Authenticated-Email", "").strip().casefold()
            == OWNER
        )

    def do_GET(self):
        u = urlsplit(self.path)
        if not self.owner():
            return self.reply(403)
        if u.path == "/archive.js":
            return self.reply(
                200,
                (ROOT / "archive.js").read_bytes(),
                "text/javascript; charset=utf-8",
            )
        if u.path == "/archive.css":
            return self.reply(
                200, (ROOT / "archive.css").read_bytes(), "text/css; charset=utf-8"
            )
        if u.path != "/":
            return self.reply(404)
        p = {k: v[0] for k, v in parse_qs(u.query, max_num_fields=20).items()}
        with connect(DATABASE) as db:
            db.execute("BEGIN")
            if p.get("view") == "goals":
                row = goals.current(db)
                p["_csrf"] = goal_token(goals.revision(row[0])) if row else ""
            page = render(db, p)
        self.reply(200, page.encode(), "text/html; charset=utf-8")

    def do_POST(self):
        if self.path != "/goals":
            return self.reply(404)
        if not self.owner():
            return self.reply(403)
        if self.headers.get_content_type() != "application/x-www-form-urlencoded":
            return self.reply(415)
        try:
            size = int(self.headers.get("Content-Length", "0"))
            if not 0 < size <= goals.LIMIT * 3 + 512:
                return self.reply(413)
            fields = parse_qs(
                self.rfile.read(size).decode(),
                keep_blank_values=True,
                max_num_fields=3,
                strict_parsing=True,
            )
            if set(fields) != {"base", "csrf", "content"} or any(
                len(v) != 1 for v in fields.values()
            ):
                return self.reply(400)
            base, token = fields["base"][0], fields["csrf"][0]
            if len(base) != 64 or not hmac.compare_digest(
                token.encode(), goal_token(base).encode()
            ):
                return self.reply(403)
            with connect(DATABASE) as db:
                goals.submit(db, base, fields["content"][0])
        except ValueError as exc:
            return self.reply(400, str(exc).encode())
        except RuntimeError as exc:
            return self.reply(409, str(exc).encode())
        self.send_response(303)
        self.send_header("Location", "./?view=goals")
        self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", "0")
        self.end_headers()

    do_HEAD = do_GET


if __name__ == "__main__":
    initialize(DATABASE)
    ThreadingHTTPServer(("0.0.0.0", 8080), Handler).serve_forever()
