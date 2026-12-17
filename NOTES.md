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

## Step 2 — 2026-12-17

- **Region change**: `eastus2` and `eastus` both refused new Azure SQL servers
  ("RegionDoesNotAllowProvisioning"), so the database lives in **centralus**
  while the API stays in eastus2 (cross-region, a few ms per query).
- **Provider registered**: Microsoft.Sql.
- **SQL server** `sql-billtriage-05ded3` (centralus): Microsoft Entra-only
  authentication (no SQL logins exist), TLS 1.2 minimum, Entra admin = the
  owner's account.
- **Database** `billtriage`: free offer (`useFreeLimit` = true), General Purpose
  serverless Gen5, 32 GB max, behavior at monthly limit = **AutoPause** (no
  charges), local backup redundancy.
- **Firewall**: owner's IP (`dev-machine`) and "Allow Azure services"
  (0.0.0.0). The latter opens the network path to any Azure-hosted client;
  access is still gated by Entra auth.
- **Scripts** (`db/`), applied with `dotnet run db/apply.cs` (Entra auth via the
  owner's `az login`; sqlcmd was not used): schema, deterministic seed
  (Dec 2025 – Nov 2026: 193 bills, 178 payments, 6 case notes) and a database
  user for the Container App's managed identity with `db_datareader` only.
  Re-running is safe: schema is idempotent and the seed skips when data exists.
- **API** image `billtriage-api:651e70c`, revision `ca-billtriage-api--0000006`:
  - `GET /units/{id}/bills`, `GET /bills/{id}` (Dapper, hand-written SQL).
  - All endpoints except `/health` require `X-Api-Key`. The key was generated
    and set by the owner (Container Apps secret `api-key` → env
    `Api__Key=secretref:api-key`; locally in user-secrets). Never in the repo.
  - App connects to SQL with its system-assigned managed identity
    (`Authentication=Active Directory Default`).
- **Verified on Azure**: `/health` Healthy; no key → 401; with key → unit 2's
  24 bills (first call 8.7 s while the paused database resumed); bill 193
  with its payment; unknown unit → 404.
- **Known gaps**: dates are serialized as `DateTime` (`...T00:00:00`) because
  Dapper could not map SQL `DATE` to `DateOnly` in the record constructor; no
  automated test for the authorized path (it needs the database).

## Step 3 — 2026-12-17

- **Model provider**: DeepSeek through its OpenAI-compatible API
  (`AI:Endpoint` = https://api.deepseek.com, `AI:Model` = `deepseek-flash`,
  confirmed with `GET /models`). Wired with Microsoft.Extensions.AI
  (`IChatClient`) + Microsoft.Extensions.AI.OpenAI; switching to another
  OpenAI-compatible provider is configuration only. Thinking mode is disabled
  (`AI:DisableThinking`) because tool calls in thinking mode need
  `reasoning_content` sent back, which the adapter does not do. The API key
  was set by the owner: Container Apps secret `ai-api-key` →
  `AI__ApiKey=secretref:ai-api-key`; locally in user-secrets.
- **Flags** (`GET /flags`, rules in C#, no model): for Nov 2026 they return
  exactly the planted cases — bill 180 HighConsumption (2.97x), 181 and 193
  PossibleDuplicate, 191 and 192 RepeatedAmount. The Ipe building's +20% is
  not flagged.
- **Agent** (`POST /bills/{id}/triage`): four read-only tools, 8 tool calls
  max per run, each call logged, token usage logged, JSON proposal validated
  in code; credit amount computed in C# (payments summed in SQL, minus the
  bill amount). Unflagged bills
  return 422 without calling the model.
- **Protection**: API key checked in middleware before the rate limiter;
  triage limited to 5/minute and 50/day (in memory, one replica).
- **Image** `billtriage-api:769256c`, revision `ca-billtriage-api--0000007`.
- **Verified locally** (against Azure SQL and DeepSeek): 180 → release
  (leak, water really used), 193 → credit 159.20, 192 → release (minimum
  tariff); 3–5 tool calls and ~3.9k–6.3k input / ~0.5k–0.7k output tokens per
  run, 3–6 s. Estimated cost ~USD 0.003 per run at DeepSeek's peak prices
  (USD 0.30 / 1.20 per 1M input / output tokens, checked 2026-12-17).
- **Verified on Azure**: `/health` Healthy; triage without key → 401; `/flags`
  as above; triage of bill 193 → credit 159.20, valid, 5 tool calls.
- **Known gaps / for step 4**: bills 181 and 193 are copies of the same
  invoice, so approving a credit on both would double it — the ledger's
  idempotency key must be the invoice, not the bill id. Model output is not
  deterministic: the same bill can get a different tool path between runs.
  13 automated tests (rules, auth, rate limit); the agent itself is tested
  only by hand so far (eval cases are step 6).
