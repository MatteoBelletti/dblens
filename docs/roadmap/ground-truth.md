# Ground truth: what the engines do with the EF corpus

`MigrationGroundTruthTests` runs the statements of `EfOperations.sql` (EF Core 10, the corpus of
`check_migration_safety`) on scratch databases and records what each engine did, next to what dblens
declared for the same statement. Method and limits are in [safety.md](../safety.md#tests-that-run-migration-scripts).

- **PostgreSQL** (5,000 rows per table): the strongest lock mode held on the shop tables, from `pg_locks`; *rewrite* is a table whose `relfilenode` changed.
- **SQL Server** (1,000 and 100,000 rows per table): the lock modes from `sys.dm_tran_locks`; *rewrite* here is writes in proportion to the rows,
  seen as the transaction log growing with them (a rewrite, an index build, a primary key). A read-only scan, such as the validation of a
  constraint or the check of a NOT NULL, logs nothing and is not seen. A statement whose log grows, but far less than the rows do, is excluded.
- **Declared** is read from the rules of the engine for one statement on a table of 5 million rows: *rewrite* is `migration-table-rewrite`
  (SQL Server: also an index build or a primary key), *writes* is any rule that says the statement holds a lock while it works, and no claim
  is no rule at all.

The disagreements are the list the type-change work starts from: they are pinned in the tests, so that changing a rule changes the table on purpose.

## PostgreSQL

| Statement | Declared | Observed | Agree |
|---|---|---|---|
| `UpdateRows orders` | rewrite no, writes no claim (data-backfill) | rewrite no, lock RowExclusiveLock (relfilenode unchanged) | yes |
| `DropConstraint FK_categories_categories_parent_id` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `DropConstraint FK_products_categories_category_id` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `DropIndex ix_products_sku` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `DropIndex ix_orders_status` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `DropIndex IX_orders_user_id` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `DropConstraint PK_categories` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `DropIndex IX_categories_parent_id` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `DropColumn stock` | rewrite no, writes no claim (destructive) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `RenameTable categories` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `RenameColumn phone` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `CreateSequence order_numbers` | rewrite no, writes no claim (none) | rewrite no, lock none (relfilenode unchanged) | yes |
| `AlterColumnType name` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `UpdateRows products` | rewrite no, writes no claim (data-backfill) | rewrite no, lock RowExclusiveLock (relfilenode unchanged) | yes |
| `SetNotNull category_id` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `SetColumnDefault category_id` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AddColumn description` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AlterColumnType status` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock AccessExclusiveLock (relfilenode changed) | yes |
| `AddColumn currency` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AddColumn is_gift` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AddColumn priority` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AddColumn shipped_by_id` | rewrite no, writes no claim (none) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AlterColumnType quantity` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock AccessExclusiveLock (relfilenode changed) | yes |
| `AddColumn line_total` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock AccessExclusiveLock (relfilenode changed) | yes |
| `AddPrimaryKey PK_product_categories` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `CreateIndex ix_products_sku` | rewrite no, writes yes (index-not-concurrent) | rewrite no, lock ShareLock (relfilenode unchanged) | yes |
| `AddCheckConstraint ck_products_price` | rewrite no, writes yes (validated-constraint-scan) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `CreateIndex ix_orders_open` | rewrite no, writes yes (index-not-concurrent) | rewrite no, lock ShareLock (relfilenode unchanged) | yes |
| `CreateIndex IX_orders_shipped_by_id` | rewrite no, writes yes (index-not-concurrent) | rewrite no, lock ShareLock (relfilenode unchanged) | yes |
| `CreateIndex ix_orders_user_created` | rewrite no, writes yes (index-not-concurrent) | rewrite no, lock ShareLock (relfilenode unchanged) | yes |
| `CreateIndex IX_product_categories_name` | rewrite no, writes yes (index-not-concurrent) | rewrite no, lock ShareLock (relfilenode unchanged) | yes |
| `AddForeignKey FK_orders_users_shipped_by_id` | rewrite no, writes yes (validated-constraint-scan) | rewrite no, lock ShareRowExclusiveLock (relfilenode unchanged) | yes |
| `AddForeignKey FK_products_product_categories_category_id` | rewrite no, writes yes (validated-constraint-scan) | rewrite no, lock ShareRowExclusiveLock (relfilenode unchanged) | yes |
| `AlterColumnType character varying(20) -> varchar(50)` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AlterColumnType character varying(50) -> varchar(20)` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock AccessExclusiveLock (relfilenode changed) | yes |
| `AlterColumnType character varying(20) -> varchar` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AlterColumnType character varying(20) -> text` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AlterColumnType text -> varchar(100)` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock AccessExclusiveLock (relfilenode changed) | yes |
| `AlterColumnType character varying(20) -> varchar(50) USING` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock AccessExclusiveLock (relfilenode changed) | yes |
| `AlterColumnType numeric(10,2) -> numeric(12,2)` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AlterColumnType numeric(10,2) -> numeric(10,3)` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock AccessExclusiveLock (relfilenode changed) | yes |
| `AlterColumnType numeric(10,2) -> numeric(8,2)` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock AccessExclusiveLock (relfilenode changed) | yes |
| `AlterColumnType numeric(10,2) -> numeric` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AlterColumnType integer -> bigint` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock AccessExclusiveLock (relfilenode changed) | yes |
| `AlterColumnType integer -> integer` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AlterColumnType integer -> text USING` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock AccessExclusiveLock (relfilenode changed) | yes |
| `AlterColumnType timestamp(3) without time zone -> timestamp(6)` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `AlterColumnType timestamp(6) without time zone -> timestamp(3)` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock AccessExclusiveLock (relfilenode changed) | yes |
| `AlterColumnType timestamp(3) with time zone -> timestamptz(6)` | rewrite no, writes yes (blocking-lock) | rewrite no, lock AccessExclusiveLock (relfilenode unchanged) | yes |
| `UpdateRows UPDATE WHERE id <= 10` | rewrite no, writes no claim (data-backfill) | rewrite no, lock RowExclusiveLock (WAL 2080 B at 500 rows, 2080 B at 5000) | yes |
| `UpdateRows UPDATE WHERE id > 0` | rewrite no, writes no claim (data-backfill) | rewrite yes, lock RowExclusiveLock (WAL 100872 B at 500 rows, 1070224 B at 5000) | no: rewrite declared no, observed yes |
| `UpdateRows UPDATE` | rewrite yes, writes no claim (data-backfill) | rewrite yes, lock RowExclusiveLock (WAL 105016 B at 500 rows, 1058472 B at 5000) | yes |
| `DeleteRows DELETE` | rewrite yes, writes no claim (data-backfill) | rewrite yes, lock RowExclusiveLock (WAL 28096 B at 500 rows, 281008 B at 5000) | yes |

## SQL Server

| Statement | Declared | Observed | Agree |
|---|---|---|---|
| `UpdateRows orders` | rewrite no, writes no claim (data-backfill) | rewrite no, lock IX (log 0 B at 1000 rows, 0 B at 100000) | yes |
| `DropConstraint FK_categories_categories_parent_id` | rewrite no, writes no claim (none) | rewrite no, lock Sch-M (log 2164 B at 1000 rows, 2164 B at 100000) | yes |
| `DropConstraint FK_products_categories_category_id` | rewrite no, writes no claim (none) | rewrite no, lock Sch-M (log 2280 B at 1000 rows, 2280 B at 100000) | yes |
| `DropIndex ix_products_sku` | rewrite no, writes no claim (none) | excluded: log 2272 B at 1000 rows, 12016 B at 100000; between constant and proportional | yes (rewrite not measured) |
| `DropIndex ix_orders_status` | rewrite no, writes no claim (none) | excluded: log 2272 B at 1000 rows, 12248 B at 100000; between constant and proportional | yes (rewrite not measured) |
| `DropIndex IX_orders_user_id` | rewrite no, writes no claim (none) | excluded: log 2280 B at 1000 rows, 10400 B at 100000; between constant and proportional | yes (rewrite not measured) |
| `DropConstraint PK_categories` | rewrite no, writes no claim (none) | excluded: log 14900 B at 1000 rows, 245568 B at 100000; between constant and proportional | yes (rewrite not measured) |
| `DropIndex IX_categories_parent_id` | rewrite no, writes no claim (none) | rewrite no, lock Sch-M (log 2676 B at 1000 rows, 3836 B at 100000) | yes |
| `DropConstraint @var` | rewrite no, writes no claim (none) | rewrite no, lock none (log 0 B at 1000 rows, 0 B at 100000) | yes |
| `DropColumn stock` | rewrite no, writes no claim (destructive) | rewrite no, lock Sch-M (log 984 B at 1000 rows, 984 B at 100000) | yes |
| `RenameTable categories` | rewrite no, writes yes (blocking-lock) | rewrite no, lock Sch-M (log 1116 B at 1000 rows, 1116 B at 100000) | yes |
| `RenameColumn phone` | rewrite no, writes yes (blocking-lock) | rewrite no, lock Sch-M (log 848 B at 1000 rows, 848 B at 100000) | yes |
| `CreateSequence order_numbers` | rewrite no, writes no claim (none) | rewrite no, lock none (log 984 B at 1000 rows, 984 B at 100000) | yes |
| `DropConstraint @var1` | rewrite no, writes no claim (none) | rewrite no, lock none (log 0 B at 1000 rows, 0 B at 100000) | yes |
| `SetNotNull name` | rewrite no, writes yes (blocking-lock) | rewrite no, lock Sch-M (log 740 B at 1000 rows, 740 B at 100000) | yes |
| `DropIndex IX_products_category_id` | rewrite no, writes no claim (none) | excluded: log 2304 B at 1000 rows, 10424 B at 100000; between constant and proportional | yes (rewrite not measured) |
| `DropConstraint @var2` | rewrite no, writes no claim (none) | rewrite no, lock none (log 0 B at 1000 rows, 0 B at 100000) | yes |
| `UpdateRows products` | rewrite no, writes no claim (data-backfill) | rewrite no, lock IX (log 0 B at 1000 rows, 0 B at 100000) | yes |
| `SetNotNull category_id` | rewrite no, writes yes (blocking-lock) | rewrite no, lock Sch-M (log 4292 B at 1000 rows, 2576 B at 100000) | yes |
| `SetColumnDefault category_id` | rewrite no, writes no claim (none) | rewrite no, lock Sch-M (log 1372 B at 1000 rows, 1372 B at 100000) | yes |
| `CreateIndex IX_products_category_id` | rewrite yes, writes yes (index-not-concurrent) | rewrite yes, lock S+Sch-S (log 33256 B at 1000 rows, 2351708 B at 100000) | yes |
| `AddColumn description` | rewrite no, writes no claim (none) | rewrite yes, lock Sch-M (log 111028 B at 1000 rows, 10803028 B at 100000) | no: rewrite declared no, observed yes |
| `DropConstraint @var3` | rewrite no, writes no claim (none) | rewrite no, lock none (log 0 B at 1000 rows, 0 B at 100000) | yes |
| `SetNotNull status` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock Sch-M (log 145632 B at 1000 rows, 14401632 B at 100000) | yes |
| `AddColumn currency` | rewrite no, writes no claim (none) | rewrite no, lock Sch-M (log 2268 B at 1000 rows, 2268 B at 100000) | yes |
| `AddColumn is_gift` | rewrite no, writes no claim (none) | rewrite no, lock Sch-M (log 2268 B at 1000 rows, 2268 B at 100000) | yes |
| `AddColumn priority` | rewrite no, writes no claim (none) | rewrite no, lock Sch-M (log 2296 B at 1000 rows, 2296 B at 100000) | yes |
| `AddColumn shipped_by_id` | rewrite no, writes no claim (none) | rewrite no, lock Sch-M (log 1076 B at 1000 rows, 1076 B at 100000) | yes |
| `DropConstraint @var4` | rewrite no, writes no claim (none) | rewrite no, lock none (log 0 B at 1000 rows, 0 B at 100000) | yes |
| `SetNotNull quantity` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock Sch-M (log 141736 B at 1000 rows, 14001736 B at 100000) | yes |
| `AddColumn discounted_total` | rewrite no, writes no claim (none) | rewrite no, lock Sch-M (log 1228 B at 1000 rows, 1228 B at 100000) | yes |
| `AddColumn line_total` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock Sch-M (log 149704 B at 1000 rows, 14801704 B at 100000) | yes |
| `AddPrimaryKey PK_product_categories` | rewrite yes, writes yes (blocking-lock) | rewrite yes, lock Sch-M (log 13912 B at 1000 rows, 577608 B at 100000) | yes |
| `CreateIndex ix_products_sku` | rewrite yes, writes yes (index-not-concurrent) | rewrite yes, lock S+Sch-S (log 42104 B at 1000 rows, 2780684 B at 100000) | yes |
| `AddCheckConstraint ck_products_price` | rewrite no, writes yes (validated-constraint-scan) | rewrite no, lock Sch-M (log 1600 B at 1000 rows, 1600 B at 100000) | yes |
| `CreateIndex ix_orders_open` | rewrite yes, writes yes (index-not-concurrent) | rewrite yes, lock S+Sch-S (log 32848 B at 1000 rows, 2376852 B at 100000) | yes |
| `CreateIndex IX_orders_shipped_by_id` | rewrite yes, writes yes (index-not-concurrent) | rewrite yes, lock S+Sch-S (log 31468 B at 1000 rows, 2276288 B at 100000) | yes |
| `CreateIndex ix_orders_user_created` | rewrite yes, writes yes (index-not-concurrent) | rewrite yes, lock S+Sch-S (log 49392 B at 1000 rows, 3363640 B at 100000) | yes |
| `CreateIndex IX_product_categories_name` | rewrite yes, writes yes (index-not-concurrent) | rewrite yes, lock S+Sch-S (log 11220 B at 1000 rows, 477660 B at 100000) | yes |
| `AddForeignKey FK_orders_users_shipped_by_id` | rewrite no, writes yes (validated-constraint-scan) | excluded: log 2284 B at 1000 rows, 2284 B at 100000; not stable between two runs (7916, 7916) | yes (rewrite not measured) |
| `AddForeignKey FK_products_product_categories_category_id` | rewrite no, writes yes (validated-constraint-scan) | rewrite no, lock Sch-M (log 2404 B at 1000 rows, 2404 B at 100000) | yes |
| `AlterColumnType nvarchar(20) -> nvarchar(50) NULL` | rewrite no, writes yes (blocking-lock) | rewrite no, lock Sch-M (log 740 B at 1000 rows, 740 B at 100000) | yes |
| `SetNotNull nvarchar(20) -> nvarchar(50) NOT NULL` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock Sch-M (log 141092 B at 1000 rows, 15153104 B at 100000) | yes |
| `AlterColumnType nvarchar(50) -> nvarchar(20) NULL` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock Sch-M (log 141092 B at 1000 rows, 15153104 B at 100000) | yes |
| `SetNotNull nvarchar(20) NOT NULL -> nvarchar(50) NOT NULL` | rewrite no, writes yes (blocking-lock) | rewrite no, lock Sch-M (log 740 B at 1000 rows, 740 B at 100000) | yes |
| `AlterColumnType nvarchar(20) -> nvarchar(max) NULL` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock Sch-M (log 141660 B at 1000 rows, 15153672 B at 100000) | yes |
| `AlterColumnType varchar(20) -> varchar(50) NULL` | rewrite no, writes yes (blocking-lock) | rewrite no, lock Sch-M (log 740 B at 1000 rows, 740 B at 100000) | yes |
| `AlterColumnType int -> bigint NULL` | rewrite yes, writes yes (table-rewrite) | rewrite yes, lock Sch-M (log 129584 B at 1000 rows, 12801584 B at 100000) | yes |
| `SetNotNull int -> int NOT NULL` | rewrite no, writes yes (blocking-lock) | rewrite no, lock Sch-M (log 1408 B at 1000 rows, 1408 B at 100000) | yes |
| `AlterColumnType int NOT NULL -> int NULL` | rewrite no, writes yes (blocking-lock) | rewrite no, lock Sch-M (log 596 B at 1000 rows, 596 B at 100000) | yes |
| `AlterColumnType int -> int NULL` | rewrite no, writes yes (blocking-lock) | rewrite no, lock Sch-M (log 312 B at 1000 rows, 312 B at 100000) | yes |
| `AlterColumnType decimal(10, 2) -> decimal(12, 2) NULL` | rewrite yes, writes yes (table-rewrite) | rewrite no, lock Sch-M (log 1408 B at 1000 rows, 1408 B at 100000) | no: rewrite declared yes, observed no |
| `UpdateRows UPDATE WHERE id <= 10` | rewrite no, writes no claim (data-backfill) | rewrite no, lock IX (log 1320 B at 1000 rows, 1320 B at 100000) | yes |
| `UpdateRows UPDATE WHERE id > 0` | rewrite no, writes no claim (data-backfill) | rewrite yes, lock IX (log 120120 B at 1000 rows, 10499912 B at 100000) | no: rewrite declared no, observed yes |
| `UpdateRows UPDATE` | rewrite yes, writes no claim (data-backfill) | rewrite yes, lock IX (log 120120 B at 1000 rows, 10499912 B at 100000) | yes |
| `DeleteRows DELETE` | rewrite yes, writes no claim (data-backfill) | rewrite yes, lock IX (log 112120 B at 1000 rows, 9938848 B at 100000) | yes |

## Reading the disagreements

- On SQL Server, `ALTER COLUMN ... NOT NULL` that restates a different type (`SetNotNull status`, `SetNotNull quantity`) is classified `SetNotNull`, while PostgreSQL's `ALTER COLUMN ... TYPE` for the same EF operation is `AlterColumnType`. The measured rewrite is real; the defect to fix is the classification, which only the catalog can settle (is the restated type the column's current type?). That is the type-change phase.
- The declared side reads only what the engine's findings say. A primary key or a unique constraint on SQL Server counts as a declared index build because the blocking-lock finding says "unique index over the whole table"; no rule other than that text claims it.
- A data change (`UPDATE`, `DELETE`) on PostgreSQL is measured as the WAL it writes, on the same statement run on a table ten times smaller (500 and 5,000 rows); on SQL Server, as the log, like any other statement. With no `WHERE` the writes grow with the rows on both; with a `WHERE` that matches a few rows they do not. The engine cannot tell a `WHERE` that matches a few rows from one that matches them all (`WHERE id > 0`), so it declares the writes as depending on the rows matched, and that row is a pinned disagreement.
