## Mailbox full? Move it into your own archive

Is your mailbox filling up, but you do not want to throw anything away? AnWa-IMAP-Archiver shows the mailboxes of your IMAP accounts and moves mails into a folder on your PC or network drive. When you archive, a mail is deleted on the server only after its complete copy was verified. In the archive you can still read and search it, even without an internet connection.

## What the program can do

**Looking at mailboxes and mails**

- **Any number of accounts:** Every account shows the number of its folders and mails and the size of the mailbox. If one account fails, the others carry on.
- **Reading mails:** Looking at a mail changes nothing on the server, not even its read status. Scripts in mails never run, and pictures from the internet are loaded only when you ask for them.
- **Attachments:** Open documents and pictures directly and save any attachment. Archived mails also open in your mail program.
- **Full-text search:** Searches subject, sender, recipients, text and attachment names in the archive. On the server, subject and names are filtered at once, and the text is searched on request.
- **Sorting and filtering:** By size, period and attachment, on the server also by unread and not yet archived.
- **Advanced filter:** Your own filters with combined conditions, which you can save, export and import.

**Archiving and freeing space**

- **Archiving:** Single mails, whole folders, one account or all accounts. With the option **Löschen auf Server** (delete on the server) mails are moved, without it they are only copied. Afterwards you see how much space was saved.
- **Check before deletion:** The file in the archive must match the checksum of the downloaded mail, and the server must still have the same mail. Otherwise the mail stays there.
- **Server clean-up:** Deletes old mails that are already in the archive, from an age you choose. You see a preview first. Flagged and unread mails stay unless you decide otherwise.
- **Permanent deletion:** Removes selected mails from the server or the archive after a confirmation, even if there is no other copy.
- **Thunderbird clean-up:** Removes deleted mails and grey folders that Thunderbird still shows after archiving.

**Keeping things in order**

- **Moving:** Takes mails and folders to other folders and accounts, on the server and in the archive.
- **Folder structure:** Plan your folders once, compare them with every account and create the missing ones.
- **Rules:** Sort mails on the server and in the archive: move, copy, archive, flag or put them in the trash. In the archive they only move mails. You edit them as a form, as a graph or as code.
- **Dry run:** Shows for every mail what a rule would do and why. Only what you have seen there is carried out, and only when you start it.

**The archive**

- **Open format:** Every mail is an `.eml` file with its original content, in folders like those on the server. Many mail programs can open it.
- **Archive check:** Compares every file with its checksum and reports missing or changed mails.

**Also included**

- **Light and dark mode**, or the setting of Windows.
- **Manual in the program:** F1 opens the topic that fits, with a full-text search.

## Getting started

1. Download the setup and run it. You need Windows (x64); .NET is included. The setup is not signed, so Windows may show a warning. Compare the checksum on this page.
2. Choose a folder for the archive. It may be on a network drive.
3. Add an account with IMAP server, user name and password. Some providers require an app password, or IMAP has to be switched on there first.
4. Try it with a few mails first and without **Löschen auf Server**. The option is always on at the beginning.

HTML mails are shown with Microsoft Edge WebView2, which is part of Windows 11. Without it, mails appear as text. A newer version replaces the installed one and keeps settings, accounts, rules and the archive.

## Data and network

- The mails are in the archive folder that you choose. Settings, accounts, rules, search index and logs are in `%LOCALAPPDATA%\AnWa-IMAP-Archiver`. Both stay when you uninstall the program.
- Passwords are stored only in the Windows Credential Manager.
- The program connects to the mail servers of your accounts, also at start to read the size of the mailboxes. TLS and the check of the certificate are on by default; switching them off shows a warning.
- Pictures from the internet are loaded only on request. Links open in your browser.

## Limits

- The user interface is only available in German. The manual is also available in English and explains the German labels.
- Accounts that only allow sign-in with OAuth2 cannot be used.
- The program was not tested with Gmail. Read the chapter about it in the manual first.
- It can delete on the server only when the server supports the IMAP extension UIDPLUS.
- Nothing runs on a schedule. You start archiving, rules and clean-ups yourself.
- It makes no second copy of the archive. The backup is up to you.
- Only one PC should archive into the same archive folder.
