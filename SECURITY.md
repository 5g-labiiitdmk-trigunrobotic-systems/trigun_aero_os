# Security policy

## Reporting a vulnerability

Report suspected vulnerabilities privately to the repository owner through GitHub's private vulnerability reporting, not in a public issue. Include steps to reproduce and the affected commit.

## Development rules

- Never commit secrets, passwords, tokens, private keys or certificates. `.gitignore` blocks the common file types and `scripts/verify-environment.ps1` checks the Git index; the architecture tests also scan for private-key material.
- `.env` is for development values only and is ignored by Git. `.env.example` holds placeholders only.
- A `.env` file is not a production secret store. Production secrets use Windows DPAPI or Credential Manager, with restrictive ACLs, and keys are never stored beside the data they protect.
- Configuration errors name the setting but never print its value. Never log environment variables, passwords, tokens or key material.
- Only the documented `APP_*` variables are read from the environment.
- Every NuGet package is pinned in `Directory.Packages.props` with a committed `packages.lock.json`. NuGet audit runs on restore and CI fails on known-vulnerable packages.
- Real flight operations are never part of development testing. Use unit tests, simulators and recorded data.

## Review checklist

The blueprint's security checklist (section 11.3) is the release gate. Phase 1 covers: no committed secrets, `.env` ignored, `.env.example` placeholders only, and dependency vulnerability checks in CI.
