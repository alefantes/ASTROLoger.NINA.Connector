# ASTROLoger Connector for N.I.N.A.

An independent C# N.I.N.A. plugin that collects supported image-save events and posts compact JSON envelopes to a configured FastAPI endpoint. It does not depend on Advanced API and does not modify the ASTROLoger repository.

## Compatibility baseline

This project targets the released N.I.N.A. 3.2 plugin API: `net8.0-windows`, .NET SDK `8.0.204`, `NINA.Plugin 3.2.0.9001`, and minimum N.I.N.A. version `3.2.0.9001`. Newer N.I.N.A. versions should be checked in the application before relying on them; the project is compiled against 3.2.

## First events

- `session.status`: whether a prepared Simple or Advanced sequence exists, plus a separate `sessions` entry for each object. Sent when the state or reported fields change and once per minute while delivery is enabled.
- `image.saved`: file name, target, camera, image type, filter, exposure duration/start, and exposure number.

N.I.N.A. 3.2 does not expose an image-save-failed event through `IImageSaveMediator`, so this version reports successful saves only.

A Simple sequence is considered prepared when it has at least one target. An Advanced sequence is considered prepared when it has at least one target, has a saved sequence path, or is running. N.I.N.A. 3.2 does not expose unsaved Advanced instructions without targets through the plugin mediator, so that special case cannot be identified before it starts. Both sequencers can be prepared at once; the JSON reports each separately.

For example, a prepared Simple sequence that has not started sends:

```json
{
  "event_type": "session.status",
  "payload": {
    "has_session": true,
    "simple": {"is_present": true, "is_running": false, "target_count": 1},
    "advanced": {"is_present": false, "is_running": false, "target_count": 0},
    "sessions": [{
      "sequence_type": "simple",
      "is_running": false,
      "session_name": "M31",
      "object_name": "M31",
      "ra_hours": 0.712,
      "dec_degrees": 41.269,
      "latitude_degrees": 55.75,
      "longitude_degrees": 37.62,
      "elevation_m": 150,
      "ambient_temperature_c": null,
      "humidity_percent": null,
      "optical_train": null,
      "exposures": [{
        "planned_count": 20,
        "captured_count": 0,
        "exposure_seconds": 60,
        "filter": "L",
        "gain": 100,
        "camera_temperature_setpoint_c": -10
      }],
      "planned_frames": 20,
      "captured_frames": 0,
      "started_at_utc": null,
      "ended_at_utc": null
    }]
  }
}
```

The numbers above are illustrative. The actual request also includes `event_id`, `occurred_at_utc`, and `source`. A receiver can warn about a prepared session whose `is_running` value is `false` and offer to fill it anyway. With multiple targets, `sessions` has one entry per object. The session name currently equals the object name.

RA is in hours; Dec, latitude, and longitude are in degrees; elevation is in meters. Ambient temperature and humidity are populated only when a weather device is connected and supplies finite readings. `optical_train` remains `null` for now. The camera temperature is the cooling setpoint from the active N.I.N.A. profile, not a measured sensor temperature. Exposure count is read from sequence loops; if an Advanced sequence uses a non-count condition, its `planned_count` and `planned_frames` are `null` because the final count is unknown. `captured_count` and `captured_frames` reflect N.I.N.A.'s exposure counters. Object start and end times are observed by polling sequence state every two seconds; they are `null` until observed and may be up to about two seconds later than the actual transition.

Events are disabled by default. The plugin sends no image pixels, full local file paths, credentials, or raw FITS metadata. The in-memory sender queue retries transient failures up to six times; it is not a durable outbox and queued items are lost if N.I.N.A. exits before delivery.

## FastAPI contract

Configure the FastAPI base URL and event path under N.I.N.A. > Options > Plugins > ASTROLoger Connector. The initial default is `http://127.0.0.1:8000` plus `/api/v1/plugins/nina/events`.

Each request is a JSON object with `event_id`, `event_type`, `occurred_at_utc`, `source`, and `payload`. The current ASTROLoger checkout was inspected before choosing this contract. It has no NINA event-ingestion route; `/api/v1/plugins/diagnostics` only records a short diagnostic message and is not used for imaging data. Therefore the receiver route must be added separately before events can be stored in ASTROLoger. The plugin keeps that integration boundary explicit.

## Build and tests

On Windows with the .NET 8 SDK:

```powershell
dotnet restore ASTROLoger.NINA.Connector.sln
dotnet build ASTROLoger.NINA.Connector.sln -c Release --no-restore
dotnet test ASTROLoger.NINA.Connector.sln -c Release --no-build --no-restore
```

The Windows GitHub Actions workflow runs the same restore, build, and test steps.

## Install for a local test

Close N.I.N.A., then copy `src/ASTROLoger.NINA.Connector/bin/Release/net8.0-windows/ASTROLoger.NINA.Connector.dll` into `%LOCALAPPDATA%\NINA\Plugins\3.0.0\ASTROLoger Connector\`. Restart N.I.N.A. 3.2 or newer and find **ASTROLoger Connector** under **Options > Plugins**. The `3.0.0` directory is N.I.N.A.'s plugin folder for the 3.x branch; it does not require the application itself to be version 3.0. In the plugin settings, enable event delivery only after a receiver is available at the configured URL and path. The default ASTROLoger API currently has no event receiver.

## Test without ASTROLoger

With Python installed, run `python tools/test_receiver.py` from the project folder. The receiver listens only on `127.0.0.1:8000` and prints each received JSON event. In N.I.N.A. > Options > Plugins > ASTROLoger Connector, keep the default base URL and event path and check **Enable ASTROLoger event delivery**. The receiver should print an initial `session.status` event. Add two targets to Simple Sequencer or load an Advanced sequence with two targets: `sessions` should contain two entries. Set exposure count, duration, filter, gain, and camera cooling target and check the corresponding fields. Start and stop the sequence to see running state, frame counters, and times change. A saved image also produces `image.saved`. Press Ctrl+C to stop the receiver.
