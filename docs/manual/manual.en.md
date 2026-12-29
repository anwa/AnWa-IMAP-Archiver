# Manual AnWa-IMAP-Archiver

AnWa-IMAP-Archiver shows the mailboxes of any number of IMAP accounts and fetches mails from there into an archive of your own on a hard disk or a NAS. There they stay readable and searchable, also without the internet. The user interface is German; this manual names the German labels.

> **The most important thing first:** archiving means moving. After a check, the mails are deleted on the server unless you switch off **Löschen auf Server** (delete on the server). The archive is then often the only copy. Include the archive folder in your backup.

## Contents

- [Installation](#installation)
- [First steps](#first-steps)
- [Setting up accounts](#setting-up-accounts)
- [Viewing and finding mails](#viewing-and-finding-mails)
- [Archiving mails](#archiving-mails)
- [What is deleted when](#what-is-deleted-when)
- [Moving mails and folders](#moving-mails-and-folders)
- [Planning the folder structure](#planning-the-folder-structure)
- [Sorting mails with rules](#sorting-mails-with-rules)
- [Server clean-up](#server-clean-up)
- [Gmail](#gmail)
- [Thunderbird clean-up](#thunderbird-clean-up)
- [Backing up and checking the archive](#backing-up-and-checking-the-archive)
- [Program data](#program-data)
- [When something does not work](#when-something-does-not-work)

## Installation

Download `AnWaImapArchiver-Setup-X.Y.Z.msi` from the [releases](https://github.com/anwa/AnWa-IMAP-Archiver/releases/latest) and run it. The program runs on Windows (x64) and includes .NET. The setup is not signed, so Windows may show a warning.

A newer version replaces the installed one. Settings, accounts, rules and the archive stay, also when you uninstall the program.

The program shows HTML mails with Microsoft Edge WebView2, which is part of Windows 11. Without it, mails appear as text.

## First steps

1. Use the folder icon in the title bar (**Archivordner wählen**, choose archive folder) to choose a folder for the archive. It can be on a network drive.
2. Add an account with the plus below the list of accounts.
3. Click the account. **Server** shows the folders and mails of the mailbox, **Archiv** the archived ones.
4. To try it out, tick a few unimportant mails and choose **Archivieren…** (archive).

![Main window with accounts, folders, mails and the selected mail](images/main.png)

From left to right, the window shows accounts, folders, mails and the selected mail. Drag the gaps between them to change the widths. The icons in the title bar are, from left to right:

| Icon | Effect |
|---|---|
| Archivordner wählen (choose archive folder) | Sets where the mails are stored |
| Archiv prüfen (check archive) | Compares all files with their checksums |
| Ordnerstruktur (folder structure) | Plans folders and creates missing ones |
| Regeln (rules) | Sorts mails on the server and in the archive |
| Thunderbird aufräumen (Thunderbird clean-up) | Removes deleted mails and grey folders from Thunderbird |
| Design (theme) | Changes between light, dark and the setting of Windows |
| Handbuch (manual) | Opens the German version of this manual, also with F1 |
| Info (about) | Shows the version and where data is stored |

### Help in the program

F1 or the question mark in the title bar opens the German manual at the place that fits the part of the window you are using. This works in every window, also while a dialog is open.

- **Handbuch durchsuchen** (search the manual) finds topics that contain all entered words and marks the words in the text. Ctrl+F goes to the search box.
- **Zurück** (back, the arrow in the title bar or Alt+Left) returns to the previous topic after a link.

## Setting up accounts

![Window for adding an account](images/account.png)

1. Enter the name, IMAP server, user name and password. New accounts start with the values of the German provider Strato (`imap.strato.de`, port 993, TLS); change them for other providers.
2. **Verbindung testen und Ordner laden** (test connection and load folders) checks the entries and shows the folders of the account.
3. **Konto archivieren** (archive account) archives the ticked folders. Without a selection of your own, these are all folders except junk and trash. New folders are included automatically.

Some providers require an app password, or IMAP must be switched on there first. The program does not support signing in with OAuth2, so accounts that only allow OAuth2 cannot be used.

- **Verschlüsselung** (encryption): TLS is the default. Without encryption or without the certificate check, a warning appears.
- **Zertifikat** (certificate): for a server of your own, you can enter the certificate of your own CA here.
- **Passwort** (password): it is kept in the Windows Credential Manager, not in the settings.

The program identifies a mailbox by user name and server. When you change one of them, the account counts as a new mailbox with its own archive folder.

**Konto entfernen** (remove account, the bin below the list of accounts) removes the account and its saved password from the program. Nothing changes on the server, and the archived mails stay.

## Viewing and finding mails

Reading changes nothing on the server, not even the read state. Below each account you see the number of folders and mails and the size of the mailbox, and their sum at **Alle Konten** (all accounts). All sizes include attachments. The program reads the numbers in the background at start.

- **Sorting:** a click on a column header sorts the mails. **Größte zuerst** (largest first) sorts the folders by size.
- **Ordner filtern** (filter folders): shows only folders whose name contains all entered words. The filter also stays after a restart; the cross in the box clears it. What is selected in hidden folders stays selected.
- **Search in the archive:** the search box covers subject, sender, recipients, text and the names of attachments.
- **Search on the server:** the search box filters by subject, sender and recipients at once. The server searches the text of the mails only after **Volltext** (full text) or the Enter key.
- **Simple filters:** size, period and **Mit Anhang** (with attachment), on the server also **Ungelesen** (unread) and **Nicht archiviert** (not archived).

### Advanced filter

The switch **Erweiterter Filter** (advanced filter) above the list of mails replaces the simple filters. Only the filter that is shown has an effect, together with the search box.

**Bearbeiten…** (edit) opens filters of your own with combined conditions. The editor is the same as for [rules](#sorting-mails-with-rules); the action is called **Anzeigen** (show) here. At **Filter oder Regel** (filter or rule) you choose a saved filter or a rule. A rule shows only the mails here for which it has an action; it is not carried out, and its account and folders do not matter. **Aus Regel…** (from rule) in the editor turns it into a filter of its own. Filters have their own files for export and import.

When a filter asks for the text or a header, the program loads mails from the server for this. That can take a while in large folders. Mails without a clear answer stay hidden; their number is shown above the list.

### Reading mails

Scripts in mails never run. The program loads pictures from the internet only after **Bilder laden** (load pictures), because senders can tell from this that the mail was read. Attached documents and pictures can be opened directly, all other attachments can only be saved.

**Im Mailprogramm öffnen** (open in mail program) or a double click opens an archived mail in your mail program. **Datei zeigen** (show file) leads to its file. Save a mail on the server with **Als Datei speichern…** (save as file).

## Archiving mails

1. Tick folders or single mails. Highlight several rows with Ctrl or Shift. A right click then opens a menu with **Auswählen** (select), for folders also **Mit Unterordnern auswählen** (select with subfolders). For mails, the space bar works, too.
2. Choose **Archivieren…**. On the left, **Konto archivieren** takes all mails of an account and **Alle archivieren** (archive all) those of all accounts.
3. Check the options and start.

![Dialog for archiving with deletion on the server](images/archive.png)

- **Löschen auf Server** is always on at first: the mails are moved into the archive. Without it they are only copied, and nothing changes on the server.
- **Leere Ordner auf dem Server ebenfalls löschen** (also delete empty folders on the server) is always off at first. When it is on, the program deletes completely selected folders that are empty afterwards and have no subfolders. Inbox, junk, trash, drafts and sent stay.

> With **Löschen auf Server**, unread and flagged mails disappear from the server, too, and so do mails that were archived earlier. If you only want to remove old mails, copy first and then use the [server clean-up](#server-clean-up).

Below the list of mails you see how much space the selected mails take on the server. After the run, the account shows how much was saved. You can cancel a run at any time. What was archived and deleted until then stays that way, and the next run continues there.

## What is deleted when

The program deletes on the server only after a step that you confirm yourself. Nothing runs on a schedule.

| Action | On the server | In the archive | Permanent? |
|---|---|---|---|
| Archiving with **Löschen auf Server** | deleted after the check | stays | on the server yes, the copy is in the archive |
| Archiving without this option | stays | added | – |
| Rule with **Archivieren** | deleted after the check, there is no option for it | stays | on the server yes, the copy is in the archive |
| Rule with **In den Papierkorb** (to the trash) | is in the trash | unchanged | no, until you or the provider empty the trash |
| **Server aufräumen…** (server clean-up) | deleted after a preview and the check | stays | on the server yes, the copy is in the archive |
| Moving to another account | deleted at the old place after the check | unchanged | the mail is in the other account |
| **Endgültig löschen…** (delete permanently) at **Server** | deleted, also without a copy in the archive | unchanged | **yes** |
| **Endgültig löschen…** at **Archiv** | unchanged | the file is deleted | **yes** |

"Deleted" means: without the trash, neither on the server nor in Windows. The program cannot undo it. With Gmail the result can be different, see [Gmail](#gmail).

### The check before a deletion

When archiving, for rules with **Archivieren** and for **Server aufräumen…**, the program deletes a mail only when all of this is true:

- Its file in the archive exists and still has the checksum of the downloaded mail. The file is the complete original with all attachments.
- The server still has the same mail under the same number: Message-ID and size are equal. Otherwise the program loads the mail again, and its checksum must be the same.
- The server can delete single mails (IMAP extension UIDPLUS). Without it, the program deletes no mails there.

If something is not true, the mail stays on the server, and the message names the folder.

### Deleting permanently

![Question before the permanent deletion on the server](images/delete.png)

**Endgültig löschen…** does not check whether there is a copy. On the server, however, the question names how many of the mails are not in the archive and will be lost.

In the archive, the command deletes the file. If the mail is still on the server, it returns to the archive the next time its folder is archived. If it is no longer there, it is lost.

## Moving mails and folders

**Verschieben…** (move) brings selected mails and folders to another folder or another account. Server and archive are separate: mails are moved only where you are at the moment.

![Dialog for moving to another account](images/move.png)

1. Select mails or folders, then choose **Verschieben…**.
2. Choose the target account and the target folder. You can name a new subfolder right away. The next time, the last target is still set.
3. When whole folders are selected, **Ganze Ordner als Unterordner verschieben** (move whole folders as subfolders) decides whether the folder itself moves or only its mails.

**On the server:**

- Within an account, the server moves the mails itself.
- Between two accounts, the program copies each mail and loads the copy again to check it. Only when its content matches does it delete the original. This takes time with many mails.
- The inbox and special folders stay, only their mails move. Folders that are not empty or have other subfolders stay, too.
- Mails that were archived before count as not archived at the new place and are archived once more the next time.

**In the archive:** the files move and are not changed. Nothing changes on the server, and the mails still count as archived there. The old folder stays on the disk but is no longer shown without mails.

## Planning the folder structure

In **Ordnerstruktur** you define which folders there should be and what belongs in them.

![Folder structure compared with an account](images/structure.png)

1. Create the structure with **Neuer Ordner** (new folder) and **Unterordner** (subfolder), and enter the name and description on the right. Changes are saved at once.
2. At **Abgleichen mit** (compare with), choose an account on the server or in the archive. Every folder then shows whether it exists or is missing.
3. Untick folders that this account does not need and choose **Fehlende anlegen…** (create missing ones).

The comparison changes no existing folders and mails. Upper and lower case do not matter, so that no folder is created twice. Empty folders in the archive are only shown when they belong to the structure. Renaming and **Entfernen** (remove) only apply to the structure, not to the accounts. **Exportieren…** (export) and **Importieren…** (import) save and load a structure; an import replaces the current one after a question.

The number beside a folder shows how many rules use it. A click on it lists the rules and opens them. When you rename the folder, the rules follow.

## Sorting mails with rules

A rule says which mails it applies to and what happens to them. Rules only run when you start them.

![Rule in the graphical editor](images/rules.png)

1. Choose **Neue Regel** (new rule) and fill it in at **Formular** (form), **Grafisch** (graph) or **Code**. All three show the same rule. Changes are saved at once.
2. At **Probelauf** (dry run), choose which mails to look at, then **Probelauf starten** (start dry run). It shows the result and the reason for every mail and changes nothing.
3. Choose a tile, for example only one rule, and then **… Mails ausführen…** (carry out) at the bottom right.

![Dry run with the result for every mail](images/dry-run.png)

Only mails that the dry run has shown are carried out. A mail that has changed since then stays untouched.

### Actions

| Action | Effect on the server |
|---|---|
| **Verschieben** (move) | To another folder, also of another account |
| **Kopieren** (copy) | To another folder; mails that are already there are left out |
| **Archivieren** (archive) | Into the archive; after the [check](#the-check-before-a-deletion), the original is deleted on the server |
| **In den Papierkorb** (to the trash) | Into the trash of the account |
| **Markieren** (flag), **Als gelesen markieren** (mark as read) | Sets the flag; no rule removes one |
| **Im Ordner lassen** (leave in the folder) | The mail stays, and no later rule takes it |

In the archive there are only **Verschieben** and **Im Ordner lassen**. A rule cannot permanently delete a mail without a copy.

The order counts: the topmost rule that moves, archives, trashes or keeps a mail wins. Flagging and copying do not end the search. When a target folder is missing or something is not known, the mail stays untouched. Create missing folders in the folder structure.

### Conditions

**+ Bedingung** (condition) shows everything that can be tested: sender, recipient, subject, text, header, date, age, size, attachment, unread, flagged, archived, and whether the sender is a contact.

- Separate search texts with commas; one of them is enough. Upper and lower case do not matter. Put a text that contains a comma in quotation marks.
- Size and age can also lie between two values. For the date, **Von** (from) or **Bis** (to) is enough; both days are included.
- A contact is somebody you have written to. The program reads the sent mails for this; the list stays on your PC.

### The graphical editor

Solid lines are the way of the mail, dashed ones the results of the conditions. Green stands for "ja" (yes), red for "nein" (no). A click on the word at a condition switches it, so that you can try out the rule without mails.

- **Connecting:** drag from the dot at the right edge of a block to the next one.
- **Inserting:** first click a line, a connector or a block. The new block goes there. The line above the graph names the place.
- **Combining:** results go into the **Wenn** (if) directly or through **UND** (and), **ODER** (or) and **NICHT** (not).
- **Several blocks:** drag a frame or click with Ctrl. Del deletes the selection, the arrow keys move it.
- **Size:** drag the corner at the bottom right. A double click on it fits the block to its text.
- **View:** the mouse wheel zooms, the right mouse button moves the visible part.

### Code and files

**Code** shows the rule in the notation of Python with German names. The code is only read, never executed. After a mistake, its line is shown above, and the rule stays as it was. Comments are not saved.

```python
@regel("Rechnungen", aktiv=True, ort="Server", ordner="Posteingang")
def rechnungen(mail):
    if mail.betreff.enthält("Rechnung", "Abrechnung") and mail.anhang:
        markieren()
        verschieben("Rechnungen")
```

**Exportieren…** and **Importieren…** know two file types: `*.json` is the program's own format with the places of the blocks, `*.py` is code. Imported rules are switched off at first. The whole notation is described in [RULES.md](https://github.com/anwa/AnWa-IMAP-Archiver/blob/main/docs/RULES.md).

## Server clean-up

**Server aufräumen…** deletes old mails of the selected account on the server that are already in the archive. This is useful when you archive without **Löschen auf Server** and want to keep the newer mails on the server.

![Preview of the server clean-up](images/cleanup.png)

1. Choose the age, from 3 months to 10 years. The arrival on the server counts, not the date in the mail.
2. **Markierte behalten** (keep flagged) and **Ungelesene behalten** (keep unread) are on. Without them, such mails are deleted, too.
3. **Vorschau laden** (load preview) shows the mails per folder and changes nothing. Untick folders that should stay.
4. **Vom Server löschen…** (delete from the server) deletes permanently after a question. Every mail is [checked](#the-check-before-a-deletion) once more before.

Mails without a Message-ID and mails that are not in the archive always stay on the server.

## Gmail

> The program was not tested with Gmail. Archive without **Löschen auf Server** first, and then try the deletion with a few unimportant mails.

- **Signing in:** you need an app password. Google only offers it for accounts with 2-Step Verification ([Google help](https://support.google.com/accounts/answer/185833)). For Workspace accounts, Google requires OAuth, which this program does not support.
- **Labels are folders:** a mail with several labels appears in several folders. The archive then stores it in each of them.
- **All Mail:** this folder also contains the mails of the other folders. **Konto archivieren** includes it unless you untick it in the account, and stores these mails twice. Without it, mails that have no other label are missing.
- **Deleting:** the program deletes a mail in the folder in which it is selected. According to the [Google help](https://support.google.com/mail/answer/78892), mails deleted from an IMAP folder are still found in "All Mail". Then no space is freed at Google, even if the program reports it as saved ("eingespart").
- **Do not rely on it:** what Gmail does with deleted mails depends on the IMAP settings there. If Gmail puts them in the trash, Google deletes them after 30 days. The Google help does not describe what happens when a mail is deleted in "All Mail" itself. Treat every deletion as permanent.
- **Empty folders:** leave **Leere Ordner auf dem Server ebenfalls löschen** off. The program does not recognise the Gmail folders "Important" and "Starred" as special folders.

The same applies to other providers that work with labels instead of folders.

## Thunderbird clean-up

Thunderbird remembers mails and folders on the PC. After archiving, it therefore sometimes still shows deleted mails or grey folders. The clean-up deletes no mails on the server and nothing in the archive.

![Dialog for the Thunderbird clean-up](images/thunderbird.png)

1. Choose **Thunderbird aufräumen** in the title bar and tick the accounts.
2. Decide what is cleaned up:
   - **Graue Ordner entfernen** (remove grey folders) unsubscribes folders on the server that no longer exist there. It does not change existing folders and mails. The same account must also be set up in this program.
   - **Gelöschte Mails entfernen** (remove deleted mails) puts the local copy of the account aside. Thunderbird then loads folders and mails from the server again, which can take a while.
3. Start with **Aufräumen** (clean up). If Thunderbird is open, the program asks whether it may close it, and starts it again afterwards. Answer open questions in Thunderbird, for example about a draft. If Thunderbird does not close, the program stops and changes nothing.

The program does not delete the previous copy. It is in the Thunderbird profile in the folder `ImapMail-Sicherung_…` and still takes up space. Thunderbird no longer shows mails that were only in this copy and no longer on the server; they are still in the backup. Delete the folder yourself when everything in Thunderbird is right.

Filters, passwords and "Local Folders" in Thunderbird stay. Columns and sorting of single folders may be reset. If a Thunderbird filter moves mails into a deleted folder, change the filter there.

## Backing up and checking the archive

```text
<archive folder>\
└─ Privat\                  one folder per account
   ├─ INBOX\                one folder per mail folder
   │  └─ 2026-03-14_091200_Rechnung_1000-42_0123456789ab.eml
   └─ Arbeit\Projekte\
```

Every mail is an `.eml` file of its own with its original content. Many mail programs can open such files. Leave the files `_account.json`, `_folder.json` and `_moved.json` in place: the program uses them to rebuild its search index.

- **Backup:** back up the whole archive folder. The program does not make a second copy.
- **Archiv prüfen:** the shield icon compares every file with its checksum. The next run loads missing and changed mails again, but only when they are still on the server. Otherwise you need your backup.
- **Several PCs:** only one PC should archive into the same archive folder. Another one can read it, too; it builds a search index of its own for this.

## Program data

| Data | Location |
|---|---|
| Settings, accounts, rules, filters, folder structure, search index, logs | `%LOCALAPPDATA%\AnWa-IMAP-Archiver` |
| Passwords | Windows Credential Manager |
| Mails | the chosen archive folder |

The search index is only a cache. When it is missing, for example on a new PC, the program rebuilds it from the archive. The program does not write passwords, subjects and mail addresses to the log. Error messages of the server are in it word for word, however; look through the log before you pass it on.

## When something does not work

- **Sign-in refused:** check the user name and password. See whether the provider requires an app password or whether IMAP must be switched on first.
- **Archive folder not found:** connect the network drive or NAS and choose the folder again. The program does not create a missing archive folder itself.
- **Mails stayed on the server:** the message at the top names the folder and the reason. Another run tries again. If the server lacks UIDPLUS, the program cannot delete there.
- **Mail still visible in Thunderbird:** see [Thunderbird clean-up](#thunderbird-clean-up).
- **More details:** they are in the log. The info icon in the title bar shows where it is.
