# bill-triage

A small .NET agent that triages utility bills (water, electricity) for residential
buildings. When a bill is flagged (amount far above the unit's history, or a
possible duplicate), the agent investigates with read-only tools, explains what it
found and proposes one action: **release**, **hold** or **credit**. A human
approves before anything is executed, and every adjustment goes to an
**append-only ledger**.

Deadline: 2026-12-18. Purpose: portfolio project for a .NET + agentic AI interview.
The owner must be able to understand and explain every piece.

## Language

- Everything in the repo (code, docs, commit messages) is in **English**.
- Conversation with the owner and end-of-step explanations are in **pt-BR**.

## Stack

- .NET 10 (LTS), ASP.NET Core minimal API
- Azure Container Apps
- Azure SQL Database (free offer; exact limits and pause behavior to be verified
  in official docs before step 2) + Dapper
- Microsoft.Extensions.AI (`IChatClient`) with tool calling, using a model
  provider's API key directly; switching providers must be a config change plus at
  most one line of wiring
- Application Insights, GitHub Actions

## Domain rules

- **Detection and all money math live in C#, never in the model.** Thresholds,
  duplicate detection and credit amounts are computed in code. The model only
  chooses which tools to call, reads their results, explains, and proposes one of
  the allowed actions.
- **Agent tools are read-only.** No agent tool writes to the database.
- Tool-call budget per run (hard limit), every tool call is logged, and the final
  answer is structured (typed JSON, validated in code).
- Executing an action requires explicit human approval. Ledger writes are
  idempotent (idempotency key) and the ledger is insert-only: corrections are new
  rows, never UPDATE/DELETE.
- **Fake data only.** The seed must include: normal bills, high consumption,
  a true duplicate, and a repeated charge that is legitimate.

## Steps (in order, stop at the end of each)

0. Tooling check, CLAUDE.md, IDEA.md.
1. Azure budget alert. API with `/health`, Dockerfile, deploy to Container Apps.
2. Azure SQL, schema and seed scripts, Dapper data access.
3. Agent with four read tools: unit history, building comparison, previous
   bills and payments, notes from similar cases. Call limit, per-call logging,
   token usage logged per run, structured final answer.
4. Human approval and idempotent ledger posting.
5. Application Insights and CI/CD with GitHub Actions.
6. Only if time remains: Full-Text Search on notes, 10–15 agent eval cases.

## Working rules

- Before each step: show the plan and wait for the owner's OK.
- Before creating any Azure resource: show the exact commands and the expected cost.
- Check current official docs before assuming limits, offers or versions.
- **No secrets in the repo or in the chat.** Tell the owner the command; the owner
  sets the key (user-secrets locally, Container Apps secrets in Azure).
- Every endpoint except `/health` requires simple auth (API key header). Endpoints
  that call the model are also rate limited, so nobody can burn the model credit.
- Simple first: no layers, interfaces or abstractions the project does not need.
- Only claim something works after running and verifying it.
- Before each commit: a subagent reviews the diff. Small commits. **No push unless
  the owner asks.**

## End of each step

- Explain in plain pt-BR what was done, why, and what the alternative was.
- Ask the owner 3 interview questions about the step and correct the answers.
- Update NOTES.md with what was actually deployed/published.
