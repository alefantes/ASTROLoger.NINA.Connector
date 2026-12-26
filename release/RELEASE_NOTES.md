# ASTROLoger Connector v1.0.0.0

First stable release of the N.I.N.A. connector for ASTROLoger. Requires N.I.N.A. 3.2.0.9001 or later.

- Serves read-only HTTP snapshots of Simple and Advanced sequence sessions, available and connected equipment, and the latest saved image metadata.
- Shows usable URLs and the actual bound port in N.I.N.A. plugin settings.
- Starts with the server and LAN access disabled on each profile’s first updated launch. Later user choices are saved in that profile.
- Listens on this computer by default. LAN access can be enabled for a trusted network; the server has no authentication.
- Lets users choose 1–10 simultaneous clients. Cancels polling and stops the listener when disabled, and shuts down without waiting for the UI thread.
- Requires no Advanced API plugin.

Install the `ASTROLoger.NINA.Connector.dll` asset through the N.I.N.A. plugin manager once the manifest is accepted. Until then, see the [manual installation instructions](https://github.com/alefantes/ASTROLoger.NINA.Connector#install).

Download the ASTROLoger application from its [releases page](https://github.com/alefantes/ASTROLoger_Releases/releases).

Source and license: [ASTROLoger.NINA.Connector](https://github.com/alefantes/ASTROLoger.NINA.Connector/tree/connector-v1.0.0.0), MPL-2.0.
