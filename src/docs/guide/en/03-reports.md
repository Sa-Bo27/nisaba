# Activity reports

The **Reports** screen prepares a report of what was done in your repositories over a period: one summary per
repository and an overall overview. It is written by an AI model **installed on your computer**, reviewed and
corrected by you, then opened as a draft in Outlook (or your mail client), where you click *Send* yourself.

This feature is off by default. The rest of the tool works without it.

## Installing the local AI (Ollama)

1. Install [Ollama for Windows](https://ollama.com/download). It installs in your profile and starts with Windows;
   if the installation asks for administrator rights on your computer, check with your IT department.
2. Download a model, in PowerShell:

   ```powershell
   ollama pull qwen2.5
   ```

3. Check that it answers: `ollama run qwen2.5 "Hello"` must print an answer.

**Which model?** On a computer with a recent graphics card, `qwen2.5` (about 5 GB) writes well in English and
French, in about fifteen seconds per repository. Without a graphics card, prefer a smaller model such as
`llama3.2:3b` (2 GB), faster but less accurate. Avoid models that "think" for a long time before answering (such as
`qwen3`) on a computer without a graphics card: they often exceed the time limit.

## Turning reports on

In `config.json`, fill in the `ai` section with the exact model name (as shown by `ollama list`):

```json
"ai": {
  "enabled": true,
  "model": "qwen2.5:latest"
}
```

Restart the agent (see [Troubleshooting](06-troubleshooting.md)), then run `--diagnostics`: the AI section must say
that the server answers and that the model is installed. Ollama's address must be local (`127.0.0.1`, `localhost`
or `[::1]`): a network address is refused at startup.

## Preparing a report

In **Reports > New report**:

1. choose the **period** (last 7, 14 or 30 days, or exact dates, 90 days at most);
2. tick the **repositories**;
3. choose the report **language** (English or French);
4. leave **Include code** unticked, unless you have a specific need (see below);
5. click **Preview**.

The preview shows **exactly** the text the model will read, repository by repository. Nothing is sent to the model
before you click **Generate**. Generation keeps running in the background if you leave the page, and resumes after
the agent restarts; the progress of each repository is shown, and **Cancel** stops it.

**What the model reads.** By default, only what the history already contains: commit messages, author names,
dates, names of changed files with line counts, risk categories. If you tick **Include code**, diff excerpts are
added, except for sensitive files (`.env`, keys…), binaries and untracked files, within a size limit. Code never
appears in the email.

The report's figures (commits, authors, files, lines, risk) are computed by the tool, not by the model: they cannot
be made up.

## Reviewing and correcting

The generated report opens in the review screen. Correct the **subject**, the **overview** and, for each
repository, the **summary**, **highlights** and **attention points** (one item per line). This text, and only this
text, will be sent. Click **Save**: the "Unsaved changes" notice stays visible until you do.

- If the model could not summarize a repository, the section says so: **Retry** runs that repository again (after a
  new preview), or complete the text yourself.
- **Redo in French** (or in English) creates a new report with the same period and repositories; the previous one
  stays in the history.

Reports are kept for 90 days by default (`retention.digestDays`), then deleted.

## Sending by email

In **Recipients**, type the addresses in **To** and **Cc** (you can paste a list separated by commas or
semicolons). Addresses already used for these repositories are suggested; the cross next to a suggestion removes it
for good.

**Open in mail client** creates a draft and opens it in your default mail client. Check it, then click *Send*. The
agent sends nothing itself: no mail server, no password, and your company's rules (signature, filtering, archiving)
apply as for any email.

- If no mail client opens, use **Download the draft (.eml)** and open the file.
- The tool cannot know whether the email was actually sent: the report is marked "exported".

## On a Mac

Install [Ollama for macOS](https://ollama.com/download): the app runs in the menu bar and starts when you log in.
Apple Silicon Macs use their graphics processor: `qwen2.5` writes a summary there in a few seconds. The `ai`
configuration section is the same as on Windows.

Apple Mail ignores the "draft" mark of the prepared email and shows it as a received message. Choose
*Message > Send Again* (⇧⌘D): Mail opens an editable draft, with the subject, text and recipients.
