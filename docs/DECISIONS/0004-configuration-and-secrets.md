# ADR-0004: Configuration layering and secrets

- **Status:** Accepted
- **Date:** 2026-12-04
- **Requirements:** blueprint 0 (rules 6, 7), 10.1 to 10.3, SEC-002, SEC-008

## Context

The blueprint asks for a development `.env` file, an `.env.example` with placeholders, a defined configuration precedence, startup validation with a safe error, and OS-protected storage for production secrets. Two gaps needed a decision: which environment variables to read, and how the environment (Development or Production) is chosen.

## Decision

1. **Precedence** (later wins): built-in defaults → `appsettings.json` → `appsettings.Development.json` (Development only) → `.env` in the working directory (Development only) → documented `APP_*` process environment variables. Secrets are never read from this chain.
2. **Environment selection** comes only from the real process variable `APP_ENVIRONMENT`. Only `Development` (case-insensitive) selects Development; anything else, including a missing value, means **Production**. The `.env` file cannot change the environment, so a stray `.env` on an installed system has no effect. Visual Studio's launch profile and `scripts/run.ps1` set it for developers. This departs from the blueprint's `.env.example`, which listed `APP_ENVIRONMENT` in the file.
3. **Allow-list**: only `APP_LOG_LEVEL`, `APP_DATABASE_PATH`, `APP_SIMULATOR_ENABLED` and `APP_SIMULATOR_PROFILE` are mapped into configuration. All other environment variables are ignored, so unrelated secrets cannot enter configuration or logs.
4. **`.env` parser** is deliberately strict: `KEY=VALUE`, comments, optional quotes; no expansion, no multi-line values, 64 KB limit, duplicate keys rejected. Errors report the line number only, never content.
5. **Validation**: `AppSettings` is validated at startup (`ValidateOnStart`). On failure the shell shows the failing setting names (never values) and exits with code 1.
6. **Production secrets** (Phase 3 onwards) use Windows DPAPI or Credential Manager with restrictive ACLs, and keys are never stored beside encrypted data.

## Consequences

Configuration behaviour is predictable and covered by tests (`AppConfigurationBuilderTests`, `DotEnvParserTests`, `AppSettingsValidatorTests`). Adding a new environment-configurable setting needs one line in `EnvironmentVariableMap` and in `.env.example`, and the repository-policy test keeps the two in step.
