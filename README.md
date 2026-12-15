# Nur Für Dich

**Nur Für Dich is a Windows study app for IT apprentices.** Each course has its own documents, chats, learning objectives and practice history. Exercises, flashcards and timed mock exams work offline. An optional OpenAI tutor can answer questions about the course.

For example, a networking student can import a course handout, practise subnetting in **Lernchat** and check a cited explanation against the original page. The default interface combines English navigation with a German study chat and Swiss spelling. Choose **Deutsch** or **English** at first launch or in **Settings** for a single language. Course content retains its original wording.

## Installation and setup

### Windows requirements

Use Windows 11 or Windows 10 version 2004 or later on an x64 PC.

[Download the portable 0.4.0-alpha.1 preview](https://github.com/Minerunner135/NurFurDich/releases/tag/v0.4.0-alpha.1) or read the [changelog](CHANGELOG.md#040-alpha1).

Close running copies and back up your study library. Extract `NurFurDich-v0.4.0-alpha.1-win-x64.zip` into a new folder and open `NurFurDich.exe`. The ZIP includes the .NET runtime. This preview is unsigned. Check the source of a download and compare its SHA-256 with a trusted checksum before running it. The first start can take longer while the app copies and verifies an earlier library. Keep using 0.4.0 after the switch. Earlier versions still save to the old folder and changes made there stay separate.

## First study session

**Overview** shows your current workspace and up to three others. Open a recent chat, a document, your notes or your learning objectives from the panels below the cards. **Workspaces** shows the full collection.

1. Choose **Create workspace** and name the course. The three-dot menu on its card in **Overview** or **Workspaces** lets you rename it, change its cover, export it or delete it.
2. Drag PDF, DOCX or PPTX files into **Materials** or **Lernchat**, or choose **Import files** in Materials. One import accepts up to 12 files, each up to 40 MiB and 750 pages, sections or slides. The app makes local copies and skips duplicate contents within the workspace.
3. Open a file in the preview or choose **Open reader**. Word and PowerPoint use a text view with sections or slides. It omits the original Office layout and images. Use **Move to folder** to group course files. Select a passage in the preview for a highlight or comment. Search uses selectable text. Image-only scans can be viewed without OCR. If the local copy is missing, the saved text remains available. Importing the identical file again repairs the copy and keeps existing citations.
4. To ask about a PDF, connect the optional tutor and enable **Document source search** as described below. A citation opens the relevant PDF page. The actions below an answer let you copy it, add it to your workspace notes or make a flashcard. Notes save automatically. Unsent chat drafts remain in memory while the app is open.

### Learning objectives

Open **Lernziele** beside **Lernchat**. The tab starts with **Noch nicht generiert**. Add an objective manually with **+**, or import documents and choose **Lernziele generieren** to review the scope before starting. Generation uses [GPT-6.3 Astra](https://developers.openai.com/api/docs/models/gpt-6.3-astra) through the selected connection. The app checks for access to `gpt-6.3-astra` and stops if it is unavailable. The chat model setting stays unchanged.

- The confirmed run sends the active workspace's document names and text to OpenAI in batches. Selected pages, including scans and pages with substantial images, also use rendered page images. Chats, unsent drafts, notes and other workspaces are excluded.
- The first pass extracts explicit learning objectives across all documents. The app checks text quotations against saved page text. Image transcriptions depend on model recognition. A second pass links tasks and explanations to the official objectives. Only uncovered material enters the generation step.
- The app checks for LB overviews across all documents, including assessment descriptions on separate pages. When several LBs exist, Astra matches unassigned objectives to those descriptions after completing the list. An explicit LB takes priority. A course without LBs has a single list.
- Suggested assignments are marked in **Lernziele**. Use **⋮** next to an objective to change its LB locally. The original wording and source links stay intact. A refresh keeps corrections for matching objectives if the selected LB still exists. Older saved lists use local cues such as theory and practical assessment descriptions on opening. This requires no API call. Ambiguous objectives stay under **Noch nicht zugeordnet**.
- Source references and official wording stay in the background. To ask about an objective, enable **Document source search** and use **Lernchat**, for example with “Erkläre mir Lernziel 2 aus LB 1.” The tutor can receive the matching objective and selected PDF passages. Word and PowerPoint files remain available in Materials and the objective analysis.
- Importing new material marks the list for review. **Aktualisieren** runs a new analysis after confirmation. **Einzeln auswerten** reads a newly added file with saved evidence from the previous analysis. Cancellation or a failed run keeps the previous list. Removing a document clears its links and any objectives that depend solely on it. ZIP restore maps the links to the restored copies.

Analysis can require multiple paid requests. API mode uses the local monthly budget and estimates each request at the [standard Astra rates](https://developers.openai.com/api/docs/models/gpt-6.3-astra). Plan mode uses the connected account's allowance. Confirming an analysis leaves the chat's document sharing preference unchanged.

### Practice, cards and exams

- **Study → Practice** offers a first skills check, guided practice and reviews. The play action beside an objective starts that topic immediately. Compare an answer with the offline checklist. Tutor-generated exercises and corrections require source search and supporting PDF passages. Review what will be sent before confirming. Self-ratings guide reviews. A secure result requires three tutor checks of at least 80% over more than one day.
- **Study → Cards** stores question and answer pairs. Reveal an answer before rating it. The next review is in ten minutes, six hours or one to thirty days according to the rating and previous successes.
- **Study → Exams** records dates, duration, weight, permitted aids and an optional LB. The learning plan orders objectives by recent performance. A timed mock exam saves answers during the attempt and locks them at the deadline, including after a restart. Students mark their answers with the checklist. A practice grade uses `1 + 5 × points earned / possible points`, rounded to one decimal. The weighted estimate uses the latest result for each graded exam. These results are for practice only.
- **Study → Memory** holds study observations for the current workspace. Suggestions and sharing approved entries are two independent switches, both off by default. Review a suggestion beside the passage that supports it. A maximum of 12 approved observations can accompany a tutor question. The notes chat stays separate.

### Tutor and source access

Choose **Settings → Tutor → Connection** and save changes with **Save settings**.

- For **ChatGPT plan (Work & Codex)**, select **Continue with ChatGPT**, complete sign-in in the browser and choose an available model. The app stores the encrypted session separately from the library. [OpenAI plan usage guide](https://help.openai.com/en/articles/20001542-using-your-chatgpt-plan-in-other-apps-and-sites)
- For **OpenAI API key**, enter the key, model ID, token prices and monthly budget. The key goes into Windows Credential Manager. The app estimates request costs using the supplied prices. The budget covers API requests recorded in this library for the current UTC month. [OpenAI API pricing](https://openai.com/api/pricing/)

**Settings → Tutor** shows estimated usage separately from amounts reserved for requests without final usage data. Both count towards the local limit. After checking the provider’s usage, choose **Review reservations…** and enter the verified cost of that request in USD. Enter 0 only if the request incurred no charge. This changes the local estimate only. Charges imported from older versions retain their original values.

**You can chat, play games and plan your studies without PDFs or source sharing.** Factual answers require evidence from PDFs in the active workspace by default. Import a PDF, then open **Lernchat → Quellen · Aus** and enable **Document source search**. The same switch is available in **Settings → Privacy**. It starts off and applies to all workspaces. The tutor uses wording and recent conversation to distinguish subject questions from conversation. If it misreads a follow-up, name the topic or page explicitly.

- With source search enabled, the app can search the saved text of every PDF in this workspace. Windows can recognise text on scanned pages locally. The app sends selected passages to OpenAI. A short handout can fit in full, while an overview of a longer document uses samples.
- Each request includes the question and up to 100 earlier messages from that chat. These messages help interpret follow-ups. The notes chat has its own history and excludes the notes editor unless you quote it.
- For PDF-based answers, the app checks each section’s supporting quotations against the supplied passages before displaying an answer. If support is missing, it asks for a page or keyword. A matching quotation does not guarantee a correct interpretation. Check important details against the original.
- Start a question with `/wissen` or `/general` to allow general knowledge for **one reply**. For example, try `/wissen Erkläre DNS mit einem Alltagsbeispiel.` The app still searches available PDFs when sharing is on. A grey note below the answer flags unverified outside information. The next factual question requires fresh permission to use general knowledge.

Pin a chat from its three-dot menu. Right-click a question to edit it in a separate variant. Regenerating also preserves the old chat. An attachment can be one PNG or JPEG with a text question, chosen with the paperclip or pasted from the clipboard. The image is sent with that question only. The history keeps the text. Reattach it if a variant needs it. The reader displays common LaTeX expressions locally, including fractions, roots and powers. Unsupported expressions remain readable as text.

The tutor can use the built-in read-only MCP tool for a further search within the active workspace’s PDFs. **Test MCP connection** checks the local server over stdio without sending a tutor request.

### Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| Ctrl+K | Find a workspace or search chats, notes and document text in the active workspace |
| Ctrl+F | Search from Overview or Workspaces, or search the current conversation, Materials or the open PDF |
| Enter / Shift+Enter in PDF search | Go to the next or previous matching page |
| Ctrl+O | Import documents from Materials, Lernchat or Lernziele |
| Ctrl+N | Create a workspace in Overview or Workspaces, or start a new chat in a course |
| Ctrl+B | Show or hide the sidebar |
| Enter / Ctrl+Enter in chat | Send a message or insert a line break |
| Esc | Stop the active request, cancel a transfer or close the active panel |

### Local files and recovery

Open **Settings → Privacy** to see the active folder. On first launch the app creates `NurFurDich-Data\v2` in Windows Documents, with a fallback under `%LOCALAPPDATA%`. If it finds more than one library it can ask which to open. Compare the paths, dates and workspace counts. Hold **Shift** while starting the app to choose again when alternatives exist. If a drive is missing, reconnect it and wait for sync before retrying.

An upgrade keeps the previous library intact. Allow space for a new working copy and a complete backup. The new folder contains `Before-upgrade-*.zip` and `Upgrade.txt`. Follow that file to recover a whole library. The **Restore ZIP** action below imports a single workspace.

`Workspaces.json` stores chats, notes and extracted text. Imported files live under `PDF` and `Documents`, with study observations under `Memory`. Renaming or removing materials leaves external originals intact.

If the library changes on another device while the app is open, local edits are saved in `Conflicts`. Reopen the app, choose **Settings → Backups → Review copies…** and select the saved file and workspace. **Restore as copy** adds a separate workspace with memory sharing disabled. Relink missing originals in **Materials**.

**Settings → Backups** exports a workspace with its original files, memory entries, comments and study results. The ZIP contains study content in readable form. It excludes the API key, sign-in session and unsent drafts. **Restore ZIP** in Overview or Workspaces imports a separate copy, checks document hashes and adds a suffix if its name is already taken. Automatic backups and memory permissions start off on a restored workspace.

Optional **Back up daily** keeps up to three daily ZIPs in the data folder for the selected workspace. The app checks on startup, when enabled and hourly while open. It reports damaged, locked or unrecognised files and uses a different slot when available. Check those files before moving them to a safe location. Existing ZIPs remain after disabling the option or removing the workspace. See [how the app handles study data](PRIVACY.md).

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
