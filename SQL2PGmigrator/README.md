# SQL2PGmigrator

Windows application that migrates selected SQL Server tables to PostgreSQL 14+.

## Quick start

1. Copy `dist\SQL2PGmigrator.exe` to a Windows x64 machine. No .NET installation is needed.
2. Enter the SQL Server host, port (empty means 1433) and database (**Test source** checks the login), then press **Connect & load tables**.
3. Enter the PostgreSQL connection and press **Test target**. The database must exist and be UTF8.
4. Tick the tables and press **Preview SQL (dry run)**. Review `schema.sql` and `report.md`.
5. Press **Migrate** (the elapsed time is shown next to the progress bar), then read `report.md` for warnings and manual actions.

Every run writes to `Documents\SQL2PGmigrator\run_<timestamp>\`:

| File | Content |
|---|---|
| `migration.log` | Full log |
| `report.md` | Row counts, errors, warnings, manual actions |
| `schema.sql` | Generated DDL |
| `rollback.sql` | Drops only the objects created by this run |
| `restore_foreign_keys.sql` | Written before existing foreign keys are removed (Truncate/Recreate) |

The executable is not code signed, so Windows SmartScreen may warn on first start.

## How it works

```mermaid
flowchart LR
    A[Read sys.* catalogs] --> B[Build plan] --> C[Preflight target]
    C --> D[Per table, one transaction:<br/>create, COPY, count check,<br/>keys, indexes, identity]
    D --> E[Foreign keys:<br/>NOT VALID, then VALIDATE]
    E --> F[report.md]
```

## Safety

- The source is only read. No setting on the source is changed and `NOLOCK` is never used.
- Passwords are never written to disk.
- The default mode stops before any change if a target table exists.
- **Truncate** and **Drop and recreate** require typing the target database name. Deleted data cannot
  be restored by the tool: take a backup first. `DROP` never uses `CASCADE`.
- A table is all or nothing. Other tables continue after one fails.

## Before a production cutover

- **Privileges.** Source: `SELECT` on the tables and `VIEW DEFINITION` (without it, defaults and check
  definitions are invisible). Target: `CREATE` on the database or schemas; `TRUNCATE`/`DROP` need ownership.
- **Consistency.** With `ALLOW_SNAPSHOT_ISOLATION ON` all tables are read from one snapshot (one table at a
  time). Otherwise stop writes. This is an offline copy, not change data capture.
- **TLS.** Use **VerifyFull** for PostgreSQL across untrusted networks, and leave
  **Trust server certificate** unticked for SQL Server.
- Rehearse on a copy first.

## Type mapping

| SQL Server | PostgreSQL |
|---|---|
| `bit` | `boolean` |
| `tinyint`, `smallint` / `int` / `bigint` | `smallint` / `integer` / `bigint` |
| `decimal(p,s)` / `money` / `smallmoney` | `numeric(p,s)` / `numeric(19,4)` / `numeric(10,4)` |
| `float` / `real` | `double precision` / `real` |
| `datetime`, `datetime2(n)`, `smalldatetime` | `timestamp(≤6)` |
| `datetimeoffset` / `time` / `date` | `timestamptz` / `time` / `date` |
| `char`, `nchar` / `varchar(n)`, `nvarchar(n)` / `(max)`, `text` | `char` / `varchar(n)` / `text` |
| `binary`, `varbinary`, `image`, `rowversion` | `bytea` |
| `uniqueidentifier` / `xml` / `json` | `uuid` / `xml` / `jsonb` |
| `sql_variant`, `hierarchyid`, `vector` | `text` |
| `geography`, `geometry` | `text` (EWKT) |

## Not migrated, or needs review

- Views, procedures, functions, triggers, sequences, users and permissions.
- Computed columns are copied as plain data.
- Defaults, checks and index filters are translated only when clearly portable; the rest is listed in the report.
- Columnstore, XML and spatial indexes; partitioning.
- SQL Server collations are usually case insensitive, PostgreSQL is case sensitive. Review unique keys,
  string checks and application queries (`citext` or a nondeterministic collation).
- On PostgreSQL 14 a unique index allows several NULLs, SQL Server allows one.

## Command line

`sql2pg` runs the same engine for automation:

```bash
export SQL2PG_SOURCE_PASSWORD=...   # from your secret store
export SQL2PG_TARGET_PASSWORD=...
dotnet run --project src/Sql2Pg.Cli -- job.json --dry-run
```

`job.json` is shown in `tests/integration/job.json`. Use `"tables": ["dbo.Customers", "sales.Orders"]`,
or `["*"]` for all. `Recreate` also needs `--confirm-recreate`.

## Build and test

| Command | Needs | Does |
|---|---|---|
| `./build.sh` | Docker | Unit tests and `dist/SQL2PGmigrator.exe` |
| `.\build.ps1` | Windows, .NET 10 SDK | Same, natively |
| `tests/integration/run.sh 14 18` | Docker, after `build.sh` | End to end on SQL Server 2022 and the listed PostgreSQL versions |

The migration engine is covered by these tests. The Windows user interface is compiled but has no
automated tests.
