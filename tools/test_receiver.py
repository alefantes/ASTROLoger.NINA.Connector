"""Local receiver for testing the N.I.N.A. plugin without ASTROLoger."""

import json
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer


EVENT_PATH = "/api/v1/plugins/nina/events"
MAX_BODY_BYTES = 1024 * 1024


class Handler(BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path == "/health":
            self.respond(200, {"ok": True})
        else:
            self.respond(404, {"error": "unknown path"})

    def do_POST(self):
        if self.path != EVENT_PATH:
            self.respond(404, {"error": "unknown path"})
            return

        try:
            event = json.loads(self.read_body())
            if not isinstance(event, dict):
                raise ValueError("expected a JSON object")
        except (ValueError, UnicodeDecodeError, json.JSONDecodeError) as exc:
            self.respond(400, {"error": str(exc)})
            return

        print("\nReceived N.I.N.A. event:", flush=True)
        print(json.dumps(event, ensure_ascii=False, indent=2), flush=True)
        self.respond(200, {"ok": True})

    def read_body(self):
        if "chunked" in self.headers.get("Transfer-Encoding", "").lower():
            chunks = []
            total = 0
            while True:
                header = self.rfile.readline(128)
                if not header or len(header) >= 128:
                    raise ValueError("invalid chunk header")
                size = int(header.split(b";", 1)[0].strip(), 16)
                if size == 0:
                    while True:
                        trailer = self.rfile.readline(8192)
                        if trailer in (b"\r\n", b"\n"):
                            break
                        if not trailer or len(trailer) >= 8192:
                            raise ValueError("invalid chunk trailer")
                    break
                total += size
                if total > MAX_BODY_BYTES:
                    raise ValueError("body too large")
                chunk = self.rfile.read(size)
                if len(chunk) != size or self.rfile.read(2) != b"\r\n":
                    raise ValueError("invalid chunk body")
                chunks.append(chunk)
            if total == 0:
                raise ValueError("empty body")
            return b"".join(chunks)

        length = int(self.headers.get("Content-Length", "0"))
        if not 0 < length <= MAX_BODY_BYTES:
            raise ValueError("invalid body length")
        return self.rfile.read(length)

    def respond(self, status, body):
        if status >= 400:
            print(f"Rejected {self.command} {self.path}: {status} {body}", flush=True)
        data = json.dumps(body).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, _format, *_args):
        pass


if __name__ == "__main__":
    server = ThreadingHTTPServer(("127.0.0.1", 8000), Handler)
    print(f"Listening on http://127.0.0.1:8000{EVENT_PATH}", flush=True)
    print("Prepare or start a sequence in N.I.N.A. to see session.status. Press Ctrl+C to stop.", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()
