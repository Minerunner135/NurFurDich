# How Nur Für Dich handles study data

This guide describes the local source build. **Settings → Privacy** shows the data folder and the document sharing switch. The app can organise documents, run local exercises and review flashcards without a tutor connection.

## What stays on the device

The app creates `NurFurDich-Data\v2` in Windows Documents or under local application data. If more than one earlier library exists, a separate `v2-*` folder can hold another selection. The app remembers the chosen location in `NurFurDich-Data\LibraryChoice.json` under local application data when available. It stores hashed location and file identifiers there. A Windows or cloud sync service may copy files in these locations. Check the active folder and its sharing permissions on your device.

| Location | Contents |
| --- | --- |
| `Workspaces.json` | Course names, extracted text, source references, learning objectives, annotations, chat text, per-answer general knowledge flags, study notes, attempts, cards, exam answers and results, local preferences and estimated API charges and time-stamped pending reservations |
| `PDF` and `Documents` | Imported copies of PDF, DOCX and PPTX files, including content that the text reader cannot display |
| `Memory` | Separate workspace files with study observations, their approval status and references to supporting answers |
| `Backups` | Optional rotating ZIP copies per workspace |
| `Before-upgrade-*.zip` and `Upgrade.txt` | Complete pre-upgrade library, preferences, local study files and managed backups, plus recovery instructions |
| `Conflicts`, `Workspaces-unreadable-*.json` and any remaining `*.previous` files | Library copies kept after a conflicting save, recovery or incomplete cleanup |
| `Workspaces.json.lock` | Empty file used to coordinate writes on the device. It can remain after the app closes. |
| Windows Credential Manager | The saved OpenAI API key |
| `%LOCALAPPDATA%\NurFurDich\ChatGptSignIn.dat` | The ChatGPT session protected with Windows data protection |

**The library, imported documents and ZIP backups are readable files.** Keep them private. Chat drafts and unsent image attachments are held in memory while the app is open. A timed mock exam saves answers on the device so that a restart can resume the attempt. The timer continues while the app is closed.

## When content leaves the device

Signing in opens the browser. Connecting an account, refreshing a session, checking model access and signing out can contact the provider. The tutor uses OpenAI through the chosen connection. Model requests set `store` to `false`. Provider processing and retention are governed by the account and service being used.

| Action | Content the app may send to OpenAI |
| --- | --- |
| Send a chat message | The new message and up to the last 100 messages from that conversation. A variant starts with the copied history preceding the selected question. The notes chat has its own history. The text in the notes editor is excluded unless you include it in the message. |
| Attach a chat image | A resized JPEG of the image with that question. The local chat records that an image was sent. Later requests omit the image bytes, but the text history may describe it. |
| Enable document source search | Selected PDF text from the active workspace and relevant parts of its learning plan. This can include an entire short handout. The switch starts off and applies across workspaces. Local search and Windows text recognition run on the device. |
| Confirm an objective analysis | Names and extracted text of the selected course files, plus rendered PDF pages where needed. A single-file refresh can reuse saved evidence and assessment descriptions from other documents in the same course. This action has its own confirmation even when chat source search is off. |
| Confirm a tutor exercise or correction | The objective, difficulty, matching PDF passages and, for corrections, the question and submitted answer. These tutor actions require source search. Self-checks stay on the device. |
| Enable approved memories | Up to 12 recently updated, approved observations in ordinary tutor questions for that workspace. The memory entries exclude their supporting quotations when sent. A quotation may still occur in the normal conversation history. |

Chat, games and study planning can send messages to OpenAI even when source sharing is off. Allowing general knowledge for a factual question with `/wissen` or `/general` affects one chat answer and leaves source sharing unchanged. The grey warning is generated locally from a flag stored with the answer. Turning off source sharing stops new PDF searches. Earlier messages may still quote course material.

Before sending, the app checks the active library and applicable memory profile for changes made elsewhere. If prompted, reopen the library and review the sharing switches. Changes apply to subsequent requests. They cannot recall content already sent.

For scanned PDFs, the chat can use text recognised by Windows. It keeps this text in memory for the session and can send selected excerpts as text. The scan images stay local during chat. Confirmed objective analysis and manually attached chat images have separate sharing rules above.

Review the contents before sending a question, a document or an image. Remove personal information and material you cannot share. Cancelling a request stops the app from continuing the operation. Content may already have been transmitted.

## Memory controls

Under **Study → Memory**, both switches start off and apply to one workspace.

- **Suggest memories** asks the tutor to propose a study observation based on the learner’s latest message. A proposal needs a matching passage in the message. Review it before approval.
- **Use approved memories in Lernchat** allows approved observations to accompany future tutor requests. Turning this off leaves the saved entries available for local review.
- **Clear all** removes the profile and switches off both options. Deleting a conversation removes linked observations from active use. A copied conversation or previously saved ZIP may still contain its own copy of the text.

## Backups and removal

**Export ZIP** includes one workspace, its materials, notes, chat text, learning records and memory entries. It excludes credentials, global settings, unsent chat drafts and attached chat image bytes. Restore creates a separate workspace and starts with daily backups and both memory switches off.

**Back up daily** is optional. The app checks on startup, when enabled and hourly while open. It keeps up to three daily ZIPs per opted-in workspace in the data folder. Use a separate private destination for a backup that must survive a disk failure.

**Upgrading** preserves the original library and makes a separate working copy. A pre-upgrade ZIP is a whole-library backup. It can include the earlier sharing preferences. Follow `Upgrade.txt` and review those settings after a recovery. **Review copies…** under Backups imports a single workspace from a local conflict copy with sharing of its memory disabled.

Removing an imported file leaves the external original intact. Removing a workspace deletes its live entry and attempts to remove its private copies. Earlier libraries, upgrade and workspace ZIPs, conflict and recovery copies, independent chat variants and externally synchronised copies may remain. Review them separately. To remove a saved credential, use **Remove API key** and save the settings, or use **Sign out** for ChatGPT.

For a public issue, use invented examples. Do not attach real course documents, exported workspaces, account details, access keys or screenshots containing private content.
