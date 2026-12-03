START TRANSACTION;
ALTER TABLE ordering.paymentmethods DROP CONSTRAINT "FK_paymentmethods_cardtypes_CardTypeId";

DROP TABLE ordering.cardtypes;

DROP INDEX ordering."IX_paymentmethods_CardTypeId";

ALTER TABLE ordering.paymentmethods ADD "PaymentToken" character varying(200);

UPDATE ordering.paymentmethods SET "PaymentToken" = 'legacy-' || "Id"::text;

ALTER TABLE ordering.paymentmethods ALTER COLUMN "PaymentToken" SET NOT NULL;

ALTER TABLE ordering.paymentmethods DROP COLUMN "CardNumber";

ALTER TABLE ordering.paymentmethods DROP COLUMN "CardTypeId";

ALTER TABLE ordering.paymentmethods DROP COLUMN "Expiration";

ALTER TABLE ordering.paymentmethods DROP COLUMN "CardHolderName";

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261118154013_RemoveSensitivePaymentMethodData', '10.0.15');

COMMIT;

