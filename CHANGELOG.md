# Changelog

All user-visible changes of AnWa-IMAP-Archiver.

## v0.16.0 (2026-12-29)

- New: the manual in the program, with pictures, a full-text search and the way back after a link. It replaces the short guide.
- New: F1 opens the topic that fits the field, tab or window, also in dialogs, and every window has a help button in the title bar.
- New: the manual in German and English in `docs/manual`.

## v0.15.0 (2026-12-28)

- New: rules and filters can test a period of dates, a range for size and age, and whether a mail is archived.
- Changed: "+ Bedingung" opens a list of everything that a condition can test, in the form and in the graph.
- Changed: a switch above the mail list changes between the simple filters and the advanced filter. Only the one that is shown has an effect; the search applies to both.
- Changed: files with rules and filters have a new format version. Older versions of the program cannot read files that this version has saved.

## v0.14.0 (2026-12-28)

- New: advanced filters for the mail list. "Erweitert…" above the list opens an editor with the form, the graph and the code of the rules; a filter has the action "Anzeigen" and works on the mails that are shown, on the server and in the archive. It works together with the search and the other filters.
- New: a rule can be chosen as a filter. The list then shows the mails for which the rule has an action; the rule does not run. "Aus Regel…" makes a filter of a rule that is saved on its own.
- New: filters are saved apart from the rules, and are exported to and imported from their own files, as JSON or as code (`*.py`).
- Mails for which a filter has no clear answer are hidden, and their number stands above the list.

## v0.13.0 (2026-12-28)

- New: the tab "Code" shows a rule in the notation of Python with German names, for example `if mail.betreff.enthält("Rechnung"):`. The code can be edited; text without a mistake changes the rule at once, and a mistake is shown with its line. Blocks of the graph keep their places. The code is only read, never executed.
- New: rules can be exported as code (`*.py`) and imported from it, next to the own format. Imported rules are switched off at first.

## v0.12.0 (2026-12-28)

- New: several blocks can be selected with a frame, with Ctrl and a click, or with Ctrl+A. They are moved and deleted together.
- New: connections and the inputs and outputs of blocks can be selected. A new block goes into the selected connection or to the selected input or output, and Del deletes a selected connection. A line above the graph says where the next block goes; blocks that do not fit there are paler.
- New: "ja" and "nein" are shown in green and red in the graph at any time. A click on the result of a condition switches it, so that a rule can be tried out without mails.
- New: the mouse wheel zooms at the pointer up to 250 %, next to a slider. The right or the middle mouse button moves the visible part. A button hides the list of rules, and the width of the fields can be changed.
- Changed: the window "Regeln" and the blocks open larger.
- Changed: the only input of a deleted "UND", "ODER" or "NICHT" takes its place.

## v0.11.0 (2026-12-28)

- New: conditions, "UND", "ODER" and "NICHT" are blocks of their own in the graph. Solid lines show the way of the mail, dashed ones the results of the conditions. A result can go to several blocks.
- New: the way of a mail from the dry run also shows the result of every condition.
- New: the size of a block can be changed with the mouse at its lower right corner, or with Shift and the arrow keys. Size and place are saved. A double click on the corner fits the size to the text.
- Changed: the form separates conditions by a line with "UND" or "ODER", and every group has its own frame, so that it is clear how they belong together.
- Changed: a block that grows moves the blocks away that it would cover.
- Changed: the rules are saved in a new format that earlier versions do not read. Existing rules are taken over; their graph is arranged once anew.

## v0.10.0 (2026-12-28)

- New: the window "Regeln" sorts mails on the server and in the archive. A rule has nested conditions (all, any, none) on sender, recipient, subject, text, any header, attachment, contact, size, age and state, with "then" and "else". It moves, copies, archives, flags, marks as read, puts into the trash or keeps a mail.
- New: rules are edited in a form or as connected blocks. Both show the same rule.
- New: a dry run shows for every mail what would happen and why, also where several rules match. Only what it has shown is carried out, for all rules or a single one. Rules never run by themselves.
- New: the folder structure shows how many rules use a folder and opens them. Rules follow a renamed folder, and a removed one needs a replacement.
- New: rules can be exported to a JSON file and imported from one. Imported rules are switched off at first.

## v0.9.0 (2026-12-28)

- New: the window "Ordnerstruktur" keeps a planned folder structure with a description for every folder. It compares the structure with an account on the server or in the archive, shows which folders are missing or additional, and creates the chosen missing ones after a confirmation. Existing folders and mails are not touched.
- New: the folder structure can be exported to a JSON file and imported from one.
- New: empty archive folders that belong to the structure are shown and can take mails.

## v0.8.0 (2026-12-27)

- New: filters for the folder list and for the target folders in the dialog for moving. Both are remembered. The row above the folders then stands for the filtered folders only.

## v0.7.0 (2026-12-27)

- New: selected mails and folders can also be moved in the archive, to other folders and accounts. The files are not changed, and the server still knows them as archived.
- New: the dialog for moving starts with the last target, separately for the server and the archive.
- New: "Mit Unterordnern auswählen" also works in the archive.

## v0.6.0 (2026-12-27)

- New: selected mails and folders can be moved on the server to another folder or another account, also into a new folder. Between accounts a mail is deleted at its old place only after its copy was loaded again and compared.
- New: a right click on highlighted mails or folders opens a menu to select them, folders also with their subfolders. Several folders can be highlighted at once.
- Fixed: subfolders of the inbox are shown below the inbox.

## v0.5.0 (2026-12-27)

- New: the selection shows how much space the chosen mails save on the server, also as a share of the mailbox.
- New: the space saved by archiving, permanent deletion and the server clean-up is shown in the result and below the account.

## v0.4.0 (2026-12-27)

- New: the account list shows the number of folders and mails and the size of every mailbox on the server, and the sum of all accounts.

## v0.3.0 (2026-12-27)

- New: "Thunderbird aufräumen" removes greyed-out folders and mails that Thunderbird still shows after archiving. It asks before it closes Thunderbird, keeps the old local copy as a backup and starts Thunderbird again.
- New: guide in the application (question mark in the title bar or F1).

## v0.2.1 (2026-12-27)

- Fixed: a folder that is deleted on the server is also unsubscribed, so that other mail programs such as Thunderbird no longer show it greyed out.

## v0.2.0 (2026-12-27)

- New: mailbox view with the folders and mails of an account on the server, with sizes including attachments. Mails can be read without marking them as read.
- New: everything, folders or single mails can be selected for archiving.
- Changed: archiving moves mails by default ("Löschen auf Server"). A mail is deleted on the server only after its complete copy, including attachments, was verified in the archive. Folders stay unless a separate option is switched on.
- New: permanent deletion of selected mails on the server and in the archive, after a confirmation.
- New: the archive reads like a mail program: folders, sortable list, HTML mails with their pictures, attachments can be opened and saved. Pictures from the internet are loaded only on request.
- New: filters for size, date, attachments, unread and not archived mails, sorting by every column, and full-text search on the server and in the archive.
- Changed: the window comes to the front at start, also when the setup starts it.
- Changed: the search index is rebuilt once at the first start.

## v0.1.1 (2026-12-27)

- Changed: a new account starts with the server `imap.strato.de`, port 993 and TLS.

## v0.1.0 (2026-12-27)

- New: any number of IMAP accounts with password or app password, TLS, STARTTLS, private CA and folder selection.
- New: incremental archiving as original `.eml` files; the server is only read.
- New: full-text search and mail view with attachments.
- New: archive check with checksums and automatic rebuild of the search index.
- New: server clean-up of old archived mails with preview and confirmation.
