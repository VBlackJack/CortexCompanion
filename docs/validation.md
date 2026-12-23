# Companion validation guide

[Français](validation.fr.md) | English

[Back to the README](../README.md)

## Automated checks

```powershell
dotnet restore CortexCompanion.sln --locked-mode
dotnet build CortexCompanion.sln -c Release --no-restore -warnaserror
dotnet test CortexCompanion.sln -c Release --no-build --no-restore
dotnet build tests/CortexCompanion.LockProbe/CortexCompanion.LockProbe.csproj --no-restore
Get-ChildItem tests/interop/*_proof.py | ForEach-Object { python $_.FullName }
```

The interoperability proofs expect a Cortex checkout with its dependencies in `../Cortex` (or `CORTEX_CHECKOUT`).
The `release-pair` workflow runs them on two exact commits. It does not certify installer bytes.

## Window smoke test

```powershell
$env:CORTEX_VISUAL_ARTIFACTS = Join-Path $PWD 'local/visual-validation'
dotnet test CortexCompanion.sln -c Release --no-restore --filter FullyQualifiedName~MainWindowSmokeTests
```

It opens the real window with a temporary configuration and made-up content.
It exercises the main button of Home, Search and its filters, My sources and its dialogs, Settings, History, Schedule and the failure banner.
It saves pictures at 100, 150 and 200 percent. These are renderings, not a Windows scaling change.

## Manual scenarios

### First use and Home

| Scenario | Expected |
|---|---|
| Start with no documents folder | The banner offers **Choose my folder**; under **Getting started**, **1. Choose your documents folder** and **2. Prepare your documents for search** are to do |
| Save a folder, then select **Update my documents** | The banner ends on **Your documents are up to date** and the first steps disappear |
| Select **Refresh** | **Checking...** shows while the check runs |
| Make a check fail | Home keeps the last report and says when the last successful check was |
| Let the automatic update run with the window open | Home follows it by itself |
| A schedule that needs saving again | **To look at** shows **The automatic update must be saved again** with **Open Schedule** |
| Open **Versions and updates**, select **Check for updates** offline, then online | Failure says so; success shows the stable version; **Open the official download** opens a browser and installs nothing |
| Fail an update, after an earlier successful one | Home shows the failure, not the old success |
| Start without Cortex | The banner offers **Open settings**, which leads to the field **Path to cortex.exe** |

### Search

| Scenario | Expected |
|---|---|
| Search, then edit the question | Results stay and a line says which question they answer |
| Select a result, then **Copy the excerpt and its reference** | A confirmation shows; the clipboard holds excerpt, title and source |
| Open **Filters** | **Notes (.md)** and **PDF files and Confluence pages**; methods **Automatic**, **By meaning**, **By meaning and words**, **Most precise, slower**; a section list only when chosen sections are indexed |
| Find nothing | Only useful offers: **Clear the filters**, other words, or **Update my documents** |
| Select **Stop** or press `Esc` during a search | The search stops |
| Search twice with the shared service stopped | The service starts after the first answer; the next one is faster; it later stops by itself |
| Get no result, a less well sorted result, a timeout, a failure | Each has its own sentence; a failure shows no old result |
| Select a result whose file is gone or whose target is not allowed | A sentence explains why it does not open |
| Drag the line between results and preview, then move it with the keyboard | Both stay usable |

### My sources

| Scenario | Expected |
|---|---|
| Open with no documents folder | **Choose my folder** comes first |
| Select **Add Confluence pages** and paste a wrong link | The error shows under **Confluence link** |
| Paste a page or a space link | **View the documents to add** asks for access only when it is missing or refused; the link stays |
| Choose a scope and select **Save for later** | Nothing is downloaded |
| Choose a scope and select **Save and update** | Download first, then the documents; a failed download is not reported as success |
| Paste a page that a source already covers | The scope window says so, then offers **Widen the source** and **Replace the selection** with the documents added and removed |
| Select **Change**, then cancel | Nothing is written |
| While a page tree loads, cancel or press `Esc` | Reading stops and your choices stay |
| Remove a source, then **Undo the last removal** after another change | The restore is refused |
| Fail to read the sources | The last list stays, with **Try again** |
| Paste a link without a space key | Companion asks for **Space key** |
| Cancel after **View the documents to add** | No source is added and the link stays |
| **Load the pages in this space**, then search a page | Its parents stay visible and checked pages stay checked |
| Change a selection | The confirmation shows the pages before and after, and the documents really added or removed |
| Save an invalid additional link, then retry | Scope, pages and link are restored; a configuration changed meanwhile restores nothing |
| Remove a page that another selection covers | The confirmation says it stays, or that this could not be checked |
| Paste a page of a source that follows the whole space | Only **Replace the selection** can be chosen |
| Remove the last source, then update | The originals stay in Confluence and search follows |
| Select **Reconnect Confluence** after a failure | A valid date is required; the failed action resumes without a second source |
| Select **Open in Confluence** on long titles | The browser opens the page; titles wrap |

### Synchronization and closing

| Scenario | Expected |
|---|---|
| Update without Confluence | No download step |
| Update with Confluence | **Download from Confluence**, then **Add the documents to the search** |
| Fail the download | The documents are still updated and the download sentence stays |
| Select **Stop** under the step in progress | A question asks; **Keep running** changes nothing; a stopped step reads **Stopped** |
| Open **Run one step only** | Only with Confluence: **Download from Confluence only** and **Add the documents to the search only** |
| Close the window during a download that still has the documents step to start | **An operation is in progress** asks **Stay** or **Close** |
| Close the window during the last step | No question; the step continues |
| Start a second update | Companion says another one is running |

### History

| Scenario | Expected |
|---|---|
| Look at successful, partial, failed, stopped and unfinished runs | Each keeps its own result; missing evidence is never a success |
| Open **What happened** | Files and reasons in words; a long list ends with the number of others |
| Look at the newest result | At most one button, such as **Try again** or **Reconnect**; older results offer none, except **Reconnect** under a documents run whose download was refused |
| Select **Copy the technical details** | **Technical details copied.** shows beside the button |
| Read a damaged record | The other records stay readable |

### Schedule

| Scenario | Expected |
|---|---|
| Choose **Frequency** and a start time, then **Turn on automatic update** | **Automatic update is on** with the next run |
| Change the schedule, then select **Save the schedule** | The new time is used |
| Run it with the documents folder missing or empty | The run is not a success |
| Run it with a failed download | The documents are still updated and the download reason is kept |
| Set a Windows variable that differs from the saved one | Companion refuses and says to close it and open it from the Start menu |
| Select **Turn off automatic update** without Cortex | It can still be turned off |

### Settings

| Scenario | Expected |
|---|---|
| Edit the documents folder | **Save the folder** and **Cancel** appear; `Ctrl+S` works from that field |
| Select **Connect my AI tools** | The tools to restart are named; a refused tool is named and **Diagnostic** says why |
| An AI tool does not answer in time | It is not offered for connection; **Check again** is |
| Select **Stop the shared service** | A question asks first and says what is running, or that this is unknown |
| Change theme or language, then **Save appearance and language** | The language applies at the next start |
| Import a team file that changes the Confluence server | The confirmation lists old and new values |
| Mount a section elsewhere, rename that folder, refresh | The section is reported as not found, on Home too; **Mount elsewhere** repairs it; **Use the default location** brings it back |

## Still to check by hand

The automated suite does not prove these:

- the whole keyboard path, up to opening a source;
- what Narrator announces for empty, degraded and failed searches;
- moving the window between displays at 100, 150 and 200 percent;
- resizing with long titles, excerpts and messages;
- a real Confluence account.
