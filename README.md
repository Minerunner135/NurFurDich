# Nur Für Dich

**Nur Für Dich is an early-beta Windows study app for IT apprentices who learn from course PDFs.** It puts the originals and an OpenAI tutor in one workspace so you can ask a question and open the cited page to check the answer.

I’m building it around the way I study for my apprenticeship. For a networking exam, I can import my course material, ask the tutor to quiz me on subnetting, and check the examples it cites against the source. The tutor can give feedback in the conversation. Dedicated AI workflows for organising learning objectives, reviews, and progress are planned.

## Installation and setup

### Windows requirements

Use Windows 11 or Windows 10 version 2004 or later on an x64 PC.

1. Open the [v0.3.0 Early Beta release](https://github.com/Minerunner135/NurFurDich/releases/tag/v0.3.0) and download `NurFurDich-v0.3.0-win-x64.zip` from **Assets**.
2. Extract the ZIP into a local folder.
3. Open `NurFurDich.exe` inside the extracted folder. The executable is unsigned and includes the .NET runtime.

The early beta includes a German study chat and tutor, with English settings and documentation.

### First study session

1. Select **Create workspace** and import one of your PDFs under **Materials**.
2. Connect the tutor in **Settings** and enable source sharing if you want it to use excerpts from your PDFs.
3. Each tutor request sends the new message and up to 100 earlier messages from the current chat to OpenAI. Each chat has its own history, including the notes chat. Start a new chat for an empty context.

Open **Lernchat** to ask a question or practise with the tutor. Select a citation to open the PDF page.

Text search requires selectable text. You can view scanned pages in the app. I plan to add OCR and improve how the app organises material across multiple PDFs.

### Optional OpenAI tutor

Choose the tutor connection under **Settings → Tutor connection mode**.

- **ChatGPT plan (Work & Codex)**. Select **Continue with ChatGPT** to sign in in your browser and grant plan usage. Select a model and save. Eligible requests use your shared ChatGPT Work and Codex allowance or credits authorised in your ChatGPT account. Manage usage under **Settings → Usage** in ChatGPT. The app encrypts the session for your Windows user and stores it outside workspace data and ZIP exports. [OpenAI plan usage guide](https://help.openai.com/en/articles/20001542-using-your-chatgpt-plan-in-other-apps-and-sites)
- **OpenAI API key**. Enter an API key, model ID, token prices, and monthly budget. The app estimates the request cost against the remaining budget before sending. [OpenAI API pricing](https://openai.com/api/pricing/)

Open **Lernchat → MCP: Aus**, then select **Enable MCP source search** to let the tutor use its built-in, read-only MCP tool. It can look up PDF excerpts in the active workspace and cite those pages. The app starts a separate local MCP server and connects over stdio. Use **Test MCP connection** in **MCP tools** to check the handshake without an OpenAI request. The tutor decides when to call the tool. The returned excerpts go to OpenAI so the tutor can answer from and cite them. The key is stored in Windows Credential Manager. On first launch, the app creates `NurFurDich-Data` in your Windows Documents folder. If Windows cannot provide a usable Documents folder, the app creates `%LOCALAPPDATA%\NurFurDich-Data` and continues using that folder on subsequent starts. Workspace settings and chats are kept in `Workspaces.json`. Imported PDF copies are kept in `PDF/`. On first launch with the new storage location, data from the previous Documents or LocalAppData folder is copied if the new folder does not already exist. ZIP exports open a save dialog, with the data folder as the starting location.

### Build from source

Install the .NET 10 SDK on Windows. From the repository root, run:

```powershell
dotnet publish app/NurFurDich.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o .build/publish
```

Run `.\.build\publish\NurFurDich.exe` from the repository root. The project uses C#, WPF, PdfPig for PDF text extraction, and the OpenAI Responses API for the tutor.

## License

The app's source code is available under the [MIT License](LICENSE). Bundled dependencies retain their own licenses. See the [third-party notices](release/licenses/).

Keep private materials in the Git-ignored `workplace/` folder. [Publication rules](AGENTS.md).
