#!/bin/bash
# Creates one schema and one login role per data module, each with rights on
# its own schema only (see docs/architecture.md section 3).
# Identity is stateless: it has no schema and no role.
# The audit schema and role are created here, but no other role gets any right
# on audit.* yet. How modules write audit rows is open decision OD-3.
# Runs once, when the data volume is first created.
set -euo pipefail

for module in surveys responses feedback audit; do
  pw_var="$(echo "$module" | tr '[:lower:]' '[:upper:]')_DB_PASSWORD"
  pw="${!pw_var}"

  psql -v ON_ERROR_STOP=1 \
       -v role="${module}_app" -v schema="$module" -v pw="$pw" \
       --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<'SQL'
CREATE ROLE :"role" LOGIN PASSWORD :'pw';
CREATE SCHEMA :"schema" AUTHORIZATION :"role";
ALTER ROLE :"role" SET search_path = :"schema";
SQL
done

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
     -c 'REVOKE CREATE ON SCHEMA public FROM PUBLIC;'
