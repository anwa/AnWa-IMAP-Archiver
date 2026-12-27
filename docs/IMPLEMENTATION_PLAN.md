# Implementation Plan

Each milestone is implemented on its own branch and merged into `main` when the user confirms it is complete (see `AGENTS.md`).

## M1 – Archive, search and clean-up (`feature/archiver`, v0.1.0)

- [x] Solution, design library, settings, logs and installer recipe as in AnWa-E-Planer
- [x] Any number of accounts, passwords in the Windows Credential Manager
- [x] Incremental archiving into `.eml` files, index rebuild, archive check
- [x] Full-text search and mail view
- [x] Server clean-up with preview and confirmation
- [x] Tested by the user with real accounts

## M2 – Mailbox view and moving mails (`feature/mailbox`, v0.2.0)

- [x] Folders and mails of the server with sizes, reading without changing anything
- [x] Selection of everything, folders or single mails
- [x] Moving with verification of the complete copy, optional deletion of empty folders
- [x] Permanent deletion on the server and in the archive
- [x] Archive as a mail program: HTML view, attachments, sorting, filters, full-text search
- [x] Window in the foreground at start
- [x] Tested by the user with real accounts

## M3 – Thunderbird clean-up and guide (`feature/mailbox`, v0.3.0)

- [x] Unsubscribe missing folders, reset the local copy of an account with a backup
- [x] Close Thunderbird after a question and start it again
- [x] Guide in the application
- [ ] Tested by the user with real accounts

## M4 – Account overview (`feature/account-overview`, v0.4.0)

- [x] Folders, mails and size of every mailbox in the account list, read in the background
- [ ] Tested by the user with real accounts

## M5 – Saved space (`feature/saved-space`, v0.5.0)

- [x] Space saved by the selection, and by the last run or deletion of every account
- [ ] Tested by the user with real accounts

## M6 – Moving on the server (`feature/move-mails`, v0.6.0)

- [x] Selection of highlighted mails and folders through a context menu
- [x] Moving mails and folders to other folders and accounts, with verification of every copy between accounts
- [ ] Tested by the user with real accounts

## M7 – Moving in the archive (`feature/move-in-archive`, v0.7.0)

- [x] Moving mails and folders to other folders and accounts of the archive, also known after a rebuild of the index
- [x] Last target of a move selected again
- [ ] Tested by the user with the real archive

## M8 – Folder filter (`feature/folder-filter`, v0.8.0)

- [x] Remembered filters for the folder list and for the target folders of a move
- [ ] Tested by the user with real accounts

## Ideas, not planned

- Archiving on a schedule without an open window
- OAuth2 sign-in for Microsoft and Google accounts
