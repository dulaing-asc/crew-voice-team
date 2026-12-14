---
name: spec
description: Interview the developer and write a Crew Voice feature spec in docs/specs/NNN-slug.md from the template. Use when asked to spec, define, or write requirements or acceptance criteria for a feature or user story.
---

# Write a spec

1. Read `docs/specs/README.md`, `docs/specs/_template.md` and the newest
   file in `docs/specs/` to get the next number.
2. Ask the developer short, targeted questions until nothing is assumed:
   goal, who uses it, requirement IDs, issue number, modules, edge cases,
   non-goals. Ask one group of questions at a time.
3. Always ask the anonymity questions: does it touch identity, response or
   message content, logging or telemetry? Which schema holds what? Does any
   Contracts method carry both an `oid` and content?
4. Write acceptance criteria in Given/When/Then form. Each must be
   testable. Reject vague ones ("fast", "easy").
5. Save as `docs/specs/NNN-slug.md` with `status: Draft`.
6. List open questions. Do not set `Approved`; a human approves (ISO review).
7. Use synthetic examples only.
