# Nur Für Dich

**A Windows study app with searchable PDFs, a source-linked AI tutor, and local progress tracking.**

I started building Nur Für Dich because studying from PDFs usually means jumping between the document, my notes, and a separate chat. I wanted one place where I could open the material for a module, work through its learning objectives, and come back later to see what I still needed to practise.

The part I care most about is being able to check where an answer came from. If the tutor uses my course material, I can open the cited PDF page directly and compare its explanation with the original.

## Features

- **Study workspaces** keep the PDFs, conversations, learning objectives, and progress for each module together.
- **Searchable PDF library** extracts text while keeping track of the original page numbers. The built-in viewer opens the actual PDF page.
- **Source-linked learning objectives** can be detected in a PDF or added by selecting the exact wording in the source. Each objective keeps its page reference.
- **AI tutor with streaming replies** can use relevant parts of the course material when source sharing is enabled. Citations in the chat link back to the PDF.
- **Review sessions** let me answer a question in my own words and rate how well I explained it. I can also ask the tutor for an assessment and save it with my progress.
- **Local backups** let me export a workspace as a ZIP and restore it as a separate copy.

## How a study session works

1. Create a workspace for a module and import its PDFs.
2. Open a learning objective and check its original page.
3. Try explaining the topic from memory.
4. Use the tutor to check anything that is unclear, then follow the citations back to the material.
5. Save the review result so it is easier to decide what to practise next.

PDF reading, search, and self-rated reviews work without an API key.

## Technical overview

| Area | Implementation |
| --- | --- |
| Desktop app | C#, .NET 10, and WPF |
| PDF text extraction | PdfPig, with text kept by page |
| PDF rendering | Windows PDF renderer |
| AI tutor | OpenAI Responses API with streaming |
| Local storage | JSON for workspaces, conversations, and study progress |
| API key storage | Windows Credential Manager |
| Backup and restore | ZIP export and import per workspace |

When source sharing is enabled, the app searches the active workspace and sends relevant excerpts with the question. It checks the citations returned by the model against the sources included in that request before displaying them as links. I can click through to the original page to judge whether it actually supports the answer.

The app keeps the API key in Windows Credential Manager. The selected model, token prices, and monthly budget are configurable. Before sending a request, the app checks the estimated cost against the remaining budget.

## Testing

I tested the PDF workflow with a **114-page Module 117 course document**. In that test, the app extracted **12 learning objectives** and opened the original page for an objective on page 13. I also checked that a learning objective wrapping across two lines stayed together as one item.

Other checks covered:

- Saving progress and reopening the workspace.
- Exporting a workspace and restoring it from ZIP.
- Blocking a request when the configured budget is exhausted.
- Streaming replies, validating citations, and processing a tutor assessment using simulated API responses.

A paid live API test is still pending.

## Getting started

1. Open `release/NurFurDich.exe` on a 64-bit Windows PC. The executable includes the .NET runtime.
2. Create a workspace and import a PDF, or open the included Module 117 example.
3. Go to **Lernziele** to browse the objectives and open the original pages.
4. Go to **Wiederholen** to practise locally.
5. To use the tutor, open **Einstellungen** and configure your OpenAI key, model, token prices, and monthly budget.

## Project status

I’m currently redesigning the desktop interface so I can move between the chat, the course material, and the source preview without losing my place. Most of the interface is in German because I’m building it around my own course material.

PDF text search currently requires a selectable text layer. Scanned pages can be opened in the viewer, and text recognition for those pages is still open.
