# Rules: Draft

Status: draft for milestone M10, not implemented and not yet confirmed by the user. The clickable mock-up with invented mails is `dist/Entwurf-Regeln.html` (git-ignored).

## Model

A rule set is an ordered list. A rule has a stable ID, a name, a switch, a scope and a list of steps.

- **Scope:** mailboxes (`MailAccount.Identity`) and folders, or folders of the archive.
- **Step:** an action, or a branch with a condition, "then" steps and "else" steps. Branches can be nested.
- **Condition:** a group (all, any, none) of conditions and groups, or one test on a property.

| Property | Tests |
|---|---|
| Sender, recipient, subject, text | contains one of, is exactly, begins with |
| Any header | present, missing, contains |
| Attachment, unread, flagged, sender is a contact | yes, no |
| Size, age | greater, less |

"Contact" means an address that the user has written to, taken from the sent folders. The list stays on the computer.

A property that is unknown, for example text that is not loaded, is neither true nor false. A mail whose result depends on it is reported and not touched. "None" must not turn an unknown value into a match.

## Order

- The first rule that gives a mail a place wins: move, archive, trash, or keep in the folder.
- Flag, mark as read and copy do not end the evaluation by themselves.
- A rule that would also have matched is shown as an overlap in the dry run.
- A mail without a matching rule stays where it is.

## Actions and safety

| Action | Code that does the work |
|---|---|
| Move, copy on the server | `ServerMove` |
| Archive | the archive run, with its complete check before an original is deleted |
| Trash | `ServerMove` into the trash folder; permanent deletion is not an action of a rule |
| Move in the archive | `ArchiveMove` |
| Flag, mark as read | new, changes flags only |

- Evaluation is a pure function in Core: rules and mail data in, plan out. It has no access to a server or to files.
- Every run starts with the dry run. Only the plan that the user has seen is carried out, with the exact UIDs; UIDVALIDITY is checked again.
- A missing target folder stops the rule before the run. Folders are created in the structure window only.
- One failing account does not stop the others.

## Views

- The form and the graphical editor edit the same steps. A rule that one view can build is complete in the other.
- The graph is a tree: every block has one input. Positions of blocks are stored, but have no meaning for the evaluation.
- The graph shows the way of a chosen mail through the rule.
- The folder structure shows the number of rules per folder, lists them and jumps to a rule.

## Storage

- `rules.json` in the user data folder, written through `JsonFile.WriteAtomically`.
- Export and import use the same model with a format name and a version. An import shows its rules first, and imported rules are switched off.
- Renaming a folder in the structure changes the rules that refer to it. Removing one is refused while rules refer to it, or the user chooses another folder.

## Order of work

1. Model, evaluation and storage, with tests
2. Form and dry run
3. Actions on server and archive
4. Graphical editor
5. Links to the folder structure, export and import

## Open decision

Whether rules later also run by themselves, for example when the program is open. The draft starts them by hand only.
