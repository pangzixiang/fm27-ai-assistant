import hmac
import os
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

from archive import connect, initialize
from views import render

ROOT = Path(__file__).parent
DATABASE = os.environ.get("ARCHIVE_DB", "/data/career.sqlite")
OWNER = os.environ["ARCHIVE_OWNER"].strip().casefold()
GATEWAY = os.environ["ARCHIVE_GATEWAY_TOKEN"]
if not OWNER or len(GATEWAY) < 32:
    raise RuntimeError("Set archive owner and gateway credential")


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

    def do_GET(self):
        u = urlsplit(self.path)
        trusted = hmac.compare_digest(
            self.headers.get("X-Archive-Gateway", "").encode(), GATEWAY.encode()
        )
        if (
            not trusted
            or self.headers.get("X-Authenticated-Email", "").strip().casefold() != OWNER
        ):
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
            page = render(db, p)
        self.reply(200, page.encode(), "text/html; charset=utf-8")

    do_HEAD = do_GET


if __name__ == "__main__":
    initialize(DATABASE)
    ThreadingHTTPServer(("0.0.0.0", 8080), Handler).serve_forever()
