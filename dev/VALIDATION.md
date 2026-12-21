# Development patch validation — 2026-09-20

- Focused changed-path tests: 131 passed; no failures.
- Broader import/download filter: 1,063 passed, 9 skipped; no failures.
- Independent correctness, data-safety, and deployment reviews completed;
  findings fixed and reviewed again until clean.
- Image started with an isolated copied database, no network, no published
  ports, and read-only media/download mounts. Ping and authenticated system
  status succeeded with the matching upstream release.
- Live Knight/Jentry payloads disappeared before smoke replay; filename
  behavior is verified by regression tests, not a replay of those payloads.

Run from the repository root (matching SDK from `global.json`):

```sh
DOTNET_PROCESSOR_COUNT=2 "$HOME/.local/share/arr-dev-dotnet/dotnet" test \
  src/NzbDrone.Core.Test/Sonarr.Core.Test.csproj -c Release -f net10.0 \
  -p:SolutionDir="$PWD/src/" -p:RuntimeIdentifiers=linux-x64 \
  -p:UseSharedCompilation=false \
  --filter 'FullyQualifiedName~MediaFiles.EpisodeImport|FullyQualifiedName~Download'
```

## Queue-derived regressions — 2026-09-21

- Audited every queued import failure and all five completed qBittorrent
  torrents. Three G66 adjacent episode pairs had punctuation-stripped indexer
  titles; actual torrent ranges and individual filenames were intact.
- Added guarded pair reconciliation, retaining grab history and upgrade checks.
  Trek S04E07's inferior score remains a valid rejection.
- Enabled the existing known-special title lookup before all-null aggregation
  rejection, with Sherlock's actual filename as a regression example.
- Added a real EpisodeService title-matching case alongside aggregation tests.
- Two independent critical reviews finished clean.
- Import/parser/title-matching tests: 1,803 passed, 3 skipped, zero failures.
  Filter: `FullyQualifiedName~MediaFiles.EpisodeImport|FullyQualifiedName~ParserTests|FullyQualifiedName~FindEpisodeByTitleFixture`.

## Benefit instrumentation — 2026-09-21

- 71 focused history, aggregation, mapping, manual-import and recovery tests
  passed with no failures. Independent critical reviews finished clean.
- All successful new-download imports receive a versioned cohort marker.
  Assisted imports persist their specific fix and log after history insertion.
- Explicit manual overrides and identical upstream mappings receive no credit.
  A failed baseline comparison cannot interfere with the actual import.
- Score-recovery events are measured separately from successful imports.

## Dependency security update — 2026-10-23

- 355 focused import, failure recovery, parsing/history tests passed; zero failures.
- Full self-contained console and updater publishes each resolve their Mono
  dependencies in one graph. This prevents separately published platform DLLs
  from downgrading application dependencies.
- Isolated image startup with copied SQLite configuration passed authenticated
  system status and preserved production library counts. No network or media
  mounts were available to the test instance.
- Two independent review agents cleared packaging after permission, license-file
  retention and dependency-graph corrections.
- ImageSharp remains on the current 3.1.x release: fixed 4.1.2 requires a license.
- Runtime updated within .NET 6 to 6.0.36; .NET 6 remains unsupported and
  newer unfixed runtime advisories still require an upstream runtime migration.

- Preserved deployed payload-safe download cleanup and repaired manual override
  context after failed-refresh/restart. Durable-history read errors leave cache
  state unchanged so the next monitoring poll can retry.
- Expanded validation: 1,197 tests passed, nine platform skips, zero failures.
  Four manual-preview/direct-import cases and four cold/cached history-error
  cases cover the two independently reported issues. Reviews cleared the fixes.

## Zero-filled completed-video recovery — 2026-10-30

- 244 focused tests passed, zero failures/skips, covering detector, sample
  classification, completed/failed imports, durable restart restoration, history,
  payload-preserving removal, blocklisting and adjacent aggregation paths.
- Two independent reviewers found no material correctness or data-safety issues.
- Failed probes only get the new typed rejection when a completed MKV/MP4/M4V
  is at least 1 MiB and stable-sized, with zero-filled 64 KiB header, middle and
  tail samples. Filesystem/permission errors and changing files remain manual.
- Automatic recovery requires a single mapped video, exact grabbed identity,
  safe rejection results and a path inside the resolved download. Payload and
  existing library files are preserved; normal failed-download settings apply.
- `DevRecovery=zero-filled-video` and `DevBenefit outcome=zero-filled-recovery`
  distinguish this recovery from score failures. Cleanup restores only the latest
  matching durable failure and never repeats failure events/searches on retry.
- No pre-download torrent-metadata filtering or blanket unreadable-file cleanup.
- Existing ImageSharp NU1902/NU1903 advisories remain visible. Validation uses
  command-line `-p:WarningsNotAsErrors=NU1902%3BNU1903`, following the existing
  build precedent; no audit suppression or dependency change is committed.

## Multipart title/range contradiction — 2026-11-03

- TNG S07 RB58 mislabels the double-length finale E24/E25; canonical metadata
  assigns it E25/E26. Import ordering selected the larger overlapping file
  before the separate E24, leaving E26 missing and the completed pack blocked.
- Extend the existing typed conflict rejection for an explicit adjacent range
  whose title uniquely identifies a different consecutive metadata `(1)`/`(2)`
  pair in the same standard-series season. Include both ranges in the message.
  Preserve manual override; do not infer corrected identity or auto-fail it.
- 75 focused tests passed; broader import/parser/download/history checks passed
  2,717 tests with nine existing platform skips and no failures.
- Two independent agents reviewed the plan and final implementation; neither
  final implementation review found a material correctness or data-safety issue.
- Coverage includes actual and dotted filenames, correct pairs/singles, title
  prefixes/parts/articles, ambiguous metadata, scene aliases, alternate numbering,
  and conflict rejections mixed with score or zero-filled recovery candidates.
- Live recovery used tracked copy-mode manual imports of the two source files,
  with full payload preservation and temporary completed-removal suppression.
  Verified 26/26 S07 and 178/178 regular-series coverage, correct E24 and shared
  E25/E26 files, complete byte equality and normal queue completion. Removed
  only the torrent entry with `deleteFiles=false`, then restored cleanup settings.

## Ampersand episode lists and incomplete-import diagnostics — 2026-11-09

- Voyager S05 contained 25 files for 26 episodes. The 92-minute
  `Star.Trek.Voyager.s05e15&16.Dark.Frontier.mkv` parsed only as E15. E16 had no
  file/import history, while every retry rejected all files as already imported.
- Parse ampersand-separated numbers as an explicit list, with priority over
  generic titleless matches. Do not expand gaps into unlisted episodes.
  Apply the existing canonical multipart-title conflict guard to adjacent pairs.
- When completion remains unverified and all results contain only the typed
  already-imported rejection, explain that manual mapping review is required.
  Single-file results must reach this warning even with grabbed release context.
  Mixed or dangerous rejections retain the normal rejection handler.
- No automatic repair of historical partial mappings, relaxed import checks,
  forced completion, failed-download recovery, blocklisting or payload deletion.
- Live repair used tracked copy-mode Manual Import with explicit E15/E16 IDs,
  retaining SDTV/English metadata. Both episodes now share the correct file;
  coverage is 26/26, import history verifies completion, and the queue cleared.
  Completed-removal was temporarily disabled then restored. The torrent entry
  was removed with `deleteFiles=false`; all 25 payload files retained their
  device, inode and size. The original library file has a protected hardlink.
- Validation: 2,720 affected parser/download/import tests passed; nine existing
  platform skips. Two independent reviewers approved the final changes after
  parser priority, single-file routing and pair-guard findings were resolved.

## Licensed ImageSharp builds

The cover resizer uses ImageSharp 3.2.1. Release builds require a valid
Six Labors license. Set the MSBuild environment variable `SixLaborsLicenseFile`
to the absolute path of your private license file outside the checkout before
running the Release tests or `dev/build.sh`. Keep the file out of source control,
the publish directory and container images. The license is only used at build time.

The previous ImageSharp audit exceptions have been removed. Keep NuGet auditing
enabled and verify the published dependency manifest after building.
