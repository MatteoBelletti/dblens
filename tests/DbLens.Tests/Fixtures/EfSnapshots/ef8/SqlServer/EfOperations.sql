BEGIN TRANSACTION;
GO

UPDATE shop.orders SET status = 'new' WHERE status IS NULL
GO

ALTER TABLE [shop].[categories] DROP CONSTRAINT [FK_categories_categories_parent_id];
GO

ALTER TABLE [shop].[products] DROP CONSTRAINT [FK_products_categories_category_id];
GO

DROP INDEX [ix_products_sku] ON [shop].[products];
GO

DROP INDEX [ix_orders_status] ON [shop].[orders];
GO

DROP INDEX [IX_orders_user_id] ON [shop].[orders];
GO

ALTER TABLE [shop].[categories] DROP CONSTRAINT [PK_categories];
GO

DROP INDEX [IX_categories_parent_id] ON [shop].[categories];
GO

DECLARE @var0 sysname;
SELECT @var0 = [d].[name]
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[shop].[products]') AND [c].[name] = N'stock');
IF @var0 IS NOT NULL EXEC(N'ALTER TABLE [shop].[products] DROP CONSTRAINT [' + @var0 + '];');
ALTER TABLE [shop].[products] DROP COLUMN [stock];
GO

EXEC sp_rename N'[shop].[categories]', N'product_categories';
GO

EXEC sp_rename N'[shop].[users].[phone]', N'phone_number', N'COLUMN';
GO

CREATE SEQUENCE [shop].[order_numbers] AS int START WITH 1 INCREMENT BY 1 NO MINVALUE NO MAXVALUE NO CYCLE;
GO

DECLARE @var1 sysname;
SELECT @var1 = [d].[name]
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[shop].[products]') AND [c].[name] = N'name');
IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [shop].[products] DROP CONSTRAINT [' + @var1 + '];');
ALTER TABLE [shop].[products] ALTER COLUMN [name] nvarchar(400) NOT NULL;
GO

DROP INDEX [IX_products_category_id] ON [shop].[products];
DECLARE @var2 sysname;
SELECT @var2 = [d].[name]
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[shop].[products]') AND [c].[name] = N'category_id');
IF @var2 IS NOT NULL EXEC(N'ALTER TABLE [shop].[products] DROP CONSTRAINT [' + @var2 + '];');
UPDATE [shop].[products] SET [category_id] = CAST(0 AS bigint) WHERE [category_id] IS NULL;
ALTER TABLE [shop].[products] ALTER COLUMN [category_id] bigint NOT NULL;
ALTER TABLE [shop].[products] ADD DEFAULT CAST(0 AS bigint) FOR [category_id];
CREATE INDEX [IX_products_category_id] ON [shop].[products] ([category_id]);
GO

ALTER TABLE [shop].[products] ADD [description] nvarchar(max) NOT NULL DEFAULT N'';
GO

DECLARE @var3 sysname;
SELECT @var3 = [d].[name]
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[shop].[orders]') AND [c].[name] = N'status');
IF @var3 IS NOT NULL EXEC(N'ALTER TABLE [shop].[orders] DROP CONSTRAINT [' + @var3 + '];');
ALTER TABLE [shop].[orders] ALTER COLUMN [status] nvarchar(10) NOT NULL;
GO

ALTER TABLE [shop].[orders] ADD [currency] nvarchar(3) NOT NULL DEFAULT N'EUR';
GO

ALTER TABLE [shop].[orders] ADD [is_gift] bit NOT NULL DEFAULT CAST(0 AS bit);
GO

ALTER TABLE [shop].[orders] ADD [priority] bigint NOT NULL DEFAULT CAST(0 AS bigint);
GO

ALTER TABLE [shop].[orders] ADD [shipped_by_id] bigint NULL;
GO

DECLARE @var4 sysname;
SELECT @var4 = [d].[name]
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[shop].[order_items]') AND [c].[name] = N'quantity');
IF @var4 IS NOT NULL EXEC(N'ALTER TABLE [shop].[order_items] DROP CONSTRAINT [' + @var4 + '];');
ALTER TABLE [shop].[order_items] ALTER COLUMN [quantity] bigint NOT NULL;
GO

ALTER TABLE [shop].[order_items] ADD [discounted_total] AS unit_price * 0.9;
GO

ALTER TABLE [shop].[order_items] ADD [line_total] AS quantity * unit_price PERSISTED;
GO

ALTER TABLE [shop].[product_categories] ADD CONSTRAINT [PK_product_categories] PRIMARY KEY ([id]);
GO

CREATE UNIQUE INDEX [ix_products_sku] ON [shop].[products] ([sku]);
GO

ALTER TABLE [shop].[products] ADD CONSTRAINT [ck_products_price] CHECK (price >= 0);
GO

CREATE INDEX [ix_orders_open] ON [shop].[orders] ([total]) WHERE total > 0;
GO

CREATE INDEX [IX_orders_shipped_by_id] ON [shop].[orders] ([shipped_by_id]);
GO

CREATE INDEX [ix_orders_user_created] ON [shop].[orders] ([user_id], [created_at]);
GO

CREATE UNIQUE INDEX [IX_product_categories_name] ON [shop].[product_categories] ([name]);
GO

ALTER TABLE [shop].[orders] ADD CONSTRAINT [FK_orders_users_shipped_by_id] FOREIGN KEY ([shipped_by_id]) REFERENCES [shop].[users] ([id]) ON DELETE NO ACTION;
GO

ALTER TABLE [shop].[products] ADD CONSTRAINT [FK_products_product_categories_category_id] FOREIGN KEY ([category_id]) REFERENCES [shop].[product_categories] ([id]) ON DELETE CASCADE;
GO

INSERT INTO [shop].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261203010447_EfOperations', N'8.0.34');
GO

COMMIT;
GO

