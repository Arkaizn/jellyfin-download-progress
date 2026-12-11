"""Tiny HTTP request catcher: appends every request as one JSON line to the given file.

GET /_requests returns all recorded requests; DELETE /_requests clears them. Also on HTTPS :8443 when
test/stack/tls.sh made a certificate.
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


def serve_tls():
    """HTTPS on 8443 with the test CA's certificate (test/stack/tls.sh), for the plugin's HTTPS-only webhooks."""
    import os
    import ssl
    import threading
    if not os.path.exists("/tls/cert.pem"):
        return
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    ctx.load_cert_chain("/tls/cert.pem", "/tls/key.pem")
    httpd = ThreadingHTTPServer(("0.0.0.0", 8443), Handler)
    httpd.socket = ctx.wrap_socket(httpd.socket, server_side=True)
    threading.Thread(target=httpd.serve_forever, daemon=True).start()


serve_tls()
ThreadingHTTPServer(("0.0.0.0", 8000), Handler).serve_forever()
