# Companion experience and validation

[Français](validation.fr.md) | **English**

[Back to the README](../README.md)

Search and freshness are available starting with release 2026.0906.00.
Home, the getting-started guide, history, the search preview/copy action and
on-demand update checks are available starting with release 2026.0906.01.

The **Search** destination queries the Cortex JSON search contract. It offers
an exact section filter, a source-kind filter, bounded excerpts and explicit
source opening. Empty results, degraded ranking, timeout and transport/contract
failure are separate states. Reconnecting settings cancels the obsolete runtime's
search; closing the window also cancels a read-only search. Every Cortex this
build accepts carries the search contract, so search follows the startup
handshake and has no version floor of its own.

Advanced filters start collapsed. Select a result to inspect its preview (the
first hit is selected automatically, and double-clicking opens its source), then
use **Copy excerpt and reference** to copy the excerpt, title and source.
Editing the query or filters clears the obsolete results and selection.
**Stop** or Escape cancels an active search.

The **Synchronization** screen distinguishes the last successful collection from the
published generation and the latest successful index generation observed in
Companion's durable runs. The reader examines at most 100 recent run directories.
A newer unfinished or failed run prevents a current confirmation. Missing,
unreadable or incomplete evidence is shown as unconfirmed. Synchronizations run
outside Companion are not inferred from a file timestamp. This is an observation
history, not an independent scan of the live Chroma index.

A successful local-only run exposes its completion timestamp without confirming
Confluence freshness. Home recommends synchronization after a newer unsuccessful
run or when publication and indexing do not match. The guide uses saved
configuration, not an unsaved path, to validate the document-setup step.

## Acceptance scenarios for 2026.0906.01

| Area | Scenario | Expected behavior |
|---|---|---|
| Home and guide | Start without configured documents, then save a valid path | Next action leads to Settings, then synchronization; the saved setup step is marked verified |
| Optional Confluence | Skip Confluence and index local documents | The indexing timestamp remains available; no Confluence freshness is invented |
| Search | Select a result, copy it, then change a filter | Clipboard includes excerpt/title/reference; old results and copy availability are cleared |
| History | Inspect successful, partial, interrupted and unfinished operations | Each retains its own outcome; missing terminal evidence is never called a success |
| History errors | Inspect a sampled error list or a malformed record | Missing details and truncation are explicit; other readable records remain available |
| Updates | Check while online, then retry without network access | Stable version appears on success; failure clears stale availability and allows retry |
| Updates | Open the official download | Browser opens the combined-installer release page; no installer executes automatically |

History reads the two retained Companion worker stores, not arbitrary CLI logs.
Published-file counts combine additions and modifications. Some older and
Confluence collection records have no detailed counters. Recovery links open
current operational screens and do not replay a historical command.

## Local validation

```powershell
dotnet test CortexCompanion.sln -c Release --no-restore
dotnet build tests/CortexCompanion.LockProbe/CortexCompanion.LockProbe.csproj --no-restore
python tests/interop/search_contract_proof.py
python tests/interop/confluence_contract_proof.py
python tests/interop/daemon_and_server_contract_proof.py
python tests/interop/stats_and_profile_contract_proof.py
python tests/interop/doctor_and_clients_contract_proof.py
python tests/interop/cli_surface_proof.py
python tests/interop/renderer_differential_proof.py
python tests/interop/lock_interop_proof.py
python tests/interop/daemon_pipe_proof.py
```

The Python proofs expect a sibling `Cortex` checkout with its dependencies installed.
The command-line proof parses every line the desktop builds with the Cortex parsers
that run it, so a renamed subcommand or a moved option fails there, not at run time.
The `release-pair` workflow in either repository accepts two full commit SHAs,
verifies their checked-out identities and executes these proofs. Its job summary
records the source pair; it does not certify installer bytes.

To retain visual artifacts from the WPF smoke test:

```powershell
$env:CORTEX_VISUAL_ARTIFACTS = Join-Path $PWD 'local/visual-validation'
dotnet test CortexCompanion.sln -c Release --no-restore --filter FullyQualifiedName~MainWindowSmokeTests
```

The smoke test opens the real WPF shell, exercises the guide's next action,
navigates to search, checks collapsed filters and Tab traversal after expansion,
and renders Home, Search and History at minimum size in 96, 144 and 192 DPI.
It uses synthetic content and temporary settings. The history render inserts a
fixture entry after the empty-state load; history service tests independently
exercise actual worker records. These renders
exercise WPF layout and rasterization; they do not emulate Windows display changes.

Before claiming manual accessibility or multi-monitor coverage, still exercise:

- keyboard navigation through query, filters, results and source opening;
- Narrator announcements for empty, degraded and failed searches;
- moving the live window between displays at 100%, 150% and 200% scaling;
- resizing with long titles, excerpts and localized error messages.

The automated suite does not claim those physical or screen-reader checks passed.


## Link-first Confluence flow (2026.0906.01)

The source form accepts a page or space link. Inline authentication retains the link. Preview uses a disposable non-secret TOML; only the confirmed measured selection reaches the atomic CAS writer. Tests cover first setup, additional spaces, cancellation, authentication/remote failures, concurrent edits and foreign origins. Collection and indexing report separate outcomes; unsuccessful collection cannot authorize automatic indexing. Legacy links still require a space key. Existing roots retain their collection mode unless the whole space is explicitly selected.

Space links require Cortex 2026.0906.01 or newer. Visual smoke renders the minimum-size window and scope confirmation at 100%, 150% and 200% raster scale. This is not a live Confluence account or native DPI test.

## My sources - 2026.0909.00 validation

- Check visible cards, browser links and long titles.
- Open the prefilled editor; cancellation must leave configuration bytes unchanged.
- Change the common scope and uncheck a root; inspect the before/after review.
- Remove a root covered elsewhere: confirmation reports coverage or an unavailable
  check. Its temporary configuration is deleted.
- Paste a page the source already collects, once listed directly and once under a
  tracked subtree: the scope window says so, and after the scope choice the merge
  review offers widen and replace with the documents each adds and removes. Cancel
  writes nothing; a source collecting the whole space offers replace alone.
- Remove the final source, then collect and index with the paired Cortex build.
  Originals remain in Confluence; search follows the indexed generation.
- Service tests cover CAS, read-only mode, cancellation, foreign origins, last-source
  removal and a missing allowlist. WPF smoke renders the editor and source cards.
  100/150/200 percent images are renders, not native DPI or Narrator validation.

## Source experience and recovery (2026.0909.00)

- Verify list-before-form ordering, title filtering and no-match feedback.
- Load and search a page tree; ancestors remain visible and filtering preserves checks.
- Compare changed roots with effective document differences in the confirmation.
- Undo a removal, then provoke a concurrent edit and verify restoration is refused.
- Save for later must not collect. Save-and-update must collect, then index only
  after observed collection success.
- A published but unindexed generation must remain pending.
- Fail an action and exercise persistent feedback, retry and reconnection.
  Reconnection validates expiry and preserves the source selection.
- Human acceptance still covers keyboard, screen reader and native DPI. Automatic
  100/150/200 percent renders only cover layout.

## UX recovery regression checks

- During a delayed catalogue read, Cancel and Escape stop reading without closing the editor or changing its draft; closing the editor cancels the process request.
- Submit an invalid additional source link, retry, and verify scope, roots and link are restored. Correct it and confirm before any write. A changed configuration must not restore an obsolete draft.
- Load a health error with a required action: guidance is visible above synchronization actions without opening advanced options. A subsequent healthy state clears it.
- Edit the document folder and press Ctrl+S from that field: it uses the folder save command. The unsaved indicator disappears after a successful save.

## Unified document workflow

- Update a local-only configuration: no Confluence worker should start.
- Update a configuration with Confluence: collect before indexing; authentication, remote failure and cancellation must prevent the indexing step.
- Edit the folder without saving: My sources must still display the saved path.
- An old successful index must not mask a failed collection on Home.
- Compare selected roots and observed included pages before and after filtering; scrolling must retain the summary and save actions.
- Resize the search preview with mouse and keyboard; both panes must remain usable. An empty result must offer recovery without clearing the query unexpectedly.
- First-run connection shortcut must expand advanced settings and focus the Cortex path. Check connected settings with advanced options collapsed.

## Audit regression checks (2026.0909.00)

The automated suite covers 1,000/10,000-page process responses, explicit output overflow, local-only readiness, folder changes and reloaded provenance, cancellation before the final review, and bounded realized tree containers. The real worker records configuration only when its pre/post indexing snapshots agree. Historical runs without provenance require a new update.

Manual acceptance: change the saved folder, restart, update it, and verify readiness; cancel review preparation without loading the catalogue first; scroll/filter a large source tree and verify selections remain intact. Native DPI and Narrator checks remain manual.

## Section mounts

| Area | Scenario | Expected behavior |
|---|---|---|
| Settings and overview | Mount a section on another folder with `cortex config set-root`, rename that folder, then open Settings and press F5 | The Sections card shows the section as mounted with a "Folder not found" warning, the overview names it and announces it; choosing "Mount elsewhere" on the renamed folder and confirming restores the listing, shows the restart hint, and History labels a partial update made while the folder was missing "Fix the configured section roots" |

## UX and enterprise adoption checks (2026.1203.00)

- Automated contrast checks verify both `DarkTheme.xaml` and `LightTheme.xaml` against WCAG AA text contrast and 3:1 border/focus-ring thresholds, alongside `Follow Windows` theme resolution.
- Settings tests verify saving `Appearance and language` updates `settings.json` directly without triggering a CLI reconnect, and confirm `Ctrl+S` stays scoped to the knowledge-base path and CLI path fields.
- Service and ViewModel tests verify `AI tools and health` (`cortex doctor --json`, `cortex register --json`), `Background AI service` shared-daemon toggle/stop, and `Team profiles` export/import flows.

## Paired retrieval default checks (2026.1204.00)

- Search client and interoperability tests verify that `Auto (Default)` omits `--retrieval-mode` / `retrieval_mode` so Cortex's bilingual `hybrid` default applies automatically over both the shared daemon pipe and the CLI.
- Startup handshake and compatibility tests verify `MinSupportedCliVersion` requires Cortex `2026.1204.00` or newer.
