"""Serves a published page on this computer only, compressed as a web host would, and prints what it posts to /result.

    python scripts/serve.py <publish>/wwwroot [port]
"""
import http.server
import os
import sys
import time

root = os.path.abspath(sys.argv[1])
port = int(sys.argv[2]) if len(sys.argv) > 2 else 8391
types = {".wasm": "application/wasm", ".js": "text/javascript", ".html": "text/html; charset=utf-8",
         ".json": "application/json", ".css": "text/css"}


class Handler(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    sent = 0

    def do_GET(self):
        name = self.path.split("?")[0].lstrip("/") or "index.html"
        if name == "later":
            time.sleep(4)   # HultUI has drawn by then.
        path = os.path.abspath(os.path.join(root, name))
        if not path.startswith(root + os.sep) or not os.path.isfile(path):
            self.send_response(404)
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        brotli = os.path.isfile(path + ".br") and "br" in self.headers.get("Accept-Encoding", "")
        with open(path + ".br" if brotli else path, "rb") as file:
            body = file.read()
        Handler.sent += len(body)
        self.send_response(200)
        self.send_header("Content-Type", types.get(os.path.splitext(name)[1], "application/octet-stream"))
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-cache")
        if brotli:
            self.send_header("Content-Encoding", "br")
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", "0"))).decode("utf-8")
        print(f"RESULT sent={Handler.sent} {body}", flush=True)
        Handler.sent = 0
        self.send_response(204)
        self.end_headers()

    def log_message(self, *args):
        pass


print(f"http://localhost:{port}/ serves {root}", flush=True)
http.server.ThreadingHTTPServer(("127.0.0.1", port), Handler).serve_forever()
