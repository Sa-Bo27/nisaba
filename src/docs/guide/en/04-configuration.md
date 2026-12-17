# Configuration

The configuration is in `%LOCALAPPDATA%\Nisaba\config.json`. The file is created on first start with
every default value. Open it with Notepad or any text editor.

## General rules

- A missing key keeps its default value: you can remove the keys you do not change.
- An unknown key or an out-of-range value **prevents the agent from starting**. The exact message is in the logs and
  in `--diagnostics`, which also checks the configuration.
- `//` comments and a trailing comma in a list are accepted.
- In paths, `%USERPROFILE%`, `%LOCALAPPDATA%`… and `~` are replaced by their value. In JSON, a backslash is written
  twice: `"%USERPROFILE%\\source"`.
- **After any change, restart the agent** (see [Troubleshooting](06-troubleshooting.md)).
- The agent never writes to this file after creating it: an update keeps your settings.

## Monitoring

| Key | Default | Range | Purpose |
| --- | --- | --- | --- |
| `scanIntervalSeconds` | 20 | 5 to 3600 | Time between two checks of the repositories |
| `discoveryIntervalMinutes` | 10 | 1 to 1440 | Time between two searches for new repositories |
| `roots` | `source`, `repos`, `Projects`, `Documents\Git` in your profile (Mac: `~/Developer`, `~/Projects`, `~/code`, `~/dev`, `~/src`, `~/repos`, `~/Documents/GitHub`) | at least one | Folders where repositories are searched |
| `excludedDirectoryNames` | `node_modules`, `bin`, `obj`, `.vs`, `.idea`, `.cache`, `packages` | | Folder names never searched |
| `excludedPaths` | none | | Specific folders never searched |
| `maxDepth` | 6 | 0 to 32 | Search depth below each root |
| `trustedRepositories` | none | | Repositories (or parent folders) allowed to declare their own Git filters |
| `gitExecutable` | `git` | not empty | Git command, or full path to `git.exe` |
| `maxConcurrentRepositories` | 2 | 1 to 16 | Repositories checked at the same time |
| `commandTimeoutSeconds` | 10 | 1 to 300 | Maximum duration of a Git command |
| `fetchRemotes` | false | must stay false | Reserved: the agent never contacts Git servers |

**Refused repositories.** Git can run programs declared in a repository's configuration (`filter.<name>.clean`,
`smudge`, `process` filters). Since the agent checks your repositories on its own, without you, it refuses a
repository that declares such a filter in `.git/config`: it shows up as "Collection failed". If the filter is yours
(git-crypt, `git lfs install --local`), add the repository or a parent folder to `trustedRepositories`. A
repository whose `.git` files point to a network share (`\\server\share`) is always refused: accessing it would
send your Windows credentials to that server.

## Interface and logs

| Key | Default | Range | Purpose |
| --- | --- | --- | --- |
| `uiEnabled` | true | | Local web interface; false: the agent monitors without exposing anything |
| `uiPort` | 47820 | 0, or 1024 to 65535 | Interface port (a free port is picked if it is taken; 0: always a free port) |
| `uiBrowser` | `default` | `default`, `chrome`, `edge`, `firefox` | Browser opened by the Start Menu and `--open` |
| `logLevel` | `Information` | `Verbose`, `Debug`, `Information`, `Warning`, `Error`, `Fatal` | Log detail |
| `logRetentionDays` | | 1 to 365 | Former key, replaced by `retention.logDays` |

## Alert rules

| Key | Default | Purpose |
| --- | --- | --- |
| `rules.protectedBranches.enabled` | true | Alert on a commit landing directly on a protected branch |
| `rules.protectedBranches.branches` | `main`, `master` | Protected branches |
| `rules.sensitiveFiles.enabled` | true | Critical alert when a sensitive file is added or modified |
| `rules.sensitiveFiles.patterns` | `.env`, `.env.*`, `*.env`, `*.pem`, `*.key`, `*.pfx`, `*.p12`, `*.keystore`, `*.jks`, `*.kdbx`, `id_rsa*`, `id_ecdsa*`, `id_ed25519*`, `secrets.json`, `credentials*.json`, `.npmrc`, `.pypirc` | `.gitignore`-style patterns, case-insensitive; a pattern without `/` matches the file name anywhere |
| `rules.mergeConflicts.enabled` | true | Alert on a merge conflict |
| `rules.collectionFailures.enabled` | true | Alert when a repository stays unreadable |
| `rules.collectionFailures.afterMinutes` | 30 (1 to 1440) | Failure duration before the alert |
| `rules.highRisk.enabled` | true | Alert when a change reaches the high risk threshold |

The sensitive file patterns are also used to exclude these files from the code sent to the AI.

## Risk analysis

| Key | Default | Purpose |
| --- | --- | --- |
| `risk.enabled` | true | Risk score of commits and pending changes |
| `risk.mediumThreshold` | 30 | Score from which the risk is medium (1 to 100, lower than the next one) |
| `risk.highThreshold` | 60 | Score from which the risk is high |
| `risk.categories` | `ci` 15, `database` 15, `infrastructure` 15, `security` 20, `dependencies` 10, `configuration` 8 | File categories; a file belongs to the first category with a matching pattern |
| `risk.categories[].name` | | Category name, unique |
| `risk.categories[].weight` | 10 | Points added when the category is touched |
| `risk.categories[].patterns` | | Patterns of the category's files (at least one) |
| `risk.testPatterns` | `**/tests/**`, `*.spec.*`, `*Tests.cs`… | Files recognized as tests |
| `risk.codeExtensions` | `.cs`, `.ts`, `.py`, `.java`, `.go`… | Code extensions: changing code without tests adds points |

Setting `risk.categories` replaces the whole list: copy the default categories you want to keep.

## Local AI and reports

| Key | Default | Range | Purpose |
| --- | --- | --- | --- |
| `ai.enabled` | false | | Turns activity reports on |
| `ai.endpoint` | `http://127.0.0.1:11434` | local address only | Ollama's address |
| `ai.model` | `llama3.2:3b` | Ollama model name | Model used, as shown by `ollama list` |
| `ai.contextTokens` | 8192 | 2048 to 131072 | Context size requested from the model |
| `ai.maxOutputTokens` | 1024 | 128 to 8192 | Maximum length of an answer |
| `ai.stepTimeoutSeconds` | 180 | 10 to 1800 | Time limit for one repository's summary |
| `ai.jobTimeoutSeconds` | 900 | 30 to 7200 | Time limit for a whole report |
| `ai.maxParallelRequests` | 1 | 1 to 4 | Repositories summarized at the same time |
| `ai.maxCodeBytes` | 32768 | 0 to 262144 | Total code sent when "Include code" is ticked; 0: never |
| `ai.maxFileBytes` | 8192 | 256 to 65536 | Maximum code sent per file |
| `ai.maxCommitsPerRepository` | 200 | 10 to 2000 | Maximum commits read per repository |
| `digest.rememberRecipients` | true | | Remembers the addresses used to suggest them next time |
| `digest.subjectPrefix` | `[Nisaba]` | 40 characters | Start of the email subject (empty: none) |
| `digest.retentionDays` | | 1 to 3650 | Former key, replaced by `retention.digestDays` |

## Data retention

How many days each kind of data is kept; a purge runs every day (see [Privacy](07-privacy.md)).

| Key | Default | Range | Data |
| --- | --- | --- | --- |
| `retention.eventDays` | 365 | 90 to 3650 | Events (commits, branches, files) |
| `retention.snapshotDays` | 30 | 7 to 3650 | Successive repository states (the latest of each repository is always kept) |
| `retention.runDays` | 30 | 30 to 365 | Scan cycles (about 4,300 a day) |
| `retention.acknowledgedAlertDays` | 180 | 7 to 3650 | Acknowledged alerts (an open alert is never deleted) |
| `retention.digestDays` | 90 | 1 to 3650 | Activity reports |
| `retention.logDays` | 14 | 1 to 365 | Log files |
| `retention.reliabilityDays` | 90 | 30 to 365 | Reliability measurements |

The former keys `logRetentionDays` and `digest.retentionDays` still work when the new key is absent;
`--diagnostics` then asks you to move them. If the former and the new key have different values, the agent refuses
to start.

## Git history

When the agent first observes a repository, it imports its recent commits (local branches), dated at their author
date: a report on past weeks is complete right after installation. The import happens once per repository, one
repository per scan cycle; imported commits get their risk analysis but never raise an alert.

| Key | Default | Bounds | Effect |
| --- | --- | --- | --- |
| `history.importDays` | 90 | 0 to 365, at most `retention.eventDays` | Days of history imported (0: no import) |
| `history.maxCommits` | 500 | 1 to 5000 | Maximum commits imported per repository, the most recent ones |

## Example

Also watch `D:\dev`, check every 60 seconds and turn reports on:

```json
{
  "scanIntervalSeconds": 60,
  "roots": ["%USERPROFILE%\\source", "D:\\dev"],
  "ai": { "enabled": true, "model": "qwen2.5:latest" }
}
```
