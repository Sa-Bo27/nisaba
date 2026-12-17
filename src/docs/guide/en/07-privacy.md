# Privacy and data

## What never leaves your computer

- **The history** stays in `%LOCALAPPDATA%\Nisaba\data\changes.db` (on a Mac: `~/Library/Application Support/Nisaba/data/changes.db`). No server, no online account, no
  telemetry: even the reliability measurements stay local.
- **The interface** only listens on the local address `127.0.0.1`: it cannot be reached from the network. Other
  accounts on the computer cannot read your access token, so they cannot read your history.
- **The AI** runs on your computer (Ollama). The configured address must be local: a network address is refused at
  startup. The model only reads what you saw in the preview.
- **Emails** are sent by you, from your mail client. The agent knows no mail server and no password.
- **Your repositories** are read, never changed, and the agent never contacts Git servers (no `fetch`).

## What is recorded

| Data | Content | Default duration |
| --- | --- | --- |
| Repositories | Path and name | As long as they exist |
| Repository states | Branch, latest commit, list of pending files with date and size | 30 days (the latest is always kept) |
| Events | Type, file concerned; for commits: message, author (name), date | 365 days |
| Risk analysis | Score, reasons, file names and line counts | With the event |
| Alerts | Rule, file or commit concerned, acknowledgement date | Open: always; acknowledged: 180 days |
| Scan cycles | Time, duration, number of failures | 30 days |
| Reliability measurements | Agent sessions, repository health per hour, database size | 90 days |
| Activity reports | Report text (draft and corrected version), fingerprint of what was sent to the model | 90 days |
| Email addresses | Addresses used, per repository (if `digest.rememberRecipients`) | Until you remove them |
| Logs | Agent activity, errors | 14 days |

**Never recorded:** the content of your files, diffs, secrets, the text sent to the model (only its fingerprint is
kept). Only exception: while a report is being generated, the text to send to the model is kept so the job can
resume after a restart, then erased as soon as it ends.

## Retention periods

Once a day, the agent deletes what exceeds the durations of the `retention` section (see
[Configuration](04-configuration.md)), then gives the freed space back to the disk. What remains useful is never
deleted: the latest state of each repository, unacknowledged alerts and the events they concern.

The **Health > Retention** screen shows the effective durations, the number of rows per table and the date of the
last purge.

## Deleting your data

- **A remembered email address**: the cross next to the suggestion, in a report's review screen.
- **A report**: the *Delete* button of the review screen.
- **The whole history**: uninstall with `-RemoveData` and confirm (see [Installation](01-installation.md)), or stop
  the agent and delete the `%LOCALAPPDATA%\Nisaba\data` folder. Backups (`data\backups`) and databases
  set aside (`data\changes-replaced-*.db`) are in that same folder.

## Good to know

- Reports contain the names of commit authors and a summary of their work. In some organizations, such monitoring
  must be presented to employee representatives or to the data protection officer: check before sharing reports
  that concern people other than yourself.
- The `diagnostics.txt` and `report.txt` files and the logs contain the paths and names of your repositories.
- The `ui-token` file gives access to your history: do not share it.
