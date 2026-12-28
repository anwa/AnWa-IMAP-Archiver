# Rules

Design of the rules of milestone M10. The user confirmed the draft on 2026-12-28; rules are started by hand only.

## Model

A rule set is an ordered list. A rule has a stable ID, a name, a switch, a scope and a list of steps.

- **Scope:** mailboxes (`MailAccount.Identity`) and folders, or folders of the archive.
- **Step:** an action, or a branch with a condition, "then" steps and "else" steps. Branches can be nested.
- **Condition:** a group (all, any, none) of conditions and groups, or one test on a property.

| Property | Tests |
|---|---|
| Sender, recipient, subject, text | contains one of, is exactly, begins with |
| Any header | present, missing, contains |
| Attachment, unread, flagged, archived, sender is a contact | yes, no |
| Size, age | greater, less, between |
| Date of arrival | period with a first day, a last day or both |

"Contact" means an address that the user has written to, taken from the sent folders. The list stays on the computer.

Ranges and periods include both ends; days are those of the time zone of the computer. "Archived" follows from the index of the archive. It is unknown without an open archive, and it is no proof for a deletion.

A property that is unknown, for example text that is not loaded, is neither true nor false. A mail whose result depends on it is reported and not touched. "None" must not turn an unknown value into a match.

## Order

- The first rule that gives a mail a place wins: move, archive, trash, or keep in the folder.
- Flag, mark as read and copy do not end the evaluation by themselves.
- A rule that would also have matched is shown as an overlap in the dry run.
- A mail without a matching rule stays where it is.

## Actions and safety

| Action | Code that does the work |
|---|---|
| Move, copy on the server | `ServerMove`; a copy leaves out mails that the target already has |
| Archive | the archive run, with its complete check before an original is deleted |
| Trash | `ServerMove` into the trash folder; permanent deletion is not an action of a rule |
| Move in the archive | `ArchiveMove` |
| Flag, mark as read | `ServerFlags`, which only adds flags |

- `RuleEvaluator` is a pure function: rules and mail data in, decision out. It has no access to a server or to files.
- `RulePlanner` reads what the rules need, and the text of a mail only when it decides. `RuleRunner` carries out mails of the plan through the classes above.
- An enabled rule with a problem (`RuleValidation`) stops the dry run, because it would change what the later rules get.
- Every run starts with the dry run. Only the plan that the user has seen is carried out, with the exact UIDs; UIDVALIDITY, Message-ID, size and flags are checked again, and a mail that has changed stays.
- A mail whose target folder is missing stays, and no later rule takes it. Folders are created in the structure window only.
- Flags and copies come before the mail is moved. A mail whose copy is not certain stays.
- In the archive only "move" and "keep" exist; unread and flagged are not known there.
- One failing account does not stop the others.

## Views

- The form and the graphical editor edit the same steps. A rule that one view can build is complete in the other.
- Conditions and groups are blocks of their own (user decision, 2026-12-28); there is no list in the "Wenn" block. The result of a condition can go to several blocks, but never in a circle. In the file these are copies with the same ID; copies that differ are separate conditions.
- `RuleGraph.Normalize` brings conditions into the form of the graph without a change of their meaning: "Wenn" and "NICHT" have one input, and "none of these" becomes "NICHT" with an "ODER" before it. The form shows both as one group.
- A condition whose result goes nowhere is a loose block and counts as a problem of the rule.
- The steps are a tree: every step has one input. Positions and sizes of blocks are stored, but have no meaning for the evaluation.
- The graph shows the way of a chosen mail through the rule and the result of every condition. Without a mail it shows made-up results that the user switches (`RuleEvaluator.Try`); they are never saved.
- `RuleGraph.PlanInsertion` decides where a new block goes: into the selected connection, or to the selected port or block. A block that does not fit there without cutting off others stays loose.
- The code view (`RuleCode`, `RuleCodeReader`) edits the same steps as text. Code with a mistake never changes the rule; the text stays in the window until it is corrected or discarded.
- The folder structure shows the number of rules per folder, lists them and jumps to a rule.

## Code

The notation is a small part of Python with German names. `RuleCodeReader` is a parser for exactly these names; nothing is executed. Writing and reading a rule gives the same rule, apart from places and sizes of blocks, the numbers of blocks, and comments.

```python
@regel("Rechnungen", aktiv=True, ort="Server", ordner=["INBOX", "Shop"], unterordner=True, konten=["user@server"])
def rechnungen(mail):
    bedingung1 = mail.kontakt
    if mail.betreff.enthält("Rechnung", "Invoice") and not bedingung1:
        markieren()
        verschieben("Rechnungen")
    elif mail.alter_tage > 30 or bedingung1:
        archivieren()
    else:
        behalten()
```

- `ort` is "Server" or "Archiv"; `ordner` is "Posteingang", "Alle" or a list; without `konten` the rule is for all accounts.
- Texts: `absender`, `empfänger`, `betreff`, `text` with `.enthält(…)`, `.ist(…)`, `.beginnt_mit(…)`; `kopfzeile("Name")` with `.vorhanden`, `.fehlt`, `.enthält(…)`.
- States: `anhang`, `ohne_anhang`, `ungelesen`, `gelesen`, `markiert`, `nicht_markiert`, `kontakt`, `kein_kontakt`, `archiviert`, `nicht_archiviert`. Numbers: `größe_mb`, `alter_tage` with `>`, `<` or `.zwischen(1, 5)`.
- Dates: `datum` with `.zwischen("2026-01-01", "2026-03-31")`, `.ab(…)` or `.bis(…)`. "31.03.2026" is read, too. `None` stands for a value that is missing.
- Actions: `verschieben("Ordner", konto="…")`, `kopieren("Ordner")`, `archivieren()`, `papierkorb()`, `markieren()`, `als_gelesen_markieren()`, `behalten()`.
- A condition whose result goes to several blocks gets a name. A name that nothing uses is a loose condition; loose steps stand below `with nicht_verbunden():`.
- `alle(…)`, `eine(…)` and `nicht()` stand for groups with fewer than two conditions, and `if ...:` for a branch without a condition.
- What stands below an `if` at the same level follows on every way that is still open. The graph has no blocks with two inputs, so every way gets its own copy.
- Code that the store could not load again, because it is nested too deeply, is refused (`RuleStore.CanStore`).

## Filters of the mail list

A filter has the blocks of a rule with the place `RulePlace.View` and the only action "Anzeigen" (`RuleActionKind.Show`). It decides which mails of the list are shown.

- A filter has no mailboxes and folders of its own; it tests the mails of the chosen account and folder. In the archive these are the rows that the search has found.
- `MailFilter` only reads. It takes what the list knows, and loads headers and texts only of mails that are not decided without them. Every mail is tested once per filter.
- A switch shows either the simple filters or the advanced one, and only the one that is shown has an effect. The search applies to both.
- A mail without a clear answer is hidden and counted above the list. Until a mail is tested it is hidden, too, so that nobody selects a mail that does not match.
- A rule stands for a filter through `MailFilter.FromRule`: every first action on a way becomes "Anzeigen", and the scope is left out. The rule itself does not run and is not changed.
- `RulePlanner` never takes a filter, and the stores and the code refuse the other kind.
- Code starts with `@filter("Name")` instead of `@regel(…)`, without other settings, and has the action `anzeigen()`.

## Storage

- `filters.json` keeps the filters in the same way as `rules.json`, with a format name of its own (`FilterStore`).

- `rules.json` in the user data folder, written through `JsonFile.WriteAtomically`.
- Export and import use the same model with a format name and a version. An import shows its rules first, and imported rules are switched off.
- The file extension decides about the format: `*.py` is code, everything else the own format.
- Renaming a folder in the structure changes the rules that refer to it. Removing one is refused while rules refer to it, or the user chooses another folder.
