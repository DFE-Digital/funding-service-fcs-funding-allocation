# Secret scanning (Betterleaks pre-commit hook)

A Git `pre-commit` hook scans every commit in this repository for likely secrets, such as tokens, keys and connection strings. The hook runs [Betterleaks](https://github.com/betterleaks/betterleaks) in a Docker container. If a commit contains a likely secret, it is rejected before it is created. For the background and reasons, see [FSD-ADR-013](https://github.com/DFE-Digital/funding-ds-architecture/blob/main/ADR/ADR-013.md).

This setup is copied from [funding-service-fcs#10](https://github.com/DFE-Digital/funding-service-fcs/pull/10). It uses these files in this repository:

| File | Purpose |
| --- | --- |
| [`.githooks/pre-commit`](../.githooks/pre-commit) | Runs `ghcr.io/betterleaks/betterleaks:v1` with Docker or Podman against the staged changes |
| [`.gitattributes`](../.gitattributes) | Keeps LF line endings for `.githooks/*`, so Git Bash can run the hook on Windows |

> This is a best-effort control on the developer's machine. It can be bypassed with `git commit --no-verify`, and it only checks the changes you stage. If a real secret is ever committed or pushed, **rotate it immediately**. Deleting it in a later commit does not remove it from Git history.

## Prerequisites

| Platform | You need |
| --- | --- |
| Windows | [Git for Windows](https://git-scm.com/download/win) (includes Git Bash) and Docker Desktop, running |
| macOS / Linux | Git and Docker (or Podman), running |

## One-time setup

The hook file is already in this repository. Each developer only has to tell Git to use it.

The setup script in the [architecture repo](https://github.com/DFE-Digital/funding-ds-architecture/tree/main/onboarding/betterleaks) checks Docker, sets the Git config and runs a smoke test:

- **Windows (PowerShell):** run `powershell -NoProfile -ExecutionPolicy Bypass -File .\setup-betterleaks.ps1` from `onboarding/betterleaks/windows/`.
- **macOS / Linux:** run `./setup-betterleaks.sh` from `onboarding/betterleaks/unix/`.

Or set it up yourself. To turn it on for this repository only:

```sh
git config core.hooksPath .githooks
```

To turn it on for every repository on your machine:

```sh
git config --global core.hooksPath .githooks
```

The first commit after setup downloads the `ghcr.io/betterleaks/betterleaks:v1` image, which takes about 15 seconds. Later commits take a few seconds.

## Check that it works in this repository

The setup script's smoke test uses a temporary repository, so it does **not** prove that this repository's hook is active. Check it here instead. The test token is built when the command runs, so this document does not contain a secret-like string itself.

Git Bash, macOS or Linux:

```sh
git config --get core.hooksPath          # expect: .githooks
printf 'GITHUB_TOKEN=%s%s\n' ghp_ 0123456789abcdefghij0123456789ABCDEFGHIJ > secret-test.txt
git add secret-test.txt
git commit -m "secret scan test"         # expect: "leaks found: 1" and the commit is rejected
git reset -q secret-test.txt && rm secret-test.txt
```

Windows PowerShell:

```powershell
git config --get core.hooksPath          # expect: .githooks
"GITHUB_TOKEN=" + "ghp_" + "0123456789abcdefghij0123456789ABCDEFGHIJ" | Set-Content secret-test.txt
git add secret-test.txt
git commit -m "secret scan test"         # expect: "leaks found: 1" and the commit is rejected
git reset -q secret-test.txt; Remove-Item secret-test.txt
```

If the commit **succeeds**, scanning is not active. Undo it with `git reset --soft HEAD~1`, unstage and delete the test file, then work through the problems below.

## Common problems

- **Repositories without the hook are skipped silently.** With the global setting, `core.hooksPath=.githooks` is a relative path, so it applies to every repository you clone. A repository without an executable `.githooks/pre-commit` is not scanned, and Git does not warn you.
- **Another `core.hooksPath` setting takes priority.** A repository-level setting or other tooling, such as Husky, overrides the global one. To see which setting is in effect, run `git config --show-origin --get-all core.hooksPath`.
- **Docker must be running.** If it is not, the hook fails and blocks the commit with "docker is not running or is not accessible". Start Docker Desktop. Do not bypass the hook.
- **The first run needs network access to `ghcr.io`.** On the DfE network, a proxy or certificate problem can stop the image download. See the [technical new starter guide](https://github.com/DFE-Digital/funding-ds-architecture/blob/main/onboarding/technical-new-starter-guide.md).
- **Line endings must stay LF.** Git Bash cannot run the hook with CRLF line endings. `.gitattributes` enforces LF (`.githooks/* text eol=lf`). Do not edit the hook in an editor that converts it to CRLF.
- **The hook must be executable on macOS and Linux.** The hook should be stored as executable. If it is not, or if you recreate it, run `git update-index --chmod=+x .githooks/pre-commit`.
- **Only staged changes are scanned.** The hook does not scan existing history.
- **Commit from a terminal.** The hook needs `docker` on your `PATH`. If a GUI client, such as Visual Studio, cannot find Docker, commit from Git Bash or PowerShell. GUI clients have not been tested.

## False positives

First, confirm that the value really is not a secret. For example, it might be a placeholder, a test value or a public identifier. Then do one of the following:

- Add a `betterleaks:allow` comment on the same line, using the comment style of that file type. For example: `token = "..."  # betterleaks:allow`.
- Add the value's fingerprint to a `.betterleaksignore` file. See the [Betterleaks scanning guide](https://github.com/betterleaks/betterleaks/blob/main/docs/scanning.md#ignore-exact-secret-values).

Both changes go through normal pull request review. The standard hook does **not** currently apply a repository `.betterleaks.toml` file (custom rules and allowlists), so do not rely on one.
