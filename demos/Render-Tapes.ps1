<#
.SYNOPSIS
    Renders VHS tapes (demos/tapes/*.tape) to GIF/MP4 in demos/out/, inside Docker.

.DESCRIPTION
    Builds the sonar-vhs image (VHS + SonarQube CLI) if it is missing, then runs each tape with the repo
    mounted at /vhs. SONARQUBE_CLI_TOKEN and SONARQUBE_CLI_ORG are forwarded BY NAME from your shell
    (docker -e NAME with no value), so the token never appears on a command line or in a file.

.EXAMPLE
    .\demos\Render-Tapes.ps1 smoke
.EXAMPLE
    $env:SONARQUBE_CLI_ORG = 'excgunnar'
    $env:SONARQUBE_CLI_TOKEN = Read-Host 'SonarQube Cloud user token'   # paste; not saved anywhere
    .\demos\Render-Tapes.ps1 secrets-scan
#>
param(
    [string[]] $Tape = @(),
    [switch]   $Rebuild
)
# 'Continue', not 'Stop': docker writes progress to stderr, which Windows PowerShell 5.1 would turn into
# a terminating error. Failures are caught with $LASTEXITCODE instead.
$ErrorActionPreference = 'Continue'
$repo = (Resolve-Path "$PSScriptRoot\..").Path

if ($Rebuild -or -not (docker image ls -q sonar-vhs)) {
    docker build -t sonar-vhs "$repo\demos\vhs"
    if ($LASTEXITCODE) { throw 'docker build failed' }
}

if (-not $Tape) { $Tape = Get-ChildItem "$repo\demos\tapes\*.tape" | ForEach-Object BaseName }
New-Item -ItemType Directory -Force "$repo\demos\out" | Out-Null

foreach ($t in $Tape) {
    Write-Host "Rendering $t ..."
    docker run --rm -v "${repo}:/vhs" -w /vhs -e SONARQUBE_CLI_TOKEN -e SONARQUBE_CLI_ORG sonar-vhs "demos/tapes/$t.tape"
    if ($LASTEXITCODE) { throw "vhs failed on $t" }
}
Get-ChildItem "$repo\demos\out" | Select-Object Name, Length, LastWriteTime
