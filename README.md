# ASTROLoger Connector for N.I.N.A.

An independent C# N.I.N.A. plugin that collects supported image-save events and posts compact JSON envelopes to a configured FastAPI endpoint. It does not depend on Advanced API and does not modify the ASTROLoger repository.

## Compatibility baseline

This project follows the official N.I.N.A. plugin template baseline for N.I.N.A. 3.3: `net10.0-windows`, .NET SDK `10.0.400`, `NINA.Plugin 3.3.0.1060-nightly`, and minimum N.I.N.A. version `3.3.0.1060`. The template and N.I.N.A. release branch can change; recheck both before lowering the minimum version or publishing a release.

## First events

- `image.saved`: file name, target, camera, image type, filter, exposure duration/start, and exposure number.
- `image.save_failed`: file name, failure stage, disk-full flag, and exception type.

Events are disabled by default. The plugin sends no image pixels, full local file paths, observer coordinates, credentials, or raw FITS metadata. The in-memory sender queue retries transient failures up to six times; it is not a durable outbox and queued items are lost if N.I.N.A. exits before delivery.

## FastAPI contract

Configure the FastAPI base URL and event path under N.I.N.A. > Options > Plugins > ASTROLoger Connector. The initial default is `http://127.0.0.1:8000` plus `/api/v1/plugins/nina/events`.

Each request is a JSON object with `event_id`, `event_type`, `occurred_at_utc`, `source`, and `payload`. The current ASTROLoger checkout was inspected before choosing this contract. It has no NINA event-ingestion route; `/api/v1/plugins/diagnostics` only records a short diagnostic message and is not used for imaging data. Therefore the receiver route must be added separately before events can be stored in ASTROLoger. The plugin keeps that integration boundary explicit.

## Build and tests

On Windows with the .NET 10.0.4xx SDK:

```powershell
dotnet restore ASTROLoger.NINA.Connector.slnx
dotnet build ASTROLoger.NINA.Connector.slnx -c Release --no-restore
dotnet test ASTROLoger.NINA.Connector.slnx -c Release --no-build --no-restore
```

The Windows GitHub Actions workflow runs the same restore, build, and test steps. Local Release build was verified with .NET SDK 10.0.400. NUnit execution could not run on this macOS host because the `Microsoft.WindowsDesktop.App` 10.0 runtime is Windows-only; the Windows workflow is the first runtime test verification. Restore currently emits NU1603 because NuGet resolves `NINA.Accord.Imaging` 3.5.3 where the NINA nightly dependency asks for 3.5.3-alpha.
