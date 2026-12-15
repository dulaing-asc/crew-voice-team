---
name: crewvoice-dotnet-anonymity
description: Use this skill for any Crew Voice backend change that touches employee answers, feedback, participation, "has this person answered", "My voice", results, thresholds, exports or data retention. Triggers include "participation key", "part_key", "ownership key", "owner index", "duplicate prevention", "one answer per round", "who answered", "anonymous", "unlinkable", "shuffle answers", "minimum group size", "results threshold", "7 answers", "delete participation", "retention", "identity separation", or "is this privacy-safe".
---

# Anonymity: Identity Separation, Keys, Retention and Thresholds

Crew Voice's promise: **nobody can link a person to what they answered or wrote, and HR sees totals and shuffled written answers only after a round closes with at least the minimum group size.** This skill is how the backend keeps that promise structurally.

Load `references/anonymity-model.md` for:

1. **Threat model**: who must not learn what (HR, DBA, developer, log reader, other employees)
2. **Identity separation**: where identity exists, and the only ways it crosses a boundary
3. **Survey participation**: `part_key`, atomic participation + staging, duplicate prevention per round
4. **Round close**: shuffle, delete participation, release only at n ≥ minimum group size
5. **Feedback ownership**: `owner_key`, owner index, access checks, "Seen" vs HR unread
6. **Time and order**: dates only, UUIDv4, no insertion-order reads, residual `xmin` risk
7. **Data retention**: what is deleted when
8. **Thresholds and differencing**
9. **Review checklist**

## Mandatory rules

1. Never persist a raw employee identifier (`oid`, UPN, email, name) with, or anywhere near, responses or feedback. Identity is stateless and stores nothing.
2. Never expose participation keys, ownership keys or content in logs, telemetry, errors, job arguments or API responses.
3. Separate HMAC secrets per purpose (participation ≠ ownership ≠ envelope seal).
4. Participation and encrypted answer staging are written atomically, in one Responses transaction.
5. Duplicate prevention is per survey **round** (`UNIQUE (round_id, part_key)`).
6. An employee can only reach their own feedback; anything else is `404`.
7. Anonymous entities inherit no timestamp or identity audit fields.
8. Module boundaries and these rules are enforced by NetArchTest and privacy tests (`crewvoice-dotnet-testing`).

## How to use

1. Load `references/anonymity-model.md`.
2. Answer the §9 checklist for the change and write the answers into the spec's / PR's anonymity impact.
3. When unsure, stop and ask. Don't guess on privacy.
4. Add the `privacy-review` label.

## Conflict note

The merged `.claude/rules/anonymity.md` follows the older draft (participation in `users.survey_respondents`, never in the same transaction as the response; anonymous access-code conversations). This skill follows the diagrams and the team brief (conflicts **C-1, C-3, C-4, C-6, C-8** in `crewvoice-dotnet-architecture/references/open-decisions.md`). Rules that agree in both are applied as written: date-only timestamps, UUIDv4, scrubbed telemetry, configured threshold, synthetic test data, no `EnableSensitiveDataLogging`.
