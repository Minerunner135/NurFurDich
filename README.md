# Nur Für Dich

## Why I built Nur Für Dich

I’m an IT apprentice in Switzerland. I built Nur Für Dich because after reading a course PDF, I often knew which pages I’d covered but had no clear idea what I could explain from memory. When I import a PDF, the app automatically pulls out the learning objectives it finds and brings them together in a list I can work through. Each objective links back to the original page.

Say I’m preparing for a networking exam. I pick a subnetting objective and explain it in my own words. I can check my answer against the source and rate it myself, or ask the optional OpenAI tutor for feedback based on the objective and relevant PDF excerpts.

The progress bar for each objective estimates how well I understand it. It appears after three saved reviews and shows the average of my five most recent scores, or however many I have so far, on a scale from 0 to 100%. A stronger answer can raise the estimate, and a weaker answer can bring it back down. The review list puts unpractised objectives first and gives lower-rated objectives shorter intervals, so I can see what to work on next.

I built it around my own apprenticeship, and other learners can use the same process with their own PDFs. Their progress is saved locally and their review order follows their own results.

## Installation and setup

### Windows requirements

Use Windows 11 or Windows 10 version 2004 or later on an x64 PC. Download [JustForYou.exe](release/JustForYou.exe), save it to a local folder, and double-click it. The executable is self-contained and unsigned. It includes the .NET runtime and launches directly.

### First study session

1. Select **Create workspace** and import one of your PDFs under **Materials**.
2. Open **Learning objectives** to browse detected objectives and jump to their original pages.
3. Open **Review** to practise from memory, compare your answer with excerpts, and save a self-rated review.

Text search requires selectable text. You can view scanned pages in the app. I plan to add OCR and improve how the app organises material across multiple PDFs.

### Optional OpenAI tutor

In **Settings**, enter your OpenAI API key, the model ID, the input and output prices in USD per million tokens, and a monthly budget in USD. Use the current prices for your selected model. The app checks an estimated request cost against the remaining budget before sending. [OpenAI API pricing](https://openai.com/api/pricing/)

Choose separately whether the tutor may receive relevant PDF excerpts and previous chat messages. The key is stored in Windows Credential Manager. On first launch, the app creates `Documents/JustForYou-Data` in your Windows Documents folder, regardless of where you run the app. Workspace settings, chats, and study progress are kept in `Workspaces.json`. Imported PDF copies are kept in `PDF/`. On first launch with the new storage location, data from the previous Documents or LocalAppData folder is copied if the new folder does not already exist. ZIP exports open a save dialog, with the data folder as the starting location.

### Build from source

Install the .NET 10 SDK on Windows. From the repository root, run:

```powershell
dotnet publish app/JustForYou.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o .build/publish
```

Run `.\.build\publish\JustForYou.exe` from the repository root. The project uses C#, WPF, PdfPig for PDF text extraction, and the OpenAI Responses API for the tutor.

The C# source is publicly viewable. See the [third-party notices](release/licenses/) for the bundled dependencies. Keep private materials in the Git-ignored `workplace/` folder. [Publication rules](AGENTS.md).
