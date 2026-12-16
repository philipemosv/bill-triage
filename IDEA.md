# bill-triage — one-page idea

## Problem

Residential buildings pay dozens of utility bills (water, electricity) every month,
per unit and for common areas. Some are wrong: a reading error that triples the
amount, the same bill charged twice, a late fee applied to an already paid bill.
Today someone has to spot these by eye in a spreadsheet, dig through months of
history to decide if it is really wrong, and then remember to fix it. Mistakes are
either paid silently or caught weeks later.

## Who suffers

- **Property managers / building administrators**: hours per month of manual
  checking, and they are blamed when a wrong bill is paid.
- **Residents**: pay inflated condo fees, or get a surprise charge.
- **Finance / accounting**: adjustments made ad hoc, with no trail of why.

## In scope (v1)

- Rule-based flagging in code: amount far above the unit's history; possible
  duplicate (same unit, provider, period and amount).
- An agent that investigates a flagged bill using four read-only tools (unit
  history, building comparison, previous bills and payments, notes from similar
  cases), explains its findings and proposes **release**, **hold** or **credit**.
- Human approval step; approved adjustments posted idempotently to an
  append-only ledger.
- Fake seed data covering normal bills, high consumption, a real duplicate, and a
  legitimate repeated charge (so the agent must not flag everything that repeats).
- Deployed on Azure (Container Apps + Azure SQL), with logs/telemetry and CI/CD.

## Out of scope (v1)

- Real data, real providers, OCR of PDF bills, bank/payment integration.
- A UI (API + Swagger/HTTP files only).
- Multi-tenant, roles and user management (single API key).
- The agent executing anything by itself.

## How to measure if it worked

- **Detection**: on the seeded data, every planted problem is flagged and the
  legitimate repeated charge is not wrongly proposed for credit.
- **Agent quality** (eval set is a stretch goal, step 6): on 10–15 eval cases, proposed action matches the expected one;
  explanations cite the data the tools returned (no invented numbers).
- **Safety**: zero writes outside the approval endpoint; repeating an approval
  never creates a second ledger row.
- **Cost/latency**: tool calls per run stay under the limit; token usage per
  triage is logged, so cost per triage can be computed and should stay within cents.

## What production would still need

- Real identity (Entra ID), per-user authorization and audit of who approved what.
- Bill ingestion (provider APIs or OCR) and integration with payments/accounting.
- Secrets in Key Vault with managed identity instead of app-level secrets.
- Larger eval set run in CI, monitoring for prompt/model drift, and fallback when
  the model provider is down.
- Data retention / LGPD review, backups and a non-pausing database tier.
