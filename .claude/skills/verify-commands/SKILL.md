---
name: verify-commands
description: Run every shell command block in a Markdown tutorial or article draft and report which ones actually work, before publishing or filming. Use when the user asks to verify, test, or check the commands in a draft, guide, blueprint, or README.
---

# Verify the commands in a draft

The script `scripts/Verify-Commands.ps1` does the running. Your job is to drive it, then explain the results. Don't edit the draft until the user agrees.

## Steps

1. **Classify first, without running anything.**

   ```
   powershell -NoProfile -File scripts/Verify-Commands.ps1 -Path <draft.md> -ListOnly
   ```

   Show the user the table. Point out any BLOCKED blocks: these are destructive commands or ones that need a human, such as `sonar auth login` or `docker compose down -v`. Never add `<!-- verify: allow -->` to a block on your own initiative. That is the user's call.

2. **Run the blocks.**
   - Prefer `-Sandbox`. It runs every block in a throwaway git worktree of HEAD, so stray files don't land in the real checkout.
   - Drop `-Sandbox` only when the draft depends on uncommitted files.
   - Use `-Only 3,5` to re-run specific blocks after a fix.

   ```
   powershell -NoProfile -File scripts/Verify-Commands.ps1 -Path <draft.md> -Sandbox
   ```

3. **Read the report** written next to the draft (`<draft>.verify-report.md`). For each FAIL or TIMEOUT:
   - Quote the relevant output lines.
   - Diagnose the cause. Typical causes:
     - a wrong flag or subcommand, which is the classic AI-invented command
     - a missing prerequisite step earlier in the draft
     - a service that isn't running, such as Docker or SonarQube
     - a wrong path or version
   - Check the command against real help output (`<tool> --help`) or the official docs before proposing a fix. Don't guess.
   - Propose a fix to the draft text and say why.

4. **After the user approves the fixes**, re-run the failed blocks with `-Only`. When everything passes, run once more with `-Stamp`. This appends a dated "Commands verified" footer to the draft.

## Directives the user can put above a fence

They are HTML comments, so readers never see them:

- `<!-- verify: skip -->` never runs the block.
- `<!-- verify: allow -->` overrides the denylist. Only the user adds this.
- `<!-- verify: expect-exit 51 -->` sets the expected non-zero exit code. For example, `sonar analyze secrets` exits 51 when it finds a secret.
- `<!-- verify: expect-output UP -->` sets a regex the block's output must match.

## Limits to tell the user about

- A PowerShell block passes or fails on the exit code of its **last** native command. In Windows PowerShell 5.1, an earlier native command can fail and the block still passes.
- Bash blocks run in Git Bash with `set -e`, so any failing line fails the whole block.
- A PASS means the command ran. It does not prove the prose around it is correct. Accuracy of claims is a separate review.
