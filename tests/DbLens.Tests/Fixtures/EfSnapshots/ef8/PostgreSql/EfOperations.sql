START TRANSACTION;

UPDATE shop.orders SET status = 'new' WHERE status IS NULL

ALTER TABLE shop.categories DROP CONSTRAINT "FK_categories_categories_parent_id";

ALTER TABLE shop.products DROP CONSTRAINT "FK_products_categories_category_id";

DROP INDEX shop.ix_products_sku;

DROP INDEX shop.ix_orders_status;

DROP INDEX shop."IX_orders_user_id";

ALTER TABLE shop.categories DROP CONSTRAINT "PK_categories";

DROP INDEX shop."IX_categories_parent_id";

ALTER TABLE shop.products DROP COLUMN stock;

ALTER TABLE shop.categories RENAME TO product_categories;

ALTER TABLE shop.users RENAME COLUMN phone TO phone_number;

CREATE SEQUENCE shop.order_numbers AS integer START WITH 1 INCREMENT BY 1 NO MINVALUE NO MAXVALUE NO CYCLE;

ALTER TABLE shop.products ALTER COLUMN name TYPE character varying(400);

UPDATE shop.products SET category_id = 0 WHERE category_id IS NULL;
ALTER TABLE shop.products ALTER COLUMN category_id SET NOT NULL;
ALTER TABLE shop.products ALTER COLUMN category_id SET DEFAULT 0;

ALTER TABLE shop.products ADD description text NOT NULL DEFAULT '';

ALTER TABLE shop.orders ALTER COLUMN status TYPE character varying(10);

ALTER TABLE shop.orders ADD currency character varying(3) NOT NULL DEFAULT 'EUR';

ALTER TABLE shop.orders ADD is_gift boolean NOT NULL DEFAULT FALSE;

ALTER TABLE shop.orders ADD priority bigint NOT NULL DEFAULT 0;

ALTER TABLE shop.orders ADD shipped_by_id bigint;

ALTER TABLE shop.order_items ALTER COLUMN quantity TYPE bigint;

ALTER TABLE shop.order_items ADD line_total numeric(12,2) GENERATED ALWAYS AS (quantity * unit_price) STORED NOT NULL;

ALTER TABLE shop.product_categories ADD CONSTRAINT "PK_product_categories" PRIMARY KEY (id);

CREATE UNIQUE INDEX ix_products_sku ON shop.products (sku);

ALTER TABLE shop.products ADD CONSTRAINT ck_products_price CHECK (price >= 0);

CREATE INDEX ix_orders_open ON shop.orders (total) WHERE total > 0;

CREATE INDEX "IX_orders_shipped_by_id" ON shop.orders (shipped_by_id);

CREATE INDEX ix_orders_user_created ON shop.orders (user_id, created_at);

CREATE UNIQUE INDEX "IX_product_categories_name" ON shop.product_categories (name);

ALTER TABLE shop.orders ADD CONSTRAINT "FK_orders_users_shipped_by_id" FOREIGN KEY (shipped_by_id) REFERENCES shop.users (id) ON DELETE RESTRICT;

ALTER TABLE shop.products ADD CONSTRAINT "FK_products_product_categories_category_id" FOREIGN KEY (category_id) REFERENCES shop.product_categories (id) ON DELETE CASCADE;

INSERT INTO shop."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261203010424_EfOperations', '8.0.34');

COMMIT;

