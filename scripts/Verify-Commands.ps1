<#
.SYNOPSIS
    Runs every shell code block in a Markdown draft and reports which ones actually work.

.DESCRIPTION
    Extracts fenced code blocks tagged powershell/pwsh/ps1 or bash/sh/shell from a Markdown file,
    runs each one, and writes a Markdown report (PASS / FAIL / SKIP / BLOCKED / TIMEOUT).

    Blocks that would destroy data, publish something, or need a human (auth, pushes, volume wipes)
    are BLOCKED by a denylist unless the draft explicitly opts in. Blocks with <placeholders> are skipped.

    Per-block directives go in an HTML comment on the line(s) directly above the fence
    (invisible when the article is rendered):
        <!-- verify: skip -->                  never run this block
        <!-- verify: allow -->                 run even if it matches the denylist
        <!-- verify: expect-exit 51 -->        a non-zero exit code is the expected result
        <!-- verify: expect-output UP -->      output must match this regex
    Directives can be combined:  <!-- verify: allow expect-exit 1 -->

    PowerShell blocks run in Windows PowerShell 5.1 with $ErrorActionPreference = 'Stop'; the block's
    result is the last native command's exit code (5.1 cannot fail on earlier native commands).
    Bash blocks run in Git Bash with `set -e`, so any failing line fails the block.
    Environment variables and the current directory carry over from one block to the next within the
    same shell, so a tutorial's `cd` / `$env:X = ...` steps behave as they would in a reader's terminal.

.EXAMPLE
    .\scripts\Verify-Commands.ps1 -Path notes\content\01-server-and-ci.md -ListOnly
    Classify every block without running anything.

.EXAMPLE
    .\scripts\Verify-Commands.ps1 -Path draft.md -Sandbox -Stamp
    Run blocks inside a throwaway git worktree of HEAD, then stamp the draft if everything passed.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Path,
    [string]   $WorkingDirectory,
    [int]      $TimeoutSec = 120,
    [int[]]    $Only,
    [switch]   $ListOnly,
    [switch]   $Sandbox,
    [switch]   $Stamp,
    [string]   $ReportPath
)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'

$draft = (Resolve-Path $Path).Path
if (-not $ReportPath) {
    $ReportPath = [IO.Path]::ChangeExtension($draft, $null).TrimEnd('.') + '.verify-report.md'
}

$repoRoot = (& git -C (Split-Path $draft) rev-parse --show-toplevel 2>$null)
if (-not $WorkingDirectory) { $WorkingDirectory = if ($repoRoot) { $repoRoot } else { Split-Path $draft } }

$gitBash = 'C:\Program Files\Git\bin\bash.exe'

$langMap = @{
    powershell = 'powershell'; pwsh = 'powershell'; ps1 = 'powershell'; ps = 'powershell'
    bash = 'bash'; sh = 'bash'; shell = 'bash'; console = 'bash'
}

# Commands that destroy state, publish, cost money, or need a human. Opt in per block with <!-- verify: allow -->.
$denylist = @(
    @{ Re = 'docker\s+compose\b.*\bdown\b.*\s-v\b';           Why = 'deletes compose volumes (database)' }
    @{ Re = 'docker\s+(volume\s+rm|system\s+prune|rm\s+-f)';  Why = 'deletes Docker data' }
    @{ Re = '\bgit\s+(push|reset\s+--hard|clean\b|branch\s+-D)'; Why = 'rewrites or publishes git state' }
    @{ Re = '\bgh\s+\S+\s+(create|delete|merge|edit|set)\b'; Why = 'changes GitHub state' }
    @{ Re = '\brm\s+-[a-z]*r';                                Why = 'recursive delete' }
    @{ Re = 'Remove-Item\b.*-Recurse';                        Why = 'recursive delete' }
    @{ Re = '\bsonar\s+auth\s+(login|logout)';                Why = 'needs a human to authenticate' }
    @{ Re = '\bsonar\s+integrate\b';                          Why = 'rewrites agent/git hook config' }
    @{ Re = '\btailscale\s+(up|down|funnel)';                 Why = 'exposes or changes the network' }
    @{ Re = '\b(winget|choco|scoop)\s+(install|uninstall|upgrade)'; Why = 'installs software' }
    @{ Re = 'Read-Host|\bpause\b';                            Why = 'interactive' }
    @{ Re = '\b(shutdown|Restart-Computer|Stop-Computer)\b';  Why = 'restarts the machine' }
)

# ---------- parse ----------
$lines  = Get-Content -LiteralPath $draft -Encoding UTF8
$blocks = New-Object System.Collections.Generic.List[object]
$i = 0
while ($i -lt $lines.Count) {
    if ($lines[$i] -match '^\s*(```|~~~)\s*([\w+-]*)') {
        $fence = $Matches[1]; $lang = $Matches[2].ToLower(); $start = $i + 1
        $body = New-Object System.Collections.Generic.List[string]
        $i++
        while ($i -lt $lines.Count -and $lines[$i] -notmatch ('^\s*' + [regex]::Escape($fence) + '\s*$')) {
            $body.Add($lines[$i]); $i++
        }
        # directive: nearest non-blank line above the fence
        $directive = ''
        $j = $start - 2
        while ($j -ge 0 -and $lines[$j].Trim() -eq '') { $j-- }
        if ($j -ge 0 -and $lines[$j] -match '<!--\s*verify:\s*(.+?)\s*-->') { $directive = $Matches[1] }

        if ($langMap.ContainsKey($lang)) {
            $blocks.Add([pscustomobject]@{
                N = $blocks.Count + 1; Line = $start; Shell = $langMap[$lang]
                Code = ($body -join "`n"); Directive = $directive
                Status = ''; Exit = $null; Seconds = $null; Reason = ''; Output = ''
            })
        }
    }
    $i++
}

function Get-Directive($d, $key) {
    if ($d -match "\b$key\b(\s+(\S+))?") { if ($Matches[2]) { return $Matches[2] } return $true }
    return $null
}

# ---------- classify ----------
foreach ($b in $blocks) {
    if ($Only -and ($Only -notcontains $b.N)) { $b.Status = 'SKIP'; $b.Reason = 'not in -Only'; continue }
    if (Get-Directive $b.Directive 'skip')    { $b.Status = 'SKIP'; $b.Reason = 'verify: skip'; continue }
    if ($b.Code.Trim() -eq '')                { $b.Status = 'SKIP'; $b.Reason = 'empty block'; continue }
    if ($b.Code -match '<[A-Za-z][\w .-]*>')  { $b.Status = 'SKIP'; $b.Reason = "placeholder $($Matches[0])"; continue }
    if (-not (Get-Directive $b.Directive 'allow')) {
        foreach ($rule in $denylist) {
            if ($b.Code -match $rule.Re) { $b.Status = 'BLOCKED'; $b.Reason = $rule.Why; break }
        }
    }
    if (-not $b.Status) { $b.Status = 'READY' }
}

# ---------- run ----------
$tempDir  = Join-Path ([IO.Path]::GetTempPath()) ("verify-cmds-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $tempDir | Out-Null
$worktree = $null
# Blocks run as separate processes; these files carry env vars and the current directory from one
# block to the next (one file per shell), the way a reader's terminal would.
$psState = Join-Path $tempDir 'state.ps1'
$shState = Join-Path $tempDir 'state.sh'

try {
    if (-not $ListOnly -and $Sandbox) {
        if (-not $repoRoot) { throw '-Sandbox needs the draft to live in a git repo.' }
        $worktree = Join-Path $tempDir 'worktree'
        & git -C $repoRoot worktree add --detach --quiet $worktree HEAD
        if ($LASTEXITCODE) { throw 'git worktree add failed' }
        $WorkingDirectory = $worktree
    }

    foreach ($b in $blocks | Where-Object Status -eq 'READY') {
        if ($ListOnly) { continue }

        if ($b.Shell -eq 'powershell') {
            $file = Join-Path $tempDir "block$($b.N).ps1"
            # Load env vars + location left by earlier PowerShell blocks, run the block, save state again.
            $wrapped = "`$ErrorActionPreference = 'Stop'`ntrap { Write-Output `"ERROR: `$_`"; exit 1 }`n" +
                       "if (Test-Path '$psState') { . '$psState' }`n" +
                       $b.Code + "`n`$__rc = `$LASTEXITCODE`n" +
                       "`$__s = @(Get-ChildItem env: | ForEach-Object { `"[Environment]::SetEnvironmentVariable('`$(`$_.Name -replace `"'`",`"''`")', '`$(`$_.Value -replace `"'`",`"''`")')`" })`n" +
                       "`$__s += `"Set-Location -LiteralPath '`$((Get-Location).Path -replace `"'`",`"''`")'`"`n" +
                       "[IO.File]::WriteAllLines('$psState', `$__s)`n" +
                       "if (`$__rc) { exit `$__rc }`nexit 0`n"
            [IO.File]::WriteAllText($file, $wrapped, (New-Object Text.UTF8Encoding $true))
            $exe = 'powershell.exe'
            $argList = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$file`""
        } else {
            if (-not (Test-Path $gitBash)) { $b.Status = 'SKIP'; $b.Reason = 'Git Bash not found'; continue }
            $file = Join-Path $tempDir "block$($b.N).sh"
            $st = $shState.Replace('\', '/')
            $script = "[ -f '$st' ] && . '$st'`nset -e`n" + $b.Code + "`n" +
                      "{ export -p; printf 'cd %q\n' `"`$PWD`"; } > '$st'`n"
            [IO.File]::WriteAllText($file, $script.Replace("`r`n", "`n"), (New-Object Text.UTF8Encoding $false))
            $exe = $gitBash
            $argList = "`"$($file.Replace('\','/'))`""
        }

        $out = "$file.out"; $err = "$file.err"
        $sw  = [Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process -FilePath $exe -ArgumentList $argList -WorkingDirectory $WorkingDirectory `
             -RedirectStandardOutput $out -RedirectStandardError $err -NoNewWindow -PassThru
        $null = $p.Handle   # cache the handle so ExitCode is populated after exit
        $finished = $p.WaitForExit($TimeoutSec * 1000)
        $sw.Stop()
        $b.Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1)

        if (-not $finished) {
            & taskkill /PID $p.Id /T /F 2>$null | Out-Null
            $b.Status = 'TIMEOUT'; $b.Reason = "exceeded $TimeoutSec s"
        }
        $p.WaitForExit()
        $text = ((Get-Content $out -Raw -Encoding UTF8 -ErrorAction SilentlyContinue) +
                 (Get-Content $err -Raw -Encoding UTF8 -ErrorAction SilentlyContinue))
        $b.Output = if ($text) { $text.TrimEnd() } else { '' }
        if ($b.Status -eq 'TIMEOUT') { continue }

        $b.Exit = $p.ExitCode
        $expectExit   = Get-Directive $b.Directive 'expect-exit'
        $expectOutput = Get-Directive $b.Directive 'expect-output'
        $wantExit = if ($expectExit -and $expectExit -ne $true) { [int]$expectExit } else { 0 }

        if ($b.Exit -ne $wantExit) {
            $b.Status = 'FAIL'; $b.Reason = "exit $($b.Exit), expected $wantExit"
        } elseif ($expectOutput -and $expectOutput -ne $true -and $b.Output -notmatch $expectOutput) {
            $b.Status = 'FAIL'; $b.Reason = "output did not match /$expectOutput/"
        } else {
            $b.Status = 'PASS'
        }
    }
}
finally {
    if ($worktree) { & git -C $repoRoot worktree remove --force $worktree 2>$null | Out-Null }
    Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
}

# ---------- report ----------
$counts = $blocks | Group-Object Status | ForEach-Object { "$($_.Count) $($_.Name)" }
$summary = if ($counts) { $counts -join ', ' } else { 'no runnable blocks found' }
$relDraft = if ($repoRoot) { $draft.Substring($repoRoot.Length + 1) } else { $draft }

$md = New-Object System.Text.StringBuilder
[void]$md.AppendLine("# Command verification: $relDraft")
[void]$md.AppendLine('')
[void]$md.AppendLine("Run $(Get-Date -Format 'yyyy-MM-dd HH:mm') in ``$WorkingDirectory``$(if ($Sandbox) { ' (sandbox worktree of HEAD)' }). Result: **$summary**.")
[void]$md.AppendLine('')
[void]$md.AppendLine('| # | Line | Shell | Status | Exit | Secs | First line | Note |')
[void]$md.AppendLine('|---|---|---|---|---|---|---|---|')
foreach ($b in $blocks) {
    $first = ($b.Code -split "`n" | Where-Object { $_.Trim() -and $_.Trim() -notmatch '^#' } | Select-Object -First 1)
    if (-not $first) { $first = '' }
    $first = $first.Trim().Replace('|', '\|'); if ($first.Length -gt 60) { $first = $first.Substring(0, 57) + '...' }
    [void]$md.AppendLine("| $($b.N) | $($b.Line) | $($b.Shell) | $($b.Status) | $($b.Exit) | $($b.Seconds) | ``$first`` | $($b.Reason.Replace('|','\|')) |")
}
foreach ($b in $blocks | Where-Object { $_.Status -in 'FAIL', 'TIMEOUT' }) {
    [void]$md.AppendLine('')
    [void]$md.AppendLine("## Block $($b.N) (line $($b.Line)): $($b.Status)")
    [void]$md.AppendLine('')
    [void]$md.AppendLine('```text')
    [void]$md.AppendLine((($b.Output -split "`n") | Select-Object -Last 20) -join "`n")
    [void]$md.AppendLine('```')
}
[IO.File]::WriteAllText($ReportPath, $md.ToString(), (New-Object Text.UTF8Encoding $false))

# ---------- console ----------
$blocks | Format-Table N, Line, Shell, Status, Exit, Seconds, Reason -AutoSize | Out-String | Write-Host
Write-Host "Report: $ReportPath"

$failed = @($blocks | Where-Object { $_.Status -in 'FAIL', 'TIMEOUT' }).Count
$passed = @($blocks | Where-Object Status -eq 'PASS').Count

# ---------- stamp ----------
if ($Stamp -and -not $ListOnly) {
    if ($failed -gt 0) {
        Write-Warning 'Not stamping: some blocks failed.'
    } else {
        $sonarVer = ''
        try { $sonarVer = (& sonar --version 2>$null | Select-Object -Last 1) } catch { }
        $marker = '<!-- verify-commands-stamp -->'
        $line = "$marker _Commands verified $(Get-Date -Format 'yyyy-MM-dd'): $passed passed, " +
                "$(@($blocks | Where-Object { $_.Status -in 'SKIP','BLOCKED' }).Count) skipped or run by hand" +
                $(if ($sonarVer) { "; sonar CLI $sonarVer" } else { '' }) + '._'
        $kept = @($lines | Where-Object { $_ -notmatch [regex]::Escape($marker) })
        while ($kept.Count -and $kept[-1].Trim() -eq '') { $kept = $kept[0..($kept.Count - 2)] }
        [IO.File]::WriteAllText($draft, (($kept + '' + $line) -join "`r`n") + "`r`n", (New-Object Text.UTF8Encoding $false))
        Write-Host "Stamped $relDraft"
    }
}

if ($failed -gt 0) { exit 1 } else { exit 0 }
