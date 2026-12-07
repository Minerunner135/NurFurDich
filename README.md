# Nur Für Dich

**A Windows study app with searchable PDFs, a source-linked AI tutor, and local progress tracking.**

I built Nur Für Dich to keep course PDFs, study conversations, and learning objectives in one place. When the tutor cites a PDF, I can open the original page and check the explanation against the source.

## Features

- **Study workspaces** keep PDFs, conversations, learning objectives, and progress together for each module.
- **Searchable PDFs** preserve page numbers during text extraction. The built-in viewer opens the original page.
- **Source-linked learning objectives** can be detected automatically or added by selecting the wording on a PDF page.
- **Streaming AI tutor** uses relevant excerpts from the active workspace when source sharing is enabled. Citations open the corresponding PDF pages.
- **Review sessions** let you explain a topic in your own words, rate your answer, or ask the tutor for an assessment. Both types of review can be saved to your progress.
- **Local backups** let you export a workspace as a ZIP file and restore it as a separate copy.

## Getting started

1. Open [NurFurDich.exe](release/NurFurDich.exe) on Windows 10 version 2004 or later, or Windows 11. The x64 executable includes the .NET runtime.
2. Create a workspace for your module and import your own PDF.
3. Open **Lernziele** to browse learning objectives and jump to the original pages.
4. Open **Wiederholen** to practise and save a self-rated review. PDF reading, text search, and self-rated reviews work without an API key.
5. To use the tutor, open **Einstellungen** and configure your OpenAI API key, model, token prices, and monthly budget. You can control PDF excerpt sharing and conversation history sharing separately.

## Data and costs

Workspaces, PDFs, conversations, and progress are stored locally. The app stores the API key in Windows Credential Manager. When PDF source sharing is enabled, the app sends relevant text excerpts with the current question. It checks that the model’s citations refer to pages included in the request. You can then open each cited page to check whether it supports the answer.

Before sending a request, the app estimates its cost and checks it against the remaining local budget.

## Technical overview

| Area | Implementation |
| --- | --- |
| Desktop app | C#, .NET 10, and WPF |
| PDF text extraction | PdfPig, with text stored per page |
| PDF rendering | Windows PDF renderer |
| AI tutor | OpenAI Responses API with streaming |
| Local storage | JSON for workspaces, conversations, and progress |
| API key storage | Windows Credential Manager |
| Backup and restore | ZIP export and import per workspace |

## Testing and current limitations

In a local test with a 114-page PDF, the app detected 12 learning objectives and opened the source page for a selected objective. The test also verified that an objective spanning two lines stayed together.

Other checks covered progress persistence, ZIP export and restore, and blocking requests when the local budget is exhausted. Streaming, citation handling, and tutor assessments were tested with simulated API responses. A live API test is pending.

The Windows interface is primarily in German. PDF search requires a selectable text layer. The viewer opens scanned pages, and OCR is still pending.

## Local development materials

Keep private PDFs, third-party references, screenshots, and test exports in the Git-ignored `workplace/` folder. Use synthetic data in public examples. See [AGENTS.md](AGENTS.md) for the publication rules and [third-party notices](release/licenses/) for the bundled dependencies.
