"""Check the HTTP server in the N.I.N.A. ASTROLoger Connector plugin."""

import argparse
import json
import sys
from urllib.error import HTTPError, URLError
from urllib.parse import urlsplit, urlunsplit
from urllib.request import ProxyHandler, build_opener


SESSION_PATH = "/api/v1/session/current"
IMAGE_PATH = "/api/v1/image/latest"
EQUIPMENT_PATH = "/api/v1/equipment"
EQUIPMENT_CURRENT_PATH = "/api/v1/equipment/current"
KNOWN_PATHS = {SESSION_PATH, IMAGE_PATH, EQUIPMENT_PATH, EQUIPMENT_CURRENT_PATH}
OPENER = build_opener(ProxyHandler({}))

if not sys.stdout.isatty():
    sys.stdout.reconfigure(encoding="utf-8")


def request_json(url, timeout=3):
    try:
        with OPENER.open(url, timeout=timeout) as response:
            return response.status, json.load(response)
    except HTTPError as error:
        try:
            return error.code, json.load(error)
        except (ValueError, UnicodeError):
            return error.code, {}


def endpoint_url(address, requested_path=None):
    parsed = urlsplit(address.strip())
    if parsed.scheme not in {"http", "https"} or not parsed.hostname:
        raise ValueError("Адрес должен начинаться с http:// или https://")
    if parsed.username or parsed.password or parsed.query or parsed.fragment:
        raise ValueError("Адрес не должен содержать учётные данные или параметры")
    if parsed.path not in {"", "/", *KNOWN_PATHS}:
        raise ValueError("Укажите базовый адрес или URL из настроек коннектора")
    path = requested_path or (parsed.path if parsed.path in KNOWN_PATHS else SESSION_PATH)
    return urlunsplit((parsed.scheme, parsed.netloc, path, "", ""))


def valid_equipment(data, current=False):
    groups = ("camera", "mount", "focuser", "filter_wheel", "rotator", "guider",
              "dome", "flat_device", "weather", "switch", "safety_monitor")
    if not isinstance(data, dict):
        return False
    if current and not data:
        return False
    if not current and not set(groups) <= data.keys():
        return False
    if not data.keys() <= set(groups):
        return False
    for name in data:
        device = data[name]
        if not isinstance(device, dict) or not {"is_connected", "devices", "selected_device_id", "connected_device_id"} <= device.keys():
            return False
        if device["is_connected"] is not None and not isinstance(device["is_connected"], bool):
            return False
        if current and device["is_connected"] is not True:
            return False
        for key in ("selected_device_id", "connected_device_id"):
            if device[key] is not None and not isinstance(device[key], str):
                return False
        choices = device["devices"]
        if choices is not None and (not isinstance(choices, list) or not all(
            isinstance(item, dict)
            and isinstance(item.get("id"), str)
            and isinstance(item.get("name"), str)
            and isinstance(item.get("display_name"), str)
            and (item.get("category") is None or isinstance(item["category"], str))
            and all(isinstance(item.get(field), bool) for field in ("is_available", "is_selected", "is_connected"))
            for item in choices
        )):
            return False
        if current and choices is not None and not all(item["is_connected"] for item in choices):
            return False
    filters = data.get("filter_wheel", {}).get("filters")
    return filters is None or (isinstance(filters, list) and all(
        isinstance(item, dict)
        and isinstance(item.get("name"), str)
        and type(item.get("position")) is int
        for item in filters
    ))


def discover_local():
    for port in range(1889, 1990):
        url = f"http://127.0.0.1:{port}{SESSION_PATH}"
        try:
            status, data = request_json(url, timeout=0.4)
        except (URLError, TimeoutError, ValueError, UnicodeError):
            continue
        if status == 503 and isinstance(data, dict) and data.get("detail") == "snapshot_not_ready":
            return url
        if status == 200 and isinstance(data, dict) and {"has_session", "simple", "advanced", "sessions"} <= data.keys():
            return url
    return None


def show_snapshot(url):
    try:
        status, data = request_json(url)
    except ValueError as error:
        print(f"Неверный ответ от {url}: {error}")
        return 1
    except (URLError, TimeoutError) as error:
        print(f"Нет соединения с {url}: {error}")
        return 1

    print(f"Адрес: {url}")
    if status == 503 and isinstance(data, dict) and data.get("detail") == "snapshot_not_ready":
        print("Коннектор отвечает, но данные ещё не готовы.")
        return 0
    if status == 404 and urlsplit(url).path == EQUIPMENT_PATH:
        print("В N.I.N.A. запущена старая версия коннектора. Установите новую DLL и перезапустите N.I.N.A.")
        return 1
    if status != 200:
        print(f"Коннектор ответил HTTP {status}: {data}")
        return 1
    path = urlsplit(url).path
    expected = {"file_name"} if path == IMAGE_PATH else {"has_session", "simple", "advanced", "sessions"}
    valid = valid_equipment(data, current=path == EQUIPMENT_CURRENT_PATH) if path in {EQUIPMENT_PATH, EQUIPMENT_CURRENT_PATH} else isinstance(data, dict) and expected <= data.keys()
    if not valid:
        print("Получен неожиданный ответ вместо данных коннектора.")
        return 1
    print(json.dumps(data, ensure_ascii=False, indent=2))
    return 0


def show_menu(session_address):
    choices = {
        "1": (SESSION_PATH,),
        "2": (EQUIPMENT_PATH,),
        "3": (IMAGE_PATH,),
        "4": (SESSION_PATH, EQUIPMENT_PATH, IMAGE_PATH),
        "5": (EQUIPMENT_CURRENT_PATH,),
    }
    while True:
        print("\nПроверка ASTROLoger Connector")
        print("1 — Сеанс")
        print("2 — Оборудование")
        print("3 — Последний снимок")
        print("4 — Всё")
        print("5 — Текущее оборудование")
        print("0 — Выход")
        try:
            choice = input("Выберите пункт: ").strip()
        except (EOFError, KeyboardInterrupt):
            print()
            return 0
        if choice == "0":
            return 0
        if choice not in choices:
            print("Выберите номер от 0 до 5.")
            continue
        for path in choices[choice]:
            print()
            show_snapshot(session_address.replace(SESSION_PATH, path))


def main():
    parser = argparse.ArgumentParser(description="Проверить HTTP-сервер ASTROLoger Connector в N.I.N.A.")
    parser.add_argument(
        "url", nargs="?",
        help="Адрес из настроек плагина N.I.N.A. (можно указать только http://IP:порт)",
    )
    endpoint = parser.add_mutually_exclusive_group()
    endpoint.add_argument("--image", action="store_true", help="Показать данные последнего сохранённого снимка")
    endpoint.add_argument("--equipment", action="store_true", help="Показать текущее состояние оборудования")
    args = parser.parse_args()
    try:
        requested_path = IMAGE_PATH if args.image else EQUIPMENT_PATH if args.equipment else None
        url = endpoint_url(args.url, requested_path) if args.url else discover_local()
    except ValueError as error:
        print(f"Неверный адрес: {error}")
        return 1
    if url is None:
        print("Коннектор не найден на локальных портах 1889–1989.")
        print("Запустите N.I.N.A. и передайте URL из Options → Plugins → ASTROLoger Connector:")
        print("  python tools/test_connector.py http://127.0.0.1:1889/api/v1/session/current")
        return 1
    if not args.url and not requested_path:
        return show_menu(url)
    if requested_path and not args.url:
        url = url.replace(SESSION_PATH, requested_path)
    return show_snapshot(url)


if __name__ == "__main__":
    sys.exit(main())
