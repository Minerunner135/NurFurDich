# Nur Für Dich

## Why I built Nur Für Dich

I’m an IT apprentice in Switzerland. When I study from course PDFs, I want to know which topics I can explain from memory and which ones still need work. I built Nur Für Dich to turn that question into a repeatable study routine.

Say I’m preparing for a networking exam. I pick a subnetting objective from my course material and explain it in my own words. The app can ask an OpenAI tutor to give feedback using that objective and relevant excerpts from the PDF. I can follow the link to the original page and check the explanation myself. I can also review and rate my answer without using the tutor.

The app saves my review locally and brings lower-rated objectives back sooner. That means I can sit down the next day, even when nobody is around to quiz me, and see what to practise next.

I built it around my own apprenticeship, but other learners can use the same workflow with their own course PDFs. The tutor works from the material each learner brings, and the practice schedule follows how that learner actually did.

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
