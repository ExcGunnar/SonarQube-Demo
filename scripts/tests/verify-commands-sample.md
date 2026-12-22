# Verify-Commands self-test draft

Each block below exercises one path in `scripts/Verify-Commands.ps1`. Expected status is in the heading.

## 1. PASS: PowerShell

```powershell
dotnet --version
```

## 2. PASS: bash with expected output

<!-- verify: expect-output SonarDemo -->
```bash
ls src
```

## 3. FAIL: a typo'd command, the kind AI drafts invent

```powershell
dotnet buld SonarDemo.sln
```

## 4. PASS: non-zero exit is the expected result

<!-- verify: expect-exit 3 -->
```bash
exit 3
```

## 5. BLOCKED: wipes the SonarQube database

```powershell
docker compose -f deploy/docker-compose.sonarqube.yml down -v
```

## 6. SKIP: placeholder the reader fills in

```bash
export SONAR_TOKEN=<your-token>
```

## 7. SKIP: explicit directive

<!-- verify: skip -->
```powershell
Start-Sleep -Seconds 999
```

## 8. PASS: state carries between PowerShell blocks (env var + directory, with a quote in the value)

```powershell
$env:DEMO_VALUE = "it's set"
Set-Location src
```

<!-- verify: expect-output it's set.*SonarDemo\.Api -->
```powershell
Write-Output "$env:DEMO_VALUE in $((Get-Location).Path)"
Get-ChildItem -Name
```

## 9. PASS: state carries between bash blocks

```bash
export DEMO_BASH="from block 9"
cd tests
```

<!-- verify: expect-output from block 9 -->
```bash
echo "$DEMO_BASH"; ls
```

## 10. Not a shell block, ignored

```yaml
image: sonarqube:26.7.0.124771-community
```
