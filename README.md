# Nur Für Dich

**A local-first Windows study app for IT apprentices.** Open a course PDF, ask the optional AI tutor about a step you missed, then try a different example from memory. You can read, make flashcards and take a timed mock exam offline.

[**Download for Windows x64**](https://github.com/Minerunner135/NurFurDich/releases/tag/v0.4.0-alpha.1) · [Quick start](#quick-start) · [Study guide](docs/study-guide.md) · [Privacy](PRIVACY.md) · [What's new in 0.4.0 Alpha 1](CHANGELOG.md#040-alpha1)

![The study chat explains how a /26 prefix leaves six host bits, links to page 1 of the subnetting handout and asks the learner to try /27.](docs/screenshots/tutor.png)

*Captured in the Windows app with a fictional course and a prepared tutor conversation. [Try the lesson yourself.](docs/study-guide.md#try-the-networking-example)*

<!-- Temporary maintainer note. Remove this callout after the review. -->
> [!IMPORTANT]
> **A temporary note for OpenAI’s Codex for Open Source reviewers**
>
> OpenAI reviews [maintainer applications and nominations](https://openai.com/form/codex-for-oss/) on a rolling basis. As the maintainer, I’m putting Nur Für Dich forward while it’s still in alpha, with few stars, issues or pull requests.
>
> **Why support a project this early?** When a student asks “Can you explain that more simply?”, the tutor should keep the source. When the student changes the subject, it should drop the old citation. Our [tests cover both cases](app/PdfTutorTests.cs#L108-L142). Other developers can adapt them today without a student’s files or a paid model call.
>
> I’d use **ChatGPT Pro and Codex** to turn reported failures into regression tests, review pull requests that change what leaves a learner’s device and check upgrades before release. The first public milestone would be a collection of lessons with expected citations and deliberately unanswerable questions, ready for other open-source tutors to use.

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

You'll need Windows 11 or Windows 10 version 2004 or later on an x64 PC. The portable ZIP includes the .NET runtime.

1. **Download** [the Alpha 1 ZIP](https://github.com/Minerunner135/NurFurDich/releases/download/v0.4.0-alpha.1/NurFurDich-v0.4.0-alpha.1-win-x64.zip). This preview is unsigned. Compare its SHA-256 with [the published checksum](https://github.com/Minerunner135/NurFurDich/releases/download/v0.4.0-alpha.1/SHA256SUMS.txt) before opening it.
2. **Extract** the ZIP into a new folder and run `NurFurDich.exe`. Choose **English** to match the screenshots. You can change languages later in **Settings**.
3. **Create a workspace** for one course. Drag a PDF into **Materials**, select the file and choose **Open reader**. You can start here without an account.

<details>
<summary>Upgrading from 0.3.0?</summary>

Close all running copies and back up your library first. Leave room for a working copy and a full backup. The first launch can take longer while the app copies and verifies your files. Continue in 0.4.0 after the switch. Changes made later in the older version stay in its separate library. See [library upgrades and recovery](docs/study-guide.md#local-files-and-recovery).

</details>

## From a handout to a practice session

Your networking exam is in five days. The handout says a `/26` subnet contains **64 addresses**. You remember the number. Can you work it out for a different prefix?

### 1. Find the step you missed

In **Materials**, open the worked example. Highlight the line where the number first appears. With [the tutor connected](#tutor-and-source-access) and **Sources** on, ask *“How does the example on page 1 get from /26 to 64 addresses?”* Open the page link under the reply to check the explanation.

![Materials with the original IPv4 subnetting handout open beside the course files.](docs/screenshots/materials.png)

### 2. Change one detail

Use the card action below the answer or write your own in **Study → Cards**. Try changing `/26` to `/27`. Work it out before revealing the back. Your rating determines when the card comes up again.

![A flashcard reveals the answer for a /27 subnet and offers three review intervals.](docs/screenshots/review.png)

### 3. Decide what to practise next

Open **Objectives** to see which topics belong to each assessment. In this course, IPv4 is in **LB 1**. Routing and DNS can wait until **LB 2**. Start practice from a goal, or use **Study → Exams** to set a deadline and try a timed mock exam. The timer keeps running even if you close the app.

<details>
<summary>See the objectives and exam calendar</summary>

![Two assessment groups separate IPv4 addressing from routing and DNS.](docs/screenshots/objectives.png)

![The exam calendar shows dates, allowed aids, weights and actions for starting a study plan or mock exam.](docs/screenshots/exams.png)

</details>

[Workspace overview](docs/study-guide.md) · [Organise files](docs/study-guide.md#workspaces-and-materials) · [Generate objectives](docs/study-guide.md#learning-objectives) · [Practise and review](docs/study-guide.md#practice-cards-and-exams)

## Tutor and source access

To use the tutor, open **Settings → Tutor → Connection**, choose a supported ChatGPT plan or enter an OpenAI API key, then select **Save settings**. [Connection and cost guide](docs/study-guide.md#tutor-and-source-access)

| When you… | What happens |
| --- | --- |
| Read, take notes or review cards offline | The app works from your local library. |
| Send a tutor request to OpenAI | The request includes your message and up to 100 previous messages from that chat. |
| Turn on **Sources** | The app can send selected PDF passages from the active workspace. Source search starts off. |
| Start a question with `/general` | You allow outside knowledge for one reply. A grey note marks its use. |
| Confirm objective generation | A separate analysis can send document names, text and selected page images, even with chat source search off. |

For factual course questions, the tutor normally needs evidence from your PDFs. The app checks quotations against the supplied text. **A matching quote can still be misinterpreted.** Open the cited page before relying on the answer.

## Local files and recovery

**Settings → Privacy** shows where your library lives. **Settings → Backups** can export a workspace or keep up to three daily copies. Your documents and ZIP backups are readable files. Check whether your Windows folders sync to the cloud.

[What stays on your device](PRIVACY.md) · [Restore a workspace](docs/study-guide.md#back-up-and-restore-a-workspace) · [Recover conflicting edits](docs/study-guide.md#recover-conflicting-edits)

## Our vision for open-source tutoring

Our ambition is to make Nur Für Dich a reference implementation for open-source tutoring. An apprentice should be able to graduate, keep the entire library and still study from it years later. A teacher should be able to challenge a wrong answer with a single page. A developer building a different tutor should be able to reuse that same page to catch the bug before release.

| Question | What you can inspect today | What we want to build next |
| --- | --- | --- |
| Can the tutor find one fact near the end of a 750-page manual? | [Long-document and follow-up tests](app/PdfTutorTests.cs) | A public set of lessons with expected pages, including questions the material cannot answer. |
| What if a learner turns off memory while a reply is on its way? | [Tests for changes in consent](app/MemoryConflictTests.cs) | Reusable examples that show exactly what a tutor request includes and omits. |
| Can an apprentice recover a semester of work after an interrupted upgrade? | [Library migration tests](app/StorageMigrationTests.cs) | A repeatable upgrade and recovery check for every supported release. |

## Contributing

**A one-page example can be more useful than a long bug report.** If a citation goes to the wrong page, [open an issue](https://github.com/Minerunner135/NurFurDich/issues) with the app version, a made-up passage, your question and the page you expected. Leave out real coursework, personal details, credentials and library backups.

For a first code contribution, try reproducing the failure in [the tutor tests](app/PdfTutorTests.cs). Include the smallest fix you can and describe what you ran in your pull request. [Project and publication rules](AGENTS.md)

## Build and check the source

Install the .NET 10 SDK on Windows. Run the following commands from the repository root in PowerShell.

```powershell
dotnet publish app/NurFurDich.csproj -c Release -r win-x64 --self-contained true `
  -p:RestoreLockedMode=true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -p:DebugType=None -p:DebugSymbols=false -o .build/publish
.\tests\Test-NurFurDich.ps1 -Executable .\.build\publish\NurFurDich.exe
```

Run `.\.build\publish\NurFurDich.exe` to open the app. The project uses C#, WPF, PdfPig for text extraction, the Windows PDF renderer and the OpenAI Responses API.

The test script creates an isolated profile and a synthetic 14-page PDF under the Windows temporary folder. It checks the WPF interface, storage and recovery, local MCP process, PDF reader, learning objective workflow and reduced motion. OpenAI responses and API key storage are simulated. Reports and test screenshots stay in the temporary folder printed at the start.

The study tests also cover incremental analysis, workspace memory, spaced reviews, timed exams, image attachments, Office files, language changes and daily backup rotation. To build and check a per-user Windows installer, follow the [packaging guide](tools/Packaging.md).

## License

The app's source code is available under the [MIT License](LICENSE). Bundled dependencies retain their own licenses. See the [third-party notices](release/licenses/).

Keep private materials in the Git-ignored `workplace/` folder. [Publication rules](AGENTS.md).
