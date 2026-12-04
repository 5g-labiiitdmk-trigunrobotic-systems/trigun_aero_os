# ADR-0005: Build quality gates and CI

- **Status:** Accepted
- **Date:** 2026-12-04
- **Requirements:** blueprint 13.4, 13.5, 15.2, Phase 1 acceptance

## Context

Phase 1 acceptance: a clean checkout builds, tests run in CI, no secrets in the repository. The Definition of Done says no new unexplained warnings.

## Decision

- `Directory.Build.props` turns on nullable reference types, .NET analyzers at `latest-recommended`, `EnforceCodeStyleInBuild`, deterministic builds and **warnings as errors**. `.editorconfig` holds the style rules; security analyzers such as CA2100 (SQL injection) are errors.
- Suppressions are allowed only with a comment saying why (currently CS1591 for missing XML docs, CA2007 for `ConfigureAwait`, and CA1707 in test projects for underscore test names).
- Scripts in `scripts/` are the single way to build: `verify-environment`, `build`, `test`, `format`, `run`. CI calls the same scripts, so local and CI builds match.
- CI runs on **GitHub Actions, `windows-latest`**, for every pull request and push to `main`: environment and secret check, locked restore and Release build, format verification, tests with coverage, vulnerable-package check, and test results uploaded as an artifact. The workflow token is read-only.
- `EnableWindowsTargeting` lets developers on Linux or macOS build the whole solution and run non-UI tests. Only Windows runs the shell.

## Consequences

Warnings cannot accumulate. A new analyzer rule in an SDK update can break the build; fix it or suppress it with a reason. Packaging, signing and release workflows come in Phase 9.
