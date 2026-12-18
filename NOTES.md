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

## Step 4 — 2026-12-17

- **Schema** `db/004_approval_ledger.sql` applied: `Proposals`, `Decisions`
  (unique per proposal), `LedgerEntries` (unique `IdempotencyKey`).
- **Permissions** for the API identity, verified with `EXECUTE AS USER`:
  SELECT everywhere; INSERT on the three new tables only; UPDATE/DELETE on
  them and any write to `Bills` denied (error 229). Append-only is enforced by
  the database.
- **Flow**: `POST /bills/{id}/triage` stores validated proposals and returns
  `proposalId`; `GET /proposals?status=pending|decided|all`;
  `POST /proposals/{id}/decision` (`approve`/`reject`, `decidedBy`, `note`);
  `GET /ledger`. An approved credit posts one ledger entry in the same
  transaction as the decision. Release/hold approvals record the decision
  only (no money moves).
- **Idempotency key** = the adjustment, not the request:
  `credit:unit-{unit}:{utility}:{yyyy-MM}:{invoice}`. The unique index makes
  the database refuse a second credit for the same invoice; the API then
  returns the existing entry with `ledgerAlreadyPosted: true`.
- **Stale amount guard**: approval is refused if the credit recomputed from
  current payments differs from the amount the human saw.
- **Image** `billtriage-api:e0f8933`, revision `ca-billtriage-api--0000008`.
- **Verified locally**: approve credit on bill 193 → 1 entry (159.20); same
  proposal again → 409; approve the other copy (bill 181) → decision recorded,
  `ledgerAlreadyPosted: true`, still 1 entry; invalid decision → 400.
- **Verified on Azure** (managed identity, restricted permissions): triage 180
  → release, approved, no ledger entry; triage 193 → credit 159.20, approved,
  `ledgerAlreadyPosted: true`; ledger still has exactly 1 entry.
- **Known gaps**: `decidedBy` is free text (no user login; production would
  use Entra ID); credit and bill are read just before the transaction (small
  race with a payment arriving in between); reversals are not implemented
  yet (they would be new rows); no automated tests for this path (it needs
  the database).

## Step 5 — 2026-12-17

- **Application Insights** `appi-billtriage` (eastus2), workspace-based on the
  existing Log Analytics workspace, which now has a **0.1 GB/day cap**. Pricing
  checked: first 5 GB/month per billing account free, 90-day retention free.
- **Code**: `Azure.Monitor.OpenTelemetry.AspNetCore` 1.6.0, enabled only when
  `APPLICATIONINSIGHTS_CONNECTION_STRING` is set (Container Apps secret
  `appinsights-cs`). Sends requests, SQL/HTTP dependencies (DeepSeek calls,
  managed identity token) and ILogger logs. Sampling set to 100%: the distro
  default (5 traces/s, logs dropped when their trace is not sampled) lost the
  tool-call logs in the first deployment.
- **GitHub**: public repo `philipemosv/bill-triage`. Workflow
  `.github/workflows/ci-cd.yml`: build + test on every push and pull request;
  on push to `main` also build the image, push to ACR, update the container app
  and smoke-test `/health`.
- **Azure login from GitHub without secrets**: managed identity
  `id-billtriage-github` with a federated credential (OIDC). Roles: `AcrPush`
  on the registry and `Contributor` on the container app only. The repo holds
  only identifiers as variables (client, tenant, subscription ids).
- **Gotcha**: GitHub now sends an OIDC subject with immutable ids
  (`repo:<owner>@<ownerId>/<repo>@<repoId>:ref:refs/heads/main`); the first
  deploy failed with AADSTS700213 until the federated credential used that
  subject. Safer: a deleted and re-created repo with the same name would not match.
- **Deployed by the pipeline**: `billtriage-api:fee9b88`, revision
  `ca-billtriage-api--0000011`.
- **Verified**: workflow runs green (test + deploy); triage of bill 193 on
  Azure → credit, 2 tool calls, 3366/348 tokens; the request, the DeepSeek
  calls, SQL calls, each tool-call log and the token log appear in
  Application Insights.
- **Observed**: one 503 right after a deploy that never reached the app (no
  request in Application Insights), most likely the platform while the new
  revision started. The agent proposed `release` once and `hold` once for the
  leak case (bill 180): it is not deterministic, which step 6 evals would measure.

## Step 6 — 2026-12-17

- **Full-text search** (`db/005_fulltext_notes.sql`): catalog `ftCaseNotes` and a
  full-text index on `CaseNotes (Category, Note)`. Works on the free serverless
  database (verified). `search_case_notes` now uses `FREETEXTTABLE` ranked by
  relevance; "leaking" finds the `leak` notes (the old `LIKE` found none), and
  "high consumption" finds the reading-error and leak-policy notes. When nothing
  matches (for example only stopwords) it returns the latest notes.
  The index fills asynchronously: right after creation a search returned nothing
  for a few seconds.
- **Eval scenarios** (`db/006_eval_scenarios.sql`): a reconnection fee with the
  regular bill's amount and its own invoice number (unit 202), an unpaid
  duplicate copy (unit 12), and a leak policy note (owner decision: a suspected
  leak is held until maintenance inspects the unit).
- **Evals** (`tests/BillTriage.Evals`): 11 cases, each run 3 times against the
  real model and database, graded in code (action in the accepted set, exact
  credit amount, valid answer, no tool call refused by the budget; unflagged
  bills must not run the agent). Skipped unless `RUN_EVALS=1`, so CI spends
  nothing. Report in `evals/results.md` (case names use unit numbers such as
  202; the model's explanations use database ids such as unit 4). One full run ≈ 145k input and 15k
  output tokens, about US$ 0.06–0.10 on deepseek-flash.
- **Measured loop** (one prompt change per run):
  | Run | Change | Passed |
  |---|---|---|
  | 1 | baseline | 24/29 |
  | 2 | duplicate = same invoice number; credit only when payments exceed the bill | 26/29 |
  | 3 | the action applies only to the bill under review | 27/29 |
  Run 1 failures: the regular bill next to the fee was held 3/3; the unpaid
  duplicate got an invalid credit once (refused by the C# check, so it would
  never reach a human) and once an answer with no action.
- **Known limitation**: bill 183 still fails 2/3. The fee's invoice suffix
  `-RF` reads like "re-billed", and bills have no description field, so the
  model suspects a reissue. The scenario was left as is rather than edited until
  the eval passes. `FlagRule.PossibleDuplicate` flags same amount while the
  prompt defines a duplicate as the same invoice number: the flag is a
  suspicion, but the rule name is misleading.
- **Deployed by the pipeline**: `billtriage-api:ae33c57`, revision
  `ca-billtriage-api--0000013`. Verified on Azure: triage of bill 180 → hold,
  valid, using the full-text `search_case_notes` with keyword "leak".
