START TRANSACTION;
ALTER SEQUENCE orderitemseq SET SCHEMA ordering;

ALTER TABLE ordering.orderstatus ALTER COLUMN "Id" DROP DEFAULT;

ALTER TABLE ordering.cardtypes ALTER COLUMN "Id" DROP DEFAULT;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20231021004633_FixOrderitemseqSchema', '10.0.15');

COMMIT;

