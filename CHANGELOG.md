# Changelog

## [Unreleased]

## [2026.1223.00] - 2026-12-23

### Added

- Search from Home, and see under "To look at" what needs you, each line with its own button.
- Update all documents automatically, not only Confluence: the schedule now downloads new Confluence pages when Confluence is set up, then adds new and changed documents of your folder to the search, and it works without Confluence. Existing schedules gain this without being recreated. Each run now reads your whole documents folder: with an hourly schedule and a large folder, prefer once a day. Confluence is read about once a day, and sooner after a change of your sources.
- Follow an update on Synchronization: its steps with their progress, what the last update did, and what closing the window would cost.
- Show unexpected failures in a red banner above every page, with a button that opens the log folder.

### Changed

- Require Cortex `2026.1223.00` or newer (`MinSupportedCliVersion`) for `cortex status --json`, which Home and Search read.
- Home says in one banner how your documents are, with one useful action, and follows updates started by the automatic update or another program: while one runs, Home and Synchronization say so instead of asking for one. The five-step guide is now two first steps, shown until they are done.
- The schedule page is named "Schedule". It says whether the automatic update is on, when it runs next and how the last one ended; the details of the Windows task are folded away. Home says when an automatic update was cut by Windows while it read your documents. The proposed start time is 12:30.
- Search keeps the results on screen while the question is edited and says which question they answer. Filters sit behind one "Filters" header that counts the active ones, the methods have plain names, the section filter appears only when chosen sections are indexed, and each result shows its title, path, date and a readable excerpt.
- In shared mode, or after a first answer, Companion starts the shared service in the background so that the next searches answer faster.
- One update at a time runs, from Home and from My sources alike: Confluence download when set up, then the documents folder. A failed download no longer stops the documents folder from being updated.
- Closing the window asks a question only when a step would be lost.
- History says in words what each update did and names the files that could not be read and why. Only the newest update offers an action, a failed download keeps its own button even when the documents were updated, and a scheduled update and its indexing are one line. The last 30 automatic updates are kept, and the last 30 downloads and document updates together.
- My sources asks for the documents folder first when none is chosen. The add form opens only when asked, and a wrong link is reported under its field.
- Settings offers saving the folder only when it changed, and stops offering to connect AI tools once a check found them all connected.
- Plain words everywhere: "access token" instead of "PAT", "shared service", "team settings", "AI tools". Most internal codes and messages moved under the technical details.
- The same quiet frame on every page: one page header, one button style, one banner style, icons in the navigation, and dialogs that fit small screens and follow the theme.
- The first page shows the true state of the documents at start and does not report a problem before it knows one. Going back to Home or Settings asks Cortex again only when the last read is old.

### Fixed

- Say when an action failed instead of only writing it to the log, and explain an unexpected error before the application closes. A failed save can no longer look like a success.
- Stopping an update ends the whole update and is not reported as a failure.
- A run cut by a shutdown no longer stays in the history storage for ever.
- A download that could not read some pages is no longer reported as done, and says how many.
- The schedule can be turned off without Cortex.
- The question asked before stopping the shared service uses its current state, and an unknown state is never called idle.
- Programs opened from Companion no longer keep its folder in use.

## [2026.1205.00] - 2026-12-05

### Changed

- Require Cortex `2026.1205.00` or newer (`MinSupportedCliVersion`) for the paired release that adds the `cortex profile apply` connection-change flags used by the team profile confirmation, and makes Cortex output UTF-8 on pipes.

### Security

- Show and confirm changes of Confluence server or Windows credential entry when importing a team profile: the confirmation now lists the old and new values and warns that the stored credential will be sent to the new server. The profile is copied to an application-owned folder and hashed, and exactly the previewed file is applied (the hash is checked again before apply; a changed copy is refused). Pairs with the matching Cortex release, whose `profile apply` command adds the connection-change flags this relies on.

### Fixed

- Fix the `AI tools and health` card always reporting a failure: `cortex doctor` output now has its own size limit instead of the shared, smaller one.
- Stop reporting a successful AI client registration as a failure when the follow-up health check fails; the health check failure is now shown as a separate warning.
- Stop standard error output from invalidating a complete result written to standard output; standard error is now decoded leniently and only a bounded tail is kept.
- Show localized, readable error messages when a team profile preview, import, or export fails, instead of raw English CLI text (details stay in the log).
- Harden sync reliability: cancelling a run keeps a result the worker wrote meanwhile, a worker whose state files cannot be written is stopped instead of left untracked, the detached sync worker records a failed result on an unexpected exception (the scheduled worker logs it and exits with code 1), and `daemon stop --wait` no longer times out before Cortex's own drain wait.
- Make the status messages for incompatible Cortex versions, search failures and shared background service states plain-language and localized (EN and FR), give repeated row buttons and the source tree accessible names, throttle sync progress announcements for screen readers, and show an unsaved-change notice when the theme is previewed but not yet saved.
- Stop test runs from writing into the real per-user log directory: the test assembly now redirects the file logger to a temporary folder, with a test asserting nothing reaches the user log.
- Add tests for the daemon client security checks: opening reply validation (rejected status, fingerprint mismatch, version below the floor, non-positive pid, malformed JSON) and the pipe peer SID check against a local pipe, including a foreign SID.
- Fix documentation drift: UI labels quoted in the README and validation guide now match the current interface strings, the changelog entries for 2026.1203.00 name the right profile command (`cortex profile apply`) and saving behavior, the keyboard table documents that `F5` does not apply on Search, and the acceptance scenarios headings no longer name a past release.


## [2026.1204.00] - 2026-12-04

### Changed

- Require Cortex `2026.1204.00` or newer (`MinSupportedCliVersion`) for the paired release where Cortex switches default search retrieval to bilingual `hybrid` (`Auto (Default)` inherits the new default automatically).

## [2026.1203.00] - 2026-12-03

### Added

- Add Light, Dark, and Follow Windows theme support (`LightTheme.xaml`, `ThemeService`, WCAG AA contrast verification) plus a top-level `Appearance and language` card in Settings with preference saving (via `Save appearance and language`) that does not reconnect the CLI.
- Add the `AI tools and health` card in Settings for read-only `cortex doctor --json` diagnostics, a copyable support report, and one-click client registration via `cortex register --json`.
- Add `Background AI service` controls in Settings and status visibility on Home for shared server mode (`cortex config set-server-mode`, `cortex daemon status`, `cortex daemon stop`).
- Add team profile import and export in Settings (`cortex profile export` / `cortex profile apply`) and local anonymized usage metrics in History (`cortex stats --json`).
- Add quick start-time preset buttons (`02:00`, `08:00`, `12:30`, `18:00`) and explicit `HH:mm` guidance in Confluence scheduling, plus step 5 (`Connect your AI tools (optional)`) in the Home getting-started guide.

### Changed

- Require Cortex `2026.1203.00` or newer (`MinSupportedCliVersion`).
- Unify terminology from `Local database` / `Base locale` to `Synchronization` / `Synchronisation`, simplify plain-language labels across Server, Team profiles, and Activity behind details expanders, and reorder the seven left-navigation items by daily frequency.
- Reorganize Settings with `AI tools and health` and `Appearance and language` promoted above collapsible `Sections`, `Team profiles`, `Confluence credentials`, and `Background AI service` expanders; collapse `Versions and updates` on Home unless an update is available.
- Compact the Search screen with auto-selection of the first result, double-click source opening, `Open` and `Copy` actions moved into the Preview pane, and refined 1px/2px layout borders; harmonize History heading and button styling with semantic success feedback.
- Buffer Windows named pipe line reads and observe stderr faults in `CortexDaemonClient`, update `Tomlyn` to `2.11.1` and `MSTest` to `4.5.3`, and run the shared daemon pipe proof in `release-pair`.

### Fixed

- Scope `Ctrl+S` in Settings to the document folder and CLI path fields instead of a view-wide shortcut that bypassed folder edits.
- Show empty-search recovery on degraded zero-hit searches and delimit CLI query arguments cleanly.

## [2026.1202.01] - 2026-12-02

### Changed

- Align the desktop payload and `MinSupportedCliVersion` (`2026.1202.01`) with the corrected paired Cortex publication. The 2026.1202.00 pair stopped in the Cortex Windows release workflow before anything was published.

## [2026.1202.00] - 2026-12-02

### Added

- Route desktop searches over the shared Cortex daemon Windows named pipe (`CortexDaemonClient`) with peer `TokenUser` SID verification, environment-fingerprint check, and `notifications/cancelled` cancellation, falling back automatically to the CLI process runner when the daemon is unavailable.
- Add a `Retrieval mode` selector (`Auto (Default)`, `Vector`, `Hybrid`, `Hybrid + Rerank`) and a localized latency summary on the Search screen, supported over both the shared daemon channel and the CLI (`--retrieval-mode`), with interoperability proof coverage.
- Stream catalog progress lines from Cortex `stderr` into the source selection dialog with localized 5-minute timeout guidance.

### Changed

- Require Cortex `2026.1202.00` or newer (`MinSupportedCliVersion`): desktop search over the shared daemon and the retrieval mode selector rely on the new daemon desktop channel and CLI retrieval-mode option.
- Add a repository-wide recursive typography guard and a weekly NuGet vulnerability audit in CI.

### Fixed

- Track the active synchronization monitor cleanly during `SyncViewModel.DisposeAsync`.

## [2026.1021.03] - 2026-10-21

### Added

- Show a Sections card in Settings that lists every indexed section with the folder Cortex reads it from, read through `cortex config roots --json`, marks the sections mounted outside the document folder, and warns when a section folder does not exist, since that section is then no longer indexed. The overview names the sections whose folder is missing and announces it. The card refreshes with the rest of Settings and on F5.
- Let each section be mounted on another folder ("Mount elsewhere", with a folder picker) or returned to its folder in the document folder ("Use the default location"). Both actions ask for confirmation, since they change what the next update indexes, and write through `cortex config set-root` and `cortex config clear-root` with the hash of the last listing: a configuration changed in the meantime reloads the sections and asks to choose again, and a saved change says that the applications using Cortex must restart. The interoperability proof now parses these three command lines with the real Cortex parser.
- Understand the `fix_configuration` sync recommendation, which Cortex emits when a configured section root is missing: History asks to fix the configured section roots instead of retrying, and a partial local update with that recommendation and both indexes healthy counts as a usable index, with a notice on the run result and the overview that a configured section could not be reached.

### Changed

- Require Cortex 2026.1021.03 or newer: the Sections card and the fix_configuration handling rely on the config roots commands and the new sync recommendation.

## [2026.1021.02] - 2026-10-21

### Changed
- Align the desktop payload with the corrected paired Cortex publication. The 2026.1021.00 and 2026.1021.01 pairs failed in the Cortex release workflow before anything was published.

## [2026.1021.00] - 2026-10-21

### Fixed

- Name the three scope choices of the add-source dialog after their visible headings, and give the dialog's Cancel button an explicit accessible name, so screen readers announce which scope is being confirmed.
- Name the loading and synchronization progress bars after their adjacent text, and name the add-source form after its visible header when it switches to reconnecting.
- Announce scheduling outcomes, the environment block and the missing-configuration banner through the live region, assertively when an operation fails, and announce source readiness and source-editor validation messages.
- Draw the theme focus ring on radio buttons, check boxes, expander headers, the search splitter, search results and source tree items instead of the near-invisible default dotted line.
- Theme the selection and hover colours of search results and source tree items, which kept the light system selection under light text.
- Theme the date picker field and its calendar popup, whose day numbers, day titles, month names and header rendered near-black on the dark surface and whose date text was light on a white field.
- Keep a scheduled task conforming after the interface language changes; the task description is now written in invariant English and no longer decides conformity.
- Show a localized sentence instead of the English configuration error, with the absolute profile path, when the Confluence configuration is invalid, locked, unsaved or unreadable; unsupported setting names are still listed, and the technical message goes to the log.
- Apply the same personal access token length limit to the Confluence connection field as to the settings field.
- Use the configured CLI timeout, instead of the 30-second default, when a local document update reads its configuration evidence and when the scheduled task checks the CLI version.
- Keep the real result of a save, a synchronization record or a source change when its temporary file cannot be removed; the leftover file is now logged as a warning.
- Translate the French "Tombstones" synchronization label, which was left in English.
- Treat a local update whose only errors are unreadable sources, reported by Cortex as partial with both indexes healthy and the `check_sources` recommendation, as a completed update: the overview counts the documents as ready and says how many sources could not be read, the run result says the same, and History asks to check the listed sources instead of retrying a synchronization that cannot succeed.
- Translate the French label of the Confluence personal access token field, which was left in English.

## [2026.0909.04] - 2026-09-09

### Changed
- Align the desktop payload with the paired Cortex installer release. Document indexing starts separately in Companion after installation finishes.

## [2026.0909.02] - 2026-09-09

### Changed
- Align the desktop and CLI compatibility floor with the corrected paired GitHub publication.

## [2026.0909.01] - 2026-09-09

### Changed

- Align the desktop version with the paired Cortex ingestion and multilingual search fixes. Document updates preserve the served generation when subtree enumeration fails and apply changed publication mappings on retry.
- Use Cortex's multilingual vector search default through the existing desktop search contract.

## [2026.0909.00] - 2026-09-09

### Added

- The documents folder card on My sources shows the saved path, never an unsaved one, and Home keeps the update times under its detailed status.
- One document update reads the Confluence sources then indexes, or indexes local documents directly without Confluence; a failed download stops it.
- Runs recorded before the folder and configuration were kept stay unconfirmed until a successful update, and an unreadable or changed configuration produces no readiness evidence.
- Unified local and Confluence source inventory with a guided document update action.
- Readiness-based home guidance, a persistent source-selection summary, and a resizable search preview with empty-result recovery actions.
- Progressive settings with a direct connection shortcut when Cortex is unavailable.

### Fixed

- Read large source catalogues with a dedicated bounded budget and reject truncated process output explicitly.
- Confirm local-only indexing without requiring a Confluence generation, and bind readiness to the saved folder/configuration across restarts.
- Keep selection-review preparation cancellable after the editor closes; cancellation preserves the draft without writing.
- Virtualize the bounded source tree and expand matching branches when filtering.
- Reconcile the paired English/French documentation labels.

- Cancel page-tree reads without losing the editor selection, and stop reads when the editor closes.
- Restore failed source-edit drafts on retry while the saved configuration is unchanged.
- Show recovery guidance above local synchronization actions.
- Save the document folder with Ctrl+S while its field has focus and mark unsaved folder changes.

## [2026.0908.01] - 2026-09-08

### Changed

- Refuse a Cortex older than 2026.0908.01, the one this build ships with. The pair moves
  together: that Cortex removes the stale generation a change of index mode left behind,
  and a Companion that drove an older one would run a synchronisation that keeps it.

### Fixed

- List a retained run whose sync report lacks a counter instead of hiding it behind an
  unreadable entry and an ERROR in the journal. A report written by an older Cortex may
  omit one of the five counters; the entry now keeps its status, errors and recommended
  action and says that detailed counters are not available.

## [2026.0908.00] - 2026-09-08

### Added

- Widening a source that tracks single pages to a page and its subtree makes every listed page a root; the review shows what that adds before anything is written.
- Offer to merge a page the source already collects instead of refusing it. The scope
  window says up front that the source collects the page, and once the scope is chosen a
  review shows the two merges side by side: widen the source, keeping everything it
  collects and adding the choice, or replace its selection with the choice alone. Each
  column lists the documents it adds and removes, measured on the page tree when it can
  be read, and a candidate that would change nothing cannot be chosen. The answer comes
  from the paired Cortex preview document, which now reports the coverage, so a page
  under a tracked subtree is recognised where the previous check saw only listed pages.

### Changed

- Refuse a Cortex older than 2026.0908.00, the one this build ships with: the preview contract
  changed, and the floor follows the shipped version by rule.

### Removed

- Drop the search-only version floor and the upgrade message it produced. The accepted
  floor is the CLI this build ships with, which already carries the search contract, so a
  second boundary below it could no longer refuse anything: a handshake that passed had
  cleared a later version. Search now follows the startup handshake alone, and the
  documentation says so instead of naming a version.

## [2026.0907.03] - 2026-09-07

### Added

- Prove every Cortex command line the desktop builds against the Cortex parser that runs
  it. The document proofs checked what Cortex answers, and nothing checked what the desktop
  asks: a renamed subcommand, a parent option moved after its subcommand or a dropped
  required flag stayed green on both sides and broke the desktop at run time. The probe now
  captures the sixteen lines from the code that builds them, and the proof parses each with
  Cortex, stopping before anything runs, then checks that every value landed in the slot the
  desktop meant it for. Verified to fail on a renamed subcommand, a renamed parent option, a
  renamed required flag, a renamed search option and a version flag that prints something
  other than the version. Both interoperability workflows and the paired release gate run it.

### Changed

- Refuse a Cortex older than 2026.0907.03, the one this build ships with. Nothing in this
  pair changes a contract, but the floor follows the shipped version by rule, and a test
  holds it there.

## [2026.0907.02] - 2026-09-07

### Added

- Say in the scope window when the page is already tracked. Whether it can be added depends
  on the scope chosen, so the answer cannot be settled before the question; showing it stops
  the user from choosing carefully and only then being refused.

### Changed

- Refuse a Cortex older than the one this build ships with. The floor had been left at
  2026.0808.00 while the product reached 2026.0907.01, so a mismatched pair reached the user
  as an unexplained parse failure instead of a version refusal. A test now ties the floor to
  the shipped version, and the handshake tests follow the constant rather than frozen
  literals, which is what had made raising it break seven unrelated tests.

### Fixed

- Let the page tree finish loading. Reading a whole space takes about two minutes on a
  large one, measured at 112 seconds over thirty requests for 5918 pages: past the default
  of thirty seconds, and inside the highest offered value by eight, which is no margin at
  all for a slower server. That read now has its own floor of five minutes,
  while every other command keeps the configured timeout; a timeout longer than the floor
  is still honoured.
- Say how far the page tree got when it does run out of time. Cortex reports its progress
  on the diagnostic stream, so the message names the pages read and the estimate instead of
  repeating the generic timeout advice.

## [2026.0907.01] - 2026-09-07

### Added

- Ship the interface in English as well as French. UiStrings.resx now holds English and is
  the neutral resource, the French set moves to UiStrings.fr.resx as a satellite, and the
  project declares NeutralResourcesLanguage so a Windows language Companion does not ship
  reads English rather than failing to resolve a string. Until now a single French resource
  set was the neutral one, so every machine read French whatever its language.
- Add an interface language setting, kept in settings.json and offered in Settings. It
  follows the Windows language by default and each language is named in its own language.
  The choice applies at the next start: several localized members are static formats parsed
  once when their type is first touched, so switching in place would leave part of the
  interface in the previous language. UiCultureBootstrap therefore reads the preference
  straight from the settings file at the top of Main, before anything reaches those formats,
  and treats a missing, locked, truncated or hand-edited file as no preference at all.
- Guard the two resource sets against drift: they must answer for the same keys with the
  same placeholders, and the typography guard now scans every UiStrings resource file rather
  than one named path.

## [2026.0907.00] - 2026-09-07

- Restore the contrast of the scope selection window. Its three options declared
  neither a style nor a foreground, so they fell through to the built-in control
  style and were painted in the system text colour over the dark background. A new
  theme guard now requires every RadioButton and CheckBox in a view to declare one.
- Stop presenting a CLI timeout as something else. Loading a page tree reported a
  tree error and blamed the network connection; the timeout advice promised an
  increase that reverts to the default for any value outside the offered choices,
  and now names the highest selectable delay instead.
- Carry the timeout fact on the CLI operation error, so the four places that present
  it no longer pass a hardcoded false and can reach the message that names the cause.
- Keep machine progress records out of the sentence read aloud in the live region.
- The paired Cortex measures a Confluence scope with indexed counts, so adding a source in a large space answers in about a second.

## [2026.0906.02] - 2026-09-06

- Put My sources first, add source/title filtering and searchable remote page trees.
- Show conservative publication/index readiness and effective before/after document
  differences, with explicit unavailable measurements.
- Add save-and-update, save-for-later, CAS-protected session removal undo and
  persistent recovery actions, including expiry validation during reconnection.

- Visible My sources cards with a prefilled selection editor, explicit common
  scope, confirmed page/space removal and browser links to original content.
- Best-effort remaining subtree coverage check before individual root removal.
- Collect/index follow-up for saved changes and a useful route for already covered pages.
- Preserve the distinction between a missing allowlist and an explicitly emptied
  allowlist, including last-source removal. Requires the paired Cortex change.
- The page tree is limited to 10,000 pages and a partial read is never shown as complete.
- Removing a source never deletes the originals in Confluence, and reconnecting resumes the failed action without adding the source twice.

## [2026.0906.01] - 2026-09-06

### Added

- Single page-or-space link flow with inline credential recovery, measured scope
  confirmation, isolated preview settings and one atomic source write. Cancellation
  and authentication errors leave configured sources unchanged.
- Guided collection followed by indexing only after an observed successful run,
  with separate progress and search navigation.

- Home overview with observed indexing and collection times, next scheduled run,
  current activity, and a contextual next action.
- Four-step getting-started guide that uses saved configuration and observed
  indexing outcomes, with optional Confluence setup.
- Retained manual and scheduled operation history with explicit partial,
  cancelled, unconfirmed and unreadable outcomes, exact available counters,
  error samples and recovery navigation.
- History keeps ten completed runs of each kind and reads at most 100 run folders of each; published files count additions and modifications together.
- On-demand stable release checks showing both installed versions and the
  available version, with navigation to the official combined installer.
- Search preview and explicit excerpt/reference copying; advanced filters
  start collapsed and leave more space for results.

### Fixed

- Successful local-only indexing now exposes its observed completion timestamp
  without claiming that a Confluence generation has been indexed.

## [2026.0906.00] - 2026-09-06

### Added

- Search destination with section/source filters, bounded excerpts and explicit
  source opening through Cortex's versioned JSON contract. This requires a Cortex
  build that provides `search --json`.
- Separate publication and successful indexing observations, using the current
  generation pointer and bounded durable Companion run history.
- Python/C# search contract proof and a manual `release-pair` workflow accepting
  two immutable commit SHAs.
- Recovery checks for an exited worker, invalid search responses and stale result
  clearing, plus keyboard traversal and WPF rasterization checks.

### Fixed

- Keep unsaved knowledge-base and scheduling edits across refresh and navigation.
- Gate desktop search on Cortex 2026.0906.00 or newer, independently of other features.
- Support search cancellation, retain executed criteria and discard obsolete results.
- Explain unavailable source opening, expose indexing freshness and link recovery actions.
- Direct first-time Confluence authentication to the graphical configuration screen.

- Continue draining process output after log persistence fails, preserving the
  child exit code and reporting capture failure separately.
- Canonical empty page selections now match Cortex's TOML renderer, including
  schema-v3 coverage.
- Search failures always replace the running status with an actionable error.
- Long navigation labels wrap, and search controls use the shared theme.

### Documentation

- English and French guides describe compatibility, freshness evidence limits,
  local tests, exact paired-commit validation and remaining manual accessibility
  and physical DPI checks.
