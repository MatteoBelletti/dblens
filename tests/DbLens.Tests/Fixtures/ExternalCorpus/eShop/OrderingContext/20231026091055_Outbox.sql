START TRANSACTION;
CREATE TABLE ordering."IntegrationEventLog" (
    "EventId" uuid NOT NULL,
    "EventTypeName" text NOT NULL,
    "State" integer NOT NULL,
    "TimesSent" integer NOT NULL,
    "CreationTime" timestamp with time zone NOT NULL,
    "Content" text NOT NULL,
    "TransactionId" uuid NOT NULL,
    CONSTRAINT "PK_IntegrationEventLog" PRIMARY KEY ("EventId")
);

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20231026091055_Outbox', '10.0.15');

COMMIT;

