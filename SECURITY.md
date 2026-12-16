# Security policy

Nisaba runs on developer workstations, reads Git repositories and serves a local web interface, so
security reports are taken seriously.

## Reporting a vulnerability

Please **do not open a public issue**. Use GitHub's private reporting instead:
[Report a vulnerability](https://github.com/Sa-Bo27/nisaba/security/advisories/new).

Include the version (`Nisaba.exe --version`), what an attacker can do, and the steps to reproduce.
You will get an answer within 7 days. Nisaba is maintained by one person in their spare time, so a
fix may take longer; you will be kept informed, and credited in the release notes if you wish.

## Supported versions

Only the latest release receives security fixes.

## Scope

In scope, for example:

- the local web interface or API being reachable from another machine, another user account, or a
  web page you visit;
- a repository's content (configuration, file names, commit messages) making the agent run a
  program, write to the repository, or send data off the machine;
- instructions hidden in repository data changing what the AI model is asked to do beyond the
  report text;
- the install, update or rollback scripts writing outside the user's profile or requiring
  administrator rights.

Out of scope: an attacker who already runs code under the same Windows account, and the security
of Git, Ollama or the AI model themselves.
