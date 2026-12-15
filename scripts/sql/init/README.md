# New database from scratch

For a new, empty database (local PostgreSQL 16+ or a new Neon database). Never run on the team's live database.

```bash
psql "<connection string>" -v ON_ERROR_STOP=1 -f scripts/sql/init/01_schema.sql
psql "<connection string>" -v ON_ERROR_STOP=1 -f scripts/sql/init/02_check_constraints.sql
psql "<connection string>" -v ON_ERROR_STOP=1 -f scripts/sql/init/03_reference_data.sql
```

1. `01_schema.sql` – tables, keys and indexes (from `AppDbContext`).
2. `02_check_constraints.sql` – CHECK constraints the database has and the scaffolded model does not.
3. `03_reference_data.sql` – roles, permissions, role permissions and system settings.

The first Admin account is created by the API at startup from `SeedAdmin:Email` / `SeedAdmin:Password`.
Reset: drop and recreate the database, then run the three files again.
The dated files in `scripts/sql/` are changes already applied to the live database; they are not needed for a new one.
