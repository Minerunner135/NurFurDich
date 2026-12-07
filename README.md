# Nur Für Dich

> Nur Für Dich helps IT apprentices turn their course PDFs into practice sessions and decide what to review next.

**Early alpha.** Nur Für Dich is a Windows app in active development. Its goal is to help IT apprentices turn their own course PDFs into practice sessions and see what to review next. The current release is available for testing and some features are still incomplete.

## Why I built Nur Für Dich

I’m an IT apprentice in Switzerland. I built Nur Für Dich because after reading a course PDF, I often knew which pages I’d covered but had no clear idea what I could explain from memory. When I import a PDF, the app automatically pulls out the learning objectives it finds and brings them together in a list I can work through. Each objective links back to the original page.

Say I’m preparing for a networking exam. I pick a subnetting objective and explain it in my own words. I can check my answer against the source and rate it myself, or ask the optional OpenAI tutor for feedback based on the objective and relevant PDF excerpts.

The progress bar for each objective estimates how well I understand it. It appears after three saved reviews and shows the average of my five most recent scores, or however many I have so far, on a scale from 0 to 100%. A stronger answer can raise the estimate, and a weaker answer can bring it back down. The review list puts unpractised objectives first and gives lower-rated objectives shorter intervals, so I can see what to work on next.

I think Nur Für Dich could be useful beyond IT. Learners in other fields could bring the PDFs they already study from and use the same approach to find gaps in their understanding. I want to keep building it in the open and hear where people get stuck during real study sessions. That feedback can help me build something they come back to throughout their training.

## Installation and setup

### Windows requirements

Use Windows 11 or Windows 10 version 2004 or later on an x64 PC.

1. Open the [v0.1.0 alpha release](https://github.com/Minerunner135/NurFurDich/releases/tag/v0.1.0) and download `NurFurDich-v0.1.0-win-x64.zip` from **Assets**.
2. Extract the ZIP into a local folder.
3. Open `NurFurDich.exe` inside the extracted folder. The executable is unsigned and includes the .NET runtime.

The published alpha predates some features described below. The current source build has a German study chat and tutor, with English settings and documentation.

### First study session

1. Select **Create workspace** and import one of your PDFs under **Materials**.
2. Open **Learning objectives** to browse detected objectives and jump to their original pages.
3. Open **Review** to practise from memory, compare your answer with excerpts, and save a self-rated review.

Text search requires selectable text. You can view scanned pages in the app. I plan to add OCR and improve how the app organises material across multiple PDFs.

### Optional OpenAI tutor

In **Settings**, enter your OpenAI API key, the model ID, the input and output prices in USD per million tokens, and a monthly budget in USD. Use the current prices for your selected model. The app checks an estimated request cost against the remaining budget before sending. [OpenAI API pricing](https://openai.com/api/pricing/)

Open **Lernchat → MCP: Aus**, then select **Enable MCP source search** to let the tutor use its built-in, read-only MCP tool. It can look up PDF excerpts in the active workspace and cite those pages. The app starts a separate local MCP server and connects over stdio. Use **Test MCP connection** in **MCP tools** to check the handshake without an OpenAI request. When the tutor uses the tool, selected excerpts go to OpenAI. Chat history sharing is a separate setting. The key is stored in Windows Credential Manager. On first launch, the app creates `Documents/NurFurDich-Data` in your Windows Documents folder, regardless of where you run the app. Workspace settings, chats, and study progress are kept in `Workspaces.json`. Imported PDF copies are kept in `PDF/`. On first launch with the new storage location, data from the previous Documents or LocalAppData folder is copied if the new folder does not already exist. ZIP exports open a save dialog, with the data folder as the starting location.

### Build from source

Install the .NET 10 SDK on Windows. From the repository root, run:

```powershell
dotnet publish app/NurFurDich.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o .build/publish
```

Run `.\.build\publish\NurFurDich.exe` from the repository root. The project uses C#, WPF, PdfPig for PDF text extraction, and the OpenAI Responses API for the tutor.

## License

The app's source code is available under the [MIT License](LICENSE). Bundled dependencies retain their own licenses. See the [third-party notices](release/licenses/).

Keep private materials in the Git-ignored `workplace/` folder. [Publication rules](AGENTS.md).
