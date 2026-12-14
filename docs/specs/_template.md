---
id: NNN
title: <short title>
status: Draft            # Draft | Approved | Implemented
issue: "#<number>"
requirements: [CV-xx]
modules: [users]         # users | surveys | responses | conversations | blocks | web
---

# NNN <title>

## Goal
One or two sentences: what changes for whom, and why.

## User stories
- As a <employee | HR admin>, I want <goal>, so that <benefit>.

## Acceptance criteria
Each one is testable and maps to a test.
- [ ] AC1: Given <context>, when <action>, then <result>
- [ ] AC2: ...

## Anonymity impact
Required. Does this touch identity (`oid`), response or message content,
logging or telemetry? Which schema holds what? Does any Contracts method
carry both an `oid` and content (it must not)? Is `privacy-review` needed?

## Design notes
Modules and Contracts involved, endpoints, data, background jobs. Keep short.

## Non-goals
What this spec deliberately does not cover.

## Open questions
Must be empty before status becomes Approved.
