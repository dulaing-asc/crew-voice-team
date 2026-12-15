# Anonymity Model: Complete Reference

---

## 1. Threat model

| Actor | Has | Must not learn |
|---|---|---|
| HR user | HR portal, results, inbox | Who answered what; who wrote which item; which items share an author; results below the minimum group size; live counts during a round |
| Database admin / backup reader | All tables, backups | Any link from a person to an answer or item (identity isn't stored; keys are HMACs; content is encrypted) |
| Developer / log or telemetry reader | Logs, App Insights, Hangfire dashboard | Identifiers, keys, content |
| Another employee | Own token | Anything about someone else's items or answers |
| The running app | Identity during a request | Keeps identity in memory for the request only; never persists it |

Accepted residual risks (to be signed off, D-21): live DBA observation of `xmin` within an open round; backups retaining deleted participation rows for the backup window; network/VPN logs; self-identifying free text (UI warning only); a process that briefly holds identity and answers in memory during one submit request.

---

## 2. Identity separation

```
Entra token ──► Identity module (stateless)
                 ├─ ICurrentUser: roles, HR actor (HR only)
                 ├─ part_key  = HMAC(K_part,  "crewvoice:participation:v{n}" ‖ round_id ‖ oid)
                 ├─ owner_key = HMAC(K_owner, "crewvoice:owner:v{n}" ‖ oid)
                 └─ Graph: employee count (+ list in memory for reminders after the MVP, D-4)
                        │ pseudonymous keys only
                        ▼
      Responses (part_key)          Feedback (owner_key)          Surveys (nothing about people)
```

- The employee `oid` exists only inside Identity's code, in memory, for the current request. **No table stores it**: not even a `users` table (rule 1 in `CLAUDE.md`).
- Keys leave Identity only as `ParticipationKey` / `OwnerKey` objects to the module that stores them.
- HR identities are different on purpose: HR actions are accountable (`ICurrentUser.HrActor` → audit log only).
- Contracts rule: no method takes or returns both an employee identity and content; no method returns an employee `oid`.

---

## 3. Survey participation (submit)

```
1. ISurveyCatalog.GetOpenRoundAsync(roundId)                → Surveys
2. validate answers; pad + envelope-encrypt payload          → no identity involved
3. IParticipationKeys.ForRoundAsync(roundId)       → Identity
4. Responses, ONE transaction:
     pg_advisory_xact_lock(round)
     re-check round open (close job flips Open → Closing first)
     EXISTS participation(round_id, part_key)? → 409 AlreadyAnswered
     INSERT participation(id v4, round_id, part_key, key_version)
     INSERT response_staging(id v4, round_id, encrypted_payload)      ← no key, no time
   COMMIT
5. 204 No Content
```

**Why one transaction:** if staging were written without participation, a person could answer twice; if participation were written without staging (crash, restart), the person would show as "answered" with their answer lost. The review rejected the in-memory buffer for exactly this reason; the rules now use `response_staging` too.

**Why per round:** recurring surveys have several rounds; the key includes `round_id`, so the same person gets a different, unlinkable key in each round (`part_key` is per round in the rules too).

**Why the staging row is still unlinkable to a person:**
- `participation` holds an HMAC, not an identity; reversing it needs `K_part` and a candidate `oid`.
- `response_staging` has no key column and no time column.
- Both are deleted/rewritten at close (§4), so the window where same-transaction metadata (`xmin`) pairs them is the open round only.

"Have I answered?" (`GET …/participation`) = `EXISTS participation(round_id, part_key)` → `{ answered: bool }`. After close, participation is gone; the UI shows the round as closed.

---

## 4. Round close

Run by the Hangfire close job (`crewvoice-dotnet-background-jobs`), in this order:

1. **Surveys:** `Open → Closing`. From now on submissions fail under the advisory lock.
2. **Responses, one transaction, under the same advisory lock:**
   - if `round_result` exists → done (idempotent)
   - decrypt every staging row of the round; compute aggregates
   - insert into `response` in **cryptographically random order** (`RandomNumberGenerator`-based Fisher–Yates), with **new** UUIDv4 ids, re-encrypted (new nonces; per-round DEK)
   - delete the round's `response_staging` rows
   - delete the round's `participation` rows
   - insert `round_result(round_id, response_count, aggregate_results)`
3. **Surveys:** `Closing → Closed`.

After close: nothing links any person to any answer, not even pseudonymously. HR can read results only if `response_count ≥ MinimumGroupSize`.

---

## 5. Feedback ownership (Feedback)

### Send
```
owner_key = IOwnerKeys.CurrentAsync()
item = Item.Send(id v4, type, today, Encrypt(text))           ← no author column
index = owner_index WHERE owner_key = @owner_key  (xmin concurrency token)
ids = index is null ? [] : Decrypt(index.encrypted_item_ids)
ids += item.id ; index.encrypted_item_ids = Encrypt(shuffle(ids))
SaveChanges (item + index, one transaction); retry on concurrency conflict
```

### Read (My voice)
```
owner_key → owner_index → Decrypt(ids) → load items (+ replies) by id → decrypt → return
```

### Access check
`GET /api/feedback/{itemId}` for an employee: allowed only if `itemId ∈ Decrypt(caller's index)`. Otherwise `404`, the same as a non-existent id. Never accept an owner key, item list or "author" from the client.

### Why an index and not an `owner_key` column on `item`
A column would let anyone with database access group items by author (`GROUP BY owner_key`) even without knowing who the author is. The encrypted list only opens with the app's key, item by item, for the signed-in owner.

### "Seen" and HR unread
- `hr_opened_on` (date) is set the first time HR opens an item and never cleared: drives the employee's "Seen".
- `hr_unread` is HR's own flag; "Mark as unread" changes only this.

### Key rotation for owner keys
Owner keys change when `K_owner` rotates. `CandidatesAsync()` returns current + previous versions; when an index is found under an old version, re-key it to the current version in the same transaction (lazy migration at the owner's next sign-in).

---

## 6. Time and order

| Rule | Why |
|---|---|
| Anonymous entities implement `IAnonymousEntity`, have no `DateTime`/`DateTimeOffset`/`TimeOnly` properties | Per-row times let anyone match a submission to a sign-in or a Teams message |
| Dates as `DateOnly` from `IClock.Today` only where the product needs them (`sent_on`, `hr_opened_on`, `replied_on`) | Day granularity is the agreed resolution |
| Ids are UUIDv4 from `IIdGenerator`; never `Guid.CreateVersion7()`, sequences or identity columns | v7 and sequences encode time/order |
| No `ORDER BY` on insertion order, `ctid`, `xmin` or ids for anonymous tables; written answers are returned in shuffled order | Order leaks timing |
| No `created_at` defaults, triggers or audit columns on anonymous tables | Same |
| Base classes never add timestamps implicitly | `BaseDbContext` stamps only `IAuditable` |

Residual (D-21): rows written in one transaction share `xmin`; a DBA watching the live database during an open round can pair a `participation` row with its `response_staging` row, and an `owner_index` update with the newest `item`. Mitigated for surveys by the close-time rewrite; for feedback it remains. Disclose it; don't claim otherwise.

---

## 7. Data retention

| Data | When removed | Decided? |
|---|---|---|
| `participation` | At round close (same transaction as the shuffle) | Yes |
| `response_staging` | At round close | Yes |
| `response`, `round_result` | Not specified | D-19 |
| Rounds closing below the threshold | Answers kept encrypted, never shown | D-20 |
| Feedback items, replies, owner index | Not specified | D-19 |
| Hangfire job history | Short expiry; IDs-only arguments anyway | D-10 |
| App Insights | Workspace retention; contains no identifiers by design | D-19 |
| PostgreSQL backups / PITR | Platform retention window; still contain deleted participation until they expire | D-21 |

Never add "soft delete" flags to participation or staging: deletion must be real.

---

## 8. Thresholds and differencing

- `AnonymityOptions.MinimumGroupSize` from configuration (`Anonymity:MinimumGroupSize`), default 7, validated at startup (≥ 2). Never hard-code `7` in logic.
- Results, written answers, exports and trends are shown only when the group behind them has at least that many responses. Below it: `released: false` and **no numbers at all** (not "fewer than 7", not percentages).
- Results only after close, never live: live counts let HR deduce the last person's answer.
- No filters or breakdowns in the MVP. If added, no combination of filters may isolate fewer people than the threshold, including by subtracting two overlapping allowed groups (differencing). Add a test for overlapping cohorts.
- Response rate = `response_count / eligible_employee_count` (count from Graph at round open); shown only after close.
- Topics and future AI grouping: a topic with fewer items than the threshold isn't shown as a group.

---

## 9. Review checklist

- [ ] Does any table, column, log, metric, trace, error, job argument or response hold an employee `oid`, UPN, email or name? (must be **no**)
- [ ] Are participation/owner keys only in their own tables, never in responses, logs or URLs?
- [ ] Separate HMAC secret and domain-separation prefix per purpose?
- [ ] Participation + staging in one transaction; duplicate check per round under the advisory lock?
- [ ] Anonymous entities: `IAnonymousEntity`, UUIDv4, `DateOnly`, no timestamps, no ordering by insertion?
- [ ] Employee-owned resources checked against the owner index, `404` otherwise?
- [ ] Results/exports gated by the configured minimum group size, only after close?
- [ ] Contracts: no identity + content in one method?
- [ ] Deletions at close are real deletes inside the close transaction?
- [ ] Tests: schema scan, log capture, response-body scan, duplicate, atomicity, threshold, ownership (`crewvoice-dotnet-testing` §6)?
- [ ] Depends on C-*/D-* items? Asked?
- [ ] `privacy-review` label added?
