# Codex handoff: ASTROLoger N.I.N.A. Connector

## Scope

This folder contains the independent N.I.N.A. 3.2 plugin. The ASTROLoger repository is a separate project and was not changed during the HTTP server update.

## Current design

- The plugin keeps the current Simple and Advanced sequence snapshot in memory, updating about every two seconds.
- A small HTTP server exposes `GET /api/v1/session/current` and `GET /api/v1/image/latest`.
- It binds on all local interfaces so both `localhost` and active IP addresses work. Binding checks port availability atomically. If the preferred port is busy, it selects a free port, saves it to the N.I.N.A. profile, and shows the actual URLs in plugin settings.
- No outbound event delivery is started. The previous sender, URL builder, and test receiver were removed.
- The JSON field contract is described in `SESSION_STATUS_PAYLOAD.md`; installation and manual checks are in `README.md`.

## Remaining integration work

ASTROLoger must be updated separately to request the shown connector URL and map the response to sessions. Do not change that repository without the user's instruction.
