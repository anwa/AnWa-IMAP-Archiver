# Implementation Plan

Each milestone is implemented on its own branch and merged into `main` when the user confirms it is complete (see `AGENTS.md`).

## M1 – Archive, search and clean-up (`feature/archiver`, v0.1.0)

- [x] Solution, design library, settings, logs and installer recipe as in AnWa-E-Planer
- [x] Any number of accounts, passwords in the Windows Credential Manager
- [x] Incremental archiving into `.eml` files, index rebuild, archive check
- [x] Full-text search and mail view
- [x] Server clean-up with preview and confirmation
- [ ] Tested by the user with real accounts

## Ideas, not planned

- Archiving on a schedule without an open window
- OAuth2 sign-in for Microsoft and Google accounts
