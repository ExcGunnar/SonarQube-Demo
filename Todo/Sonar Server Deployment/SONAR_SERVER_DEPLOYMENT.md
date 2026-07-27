# Lab — Deploy SonarQube Server on Azure (AKS **and** a VM)

> # 💸 THIS LAB CREATES BILLABLE AZURE RESOURCES
>
> Unlike `PIPELINE_SETUP.md` (reference only), this document is meant to be **run** — but every
> resource here costs money while it exists. Everything is created inside **one resource group per
> track** so that teardown is a single command. **Do Section 9 (Teardown) when you're done.**
> Rough cost if you leave both tracks running: **~$5–8/day**.

This is the "we deploy a Sonar server" half of the demo. `PIPELINE_SETUP.md` §2 punts on it with
"Docker Compose on your machine or a small VM" — this lab actually does it, twice, so you can
compare the two shapes:

| | **Track A — Azure VM** | **Track B — AKS** |
|---|---|---|
| What it is | One Ubuntu VM running Docker Compose | Helm chart on a managed Kubernetes cluster |
| Time to green | ~15 min | ~30 min |
| Cost (idle) | ~$1.50/day (`Standard_B2ms`) | ~$4/day (1× `Standard_D4s_v3` + LB) |
| Database | Postgres container on the same box | Azure Database for PostgreSQL (or in-cluster) |
| Upgrades | `docker compose pull && up -d` | `helm upgrade` |
| Good for | "Get me a Sonar server by lunch" | "How would we actually run this" |
| The catch | Single point of failure, you patch the OS | Elasticsearch's `vm.max_map_count` on AKS nodes |

**You do not need both.** If you're short on time, do **Track A**, wire up the pipeline (Section 6),
and treat Track B as the "and here's how it looks in Kubernetes" slide. If you're doing both, run
Track A first — the SonarQube concepts (first login, project key, analysis token) are identical, and
Track B is then purely about the infrastructure.

---

## 0. Big picture

Both tracks end in exactly the same place: a SonarQube Server that a **GitHub-hosted runner can
reach over the public internet**, plus two GitHub secrets.

```
                                 ┌──────────────────────────────┐
  GitHub Actions                 │        Azure (your sub)      │
  ┌──────────────┐               │                              │
  │ sonar-server │──── HTTPS ───▶│  Track A: VM + Docker Compose│
  │     job      │   port 443    │      or                      │
  └──────────────┘   (or 9000)   │  Track B: AKS + Helm chart   │
         │                       │            │                 │
         │                       │            ▼                 │
         │                       │      PostgreSQL              │
         │                       └──────────────────────────────┘
         ▼
   Quality Gate result ──▶ workflow goes RED
```

That "reachable over the public internet" bit is the whole reason this lab exists. The existing
`sonar-server` job in `.github/workflows/sonar.yml` already reads `SONAR_HOST_URL_SERVER` and
`SONAR_TOKEN_SERVER` — **the workflow needs no changes.** This lab just makes those two secrets point
at something real.

> **Why not localhost + a tunnel?** ngrok/Tailscale works and is a legitimate shortcut, but it dies
> when your laptop sleeps and it doesn't demo "we run a Sonar server." A cloud deployment survives
> the session and is what a real team would do.

---

## 1. Prerequisites

1. **An Azure subscription** you can create resources in (Contributor on a subscription or resource
   group). A free trial subscription works for Track A; Track B needs enough vCPU quota for a
   4-core node — free trials are often capped at 4 total vCPUs, which is *just* enough for one
   `Standard_D4s_v3` and nothing else.
2. **Azure CLI** installed and logged in:
   ```bash
   az login
   az account show --output table          # confirm you're in the right subscription
   az account set --subscription "<name-or-id>"   # if not
   ```
3. **Track B only:** `kubectl` and `helm`:
   ```bash
   az aks install-cli        # installs kubectl + kubelogin
   helm version              # https://helm.sh/docs/intro/install/
   ```
4. **An SSH key** for Track A (`~/.ssh/id_rsa.pub`). `az vm create --generate-ssh-keys` will make one
   if you don't have it.
5. **The GitHub repo** — you need permission to add repository secrets
   (Settings → Secrets and variables → Actions).

Nothing needs to be installed on the SonarQube host itself beforehand; the scripts below do that.

---

## 2. Shared setup — variables

Set these in your shell **once per terminal session**. Everything below reuses them, so if you open a
new terminal, paste this block again.

```bash
# --- change these two ---
export LOC=eastus
export SUFFIX=$RANDOM            # keeps DNS names globally unique; note the value it prints!
echo "SUFFIX=$SUFFIX"

# --- leave these ---
export RG_VM=rg-sonar-vm
export RG_AKS=rg-sonar-aks
export VM_NAME=vm-sonarqube
export VM_DNS=sonarqube-vm-$SUFFIX          # → sonarqube-vm-1234.eastus.cloudapp.azure.com
export AKS_NAME=aks-sonarqube
export AKS_DNS=sonarqube-aks-$SUFFIX
export PG_NAME=pg-sonar-$SUFFIX
export PG_PASSWORD="$(openssl rand -base64 24 | tr -d '/+=' )Aa1!"   # save this somewhere
echo "PG_PASSWORD=$PG_PASSWORD"
```

> **Write down `SUFFIX` and `PG_PASSWORD`.** `$RANDOM` gives a new value in every new shell, and if
> you lose it you won't be able to reconstruct your DNS names.

Azure gives you a free DNS name of the form `<label>.<region>.cloudapp.azure.com` on any public IP.
We use it for two reasons: GitHub runners need a stable hostname, and Let's Encrypt will happily
issue a TLS certificate for it (`cloudapp.azure.com` is on the Public Suffix List). That means **no
custom domain purchase is needed for this lab.**

---

## 3. Track A — SonarQube on an Azure VM

### 3.1 Create the resource group and VM

```bash
az group create --name $RG_VM --location $LOC

az vm create \
  --resource-group $RG_VM \
  --name $VM_NAME \
  --image Ubuntu2404 \
  --size Standard_B2ms \
  --admin-username azureuser \
  --generate-ssh-keys \
  --public-ip-sku Standard \
  --public-ip-address-dns-name $VM_DNS \
  --os-disk-size-gb 64
```

**Why `Standard_B2ms` (2 vCPU / 8 GB)?** SonarQube bundles an Elasticsearch instance. The documented
floor is 2 GB RAM for SonarQube itself plus ~1 GB for the OS, but with Postgres on the same box, 8 GB
is the size where it stops being sad. `Standard_B2s` (4 GB) will start but may OOM mid-scan — a
genuinely confusing failure mode, so don't. The `B`-series is burstable and the cheapest thing that
works.

This takes ~2 minutes. Note the `publicIpAddress` in the output, and confirm your FQDN:

```bash
export VM_FQDN=$(az vm show -d -g $RG_VM -n $VM_NAME --query fqdns -o tsv)
echo $VM_FQDN     # sonarqube-vm-1234.eastus.cloudapp.azure.com
```

### 3.2 Open the ports

`az vm create` opens SSH (22) only. We need 80 and 443 for the reverse proxy (80 is required for
Let's Encrypt's HTTP challenge).

```bash
az vm open-port --resource-group $RG_VM --name $VM_NAME --port 80  --priority 900
az vm open-port --resource-group $RG_VM --name $VM_NAME --port 443 --priority 901
```

> **Security note, and it's a real one:** these rules allow the whole internet. That's deliberate —
> GitHub-hosted runners come from a huge, changing IP range, so you can't meaningfully allow-list
> them. The mitigations that matter: **(a)** we terminate TLS so the analysis token isn't sent in
> plaintext, **(b)** you change the `admin` password immediately (SonarQube forces this), and
> **(c)** you delete the resource group at the end of the lab. Do not leave a `admin`/`admin`
> SonarQube on a public IP overnight — it will be found by scanners, and it holds a token that can
> read your source.
>
> If your org forbids public exposure, the alternative is a **self-hosted GitHub runner** inside the
> VNet; then you can skip 80/443 entirely. That's a bigger detour than this lab has room for.

### 3.3 SSH in and prep the host

```bash
ssh azureuser@$VM_FQDN
```

Everything from here until §3.7 runs **on the VM**.

```bash
# Docker Engine + Compose plugin (official convenience script)
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker $USER
newgrp docker          # picks up the new group without logging out

docker --version && docker compose version
```

### 3.4 The kernel setting everybody trips on

SonarQube's embedded Elasticsearch refuses to start unless the host allows enough memory-map areas.
This is *the* number one "my container keeps restarting" cause.

```bash
sudo tee /etc/sysctl.d/99-sonarqube.conf >/dev/null <<'EOF'
vm.max_map_count=524288
fs.file-max=131072
EOF
sudo sysctl --system

# verify
sysctl vm.max_map_count      # must print 524288
```

Writing it to `/etc/sysctl.d/` (rather than just `sysctl -w`) means it survives a VM reboot. `sysctl -w`
alone is the reason people's Sonar server "worked yesterday."

### 3.5 The Compose file

```bash
mkdir -p ~/sonarqube && cd ~/sonarqube

# a real DB password, not 'sonar'
export SQ_DB_PASSWORD="$(openssl rand -base64 24 | tr -d '/+=')"
echo "SQ_DB_PASSWORD=$SQ_DB_PASSWORD"    # write this down too

cat > .env <<EOF
SQ_DB_PASSWORD=$SQ_DB_PASSWORD
EOF
chmod 600 .env
```

```bash
cat > docker-compose.yml <<'EOF'
services:
  sonarqube:
    image: sonarqube:community
    depends_on:
      db:
        condition: service_healthy
    restart: unless-stopped
    environment:
      SONAR_JDBC_URL: jdbc:postgresql://db:5432/sonar
      SONAR_JDBC_USERNAME: sonar
      SONAR_JDBC_PASSWORD: ${SQ_DB_PASSWORD}
    # NOT published to the host — Caddy is the only way in.
    expose:
      - "9000"
    ulimits:
      nofile:
        soft: 65536
        hard: 65536
    volumes:
      - sonarqube_data:/opt/sonarqube/data
      - sonarqube_extensions:/opt/sonarqube/extensions
      - sonarqube_logs:/opt/sonarqube/logs

  db:
    image: postgres:16
    restart: unless-stopped
    environment:
      POSTGRES_USER: sonar
      POSTGRES_PASSWORD: ${SQ_DB_PASSWORD}
      POSTGRES_DB: sonar
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U sonar -d sonar"]
      interval: 10s
      timeout: 5s
      retries: 10
    volumes:
      - postgresql_data:/var/lib/postgresql/data

  caddy:
    image: caddy:2
    restart: unless-stopped
    depends_on: [sonarqube]
    ports:
      - "80:80"
      - "443:443"
    volumes:
      - ./Caddyfile:/etc/caddy/Caddyfile:ro
      - caddy_data:/data
      - caddy_config:/config

volumes:
  sonarqube_data:
  sonarqube_extensions:
  sonarqube_logs:
  postgresql_data:
  caddy_data:
  caddy_config:
EOF
```

Differences from the throwaway compose file in `PIPELINE_SETUP.md` §2.1, and why:

- **`caddy`** — terminates TLS with an automatic Let's Encrypt certificate. Without it you'd be
  sending `SONAR_TOKEN_SERVER` over plaintext HTTP from the runner. Caddy needs zero config for this
  beyond the hostname.
- **`expose` instead of `ports` on sonarqube** — port 9000 is reachable only from inside the Compose
  network, so the only public entrance is Caddy on 443.
- **`depends_on: condition: service_healthy`** — SonarQube exits if Postgres isn't accepting
  connections yet. Plain `depends_on` only waits for the *container* to start, not the database.
- **`restart: unless-stopped`** — survives a VM reboot.
- **A generated DB password** instead of `sonar`/`sonar`.
- **`ulimits.nofile`** — Elasticsearch wants 65536 open files.

Now the Caddyfile. Replace the hostname with **your** FQDN:

```bash
# paste your actual FQDN here (echo $VM_FQDN from your laptop)
export VM_FQDN=sonarqube-vm-1234.eastus.cloudapp.azure.com

cat > Caddyfile <<EOF
$VM_FQDN {
    reverse_proxy sonarqube:9000
}
EOF
cat Caddyfile
```

That two-line file gets you HTTPS, HTTP→HTTPS redirect, and automatic certificate renewal. Caddy
requests the cert on first start, which is why port 80 has to be open.

### 3.6 Start it

```bash
docker compose up -d
docker compose ps
```

Watch it come up — first start takes **1–3 minutes** (schema migration + Elasticsearch):

```bash
docker compose logs -f sonarqube
```

You're looking for:

```
INFO  app[][o.s.a.SchedulerImpl] SonarQube is operational
```

Then check the front door from **your laptop** (not the VM):

```bash
curl -sS https://$VM_FQDN/api/system/status
# {"id":"...","version":"...","status":"UP"}
```

`"status":"UP"` over `https://` means TLS worked and the server is live. If you get a certificate
error, Caddy hasn't finished its challenge — give it 30 seconds and check `docker compose logs caddy`.

**Skip to Section 5** to create the project and token — it's identical for both tracks.

### 3.7 If it won't start

```bash
docker compose logs sonarqube | tail -50
```

| Log says | Cause | Fix |
|---|---|---|
| `max virtual memory areas vm.max_map_count [65530] is too low` | §3.4 skipped or not applied | `sudo sysctl --system`, then `docker compose restart` |
| `Process exited with exit value [es]: 137` | Out of memory (137 = OOM-killed) | VM too small — resize to `Standard_B2ms` or larger |
| `Connection to db:5432 refused` | Postgres not ready | The healthcheck should prevent this; `docker compose restart sonarqube` |
| Caddy: `could not get certificate` | Port 80 closed, or DNS name wrong | Re-check §3.2 and that `Caddyfile` matches `$VM_FQDN` exactly |

---

## 4. Track B — SonarQube on AKS

Same destination, Kubernetes shape. If you've already done Track A you can create this alongside it;
they're in separate resource groups and don't interact.

### 4.1 Create the cluster

```bash
az group create --name $RG_AKS --location $LOC

az aks create \
  --resource-group $RG_AKS \
  --name $AKS_NAME \
  --node-count 1 \
  --node-vm-size Standard_D4s_v3 \
  --network-plugin azure \
  --generate-ssh-keys \
  --enable-managed-identity
```

~5 minutes. **`Standard_D4s_v3` (4 vCPU / 16 GB)** is the smallest node that comfortably fits
SonarQube + Elasticsearch + AKS system pods. A 2-vCPU node will leave the SonarQube pod `Pending`
with `Insufficient cpu` — a confusing first failure, so pay the extra dollar.

```bash
az aks get-credentials --resource-group $RG_AKS --name $AKS_NAME
kubectl get nodes        # should show 1 Ready node
```

### 4.2 The `vm.max_map_count` problem, Kubernetes edition

Same Elasticsearch requirement as §3.4, but now the setting belongs to the **node**, not the pod, and
you can't `ssh` into an AKS node to set it. Two options:

**Option 1 (recommended) — set it at node-pool creation via custom node config.** Cleanest, no
privileged containers. Do this *instead of* the `az aks create` above:

```bash
cat > linuxosconfig.json <<'EOF'
{
  "sysctls": {
    "vmMaxMapCount": 524288
  }
}
EOF

az aks create \
  --resource-group $RG_AKS \
  --name $AKS_NAME \
  --node-count 1 \
  --node-vm-size Standard_D4s_v3 \
  --network-plugin azure \
  --generate-ssh-keys \
  --enable-managed-identity \
  --linux-os-config ./linuxosconfig.json
```

> `--linux-os-config` applies **only at creation time** for a node pool. If you already ran the plain
> `az aks create`, either delete the cluster and redo it, or add a second node pool with
> `az aks nodepool add --linux-os-config ./linuxosconfig.json ...` and schedule SonarQube there.

**Option 2 — let the Helm chart do it** with its privileged `init-sysctl` init container
(`initSysctl.enabled=true`, which is the chart default). This works on a stock AKS cluster, but fails
if your subscription enforces Azure Policy / Pod Security Admission rules against privileged
containers — which many corporate subscriptions do. If the init container is stuck in
`CreateContainerConfigError` or the pod is rejected by an admission webhook, that's this.

Option 1 is what you'd defend in a design review; Option 2 is what gets you to a demo faster.

### 4.3 The database

Two choices, and this is the most interesting decision in the whole lab:

- **In-cluster Postgres** (the chart's bundled subchart) — one command, zero cost, and your Sonar
  history lives in a PVC that dies with the cluster. Fine for a lab.
- **Azure Database for PostgreSQL Flexible Server** — managed backups, survives cluster deletion,
  what you'd actually run. Costs ~$0.60/day on the smallest burstable tier.

**Lab default: in-cluster.** Skip to §4.4 and leave `postgresql.enabled=true`.

**If you want the managed database** (better demo, more realistic):

```bash
az postgres flexible-server create \
  --resource-group $RG_AKS \
  --name $PG_NAME \
  --location $LOC \
  --admin-user sonaradmin \
  --admin-password "$PG_PASSWORD" \
  --tier Burstable \
  --sku-name Standard_B1ms \
  --version 16 \
  --storage-size 32 \
  --database-name sonar \
  --public-access 0.0.0.0    # allows Azure services; see note

export PG_FQDN=$(az postgres flexible-server show -g $RG_AKS -n $PG_NAME --query fullyQualifiedDomainName -o tsv)
echo $PG_FQDN
```

> `--public-access 0.0.0.0` is the "allow all Azure services" special value — it lets your AKS nodes
> connect without a VNet integration detour. It is **not** a lab-safe default for production; the
> real answer is a private endpoint or VNet-integrated flexible server. Call this out during the
> demo if anyone asks; it's a good five-second security talking point.

Then in the values file below, set `postgresql.enabled=false` and fill in `jdbcOverwrite`.

### 4.4 Add the Helm repo and check the chart

```bash
helm repo add sonarqube https://SonarSource.github.io/helm-chart-sonarqube
helm repo update
helm search repo sonarqube
```

> **Read that output before continuing.** SonarSource has reorganized these charts more than once —
> depending on the version you get, the free Community Build may be `sonarqube/sonarqube` or a
> separate `sonarqube/sonarqube-community` chart, and there's a `sonarqube-dce` chart for the
> (paid, clustered) Data Center Edition. Pick the community one. Then dump the real defaults for
> **your** chart version before trusting any values file, including mine:
>
> ```bash
> helm show values sonarqube/<chart-you-picked> > values-default.yaml
> ```
>
> If a key below doesn't exist in `values-default.yaml`, the chart moved it — grep the default file
> rather than guessing. This is the single most likely thing to have drifted since this lab was
> written.

### 4.5 Values file

```bash
cat > sonarqube-values.yaml <<EOF
# --- expose it publicly with an Azure-assigned DNS name ---
service:
  type: LoadBalancer
  externalPort: 80
  annotations:
    service.beta.kubernetes.io/azure-dns-label-name: $AKS_DNS

# --- Elasticsearch's memory-map requirement ---
# true  = privileged init container sets it (works on stock AKS)
# false = you set it on the node pool via --linux-os-config (Option 1 in 4.2)
initSysctl:
  enabled: true

# --- required by the chart; any non-trivial string ---
monitoringPasscode: "$(openssl rand -hex 16)"

# --- database: in-cluster (lab default) ---
postgresql:
  enabled: true

# --- database: managed Azure Postgres (comment out the block above if you use this)
# postgresql:
#   enabled: false
# jdbcOverwrite:
#   enable: true
#   jdbcUrl: "jdbc:postgresql://$PG_FQDN:5432/sonar?sslmode=require"
#   jdbcUsername: "sonaradmin"
#   jdbcPassword: "$PG_PASSWORD"

persistence:
  enabled: true
  storageClass: managed-csi
  size: 20Gi

resources:
  requests:
    cpu: 800m
    memory: 3Gi
  limits:
    cpu: 2000m
    memory: 6Gi
EOF
```

Notes on the choices:

- **`service.type: LoadBalancer`** provisions an Azure Load Balancer with a public IP. The
  `azure-dns-label-name` annotation gives it `$AKS_DNS.<region>.cloudapp.azure.com` — the same free
  DNS trick as Track A, so the runner has a stable hostname instead of a bare IP.
- **No TLS here.** A LoadBalancer service speaks plain HTTP on port 80. That's the honest tradeoff of
  the fast path — see §4.8 for how to fix it, and note that until you do, the analysis token travels
  in cleartext.
- **`sslmode=require`** in the JDBC URL is mandatory for Azure Flexible Server; it rejects plaintext
  connections and the error message ("no pg_hba.conf entry") does not say so.
- **`storageClass: managed-csi`** is the AKS default premium-less SSD class. `kubectl get sc` if
  you're unsure what your cluster offers.

### 4.6 Install

```bash
kubectl create namespace sonarqube

helm upgrade --install sonarqube sonarqube/<chart-you-picked> \
  --namespace sonarqube \
  --values sonarqube-values.yaml \
  --wait --timeout 15m
```

`--wait --timeout 15m` matters: the first start does a database migration and an Elasticsearch
bootstrap, and the readiness probe legitimately takes several minutes. Don't Ctrl-C it.

In a second terminal, watch:

```bash
kubectl -n sonarqube get pods -w
kubectl -n sonarqube logs -f deploy/sonarqube-sonarqube -c sonarqube
```

### 4.7 Get the URL

```bash
kubectl -n sonarqube get svc          # wait for EXTERNAL-IP to stop saying <pending>

export AKS_FQDN=$AKS_DNS.$LOC.cloudapp.azure.com
echo $AKS_FQDN

curl -sS http://$AKS_FQDN/api/system/status
# {"id":"...","version":"...","status":"UP"}
```

The DNS label can take a minute to propagate after the IP is assigned. If the name doesn't resolve
yet, the raw `EXTERNAL-IP` works immediately.

### 4.8 Optional — real TLS on AKS

The Track A shortcut (Caddy + `cloudapp.azure.com` name) doesn't have a one-line equivalent here. The
standard path:

```bash
az aks approuting enable --resource-group $RG_AKS --name $AKS_NAME
```

That installs the managed NGINX ingress controller. You then switch the service to `ClusterIP`,
create an `Ingress` with `ingressClassName: webapprouting.kubernetes.azure.com`, and add
cert-manager with a Let's Encrypt `ClusterIssuer` for the certificate. It's a solid 20 extra
minutes and a lot of YAML for something Track A gets in two lines — which is itself a useful
observation for the demo. **For the lab, plain HTTP is acceptable as long as you tear down at the
end and don't reuse the token anywhere.**

### 4.9 If it won't start

```bash
kubectl -n sonarqube describe pod -l app=sonarqube
kubectl -n sonarqube logs -l app=sonarqube -c sonarqube --tail=50
```

| Symptom | Cause | Fix |
|---|---|---|
| Pod `Pending`, `Insufficient cpu/memory` | Node too small | Use `Standard_D4s_v3`, or lower `resources.requests` |
| `max virtual memory areas ... is too low` | §4.2 not done | Enable `initSysctl`, or recreate the pool with `--linux-os-config` |
| Init container blocked / admission webhook denied | Policy forbids privileged | Use Option 1 in §4.2 and set `initSysctl.enabled=false` |
| Pod `CrashLoopBackOff`, `no pg_hba.conf entry` | Missing `sslmode=require` | Fix `jdbcUrl`, `helm upgrade` |
| `EXTERNAL-IP` stuck `<pending>` | LB still provisioning, or quota | Wait 3 min; then `kubectl -n sonarqube describe svc` |
| Chart values rejected (`unknown field`) | Chart version drift | `helm show values` and match the real key names (§4.4) |

---

## 5. First login, project, and token (both tracks)

Set `SONAR_URL` to whichever you deployed:

```bash
export SONAR_URL=https://$VM_FQDN      # Track A
export SONAR_URL=http://$AKS_FQDN      # Track B
```

1. **Browse to `$SONAR_URL`.** Log in with `admin` / `admin`. It forces a password change — use a
   real one and save it, because on a public IP this genuinely matters.
2. **Create project manually** → project key **`sonardemo-server`**, display name `SonarDemo (Server)`.
   > The key must be exactly `sonardemo-server` — that's what `/k:` is set to in the existing
   > `sonar-server` job in `.github/workflows/sonar.yml:100`. If you use a different key, change it
   > in both places.
3. Set the **New Code** definition when prompted. Choose **"Previous version"** — for a first scan
   everything counts as new code, which is what makes the gate fail loudly in the demo. (See
   `PIPELINE_SETUP.md` §5.4 for why this bites you on the *second* scan if you pick the wrong one.)
4. Choose analysis method **"With GitHub Actions"** → **Generate a token**. Copy it. You will not see
   it again.
5. Sanity-check the token from your laptop:
   ```bash
   curl -sS -u "<your-token>:" $SONAR_URL/api/authentication/validate
   # {"valid":true}
   ```
   Note the trailing colon — SonarQube tokens go in the *username* field with an empty password.

---

## 6. Wire it into the pipeline

**No workflow changes are needed.** `.github/workflows/sonar.yml` already has the `sonar-server` job
reading these two secrets. Add them:

GitHub repo → **Settings → Secrets and variables → Actions → New repository secret**:

| Secret | Value |
|---|---|
| `SONAR_HOST_URL_SERVER` | `https://sonarqube-vm-1234.eastus.cloudapp.azure.com` (Track A) or `http://sonarqube-aks-1234.eastus.cloudapp.azure.com` (Track B) |
| `SONAR_TOKEN_SERVER` | the analysis token from §5.4 |

> **No trailing slash** on the URL, and include the scheme. `sonarqube-vm-1234...` without `https://`
> fails with a confusing "unable to resolve" error from the scanner.

Then trigger the workflow:

```bash
git commit --allow-empty -m "Trigger Sonar scan against self-hosted server"
git push
```

Watch **Actions → Build, Test & SonarQube → sonar-server**. Expect:

1. `SonarScanner begin` connects and prints your server URL.
2. `Build` runs with the scanner attached.
3. `SonarScanner end` uploads, then **waits** on the quality gate (`sonar.qualitygate.wait=true`).
4. The job goes **red** with `QUALITY GATE STATUS: FAILED`.

**That red X is the demo.** Open `$SONAR_URL` → your project → the gate failed on coverage (~27% vs
the 80% Sonar Way requires) plus the seeded findings. Tour Issues → Security Hotspots → Coverage,
then point at the failed GitHub check and say "this is what blocks the merge."

If the scanner can't reach the server, `begin` fails fast with a connection error — check
`curl $SONAR_URL/api/system/status` from your laptop first, since the runner sees the same public
internet you do.

---

## 7. Comparing the two (demo talking points)

Once both are up, the interesting part isn't that SonarQube works — it's identical software — it's
what each deployment costs you:

- **Provisioning:** VM ~15 min and 6 commands; AKS ~30 min, a Helm chart, and a values file you have
  to reconcile against the chart version.
- **The `vm.max_map_count` requirement shows up in both**, but on the VM you fix it with one file and
  on AKS it forces a decision about privileged containers and node pool configuration — a nice
  concrete example of how Kubernetes moves a host concern into a policy concern.
- **TLS:** two lines of Caddy vs. an ingress controller plus cert-manager.
- **Upgrades:** `docker compose pull` (with downtime, on a box you patch) vs. `helm upgrade` (rolling,
  on a control plane Azure patches).
- **Blast radius:** the VM is a pet. The AKS deployment survives node failure, and with the managed
  Postgres option it survives cluster deletion.
- **Honest conclusion:** for a single internal SonarQube with a handful of scans a day, the VM is the
  right answer and AKS is over-engineering — *unless* you already run AKS, in which case it's free
  operationally. Say that out loud; nobody expects the Kubernetes track to lose.

---

## 8. Day-2 operations (worth a slide)

**Backup — what you'd actually lose.** SonarQube state = the Postgres database + the `data` volume.
Track A:

```bash
docker compose exec db pg_dump -U sonar sonar | gzip > sonar-$(date +%F).sql.gz
```

Track B with managed Postgres gets automated backups for free — that's most of its value.

**Upgrades.** Track A: `docker compose pull && docker compose up -d` (back up the DB first; schema
migrations are one-way). Track B: bump the chart/image version and `helm upgrade`.

**Logs.** Track A: `docker compose logs -f sonarqube`. Track B: `kubectl -n sonarqube logs -f
deploy/sonarqube-sonarqube -c sonarqube`.

---

## 9. Teardown — **do not skip**

Everything lives in the two resource groups, so this is complete and final:

```bash
az group delete --name $RG_VM  --yes --no-wait
az group delete --name $RG_AKS --yes --no-wait
```

`--no-wait` returns immediately; deletion takes a few minutes in the background. Confirm afterwards:

```bash
az group list --output table    # neither rg-sonar-* should be listed
```

Then clean up the GitHub side so you don't leave a token pointing at a dead host — or worse, at an IP
Azure has since reassigned to someone else:

- Delete the `SONAR_TOKEN_SERVER` and `SONAR_HOST_URL_SERVER` repository secrets.
- The `sonar-server` job will now fail on a connection error. That's expected; either re-run this lab
  before the next demo, or comment the job out.

> The AKS Load Balancer public IP and the VM's public IP are both **inside** the resource groups, so
> the two commands above really do get everything. If you created anything by hand in a different
> group, check the Azure Portal → Cost Management for stragglers the next day.

---

## 10. Quick reference

| Thing | Track A (VM) | Track B (AKS) |
|---|---|---|
| Resource group | `rg-sonar-vm` | `rg-sonar-aks` |
| Size | `Standard_B2ms` | `Standard_D4s_v3` × 1 |
| URL | `https://sonarqube-vm-$SUFFIX.$LOC.cloudapp.azure.com` | `http://sonarqube-aks-$SUFFIX.$LOC.cloudapp.azure.com` |
| Health check | `curl $SONAR_URL/api/system/status` | same |
| Logs | `docker compose logs -f sonarqube` | `kubectl -n sonarqube logs -f deploy/sonarqube-sonarqube` |
| Restart | `docker compose restart sonarqube` | `kubectl -n sonarqube rollout restart deploy/sonarqube-sonarqube` |
| Delete | `az group delete -n rg-sonar-vm --yes` | `az group delete -n rg-sonar-aks --yes` |

**GitHub secrets consumed by `.github/workflows/sonar.yml`:** `SONAR_HOST_URL_SERVER`,
`SONAR_TOKEN_SERVER` (this lab) and `SONAR_TOKEN_CLOUD` (SonarCloud, see `PIPELINE_SETUP.md` §3).
Project key `sonardemo-server` is hard-coded at `.github/workflows/sonar.yml:100`.
