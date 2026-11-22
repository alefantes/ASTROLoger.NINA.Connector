"""Serve sample N.I.N.A. connector snapshots on localhost and local IPv4 addresses."""

import argparse
import copy
import errno
import ipaddress
import json
import re
import socket
import subprocess
import sys
import threading
from datetime import datetime, timezone
from pathlib import Path
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlsplit


SESSION_PATH = "/api/v1/session/current"
IMAGE_PATH = "/api/v1/image/latest"
EQUIPMENT_PATH = "/api/v1/equipment"
EQUIPMENT_CURRENT_PATH = "/api/v1/equipment/current"
EQUIPMENT_FILE = Path(__file__).with_name("mock_equipment.json")
NOT_READY = {"detail": "snapshot_not_ready"}
MODE_PATHS = {
    "sessions": SESSION_PATH,
    "equipment": EQUIPMENT_PATH,
    "current": EQUIPMENT_CURRENT_PATH,
    "image": IMAGE_PATH,
}
CURRENT_DEVICE_IDS = {
    "camera": "4C0BBF74-0D95-41F6-AAD8-D6D58668CF2C",
    "mount": "ScopeSim.Telescope",
    "focuser": "FocusSim.Focuser",
    "filter_wheel": "FilterWheelSim.FilterWheel",
}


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


def image_snapshot():
    return {
        "file_name": "LDN_531_Oiii_001.fits",
        "target_name": "LDN 531",
        "camera_name": "N.I.N.A. Simulator Camera",
        "image_type": "LIGHT",
        "filter": "Oiii",
        "exposure_seconds": 200,
        "exposure_started_at_utc": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "exposure_number": 1,
    }


def equipment_snapshot():
    with EQUIPMENT_FILE.open(encoding="utf-8-sig") as source:
        return json.load(source)


def current_equipment_snapshot(equipment):
    """Return only connected groups and devices, or no snapshot when none are connected."""
    current = {}
    for name, group in equipment.items():
        if group.get("is_connected") is not True:
            continue
        current[name] = {
            **group,
            "devices": [
                device for device in group.get("devices") or []
                if device.get("is_connected") is True
            ],
            "selected_device_id": group.get("selected_device_id")
            if group.get("selected_device_id") == group.get("connected_device_id") else None,
        }
    return current or None


def simulated_connected_equipment(equipment):
    """Connect four selected devices for the Current menu without changing the catalog fixture."""
    simulated = copy.deepcopy(equipment)
    for name, device_id in CURRENT_DEVICE_IDS.items():
        group = simulated[name]
        group["is_connected"] = True
        group["connected_device_id"] = device_id
        for device in group["devices"]:
            device["is_connected"] = device["id"] == device_id
    return simulated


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
    image_payload = None
    equipment_payload = None
    current_payload = None
    mode = "sessions"

    def log_message(self, _format, *_args):
        pass

    def do_GET(self):
        path = urlsplit(self.path).path
        mode = self.mode
        if path == SESSION_PATH:
            status, body = (200, self.payload) if mode == "sessions" else (503, NOT_READY)
        elif path == EQUIPMENT_PATH:
            status, body = (200, self.equipment_payload) if mode == "equipment" else (503, NOT_READY)
        elif path == EQUIPMENT_CURRENT_PATH:
            status, body = (200, self.current_payload) if mode == "current" and self.current_payload else (503, NOT_READY)
        elif path in ("/api/v1/equipment/camera", "/api/v1/equipment/mount",
                      "/api/v1/equipment/focuser", "/api/v1/equipment/filters"):
            if mode == "sessions":
                status, body = 503, NOT_READY
            else:
                group = "filter_wheel" if path.endswith("/filters") else path.rsplit("/", 1)[-1]
                equipment = self.equipment_payload if mode == "equipment" else self.current_payload
                status, body = (200, equipment[group]) if equipment and group in equipment else (503, NOT_READY)
        elif path == IMAGE_PATH:
            status, body = (200, self.image_payload) if mode == "image" else (503, NOT_READY)
        else:
            status, body = 404, NOT_READY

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


def choose_mode():
    choices = {"1": "sessions", "2": "equipment", "3": "current", "4": "image"}
    while True:
        print("\nMock Connector")
        print("1 - Sessions")
        print("2 - Equipment")
        print("3 - Current")
        print("4 - Latest image")
        print("0 - Exit")
        try:
            choice = input("Select mode: ").strip()
        except (EOFError, KeyboardInterrupt):
            print()
            return None
        if choice == "0":
            return None
        if choice in choices:
            return choices[choice]
        print("Select 0, 1, 2, 3, or 4.")


def show_mode(mode, port, hosts):
    title = "Latest image" if mode == "image" else mode.title()
    print(f"Mode: {title}. Listening on port {port}.", flush=True)
    for host in hosts:
        print(f"http://{host}:{port}{MODE_PATHS[mode]}", flush=True)


def main():
    parser = argparse.ArgumentParser(description="Simulate ASTROLoger Connector without N.I.N.A.")
    parser.add_argument("--state", choices=("prepared", "empty"), default="prepared",
                        help="Session state: prepared or empty (default: prepared)")
    parser.add_argument("--port", type=int, default=1889, help="Preferred port (default: 1889)")
    mode_option = parser.add_mutually_exclusive_group()
    mode_option.add_argument("--mode", choices=MODE_PATHS, help="Run one mode without the menu")
    mode_option.add_argument("--menu", action="store_true", help="Show the menu even when input is redirected")
    args = parser.parse_args()
    if not 1 <= args.port <= 65535:
        parser.error("port must be between 1 and 65535")

    interactive = args.menu or (args.mode is None and sys.stdin.isatty())
    mode = choose_mode() if interactive else args.mode or "sessions"
    if mode is None:
        return
    Handler.payload = snapshot(args.state)
    Handler.image_payload = image_snapshot()
    Handler.equipment_payload = equipment_snapshot()
    Handler.current_payload = current_equipment_snapshot(simulated_connected_equipment(Handler.equipment_payload))
    Handler.mode = mode
    server = bind_server(args.port, Handler)
    port = server.server_address[1]
    hosts = ("localhost", "127.0.0.1", *local_ipv4_addresses())
    show_mode(mode, port, hosts)
    try:
        if interactive:
            worker = threading.Thread(target=server.serve_forever, daemon=True)
            worker.start()
            while (mode := choose_mode()) is not None:
                Handler.mode = mode
                show_mode(mode, port, hosts)
            server.shutdown()
            worker.join()
        else:
            print("Stop: Ctrl+C", flush=True)
            server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
