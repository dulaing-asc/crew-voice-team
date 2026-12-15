---
name: crewvoice-dotnet-background-jobs
description: Use this skill when the user asks to "add a background job", "schedule a job", "recurring job", "Hangfire", "open rounds on schedule", "close a round", "close-round job", "shuffle answers at close", "release results", "send reminders", "retry a job", "make a job idempotent", "prevent concurrent runs", "batch processing", or asks how scheduled work and the survey round lifecycle run in the Crew Voice backend.
---

# Background Jobs: Hangfire and the Round Lifecycle

Scheduled work runs in **Hangfire** inside the same App Service as the API, with PostgreSQL storage. The jobs drive the survey round lifecycle: open due rounds, close due rounds (shuffle, delete participation, compute results, release at the minimum group size) and, pending D-4, reminders.

Load `references/jobs-patterns.md` for:

1. **Hangfire setup**: storage, server, dashboard, options
2. **Where jobs live**: module jobs vs cross-module jobs in the Host
3. **Round lifecycle**: Scheduled → Open → Closing → Closed, and the jobs around it
4. **Close-round job**: steps, locking, idempotency
5. **Batching**: one round per job, streaming, Graph paging
6. **Concurrency**: `DisableConcurrentExecution`, advisory locks, submit-vs-close race
7. **Idempotency and retries**
8. **Reminder job** (pending D-4)
9. **Privacy rules for jobs**
10. **Testing jobs**

## How to use

1. Load `references/jobs-patterns.md`.
2. A job argument is an **id** (round id) or nothing. Never a key, identity, name, email or content.
3. Every job must be safe to run twice, run late, or crash halfway.
4. Cross-module jobs call **Contracts only**.

## Conflict note (C-2, D-10)

The merged `backend/CLAUDE.md` and `backend-modules.md` say jobs are hosted services with a Postgres advisory lock. The team brief and diagram A specify **Hangfire**, which this skill follows (C-2). The advisory-lock idea is kept for the submit-vs-close race. Hangfire's storage schema/role is open (D-10).
