# Crew Voice architecture review

Dec 11, 2026 · @Senuja\_Bodhinayake

## Summary

The proposed architecture (modular monolith, one App Service, one PostgreSQL database, strong anonymity design) is a good fit for Crew Voice. Four blockers must be resolved before development starts, because the architecture can't support what the design shows or promises.

| # | Blocker | Decision needed from |
| --- | --- | --- |
| 1 | The non-respondent report names people who didn't answer, but the design promises "nobody sees who answered, or who didn't" | Ashanka and HR |
| 2 | My voice needs to know which items are yours, but feedback threads use anonymous access codes | Ashanka and HR |
| 3 | Anonymous feedback endpoints let anyone, not only employees, send feedback | Ashanka (fixed by 2) |
| 4 | One-answer-per-person check is per survey, so recurring survey rounds can't be answered twice | Dev team |

The review is based on the architecture doc (`ARCHITECTURE.md`), the architecture diagram, the architecture meeting transcript, and every screen of the Crew Voice prototype (Employee and HR).

## Blockers

### 1. "Who didn't answer" breaks a promise the design makes

The design says "Results are totals only. You never see who answered, or who didn't." on HR Surveys, and "Nobody sees who answered, or who didn't." on employee Home, Surveys and the Teams post. The architecture includes `/api/users/non-respondents`, which names people who didn't answer.

- **Recommended fix:** remove the named report. HR sees only the response rate, which the design already shows.
- **Alternative:** if HR needs the list, change the wording on 5+ screens. This is a product decision, not a technical one.

### 2. My voice can't work with anonymous access codes

The design shows a signed-in employee seeing all their items, a "Seen" status, HR's reply, and "3 new" badges on Home and in the sidebar. The architecture stores feedback threads with no sign-in and one random code per thread, so the system can't know which items are yours. The code can't be kept on the device either: the signed-out screen promises "Nothing is kept on this device".

- **Recommended fix:** require sign-in to send feedback, and store only `HMAC(secret, oid)` on each item, never the `oid`. The secret lives in Key Vault. The app can list "your items", but a database admin can't tell whose they are.
- This is the same trust level the architecture already accepts for surveys: the app process sees identity briefly, the database never links it to content.

### 3. Anyone can send feedback without signing in

The sign-in screen promises "Signing in only confirms you work at Ascentic." With anonymous `/api/conversations` endpoints, anyone with the link could post fake feedback. The fix for blocker 2 solves this.

### 4. Recurring surveys break the one-answer check

The design has recurring surveys with rounds (Workload pulse round 4) and trends across rounds. The architecture checks participation with `HMAC(K_part, survey_id ‖ oid)`, which allows one answer per survey ever.

- **Fix:** add a round ID to that key, to `survey_respondents` and to `survey_response`. Results and trends are calculated per round.

## Gaps to close

These don't block the start, but each needs a decision or an extra detail in the architecture.

| Design shows | Architecture gap |
| --- | --- |
| Results appear once at least 7 people answer | Minimum group size isn't set. Make it 7 everywhere: results, exports, trends, topics. |
| Inbox: filter by type, topic and month; pin; mark as unread; topics | These need plain (unencrypted) fields on each item: type, month, topic, pinned, read by HR. Only the message text is encrypted. |
| Employee sees "Seen" once HR opens the item | HR's "Mark as unread" must not undo the employee's "Seen". Store them as two fields. |
| One reply per question; ideas and comments get no reply | Architecture builds multi-message threads with case assignment. Simplify to item + one optional reply. |
| One HR user ("For the Head of HR") | Architecture has HR, HR Admin, case owners and assignment. Start with one HR role. |
| HR copies the message and pastes it into Teams | Architecture lists Teams notifications and a reminder job. Neither has a sending channel in the MVP (email was ruled out in the meeting). Defer both. |
| Response rate = answers ÷ all employees | Needs the employee count from Microsoft Graph. Graph access and app role assignment need a tenant admin's consent: ask Ascentic IT early. |
| Survey link `crewvoice.ascentic.se/s/workload-pulse` that works once the survey opens | Add a short-link (slug) route that checks the survey is open. |
| Excel and CSV export | Matches the meeting decision: stream the file, no Blob Storage. |

## Why the architecture decisions were made

In plain words: one app split into four rooms (Users, Surveys, Responses, Conversations). Names live only in the Users room. Answers and messages are kept in locked boxes, and saved later in shuffled batches so nobody can match a person to an answer by time.

| Decision | Why it's a good choice |
| --- | --- |
| Modular monolith (one app, four modules) | A small team has one thing to deploy, monitor and pay for. Clear module lines let it split into services later if ever needed. Microservices now would add cost with no benefit. |
| One App Service, one PostgreSQL database | Cheapest, simplest setup that still scales to Ascentic's size. |
| A schema and a database login per module | If a bug in one module tries to read another module's tables, the database refuses. Guards against mistakes, not only bad actors. |
| No foreign keys or joins across schemas | Nobody can write one SQL query that connects "who" to "what". |
| Contracts rule: no method carries both an identity and content | Stops a developer from accidentally building a "who said what" function. |
| Envelope encryption with Key Vault | Database backups, dumps and admins see only scrambled data. The decryption key never leaves Key Vault. |
| HMAC blind indexes | The system can check "has this person already answered?" without storing who they are in readable form. |
| Batching, shuffling, dates only | Removes timing as a way to match a person to an answer. |
| Separate anonymous endpoint group | Anonymous requests physically can't carry a sign-in token. (See blockers 2 and 3.) |
| Minimal logging, identifiers scrubbed | Logs are a classic leak; this closes it. |

## Other risks and better options

### The in-memory buffer can lose answers

Answers wait in the app's memory for 30–60 minutes. App Service restarts the app on deploys, slot swaps (which the plan uses), platform updates and crashes, and every restart wipes the buffer. Participation is already recorded in Users, so the person shows as "answered" but their answer is gone and they can't resubmit.

- **Better option:** write the encrypted answer immediately to a staging table with no `oid` and no timestamp. The batch job shuffles it into the final table. Same timing protection, nothing lost on restart, and it works if the app scales out.

### Small batches aren't anonymous

In a quiet hour a batch may hold one answer. Flush only when a batch has at least 5 answers, or when the survey closes. Show results only at close, never live, so HR can't watch numbers change and work out what the last person answered.

### Contradictions inside the architecture doc

- **.NET version:** doc says .NET 11, diagram says .NET 8. .NET 8 support ended November 2026 and .NET 11 is a short-term (STS) release. Use **.NET 10 (LTS, supported to November 2028)**.
- **Background jobs:** stack table says Hangfire, §4 describes hosted services with Postgres advisory locks. Hosted services are enough for a few jobs. Hangfire adds its own tables and stores job inputs, which would then have to be kept free of content.
- **Email and Blob Storage:** the meeting ruled both out for now; the doc and diagram still list them.
- **Front ends:** the meeting mentioned two or three front ends, the doc says one SPA. One SPA with role-based sections is simplest. The HR portal can live at its own route.

### Heavier than the MVP needs

- **20 projects:** 5 projects × 4 modules. Two per module (Contracts + the rest in folders) keeps the same boundaries; NetArchTest still enforces them.
- **Cut for the MVP:** Teams and email notifications, the reminder job, Blob Storage, case assignment, the HR Admin role, the key rotation job (Key Vault keeps old key versions, so rotation can wait).

### Accepted residual risks

- Free text can identify the writer. Keep the UI warnings and apply the minimum group size to topics and future AI grouping.
- Network or VPN logs could correlate access times. Listed in the doc; acceptable for an internal tool.

## Recommended tech stack

The stack in the architecture doc is right, with the version and scope corrections above.

| Layer | Choice | Why |
| --- | --- | --- |
| Frontend | React + TypeScript + Vite, one SPA with Employee and HR sections, shared design-system package | Both portals share tokens, icons and components; the prototype's CSS variables (`cv-tokens.css`) carry over. Behind sign-in, so no SEO needs. |
| Data fetching and routing | TanStack Query + React Router | Caching and refetching keep badges ("3 new", "Seen", "2 open") current with little code. |
| Tilde animation | SVG + CSS, as in the prototype | Lightweight, respects reduced-motion settings, no extra runtime. |
| Sign-in | Microsoft Entra ID via MSAL, app role for HR | Single sign-on with the Ascentic account, no passwords stored. HR access is granted in Entra, not in code. |
| Backend | ASP.NET Core on .NET 10 (LTS), modular monolith | First-class support for Entra, Graph and Teams. |
| Database | Azure Database for PostgreSQL Flexible Server, EF Core, schema per module | Relational data (surveys, rounds, results, trends). `pgvector` makes later AI features easy. |
| Background jobs | .NET hosted services with Postgres advisory locks | Enough for batching and purging; no extra job store. |
| Hosting | One Azure App Service, Key Vault with Managed Identity, EU region (Sweden Central) | Same tenant as sign-in and Teams; EU region keeps employee data under GDPR. |
| Monitoring | Application Insights + OpenTelemetry, IP and identifiers scrubbed | See errors without logging who did what. |
| Teams | MVP: none (HR copies and pastes the message). Later: a Teams bot with Adaptive Cards | MVP ships without Teams integration work. Microsoft has been renaming its Teams bot SDKs, so confirm the current one before that work. |
| CI/CD and tests | GitHub Actions, Bicep, Playwright (end-to-end), xUnit, NetArchTest | Standard tools; the prototype's click-through flows become end-to-end tests. |

## Future: AI auto-grouping for HR

AI can later suggest topics for feedback and feed the "Top topics this month" strip on the Topics page. The MVP needs three small preparations so AI drops in without rework.

### How it works

1. **Embed:** a background job turns each new feedback text into an embedding (numbers that capture its meaning) and stores it next to the item.
2. **Group:** similar items are matched to HR's existing topics, or a periodic clustering run finds new themes.
3. **Name and summarise:** a language model writes a short name and summary per group.
4. **HR confirms:** AI only suggests a topic; HR accepts or changes it. HR corrections improve later suggestions.

### What to add then

| Need | Choice | Why |
| --- | --- | --- |
| AI model | Azure OpenAI or Claude via Microsoft Foundry, EU region | Stays in Ascentic's Azure tenant and region; data isn't used to train models. |
| Vector search | `pgvector` in the existing PostgreSQL database | No extra database to run. |
| AI jobs | Existing background jobs or Azure Functions | AI calls are slow and can fail; they mustn't block "Send". |

### Anonymity rules for AI

- Send only the message text: never the HMAC key, dates or anything identifying.
- Show a topic only when it has enough items (e.g. 3+). A group of one points to a person.
- Summarise themes; don't quote people word for word, because writing style can identify someone.
- Keep the design rule: unread items never get a topic, so HR reads each item without bias first.

### Prepare in the MVP

- A manual topic field on each item (already in the design).
- A "feedback submitted" event, even with nothing listening yet.
- PostgreSQL, so `pgvector` is available.

## Design contradictions to fix in the prototype

- **When results appear:** the HR survey page says "Results open when it closes", but one Results state says "still open, numbers update as people answer". Live numbers let HR work out what the last person answered. Recommendation: results open only when the survey or round closes.
- **Teams bot card:** the "After the MVP" bot card on board 8 still shows "66% of the crew have answered", which was removed from employee Home.

## What the team needs to learn

| Topic | Needed for |
| --- | --- |
| Modular monolith in .NET, NetArchTest | Keeping module walls real |
| ASP.NET Core endpoint groups, filters, authorization policies | Endpoint groups and role checks |
| EF Core with several DbContexts, schemas and per-module migrations | The data layer |
| PostgreSQL schemas, roles and grants, advisory locks | Per-module database security, run-once jobs |
| Microsoft Entra ID: app registrations, app roles, MSAL React, Microsoft Graph | Sign-in, HR role, employee count |
| Azure Key Vault, Managed Identity, envelope encryption (AES-GCM), HMAC | Encryption and blind indexes |
| .NET hosted background services | Batching and purge jobs |
| OpenTelemetry and Application Insights with scrubbing | Logging without leaks |
| Bicep, GitHub Actions, App Service deployment slots | Infrastructure and deployment |
| Anonymity basics: k-anonymity, timing correlation, differencing attacks | Knowing why the rules exist, so nobody breaks them by accident |
| Playwright | Privacy end-to-end tests |
| Later: embeddings, `pgvector`, prompt design | AI auto-grouping |
