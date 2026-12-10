"""Tiny HTTP request catcher: appends every request as one JSON line to the given file.

GET /_requests returns all recorded requests; DELETE /_requests clears them.
"""
import json
import sys
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

LOG = sys.argv[1] if len(sys.argv) > 1 else "/tmp/requests.jsonl"


class Handler(BaseHTTPRequestHandler):
    def _body(self):
        length = int(self.headers.get("Content-Length") or 0)
        return self.rfile.read(length).decode("utf-8", "replace") if length else ""

    def _reply(self, code=200, body=b"{}"):
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def _record(self):
        entry = {"t": time.time(), "method": self.command, "path": self.path, "body": self._body()}
        with open(LOG, "a", encoding="utf-8") as f:
            f.write(json.dumps(entry) + "\n")
        self._reply()

    def do_GET(self):
        if self.path == "/_requests":
            try:
                with open(LOG, encoding="utf-8") as f:
                    data = "[" + ",".join(line.strip() for line in f if line.strip()) + "]"
            except FileNotFoundError:
                data = "[]"
            return self._reply(body=data.encode())
        self._record()

    def do_DELETE(self):
        if self.path == "/_requests":
            open(LOG, "w").close()
            return self._reply()
        self._record()

    do_POST = do_PUT = _record

    def log_message(self, *args):
        pass


ThreadingHTTPServer(("0.0.0.0", 8000), Handler).serve_forever()
