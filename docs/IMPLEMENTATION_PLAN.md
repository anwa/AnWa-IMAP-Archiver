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

## M9 – Folder structure (`feature/folder-structure`, v0.9.0)

- [x] Planned folders with descriptions, saved, exported and imported as JSON
- [x] Comparison with an account on the server or in the archive; missing folders are created after a confirmation
- [x] Empty archive folders of the structure are shown and offered as targets
- [ ] Tested by the user with real accounts

## M10 – Rules (`feature/rules`, v0.10.0)

Goal (user decision, 2026-12-28): the best possible program to filter, sort and archive mails. The rules follow what is useful, not what Thunderbird or another mail program can express; an export there is an extra that reports what it cannot carry over. The graphical editor is a complete view for branched flows, not a preview. The design is in `docs/RULES.md`.

- [x] Rules with nested conditions (and, or, not) on sender, recipient, subject, text, any header, attachment, size, age and state
- [x] Actions on the server: move, copy, flag, archive, trash; in the archive: move. All of them use the existing safe code
- [x] Dry run with the matches per rule, overlaps and the rest, before anything is changed
- [x] Two views of the same rules: a form, and a graphical editor with connected blocks as in Node-RED or n8n
- [x] The folder structure shows how many rules refer to a folder, lists them and jumps to a rule
- [x] Export and import in an own format
- [ ] Tested by the user with real accounts

## M11 – Clearer rules (`feature/rule-graph`, v0.11.0)

- [x] Conditions separated by the word that joins them, every group with its own frame, in the form
- [x] Conditions, "UND", "ODER" and "NICHT" as blocks of their own (user decision, 2026-12-28); the "Wenn" block only takes the result
- [x] The way of a mail shows the result of every condition
- [x] Blocks can be resized; size and place are saved
- [ ] Tested by the user

## M12 – Editing the graph (`feature/graph-selection`, v0.12.0)

- [x] Several blocks selected, moved and deleted together
- [x] Connections, inputs and outputs selected as the place for the next block; a text says where it goes; Del deletes a connection
- [x] Results in green and red at any time; conditions switched by a click to try a rule out
- [x] Zoom with the wheel and a slider, more room for the graph
- [ ] Tested by the user

## M13 – Rules as code (`feature/rule-code`, v0.13.0)

- [x] Notation of Python with German names that holds everything that a rule means
- [x] Tab "Code" with colours, line numbers, the line of a mistake and code to insert
- [x] Export to and import from `*.py`
- [ ] Tested by the user

## M14 – Advanced filters (`feature/mail-filter`, v0.14.0)

- [x] Filters for the mail list with the editor of the rules: form, graph and code
- [x] Rules chosen as a filter, and turned into a filter of their own
- [x] Filters saved, exported and imported apart from the rules
- [ ] Tested by the user with real accounts

## M15 – More properties and one filter at a time (`feature/filter-properties`, v0.15.0)

- [x] Period of dates, range for size and age, and "archived" for rules and filters, in the form, the graph and the code
- [x] "+ Bedingung" offers all properties
- [x] A switch shows either the simple filters or the advanced one, and only that one has an effect
- [ ] Tested by the user with real accounts

## M16 – Manual and help (`feature/help-manual`, v0.16.0)

- [x] Manual in German and English with pictures of made-up mails; German version of the README
- [x] Help window that shows the German manual, with a full-text search, links and the way back
- [x] F1 and a button in the title bar open the topic that fits, in every window
- [ ] Tested by the user

## M17 – Rules and Thunderbird (v0.17.0)

- [ ] Export to and import from the message filters of Thunderbird, with a backup, only while Thunderbird is closed, and with a report of what cannot be converted

## Ideas, not planned

- Archiving on a schedule without an open window
- OAuth2 sign-in for Microsoft and Google accounts
