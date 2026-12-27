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
