#!/bin/bash
# Creates, for each of surveys, responses, feedback, audit and hangfire:
#   - a schema owned by <name>_owner (migrations only, a deploy step)
#   - a <name>_app login (the running app: data access only, no DDL)
# Each login can reach its own schema and nothing else. Identity is stateless
# and has no schema. See CLAUDE.md "Decisions" and docs/architecture.md.
#
# Default privileges give <name>_app its rights on every table or sequence the
# owner creates later (the EF migration bundle), so no grant runs per migration.
#   surveys, responses, feedback, hangfire: <name>_app gets SELECT, INSERT,
#       UPDATE, DELETE on tables and USAGE, SELECT on sequences.
#   audit: surveys_app, responses_app and feedback_app get INSERT only (no
#       SELECT, UPDATE, DELETE), and audit_app (HR Admin reads the log) gets
#       SELECT only. The table and its trigger are created by the deploy step.
#
# Runs once, when the data volume is first created.
set -euo pipefail

data_modules="surveys responses feedback"
audit_writers="surveys_app, responses_app, feedback_app"

for schema in $data_modules audit hangfire; do
  upper="$(echo "$schema" | tr '[:lower:]' '[:upper:]')"
  owner_var="${upper}_OWNER_DB_PASSWORD"
  app_var="${upper}_APP_DB_PASSWORD"
  owner_pw="${!owner_var:?$owner_var is not set}"
  app_pw="${!app_var:?$app_var is not set}"

  psql -v ON_ERROR_STOP=1 \
       -v schema="$schema" -v owner="${schema}_owner" -v app="${schema}_app" \
       -v owner_pw="$owner_pw" -v app_pw="$app_pw" \
       --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<'SQL'
CREATE ROLE :"owner" LOGIN PASSWORD :'owner_pw';
CREATE ROLE :"app" LOGIN PASSWORD :'app_pw';
CREATE SCHEMA :"schema" AUTHORIZATION :"owner";
ALTER ROLE :"owner" SET search_path = :"schema";
ALTER ROLE :"app" SET search_path = :"schema";
GRANT USAGE ON SCHEMA :"schema" TO :"app";
SQL

  if [ "$schema" != "audit" ]; then
    psql -v ON_ERROR_STOP=1 \
         -v schema="$schema" -v owner="${schema}_owner" -v app="${schema}_app" \
         --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<'SQL'
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" IN SCHEMA :"schema"
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO :"app";
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" IN SCHEMA :"schema"
  GRANT USAGE, SELECT ON SEQUENCES TO :"app";
SQL
  fi
done

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<SQL
-- audit: the module logins may insert, the audit login may read, nobody else.
GRANT USAGE ON SCHEMA audit TO ${audit_writers};
ALTER DEFAULT PRIVILEGES FOR ROLE audit_owner IN SCHEMA audit
  GRANT INSERT ON TABLES TO ${audit_writers};
ALTER DEFAULT PRIVILEGES FOR ROLE audit_owner IN SCHEMA audit
  GRANT SELECT ON TABLES TO audit_app;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
SQL
