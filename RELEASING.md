# Publishing ASTROLoger Connector in N.I.N.A.

The connector release and its DLL belong in the [connector repository](https://github.com/alefantes/ASTROLoger.NINA.Connector/releases). The [ASTROLoger releases](https://github.com/alefantes/ASTROLoger_Releases/releases) contain the separate application and are linked from the plugin description.

## Correcting connector-v1.0.0.0

The existing release asset was built from a different commit than the current tag, and its GitHub release body is empty. Keep version `1.0.0.0` only if the existing tag and DLL asset are replaced together. This rewrites the published tag, so coordinate the replacement with anyone using that release.

1. Review and test the final source in N.I.N.A. 3.2.0.9001 or later. Check installation, startup, all used endpoints, disabling the server, and closing N.I.N.A. while the server is enabled. Commit the final source and push it to `main`.
2. Move `connector-v1.0.0.0` to that exact commit and force-push the tag. Record its full 40-character commit SHA. Do not edit the tagged source after this step.
3. Run **Publish connector release** in GitHub Actions with `tag=connector-v1.0.0.0` and `expected_sha` set to the recorded SHA. The workflow checks out the tag, verifies its version and SHA, restores, builds, tests, and checks that the DLL ProductVersion is `1.0.0.0+<tag SHA>`. It generates the DLL, a matching manifest and release notes as an Actions artifact, then replaces the existing GitHub release DLL and populates its body. A failed verification stops before publication.
4. Download the **workflow artifact** and the **published DLL** independently. Check that their SHA-256 values match, that the published DLL ProductVersion contains the tagged SHA, and that the GitHub release body includes the source SHA and checksum. The source `release/manifest.template.json` intentionally contains a checksum placeholder; use the workflow's generated `manifest.json` for submission.
5. Update the existing N.I.N.A. manifest PR with that generated manifest and the actual human test results. Confirm its installer URL points to the connector release asset, its SHA-256 matches that asset, and its GUID remains `9b8239e0-1bf0-4865-b3d3-3a84c42b72f6`. Run upstream manifest validation. Do not rebuild or replace the published DLL after the checksum is submitted.
6. After the manifest PR is merged and the catalog updates, install from N.I.N.A.'s **Available plugins** tab on a clean profile, restart N.I.N.A., and check the endpoints and update path.

The [N.I.N.A. manifest repository instructions](https://github.com/isbeorn/nina.plugin.manifests/blob/main/README.md) govern the current submission rules. The release workflow is manual so the tag change and asset replacement can be reviewed before publication.
