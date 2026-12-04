# ADR-0001: Record architecture decisions

- **Status:** Accepted
- **Date:** 2026-12-04

## Context

The blueprint requires that design decisions, assumptions and open questions are kept distinct (sections 0 and 2) and that documentation is updated when decisions change. Decisions will be made by different people and AI agents over many months.

## Decision

Record each significant decision as a short Markdown ADR in `docs/DECISIONS`, using `template.md`. Label claims with the blueprint's evidence labels (Documented, Observed, Proposed, Assumption, Unknown). Accepted ADRs are not rewritten; a new ADR supersedes them.

## Consequences

Reviewers can see why the code looks the way it does. The cost is a few minutes per decision.
