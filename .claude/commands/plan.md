---
description: Turn an approved spec into an implementation plan
argument-hint: <spec number or path, e.g. 001>
---

Plan the implementation of spec `$ARGUMENTS`.

1. Find the spec in `docs/specs/`. Read it fully. If its status is not
   `Approved`, or it has open questions, stop and say so.
2. Read `docs/local/ARCHITECTURE.md` sections that apply, and
   `.claude/rules/`.
3. Produce a plan with: modules and Contracts touched, new or changed
   endpoints, data and migrations (which schema), background jobs, and the
   test for each acceptance criterion.
4. State the anonymity impact and whether `privacy-review` is needed.
5. Split into steps that each fit one pull request (under about 400 lines).
6. List risks and anything the spec leaves unclear.

Do not write code. Wait for approval of the plan.
