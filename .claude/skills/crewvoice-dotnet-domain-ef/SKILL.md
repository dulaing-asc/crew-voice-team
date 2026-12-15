---
name: crewvoice-dotnet-domain-ef
description: Use this skill when the user asks to "add an entity", "model the domain", "configure EF", "add a migration", "add a DbSet", "map a table", "configure a relationship", "add an index", "add a unique constraint", "add an enum property", "add a value object", "store encrypted data", "add a schema", "set up database roles", "run migrations", or asks how domain entities, EF Core with PostgreSQL (Npgsql), per-module schemas or transactions work in the Crew Voice backend.
---

# Domain, EF Core (PostgreSQL) and Migrations

Guides domain entities, EF Core configuration, per-module `DbContext`s, design-time factories, transactions and migrations for the Crew Voice modular monolith on Azure Database for PostgreSQL.

Load `references/domain-ef-patterns.md` for:

1. **Domain entity patterns**: aggregate roots, child entities, value objects, enums, behaviour methods; HR-managed (`IAuditable`) vs anonymous (`IAnonymousEntity`)
2. **EF configuration**: `IEntityTypeConfiguration<T>`, snake_case, `bytea`, `jsonb`, `DateOnly`, enum-as-string, unique indexes, `xmin` concurrency
3. **DbContext structure**: `BaseDbContext` (opt-in timestamps, HR audit rows), module schema, module-specific UoW
4. **Transactions**: atomic participation + staging, advisory locks, the close-round transaction
5. **Design-time factory**: `IDesignTimeDbContextFactory<T>` with Npgsql
6. **Migrations**: add, apply, script, remove, per-schema history
7. **Schemas and roles**: what each module's role may do

## How to use

1. Read the requirement; decide the owning module (`crewvoice-dotnet-architecture`).
2. Is the entity about what an employee answered, wrote or did? Then it is anonymous: read `crewvoice-dotnet-anonymity` first.
3. Load `references/domain-ef-patterns.md`.
4. Write the domain entity (pure C#; Domain references nothing but the tiny `BuildingBlocks.Primitives` project).
5. Add an `IEntityTypeConfiguration<T>` in `Infrastructure/Persistence/Configurations/`.
6. Add the `DbSet<T>` (aggregate roots only).
7. Create the migration from the module's Infrastructure project and **review the SQL** (`dotnet ef migrations script`).

Reference modules: **Responses** (anonymous tables, atomic submit, close-round transaction), **Surveys** (HR configuration, relationships), **Conversations** (owner index with optimistic concurrency).

## Non-negotiables

- One `DbContext` per module, mapping only its own schema; `__EFMigrationsHistory` in that schema.
- No cross-schema foreign keys, joins or navigation properties. Foreign ids are plain `uuid` columns validated in code.
- Anonymous tables: no timestamp columns, no identity columns, UUIDv4 ids, dates as `date`.
- Never `EnableSensitiveDataLogging()` (CI greps for it) and never `Include Error Detail=true`.
- Never edit a merged migration.

---
Adapted from the `dotnet-backend-modular-monolith-domain-ef` skill in [ashankasr/modular-monolith-eventdriven](https://github.com/ashankasr/modular-monolith-eventdriven) (commit `07ae4c1`). See `.claude/skills/ATTRIBUTION.md`.
