# Cortex Companion

English | [Français](README.fr.md)

Cortex Companion is the Windows application of Cortex.
It searches your documents: a folder on your computer and, if you add them, Confluence pages.
You do not need a terminal or a settings file.
You update the search with one button, or on a schedule.
It can connect your AI tools to the same documents.

## Install

The Cortex installer installs Companion: follow [Windows installation](https://github.com/VBlackJack/Cortex/blob/main/docs/en/windows-install.md).
Start the installer from File Explorer.

## First use

Open **Cortex Companion** from the Start menu.

The installer has chosen your documents folder and connected your AI tools.
**Home** says **Your documents are not ready to search yet**.
Do one thing: update your documents.

### 1. Update your documents

1. Put your documents in your folder. Cortex reads Markdown (`.md`) and PDF files.
2. On **Home**, select **Update my documents**. Companion opens **Synchronization**.
3. Wait for **Your documents are up to date**.

The first update can take a while. You can keep working.
If you read **No document was found in this folder**, the folder holds no Markdown or PDF file.
No folder chosen, or another one wanted? In **Settings**, under **Documents folder**, select **Browse**, then **Save the folder**.

### 2. Restart your AI tools

Close your AI tools and open them again. For a tool installed later:

1. On **Home**, select **Connect an AI tool**.
2. Select **Connect my AI tools**.
3. Restart the AI tools that Companion names.

### Search

1. Open **Search**, or use the box on **Home**.
2. Type your question in **Question or keywords**.
3. Press `Enter`.
4. Select a result to read its preview.
5. Select **Open the source**, or double-click the result.

**Copy the excerpt and its reference** copies the text and where it comes from.
**Filters** narrows the search.
If you edit the question, the results stay until you search again.

### Keep it up to date automatically

1. Open **Schedule**.
2. Choose **Every day** or **Every hour** under **Frequency**.
3. Set **Start time (HH:mm, for example 12:30)**.
4. Select **Turn on automatic update**.

It runs while your Windows session is open.
It reads new Confluence pages first, then your documents folder.
Confluence is read about once a day, and sooner after a change of your sources, even with **Every hour**.
To stop it, select **Turn off automatic update** on the same page, then confirm.

## The seven pages

- **Home**: the state of your documents, one main action, a search box and **To look at**.
- **Search**: your question, the results and a preview.
- **My sources**: your documents folder and your Confluence pages.
- **Synchronization**: the steps of the update in progress, and the last update.
- **History**: what each update did, and why something failed.
- **Schedule**: the automatic update.
- **Settings**: folder, AI tools, appearance and language, connection to Cortex.

## Confluence pages

1. Open **My sources**.
2. Select **Add Confluence pages** (or **Add pages** if you already have some).
3. Paste the address of a page or a space in **Confluence link**.
4. If **Type of documents** shows under the link, choose it now. The space keeps this choice.
5. Select **View the documents to add**. If Companion asks for the **Space key**, type it under the link and select the button again.
6. If Companion asks for your access, fill in **Access token expiry date** and **Confluence access token**, then select **Save and continue**.
7. In the window that opens, choose **This page only**, **Page and subtree**, or the whole space.
8. Check the number of pages, then select **Save and update**.

If the space is already in **My sources**, choose the same option as before, or the whole space: Companion refuses a mix.
If the page is already covered, a second window asks you to choose **Widen the source** or **Replace the selection**.

**Save for later** keeps your choice without downloading.
To change a space later, use **Change** or **Remove from Cortex**.
After **Remove from Cortex**, select **Update my documents**: the pages leave the search then.
Nothing is ever changed or deleted in Confluence.

Where your data goes:

- Your access token is kept in Windows Credential Manager. Cortex writes it to no file and sends it only to your Confluence server.
- Your documents folder is read where it is. Companion uploads none of it.
- The search index and the search activity totals stay on your computer.
- Companion contacts GitHub only when you select **Check for updates**, under **Versions and updates** on **Home**.
- An AI tool that you connect may send what it reads to its own service.

## When something goes wrong

1. Read the banner on **Home**. It says what is wrong and offers one button.
2. Read **To look at**. Each line has its own button.
3. A red banner with **Open the log folder** means that an action did not finish. Try again first. If it happens again, select **Open the log folder**.
4. In **History**, open **What happened** under an update that failed or is incomplete.

Technical details:

- **Technical details**, at the bottom of **My sources** and of **Synchronization**.
- **Copy the technical details**, in **History**, inside **What happened**.
- **Copy support report**, under **Diagnostic** in **Settings**. Select **Check** under **AI tools** first: **Diagnostic** shows after the check. The report holds no document content.
- **Technical details of the Windows task**, in **Schedule**.

Logs are in `%LOCALAPPDATA%\CortexCompanion\logs`.

If Cortex is not found or answers too slowly:

1. Open **Settings**, then **Connection to Cortex**.
2. Check **Path to cortex.exe**. The installer puts it in `%LOCALAPPDATA%\Programs\Cortex\cortex.exe`. If Cortex is too slow, choose a longer time in **Time allowed for Cortex to answer (seconds)**.
3. Select **Save and connect**.

## Keyboard

| Key | Action |
|---|---|
| `F5` | Refresh the page (every page except Search). It works once a button or a field of the page is active; right after using the menu, select **Refresh** at the top of the page instead |
| `Enter` | Confirm the field: question, link, token, folder, program path, start time. On a result, open its source |
| `Down arrow` | Go from the question to the first result |
| `Ctrl+S` | In Settings: save the folder, or save and connect, from their path field |
| `Tab` / `Shift+Tab` | Move between controls; the focused control is outlined |
| `Esc` | Stop a search; in My sources, stop reading pages or close the form; close a dialog without confirming |

## For developers

### Build and test

Requirements: Windows and the .NET 10 SDK.

```powershell
dotnet restore CortexCompanion.sln --locked-mode
dotnet list CortexCompanion.sln package --vulnerable --include-transitive
pwsh -NoProfile -File tools/ci-csharp-style.ps1
dotnet format CortexCompanion.sln --verify-no-changes --no-restore
dotnet build CortexCompanion.sln -c Release --no-restore -warnaserror
dotnet test CortexCompanion.sln -c Release --no-build --no-restore
```

- Implicit C# `var` declarations are refused. Enable the pre-push gate once per clone: `git config core.hooksPath .githooks`.
- Tests guard layout values, colors, contrast, user-facing text, typography and the labels quoted in the documentation.
- The smoke test opens the real window on the current desktop.

See the [validation guide](docs/validation.md) for the manual checks.

### Contracts with Cortex

- Companion drives `cortex.exe` through its JSON commands. It accepts no Cortex older than the one it ships with.
- `%LOCALAPPDATA%\CortexCompanion\settings.json` holds Companion's own settings: the path to `cortex.exe`, the time limit, the theme and the language.
- The documents folder, section folders and server mode are read and changed only through `cortex config`, with compare-and-swap.
- Confluence settings live in `%APPDATA%\Cortex\confluence.toml`, written by a locked, validated, atomic writer. The token is never in it. A `base_url` that is not `https` outside loopback is refused.
- Updates run in a separate process that outlives the window. Stopping one only reaches a process whose recorded identity still matches.
- Removing or replacing something asks for confirmation first: pages, collection mode, section folder, running update, scheduled task.

### Interoperability proofs

Ten Python scripts under `tests/interop/` check what Companion and Cortex share.
The `interoperability` workflow of both repositories runs them on each push and pull request.
It uses the peer branch of the same name, else `main`; the manual `peer_ref` input selects another one.

| Script | What it checks |
|---|---|
| `lock_interop_proof.py` | Each side refuses the configuration lock held by the other |
| `renderer_differential_proof.py` | C# and Python write the same Confluence settings bytes |
| `search_contract_proof.py` | Search results and methods |
| `confluence_contract_proof.py` | Resolve, preview, pages, catalog and status documents |
| `daemon_and_server_contract_proof.py` | Server mode and shared service state |
| `stats_and_profile_contract_proof.py` | Activity totals and team settings |
| `status_contract_proof.py` | Index status reports |
| `doctor_and_clients_contract_proof.py` | Health checks and AI tool registration |
| `cli_surface_proof.py` | Cortex parses every command line that Companion builds |
| `daemon_pipe_proof.py` | Search and cancellation on the real shared service |

To run them locally you need `dotnet`, a Python with the Cortex dependencies, and a Cortex checkout in `../Cortex` (or `CORTEX_CHECKOUT`).

```powershell
dotnet build tests/CortexCompanion.LockProbe/CortexCompanion.LockProbe.csproj
Get-ChildItem tests/interop/*_proof.py | ForEach-Object { python $_.FullName }
```

A script that fails exits with a code other than `0`.

The manual `release-pair` workflow checks one exact pair of commits (`cortex_sha` and `companion_sha`). It does not certify an installer.

### Packaging

The Cortex installer uses this self-contained payload:

```powershell
dotnet publish src/CortexCompanion/CortexCompanion.csproj `
  -c Release `
  --no-restore `
  -p:PublishProfile=win-x64 `
  -o artifacts/publish/win-x64
```

- `CortexCompanion.exe --version` writes the build version to redirected standard output and exits `0`.
- `CortexCompanion.exe --uninstall-cleanup` deletes only Companion's own scheduled task. It exits `0` with `cleanup=deleted`, `cleanup=absent` or `cleanup=foreign-preserved`, and `1` with `cleanup=failed`.
- The payload carries the license notices. Publishing fails if one is missing.

Licensed under the Apache License 2.0.
