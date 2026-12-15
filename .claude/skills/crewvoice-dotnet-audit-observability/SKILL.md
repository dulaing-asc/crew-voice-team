---
name: crewvoice-dotnet-audit-observability
description: Use this skill when the user asks to "audit HR actions", "add an audit log entry", "IAuditLog", "who did what", "hr_action", "add logging", "log an error", "Application Insights", "OpenTelemetry", "telemetry", "scrub logs", "privacy-safe logging", "alerts", "health checks", or asks how auditing, logging, tracing and monitoring work in the Crew Voice backend without leaking identities or content.
---

# Audit Logging and Observability

Two different things, with opposite rules:

- **HR audit log**: *who* (which HR person) did *what* (action + target) and *when*. Attributable on purpose, append-only, written in the **same transaction** as the action. Never contains employee data or content.
- **Telemetry and logs** (Application Insights via OpenTelemetry): errors and health only, **scrubbed**: no IPs, user ids, `oid`s, emails, keys, answers, feedback text, SQL text or request/response bodies.

Load `references/audit-observability-patterns.md` for:

1. **`IAuditLog`**: API, actions, targets, same-transaction write: plain SQL on the module's own connection, no `DbContext` mapping
2. **Audit table, grants and the append-only trigger** (decided: OD-3; open: OD-5)
3. **What to audit**
4. **Application Insights / OpenTelemetry setup**: levels, sampling, scrubbing processors
5. **Privacy-safe logging**: `LoggerMessage`, allowed fields, exceptions
6. **EF Core / Npgsql / ASP.NET Core settings**
7. **Alerts and health**
8. **Tests**

## How to use

1. HR action? → `auditLog.Record(AuditAction.X, "<type>:<id>")` before `SaveChangesAsync`.
2. Need a log line? → `LoggerMessage` source-generated method with only allowed fields (§5 of the reference).
3. Never log an object, a request, an exception message from the database, or anything employee-related.
4. `privacy-review` label for any logging/telemetry change.

## Decided (OD-3, PR #12) and one open point (OD-5)

`IAuditLog.Record` inserts into `audit.hr_action` with plain SQL on the module's own connection and transaction. Every module `_app` login has INSERT only on it, a trigger rejects UPDATE and DELETE, the app generates the row id (no `RETURNING`), and **no module `DbContext` maps the table**. HR Admin reads the log through the separate SELECT-only `audit_app` login. 

**Still open (OD-5):** who creates the table, trigger and grants (the interim draft proposes a deploy-time SQL migration run as `audit_owner`). Do not add the table or a migration to the repo until the tech lead approves it.
