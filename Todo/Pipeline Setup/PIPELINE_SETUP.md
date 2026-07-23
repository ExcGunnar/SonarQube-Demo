# Pipeline Setup — GitHub Actions + SonarQube Server + SonarCloud

> # ⛔ DO NOT RUN ANY OF THIS YET
>
> This document is **reference only**. We will work through it together, step by step, in a
> dedicated pipeline session. **Nothing here should be executed now.** Do not commit a
> workflow file, do not deploy SonarQube, do not run a scan until that session.
>
> It is written for someone setting up a CI pipeline for the first time — every step is spelled out.

---

## 0. Big picture (what we're building and why)

We have a deliberately-flawed .NET 9 API (`src/SonarDemo.Api`) with intentional vulnerabilities,
security hotspots, code smells, and low test coverage (~27%). The point of the pipeline is to make
those flaws **stop a merge**:

```
 ┌─────────┐   ┌────────┐   ┌───────────────┐   ┌──────────────┐
 │  build  │──▶│  test  │──▶│  sonar-server │──▶│  sonar-cloud │
 │ compile │   │ +cover │   │ self-hosted   │   │ SonarCloud   │
 └─────────┘   └────────┘   └───────────────┘   └──────────────┘
                                   │                    │
                                   └─── Quality Gate ───┘
                                   (workflow goes RED if the
                                    Sonar Way gate fails)
```

- **build** – does it compile?
- **test** – do the unit tests pass, and produce a coverage report Sonar can read?
- **sonar-server** – scan against our own **self-hosted SonarQube Server** (we deploy this as part
  of the demo).
- **sonar-cloud** – scan against **SonarCloud** (the SaaS version) so we can show both.
- The **Quality Gate** is the payoff: with our seeded issues + 27% coverage, the "Sonar Way" gate
  fails, and `sonar.qualitygate.wait=true` makes the workflow **block** on it.

We build this in stages so you can see each piece work before wiring in the next. **Get `build` and
`test` green first, then add Sonar.**

---

## 1. Prerequisites (gather these before the session)

1. **This GitHub repo.** The repo is already on GitHub — no extra setup needed.
2. **GitHub-hosted runners.** GitHub provides runners for public repos (free) and private repos
   (with included minutes on your plan). No runner installation required.
3. **The .NET 9 SDK in CI.** We use the `actions/setup-dotnet` action to install it on the runner.
4. **Java in the Sonar steps.** The Sonar scanner needs a JRE. We use `actions/setup-java` to
   install it on the runner.
5. **Docker (for self-hosted SonarQube only).** You need Docker Desktop on your local machine to
   run SonarQube Server via Docker Compose. If you only want SonarCloud (the SaaS version), skip
   Docker entirely.
6. **Tokens** (created later, in their respective steps): a SonarQube Server token and a SonarCloud
   token. Don't create these yet.

You do **not** need to install SonarScanner locally. Everything runs inside the GitHub Actions
workflow.

---

## 2. Deploy SonarQube Server (self-hosted) — *manual, do later*

This is the "deploy a Sonar server" part of the demo. Easiest path is Docker Compose on your machine
or a small VM. **Skip this entire section if you only want SonarCloud.**

> ⛔ Do this in the session, not now.

### 2.1 Create `docker-compose.sonarqube.yml` (keep it OUTSIDE the repo, or in a `deploy/` folder we `.gitignore`)

```yaml
services:
  sonarqube:
    image: sonarqube:community          # Community Edition (free)
    depends_on: [db]
    ports:
      - "9000:9000"                       # web UI at http://localhost:9000
    environment:
      SONAR_JDBC_URL: jdbc:postgresql://db:5432/sonar
      SONAR_JDBC_USERNAME: sonar
      SONAR_JDBC_PASSWORD: sonar
    volumes:
      - sonarqube_data:/opt/sonarqube/data
      - sonarqube_extensions:/opt/sonarqube/extensions
      - sonarqube_logs:/opt/sonarqube/logs

  db:
    image: postgres:16
    environment:
      POSTGRES_USER: sonar
      POSTGRES_PASSWORD: sonar
      POSTGRES_DB: sonar
    volumes:
      - postgresql_data:/var/lib/postgresql/data

volumes:
  sonarqube_data:
  sonarqube_extensions:
  sonarqube_logs:
  postgresql_data:
```

### 2.2 Start it and wait

```bash
docker compose -f docker-compose.sonarqube.yml up -d
# wait ~1-2 min for startup
```

> **Common gotcha:** SonarQube needs the host setting `vm.max_map_count=524288`. On Linux/WSL2:
> `sudo sysctl -w vm.max_map_count=524288`. On Docker Desktop (Windows/Mac) this is usually already
> fine; if the container keeps restarting, this is the first thing to check in the logs.

### 2.3 First login & create the project + token

1. Browse to **http://localhost:9000**. Log in with `admin` / `admin`; it forces a password change.
2. **Create project manually** → project key `sonardemo-server`, name `SonarDemo (Server)`.
3. Choose analysis method **"With GitHub Actions"** (or "Locally" — either way you get to a token
   screen).
4. **Generate a project analysis token.** Copy it — this is `SONAR_TOKEN_SERVER`. You won't see it
   again.
5. Note the server URL the GitHub runner can reach. `localhost` won't work from a GitHub-hosted
   runner — you'll need a tunnel (e.g. ngrok, Tailscale) or a publicly reachable VM. We'll sort
   this out live.

### 2.4 Store the token in GitHub (as a secret)

GitHub repo → **Settings → Secrets and variables → Actions → New repository secret**:
- Name `SONAR_TOKEN_SERVER`, Value = the token.
- Add `SONAR_HOST_URL_SERVER` = the reachable server URL (e.g. `http://<your-public-ip>:9000`).

---

## 3. SonarCloud (SaaS) — *manual, do later*

> ⛔ Do this in the session, not now.

1. Go to **https://sonarcloud.io** and sign in **with your GitHub account** (so it can see your
   repos).
2. **Create an organization** (or use an existing one). Note the **organization key** (e.g.
   `gunnarhumphrey`).
3. **Analyze new project** → pick this repo → project key e.g. `gunnarhumphrey_sonardemo`. Turn OFF
   "Automatic Analysis" (we want CI-based analysis so the workflow controls the gate).
4. **My Account → Security → Generate Token.** Copy it — this is `SONAR_TOKEN_CLOUD`.
5. In GitHub → Settings → Secrets and variables → Actions, add:
   - `SONAR_TOKEN_CLOUD` = the token.
   - (Host URL for cloud is always `https://sonarcloud.io` — hard-coded in the workflow.)

Keep the two project keys and the org key handy; you'll paste them into the workflow below.

---

## 4. `.github/workflows/sonar.yml` — *documented, NOT committed yet*

> ⛔ Do not add this file to the repo until the session. When we do, it goes at
> `.github/workflows/sonar.yml`.

This uses the .NET SonarScanner (`dotnet-sonarscanner`), the standard tool for MSBuild/.NET projects.
The three-part **begin → build/test → end** dance is required so the scanner can observe the build
and import the coverage report.

```yaml
name: Build, Test & SonarQube

on:
  push:
    branches: [main]
  pull_request:
    branches: [main]

jobs:
  # ---------- JOB 1: build ----------
  build:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4

      - name: Setup .NET 9
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: "9.0.x"

      - name: Restore
        run: dotnet restore SonarDemo.sln

      - name: Build
        run: dotnet build SonarDemo.sln --no-restore -c Release

      - name: Upload build artifacts
        uses: actions/upload-artifact@v4
        with:
          name: build-output
          path: |
            **/bin/
            **/obj/
          retention-days: 1

  # ---------- JOB 2: test + coverage ----------
  test:
    runs-on: ubuntu-latest
    needs: build
    steps:
      - uses: actions/checkout@v4

      - name: Setup .NET 9
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: "9.0.x"

      - name: Test with coverage
        run: |
          dotnet test SonarDemo.sln -c Release \
            --collect:"XPlat Code Coverage" \
            --results-directory ./coverage \
            --logger "junit;LogFilePath=./coverage/junit.xml"

      - name: Copy coverage to predictable path
        run: find ./coverage -name 'coverage.cobertura.xml' -exec cp {} ./coverage/coverage.cobertura.xml \;

      - name: Upload coverage artifacts
        uses: actions/upload-artifact@v4
        with:
          name: coverage
          path: ./coverage/
          retention-days: 1

  # ---------- JOB 3: scan against self-hosted SonarQube Server ----------
  sonar-server:
    runs-on: ubuntu-latest
    needs: test
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0    # full history needed for accurate blame/new-code detection

      - name: Setup .NET 9
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: "9.0.x"

      - name: Setup Java 17 (required by SonarScanner)
        uses: actions/setup-java@v4
        with:
          distribution: "temurin"
          java-version: "17"

      - name: Install SonarScanner
        run: dotnet tool install --global dotnet-sonarscanner

      - name: Download coverage
        uses: actions/download-artifact@v4
        with:
          name: coverage
          path: ./coverage

      - name: SonarScanner begin
        run: |
          dotnet sonarscanner begin \
            /k:"sonardemo-server" \
            /d:sonar.host.url="${{ secrets.SONAR_HOST_URL_SERVER }}" \
            /d:sonar.token="${{ secrets.SONAR_TOKEN_SERVER }}" \
            /d:sonar.cs.opencover.reportsPaths="coverage/**/coverage.opencover.xml" \
            /d:sonar.cs.vscoveragexml.reportsPaths="coverage/**/coverage.cobertura.xml" \
            /d:sonar.qualitygate.wait=true

      - name: Build (scanner must observe the build)
        run: dotnet build SonarDemo.sln -c Release

      - name: SonarScanner end
        run: dotnet sonarscanner end /d:sonar.token="${{ secrets.SONAR_TOKEN_SERVER }}"

  # ---------- JOB 4: scan against SonarCloud ----------
  sonar-cloud:
    runs-on: ubuntu-latest
    needs: test
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0

      - name: Setup .NET 9
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: "9.0.x"

      - name: Setup Java 17 (required by SonarScanner)
        uses: actions/setup-java@v4
        with:
          distribution: "temurin"
          java-version: "17"

      - name: Install SonarScanner
        run: dotnet tool install --global dotnet-sonarscanner

      - name: Download coverage
        uses: actions/download-artifact@v4
        with:
          name: coverage
          path: ./coverage

      - name: SonarScanner begin
        run: |
          dotnet sonarscanner begin \
            /k:"gunnarhumphrey_sonardemo" \
            /o:"gunnarhumphrey" \
            /d:sonar.host.url="https://sonarcloud.io" \
            /d:sonar.token="${{ secrets.SONAR_TOKEN_CLOUD }}" \
            /d:sonar.cs.opencover.reportsPaths="coverage/**/coverage.opencover.xml" \
            /d:sonar.cs.vscoveragexml.reportsPaths="coverage/**/coverage.cobertura.xml" \
            /d:sonar.qualitygate.wait=true

      - name: Build (scanner must observe the build)
        run: dotnet build SonarDemo.sln -c Release

      - name: SonarScanner end
        run: dotnet sonarscanner end /d:sonar.token="${{ secrets.SONAR_TOKEN_CLOUD }}"
```

### Notes / things we'll tune together
- **Coverage format:** Sonar reads **OpenCover** or Cobertura XML for C#, not the raw `.coverage`.
  `coverlet.collector` (already in the test project) can emit either. If Cobertura import is fussy,
  we switch coverlet to `Format=opencover` via a runsettings file or
  `-p:CoverletOutputFormat=opencover`. We'll confirm the exact `reportsPaths` glob against what the
  `test` job actually produced — this is the #1 thing beginners get slightly wrong, so we verify it
  by looking at the job artifacts.
- **Why build twice in the sonar jobs?** The scanner must wrap the build (`begin` → `build` → `end`)
  to map issues to source and pull in the integration data. The `build`/`test` jobs earlier are
  for fast feedback and the coverage report.
- **`sonar.qualitygate.wait=true`** is the switch that makes CI **wait for and honor** the gate. With
  it, our seeded vulnerabilities + 27% coverage turn the workflow **red**. Remove it and the scan
  still uploads but the workflow stays green — good for showing "analysis without enforcement" first,
  then turning enforcement on.
- **You can start with just `build` + `test`.** Comment out the two sonar jobs for your very first
  workflow run so you get a green check, *then* add Sonar. Walk before running.
- **Self-hosted SonarQube + GitHub-hosted runners:** The runner can't reach `localhost:9000` on your
  machine. Options: expose SonarQube via a tunnel (ngrok/Tailscale), deploy it to a cloud VM with a
  public IP, or use a self-hosted GitHub runner on the same network. We'll figure this out live.

---

## 5. Quality Gate — where the workflow goes red

1. In each Sonar UI (Server and Cloud), the default gate is **"Sonar Way"**. Key conditions on
   **new code**: coverage ≥ 80%, 0 new bugs/vulnerabilities above a threshold, security hotspots
   reviewed, duplication under a limit.
2. Our project fails on **coverage (27% < 80%)** and on the **seeded vulnerabilities / hotspots**.
3. Because `sonar.qualitygate.wait=true`, the `sonar-server` / `sonar-cloud` job **fails**, so the
   whole workflow is **red** — this is the moment that demonstrates a gate blocking a merge.
4. **New Code vs Overall:** Sonar Way judges **new code** by default. For a brand-new repo the first
   scan may treat everything as "new," which is what we want. If a later scan shows the gate passing
   because there's "no new code," set the New Code definition to "Previous version" or a reference
   branch in Project Settings → New Code. We'll check this live.

---

## 6. First run — step by step (during the session)

1. Push the branch **without** the workflow file first (already the case) → no pipeline yet.
2. Add `.github/workflows/sonar.yml` with **only** `build` and `test` jobs → push → watch it go
   **green** in GitHub → Actions tab. Fix any restore/test issues here where it's simple.
3. Open the `test` job's **artifacts**, find the actual coverage file path, and correct the
   `reportsPaths` glob in the workflow to match.
4. Deploy SonarQube Server (Section 2), add its secrets, uncomment the **`sonar-server`** job →
   push → watch the scan run and the **gate fail** → open the SonarQube UI and tour the
   Issues / Security Hotspots / Coverage tabs.
5. Set up SonarCloud (Section 3), uncomment **`sonar-cloud`** → push → show the same failing gate in
   the SaaS UI.
6. **The remediation story:** optionally fix one issue (e.g. parameterize the SQL) or add a couple of
   tests, push, and watch that specific finding clear / coverage tick up — showing the gate as a
   feedback loop, not just a wall.

---

## 7. Quick reference — secrets you'll create

| Secret | Where | Purpose |
|---|---|---|
| `SONAR_TOKEN_SERVER` | GitHub repo secrets | Auth to self-hosted SonarQube |
| `SONAR_HOST_URL_SERVER` | GitHub repo secrets | URL of your SonarQube server |
| `SONAR_TOKEN_CLOUD` | GitHub repo secrets | Auth to SonarCloud |
| (org key `gunnarhumphrey`) | hard-coded in workflow | SonarCloud organization |
| (project keys) | hard-coded in workflow | `sonardemo-server`, `gunnarhumphrey_sonardemo` |

> Replace the example org/project keys above with your real ones when we set them up. They are
> placeholders based on your GitHub handle, not confirmed values.
