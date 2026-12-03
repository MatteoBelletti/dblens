#!/usr/bin/env bash
# Builds a PostgreSQL database the size a migration starts to hurt at, apart from the demo: dblens_scale, the shop
# schema of the EF Core fixtures at its third migration (DropUserDateOfBirth) with millions of rows. The demo database
# (dblens_demo) is not touched, and dblens_reader can read the new one. The case study (docs/case-study.md) runs on it.
#
#   scripts/scale-demo.sh [orders]      # default 5000000; the other tables scale with it
#
# Needs the demo container (docker compose up -d) and psql. The admin login is the one of the demo's compose file;
# PGHOST, PGPORT, PGUSER and PGPASSWORD override it. Run it again to start from scratch.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
orders="${1:-5000000}"
export PGHOST="${PGHOST:-localhost}" PGPORT="${PGPORT:-5433}" PGUSER="${PGUSER:-postgres}" PGPASSWORD="${PGPASSWORD:-devpassword}"
fixtures="$root/tests/DbLens.Tests/Fixtures/EfSnapshots/ef10/PostgreSql"

psql -qAt -d postgres -v ON_ERROR_STOP=1 <<SQL
DROP DATABASE IF EXISTS dblens_scale WITH (FORCE);
CREATE DATABASE dblens_scale;
SQL

for migration in Init AddPayments DropUserDateOfBirth; do
  psql -q -d dblens_scale -v ON_ERROR_STOP=1 -f "$fixtures/$migration.sql" > /dev/null
done

psql -q -d dblens_scale -v ON_ERROR_STOP=1 <<SQL
\timing off
INSERT INTO shop.categories (name) SELECT 'category ' || g FROM generate_series(1, $orders / 10) g;
INSERT INTO shop.users (email, first_name, last_name, created_at)
  SELECT 'u' || g || '@shop.test', 'first', 'last', now() - (g % 1000 || ' days')::interval FROM generate_series(1, $orders / 10) g;
INSERT INTO shop.products (name, sku, price, stock, category_id)
  SELECT 'product ' || g, 'sku' || g, 9.5 + g % 100, g % 50, 1 + g % ($orders / 10) FROM generate_series(1, $orders / 5) g;
INSERT INTO shop.orders (user_id, total, status, created_at)
  SELECT 1 + g % ($orders / 10), 10 + g % 90, (ARRAY['new','paid','shipped','cancelled'])[1 + g % 4], now() - (g % 1000 || ' days')::interval
  FROM generate_series(1, $orders) g;
INSERT INTO shop.order_items (order_id, product_id, quantity, unit_price)
  SELECT 1 + g % $orders, 1 + g % ($orders / 5), 1 + g % 5, 9.5 FROM generate_series(1, $orders) g;
ANALYZE;
GRANT CONNECT ON DATABASE dblens_scale TO dblens_reader;
SQL

psql -qAt -d dblens_scale -c "SELECT relname, reltuples::bigint AS rows, pg_size_pretty(pg_total_relation_size(oid)) AS size FROM pg_class WHERE relnamespace = 'shop'::regnamespace AND relkind = 'r' ORDER BY pg_total_relation_size(oid) DESC"
echo "dblens_scale ready: Host=$PGHOST;Port=$PGPORT;Database=dblens_scale;Username=dblens_reader;Password=readerpassword"
