# Installation

Nisaba watches the Git repositories on your computer and keeps a history of what happens in them:
commits, branch changes, modified files. With an AI model installed on your computer, it can also draft a report
of your activity, which you review before sending it.

## What the tool does, and what it does not do

**It does:**

- find the Git repositories in your profile (the `source`, `repos`, `Projects` and `Documents\Git` folders by
  default);
- check them every 20 seconds and record what changes, in a local database;
- alert you when a rule is triggered: a commit on `main`, a sensitive file (`.env`, private key) modified, a merge
  conflict, a high-risk change;
- show all of this in a local web interface, in English or French;
- optionally, prepare a draft activity report, which you review and then send from Outlook.

**It does not:**

- **change your repositories**: it only reads them. It never runs `commit`, `checkout`, `reset`, `push` or `fetch`;
- **send anything off your computer**: no server, no telemetry, no online account. The interface can only be
  reached from your computer (address `127.0.0.1`). The AI, if you turn it on, also runs on your computer;
- **store the content of your files**: only names, sizes and dates. The only exceptions are the text of activity
  reports and, while one is being prepared, what you agreed to send to the local AI (see [Privacy](07-privacy.md));
- **need administrator rights**: everything is installed in your profile, with no Windows service.

## Requirements

- Windows 10 or 11, with a standard user account. On an Apple Silicon Mac, see the last section of this page.
- [Git for Windows](https://git-scm.com/download/win) installed (the `git` command must work).
- For activity reports only: [Ollama](https://ollama.com) (see [Reports](03-reports.md)).

The program contains everything it needs: there is no .NET or Node.js to install.

> If a company policy blocks PowerShell scripts or downloaded programs, ask your IT department for permission.
> Do not work around these controls.

## Check the archive before installing

Download the `Nisaba-<version>-win-x64.zip` archive **only** from the project's *Releases* page on
GitHub, never from a copy someone sent you. Before extracting it, check its fingerprint:

```powershell
Get-FileHash .\Nisaba-<version>-win-x64.zip -Algorithm SHA256
```

The result must match the corresponding line of `SHA256SUMS.txt`, published on the same page. With GitHub CLI, you
can also check that the archive was built by the project:

```powershell
gh attestation verify .\Nisaba-<version>-win-x64.zip -R Sa-Bo27/nisaba
```

If either check fails, **do not install**.

## Install

1. Extract the archive to any folder, for example *Downloads*.
2. Open PowerShell in that folder (right-click in the folder, *Open in Terminal*), then run:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\install-user-startup.ps1
   ```

The script:

- checks the signature of the files and stops if any of them was modified;
- copies the program to `%LOCALAPPDATA%\Nisaba\bin`;
- creates a shortcut in the *Startup* folder, so the agent starts every time you sign in;
- creates two Start Menu shortcuts: **Nisaba** (the interface) and **Guide Nisaba**
  (this guide);
- shows a diagnostic, then starts the agent. No window stays open: the agent runs in the background.

Option: `-NoStart` installs without starting the agent (it will start the next time you sign in).

## First start

Open **Start Menu > Nisaba**. Your browser shows the dashboard. On the first pass, every repository
found appears with a "First observed" event: this is the starting point, later changes are compared to it. In the following minutes, the agent also
imports the last 90 days of commits of each repository (one repository every 20 seconds): you can prepare a report on
past weeks right after installation.

If a repository is missing, it is probably outside the watched folders: add its parent folder to `roots` in the
configuration (see [Configuration](04-configuration.md)), then restart the agent.

To check the agent's status at any time:

```powershell
& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe" --diagnostics | Out-Host
```

## Where the files are

Everything is in `%LOCALAPPDATA%\Nisaba`:

| Item | Location |
| --- | --- |
| Program | `bin\` (previous version: `bin.previous\`) |
| Configuration | `config.json` |
| History | `data\changes.db`, backups in `data\backups\` |
| Logs | `logs\agent-YYYYMMDD.log` |
| Latest diagnostics and report | `diagnostics.txt`, `report.txt` |
| Email drafts | `outbox\` (deleted after one day) |

## Uninstall

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Nisaba\uninstall-user-startup.ps1"
```

The program and the shortcuts are removed. The history, configuration and logs are **kept**, unless you type `OUI`
(French for "yes") at the prompt. Options: `-KeepData` (keep without asking), `-RemoveData` (delete, with
confirmation; add `-Force` to skip it).

## Installing on a Mac

Nisaba also runs on Apple Silicon Macs (M1 and later), without administrator rights. You need Git: the
`xcode-select --install` command installs it, or Homebrew. The folders watched by default are `~/Developer`,
`~/Projects`, `~/code`, `~/dev`, `~/src`, `~/repos` and `~/Documents/GitHub`.

Download and check the archive in Terminal: a file downloaded this way is not quarantined by macOS. Replace
`<version>` with the version number, for example `1.2.0`.

```sh
cd ~/Downloads
curl -LO https://github.com/Sa-Bo27/nisaba/releases/download/v<version>/Nisaba-<version>-osx-arm64.tar.gz
curl -LO https://github.com/Sa-Bo27/nisaba/releases/download/v<version>/SHA256SUMS.txt
shasum -a 256 -c SHA256SUMS.txt --ignore-missing
gh attestation verify Nisaba-<version>-osx-arm64.tar.gz -R Sa-Bo27/nisaba
tar -xzf Nisaba-<version>-osx-arm64.tar.gz
cd Nisaba-<version>-osx-arm64
bash install.sh
```

The archive's line must end with `OK`, and the attestation must be verified; otherwise, **do not install**. The script:

- checks the files' signatures and stops if one of them was modified;
- copies the program to `~/Library/Application Support/Nisaba/bin`;
- creates a launchd agent in `~/Library/LaunchAgents`, so the agent starts every time you log in.
  macOS then shows the "Background Items Added" notification;
- creates **Nisaba** (the interface) and **Guide Nisaba** in the *Applications* folder of your home folder:
  Spotlight and Launchpad find them;
- shows a diagnostic, then starts the agent.

If you downloaded the archive with a browser, macOS quarantined it: since Nisaba is not signed by an Apple developer
yet, macOS would refuse to run it. The script detects this and asks you to type `OUI` (French for "yes") before
removing the quarantine from this package only. Only do so after checking the archive.

The rest of this guide applies as is, with these equivalents:

| On Windows | On a Mac |
| --- | --- |
| `%LOCALAPPDATA%\Nisaba` | `~/Library/Application Support/Nisaba` |
| `Nisaba.exe` | `Nisaba`, in `bin/` |
| Start Menu > Nisaba | *Applications* > Nisaba, or Spotlight |
| Startup folder shortcut | `~/Library/LaunchAgents/io.github.sa-bo27.nisaba.plist` |
| `install-user-startup.ps1` | `install.sh` |
| `uninstall-user-startup.ps1` | `uninstall.sh` (options `--keep-data`, `--remove-data`, `--force`) |
| `rollback-user-startup.ps1` | `rollback.sh` |

To uninstall:

```sh
bash ~/Library/Application\ Support/Nisaba/uninstall.sh
```
