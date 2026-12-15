---
name: crewvoice-dotnet-endpoints
description: Use this skill when the user asks to "add an endpoint", "add a route", "add an API endpoint", "expose via HTTP", "map a request", "add a GET/POST/PUT/DELETE endpoint", "protect an endpoint", "require the HR role", "return ProblemDetails", "register endpoints", or asks how the Api layer, Minimal APIs, route groups or role-based authorization work in the Crew Voice backend.
---

# Api Layer: Minimal API Endpoints

Guides HTTP endpoints in a module's `<Module>.Api` project: Minimal APIs, route groups with role-based policies, `TypedResults`, and `ProblemDetails` that never echo request content.

Load `references/endpoints-patterns.md` for:

1. **File structure**: one `<Module>Endpoints.cs` per module, `Map<Module>Endpoints()` extension
2. **Route groups and policies**: employee vs HR groups, deny-by-default
3. **Result → `TypedResults` / `ProblemDetails` mapping**
4. **Request/response records**: what may and may not appear in a response
5. **Registration**: `MapEndpoints()` in the Host
6. **Project dependencies**

## How to use

1. Load `references/endpoints-patterns.md`.
2. Pick the group: **Employee** (`Policies.Employee`) or **HR** (`Policies.Hr`). Route prefix for HR is pending D-8; examples use diagram A's resource routes.
3. Command (POST/PUT/DELETE) or query (GET)?
4. Add the request record and the endpoint lambda; map the `Result` with `ToProblem()`.
5. New module? Add `app.Map<Module>Endpoints()` to the Host's `WebApplicationExtensions.cs`.
6. Add API tests: happy path, each error, wrong role (403), no token (401), and for employee-owned data, someone else's id (404).

Canonical: **Surveys** (HR group, CRUD) and **Responses** (employee submit returning `204` with no ids).

## Non-negotiables

- Every endpoint has an explicit policy; the fallback policy denies anonymous access.
- Responses never contain participation keys, owner keys, `key_version`, ciphertext, Entra `oid`s or emails, and employee endpoints never return another person's data.
- `ProblemDetails` carry the error code and a fixed message: no request values, no exception text.
- URLs carry no personal identifiers or keys.

## Conflict note (C-3)

`.claude/rules/anonymity.md` describes an anonymous `/api/conversations/*` group that rejects `Authorization` headers. These skills follow the diagrams: feedback is sent **signed in** and protected by `Policies.Employee`, with anonymity coming from the owner index. Don't build the anonymous group unless the team resolves C-3 that way.

---
Adapted from the `dotnet-backend-modular-monolith-presentation-endpoints` skill in [ashankasr/modular-monolith-eventdriven](https://github.com/ashankasr/modular-monolith-eventdriven) (commit `07ae4c1`). See `.claude/skills/ATTRIBUTION.md`.
