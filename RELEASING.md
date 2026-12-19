# Publishing ASTROLoger Connector in N.I.N.A.

The ASTROLoger application releases and the N.I.N.A. plugin are separate products, but their binaries may be hosted in the same releases repository. The plugin manager downloads the connector DLL from the direct asset URL in its own manifest. Keep the connector source repository public and keep its MPL-2.0 license and release notes available.

## First stable release: 1.0.0.0

1. Review the code, licensing and HTTP exposure described in [README.md](README.md). Confirm that a human maintainer has tested the plugin in N.I.N.A. 3.2.0.9001 or later. Test installation, startup, the displayed URLs, all used endpoints, disabling the server, and restarting N.I.N.A.
2. Build and test from a clean checkout with `dotnet restore ASTROLoger.NINA.Connector.sln`, `dotnet build ASTROLoger.NINA.Connector.sln -c Release --no-restore`, and `dotnet test ASTROLoger.NINA.Connector.sln -c Release --no-build --no-restore`.
3. Tag the exact tested connector source commit `v1.0.0.0`. Publish the **unchanged** `ASTROLoger.NINA.Connector.dll` as a GitHub Release asset in [ASTROLoger_Releases](https://github.com/alefantes/ASTROLoger_Releases/releases), with a distinct connector release tag and a short changelog. The installer URL must point directly to that DLL asset. Do not include N.I.N.A. assemblies or the ASTROLoger application as part of this direct-DLL installer.
4. Generate the manifest from that exact DLL using [N.I.N.A.'s CreateManifest.ps1](https://github.com/isbeorn/nina.plugin.manifests/blob/main/tools/CreateManifest.ps1), passing the direct release-asset URL as `-installerUrl`. Use installer type `DLL` and SHA-256. Confirm the name, GUID, version, minimum N.I.N.A. version, repository URL, license, descriptions and checksum. The GUID must remain `9b8239e0-1bf0-4865-b3d3-3a84c42b72f6` for later updates. Do not rebuild or replace the DLL after calculating the checksum.
5. Fork [isbeorn/nina.plugin.manifests](https://github.com/isbeorn/nina.plugin.manifests), add the manifest under the `manifests/a/ASTROLoger Connector/` tree following that repository's current layout, run its manifest validation, and open a PR to its `main` branch. State the tested N.I.N.A. version and disclose material AI-assisted development, if applicable. Address maintainer review comments.
6. After the PR is merged and the catalog updates, install from N.I.N.A.'s **Available plugins** tab on a clean profile, restart N.I.N.A., and check the endpoints and update path.

The manifest repository's [README](https://github.com/isbeorn/nina.plugin.manifests#submitting-a-plugin-manifest) is the authoritative source for the current submission rules. The first public release asset URL and its checksum are required before a valid manifest can be finalized.
