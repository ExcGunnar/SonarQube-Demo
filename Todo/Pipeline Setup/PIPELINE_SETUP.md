# Pipeline Setup — GitLab CI/CD + SonarQube Server + SonarCloud

> # ⛔ DO NOT RUN ANY OF THIS YET
>
> This document is **reference only**. We will work through it together, step by step, in a
> dedicated pipeline session. **Nothing here should be executed now.** Do not commit a
> `.gitlab-ci.yml`, do not deploy SonarQube, do not run a scan until that session.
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
                                   (pipeline goes RED if the
                                    Sonar Way gate fails)
```

- **build** – does it compile?
- **test** – do the unit tests pass, and produce a coverage report Sonar can read?
- **sonar-server** – scan against our own **self-hosted SonarQube Server** (we deploy this as part
  of the demo).
- **sonar-cloud** – scan against **SonarCloud** (the SaaS version) so we can show both.
- The **Quality Gate** is the payoff: with our seeded issues + 27% coverage, the "Sonar Way" gate
  fails, and `sonar.qualitygate.wait=true` makes the pipeline **block** on it.

We build this in stages so you can see each piece work before wiring in the next. **Get `build` and
`test` green first, then add Sonar.**

---

## 1. Prerequisites (gather these before the session)

1. **A GitLab project.** Either gitlab.com (SaaS, easiest) or a self-managed GitLab. Push this repo
   to it: `git remote add origin <url>` then `git push -u origin main`. (We'll do the first commit
   together — nothing is committed yet.)
2. **A GitLab Runner.** On gitlab.com, shared runners are already available — you likely need to do
   nothing. On self-managed GitLab, confirm a runner with the **Docker executor** is registered
   (Settings → CI/CD → Runners shows a green dot).
3. **The .NET 9 SDK in CI.** We won't install .NET on the runner by hand — the pipeline uses the
   official `mcr.microsoft.com/dotnet/sdk:9.0` container image, which already has it.
4. **Java in the Sonar stages.** The Sonar scanner needs a JRE. The scanner image we use includes
   it; if you build your own image, add `openjdk`.
5. **Tokens** (created later, in their respective steps): a SonarQube Server token and a SonarCloud
   token. Don't create these yet.

You do **not** need to install SonarScanner locally. Everything runs inside CI containers.

---

## 2. Deploy SonarQube Server (self-hosted) — *manual, do later*

This is the "deploy a Sonar server" part of the demo. Easiest path is Docker Compose on your machine
or a small VM.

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
3. Choose analysis method **"With GitLab CI"** (or "Locally" — either way you get to a token screen).
4. **Generate a project analysis token.** Copy it — this is `SONAR_TOKEN_SERVER`. You won't see it
   again.
5. Note the server URL the CI runner can reach. `localhost` won't work from a runner on another
   machine — you may need `http://<your-host-ip>:9000` or a tunnel. We'll sort this out live.

### 2.4 Store the token in GitLab (masked)

GitLab project → **Settings → CI/CD → Variables → Add variable**:
- Key `SONAR_TOKEN_SERVER`, Value = the token, **Masked = ✅**, Protected = optional.
- Add `SONAR_HOST_URL_SERVER` = the reachable server URL (e.g. `http://<host-ip>:9000`).

---

## 3. SonarCloud (SaaS) — *manual, do later*

> ⛔ Do this in the session, not now.

1. Go to **https://sonarcloud.io** and sign in **with your GitLab account** (so it can see your repo).
2. **Create an organization** (or use an existing one). Note the **organization key** (e.g.
   `gunnarhumphrey`).
3. **Analyze new project** → pick this repo → project key e.g. `gunnarhumphrey_sonardemo`. Turn OFF
   "Automatic Analysis" (we want CI-based analysis so the pipeline controls the gate).
4. **My Account → Security → Generate Token.** Copy it — this is `SONAR_TOKEN_CLOUD`.
5. In GitLab → Settings → CI/CD → Variables, add:
   - `SONAR_TOKEN_CLOUD` = the token, **Masked = ✅**.
   - (Host URL for cloud is always `https://sonarcloud.io` — can be hard-coded in the yml.)

Keep the two project keys and the org key handy; you'll paste them into the `.gitlab-ci.yml` below.

---

## 4. `.gitlab-ci.yml` — *documented, NOT committed yet*

> ⛔ Do not add this file to the repo until the session. When we do, it goes at the repo root.

This uses the .NET SonarScanner (`dotnet-sonarscanner`), the standard tool for MSBuild/.NET projects.
The three-part **begin → build/test → end** dance is required so the scanner can observe the build
and import the coverage report.

```yaml
stages: [build, test, sonar-server, sonar-cloud]

variables:
  DOTNET_IMAGE: "mcr.microsoft.com/dotnet/sdk:9.0"
  # Cache NuGet packages between jobs
  NUGET_PACKAGES: "$CI_PROJECT_DIR/.nuget/packages"

cache:
  key: "$CI_COMMIT_REF_SLUG"
  paths:
    - .nuget/packages/

# ---------- STAGE 1: build ----------
build:
  stage: build
  image: $DOTNET_IMAGE
  script:
    - dotnet restore SonarDemo.sln
    - dotnet build SonarDemo.sln --no-restore -c Release
  artifacts:
    paths: [ "**/bin/", "**/obj/" ]
    expire_in: 1 hour

# ---------- STAGE 2: test + coverage ----------
test:
  stage: test
  image: $DOTNET_IMAGE
  script:
    # coverlet.collector (already referenced by the test project) emits a Cobertura report
    - dotnet test SonarDemo.sln -c Release
        --collect:"XPlat Code Coverage"
        --results-directory ./coverage
        --logger "junit;LogFilePath=./coverage/junit.xml"
    # Move the report to a predictable path Sonar can find
    - find ./coverage -name 'coverage.cobertura.xml' -exec cp {} ./coverage/coverage.cobertura.xml \;
  artifacts:
    when: always
    paths: [ "./coverage/" ]
    reports:
      junit: ./coverage/junit.xml
    expire_in: 1 hour

# ---------- Shared template for the two Sonar scans ----------
.sonar_template: &sonar
  image: $DOTNET_IMAGE
  before_script:
    - apt-get update && apt-get install -y --no-install-recommends openjdk-17-jre-headless
    - dotnet tool install --global dotnet-sonarscanner
    - export PATH="$PATH:/root/.dotnet/tools"

# ---------- STAGE 3: scan against self-hosted SonarQube Server ----------
sonar-server:
  <<: *sonar
  stage: sonar-server
  script:
    - dotnet sonarscanner begin
        /k:"sonardemo-server"
        /d:sonar.host.url="$SONAR_HOST_URL_SERVER"
        /d:sonar.token="$SONAR_TOKEN_SERVER"
        /d:sonar.cs.opencover.reportsPaths="coverage/**/coverage.opencover.xml"
        /d:sonar.cs.vscoveragexml.reportsPaths="coverage/**/coverage.cobertura.xml"
        /d:sonar.qualitygate.wait=true          # ← makes the pipeline BLOCK on gate result
    - dotnet build SonarDemo.sln -c Release
    - dotnet sonarscanner end /d:sonar.token="$SONAR_TOKEN_SERVER"
  allow_failure: false                          # a failed gate = red pipeline (the payoff)

# ---------- STAGE 4: scan against SonarCloud ----------
sonar-cloud:
  <<: *sonar
  stage: sonar-cloud
  script:
    - dotnet sonarscanner begin
        /k:"gunnarhumphrey_sonardemo"
        /o:"gunnarhumphrey"                     # SonarCloud organization key
        /d:sonar.host.url="https://sonarcloud.io"
        /d:sonar.token="$SONAR_TOKEN_CLOUD"
        /d:sonar.cs.opencover.reportsPaths="coverage/**/coverage.opencover.xml"
        /d:sonar.cs.vscoveragexml.reportsPaths="coverage/**/coverage.cobertura.xml"
        /d:sonar.qualitygate.wait=true
    - dotnet build SonarDemo.sln -c Release
    - dotnet sonarscanner end /d:sonar.token="$SONAR_TOKEN_CLOUD"
  allow_failure: false
```

### Notes / things we'll tune together
- **Coverage format:** Sonar reads **OpenCover** or Cobertura XML for C#, not the raw `.coverage`.
  `coverlet.collector` (already in the test project) can emit either. If Cobertura import is fussy,
  we switch coverlet to `Format=opencover` via a runsettings file or
  `-p:CoverletOutputFormat=opencover`. We'll confirm the exact `reportsPaths` glob against what the
  `test` job actually produced — this is the #1 thing beginners get slightly wrong, so we verify it
  by looking at the job artifacts.
- **Why build twice in the sonar jobs?** The scanner must wrap the build (`begin` → `build` → `end`)
  to map issues to source and pull in the integration data. The `build`/`test` stages earlier are
  for fast feedback and the JUnit report.
- **`sonar.qualitygate.wait=true`** is the switch that makes CI **wait for and honor** the gate. With
  it, our seeded vulnerabilities + 27% coverage turn the pipeline **red**. Remove it and the scan
  still uploads but the pipeline stays green — good for showing "analysis without enforcement" first,
  then turning enforcement on.
- **You can start with just `build` + `test`.** Comment out the two sonar stages for your very first
  pipeline run so you get a green pipeline, *then* add Sonar. Walk before running.

---

## 5. Quality Gate — where the pipeline goes red

1. In each Sonar UI (Server and Cloud), the default gate is **"Sonar Way"**. Key conditions on
   **new code**: coverage ≥ 80%, 0 new bugs/vulnerabilities above a threshold, security hotspots
   reviewed, duplication under a limit.
2. Our project fails on **coverage (27% < 80%)** and on the **seeded vulnerabilities / hotspots**.
3. Because `sonar.qualitygate.wait=true`, the `sonar-server` / `sonar-cloud` job **fails**, so the
   whole pipeline is **red** — this is the moment that demonstrates a gate blocking a merge.
4. **New Code vs Overall:** Sonar Way judges **new code** by default. For a brand-new repo the first
   scan may treat everything as "new," which is what we want. If a later scan shows the gate passing
   because there's "no new code," set the New Code definition to "Previous version" or a reference
   branch in Project Settings → New Code. We'll check this live.

---

## 6. First run — step by step (during the session)

1. Push the branch **without** `.gitlab-ci.yml` first (already the case) → no pipeline yet.
2. Add `.gitlab-ci.yml` with **only** `build` and `test` stages → push → watch it go **green** in
   GitLab → CI/CD → Pipelines. Fix any restore/test issues here where it's simple.
3. Open the `test` job's **artifacts**, find the actual coverage file path, and correct the
   `reportsPaths` glob in the yml to match.
4. Deploy SonarQube Server (Section 2), add its variables, uncomment the **`sonar-server`** stage →
   push → watch the scan run and the **gate fail** → open the SonarQube UI and tour the
   Issues / Security Hotspots / Coverage tabs.
5. Set up SonarCloud (Section 3), uncomment **`sonar-cloud`** → push → show the same failing gate in
   the SaaS UI.
6. **The remediation story:** optionally fix one issue (e.g. parameterize the SQL) or add a couple of
   tests, push, and watch that specific finding clear / coverage tick up — showing the gate as a
   feedback loop, not just a wall.

---

## 7. Quick reference — variables you'll create

| Variable | Where | Masked | Purpose |
|---|---|---|---|
| `SONAR_TOKEN_SERVER` | GitLab CI/CD vars | ✅ | Auth to self-hosted SonarQube |
| `SONAR_HOST_URL_SERVER` | GitLab CI/CD vars | – | URL of your SonarQube server |
| `SONAR_TOKEN_CLOUD` | GitLab CI/CD vars | ✅ | Auth to SonarCloud |
| (org key `gunnarhumphrey`) | hard-coded in yml | – | SonarCloud organization |
| (project keys) | hard-coded in yml | – | `sonardemo-server`, `gunnarhumphrey_sonardemo` |

> Replace the example org/project keys above with your real ones when we set them up. They are
> placeholders based on your GitLab handle, not confirmed values.
