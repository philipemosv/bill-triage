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
