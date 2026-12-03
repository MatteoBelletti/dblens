CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'ordering') THEN
        CREATE SCHEMA ordering;
    END IF;
END $EF$;

CREATE SEQUENCE ordering.buyerseq START WITH 1 INCREMENT BY 10 NO CYCLE;

CREATE SEQUENCE orderitemseq START WITH 1 INCREMENT BY 10 NO CYCLE;

CREATE SEQUENCE ordering.orderseq START WITH 1 INCREMENT BY 10 NO CYCLE;

CREATE SEQUENCE ordering.paymentseq START WITH 1 INCREMENT BY 10 NO CYCLE;

CREATE TABLE ordering.buyers (
    "Id" integer NOT NULL,
    "IdentityGuid" character varying(200) NOT NULL,
    "Name" text,
    CONSTRAINT "PK_buyers" PRIMARY KEY ("Id")
);

CREATE TABLE ordering.cardtypes (
    "Id" integer NOT NULL DEFAULT 1,
    "Name" character varying(200) NOT NULL,
    CONSTRAINT "PK_cardtypes" PRIMARY KEY ("Id")
);

CREATE TABLE ordering.orderstatus (
    "Id" integer NOT NULL DEFAULT 1,
    "Name" character varying(200) NOT NULL,
    CONSTRAINT "PK_orderstatus" PRIMARY KEY ("Id")
);

CREATE TABLE ordering.requests (
    "Id" uuid NOT NULL,
    "Name" text NOT NULL,
    "Time" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_requests" PRIMARY KEY ("Id")
);

CREATE TABLE ordering.paymentmethods (
    "Id" integer NOT NULL,
    "CardTypeId" integer NOT NULL,
    "BuyerId" integer NOT NULL,
    "Alias" character varying(200) NOT NULL,
    "CardHolderName" character varying(200) NOT NULL,
    "CardNumber" character varying(25) NOT NULL,
    "Expiration" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_paymentmethods" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_paymentmethods_buyers_BuyerId" FOREIGN KEY ("BuyerId") REFERENCES ordering.buyers ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_paymentmethods_cardtypes_CardTypeId" FOREIGN KEY ("CardTypeId") REFERENCES ordering.cardtypes ("Id") ON DELETE CASCADE
);

CREATE TABLE ordering.orders (
    "Id" integer NOT NULL,
    "Address_Street" text,
    "Address_City" text,
    "Address_State" text,
    "Address_Country" text,
    "Address_ZipCode" text,
    "OrderStatusId" integer NOT NULL,
    "Description" text,
    "BuyerId" integer,
    "OrderDate" timestamp with time zone NOT NULL,
    "PaymentMethodId" integer,
    CONSTRAINT "PK_orders" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_orders_buyers_BuyerId" FOREIGN KEY ("BuyerId") REFERENCES ordering.buyers ("Id"),
    CONSTRAINT "FK_orders_orderstatus_OrderStatusId" FOREIGN KEY ("OrderStatusId") REFERENCES ordering.orderstatus ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_orders_paymentmethods_PaymentMethodId" FOREIGN KEY ("PaymentMethodId") REFERENCES ordering.paymentmethods ("Id") ON DELETE RESTRICT
);

CREATE TABLE ordering."orderItems" (
    "Id" integer NOT NULL,
    "ProductId" integer NOT NULL,
    "OrderId" integer NOT NULL,
    "Discount" numeric NOT NULL,
    "PictureUrl" text,
    "ProductName" text NOT NULL,
    "UnitPrice" numeric NOT NULL,
    "Units" integer NOT NULL,
    CONSTRAINT "PK_orderItems" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_orderItems_orders_OrderId" FOREIGN KEY ("OrderId") REFERENCES ordering.orders ("Id") ON DELETE CASCADE
);

CREATE UNIQUE INDEX "IX_buyers_IdentityGuid" ON ordering.buyers ("IdentityGuid");

CREATE INDEX "IX_orderItems_OrderId" ON ordering."orderItems" ("OrderId");

CREATE INDEX "IX_orders_BuyerId" ON ordering.orders ("BuyerId");

CREATE INDEX "IX_orders_OrderStatusId" ON ordering.orders ("OrderStatusId");

CREATE INDEX "IX_orders_PaymentMethodId" ON ordering.orders ("PaymentMethodId");

CREATE INDEX "IX_paymentmethods_BuyerId" ON ordering.paymentmethods ("BuyerId");

CREATE INDEX "IX_paymentmethods_CardTypeId" ON ordering.paymentmethods ("CardTypeId");

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20230925222426_Initial', '10.0.15');

COMMIT;

