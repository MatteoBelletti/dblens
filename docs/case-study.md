# Case study: a migration on 5 million rows, predicted and measured

dblens says what a migration will do before it runs. This is a check of that claim on a database big enough for it to matter:
the prediction of every statement against what the statement did.

Everything here is reproducible: `scripts/scale-demo.sh` builds the database, `scripts/case-study.py` makes the predictions
and the measurements and prints the table below. The numbers are from one run on one machine (a PostgreSQL 17 container, shared
CPU, no tuning); read the durations as orders of magnitude, not as benchmarks.

## The database and the migration

`dblens_scale` is the shop schema of the EF Core fixtures at its third migration, apart from the demo database:
5,000,000 orders, 5,000,000 order items, 1,000,000 products, 500,000 users and categories (`scripts/scale-demo.sh`, about 3.5 minutes).

The migration is `EfOperations`, the fourth migration of the fixtures: the operations EF Core scaffolds most (type changes, `NOT NULL`,
new columns with defaults, a stored computed column, renames, drops, indexes, a check and two foreign keys) and one hand-written
backfill. EF writes it as one script, 33 statements, in one transaction. It was written to test dblens, not to be dangerous: nothing in it is exotic.

## The path

1. **`compare_ef_model`** on the scaled database with the snapshot of the code: in sync, no pending migration, nothing missing (its only finding
   is the `Info` summary; a caveat names a view the tool does not compare). A pre-flight: the database is where the code thinks it is. It did not exercise the
   pending-migration step: the fourth migration is a script fixture and has no snapshot of its own, so for this study the script
   is the one `dotnet ef migrations script DropUserDateOfBirth EfOperations` wrote (`scripts/generate-ef-fixtures.sh`).
2. **`dotnet ef migrations script`**: the script, without `--idempotent`.
3. **`check_migration_safety`** with that script, on the scaled database, as the read-only login: 33 statements, none unrecognized, 20 findings
   (4 Critical, 8 High, 5 Medium, 2 Low, 1 Info). Nothing was executed.
4. **Run it**, on a copy of the database (`CREATE DATABASE ... TEMPLATE`), statement by statement, each on its own, while two sessions insert into
   `orders` and `products` one row at a time as fast as they can. For each statement: how long it took, whether the table's file was rewritten
   (`relfilenode`), the WAL it wrote, and the longest insert that was waiting while it ran.
5. **Run it again as EF runs it**: all statements, one transaction, same writers.

## Predicted and observed

| # | Statement | dblens predicted | s | rewrote | WAL MB | longest insert s |
|--:|---|---|--:|---|--:|--:|
| 1 | `UPDATE shop.orders SET status = 'new' WHERE status IS NULL` | data-backfill Medium | 0.03 | - | 0.0 | 0.02 |
| 2 | `ALTER TABLE shop.categories DROP CONSTRAINT "FK_categories_categories_parent_id"` | - | 0.03 | - | 0.0 | 0.0 |
| 3 | `ALTER TABLE shop.products DROP CONSTRAINT "FK_products_categories_category_id"` | - | 0.03 | - | 0.0 | 0.0 |
| 4 | `DROP INDEX shop.ix_products_sku` | - | 0.04 | - | 0.0 | 0.0 |
| 5 | `DROP INDEX shop.ix_orders_status` | - | 0.03 | - | 0.0 | 0.0 |
| 6 | `DROP INDEX shop."IX_orders_user_id"` | - | 0.03 | - | 0.0 | 0.0 |
| 7 | `ALTER TABLE shop.categories DROP CONSTRAINT "PK_categories"` | - | 0.06 | - | 0.0 | 0.01 |
| 8 | `DROP INDEX shop."IX_categories_parent_id"` | - | 0.03 | - | 0.0 | 0.0 |
| 9 | `ALTER TABLE shop.products DROP COLUMN stock` | destructive Critical | 0.03 | - | 0.0 | 0.0 |
| 10 | `ALTER TABLE shop.categories RENAME TO product_categories` | blocking-lock Medium | 0.03 | - | 0.0 | 0.0 |
| 11 | `ALTER TABLE shop.users RENAME COLUMN phone TO phone_number` | blocking-lock Medium | 0.04 | - | 0.0 | 0.0 |
| 12 | `CREATE SEQUENCE shop.order_numbers AS integer START WITH 1 INCREMENT BY 1 NO CYCLE` | - | 0.03 | - | 0.0 | 0.0 |
| 13 | `ALTER TABLE shop.products ALTER COLUMN name TYPE character varying(400)` | blocking-lock Low | 0.03 | - | 0.0 | 0.0 |
| 14 | `UPDATE shop.products SET category_id = 0 WHERE category_id IS NULL` | data-backfill Medium | 0.04 | - | 0.0 | 0.0 |
| 15 | `ALTER TABLE shop.products ALTER COLUMN category_id SET NOT NULL` | blocking-lock High | 0.09 | - | 0.1 | 0.06 |
| 16 | `ALTER TABLE shop.products ALTER COLUMN category_id SET DEFAULT 0` | - | 0.03 | - | 0.0 | 0.0 |
| 17 | `ALTER TABLE shop.products ADD description text NOT NULL DEFAULT ''` | - | 0.04 | - | 0.0 | 0.0 |
| 18 | `ALTER TABLE shop.orders ALTER COLUMN status TYPE character varying(10)` | table-rewrite Critical | 4.44 | orders | 584.0 | 4.17 |
| 19 | `ALTER TABLE shop.orders ADD currency character varying(3) NOT NULL DEFAULT 'EUR'` | - | 0.03 | - | 0.1 | 0.0 |
| 20 | `ALTER TABLE shop.orders ADD is_gift boolean NOT NULL DEFAULT FALSE` | - | 0.03 | - | 0.0 | 0.0 |
| 21 | `ALTER TABLE shop.orders ADD priority bigint NOT NULL DEFAULT 0` | - | 0.03 | - | 0.0 | 0.01 |
| 22 | `ALTER TABLE shop.orders ADD shipped_by_id bigint` | - | 0.03 | - | 0.0 | 0.0 |
| 23 | `ALTER TABLE shop.order_items ALTER COLUMN quantity TYPE bigint` | table-rewrite Critical | 5.89 | order_items | 739.0 | 0.15 |
| 24 | `ALTER TABLE shop.order_items ADD line_total numeric(12,2) GENERATED ALWAYS AS (quantity * ` | table-rewrite Critical | 7.69 | order_items | 779.7 | 0.36 |
| 25 | `ALTER TABLE shop.product_categories ADD CONSTRAINT "PK_product_categories" PRIMARY KEY (id` | blocking-lock Low | 0.12 | - | 10.3 | 0.0 |
| 26 | `CREATE UNIQUE INDEX ix_products_sku ON shop.products (sku)` | index-not-concurrent High | 0.3 | - | 28.6 | 0.27 |
| 27 | `ALTER TABLE shop.products ADD CONSTRAINT ck_products_price CHECK (price >= 0)` | validated-constraint-scan High | 0.15 | - | 0.1 | 0.1 |
| 28 | `CREATE INDEX ix_orders_open ON shop.orders (total) WHERE total > 0` | index-not-concurrent High | 2.9 | - | 102.3 | 2.86 |
| 29 | `CREATE INDEX "IX_orders_shipped_by_id" ON shop.orders (shipped_by_id)` | index-not-concurrent High | 0.9 | - | 31.5 | 0.87 |
| 30 | `CREATE INDEX ix_orders_user_created ON shop.orders (user_id, created_at)` | index-not-concurrent High | 1.11 | - | 47.4 | 1.08 |
| 31 | `CREATE UNIQUE INDEX "IX_product_categories_name" ON shop.product_categories (name)` | index-not-concurrent Medium | 0.2 | - | 14.4 | 0.0 |
| 32 | `ALTER TABLE shop.orders ADD CONSTRAINT "FK_orders_users_shipped_by_id" FOREIGN KEY (shippe` | validated-constraint-scan High | 0.26 | - | 0.1 | 0.23 |
| 33 | `ALTER TABLE shop.products ADD CONSTRAINT "FK_products_product_categories_category_id" FORE` | validated-constraint-scan High | 0.24 | - | 0.3 | 0.22 |

"Predicted" is the rule and severity dblens reported for the statement (`-`: no finding). "Longest insert" counts only the two writers' tables
(`orders`, `products`): a rewrite of `order_items` (23, 24) blocks inserts into `order_items`, which nobody wrote, so its 0.15 and 0.36 s say
nothing about the lock.

**As EF runs it (one transaction):** 22.8 s in total, and the longest insert into `orders` waited **21.8 s**.

## What dblens got right

- **The three rewrites (18, 23, 24) are the three Critical rewrites.** They are also the three slowest statements (4.4, 5.9 and 7.7 s) and they wrote
  584, 739 and 780 MB of WAL, and the table's file changed in each. Narrowing a `varchar(20)` to `(10)`, widening an `integer` to `bigint` and adding
  a stored computed column are all rewrites on PostgreSQL, and the prediction said so before anything ran.
- **The ones that look like rewrites and are not.** `varchar(200)` to `varchar(400)` (13) is reported as `blocking-lock Low`: 0.03 s, no rewrite.
  It is compared with the catalog (the column is read as `character varying(200)`), not guessed from the statement: before that, every
  `ALTER COLUMN ... TYPE` was a rewrite. `ADD description text NOT NULL DEFAULT ''` and the `ADD` of a column with a constant default (17, 19-21) have no finding:
  0.03-0.04 s on tables of 1 and 5 million rows.
- **The index builds on `orders` (28-30) are `index-not-concurrent` High, and they blocked the writers for as long as they ran**
  (2.9, 0.9 and 1.1 s), where the same index on a 1 million-row table (26) blocked them for 0.27 s.
- **`DROP COLUMN stock` (9) is Critical for being destructive**, not for its cost: 0.03 s. The data is gone.

## What it got wrong, or could not know

1. **The script runs in one transaction, and dblens said nothing.** Every statement above was run alone, and the worst insert waited 4.2 s (18).
   Run as EF runs it, the first statement that locks `orders` (5, a `DROP INDEX`, `ACCESS EXCLUSIVE`) keeps the lock until `COMMIT`, and inserts into `orders`
   waited **21.8 s**: five times more than any one statement, nearly the whole script. dblens reported each statement's own cost and no
   cumulative one. **Fixed:** when the script opens a transaction, has more than one statement and a High or Critical finding that blocks writers,
   a caveat says the locks last to the end of the script and to split it. It does not compute the wait.
2. **The backfills (1, 14) are Medium and did nothing.** `UPDATE ... WHERE status IS NULL` matched no row (the column is `NOT NULL`; in 14, every product has a category) and ran in 0.03 s.
   Whether a `WHERE` matches few rows or all is not in the script. This is the known limit of the rule, reported as Medium with the advice to batch,
   and it stays: it would be wrong to say a backfill is free from its text.
3. **`SET NOT NULL` (15) is High, and cost 0.09 s** on 1 million rows, with the longest insert at 0.06 s. The scan grows with the table: High is
   the right order at 100 million rows and heavy at 1 million. The severity is a function of the size, and 1 million is the line it starts at.
4. **The same goes for the check and the foreign keys (27, 32, 33) and the unique index on `products` (26)**: High, 0.15-0.3 s at 1 million rows
   (`products`), and 0.26 s for the foreign key on 5 million (`orders`).
5. **A renamed table loses its size (31).** `categories` is renamed to `product_categories` (10) and the index of the script on `product_categories`
   is reported with no size ("not found in the catalog ... expected for tables the migration itself creates"): Medium on a table of 500,000 rows,
   0.2 s. dblens does not follow a rename. Not fixed.
6. **The writers' tables are not the migration's.** The measure of a lock is the longest insert into a table someone writes, so what was measured is
   the lock on `orders` and `products`. `order_items`, `users` and the categories were not written.

## What changed because of it

- The caveat for a script in one transaction (docs/tools.md, `check_migration_safety`).
- The PostgreSQL WAL measure of the ground-truth bench compares the two lowest of five runs (found while running the whole test suite next to the other
  tests, not here, but the same instrument).

What it did not change: severities by size (3, 4), the rename (5), the backfill (2). They are open, and written down here instead of tuned
to look right.

## Reproduce it

```bash
docker compose up -d
scripts/scale-demo.sh                 # dblens_scale, about 3.5 minutes
dotnet build src/DbLens.Mcp
scripts/case-study.py dotnet src/DbLens.Mcp/bin/Debug/net10.0/DbLens.Mcp.dll
```

PostgreSQL only: the bench of the ground truth (docs/roadmap/ground-truth.md) is the SQL Server side of the same question, with its own
measure (log bytes at 1,000 and 100,000 rows), and no case study of this size was run on it.
