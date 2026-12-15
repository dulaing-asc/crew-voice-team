# Crew Voice commit and branch guidelines

Dec 11, 2026 · Tharindu

Every change reaches `main` through a short-lived branch and a reviewed pull request linked to a user story, so the history stays deployable and traceable for ISO audits.

## Backlog issues and tasks

Work is tracked in GitHub Projects at user-story level: every branch and pull request starts from an approved issue, and tasks are optional sub-issues or checklists inside a story.

### Issue hierarchy

| Level | What it is | Title format | Example |
|---|---|---|---|
| Feature | A P0 capability grouping several stories | `[Feature] <capability> (<requirement IDs>)` | `[Feature] Anonymous 1:1 follow-up (CV-03, CV-04)` |
| User story | One slice of user value, finished in 1 to 3 days; the unit Ashanka assigns | `As a <role>, I want <goal>` | `As an HR admin, I want to reply to a feedback thread` |
| Task | Optional technical step inside a story | Imperative verb phrase | `Add HrDirectory contract to Users module` |
| Bug | Defect in merged code | `[Bug] <what is wrong>` | `[Bug] Results shown below the 7-response threshold` |
| Tech item | Work with no direct user value: infra, CI, spike | `[Tech] <outcome>` | `[Tech] EF migration bundle in deploy workflow` |

Use sub-issues to link stories to their feature and tasks to their story.

### User story template (`.github/ISSUE_TEMPLATE/user-story.md`)

```markdown
## Story
As a <employee | HR admin>, I want <goal>, so that <benefit>.

## Requirement
CV-xx / PR-xx

## Acceptance criteria
- [ ] Given <context>, when <action>, then <result>
- [ ] ...

## Privacy impact
Does this story touch identity, response or message content, logging or
telemetry? If yes, how is anonymity kept?

## Module(s)
identity | surveys | responses | feedback | audit | blocks | web

## Out of scope
```

Bugs use a template with steps to reproduce, expected and actual result, and environment. Tech items state the outcome and how it will be checked.

### Project fields and labels

| Field | Values |
|---|---|
| Status | Draft, Awaiting approval, Ready, In progress, In review, Done |
| Priority | P0, P1, P2 (from the requirements) |
| Module | Users, Surveys, Responses, Conversations, BuildingBlocks, Front end, Platform |
| Phase | 0 Skeleton, 1 Thin slice, 2 Features, 3 Hardening |
| Size | S (under 1 day), M (1 to 2 days), L (3 days; split if larger) |
| Labels | `story`, `bug`, `tech`, `privacy-review`, `blocked` |

### From draft to done

1. Draft the story, by hand or with Claude, from the requirements document.
2. Trim it: remove generated filler, keep only the story, criteria, privacy impact and scope. Aim for a page or less.
3. Move it to Awaiting approval; Wasana approves it for ISO compliance.
4. When it meets the definition of ready, move it to Ready; Ashanka assigns it, one assignee per story.
5. Create the branch from the issue (its number goes in the branch name) and move the story to In progress.
6. The pull request says `Closes #<number>`, which moves the story to Done on merge.

**Definition of ready:** approved by Wasana, acceptance criteria testable, privacy impact answered, size S or M, dependencies linked.

**Definition of done:** acceptance criteria met, tests pass, pull request reviewed and merged, deployed to the shared environment, and `privacy-review` items signed off.

Never put real employee names, survey answers, thread text or secrets in an issue or comment; use synthetic examples.

## Branching model

We use trunk-based development: `main` is the only long-lived branch, is always deployable, and GitHub Actions deploys it.

1. Pull the latest `main` and branch from it.
2. Keep the branch alive for two working days at most; split bigger stories into several pull requests.
3. Rebase on `main` at least once a day (`git pull --rebase origin main`).
4. Open a draft pull request early so others can see the work.
5. Merge through a pull request only, then delete the branch.

Protection rules on `main`:

- Pull request required, with at least one approval from someone other than the author
- Build, tests, lint, secret scan and EF migration bundle checks must pass
- Branch must be up to date with `main` before merging
- No direct pushes, no force pushes, no deletion
- Linear history (squash merge only)
- Signed commits required (proposed, for ISO traceability)

## Branch naming

Name branches `<type>/<issue-number>-<short-slug>`, all lowercase with hyphens and at most 50 characters, so every branch traces to a GitHub Projects issue.

Avoid personal names, dates and vague slugs such as `fix/stuff` or `feat/tharindu-work`.

| Type | Use for | Example |
|---|---|---|
| `feat` | A new user-facing capability | `feat/42-survey-builder-publish` |
| `fix` | A bug fix | `fix/57-threshold-suppression-rounding` |
| `refactor` | Code change with no behaviour change | `refactor/61-extract-survey-catalog-contract` |
| `test` | Tests only | `test/64-responses-batch-flush` |
| `docs` | Documentation, ADRs, skill files | `docs/12-backend-skill-file` |
| `chore` | Dependencies, tooling, config | `chore/18-upgrade-efcore` |
| `infra` | Terraform and Azure resources | `infra/9-key-vault-managed-identity` |
| `ci` | GitHub Actions workflows | `ci/10-ef-migration-bundle-step` |
| `hotfix` | Urgent fix to production | `hotfix/88-anon-header-rejection` |

## Commit messages

Commits follow [Conventional Commits](https://www.conventionalcommits.org/) with the module as the scope: `<type>(<scope>): <subject>`.

```text
feat(surveys): version published question packs

A published pack is now immutable; editing creates a new version so
recurring surveys keep comparable trends. Responses store the version
by value, with no cross-schema foreign key.

Refs #42
```

**Types** match the branch types above. Add `!` after the scope for a breaking change to a contract or API, for example `feat(identity)!: rename IParticipationKeys.ForRound`, and explain it in a `BREAKING CHANGE:` footer.

### Scopes

| Scope | Covers |
|---|---|
| `identity` | Identity module (stateless) |
| `surveys` | Surveys module |
| `responses` | Responses module |
| `feedback` | Feedback module |
| `audit` | Audit schema and `IAuditLog` |
| `blocks` | BuildingBlocks: auth, anonymity guard, crypto, logging, jobs |
| `web-employee` | Employee portal entry point |
| `web-admin` | Admin portal entry point |
| `web` | Shared front-end code and UI components |
| `db` | EF Core migrations |
| `infra` | Terraform |
| `ci` | GitHub Actions |

### Rules

- Subject in the imperative ("add", not "added"), lowercase, no full stop, at most 72 characters.
- Body explains why, not what; wrap at 72 characters.
- Footer links the issue: `Refs #42` while work continues, `Closes #42` in the final change.
- One logical change per commit. Formatting changes go in their own commit.
- Code generated with Claude is still yours: review it, remove noise, and write the message yourself. A `Co-authored-by` trailer is optional.
- Never mention employee names, survey answers or thread contents in a commit message.

## Pull requests and merging

Keep pull requests under about 400 changed lines, squash-merge them, and use the pull request title as the final commit message, so `main` reads as one Conventional Commit per story slice.

- **Title:** a valid Conventional Commit, for example `feat(feedback): mark item as replied`.
- **Description:** fill in the template below.
- **Reviewers:** at least one teammate. Ashanka also reviews changes to module contracts, BuildingBlocks, encryption or the anonymous endpoint group (enforce with a `CODEOWNERS` file).
- **Reviews:** respond within one working day; resolve every comment before merging.
- **Merge:** the author merges after approval and green checks, then deletes the branch.

### Pull request template (`.github/pull_request_template.md`)

```markdown
## Story
Closes #

## What and why

## How it was tested

## Checklist
- [ ] No identity (oid, email, name) stored, logged or passed alongside
response or message content
- [ ] Module talks to other modules only through their Contracts project
- [ ] No secrets, connection strings or real employee data in the diff
- [ ] EF migration included and reviewed (or not needed)
- [ ] Terraform plan attached (or not needed)
- [ ] Screenshots for UI changes (or not needed)
```

## Migrations, infrastructure and privacy

Schema, infrastructure and privacy-sensitive changes get stricter handling because they are hard to undo.

### EF Core migrations

- One migration per change, in its own commit with the `db` scope, for example `feat(db): add survey version column`.
- Name migrations after what they do: `AddSurveyVersion`, not `Update3`.
- Never edit or delete a migration that has reached `main`; add a new one instead.
- A migration touches only its own module's schema and DbContext.
- When two branches both add migrations, the second to merge rebases and regenerates its migration.

### Terraform

- Use the `infra` scope and attach the `terraform plan` output to the pull request.
- Apply only through the pipeline, never from a laptop.

### Privacy and secrets

- Never commit secrets, connection strings, Key Vault values, salts, tokens or `.env` files. CI runs a secret scan and blocks the merge if it finds one.
- If a secret is committed, rotate it at once; deleting the commit is not enough.
- Test data is synthetic. Never commit real employee names, emails, survey answers or thread text.
- Label pull requests that touch the anonymous endpoint group, crypto, logging, Hangfire job arguments or the Responses and Conversations modules with `privacy-review`.

## Releases and hotfixes

Releases are annotated semantic-version tags on `main`; the MVP go-live is `v1.0.0`, and builds before it use `v0.x.y`.

- Tag only a commit that passed the pipeline: `git tag -a v1.0.0 -m "Crew Voice MVP"`.
- Generate release notes from the Conventional Commit history since the previous tag.
- Bump the major version for breaking API changes, the minor for `feat`, and the patch for `fix`.

Hotfix flow:

1. Branch `hotfix/<issue>-<slug>` from `main`.
2. Make the smallest fix, with a test that reproduces the bug.
3. Open a pull request with one fast-tracked approval and green checks.
4. Squash-merge, tag a patch release, and record the incident on the issue for ISO evidence.
