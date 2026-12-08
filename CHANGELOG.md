# Changelog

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
