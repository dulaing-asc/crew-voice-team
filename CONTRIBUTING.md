# Contributing to Crew Voice

Every change reaches `main` through a short-lived branch and a reviewed pull request linked to an approved user story. The full rules are in [docs/commit-and-branch-guidelines.md](docs/commit-and-branch-guidelines.md); this page is the short version.

## Workflow

1. Pick a story that is in **Ready** and assigned to you in GitHub Projects.
2. Pull the latest `main` and create a branch from the issue: `<type>/<issue-number>-<short-slug>`, lowercase, at most 50 characters (for example `feat/42-survey-builder-publish`). Move the story to **In progress**.
3. Commit in small steps. Rebase on `main` at least once a day: `git pull --rebase origin main`.
4. Open a **draft** pull request early.
5. When checks are green and the PR is approved, squash-merge it and delete the branch.

Keep branches alive for two working days at most and pull requests under about 400 changed lines. Split bigger stories.

## Commit messages

Conventional Commits with the module as the scope: `<type>(<scope>): <subject>`.

- Types: `feat`, `fix`, `refactor`, `test`, `docs`, `chore`, `infra`, `ci`, `hotfix`
- Scopes: `identity`, `surveys`, `responses`, `feedback`, `audit`, `blocks`, `web-employee`, `web-admin`, `web`, `db`, `infra`, `ci`
- Subject: imperative, lowercase, no full stop, at most 72 characters
- Body explains why, not what, wrapped at 72 characters
- Footer: `Refs #42` while work continues, `Closes #42` in the final change
- Never mention employee names, survey answers or thread contents

## Pull request descriptions

Pull requests use the template in [.github/pull_request_template.md](.github/pull_request_template.md). The **PR checks** workflow fails the pull request when:

- the title is not a valid Conventional Commit (the title becomes the squash commit on `main`), or
- the description does not contain `Closes #<number>` on its own line.

Fill in all sections: the story, what and why, how it was tested, and the checklist. Add the `privacy-review` label if the change touches the anonymous endpoints, crypto, logging, Hangfire job arguments, or the Responses or Conversations modules. Attach the `terraform plan` output for infrastructure changes.

Reviews: at least one approval from someone other than the author. Respond within one working day and resolve every comment before merging.

## Local setup

1. Copy `.env.example` to `.env` and set local-only passwords. `.env` is git-ignored.
2. Start the database: `docker compose up -d`
3. Run the API and the frontend as described in the [README](README.md#getting-started).

The first start creates the `surveys`, `responses`, `feedback`, `audit` and `hangfire` schemas. Each has an `_owner` login (runs migrations, a deploy step) and an `_app` login (the running app, data access only), each limited to its own schema. Identity is stateless and has none. If you started the database before this change, run `docker compose down -v` once to recreate it, and copy the new password variables from `.env.example` into your `.env`. To reset the database, run `docker compose down -v` and start again.

## Privacy and secrets

- Never commit secrets, connection strings, `.env` files, or real employee data (names, emails, survey answers, thread text). Test data is synthetic.
- Never put real data in issues, comments or commit messages.
- If a secret is committed, rotate it at once; deleting the commit is not enough.
