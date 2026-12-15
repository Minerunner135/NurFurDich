# Changelog

## 0.4.0-alpha.1

Portable preview for Windows x64, released on 2026-12-15. The published 0.3.0 archive is unchanged.

### Workspaces and navigation

- The app shows Alpha 1 beside the product logo. The executable reports product version 0.4.0-alpha.1.
- **Overview** puts the current workspace first and shows up to three others. Students can open recent chats, PDFs, study notes and learning objectives directly from the overview. First launch offers workspace creation and ZIP restore.
- **Workspaces** displays the full collection in a grid of square cards. The cover picker previews all eight original illustrations and marks the current choice.
- A light sidebar and breadcrumb trail keep navigation and search available across the app. The chat composer expands as students type and keeps attachments, model selection and sending together. Notes and settings adapt to narrow windows.
- The learning objectives view groups rows on a separate sheet for each assessment. The materials view places import next to the title and keeps filename filtering beside text search. The PDF reader groups its zoom controls and uses slimmer scrollbars.
- The three-dot menu on each card lets students rename, customise, export or delete that workspace. Confirmations identify which local data will be removed.
- The integrated window controls, library bookmark, dialogs and side panels adapt to smaller windows, keyboard focus and reduced motion.
- Ctrl+K searches workspace names and the active workspace's chats, notes and PDF pages. Results load in batches. Selecting a match opens the corresponding message, note or PDF page.

- The empty overview and settings header now include a quick guide and a language picker. The default mix of English and Swiss German remains available alongside German and English. Switching languages preserves course content and navigation.

### Learning objectives

- The **Lernziele** tab displays short objectives by LB. Courses without identified LBs use one list. The tab has no chat input or visible source links.
- Fixed missing groups when the LB overview appears on another page or in a separate PDF. Existing lists can recover assignments locally from theory and practice descriptions. The **⋮** menu lets students correct an assignment without running another analysis.
- On confirmation, GPT-6.3 Astra checks all supported documents in the workspace, including selected page images. Official objectives take precedence. Additional objectives cover gaps found after matching the course material.
- The workspace stores links to supporting pages, tasks and passages. The tutor can use this context in Lernchat when document source search is on.
- Changed materials prompt a manual refresh. Cancellation, unavailable models and failed saves preserve the previous list. ZIP restore remaps the references.

- Students can create objectives without a document, change a label, remove a personal objective and start practising directly from the list. Stable source matches retain manual edits and previous results. A single-file analysis uses saved evidence to avoid rereading unchanged files.

### Study sessions and exam preparation

- **Study → Practice** adds a skills check, guided sessions, retries and a history of submitted answers. Local questions vary across difficulty levels and attempts. Students can compare answers with an offline rubric or confirm a tutor request for a new exercise or correction.
- **Cards** supports manual flashcards and cards created from tutor answers. A reveal step and three ratings schedule the next review.
- **Exams** adds a calendar, LB selection, permitted aids, weighting and a study plan. Timed mock exams save drafts, keep the original deadline across restarts and lock answers at expiry. The learner awards points using a checklist. The resulting grades and weighted average are practice estimates.
- **Memory** stores learning observations separately per workspace. Suggestions require a matching passage in the learner’s message. Approval and sharing are independent. Both collection and sharing start off. Students can add, correct or delete observations and open the supporting answer.
- The tutor checks for outside changes to the library and workspace memory before sending. If consent has changed, the app asks the student to reopen the library. A late response cannot silently restore a cleared memory profile.

### Reading and study chat

- The study and notes chats distinguish factual questions from greetings, games, study planning and requests to rephrase an earlier explanation. Improved handling of short follow-ups, mixed questions, lowercase subject names and uppercase games.
- Factual replies, tutor exercises and corrections normally require matching quotations from the active workspace’s PDFs. Windows can read scanned pages locally when text recognition is available.
- Students can start a question with `/wissen` or `/general` to allow general knowledge for one reply. Answers that use it carry a small grey warning, including after reopening the chat.
- Ctrl+F searches the current chat. Long conversations open near the latest message or a selected search hit. Earlier and later messages load as the reader scrolls.
- Switching chats or workspaces preserves the current draft, text selection and reading position for the session. Stopping a request or losing the connection restores the unsent question.
- Tutor replies show formatted headings, lists, quotations, tables and code. Each answer has actions for copying text and saving it to workspace notes. Notes save automatically.
- A signed-out ChatGPT tutor offers a shortcut to sign-in settings. Settings show the scope of document sharing, local data location and pending changes.
- The API budget lists estimates and pending reservations separately. Students can reconcile an interrupted request locally once they have verified the charge.
- Students can pin chats, edit a question in a new variant or regenerate a response while keeping the original. A question can include a single PNG or JPEG. The image stays out of later requests and saved history.
- Common LaTeX expressions render directly in the answer, including roots, fractions, indices and powers. Unsupported commands remain visible as text.

### Materials and backups

- Drag-and-drop imports skip duplicate PDFs. Failed or cancelled batches roll back. Importing an identical PDF repairs a missing local copy without breaking citations.
- The PDF reader supports page navigation, zoom, text search and word highlights. Stored text remains available if the original cannot be displayed.
- PDF menus provide local rename and removal. Removal clears related links while keeping the chat text, notes and external source file.
- The app creates its own data folders. On upgrade it verifies a complete backup and opens an independent library in `NurFurDich-Data\v2`. Older portable versions keep their earlier library.
- When multiple libraries are available, the app shows locations, workspace counts and dates. Hold Shift during startup to revisit the choice. A missing selected library triggers recovery guidance.
- Saving checks the loaded file against the copy on disk. If another device has changed it, the app keeps local changes separately. **Settings → Backups → Review copies…** can recover a workspace without replacing existing work. Recovery from a damaged library keeps the unreadable file and its document copies.
- Word and PowerPoint imports retain the original document and expose searchable text by section or slide. Folders, highlights and comments stay local to the workspace.
- ZIP transfers validate document checksums and retain the previous backup on failure. Restored workspaces receive separate identifiers and a distinct name when a copy already exists. They keep study records and memory entries with sharing disabled.
- Daily backups verify document hashes, identify unusable slots by filename and continue in a usable slot when possible. Damaged and unrelated files stay intact.

### Windows packaging and verification

- Packaging produces a per-user x64 MSI and a portable ZIP from the same nine reviewed files, including a Windows runtime notice. The installer checks for Windows build 19041 or later. Verification checks the product version, upgrade and downgrade conditions, signatures, package contents and SHA-256 hashes, including an administrative extraction of the MSI.
- The Windows test script runs standard and reduced-motion WPF checks, a local MCP process and a generated 14-page PDF through the built executable. It uses isolated temporary profiles and simulated tutor responses.

## 0.3.0 Early Beta

### Workspace and interface

- Nur Für Dich has a redesigned dark interface, a home page with large workspace tiles, and reorganised chat, material and settings views.
- The library opens and closes from the same bookmark tab. The app uses an integrated Windows title bar with window controls and keeps the bar at its normal height when maximised.
- The materials view can filter PDFs by filename. PDF imports no longer generate learning objectives automatically.

### Chats and tutor

- The plus button creates and opens a chat directly in the sidebar. Chats can be searched, renamed and deleted. The hover highlight spans the whole row and is subtler than the active selection.
- Enter sends a message and Ctrl+Enter inserts a line break. Sent text clears immediately and animates into the conversation. Cancelling an unfinished request restores the draft.
- The tutor receives up to 100 prior messages from the current conversation on each request. Each chat, including the notes chat, keeps its context separate.
- Streamed words appear progressively, including when the response arrives in a burst. Markdown stays in place as the response comes in, and saved answers use the same layout.
- Tutor answers have clearer headings, more space between paragraphs, and indented lists. The tutor favours short paragraphs in longer summaries. Cantarell is used for sent messages and tutor answers, with slightly larger text in the main chat's user messages.
- The chat scrolls in smaller, eased steps. Incoming replies leave the reading position alone when the reader scrolls up. Status text appears at the bottom right without shifting the layout.

### Windows package and checks

- The release is a self-contained Windows x64 build. The archive includes the runtime and dependency notices, including Cantarell's SIL Open Font License.
- Automated checks cover the window controls, workspace navigation, chat isolation and history, message delivery and cancellation, streaming, scrolling, typography, storage migration, PDF imports, and the local MCP connection. OpenAI calls in these checks use simulated responses.
