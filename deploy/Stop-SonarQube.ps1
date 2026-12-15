<#
.SYNOPSIS
  Stops the local SonarQube stack and closes any Tailscale Funnel. Data volumes are kept.
#>
Set-Location $PSScriptRoot

Write-Host "Resetting Tailscale Funnel (safe to run even if it was never enabled)..."
tailscale funnel reset 2>$null

Write-Host "Stopping SonarQube stack (volumes kept)..."
docker compose -f docker-compose.sonarqube.yml down

Write-Host "Done."
