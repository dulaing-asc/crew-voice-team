# Anonymity rules

Apply to every change. Anonymity is enforced structurally, not by policy.

- `oid` (employee identity) exists only in the `users` schema and `Users.*`
  projects. It never appears in Surveys, Responses or Conversations code,
  tables, logs, URLs or telemetry.
- A Contracts method must not take or return both an identity and response or
  message content. Check this on every change to a `*.Contracts` project.
- Anonymous endpoints (`/api/conversations/...` and survey submission) sit in
  a group guarded by the anonymity guard: reject any `Authorization` header,
  strip cookies, no telemetry SDK on the client.
- Response and message content is envelope-encrypted. Use `EnvelopeCipher`
  from BuildingBlocks; never roll your own crypto.
- Anonymous data uses date-only timestamps, random UUIDv4 identifiers and
  `case_ref` values in URLs, never real IDs.
- Results below the cohort-size threshold are suppressed.
- Logs: `Warning` and above in production, no bodies, no headers, no SQL text,
  no identifiers. Do not log exception messages that may carry content.
- Test data is synthetic. Never paste real names, answers or thread text.
- Changes touching the above need the `privacy-review` label on the PR.
