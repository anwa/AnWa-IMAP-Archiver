# Deployment

## Build Recipe

Release artifacts are built from the tagged commit in a clean, detached worktree outside the repository. The restore needs the package `AnWaSoft.Design.Wpf` in the local feed `D:\Workspace\Claude\Design\packages` in the version named in `Directory.Packages.props`:

```powershell
git worktree add --detach <scratch>\release-vX.Y.Z vX.Y.Z
cd <scratch>\release-vX.Y.Z
dotnet build -warnaserror
dotnet test
pwsh tools/Build-Installer.ps1
```

`tools/Build-Installer.ps1` publishes the application self-contained for win-x64 into `dist\publish`, builds the WiX 5 MSI (German setup) and writes `dist\installer\AnWaImapArchiver-Setup-X.Y.Z.msi` and its `.sha256` file. It refuses to overwrite an existing MSI of the same version without `-Force`.

Smoke test: start `dist\publish\AnWa-IMAP-Archiver.exe` with `ANWA_IMAP_ARCHIVER_DATA` set to a test folder and check that the main window opens and the log shows the expected version. Then copy the MSI and its `.sha256` file into the repository's git-ignored `dist\installer\`, compare the SHA-256 and remove the worktree.

The MSI installs per machine into `C:\Program Files\AnWa-IMAP-Archiver` with a Start menu shortcut. Settings, accounts, index, logs, saved passwords and the archive are not part of the installation and stay on uninstall. Installing and uninstalling change the machine; the user does it.

## Build Records

| Version | Commit | Date | SDK | MSI SHA-256 | Result |
|---|---|---|---|---|---|
| 0.3.0 | `0a11e40` | 2026-12-27 | 11.0.101 | `E9E9D6EE0B1BD0D900C650599C6334BE562EE907D97EF6D75E7D42004E37B980` | Built from the tag in a clean worktree. Build without warnings, 69 tests passed, format check clean. The published exe, started in a test data folder, logged version 0.3.0 and opened the main window and the guide (UI automation). The Thunderbird clean-up was tested in the GUI before the merge with a made-up profile and a local test server, closing and starting Thunderbird with a stand-in program; not with a real Thunderbird profile. MSI properties checked read-only (name, version 0.3.0, unchanged UpgradeCode, per-machine, language 1031, 450 files, no .pdb, Start menu shortcut); not installed by the agent. |
| 0.4.0 | `15b5ffb` | 2026-12-27 | 11.0.101 | `3F5BA118EF446DC63DEBB5FD44C793BFBE4DDDBA8D96B898D074CD03915724AA` | Built from the tag in a clean worktree. Build without warnings, 70 tests passed, format check clean. The published exe, started in a test data folder, logged version 0.4.0 and showed the account overview with saved values and an account that cannot be read (screenshot). Reading the mailboxes, also after archiving and after a restart, was tested in the GUI before the merge with a local test server, not with a real provider. MSI properties checked read-only (name, version 0.4.0, unchanged UpgradeCode, per-machine, language 1031, 450 files, no .pdb, Start menu shortcut); not installed by the agent. |
| 0.5.0 | `a506471` | 2026-12-27 | 11.0.101 | `1342D307744DCE179E6CCD84BED452F9972E58FE15828F1564FD693808FFD820` | Built from the tag in a clean worktree. Build without warnings, 70 tests passed, format check clean. The published exe, started in a test data folder, logged version 0.5.0 and showed the saved space below the account (screenshot). Selection, archiving and permanent deletion were tested in the GUI before the merge with a local test server, not with a real provider; the new texts of the server clean-up were not checked in the GUI. MSI properties checked read-only (name, version 0.5.0, unchanged UpgradeCode, per-machine, language 1031, 450 files, no .pdb, Start menu shortcut); not installed by the agent. |
| 0.6.0 | `eaf9f6d` | 2026-12-27 | 11.0.101 | `34F5CCCAE066EB7EE9B5760D56CE488B75F5B0308BEC67AC225BF553C6A9A682` | Built from the tag in a clean worktree. Build without warnings, 84 tests passed, format check clean. The published exe, started in a test data folder without a server, logged version 0.6.0 and showed the main window (screenshot). Moving folders to another account and mails into a new folder was tested in the GUI before the merge with two local test accounts, not with a real provider; the context menu was opened with the keyboard, not with the mouse. The corrected folder order was checked by a unit test only. MSI properties checked read-only (name, version 0.6.0, unchanged UpgradeCode, per-machine, language 1031, 450 files, no .pdb, Start menu shortcut); not installed by the agent. |
| 0.7.0 | `4bb1427` | 2026-12-27 | 11.0.101 | `B65DADDA32144AEE176479B77CCE5125534E41B50EDD31BF1BB16F982241F1B7` | Built from the tag in a clean worktree. Build without warnings, 92 tests passed, format check clean. The published exe, started in a test data folder without a server and without an index, logged version 0.7.0, rebuilt the index of a test archive with moved mails and showed them at their new place (screenshot). Moving archived folders to another account and the remembered targets were tested in the GUI before the merge with local test accounts, not with a real archive or provider; the context menu was opened with the keyboard, not with the mouse. MSI properties checked read-only (name, version 0.7.0, unchanged UpgradeCode, per-machine, language 1031, 450 files, no .pdb, Start menu shortcut); not installed by the agent. |
