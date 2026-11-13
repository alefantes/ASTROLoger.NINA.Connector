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
            length = int(self.headers.get("Content-Length", "0"))
            if not 0 < length <= MAX_BODY_BYTES:
                raise ValueError("invalid body length")
            event = json.loads(self.rfile.read(length))
            if not isinstance(event, dict):
                raise ValueError("expected a JSON object")
        except (ValueError, UnicodeDecodeError, json.JSONDecodeError) as exc:
            self.respond(400, {"error": str(exc)})
            return

        print("\nReceived N.I.N.A. event:", flush=True)
        print(json.dumps(event, ensure_ascii=False, indent=2), flush=True)
        self.respond(200, {"ok": True})

    def respond(self, status, body):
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
    print("Save an image in N.I.N.A. to see the event. Press Ctrl+C to stop.", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()
