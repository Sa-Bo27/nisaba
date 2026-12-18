# Nisaba

[![CI](https://github.com/Sa-Bo27/nisaba/actions/workflows/ci.yml/badge.svg)](https://github.com/Sa-Bo27/nisaba/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

**Your Git activity, turned into a report you can send, by an AI that runs on your own machine.**

Nisaba watches the Git repositories on your Windows PC or Mac and keeps the history of what you
did: commits, branch switches, files changed. When it's time for your timesheet, sprint review or
client report, a local AI model (via [Ollama](https://ollama.com)) drafts a summary of a period
across all your repositories. You review it, then send it from your own mail client.

<!-- Demo GIF goes here: a month of commits → reviewed report → email draft. -->

## Why Nisaba

- **Nothing leaves your machine.** No server, no account, no telemetry. The AI model runs locally,
  and its address is forced to `127.0.0.1`. Built for workplaces where code must not go to a cloud
  service.
- **Read-only.** It runs `git status` and `git log`, never `commit`, `checkout`, `reset` or `push`.
- **No administrator rights.** No Windows service or UAC prompt, no `sudo` on a Mac. It installs in
  your user profile and starts at login.
- **You stay in control.** Before anything goes to the model, you see the exact text it will read.
  The figures (commits, files, lines, risk) are computed by code, not by the model. The report is
  only an email draft: you click Send yourself.
- **Useful without AI too.** Event history, alerts (commit on `main`, `.env` or key file touched,
  merge conflict), and a deterministic 0–100 risk score for every commit.
- **Light.** One Git command per repository every 20 s, under 1% of one CPU core, no window.

## Quick start (Windows 10/11)

You need [Git for Windows](https://git-scm.com/download/win). The .NET runtime is bundled.

1. Download `Nisaba-<version>-win-x64.zip` and `SHA256SUMS.txt` from
   [Releases](https://github.com/Sa-Bo27/nisaba/releases), and check the archive:

   ```powershell
   Get-FileHash .\Nisaba-<version>-win-x64.zip -Algorithm SHA256   # must match SHA256SUMS.txt
   gh attestation verify .\Nisaba-<version>-win-x64.zip -R Sa-Bo27/nisaba
   ```

2. Extract it, open a terminal in that folder, and run:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\install-user-startup.ps1
   ```

3. Open **Start Menu > Nisaba**.

For AI reports, install [Ollama](https://ollama.com/download), run `ollama pull qwen2.5` (or
`llama3.2:3b` without a GPU), and enable the `ai` section of the configuration: see
[Activity reports](src/docs/guide/en/03-reports.md).

The executable is not code-signed yet, so Windows SmartScreen may warn you: the two checks above are
the proof of origin. If a company policy blocks scripts or downloaded programs, ask your IT
department; do not work around it.

## Quick start (macOS, Apple Silicon)

You need Git (`xcode-select --install`, or Homebrew). Download and check the archive in Terminal, so
macOS does not quarantine it:

```sh
cd ~/Downloads
curl -LO https://github.com/Sa-Bo27/nisaba/releases/download/v<version>/Nisaba-<version>-osx-arm64.tar.gz
curl -LO https://github.com/Sa-Bo27/nisaba/releases/download/v<version>/SHA256SUMS.txt
shasum -a 256 -c SHA256SUMS.txt --ignore-missing            # the archive's line must say OK
gh attestation verify Nisaba-<version>-osx-arm64.tar.gz -R Sa-Bo27/nisaba
tar -xzf Nisaba-<version>-osx-arm64.tar.gz && cd Nisaba-<version>-osx-arm64
bash install.sh
```

Then open **Nisaba** from Spotlight or the *Applications* folder of your home folder. The agent
starts at login through a launchd agent (`~/Library/LaunchAgents`); its data is in
`~/Library/Application Support/Nisaba`. The executable is not signed by an Apple developer yet: if you
downloaded the archive with a browser, `install.sh` asks before removing the quarantine from that
package. See [Installing on a Mac](src/docs/guide/en/01-installation.md).

## Status

**v1.3.0.** Validated by a 4-day pilot (10 repositories, 3,796 scan cycles, no failures or
duplicates). On Windows and on macOS, install, update, rollback, single instance, web interface and
uninstall are tested in CI on every commit. Starting at login has not yet been checked on a real
Windows machine with a standard (non-admin) account. macOS: Apple Silicon only.

Feedback, bug reports and ideas are welcome in [Issues](https://github.com/Sa-Bo27/nisaba/issues).
To report a security problem, see [SECURITY.md](SECURITY.md).

---

## Contents

- [User guide](#user-guide)
- [What the agent detects](#what-the-agent-detects)
- [Installation (Windows)](#installation-windows)
- [Development (Windows / macOS)](#development-windows--macos)
- [Configuration](#configuration)
- [Activity reports (v0.5)](#activity-reports-v05)
- [Data, logs and diagnostics](#data-logs-and-diagnostics)
- [How it works](#how-it-works)
- [Repository layout](#repository-layout)
- [Roadmap](#roadmap)
- [Known limitations](#known-limitations)
- [License](#license)

---

## User guide

For people who install and use the tool (not developers), in English and French. It is shipped in
the Windows package as `GUIDE.en.html` / `GUIDE.fr.html` (Start Menu > Guide Nisaba,
in the Windows display language).

| | English | Français |
| --- | --- | --- |
| Installation | [01-installation](src/docs/guide/en/01-installation.md) | [01-installation](src/docs/guide/fr/01-installation.md) |
| Usage | [02-usage](src/docs/guide/en/02-usage.md) | [02-utilisation](src/docs/guide/fr/02-utilisation.md) |
| Activity reports | [03-reports](src/docs/guide/en/03-reports.md) | [03-rapports](src/docs/guide/fr/03-rapports.md) |
| Configuration reference | [04-configuration](src/docs/guide/en/04-configuration.md) | [04-configuration](src/docs/guide/fr/04-configuration.md) |
| Updating and rollback | [05-updating](src/docs/guide/en/05-updating.md) | [05-mise-a-jour](src/docs/guide/fr/05-mise-a-jour.md) |
| Troubleshooting | [06-troubleshooting](src/docs/guide/en/06-troubleshooting.md) | [06-depannage](src/docs/guide/fr/06-depannage.md) |
| Privacy and data | [07-privacy](src/docs/guide/en/07-privacy.md) | [07-confidentialite](src/docs/guide/fr/07-confidentialite.md) |

A test keeps it in sync with the code: every `config.json` key must be documented in both
languages, and both versions must have the same pages and sections.

---

## What the agent detects

On every cycle (every 20 s by default), the agent compares each repository with its previous state
and records one event per difference:

| Event | Example |
| --- | --- |
| `FirstObserved` | First scan of a repository: a baseline, so you don't get a flood of alerts |
| `NewCommit` | HEAD moves on the same branch; the commits that arrived (up to 20) are stored with author name, date and full message |
| `BranchChanged` | `main → feature/login`, or switching to a *detached HEAD* |
| `FileAdded` / `FileModified` / `FileDeleted` / `FileRenamed` | Changes in the working tree or the index |
| `FileModified` ("modified again") | An already modified file is saved again (detected from its date and size) |
| `FileUntracked` / `FileConflicted` | New untracked file, merge conflict |
| `FileReverted` / `BecameClean` | A change was undone, the working tree is clean again |
| `ProbeFailed` | Repository unreachable, Git missing or too slow: reported once per incident |

Two identical scans produce no events, and restarting the agent does not create duplicates.

## Installation (Windows)

Requirements: Windows 10/11 with Git installed. The .NET runtime is bundled in the executable.

1. **Get the package** from the project's **Releases** page, and only from there: never from an
   Actions run (a pull request, even from a fork, can produce a build there) or from a copy someone
   sent you. Before extracting it, check that it is genuine:

   ```powershell
   Get-FileHash .\Nisaba-<version>-win-x64.zip -Algorithm SHA256   # must match SHA256SUMS.txt
   gh attestation verify .\Nisaba-<version>-win-x64.zip -R Sa-Bo27/nisaba
   ```

   The attestation (for a public repository) proves that the archive was built by this project's CI
   from the tagged code. If either check fails, do not install. The binaries are not signed yet, so
   these checks are the only proof of origin.

   Or **build the package** yourself, on a machine with the .NET 10 SDK and Node.js 24:

   ```powershell
   cd src\scripts
   .\publish-windows.ps1 -Version 1.1.0
   ```

   This produces `artifacts\Nisaba-1.1.0-win-x64\` and a matching `.zip`.

2. **Install** with a standard user account, from the extracted folder:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\install-user-startup.ps1
   ```

   The agent is copied to `%LOCALAPPDATA%\Nisaba\bin`, a shortcut is created in the
   Startup folder, and the agent is started. A **Start Menu > Nisaba** shortcut opens
   the web interface.

   > If a company policy blocks scripts or the executable, ask your IT department for permission.
   > Do not work around these controls.

3. **Update**: check and extract the new version as in step 1, then run its
   `install-user-startup.ps1`. Your history and configuration are kept, and the installed version is
   kept in `bin.previous`. Before upgrading the database schema, the agent copies the database to
   `data\backups` (the 3 latest copies are kept); if that copy fails, the database is left untouched
   and the agent does not start. The script refuses a version older than the installed one (unless
   `-AllowDowngrade`), reinstalling the same version repairs the installation, and
   `-RollbackOnFailure` goes back automatically if the new version fails its diagnostics. No update
   check is made over the network: you choose when to update.

   To **go back** to the previous version:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Nisaba\rollback-user-startup.ps1"
   ```

   If the update changed the database schema, the database is restored to its state just before the
   update. Changes detected since then are lost, but the replaced database is kept in
   `data\changes-replaced-*.db`. Only one level of rollback is available. The commands behind it can
   also be used by hand: `--version`, `--list-backups`, `--backup <file>` (a consistent copy, even
   while the agent runs) and `--restore-backup <file|latest>`, which needs the agent to be stopped.

4. **Uninstall**:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Nisaba\uninstall-user-startup.ps1"
   ```

   Your history is **kept** unless you type `OUI` (French for "yes") at the confirmation prompt.
   Options: `-KeepData`, `-RemoveData` (add `-Force` for scripted use).

## Development (Windows / macOS)

Requirements: the [.NET 10 SDK](https://dotnet.microsoft.com/download) in the exact version set by
`global.json`, Git, and [Node.js](https://nodejs.org) 24 for the web interface. The SDK is pinned because the
NuGet lock files depend on it, and because the Windows package embeds the runtime that ships with it. When
updating it (a Dependabot PR), regenerate the lock files: `dotnet restore --force-evaluate` on each project.

```sh
cd src
dotnet build
dotnet test                                                    # about 500 tests (Windows and macOS)
dotnet run --project ChangeIntelligence.Agent                  # run the agent (Ctrl+C to stop)
dotnet run --project ChangeIntelligence.Agent -- --diagnostics # installation status, without watching
dotnet run --project ChangeIntelligence.Agent -- --report      # history report (last 24 h)
```

**The development agent never touches an installed Nisaba**, which runs all the time on the same
machine (only one agent per data folder is allowed). `dotnet run` (launch profile) and `aspire run`
set two variables: `NISABA_HOME` = `%LOCALAPPDATA%/Nisaba-dev` (on macOS,
`~/Library/Application Support/Nisaba-dev`) for configuration, database and logs, and
`NISABA_UI_PORT` = `47821`, which replaces `uiPort` (the installed agent keeps 47820). To use
another folder, for example a throwaway one:

```sh
NISABA_HOME=~/ci-test dotnet run --project ChangeIntelligence.Agent --no-launch-profile
```

The agent serves the last interface build found in `src/frontend/dist` (`dotnet build` copies it
into `wwwroot`; `dotnet publish` builds it first). To work on the interface with hot reload:

```sh
cd src/frontend && npm ci && npm start    # http://localhost:4200, /api relayed to the agent on 47821
```

`aspire run` (from `src/`) starts both the agent and `ng serve`, with the Aspire dashboard. Its links
already carry a per-session access token. Aspire is only a development tool: the shipped agent is a
standalone executable.

Continuous integration ([`.github/workflows/ci.yml`](.github/workflows/ci.yml)) builds and tests on
Windows and macOS. On each system it also publishes the package, then actually installs, updates,
rolls back and uninstalls it (`scripts/macos/test-install.sh` on macOS); those packages are never published.

**Releasing.** Set `<Version>` in `ChangeIntelligence.Agent.csproj`, then push a matching tag:

```sh
git tag v1.3.0 && git push origin v1.3.0
```

Once the tests pass on that commit, the Windows and macOS packages are built (the macOS one on a Mac,
which signs it), then the `release` job publishes a GitHub Release with the `.zip`, the `.tar.gz`,
`SHA256SUMS.txt` and, for a public repository, a provenance attestation.
It stops if the tag and `<Version>` differ.

**Dependencies.** NuGet versions, transitive ones included, are pinned in `packages.lock.json`; in CI
a restore that does not match fails. After changing a package reference, run `dotnet restore` and
commit the updated lock files. npm dependencies install without their install scripts
(`npm ci --ignore-scripts`). GitHub Actions are pinned by commit SHA. Dependabot proposes updates
weekly, at least 7 days after each release.

## Configuration

The file is `%LOCALAPPDATA%\Nisaba\config.json`. It is created with default values on
first run. A missing key keeps its default value. An unknown key or an invalid value stops the
agent from starting, with a clear message in the log and in `--diagnostics`. Restart the agent
after editing the file.

```jsonc
{
  "scanIntervalSeconds": 20,          // 5 to 3600
  "discoveryIntervalMinutes": 10,     // how often to look for new repositories
  "gitExecutable": "git",             // or the full path to git.exe
  "roots": [                          // %VAR% and ~ are expanded
    "%USERPROFILE%\\source",
    "%USERPROFILE%\\repos",
    "%USERPROFILE%\\Projects",
    "%USERPROFILE%\\Documents\\Git"
  ],
  "excludedDirectoryNames": ["node_modules", "bin", "obj", ".vs", ".idea", ".cache", "packages"],
  "excludedPaths": [],                // folders that are never scanned
  "maxDepth": 6,                      // depth below each root
  "trustedRepositories": [],          // repositories allowed to declare their own Git filters (see below)
  "fetchRemotes": false,              // not supported in the MVP
  "maxConcurrentRepositories": 2,
  "commandTimeoutSeconds": 10,
  "logLevel": "Information",          // Verbose, Debug, Information, Warning, Error, Fatal
  "uiEnabled": true,                  // local web interface on 127.0.0.1 (v0.2)
  "uiPort": 47820,                    // a free port is picked if it is taken; 0 = always a free port
  "uiBrowser": "default",             // browser used by --open: default, chrome, edge, firefox
  "rules": {                          // alerts (v0.3); every key is optional
    "protectedBranches": { "enabled": true, "branches": ["main", "master"] },
    "sensitiveFiles": {                 // .gitignore-style patterns, case-insensitive
      "enabled": true,                  // a pattern without "/" matches the file name anywhere
      "patterns": [".env", ".env.*", "*.env", "*.pem", "*.key", "*.pfx", "*.p12", "*.keystore",
                   "*.jks", "*.kdbx", "id_rsa*", "id_ecdsa*", "id_ed25519*", "secrets.json",
                   "credentials*.json", ".npmrc", ".pypirc"]
    },
    "mergeConflicts": { "enabled": true },
    "collectionFailures": { "enabled": true, "afterMinutes": 30 },
    "highRisk": { "enabled": true }   // alert when a change reaches risk.highThreshold
  },
  "risk": {                           // deterministic risk analysis (v0.4)
    "enabled": true,
    "mediumThreshold": 30,
    "highThreshold": 60,
    "categories": [                   // order matters: a file belongs to the first matching category
      { "name": "ci", "weight": 15, "patterns": [".github/workflows/**", ".gitlab-ci.yml", "Jenkinsfile"] },
      { "name": "database", "weight": 15, "patterns": ["**/migrations/**", "*.sql"] }
      // … infrastructure (15), security (20), dependencies (10), configuration (8) by default
    ],
    "testPatterns": ["**/tests/**", "*Tests.cs", "*.spec.*"],   // excerpt of the defaults
    "codeExtensions": [".cs", ".ts", ".py", ".java", ".go"]     // excerpt of the defaults
  },
  "retention": {                      // days each kind of data is kept (v1.0); one purge per day
    "eventDays": 365,                 // commits, branch changes, file changes (90 to 3650)
    "snapshotDays": 30,               // successive repository states (7 to 3650)
    "runDays": 30,                    // scan cycles, about 4,300 a day (30 to 365)
    "acknowledgedAlertDays": 180,     // acknowledged alerts (7 to 3650)
    "digestDays": 90,                 // activity reports (1 to 3650)
    "logDays": 14,                    // log files (1 to 365)
    "reliabilityDays": 90             // sessions, repository health, size samples (30 to 365)
  }
}
```

**Retention.** Once a day (the first pass a few minutes after start), the agent deletes data older
than these durations, in small batches so scans are never blocked, then gives the freed space back
to the disk. Some data is always kept, whatever its age: the latest state of each repository (the
scan compares against it), unacknowledged alerts, and the events they point to. The Health screen
shows the effective durations, the rows per table and the last purge (`GET /api/storage`).
The former keys `logRetentionDays` and `digest.retentionDays` still work when the matching
`retention` key is absent; `--diagnostics` then asks you to move them. If both are set with
different values, the agent refuses to start.

**Risk score.** For each new commit, and for the pending changes whenever a repository changes,
the agent runs `git diff --numstat` (read-only, with `--no-ext-diff --no-textconv`, so no diff
program declared by the repository is ever run). Git computes the line counts; no file content is
read or stored. The score adds up explained factors:

| Factor | Points |
| --- | --- |
| Lines changed (tiers: 50 / 200 / 500 / 1000) | 8 / 15 / 22 / 30 |
| Files touched (tiers: 5 / 15 / 40) | 5 / 10 / 15 |
| Sensitive area touched (CI/CD, database, infrastructure, security, dependencies, configuration) | category weight, 40 max in total |
| Binary files | 5 |
| Mass deletion (more than 200 lines, twice the additions) | 5 |
| Code changed (over 100 lines) without any test changed | 10 |
| Commit directly on a protected branch | 10 |

Low below 30, medium from 30, high from 60 (configurable). The interface shows the score, its
reasons, the impacted areas (top-level folders) and files with their categories and line counts.

**Untrusted repositories.** A folder can come from an archive or a copy you did not create, and
Git runs programs declared in a repository's own configuration (`filter.<name>.clean`, `smudge`,
`process`). Since the agent runs `git status` on its own, without you, it never does so on a
repository that declares such a filter in `.git/config` (or a file it includes): the repository is
reported as a collection failure (`ProbeFailed`) instead. If the filter is yours (git-crypt,
`git lfs install --local`), add the repository, or a parent folder, to `trustedRepositories`.
Filters from your own user configuration (for example a global Git LFS install) are not affected.
A repository whose `.git` metadata points to a network path (`\\server\share`, `//server/share`),
or that contains such a nested repository, is always refused: on Windows, merely accessing it would
send your NTLM credentials to that server.

**Alerts.** A rule raises an alert (critical for a sensitive file, warning otherwise). While an
alert for the same repository, rule and file or commit is open, no duplicate is created. Alerts are
shown in the interface (Alerts screen, badge in the navigation, dashboard panel), where they can be
acknowledged. The agent only sees pending files in the working tree: a sensitive file modified and
committed within the same scan interval (20 s) would not raise an alert.

On macOS, `%USERPROFILE%` maps to `~` and `%LOCALAPPDATA%` to `~/Library/Application Support`, so
the data folder is `~/Library/Application Support/Nisaba/`.

## Activity reports (v0.5)

The **Reports** screen summarizes what was done in one or several repositories over a period, so you
can send it by email to the people concerned:

1. Choose a period (last 7, 14 or 30 days, or custom dates, up to 90 days) and the repositories.
2. **Preview**: the interface shows the exact text the model will read, per repository. Nothing has
   been sent yet.
3. **Generate**: the agent runs the AI workflow in the background (you can leave the page) and shows
   progress per repository.
4. **Review**: correct the subject, overview and summaries. The figures (commits, authors, files,
   lines, risk) come from the history and are not written by the model.
5. Enter the recipients (To, Cc; addresses used before are suggested) and click **Open in mail
   client**. The agent writes an unsent `.eml` draft and opens it with your default mail client
   (Outlook on Windows). Check it, then click Send yourself.

If the model could not summarize a repository, its section says so: complete it by hand, or click
**Retry** (same settings, with the exact text shown before running). **Redo in English / French**
creates a new report for the same period and repositories in the other language. A report being
generated survives a restart of the agent: it starts again from the beginning.

The agent never sends anything: no SMTP server, no Microsoft Graph, no stored credentials, and your
company's mail controls (DLP, signature, journaling) apply as usual.

**Local model only.** Reports are written by an [Ollama](https://ollama.com) model running on this
computer. The endpoint must be local (`127.0.0.1`, `::1` or `localhost`); any other address is
refused at startup, with no override. The connection ignores proxies and redirects.

```powershell
ollama pull llama3.2:3b     # or a larger model, e.g. qwen2.5:7b, for better summaries
```

```jsonc
"ai": {
  "enabled": true,                    // disabled by default
  "endpoint": "http://127.0.0.1:11434",
  "model": "llama3.2:3b",
  "contextTokens": 8192,              // Ollama's num_ctx; its own default is too small for a history
  "maxOutputTokens": 1024,
  "stepTimeoutSeconds": 180,          // one repository
  "jobTimeoutSeconds": 900,           // a whole report
  "maxParallelRequests": 1,
  "maxCodeBytes": 32768,              // code sent in total when "include code" is checked; 0 = never
  "maxFileBytes": 8192,
  "maxCommitsPerRepository": 200
},
"digest": {
  "rememberRecipients": true,
  "subjectPrefix": "[Nisaba]"
}
```

Restart the agent after changing the configuration. `--diagnostics` checks that Ollama answers and
that the model is installed.

**What the model reads.** By default, only metadata already in the local history: commit messages,
authors (names only), dates, changed file names with line counts, risk categories. No Git command is
run. If you check **Include code**, diff excerpts are added, except for sensitive files (the
`rules.sensitiveFiles` patterns, such as `.env` or keys), binaries and untracked files, within a size
limit per file and in total. The repository's safety checks run again before reading. Code never
appears in the email.

**How it is built.** The workflow uses [Microsoft Agent Framework](https://learn.microsoft.com/agent-framework/):
one *RepoSummarizer* agent per repository (run in parallel), then an *OverviewWriter* agent that only
receives the validated summaries and writes the subject and overview. The code fixes the order of the
steps; the model never chooses what happens next. The agents have no tools, each call starts a new
conversation, and the answers must follow a JSON schema and are validated before use. Repository data
is marked as untrusted in the prompt, so instructions hidden in a commit message are not followed.

**What is stored.** The report text (draft and your corrections), so you can come back to it, for
`retention.digestDays` (90 days by default); a SHA-256 hash of what was sent to the model, never the prompt itself or any
diff; and the recipient addresses you used, per repository, unless `rememberRecipients` is `false`.
Email drafts in the `outbox` folder are deleted after one day. While a report is being generated,
the text to send to the model is kept in the database so the job can resume after a restart; it is
erased as soon as the job ends.

Email drafts are written with [MimeKitLite](https://github.com/jstedfast/MimeKit) (MimeKit without
S/MIME or PGP, no dependencies). Models that "think" before answering (qwen3, deepseek-r1) are asked
not to: a summary does not need it, and without a GPU it takes minutes.

## Data, logs and diagnostics

Everything is stored in `%LOCALAPPDATA%\Nisaba\`:

| Item | Location |
| --- | --- |
| Configuration | `config.json` |
| SQLite history | `data\changes.db` (repositories, snapshots, events, cycles, alerts, reports, reliability metrics) |
| Logs | `logs\agent-YYYYMMDD.log`: one file per day, 10 MB max, kept for `retention.logDays` (14 days) |
| Last diagnostics / report output | `diagnostics.txt`, `report.txt` |
| Instance lock | `agent.lock` (exists while the agent is running) |
| Web interface | `ui.json` (current address, while running), `ui-token` (access token, keep private) |

```powershell
# Full status: version, Git, roots, repositories found, trial scan, database, last cycle
& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe" --diagnostics | Out-Host

# Report over the last 24 h (or --hours N): cycles, interruptions, events per type and per
# repository, suspected false positives, failures, volumes, latest events
& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe" --report | Out-Host

# The report also has a "Fiabilité" (reliability) section: starts, unclean shutdowns,
# failing repositories and version updates. The same data is in Health > Reliability.

# Latest events, directly from the database (requires sqlite3)
sqlite3 "$env:LOCALAPPDATA\Nisaba\data\changes.db" "SELECT DetectedAtUtc, Type, Summary FROM ChangeEvent ORDER BY Id DESC LIMIT 20;"
```

Backup, restore and schema details are covered in [`src/README.md`](src/README.md#base-de-données)
(in French).

Agent exit codes: `0` normal shutdown, `1` unexpected error, `2` invalid configuration,
`3` unreadable database, `4` agent already running, `5` interface unavailable (`--open`),
`6` backup or restore impossible (`--backup`, `--restore-backup`).

### Local web interface (v0.2)

The running agent serves a read-only web interface (dashboard, repositories, events with commit
messages, health) and its API on `http://127.0.0.1:47820`, in French or English. It is never
reachable from the network. Open it from the Start Menu, or:

```powershell
& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe" --open
& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe" --open --browser chrome
```

`--open` never puts the access token on the browser's command line, which security tools record.
It signs a one-time launch code with the token instead, valid for 2 minutes, and passes it in the
URL fragment (`#code=…`), which the browser never sends to the server. The interface exchanges the
code for a session: an `HttpOnly`, `SameSite=Strict` cookie that holds a random session ID, never
the token. This matters because a browser sends a `127.0.0.1` cookie to every local port, so any
other local server you visit receives it. A session ends after 8 hours without activity, after 24
hours in any case, when you log out, or when the agent restarts; open the interface again with
`--open`. Requests with a foreign `Host` header are rejected, which protects against DNS rebinding.
Other accounts on the same machine cannot read the token file, so they cannot read your history.

If port 47820 is already taken, the agent picks a free port and logs a warning: another program
may be listening there, so do not rely on a bookmark; use `--open`, which reads the actual address
from `ui.json`.

API (session cookie or `Authorization: Bearer <ui-token>`):

| Endpoint | Returns |
| --- | --- |
| `GET /api/status` | Agent version, uptime, monitored repositories, last cycle, database statistics |
| `GET /api/repositories` | Repositories with branch, HEAD, pending changes, activity, `isMonitored` |
| `GET /api/repositories/{id}` | One repository with its current status, file by file |
| `GET /api/events` | Events, newest first, with commit details for `NewCommit`. Filters: `repositoryId`, `types` (comma-separated), `since`, `until`, `search` (also matches commit messages and authors), `before` (cursor), `limit` (max 500) |
| `GET /api/runs?hours=24` | Scan cycles of the period (at most 720 h) |
| `GET /api/report?hours=24` | Same analysis as `--report`, as JSON. Attention points are codes, so the interface can translate them |
| `GET /api/health?hours=24&buckets=96` | Cycles aggregated into time buckets (count, median and max duration, failures) plus every interruption |
| `GET /api/storage` | Effective retention durations, rows per table, database and log sizes, last and next purge |
| `GET /api/reliability?days=7` | Reliability over 1 to 90 days: agent starts and unclean shutdowns, cycle durations and failure rates, health of each repository (failures, timeouts, longest outage), database growth, installed versions |
| `GET /api/alerts` | Alerts, newest first. Filters: `open`, `repositoryId`, `rule`, `severity`, `before` (cursor), `limit` |
| `GET /api/alerts/summary` | Open alerts by severity (also included in `/api/status`) |
| `GET /api/rules` | Active rules, as configured |
| `GET /api/risk-profile` | Risk categories, weights and thresholds, as configured |
| `GET /api/ai/status` | Whether AI is enabled, and whether Ollama answers and has the model |
| `GET /api/digests`, `GET /api/digests/{id}` | Activity reports (history, then one report with its draft) |
| `GET /api/digests/jobs/{jobId}` | Progress of a report being generated |
| `GET /api/recipients?repositoryIds=1,2` | Addresses already used for these repositories |
| `POST /api/alerts/{id}/acknowledge`, `POST /api/alerts/acknowledge-all` | Acknowledge alerts |
| `POST /api/digests/preview`, `POST /api/digests/jobs`, `POST /api/digests/jobs/{jobId}/cancel` | Preview a report, generate it (202), cancel it |
| `POST /api/digests/{id}/sections/{repositoryId}/retry` | Preview a retry of one repository's summary, then generate it with `POST /api/digests/jobs` |
| `PUT /api/digests/{id}`, `POST /api/digests/{id}/email`, `DELETE /api/digests/{id}`, `DELETE /api/recipients/{id}` | Save corrections, open the email draft, delete a report or a remembered address |

Writes (`POST`, `PUT`, `DELETE`) require the session **and** the `X-Change-Intelligence: 1` header
from the same origin (cross-site request protection).

## How it works

```text
Windows login ─▶ Agent ─▶ Discovery ─▶ Git collection ─▶ Comparison ─▶ SQLite + logs
                 (Startup    (every       (git status       (previous
                  shortcut)   10 min)      --porcelain=v2)   snapshot)
```

1. **Discovery**: the configured roots are scanned down to `maxDepth`. A folder containing `.git`
   (a folder, or a `gitdir:` file for worktrees and submodules) is a repository. Excluded folders
   and symbolic links are skipped. An unreadable folder is reported without stopping the scan.
2. **Collection**: one command per repository, `git status --porcelain=v2 --branch -z`, which gives
   HEAD, the branch and the status. It runs with `--no-optional-locks` (the index is never
   rewritten), a timeout, and the process is killed if the timeout is exceeded. The date and size
   of each modified file are read from its metadata; its contents are never read.
3. **Comparison**: pure logic, tested independently from Git. It compares against the last valid
   state, which is kept when a collection fails.
4. **Persistence**: SQLite in WAL mode, one transaction per write. A state is only saved when it
   has changed.

Repositories are collected in parallel, with bounded concurrency. A failure in one repository never
stops the others. Technical decisions and their measurements are documented in
[`src/docs/decisions.md`](src/docs/decisions.md) (in French).

## Repository layout

The backend follows a layered, domain-driven layout. Dependencies only point inwards: the domain
depends on nothing, the application layer only on the domain, and the infrastructure implements the
application's ports. The project references enforce this at compile time.

```text
src/
├── ChangeIntelligence.Domain/                   Domain model, pure logic (no Git, SQLite or Windows dependency)
│   ├── Repositories/                            Repository identity, snapshot, file status
│   ├── Changes/                                 Change events, commits, snapshot comparison
│   ├── Monitoring/                              Scan cycle record
│   ├── Risk/                                    Deterministic risk analysis
│   ├── Rules/                                   Alert rules and glob patterns
│   ├── Digests/                                 Activity reports: activity, prompt, draft, recipients, email layout
│   ├── AI/                                      What code may be shown to a model, prompt data delimiters
│   └── Common/                                  Path utilities
├── ChangeIntelligence.Application/              Use cases and ports
│   ├── Ports/                                   Interfaces implemented by the infrastructure
│   ├── Monitoring/                              Scan cycle, agent state
│   ├── Reporting/                               History report, health timeline
│   ├── Digests/                                 Report preview, background jobs, review and email export
│   └── ReadModels/                              Query results (repositories, events, alerts)
├── ChangeIntelligence.Infrastructure.Git/       Git adapter: allow-listed commands, parsing, discovery, safety checks
├── ChangeIntelligence.Infrastructure.Persistence/ SQLite adapter and embedded migrations
├── ChangeIntelligence.Infrastructure.Ai/        AI adapter: Agent Framework workflow, local Ollama client
├── ChangeIntelligence.Infrastructure.Mail/      Email draft (.eml) writer (MimeKitLite)
├── ChangeIntelligence.Agent/                    Host: composition, configuration, local web API, CLI, Windows specifics
├── tests/                                       xUnit: Domain, Infrastructure.Git, Infrastructure.Persistence,
│                                                Agent (integration, real temporary Git repositories)
├── scripts/                                     publish-windows.ps1, install/uninstall/rollback-user-startup.ps1 (Windows),
│                                                publish-macos.sh, macos/ (install, uninstall, rollback, test-install .sh)
├── docs/decisions.md                            Technical decisions
├── docs/guide/{en,fr}/                          User guide (built into GUIDE.*.html by scripts/build-guide.mjs)
├── Change.intelligence.AppHost/                 Aspire orchestration (development only): agent + ng serve
└── frontend/                                    Web interface (Angular 22), organised by feature, served from wwwroot
```

## Roadmap

| Version | Scope |
| --- | --- |
| **v0.1.0** (MVP) ✓ | Local agent, discovery, collection, SQLite history, Windows packaging without admin rights |
| **v0.2.0** ✓ | Local API and Angular interface (dashboard, repositories, events with commit messages, health), FR / EN |
| **v0.3.0** ✓ | Configurable rules and alerts in the interface (protected branches, sensitive files, conflicts, collection failures) |
| **v0.4.0** ✓ | Deterministic risk score (0–100) of commits and pending changes, with reasons, impacted areas and files; high-risk alert |
| **v0.5.0** ✓ | Activity reports by a local AI model (Agent Framework + Ollama): preview, review, email draft opened in the mail client |
| **v1.0.0** ✓ | Reliability metrics, single retention policy, versioned updates with backup and rollback, user guide (EN / FR) |
| **v1.1.0** ✓ | Public release as Nisaba (formerly Change Intelligence), MIT license |
| **v1.2.0** ✓ | macOS (Apple Silicon): package, install / update / rollback scripts, launchd start at login, CI |
| **v1.3.0** | Git history import on first observation (90 days by default), so reports on past weeks work right away; Nisaba favicon |

## Known limitations

- **Remote changes**: without `fetch` (not supported in the MVP), the agent only sees remote
  references that have already been updated locally.
- **"Modified again"**: detected from the file's date and size, so a file saved again without any
  real change also produces an event.
- **Untracked folders**: an untracked folder shows up as a single entry (`dir/`). Changes inside it
  are not listed individually.
- **Nested repositories**: a nested `.git` file pointing to a network path is only found within
  `maxDepth` and outside `excludedDirectoryNames`, and only at discovery time (every 10 minutes by
  default). Blocking outbound SMB (port 445) or NTLM to remote servers on the workstation closes
  this gap entirely.
- **Submodules**: changes inside a submodule's working tree are reported by the submodule itself,
  not by its superproject, which only shows a submodule whose commit changed.
- **Size**: the Windows executable is about 76 MB because it bundles the .NET runtime.
- **Code signing**: the executables are not signed by a Windows or Apple developer certificate yet;
  verify the archive as described above.
- **macOS**: Apple Silicon only (no Intel build). The macOS executable is about 113 MB.

## License

[MIT](LICENSE). Internal project and namespace names (`ChangeIntelligence.*`) come from the
project's former name; the product, executable and data folder are named Nisaba.
