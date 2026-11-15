"""Check the HTTP server in the N.I.N.A. ASTROLoger Connector plugin."""

import argparse
import json
import sys
from urllib.error import HTTPError, URLError
from urllib.parse import urlsplit, urlunsplit
from urllib.request import ProxyHandler, build_opener


SESSION_PATH = "/api/v1/session/current"
IMAGE_PATH = "/api/v1/image/latest"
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


def session_url(address):
    parsed = urlsplit(address.strip())
    if parsed.scheme not in {"http", "https"} or not parsed.hostname:
        raise ValueError("Адрес должен начинаться с http:// или https://")
    if parsed.username or parsed.password or parsed.query or parsed.fragment:
        raise ValueError("Адрес не должен содержать учётные данные или параметры")
    if parsed.path not in {"", "/", SESSION_PATH, IMAGE_PATH}:
        raise ValueError("Укажите базовый адрес или URL из настроек коннектора")
    return urlunsplit((parsed.scheme, parsed.netloc, SESSION_PATH, "", ""))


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


def main():
    parser = argparse.ArgumentParser(description="Проверить HTTP-сервер ASTROLoger Connector в N.I.N.A.")
    parser.add_argument(
        "url", nargs="?",
        help="Адрес из настроек плагина N.I.N.A. (можно указать только http://IP:порт)",
    )
    parser.add_argument("--image", action="store_true", help="Показать данные последнего сохранённого снимка")
    args = parser.parse_args()
    try:
        url = session_url(args.url) if args.url else discover_local()
        if url is None:
            print("Коннектор не найден на локальных портах 1889–1989.")
            print("Запустите N.I.N.A. и передайте URL из Options → Plugins → ASTROLoger Connector:")
            print("  python tools/test_connector.py http://127.0.0.1:1889/api/v1/session/current")
            return 1
        if args.image:
            url = url.replace(SESSION_PATH, IMAGE_PATH)
        status, data = request_json(url)
    except ValueError as error:
        print(f"Неверный адрес или ответ: {error}")
        return 1
    except (URLError, TimeoutError) as error:
        print(f"Нет соединения с {url}: {error}")
        return 1

    print(f"Адрес: {url}")
    if status == 503 and isinstance(data, dict) and data.get("detail") == "snapshot_not_ready":
        print("Коннектор отвечает, но данные ещё не готовы.")
        return 0
    if status != 200:
        print(f"Коннектор ответил HTTP {status}: {data}")
        return 1
    expected = {"file_name"} if args.image else {"has_session", "simple", "advanced", "sessions"}
    if not isinstance(data, dict) or not expected <= data.keys():
        print("Получен неожиданный ответ вместо данных коннектора.")
        return 1
    print(json.dumps(data, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
