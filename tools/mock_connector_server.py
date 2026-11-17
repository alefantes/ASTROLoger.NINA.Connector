"""Serve sample N.I.N.A. connector snapshots on localhost and local IPv4 addresses."""

import argparse
import errno
import ipaddress
import json
import re
import socket
import subprocess
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlsplit


SESSION_PATH = "/api/v1/session/current"
IMAGE_PATH = "/api/v1/image/latest"
EQUIPMENT_PATH = "/api/v1/equipment"
EQUIPMENT_CURRENT_PATH = "/api/v1/equipment/current"


def session(name, count):
    return {
        "sequence_type": "simple",
        "is_running": False,
        "session_name": name,
        "object_name": name,
        "ra_hours": 19.102774292,
        "dec_degrees": -6.89590536,
        "latitude_degrees": 60,
        "longitude_degrees": 30.299722,
        "elevation_m": 0,
        "ambient_temperature_c": None,
        "humidity_percent": None,
        "optical_train": None,
        "exposures": [
            {
                "planned_count": count,
                "captured_count": 0,
                "exposure_seconds": 200,
                "filter": "Oiii",
                "gain": 100,
                "camera_temperature_setpoint_c": 0,
                "image_type": "LIGHT",
            }
        ],
        "planned_frames": count,
        "captured_frames": 0,
        "started_at_utc": None,
        "ended_at_utc": None,
        "ra": "19 06 10.0",
        "dec": "-06 53 45.3",
    }


def snapshot(state):
    sessions = [session("LDN 531", 100), session("LDN 533", 2),session("LDN 531", 1), session("LDN 533", 2),session("LDN 531", 1), session("LDN 533", 2),session("LDN 531", 1), session("LDN 533", 2),session("LDN 531", 1), session("LDN 533", 2)] if state == "prepared" else []
    return {
        "has_session": bool(sessions),
        "simple": {
            "is_present": bool(sessions),
            "is_running": False,
            "target_count": len(sessions),
        },
        "advanced": {"is_present": False, "is_running": False, "target_count": 0},
        "sessions": sessions,
    }


def equipment_snapshot():
    groups = ("camera", "mount", "focuser", "filter_wheel", "rotator", "guider",
              "dome", "flat_device", "weather", "switch", "safety_monitor")
    result = {
        name: {
            "is_connected": False,
            "devices": [],
            "selected_device_id": None,
            "connected_device_id": None,
        }
        for name in groups
    }
    result["camera"]["devices"] = [{
        "id": "sample-camera",
        "name": "Sample Camera",
        "display_name": "Sample Camera",
        "category": "Simulator",
        "is_available": True,
        "is_selected": True,
        "is_connected": False,
    }]
    result["camera"]["selected_device_id"] = "sample-camera"
    result["filter_wheel"]["filters"] = [
        {"name": "L", "position": 0},
        {"name": "R", "position": 1},
    ]
    return result


def local_ipv4_addresses():
    addresses = set()

    def add(value):
        try:
            address = ipaddress.IPv4Address(value)
        except ipaddress.AddressValueError:
            return
        if not address.is_loopback and not address.is_unspecified:
            addresses.add(str(address))

    # macOS exposes every active IPv4 address through ifconfig; Linux uses ip.
    for command, pattern in (
        (["ifconfig", "-u"], r"\binet\s+(\d+\.\d+\.\d+\.\d+)\b"),
        (["ip", "-o", "-4", "addr", "show", "up"], r"\binet\s+(\d+\.\d+\.\d+\.\d+)\b"),
    ):
        try:
            output = subprocess.run(command, capture_output=True, text=True, timeout=3, check=True).stdout
        except (FileNotFoundError, OSError, subprocess.SubprocessError):
            continue
        for value in re.findall(pattern, output):
            add(value)

    try:
        for result in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET):
            add(result[4][0])
    except OSError:
        pass
    try:
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as probe:
            probe.connect(("192.0.2.1", 80))
            add(probe.getsockname()[0])
    except OSError:
        pass
    return sorted(addresses, key=lambda value: tuple(map(int, value.split("."))))


class Handler(BaseHTTPRequestHandler):
    payload = None
    equipment_payload = None

    def do_GET(self):
        path = urlsplit(self.path).path
        if path == SESSION_PATH:
            status, body = 200, self.payload
        elif path in (EQUIPMENT_PATH, EQUIPMENT_CURRENT_PATH):
            status, body = 200, self.equipment_payload
        elif path in ("/api/v1/equipment/camera", "/api/v1/equipment/mount",
                      "/api/v1/equipment/focuser", "/api/v1/equipment/filters"):
            group = "filter_wheel" if path.endswith("/filters") else path.rsplit("/", 1)[-1]
            status, body = 200, self.equipment_payload[group]
        elif path == IMAGE_PATH:
            status, body = 503, {"detail": "snapshot_not_ready"}
        else:
            status, body = 404, {"detail": "snapshot_not_ready"}

        encoded = json.dumps(body, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(encoded)))
        self.end_headers()
        self.wfile.write(encoded)


def bind_server(preferred_port, handler):
    for port in range(preferred_port, min(preferred_port + 100, 65535) + 1):
        try:
            return ThreadingHTTPServer(("0.0.0.0", port), handler)
        except OSError as error:
            if error.errno not in (errno.EADDRINUSE, errno.EACCES):
                raise
    return ThreadingHTTPServer(("0.0.0.0", 0), handler)


def main():
    parser = argparse.ArgumentParser(description="Имитировать HTTP-ответ ASTROLoger Connector без N.I.N.A.")
    parser.add_argument("--state", choices=("prepared", "empty"), default="prepared",
                        help="prepared: две сессии; empty: сессий нет (по умолчанию: prepared)")
    parser.add_argument("--port", type=int, default=1889, help="предпочтительный порт (по умолчанию: 1889)")
    args = parser.parse_args()
    if not 1 <= args.port <= 65535:
        parser.error("порт должен быть от 1 до 65535")

    Handler.payload = snapshot(args.state)
    Handler.equipment_payload = equipment_snapshot()
    server = bind_server(args.port, Handler)
    port = server.server_address[1]
    print(f"Режим: {args.state}. Сервер слушает порт {port}.", flush=True)
    for host in ("localhost", "127.0.0.1", *local_ipv4_addresses()):
        print(f"http://{host}:{port}{SESSION_PATH}", flush=True)
    print("Остановить: Ctrl+C", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
