# Nur Für Dich

I built Nur Für Dich for IT apprentices like me who study from course PDFs and need to know what to practise next. It’s a Windows app that connects each learning objective to its original PDF page and uses saved reviews to order the next practice session.

A learner imports a networking PDF, picks an objective about subnetting, and explains it from memory. They can compare their answer with excerpts and rate it themselves, or ask the OpenAI tutor for feedback against the objective and relevant excerpts. The app saves the result locally. On the next visit, it lists unpractised objectives first and gives lower-rated objectives shorter review intervals.

Other learners can download the app and use their own course PDFs. I maintain the Windows build and test the import and review flows. I plan to add text recognition for scanned PDFs and improve how the app organises material imported across several documents.

## Available today

- Import searchable PDFs and open the original page behind a learning objective or tutor citation.
- Practise from memory, compare your answer with the source, and track progress locally. Self-rated practice works without an API key.
- Use the optional OpenAI tutor with your own API key, configurable source sharing, and a local spending limit.

## Installation and setup

### Windows requirements

Use Windows 11 or Windows 10 version 2004 or later on an x64 PC. Download [NurFurDich.exe](release/NurFurDich.exe), save it to a local folder, and double-click it. The executable is self-contained and unsigned. It includes the .NET runtime and launches directly.

### First study session

1. Select **Arbeitsbereich erstellen** and import one of your PDFs under **Materialien**.
2. Open **Lernziele** to browse detected objectives and jump to their original pages.
3. Open **Wiederholen** to practise from memory, compare your answer with excerpts, and save a self-rated review.

PDF viewing and self-rated practice work without an OpenAI API key. Text search requires selectable text. Scanned pages can be viewed, and OCR is planned.

### Optional OpenAI tutor

In **Einstellungen**, enter your OpenAI API key, the model ID, the input and output prices in USD per million tokens, and a monthly budget in USD. Use the current prices for your selected model. The app checks an estimated request cost against the remaining budget before sending. [OpenAI API pricing](https://openai.com/api/pricing/)

Choose separately whether the tutor may receive relevant PDF excerpts and previous chat messages. The key is stored in Windows Credential Manager. On first launch, the app creates `Documents/NurFurDich-Daten` in your Windows Documents folder, regardless of where you run the app. Workspace settings, chats, and study progress are kept in `Arbeitsbereiche.json`. Imported PDF copies are kept in `PDF/`. On first launch with the new storage location, data from the previous LocalAppData folder is copied if the new folder does not already exist. ZIP exports open a save dialog, with the data folder as the starting location.

### Build from source

Install the .NET 10 SDK on Windows. From the repository root, run:

```powershell
dotnet publish app/NurFurDich.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o .build/publish
```

Run `.\.build\publish\NurFurDich.exe` from the repository root. The project uses C#, WPF, PdfPig for PDF text extraction, and the OpenAI Responses API for the tutor.

The C# source is publicly viewable. See the [third-party notices](release/licenses/) for the bundled dependencies. Keep private materials in the Git-ignored `workplace/` folder. [Publication rules](AGENTS.md).
