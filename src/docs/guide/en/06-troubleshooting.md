# Troubleshooting

## First step: the diagnostics

```powershell
& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe" --diagnostics | Out-Host
```

They check the configuration, Git, the watched folders (with a trial check of each repository), the database, the
agent's last session, the backups and the local AI. The output is also written to
`%LOCALAPPDATA%\Nisaba\diagnostics.txt`. The agent's messages are in French.

## Stopping and restarting the agent

- **Stop**: Task Manager > Details > `Nisaba.exe` > End task, or in PowerShell:

  ```powershell
  Get-Process Nisaba | Stop-Process
  ```

- **Start**: double-click the *Nisaba* shortcut in the Startup folder (`shell:startup` in File
  Explorer), or sign out of Windows and back in.

A forced stop is harmless for the history; it only shows up as an "unclean shutdown" in Health > Reliability.

## The interface does not open

| Message | Cause and solution |
| --- | --- |
| "L'agent n'est pas lancé" (the agent is not running) | Start the agent (see above), then open the shortcut again |
| "Agent unreachable" in the browser | The agent stopped or is restarting: wait a few seconds and open the shortcut again |
| "Protected access" / session expired | Open the Start Menu shortcut again: it creates a new session |
| Nothing happens | `uiEnabled` may be false, or the configuration is invalid: run the diagnostics |

## The agent does not start

The exit code and the logs (`logs\agent-YYYYMMDD.log`) give the reason:

| Code | Meaning | What to do |
| --- | --- | --- |
| 2 | Invalid configuration | Read the diagnostics message, fix `config.json` |
| 3 | Unreadable database | See "Unreadable database" below |
| 4 | An agent is already running | Normal: one instance per user |
| 5 | Interface unavailable (`--open`) | The agent is stopped or starting |
| 6 | Backup or restore impossible (`--backup`, `--restore-backup`) | No database, file already exists, backup damaged or too recent |

**Unreadable database.** If the message mentions a database "plus récente que cet agent" (newer than this agent),
it was upgraded by a newer version: reinstall that version, or restore a backup (see [Updating](05-updating.md)).
If the backup before the upgrade failed, free some disk space.

## A repository is missing or failing

- **Missing**: its folder is not under one of the `roots`, is too deep (`maxDepth`) or in an excluded folder. New
  repositories are searched for every 10 minutes.
- **"Collection failed"**: the error detail is shown in the event. Common causes:
  - "dépôt refusé" (repository refused): the repository declares its own Git filter; if it is yours, add it to
    `trustedRepositories`;
  - "délai dépassé" (time limit exceeded): slow disk, antivirus or very large repository; increase
    `commandTimeoutSeconds`;
  - "dossier introuvable" (folder not found): the repository was moved or deleted.
- **Files modified in bursts** (Health): a tool keeps rewriting a file. Add its folder to `excludedPaths`, or ignore
  it in the repository's `.gitignore`.

## Activity reports

| Message | What to do |
| --- | --- |
| "Local AI disabled" | Turn the `ai` section on (see [Reports](03-reports.md)) and restart the agent |
| "Ollama server unreachable" | Start Ollama (icon in the notification area), then reload the page |
| "Model not installed" | `ollama pull <model>`, and check that `ai.model` matches `ollama list` exactly |
| Time limit exceeded | Model too slow for this computer: choose a smaller model, or increase `ai.stepTimeoutSeconds` |
| Summary in the wrong language or incomplete | Try a larger model; check the chosen language; correct it during review |
| No mail client opens | Download the `.eml` draft and open it; check the default app for `.eml` files |

## What to send to support

- the `diagnostics.txt` file;
- the log of the day concerned (`logs\agent-YYYYMMDD.log`);
- the `report.txt` summary (produced by `--report`), if the problem is about detection.

Read them before sending them: they contain the paths and names of your repositories, but never the content of your
files. **Never** send the `ui-token` file: it is the key to your history.

## On a Mac

The agent is started by launchd. To stop it, start it again or see its status, in Terminal:

```sh
launchctl bootout gui/$(id -u)/io.github.sa-bo27.nisaba
launchctl bootstrap gui/$(id -u) ~/Library/LaunchAgents/io.github.sa-bo27.nisaba.plist
launchctl print gui/$(id -u)/io.github.sa-bo27.nisaba | head -20
```

- **"Nisaba can't be opened"**: the program is quarantined. Run `install.sh` again from a checked archive; it offers
  to remove the quarantine.
- **The agent no longer starts when you log in**: in *System Settings > General > Login Items*, check that Nisaba is
  allowed to run in the background. The diagnostics show whether the launchd agent is present (*Démarrage* line).
- **A repository is missing**: it may be outside the folders watched by default (see [Installation](01-installation.md)).
