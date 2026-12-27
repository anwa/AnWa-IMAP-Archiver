# AnWa-IMAP-Archiver

Windows desktop tool that copies the mails of any number of IMAP accounts into a local archive and makes them searchable. The user interface is German.

## Features

- **Any number of accounts**, archived one by one or all together. A failing account does not stop the others.
- **Archiving only reads the server.** Nothing is changed or marked as read. Every run loads only new mails, and an interrupted run continues where it stopped.
- **Open archive format.** Every mail is one `.eml` file with its original content, in folders like those on the server. Mails deleted on the server stay in the archive.
- **Folder selection** per account. By default everything except junk and trash is archived; new folders are included automatically.
- **Full-text search** in subject, sender, recipients, text and attachment names, with filters for account, folder and attachments.
- **Mail view** as text, attachments can be saved, and the original opens in the default mail program. HTML mails are shown as text and load nothing from the internet.
- **Archive check** compares every file with its SHA-256 checksum. The next run loads missing or changed mails again when the server still has them.
- **Server clean-up** deletes old archived mails on the server, only after a preview and a confirmation.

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

The archive folder can be on a network drive. The search index is a cache in `%LOCALAPPDATA%\AnWa-IMAP-Archiver\Index`; when it is missing, for example on another PC, it is rebuilt from the archive. Only one PC should archive into the same folder.

## Server clean-up

The clean-up deletes mails that arrived on the server before a chosen age. Flagged and unread mails are kept unless the options are switched off. A mail is deleted only when

- it is in the archive and its file still matches the checksum,
- the server still has the same mail under the same number, compared by Message-ID; mails without a Message-ID stay,
- the server supports the IMAP extension UIDPLUS.

The deletion on the server is permanent. What it means at a provider with labels, such as Gmail, depends on the IMAP settings there; try it with a few mails first.

## Data

| Data | Location |
|---|---|
| Settings, accounts, index, logs | `%LOCALAPPDATA%\AnWa-IMAP-Archiver` |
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
