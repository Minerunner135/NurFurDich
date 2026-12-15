# Nur Für Dich

A Windows study app for IT apprentices. Bring your course files together, ask an optional AI tutor about a passage, then turn the answer into a flashcard. You can read documents, practise and take timed mock exams offline.

[Download Alpha 1 for Windows x64](https://github.com/Minerunner135/NurFurDich/releases/tag/v0.4.0-alpha.1) · [What's new](CHANGELOG.md#040-alpha1) · [Privacy](PRIVACY.md)

## Our philosophy

> Does this make studying easier, or just give the app more features?

- **Start quickly.** Open a workspace and drop in a handout. Setting up a tutor can wait.
- **Keep up with the learner.** Make it quick to find a passage, switch between a document and a chat, and pick up where you left off.
- **Keep it simple.** Put the next useful action close to the work. Leave advanced settings out of the way until you need them.
- **Make answers easy to check.** Link explanations to the original PDF page and flag information that comes from outside the course.
- **Give learners control.** Keep study files on their device, explain what leaves it and make estimated AI costs visible.
- **Polish the small things.** Keep drafts when switching chats, keep the page still as replies arrive and make long answers easy to read.

[Quick start](#quick-start) · [Study tools](#from-a-handout-to-a-practice-session) · [Tutor setup](#tutor-and-source-access) · [Backups](#local-files-and-recovery) · [Build](#build-and-check-the-source)

## Quick start

You'll need an x64 PC running Windows 11 or Windows 10 version 2004 or later. The portable ZIP includes the .NET runtime.

1. Download `NurFurDich-v0.4.0-alpha.1-win-x64.zip` from the [release page](https://github.com/Minerunner135/NurFurDich/releases/tag/v0.4.0-alpha.1). This preview is unsigned. Check the download source and compare the ZIP's SHA-256 with `SHA256SUMS.txt` before opening it.
2. Extract the ZIP into a new folder and run `NurFurDich.exe`. Choose **English** at first launch or in **Settings** to match this guide. The default interface mixes English navigation with a German study chat. A fully German interface is also available. Imported text keeps its original language.
3. Select **Create workspace**, name your course and drag a PDF into **Materials**. Choose **Open reader** to start studying.

**Upgrading from 0.3.0?** Close all running copies and back up your library first. Leave room for a working copy and a full backup. The first launch can take longer while the app copies and verifies your files. Continue in 0.4.0 after the switch. Changes made later in the older version stay in its separate library.

## From a handout to a practice session

Suppose you have a networking exam next week. Open the subnetting handout, highlight a worked example and write down the step you find confusing. With the [tutor connected](#tutor-and-source-access) and PDF search enabled, ask in **Study chat**:

> How does the example on page 4 get from a /26 prefix to 64 addresses?

Open the citation to check the calculation. Use the actions below the answer to copy it, save it to your notes or turn it into a flashcard. You can also write your own cards offline in **Study → Cards**.

### Workspaces and materials

**Overview** shows the current workspace and up to three others. Resume a recent chat, document, note or objective from the panels below. **Workspaces** lists every course. Use the three-dot menu on a card to rename, change the cover, export or delete a workspace.

| Task | How it works |
| --- | --- |
| Import files | Drag PDF, DOCX or PPTX files into **Materials** or **Study chat**, or choose **Import files** in **Materials**. Import up to 12 files at once, each up to 40 MiB and 750 pages, sections or slides. The app copies files locally and skips duplicate content within a workspace. |
| Read and organise | Use **Move to folder** to group files. Word and PowerPoint open as text by section or slide, without the original layout or images. |
| Annotate and search | Select text in the preview to highlight it or add a comment. Search uses selectable text. You can view image-only scans without text recognition. Notes save automatically. Unsent chat drafts stay in memory while the app is open. |
| Repair a missing copy | Saved text remains available. Import the identical file again to restore the local copy and keep citations intact. |

### Learning objectives

Open **Objectives** next to **Study chat**. A new workspace shows **Not generated yet**. Use **+** to add a goal yourself, or choose **Generate objectives** to review the files and confirm an analysis.

1. **Find official objectives.** The app looks for explicitly listed goals first. It checks quotes against saved page text. Transcriptions from images depend on model recognition.
2. **Connect the material.** A second pass links exercises and explanations to official goals. The tutor generates new goals only for material the existing list leaves uncovered.
3. **Group by assessment.** Some courses label assessments **LB 1**, **LB 2** and so on. Explicit labels take priority. When several assessments exist, the app uses their descriptions to suggest where other goals belong. Courses without these labels get one list.

Suggested assignments are marked. Use **⋮** to change a goal's assessment without losing the original wording or source links. A refresh keeps your corrections when the goal and assessment still match. Older lists use local clues such as theory and practical assessment descriptions. Ambiguous items remain **Unassigned**.

The list keeps source details in the background. To explore a goal, enable **Document source search** and ask in **Study chat**, for example, “Explain objective 2 from LB 1.” The tutor can receive the matching goal and selected PDF passages.

**When materials change**, use **Refresh** for a full analysis or **Analyse one file** to check a new file against saved evidence. Cancelling or encountering an error preserves the previous list. Removing a file clears its links and goals supported only by that file. Restoring a ZIP reconnects links to the restored copies.

<details>
<summary>What objective analysis sends and how it is billed</summary>

Analysis uses [GPT-6.3 Astra](https://developers.openai.com/api/docs/models/gpt-6.3-astra) through your selected connection. The app checks access to `gpt-6.3-astra` first and stops if unavailable. Your chat model and chat sharing preferences stay unchanged.

After confirmation, the app sends document names and text from the active workspace to OpenAI in batches, including Word and PowerPoint text. It also sends rendered images of selected pages, including scans and pages with substantial images. It excludes chats, drafts, notes and other workspaces.

Analysis can require several paid requests. API mode uses the local monthly budget and estimates costs at the linked standard model rates. Plan mode uses the connected account's allowance.

</details>

### Practice, cards and exams

Open **Study** and choose an activity.

| Section | What you can do |
| --- | --- |
| **Practice** | Start a skills check, follow guided practice or revisit a topic. The play button beside a goal opens it directly. Compare your answer with an offline checklist. Self-ratings guide later reviews. |
| **Cards** | Write a question and answer. Reveal the answer, then rate your recall. Previous results and your rating set the next review for ten minutes, six hours or one to thirty days later. |
| **Exams** | Record dates, duration, weight, allowed aids and an optional assessment label. The learning plan prioritises goals based on recent performance. |
| **Memory** | Review study observations alongside the passages behind them. Suggestions and sharing are separate switches, both off by default. Up to 12 approved observations can accompany a tutor question. The notes chat stays separate. |

Tutor-generated exercises and corrections need PDF search and supporting passages. Review what will be sent before confirming. A goal reaches the secure level after three tutor checks scoring at least 80% across more than one day.

Timed mock exams save answers as you work and lock them at the deadline, even after a restart. Mark your answers with the checklist. The practice grade is `1 + 5 × points earned / possible points`, rounded to one decimal. The weighted estimate uses the latest result for each graded exam. These grades are for practice only.

## Tutor and source access

Open **Settings → Tutor → Connection**, choose a connection and select **Save settings**.

- **ChatGPT plan (Work & Codex)** — Select **Continue with ChatGPT**, sign in through your browser and choose an available model. The app stores the encrypted session separately from the library. [Plan usage guide](https://help.openai.com/en/articles/20001542-using-your-chatgpt-plan-in-other-apps-and-sites)
- **OpenAI API key** — Enter your key, model ID, token prices and monthly budget. The key goes into Windows Credential Manager. The app estimates costs from the prices you enter. [API pricing](https://openai.com/api/pricing/)

### Asking about a PDF

You can chat, play games and plan your studies without sharing documents. Factual course questions require PDF evidence by default.

Enable **Document source search** in **Settings → Privacy** or use the **Sources** control in **Study chat**. The switch starts off and applies to all workspaces. Each search stays within the active workspace.

- **What gets searched?** The app searches saved PDF text and can recognise scanned text locally using Windows. It sends selected passages to OpenAI. A short handout may fit in full. An overview of a long document uses samples. The built-in read-only MCP tool can search again. **Test MCP connection** checks the local server without sending a tutor request.
- **What context is included?** The question and up to 100 previous messages from the same chat help the tutor interpret follow-ups. The notes chat uses its own history and excludes the notes editor unless you quote it.
- **How are sources checked?** The app compares supporting quotes for each section with the supplied passages. If evidence is missing, it asks for a page or keyword. If a follow-up is misunderstood, name the topic or page. Always check important interpretations against the original.
- **Can I ask for outside knowledge?** Start with `/general`, for example `/general Explain DNS using an everyday analogy.` Permission lasts for one reply. With sharing on, the app still searches available PDFs. A grey note flags unverified outside information.

### Chat controls

Pin a chat from its three-dot menu. Right-click a question to edit it in a separate variant. Regenerating an answer preserves the original chat too.

Attach one PNG or JPEG to a text question with the paperclip or paste it from the clipboard. The image goes with that question only. History retains the text. Reattach the image if a variant needs it.

The reader renders common LaTeX expressions locally, including fractions, roots and powers. Unsupported expressions remain visible as text.

### API budget

**Settings → Tutor** separates estimated usage from reservations for requests with unknown final costs. Both count towards this library's local limit for the current UTC month.

To reconcile an interrupted request, check the provider's usage records, select **Review reservations…** and enter the verified cost in USD. Enter zero only if you confirmed there was no charge. This updates the local estimate only. Older imported charges retain their original values.

## Local files and recovery

### Find your library

Open **Settings → Privacy** to see the active folder. On first launch the app creates `NurFurDich-Data\v2` in Windows Documents, with a fallback under `%LOCALAPPDATA%`. If it finds more than one library it can ask which to open. Compare the paths, dates and workspace counts. If a drive is missing, reconnect it and wait for sync before retrying.

An upgrade keeps the previous library intact. Allow space for a new working copy and a complete backup. The new folder contains `Before-upgrade-*.zip` and `Upgrade.txt`. Follow that file to recover a whole library. The **Restore ZIP** action below imports a single workspace.

`Workspaces.json` stores chats, notes and extracted text. Imported files live under `PDF` and `Documents`, with study observations under `Memory`. Renaming or removing materials leaves external originals intact.

### Recover conflicting edits

If the library changes on another device while the app is open, local edits are saved in `Conflicts`. Reopen the app, choose **Settings → Backups → Review copies…** and select the saved file and workspace. **Restore as copy** adds a separate workspace with memory sharing disabled. Relink missing originals in **Materials**.

### Back up and restore a workspace

**Settings → Backups** exports a workspace with its original files, memory entries, comments and study results. The ZIP contains study content in readable form. It excludes the API key, sign-in session and unsent drafts. **Restore ZIP** in Overview or Workspaces imports a separate copy, checks document hashes and adds a suffix if its name is already taken. Restored workspaces start with automatic backups and memory sharing disabled.

Optional **Back up daily** keeps up to three daily ZIPs in the data folder for the selected workspace. The app checks on startup, when enabled and hourly while open. It reports damaged, locked or unrecognised files and uses a different slot when available. Check those files before moving them to a safe location. Existing ZIPs remain after disabling the option or removing the workspace. See [how the app handles study data](PRIVACY.md).

### If the app cannot open your library

If the library is locked, release the lock or let synchronisation finish and choose **Try again**. If the file is damaged, **Choose ZIP backup…** and **Restore workspace** start a new library from one backup after confirmation. This resets tutor settings. The original file is retained as `Workspaces-unreadable-*.json` beside the existing PDF copies.

## Build and check the source

Install the .NET 10 SDK on Windows. Run the following commands from the repository root in PowerShell.

```powershell
dotnet publish app/NurFurDich.csproj -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o .build/publish
.\tests\Test-NurFurDich.ps1 -Executable .\.build\publish\NurFurDich.exe
```

Run `.\.build\publish\NurFurDich.exe` to open the app. The project uses C#, WPF, PdfPig for text extraction, the Windows PDF renderer and the OpenAI Responses API.

The test script creates an isolated profile and a synthetic 14-page PDF under the Windows temporary folder. It checks the WPF interface, storage and recovery, local MCP process, PDF reader, learning objective workflow and reduced motion. OpenAI responses and API key storage are simulated. Reports and test screenshots stay in the temporary folder printed at the start.

The study tests also cover incremental analysis, workspace memory, spaced reviews, timed exams, image attachments, Office files, language changes and daily backup rotation. To build and check a per-user Windows installer, follow the [packaging guide](tools/Packaging.md).

## License

The app's source code is available under the [MIT License](LICENSE). Bundled dependencies retain their own licenses. See the [third-party notices](release/licenses/).

Keep private materials in the Git-ignored `workplace/` folder. [Publication rules](AGENTS.md).
