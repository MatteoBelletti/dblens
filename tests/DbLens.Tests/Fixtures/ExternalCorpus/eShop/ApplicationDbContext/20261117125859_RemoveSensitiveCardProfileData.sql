START TRANSACTION;
ALTER TABLE "AspNetUsers" DROP COLUMN "CardHolderName";

ALTER TABLE "AspNetUsers" DROP COLUMN "CardNumber";

ALTER TABLE "AspNetUsers" DROP COLUMN "CardType";

ALTER TABLE "AspNetUsers" DROP COLUMN "Expiration";

ALTER TABLE "AspNetUsers" DROP COLUMN "SecurityNumber";

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261117125859_RemoveSensitiveCardProfileData', '10.0.15');

COMMIT;

