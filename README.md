# ASTROLoger Connector for N.I.N.A.

This independent N.I.N.A. 3.2 plugin serves the current session snapshot and the latest saved image metadata over HTTP. ASTROLoger can request the data when needed. The plugin does not use Advanced API and does not send events to ASTROLoger.

Download the ASTROLoger application from [ASTROLoger releases](https://github.com/alefantes/ASTROLoger_Releases/releases).

## HTTP addresses

The HTTP request line is limited to 8192 bytes, including its line terminator. Longer lines receive HTTP 414. Request headers are limited to 16384 bytes and 32 lines; larger headers receive HTTP 431.

**Maximum simultaneous clients** is saved per N.I.N.A. profile. Choose a value from `1` to `10`; the default is `4`. It limits concurrent HTTP request handlers. Toggle the server off and on, or restart N.I.N.A., to apply a change. A value saved by an earlier build outside this range is corrected when the profile loads (`50` becomes `10`).

The HTTP server is disabled by default. When enabled, it listens on `127.0.0.1` unless **Allow access from LAN** is selected; that option makes it listen on all network interfaces. The preferred port is `1889`. Binding is the availability check: if the preferred address and port are occupied, the plugin tries the next 100 ports, then lets the operating system assign a free port. It writes the port actually bound back to the N.I.N.A. profile and displays the usable URLs under **Options > Plugins > ASTROLoger Connector**. After changing the preferred port, toggle the server off and on or restart N.I.N.A.

The server enabled state and LAN access setting are saved in the N.I.N.A. profile. On the first run with this safety update, previously saved server and LAN access settings are switched off once for each profile. The user can turn them on again, and later restarts preserve that choice. Turning the server off immediately stops the HTTP listener, frees its port and pauses session and equipment polling. Turning it on starts the server and polling again. The latest saved image metadata continues to be collected while the server is off.

The settings show separate address lists for Sessions, Equipment, and Current equipment. Each list includes `localhost` / `127.0.0.1`; active IPv4 addresses appear when LAN access is enabled. Use a local address when ASTROLoger runs on the same computer; enable LAN access and use an IP address when it runs on another computer. Remote access may require allowing N.I.N.A. through the Windows firewall. The server has no authentication, so enable LAN access only on networks you trust. When LAN access is enabled, session responses omit observing-site latitude, longitude and elevation; enter these coordinates manually in ASTROLoger.

| Endpoint | Response |
| --- | --- |
| `GET /api/v1/session/current` | Current `SessionStatusPayload`, including all Simple and Advanced sequence objects. |
| `GET /api/v1/image/latest` | Metadata of the most recently saved image. |
| `GET /api/v1/equipment` | All equipment choices shown by N.I.N.A., grouped by device type, with selection and connection state. |
| `GET /api/v1/equipment/current` | Connected equipment only; returns HTTP 503 with `snapshot_not_ready` when nothing is connected. |
| `GET /api/v1/equipment/filters` | Filter wheel connection state and filters configured in the active N.I.N.A. profile. |
| `GET /api/v1/equipment/camera` | Camera connection state. |
| `GET /api/v1/equipment/mount` | Mount connection state. |
| `GET /api/v1/equipment/focuser` | Focuser connection state. |

Endpoints return HTTP 503 with `snapshot_not_ready` until the corresponding data is available. Unknown paths return HTTP 404. Responses are JSON; no image pixels, full local file paths, credentials, or FITS metadata are served.

The filter endpoint returns `is_connected` and a `filters` array. Each filter has its configured `name` and `position`; the list comes from the active profile and is available even when no sequence is running. For example:

```json
{
  "is_connected": true,
  "filters": [
    { "name": "L", "position": 0 },
    { "name": "R", "position": 1 }
  ]
}
```

The `/api/v1/equipment/camera`, `/mount`, `/focuser`, and `/filters` endpoints return the corresponding part of the equipment snapshot for clients that need one device at a time. `/api/v1/equipment` includes all 11 N.I.N.A. device chooser groups, including devices that are not connected. `/api/v1/equipment/current` includes only connected groups and only their connected devices. It returns HTTP 503 with `snapshot_not_ready` if no equipment is connected. While the server is enabled, the snapshot updates about every two seconds and does not depend on a sequence being available. For the response contract, see [PAYLOAD.md](PAYLOAD.md).

For example, if the settings show `http://127.0.0.1:1889/api/v1/session/current`, test the server with:

```powershell
Invoke-RestMethod http://127.0.0.1:1889/api/v1/session/current
```

Use the **actual address shown in N.I.N.A.** if another port was selected. The ASTROLoger side of the connection is configured separately.

The included test script finds a running local connector on ports 1889–1989:

```powershell
python tools/test_connector.py
```

Without arguments, the script opens a menu: session, equipment, latest image, all three responses, or exit. After each check, the menu appears again.

For a different port or another computer, pass a URL shown in N.I.N.A. settings. Add `--image` or `--equipment` to check one response directly:

```powershell
python tools/test_connector.py http://192.168.1.10:1890/api/v1/session/current
python tools/test_connector.py --image
python tools/test_connector.py --equipment
```

The `--equipment` option prints and validates the response from `GET /api/v1/equipment`. You can also pass its full URL directly:

```powershell
python tools/test_connector.py http://127.0.0.1:1889/api/v1/equipment
```

## Simulate the connector on another computer

On a Mac without N.I.N.A., run the standalone Python server from this repository. It uses only the Python standard library and listens on all IPv4 interfaces. In a terminal, it opens an English menu with **Sessions**, **Equipment**, **Current**, and **Latest image**. Select a mode to start the server; select another mode to switch its responses without restarting it. The server prints the URL for the selected mode:

```bash
python3 tools/mock_connector_server.py
```

**Sessions** serves the existing prepared session example (`LDN 531` and `LDN 533`). To return the empty response (`has_session: false`, `sessions: []`), start it with:

```bash
python3 tools/mock_connector_server.py --state empty
```

**Equipment** serves the complete [mock_equipment.json](tools/mock_equipment.json) supplied from N.I.N.A.: 74 devices in 11 groups. **Current** simulates four connected devices (camera, mount, focuser, filter wheel) and serves only those groups and devices. **Latest image** serves one sample saved-image metadata response from `/api/v1/image/latest`. The catalog fixture is unchanged. Endpoints outside the selected mode return HTTP 503.

The preferred port is `1889`; use `--port 1890` to choose another. If the port is occupied, the server selects a free port and prints its actual URL. For noninteractive use, pass `--mode sessions`, `--mode equipment`, `--mode current`, or `--mode image`. Without a terminal, the default remains `sessions`. Pass `--menu` to force the menu when input is redirected.

## Session data

While the server is enabled, the plugin checks N.I.N.A.'s sequence state every two seconds and keeps the latest snapshot in memory. A prepared Simple or Advanced sequence appears before imaging starts. Each target is a separate item in `sessions`; the JSON includes exposure plans, running state, object coordinates, weather when available, and timing observations. Object coordinates include ASTROLoger-ready `ra` and `dec` strings such as `18 39 36.0` and `-01 31 58.9`, alongside numeric `ra_hours` and `dec_degrees` for existing consumers. With LAN access disabled, observing-site `latitude_degrees` and `longitude_degrees` are numeric decimal degrees, matching ASTROLoger's session fields, and are rounded to six decimal places. With LAN access enabled, observing-site coordinates and elevation are omitted. Each planned exposure includes its N.I.N.A. `image_type`; a zero-second BIAS exposure remains zero. When an exposure uses the camera's default Gain, `gain` comes from the connected camera's reported default or is `null` if unavailable. See [PAYLOAD.md](PAYLOAD.md) for the field contract.

An Advanced sequence without targets is detectable when it is running or has a saved sequence path. Unsaved Advanced instructions without targets are not exposed by the N.I.N.A. 3.2 plugin mediator before the sequence starts. The latest image endpoint reports successful saves only; N.I.N.A. 3.2 does not expose an image-save-failed event through `IImageSaveMediator`.

## Build and tests

The project targets `net8.0-windows`, .NET SDK `8.0.204`, `NINA.Plugin 3.2.0.9001`, and N.I.N.A. 3.2 or newer. On Windows:

```powershell
dotnet restore ASTROLoger.NINA.Connector.sln
dotnet build ASTROLoger.NINA.Connector.sln -c Release --no-restore
dotnet test ASTROLoger.NINA.Connector.sln -c Release --no-build --no-restore
```

The tests check the JSON contract, port conflict fallback, and HTTP responses. The Windows GitHub Actions workflow runs the same commands.

## Install

After the first release is accepted into N.I.N.A.'s plugin catalog, install **ASTROLoger Connector** from the **Available plugins** tab and restart N.I.N.A. Release and submission steps are in [RELEASING.md](RELEASING.md). The connector is licensed under [MPL-2.0](LICENSE).

Close N.I.N.A., then copy `src/ASTROLoger.NINA.Connector/bin/Release/net8.0-windows/ASTROLoger.NINA.Connector.dll` into `%LOCALAPPDATA%\NINA\Plugins\3.0.0\ASTROLoger Connector\`. Restart N.I.N.A. and open **Options > Plugins > ASTROLoger Connector**. The `3.0.0` directory is N.I.N.A.'s plugin folder for the 3.x branch.
