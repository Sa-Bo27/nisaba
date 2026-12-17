# Updating and rolling back

The tool never looks for a new version on the Internet: you decide when to update, from an archive you have
checked.

## Updating

1. Download and **check** the new archive as for a first installation (see [Installation](01-installation.md)).
2. Extract it, then run its installation script from its folder:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\install-user-startup.ps1
   ```

The script stops the agent, installs the new version and starts it again. It shows, for example,
`Mise à jour : 0.5.0 -> 1.0.0` (the script's messages are in French). Your history and configuration are kept.

- A version **older** than the installed one is refused: use the rollback below instead. The `-AllowDowngrade`
  option forces the installation, but the database will then have to be restored by hand.
- Reinstalling **the same version** repairs the installation (missing or damaged files).
- With `-RollbackOnFailure`, the script automatically goes back to the previous version if the new one fails its
  diagnostics.

To see the installed version:

```powershell
& "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe" --version | Out-Host
```

## What an update keeps

- **The previous version of the program**, in `bin.previous`. Only one is kept: the one before the update.
- **A backup of the database.** When a new version has to change the structure of the database, it first copies it
  to `data\backups` (for example `changes-v7-20261111T090000Z.db`). The three most recent backups are kept. If the
  copy is impossible (disk full), the database is not changed and the agent does not start: free some space, then
  start it again.
- **Your configuration**: the agent never writes to `config.json` after creating it. Files created by previous
  versions remain valid.

## Going back to the previous version

If the new version causes problems:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Nisaba\rollback-user-startup.ps1"
```

The script explains what it will do and asks you to type `OUI` (French for "yes"). Then it:

1. stops the agent;
2. if the update changed the database, puts it back in its state **just before the update**. Changes detected since
   then are lost; the current database is kept aside, in `data\changes-replaced-….db`;
3. puts the previous version of the program back and starts the agent.

Options: `-Force` (no confirmation), `-NoStart` (do not start the agent). Only one rollback is possible: the version
before the previous one is not kept. To try the update again later, run the new version's installation script
again.

## Database backups

The commands used by the rollback are also available directly:

```powershell
$agent = "$env:LOCALAPPDATA\Nisaba\bin\Nisaba.exe"
& $agent --list-backups | Out-Host                 # backups, newest first
& $agent --backup "D:\backups\changes.db" | Out-Host      # manual copy, agent running or not
& $agent --restore-backup latest | Out-Host        # restores the newest
& $agent --restore-backup "C:\…\changes-v7-….db" | Out-Host
```

Restoring is only possible **while the agent is stopped**. It first checks that the backup is intact and readable
by this version; otherwise nothing is changed. The replaced database is always kept aside.

To back up your history (before changing computers, for example), use `--backup`: the copy is consistent even while
the agent runs. Do not copy `changes.db` by hand while the agent runs: the latest writes are still in the
`changes.db-wal` journal file. To keep your configuration too, copy `config.json`.

## On a Mac

Download and check the new version as for the installation, then run its `install.sh`. The options are the same as
on Windows, in lowercase: `--no-start`, `--allow-downgrade`, `--rollback-on-failure`. To go back to the previous
version:

```sh
bash ~/Library/Application\ Support/Nisaba/rollback.sh
```

`rollback.sh` accepts `--force` (no confirmation) and `--no-start`.
