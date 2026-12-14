# Specs

One numbered file per feature: `NNN-short-slug.md`. Copy `_template.md`.

**Status** (in the frontmatter) is one of:

| Status | Meaning |
|---|---|
| Draft | Being written. Do not build from it. |
| Approved | Approved (ISO review by Wasana). Safe to plan and build. |
| Implemented | Merged and deployed. Update it when behaviour changes. |

Rules:

- A spec has no open questions when it is approved.
- Every acceptance criterion is testable and becomes a test.
- The **Anonymity impact** section is mandatory. If a feature touches
  identity, response or message content, logging or telemetry, say how
  anonymity is kept.
- Link the GitHub issue (`Closes #n`) and the requirement IDs (CV-xx / PR-xx).
- Use synthetic examples only. No real names, answers or thread text.

Flow: spec → `/plan <spec>` → scaffold → tests → implement → verify.
Use the `spec` skill to draft one by interview.
