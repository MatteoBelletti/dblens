BEGIN TRANSACTION;
UPDATE shop.orders SET status = 'new' WHERE status IS NULL

ALTER TABLE [shop].[categories] DROP CONSTRAINT [FK_categories_categories_parent_id];

ALTER TABLE [shop].[products] DROP CONSTRAINT [FK_products_categories_category_id];

DROP INDEX [ix_products_sku] ON [shop].[products];

DROP INDEX [ix_orders_status] ON [shop].[orders];

DROP INDEX [IX_orders_user_id] ON [shop].[orders];

ALTER TABLE [shop].[categories] DROP CONSTRAINT [PK_categories];

DROP INDEX [IX_categories_parent_id] ON [shop].[categories];

DECLARE @var nvarchar(max);
SELECT @var = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[shop].[products]') AND [c].[name] = N'stock');
IF @var IS NOT NULL EXEC(N'ALTER TABLE [shop].[products] DROP CONSTRAINT ' + @var + ';');
ALTER TABLE [shop].[products] DROP COLUMN [stock];

EXEC sp_rename N'[shop].[categories]', N'product_categories', 'OBJECT';

EXEC sp_rename N'[shop].[users].[phone]', N'phone_number', 'COLUMN';

CREATE SEQUENCE [shop].[order_numbers] AS int START WITH 1 INCREMENT BY 1 NO CYCLE;

DECLARE @var1 nvarchar(max);
SELECT @var1 = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[shop].[products]') AND [c].[name] = N'name');
IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [shop].[products] DROP CONSTRAINT ' + @var1 + ';');
ALTER TABLE [shop].[products] ALTER COLUMN [name] nvarchar(400) NOT NULL;

DROP INDEX [IX_products_category_id] ON [shop].[products];
DECLARE @var2 nvarchar(max);
SELECT @var2 = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[shop].[products]') AND [c].[name] = N'category_id');
IF @var2 IS NOT NULL EXEC(N'ALTER TABLE [shop].[products] DROP CONSTRAINT ' + @var2 + ';');
UPDATE [shop].[products] SET [category_id] = CAST(0 AS bigint) WHERE [category_id] IS NULL;
ALTER TABLE [shop].[products] ALTER COLUMN [category_id] bigint NOT NULL;
ALTER TABLE [shop].[products] ADD DEFAULT CAST(0 AS bigint) FOR [category_id];
CREATE INDEX [IX_products_category_id] ON [shop].[products] ([category_id]);

ALTER TABLE [shop].[products] ADD [description] nvarchar(max) NOT NULL DEFAULT N'';

DECLARE @var3 nvarchar(max);
SELECT @var3 = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[shop].[orders]') AND [c].[name] = N'status');
IF @var3 IS NOT NULL EXEC(N'ALTER TABLE [shop].[orders] DROP CONSTRAINT ' + @var3 + ';');
ALTER TABLE [shop].[orders] ALTER COLUMN [status] nvarchar(10) NOT NULL;

ALTER TABLE [shop].[orders] ADD [currency] nvarchar(3) NOT NULL DEFAULT N'EUR';

ALTER TABLE [shop].[orders] ADD [is_gift] bit NOT NULL DEFAULT CAST(0 AS bit);

ALTER TABLE [shop].[orders] ADD [priority] bigint NOT NULL DEFAULT CAST(0 AS bigint);

ALTER TABLE [shop].[orders] ADD [shipped_by_id] bigint NULL;

DECLARE @var4 nvarchar(max);
SELECT @var4 = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[shop].[order_items]') AND [c].[name] = N'quantity');
IF @var4 IS NOT NULL EXEC(N'ALTER TABLE [shop].[order_items] DROP CONSTRAINT ' + @var4 + ';');
ALTER TABLE [shop].[order_items] ALTER COLUMN [quantity] bigint NOT NULL;

ALTER TABLE [shop].[order_items] ADD [discounted_total] AS unit_price * 0.9;

ALTER TABLE [shop].[order_items] ADD [line_total] AS quantity * unit_price PERSISTED;

ALTER TABLE [shop].[product_categories] ADD CONSTRAINT [PK_product_categories] PRIMARY KEY ([id]);

CREATE UNIQUE INDEX [ix_products_sku] ON [shop].[products] ([sku]);

ALTER TABLE [shop].[products] ADD CONSTRAINT [ck_products_price] CHECK (price >= 0);

CREATE INDEX [ix_orders_open] ON [shop].[orders] ([total]) WHERE total > 0;

CREATE INDEX [IX_orders_shipped_by_id] ON [shop].[orders] ([shipped_by_id]);

CREATE INDEX [ix_orders_user_created] ON [shop].[orders] ([user_id], [created_at]);

CREATE UNIQUE INDEX [IX_product_categories_name] ON [shop].[product_categories] ([name]);

ALTER TABLE [shop].[orders] ADD CONSTRAINT [FK_orders_users_shipped_by_id] FOREIGN KEY ([shipped_by_id]) REFERENCES [shop].[users] ([id]) ON DELETE NO ACTION;

ALTER TABLE [shop].[products] ADD CONSTRAINT [FK_products_product_categories_category_id] FOREIGN KEY ([category_id]) REFERENCES [shop].[product_categories] ([id]) ON DELETE CASCADE;

INSERT INTO [shop].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261203010621_EfOperations', N'10.0.15');

COMMIT;
GO

