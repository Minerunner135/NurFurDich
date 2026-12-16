# Nur Für Dich study guide

[Back to the README](../README.md) · [Quick start](../README.md#quick-start) · [Tutor setup](#tutor-and-source-access) · [Local files and recovery](#local-files-and-recovery)

The default interface pairs English navigation with a German study chat. Choose **English** or **German** in **Settings** for a single language. This guide uses the English labels. Your documents, notes and past messages keep their original language.

![The Networking overview brings together three chats, three PDFs, study notes and objectives.](screenshots/overview.png)

## Try the networking example

To try the [README walkthrough](../README.md#from-a-handout-to-a-practice-session) without sharing your coursework, copy the following text into a blank document and export it as a one-page PDF. Import it into a new workspace on its own.

> **IPv4 subnetting**
>
> An IPv4 address is 32 bits long. A /26 prefix fixes 26 of those bits, leaving 6 host bits. Each bit has two possible values, 0 or 1. That gives 2 to the power of 6, or 64 addresses in all. The first is the network address. The last is the broadcast address.
>
> The subnet 192.0.2.0/26 contains addresses 192.0.2.0 through 192.0.2.63. The next subnet begins at 192.0.2.64.

**Offline exercise.** In **Study → Cards**, write “How many addresses are in an IPv4 /27 subnet?” on the front. Try to work it out before checking the answer.

<details>
<summary>Check your answer</summary>

A /27 prefix leaves 32 − 27 = 5 host bits. Each bit has two possible values, so there are 2⁵ = **32 addresses** in total. This counts both the network and broadcast addresses.

</details>

**Optional tutor check.** Connect a tutor and enable **Sources**. These questions use your selected connection and may incur charges. The wording can vary. Check the evidence as well as the answer.

| Ask in the same chat | What to look for |
| --- | --- |
| Why does a /26 have 64 addresses? | The explanation connects the six host bits to 64 combinations and links to page 1. |
| Can you explain that more simply? | The tutor keeps the topic and the same source. |
| What does the handout say about DNS caching? | The page contains no such information. The tutor should flag the missing evidence. |

## Study tools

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

Optional **Back up daily** keeps up to three daily ZIPs in the data folder for the selected workspace. The app checks on startup, when enabled and hourly while open. It reports damaged, locked or unrecognised files and uses a different slot when available. Check those files before moving them to a safe location. Existing ZIPs remain after disabling the option or removing the workspace. See [how the app handles study data](../PRIVACY.md).

### If the app cannot open your library

If the library is locked, release the lock or let synchronisation finish and choose **Try again**. If the file is damaged, **Choose ZIP backup…** and **Restore workspace** start a new library from one backup after confirmation. This resets tutor settings. The original file is retained as `Workspaces-unreadable-*.json` beside the existing PDF copies.
