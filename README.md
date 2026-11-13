# ASTROLoger Connector for N.I.N.A.

An independent C# N.I.N.A. plugin that collects supported image-save events and posts compact JSON envelopes to a configured FastAPI endpoint. It does not depend on Advanced API and does not modify the ASTROLoger repository.

## Compatibility baseline

This project targets the released N.I.N.A. 3.2 plugin API: `net8.0-windows`, .NET SDK `8.0.204`, `NINA.Plugin 3.2.0.9001`, and minimum N.I.N.A. version `3.2.0.9001`. Newer N.I.N.A. versions should be checked in the application before relying on them; the project is compiled against 3.2.

## First events

- `image.saved`: file name, target, camera, image type, filter, exposure duration/start, and exposure number.

N.I.N.A. 3.2 does not expose an image-save-failed event through `IImageSaveMediator`, so this version reports successful saves only.

Events are disabled by default. The plugin sends no image pixels, full local file paths, observer coordinates, credentials, or raw FITS metadata. The in-memory sender queue retries transient failures up to six times; it is not a durable outbox and queued items are lost if N.I.N.A. exits before delivery.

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

With Python installed, run `python tools/test_receiver.py` from the project folder. The receiver listens only on `127.0.0.1:8000` and prints each received JSON event. In N.I.N.A. > Options > Plugins > ASTROLoger Connector, keep the default base URL and event path and check **Enable ASTROLoger event delivery**. Save one test image in N.I.N.A. (a simulator camera is sufficient). The receiver should print an `image.saved` event with the image file name and available metadata. Press Ctrl+C to stop the receiver. A preview that is not saved does not trigger this event.
