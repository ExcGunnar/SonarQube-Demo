<#
.SYNOPSIS
  Starts the local SonarQube Community Build + Postgres stack.
.PARAMETER Funnel
  Also publish port 9000 to the internet with Tailscale Funnel, so GitHub-hosted runners can reach
  the server (needed only for the `sonar-server` CI job). This exposes the SonarQube login page
  publicly until you run Stop-SonarQube.ps1. Change the admin password from the default first.
.EXAMPLE
  ./deploy/Start-SonarQube.ps1            # local only
  ./deploy/Start-SonarQube.ps1 -Funnel    # local + public via Tailscale Funnel
#>
param([switch]$Funnel)

Set-Location $PSScriptRoot

Write-Host "Starting SonarQube stack..."
docker compose -f docker-compose.sonarqube.yml up -d

Write-Host "Waiting for SonarQube to report UP..."
for ($i = 0; $i -lt 60; $i++) {
    try {
        $status = (Invoke-RestMethod -Uri "http://localhost:9000/api/system/status" -TimeoutSec 5).status
        if ($status -eq "UP") { break }
    } catch { }
    Start-Sleep -Seconds 5
}
Write-Host "SonarQube status: $status (http://localhost:9000)"

if ($Funnel) {
    Write-Host "Bringing up Tailscale..."
    tailscale up
    Write-Host "Enabling Tailscale Funnel on port 9000 (background)..."
    tailscale funnel --bg 9000
    tailscale funnel status
    Write-Warning "SonarQube is now PUBLIC on the URL above. Run Stop-SonarQube.ps1 when done."
}
