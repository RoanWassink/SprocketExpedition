# Repacked 0.3.13

The plugin version remains 0.3.13; assembly/product metadata remains 1.0.0,
with Nero as author/company/copyright. Build Release with `CampaignBuild=true`
against the repacked framework references. Debug symbols and local build paths
are excluded from the release.

Unreadable saved slots appear as **unreadable (old version)**. Use **Archive**
to preserve their files and free a slot. Removed eras, invalid checkpoint data,
missing catalogue manifests and invalid archived blueprint content are rejected
before resume. A rejected archive never substitutes current offers for saved ones.

New catalogues validate each community marker and its corresponding library
blob before using a native card. Missing blobs, incorrect hashes and obsolete
mod keys are skipped; other designs remain available. Invalid content is never
overwritten. Each rejected item produces one `Expedition skipped` warning per
process. Empty community libraries use the available bundled tanks.

The handoff workspace supplies `tools/Rebuild-CommunityLibrary.py`. Its explicit
source, target, key-map and report arguments allow rebuilding a separate library;
`--write` enables writes. It renames JSON property keys, derives new SHA256 names,
and writes both markers and blobs without touching slots. In-place operation
retains old files. Unknown keys, conflicting keys and invalid source hashes are
reported and skipped. Existing runs are not migrated. Blueprint dates are preserved.

`tests/CleanStart` compiles the production catalogue builder, archive/blob readers,
slot gate and Core run/offer/persistence code. `EXPEDITION_CLEAN_COPY` selects its
input directory, containing `game` metadata and `SprocketExpedition` config data.
The test replaces native era/card IO with parsers for copied metadata. It does
not instantiate native vehicles, validate native parts or exercise live UI/hooks.
Use `tools/Verify-All.ps1 -GameRoot <reference-root>` to run all test projects.

The audio notice follows the repack's current provenance text; its manifest hash
has been updated to match. No audio samples were changed.
