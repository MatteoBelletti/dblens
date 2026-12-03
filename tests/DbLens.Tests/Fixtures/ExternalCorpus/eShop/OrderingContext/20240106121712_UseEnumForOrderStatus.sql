START TRANSACTION;
ALTER TABLE ordering.orders ADD "OrderStatus" character varying(30) NOT NULL DEFAULT '';

UPDATE ordering.orders 
SET "OrderStatus" = s."Name"
FROM ordering.orderstatus s
WHERE s."Id" = orders."OrderStatusId";

ALTER TABLE ordering.orders DROP CONSTRAINT "FK_orders_orderstatus_OrderStatusId";

DROP TABLE ordering.orderstatus;

DROP INDEX ordering."IX_orders_OrderStatusId";

ALTER TABLE ordering.orders DROP COLUMN "OrderStatusId";

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20240106121712_UseEnumForOrderStatus', '10.0.15');

COMMIT;

