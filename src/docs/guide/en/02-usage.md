# Usage

Open the interface from **Start Menu > Nisaba**. It only works while the agent is running. Choose the
language at the bottom of the left menu (English or French).

## Accessing the interface

The Start Menu shortcut opens a session without a password to type: it passes a one-time code to the browser,
valid for two minutes. The session ends after 8 hours without activity, after 24 hours in any case, when you click
*Sign out*, or when the agent restarts. Just open the shortcut again.

Do not bookmark `http://127.0.0.1:47820`: if that port is taken by another program, the agent picks another one,
and only the shortcut knows the right address.

To choose the browser: `Nisaba.exe --open --browser chrome` (or `edge`, `firefox`), or the
`uiBrowser` configuration key.

## Dashboard

The last 24 hours on this computer: the agent's status (active, late, failing), attention points, open alerts, the
activity of each repository and the latest events. This is the screen to look at first.

## Repositories

The list of known repositories, with their branch, latest commit, number of files being changed and recent
activity. A repository marked "not found at the last discovery" was moved or deleted: its history can still be
viewed.

Click a repository to see its status file by file, its risk analysis and its latest events. The **Include in a
report** button prepares an activity report limited to that repository.

## Events

The full timeline of what was detected, newest first:

| Event | Meaning |
| --- | --- |
| First observed | The repository was just discovered: starting point |
| New commit | One or more commits arrived; their messages, authors and dates are shown |
| Branch changed | The current branch changed |
| Added, Modified, Deleted, Renamed | A file tracked by Git changed |
| Untracked | A new file is not tracked by Git yet |
| Conflict | A file has a merge conflict |
| Change reverted | A file went back to its state in the last commit |
| Clean tree | No more pending changes |
| Collection failed | The repository could not be read (see [Troubleshooting](06-troubleshooting.md)) |

Filters let you choose a repository, event types and a period, and search for text, including in commit messages
and authors.

## Alerts

Rules point out what deserves your attention:

| Rule | Severity | Triggered when |
| --- | --- | --- |
| Commit on a protected branch | Warning | A commit lands directly on `main` or `master` |
| Sensitive file touched | Critical | A file such as `.env`, `*.pem`, `id_rsa` is added or modified |
| Merge conflict | Warning | A file has a conflict |
| Collection failing | Warning | A repository stays unreadable for more than 30 minutes |
| High-risk change | Warning | A commit or pending changes reach the high risk threshold |

An alert stays **open** until you acknowledge it. While it is open, the same situation does not create a new alert.
**Acknowledge** means "seen": the alert stays in the history. *Acknowledge all* handles every displayed alert at
once. Rules are set in the configuration (`rules` section).

## Risk analysis

Every new commit, and the pending changes, get a score from 0 to 100, computed without AI from the number of lines
and files changed, file categories (continuous integration, database, infrastructure, security, dependencies,
configuration), binary files, large deletions, missing tests and protected branches. Every point is explained:
nothing is hidden.

Default levels: low below 30, medium from 30 to 59, high from 60. Only file names and line counts are used, never
their content.

## Health

How regularly the agent works: number and duration of scan cycles, interruptions (computer asleep, session closed),
collection failures, files modified in bursts (often an automatic backup or a build tool).

The **Reliability** section follows the agent over time, over 7, 30 or 90 days: starts, unclean shutdowns (crash,
forced stop or computer turned off without signing out), health of each repository, history size and installed
versions. The **Retention** section shows how long each kind of data is kept and when the last purge took place
(see [Privacy](07-privacy.md)).

## Command line

Every command is used with `& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe"`, followed
by:

| Option | Effect |
| --- | --- |
| `--open [--browser chrome]` | Opens the interface of the running agent |
| `--diagnostics` | Checks the configuration, Git, folders, database and AI (also written to `diagnostics.txt`) |
| `--report [--hours N]` | Summary of the last 24 hours, or N hours (also written to `report.txt`) |
| `--version` | Program version and database schema |
| `--list-backups` | Database backups |
| `--backup <file>` | Consistent copy of the database to a file (works while the agent runs) |
| `--restore-backup <file\|latest>` | Restores a backup (agent stopped) |

Add `| Out-Host` so that PowerShell waits for the command to finish and shows its output.

## On a Mac

Open the interface from *Applications* > **Nisaba**, or type "Nisaba" in Spotlight (⌘ Space). Use the commands above
in Terminal with the installed program, without `| Out-Host`:

```sh
"$HOME/Library/Application Support/Nisaba/bin/Nisaba" --diagnostics
"$HOME/Library/Application Support/Nisaba/bin/Nisaba" --open --browser firefox
```
