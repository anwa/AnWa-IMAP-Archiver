# AnWa-IMAP-Archiver

**English** | [Deutsch](README.de.md)

Windows desktop tool that shows the mailboxes of any number of IMAP accounts and moves or copies their mails into a local, searchable archive. The user interface is German.

The [manual](docs/manual/manual.en.md) explains all functions step by step and names what is deleted when.

## Features

- **Any number of accounts**, archived one by one or all together. A failing account does not stop the others.
- **Mailbox view** of the server: folders and mails with their sizes including attachments. Reading a mail does not mark it as read.
- **Account overview** with the number of folders and mails and the size of every mailbox, and their sum. The mailboxes are read in the background at start, one after the other; the last known values are shown until then.
- **Saved space**: the selection shows how much space the chosen mails save on the server, and the last result below the account names what was really saved.
- **Archiving moves mails.** Everything, folders or single mails can be selected. With "Löschen auf Server", on by default, a mail is deleted on the server after its complete copy was verified; without it, mails are only copied. An interrupted run continues where it stopped.
- **Folders stay on the server** unless the option to delete empty folders is switched on. The inbox and special folders always stay.
- **Moving on the server**: selected mails and whole folders move to another folder or another account. Between accounts, a mail is deleted at its old place only after its copy was loaded again and compared with the original.
- **Moving in the archive**: archived mails and folders move to other folders and accounts of the archive in the same way. The files are not changed, and nothing happens on the server. The dialog remembers the last target.
- **Folder structure**: a planned set of folders with descriptions is compared with accounts on the server and in the archive, and missing folders are created on request. The structure can be exported and imported.
- **Rules** sort mails on the server and in the archive: nested conditions, "then" and "else", edited in a form, as connected blocks or as code in the notation of Python. A dry run shows the result and the reason for every mail; only what it has shown is carried out. Rules are started by hand.
- **Selection by right click**: a menu selects the highlighted mails or folders, folders also with their subfolders.
- **Permanent deletion** of selected mails on the server or in the archive, after a confirmation.
- **Open archive format.** Every mail is one `.eml` file with its original content, in folders like those on the server. Mails deleted on the server stay in the archive.
- **Folder selection** per account for archiving a whole account. By default everything except junk and trash is archived; new folders are included automatically.
- **Full-text search** in subject, sender, recipients, text and attachment names of the archive. On the server, subject and names are filtered at once, and the server searches the full text on request.
- **Sorting and filters** by size, date, attachments, unread and not archived mails, and by folder name. The folder filters are remembered.
- **Advanced filters** for the mail list with nested conditions, edited like the rules. A rule can be chosen as a filter without running it. Filters are saved, exported and imported on their own.
- **Mail view** with HTML mails and their pictures. Scripts never run, and pictures from the internet are loaded only on request. Documents and pictures can be opened, all attachments can be saved. The view needs the Microsoft Edge WebView2 runtime, which is part of Windows 11; without it mails are shown as text.
- **Archive check** compares every file with its SHA-256 checksum. The next run loads missing or changed mails again when the server still has them.
- **Thunderbird clean-up** removes what Thunderbird still shows after archiving: it unsubscribes folders that no longer exist on the server and lets Thunderbird load an account again.
- **Manual** in the application: F1 opens the topic that fits the window, with a full-text search.
- **Server clean-up** deletes old archived mails on the server, only after a preview and a confirmation.

## Installation

Run `AnWaImapArchiver-Setup-X.Y.Z.msi` from the [latest release](https://github.com/anwa/AnWa-IMAP-Archiver/releases/latest) (Windows x64, self-contained, per machine). The setup is not signed, so Windows may show a warning. A newer version replaces the installed one; settings, accounts and the archive stay.

After archiving with "Löschen auf Server", the archive is often the only copy of a mail. Include the archive folder in your backup.

## Accounts

An account needs the IMAP server, user name and password. Some providers require an app password or IMAP to be switched on first. Sign-in with OAuth2 is not supported, so accounts that only accept OAuth2 cannot be used.

TLS and certificate verification are on by default. A private CA certificate can be given per account. Switching off the verification or the encryption shows a warning.

A new account starts with the server, port and encryption of the section `NewAccount` in `appsettings.json` (`imap.strato.de`, 993, TLS).

Passwords are stored in the Windows Credential Manager, not in the settings.

A mailbox is identified by user name and server. When either changes, the tool treats it as a new mailbox with its own archive folder.

## Archive

```text
<archive folder>\
└─ Privat\                       one folder per account, _account.json holds the mailbox
   ├─ INBOX\                     one folder per mail folder, _folder.json holds the original name
   │  └─ 2026-03-14_091200_Rechnung_1000-42_0123456789ab.eml
   └─ Arbeit\Projekte\
```

The file name consists of the date, the subject, the number of the mail on the server (UIDVALIDITY and UID) and the start of its SHA-256 checksum.

A mail that was moved in the archive has the number `0-0`, because its number belongs to the old folder. `_moved.json` in the old folder holds these numbers with the checksums, so that the mail on the server still counts as archived. The old folder therefore stays on the disk, also when it is empty.

The archive folder can be on a network drive. The search index is a cache in `%LOCALAPPDATA%\AnWa-IMAP-Archiver\Index`; when it is missing, for example on another PC, it is rebuilt from the archive. Only one PC should archive into the same folder.

## Check before a deletion

After archiving, a mail is deleted on the server only when

- its file in the archive matches the SHA-256 checksum of the downloaded mail; the file is the complete original with all attachments,
- the server still has the same mail under the same number: Message-ID and size are equal, or a second download has the same checksum,
- the server supports the IMAP extension UIDPLUS.

Otherwise the mail stays on the server, and the result names the folder.

## Server clean-up

The clean-up deletes mails that arrived on the server before a chosen age. Flagged and unread mails are kept unless the options are switched off. A mail is deleted only when

- it is in the archive and its file still matches the checksum,
- the server still has the same mail under the same number, compared by Message-ID; mails without a Message-ID stay,
- the server supports the IMAP extension UIDPLUS.

The deletion on the server is permanent. What it means at a provider with labels, such as Gmail, depends on the IMAP settings there; try it with a few mails first.

## Thunderbird clean-up

The clean-up needs Thunderbird closed. It asks before it closes Thunderbird, never forces it, and starts it again afterwards.

- "Graue Ordner entfernen" unsubscribes folders that are missing in the folder list of the server. It needs the same account (user and server) in this tool.
- "Gelöschte Mails entfernen" moves the local copy of the account into `ImapMail-Sicherung_<time>` in the Thunderbird profile and keeps the message filters. Thunderbird then loads everything again. The backup can be deleted when Thunderbird shows everything correctly.

Profiles are searched in `%APPDATA%\Thunderbird`. The configuration value `ThunderbirdDirectory` (environment variable or `appsettings.json`) names another folder.

## Data

| Data | Location |
|---|---|
| Settings, accounts, index, logs | `%LOCALAPPDATA%\AnWa-IMAP-Archiver` |
| Planned folder structure | `folder-structure.json` in the same folder |
| Passwords | Windows Credential Manager, `AnWa-IMAP-Archiver:<account id>` |
| Mails | the chosen archive folder |

The environment variable `ANWA_IMAP_ARCHIVER_DATA` replaces the data folder, for example for tests.

## Development

Requirements: Windows, .NET SDK 11 and the package `AnWaSoft.Design.Wpf` in the local feed named in `nuget.config`.

```text
dotnet build -warnaserror
dotnet test
dotnet run --project src/AnWaImapArchiver.App
pwsh tools/Build-Installer.ps1
```

The rules for working on this repository are in [AGENTS.md](AGENTS.md), the milestones in [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) and the release build in [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).

## License

[MIT](LICENSE)
