# AGENTS.md

## Project language

Keep the product name “Nur Für Dich”. Use the original product name in filenames as NurFurDich. The study chat and tutor replies use German with Swiss spelling. Use English for other application screens, project documentation, new generic files and folders, code comments, and public release notes. Keep imported course material and existing user content in their original form. Preserve compatibility with older data, backups, and credentials.

## Private work materials

Put private PDFs, third-party design references, draft screenshots, test exports, and personal data in workplace/. Keep /workplace/ in .gitignore. Keep its contents out of commits, pushes, release archives, executable bundles, screenshots for publication, and generated fixtures. Never force-add this folder.

Publish project code, documentation, synthetic examples, and materials cleared for redistribution. Record the source, licence and required attribution for any third-party material. Store API keys in Windows Credential Manager.

Before committing or releasing, review the staged files and the release package. Run git ls-files -- workplace and resolve any matches before publication. For a fresh public repository, copy only reviewed files and start with new Git history. Keep private PDFs, build caches and test exports outside public history.
