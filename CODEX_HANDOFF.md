# Codex handoff: ASTROLoger N.I.N.A. Connector

## Goal

Continue the independent C# N.I.N.A. 3.2 plugin project in this folder. Do not switch to or edit the `nina_connector` branch of the ASTROLoger repository unless the user asks.

## Current implementation

- Originally based on official `isbeorn/nina.plugin.template` (`master`, inspected 2026-11-13), then retargeted to the N.I.N.A. 3.2 release.
- Targets .NET 8 / `net8.0-windows` and `NINA.Plugin 3.2.0.9001`; minimum host version is 3.2.0.9001.
- Exports `IPluginManifest`, exposes profile-scoped settings, and subscribes to NINA `IImageSaveMediator.ImageSaved`. N.I.N.A. 3.2 does not expose `ImageSaveFailed`.
- Reports `session.status` with prepared/running state for both Simple and Advanced sequencers through `ISequenceMediator`; unsaved Advanced instructions without targets are not visible until the sequence starts.
- Sends small JSON envelopes through a bounded in-memory channel with transient retry. Delivery is opt-in and disabled by default.
- Tests cover event URL construction and the JSON and session status contracts.
- Windows GitHub Actions restores, builds, and tests the solution.

## Important integration finding

Read-only inspection of the ASTROLoger checkout at `/Users/alefantes/Documents/GitHub/ASTROLoger` found no NINA event receiver. Its `/api/v1/plugins/diagnostics` accepts a diagnostic `message` and is not the imaging event API. Do not redirect image events to that diagnostics route. Add and review a dedicated FastAPI route separately before expecting these events to persist.

## Next tasks

1. Run the Windows workflow and fix all compile/test issues against the pinned NINA package.
2. Add tests for event-hook lifetime, queue retry, disabled behavior, and event delivery using a fake `HttpMessageHandler`.
3. Agree on the ASTROLoger FastAPI receiver schema and implement it in a separate reviewed change.
4. Install the built plugin into a Windows N.I.N.A. 3.2 test profile and verify one saved frame.
5. Revisit durable outbox delivery and status UI before calling this production-ready.
