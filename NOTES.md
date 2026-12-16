# NOTES — what is actually published

Only things that were run and verified go here.

## Step 0 — 2026-12-16

- Repo initialized locally (no remote yet, nothing pushed).
- Docs: CLAUDE.md (scope and rules), IDEA.md (one-page idea).
- Nothing created in Azure.
- Tooling check on the dev machine (CachyOS, x86_64):
  - .NET SDK: only 8.0.428 installed; .NET 10 SDK still to install.
  - Azure CLI and GitHub CLI: not installed (available in Arch `extra`:
    azure-cli 2.90.0, github-cli 2.107.0).
  - Docker 29.10.2 installed, daemon not running.
  - git 2.56.1.
- Target runtime: .NET 10 (LTS). Latest 10.0 SDK was 10.0.405 according to the
  official releases index on 2026-12-16
  (https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/releases-index.json).
  The same index lists .NET 11 as released; 10 is kept because it is the LTS.

## Step 1 — 2026-12-16

Azure subscription: free account ("Azure subscription 1"), region `eastus2`.

- **Budget** `budget-billtriage` (subscription scope): USD 10/month, e-mail at
  50% actual, 100% actual, 100% forecast. Created via REST
  (`Microsoft.Consumption/budgets`, api-version 2024-08-01); notifications
  verified with a GET after creation. A budget only alerts, it does not stop
  resources.
- **Resource providers registered**: Microsoft.App,
  Microsoft.OperationalInsights, Microsoft.ContainerRegistry.
- **Resource group** `rg-billtriage` (eastus2).
- **Container registry** `acrbilltriage3af8c8` (Basic, admin user disabled).
  Image `billtriage-api:8122b52` (tag = git commit).
- **Container Apps environment** `cae-billtriage`, logs to an auto-created
  Log Analytics workspace.
- **Container App** `ca-billtriage-api`: 0.25 vCPU / 0.5 GiB, min 0 / max 1
  replicas, external ingress on target port 8080. Pulls from ACR with its
  system-assigned managed identity (AcrPull role, verified); no registry
  password anywhere.
- **URL**: https://ca-billtriage-api.thankfulisland-d6615e1e.eastus2.azurecontainerapps.io/health
  returned `Healthy` (HTTP 200, ~0.5 s warm). The very first request after
  creation timed out at 60 s (likely the initial image pull).
  Scale-to-zero not yet observed: 7 min after the last request a replica was
  still running, so the true cold-start time is still unmeasured.
- Local checks: `dotnet test` green (1 test); container built locally, served
  `/health` on 8080, runs as uid 1654 (`app`).
- Expected cost (estimates from Microsoft pricing/docs pages, checked
  2026-12-16): Container Apps within the monthly free grant; ACR Basic about
  USD 0.167/day; Log Analytics within the 5 GB/month free allowance.
- Teardown: `az group delete -n rg-billtriage` (the budget lives on the
  subscription and is deleted separately).
