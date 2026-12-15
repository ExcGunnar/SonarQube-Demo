# Pipeline: GitHub Actions + SonarQube Server + SonarQube Cloud

How this repo's CI works and how to reproduce it. The source of truth is
[`.github/workflows/sonar.yml`](../.github/workflows/sonar.yml), which is commented line by line.
This page explains the shape of the pipeline and the setup around it.

## What it does

The app (`src/SonarDemo.Api`) is a .NET 9 API with **deliberately seeded** vulnerabilities, hotspots,
bugs, code smells and low test coverage. Each seeded line is tagged `// SONAR-DEMO:`. The pipeline
scans it on two Sonar products and **fails when the quality gate fails**.

```
 ┌─────────┐   ┌──────────────┐   ┌────────────────────────────┐
 │  build  │──▶│ test + cover │──▶│ sonar-server  (self-hosted) │
 └─────────┘   └──────────────┘ │ └────────────────────────────┘
                                │ ┌────────────────────────────┐
                                └▶│ sonar-cloud   (SaaS)        │
                                  └────────────────────────────┘
```

| Job | Purpose |
|---|---|
| `build` | Fast compile check. |
| `test` | Runs the xUnit tests with `coverlet` and emits **OpenCover** XML, which Sonar imports. JUnit XML comes from `JunitXml.TestLogger`. Both are uploaded as the `coverage` artifact. |
| `sonar-server` | Scans against a **self-hosted SonarQube Community Build** (`deploy/`). |
| `sonar-cloud` | Scans against **SonarQube Cloud**, org `excgunnar`, project `ExcGunnar_SonarQube-Demo`. |

The two Sonar jobs both `need: test` and run **in parallel**. They are intentionally near-identical
so you can compare them side by side. The differences are the host URL, the token, and Cloud's `/o:` org key.

Each Sonar job runs `dotnet sonarscanner begin` → `dotnet build` → `dotnet sonarscanner end`. The
scanner has to observe a build, which is why the Sonar jobs rebuild. With `sonar.qualitygate.wait=true`,
`end` waits for the quality gate and exits non-zero if it fails, which turns the job red.

## Setup

### 1. Self-hosted SonarQube Server (Community Build)

```powershell
./deploy/Start-SonarQube.ps1            # Docker Compose: SonarQube + Postgres on http://localhost:9000
```

1. Log in as `admin` / `admin`. You're forced to change the password.
2. **Create project manually**. Use key `sonardemo-server` and name `SonarDemo (Server)`.
3. Generate a **project analysis token**.
4. Add GitHub repo secrets (**Settings → Secrets and variables → Actions**):
   - `SONAR_TOKEN_SERVER` – the token
   - `SONAR_HOST_URL_SERVER` – a URL that **GitHub-hosted runners can reach**. `localhost` won't work.

**Reaching a local server from GitHub runners.** `./deploy/Start-SonarQube.ps1 -Funnel` publishes port
9000 with Tailscale Funnel, and the Funnel URL becomes `SONAR_HOST_URL_SERVER`. This puts the login page
on the public internet, so change the admin password first. Run `./deploy/Stop-SonarQube.ps1` afterwards,
which also closes the funnel. The alternatives are a self-hosted runner or a cloud VM.

**Image version.** The image is pinned in `deploy/docker-compose.sonarqube.yml`, so `up -d` never
upgrades silently. To upgrade, first back up the database:

```powershell
docker compose -f deploy/docker-compose.sonarqube.yml exec db pg_dump -U sonar sonar > sonar-backup.sql
```

Then bump the tag and run `up -d`. Community Build 26.10 and earlier trust the compromised eMudhra CAs,
so move to 26.11 or later.

### 2. SonarQube Cloud

1. Sign in at https://sonarcloud.io **with GitHub**, then import the repo into org `excgunnar`.
2. **Turn off Automatic Analysis**. CI-based analysis is required for C# coverage and for the gate in CI.
3. Generate a token under **My Account → Security** and add it as the `SONAR_TOKEN_CLOUD` repo secret.
   The host is always `https://sonarcloud.io`.

## The quality gate

Both servers use the default **Sonar way** gate, which applies to **new code**. It requires at least 80%
coverage, no new issues above the thresholds, reviewed hotspots and limited duplication. The seeded issues
and ~27% coverage make it fail on purpose.

If a later scan "passes" only because there is no new code, change **Project Settings → New Code**.

## Free-tier limits to know

- **Community Build** analyzes the **main branch only**. It has no branch or PR analysis and no PR
  decoration, so the `sonar-server` job on a pull request can't do real PR analysis.
- **SonarQube Cloud Free**, on this public repo, gives PR analysis for PRs targeting `main`, with a check
  run and inline annotations.

## Secrets reference

| Secret | Used by | Purpose |
|---|---|---|
| `SONAR_TOKEN_SERVER` | `sonar-server` | Analysis token for the self-hosted server |
| `SONAR_HOST_URL_SERVER` | `sonar-server` | Reachable URL of the self-hosted server |
| `SONAR_TOKEN_CLOUD` | `sonar-cloud` | SonarQube Cloud token |
