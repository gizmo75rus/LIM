BEGIN;

ALTER TABLE lis_adapter.orders ADD COLUMN IF NOT EXISTS "ConsumerInstrumentId" uuid;
UPDATE lis_adapter.orders
SET "ConsumerInstrumentId" = COALESCE("Payload"::jsonb ->> 'consumerInstrumentId', "Payload"::jsonb ->> 'ConsumerInstrumentId')::uuid
WHERE "ConsumerInstrumentId" IS NULL;
ALTER TABLE lis_adapter.orders ALTER COLUMN "ConsumerInstrumentId" SET NOT NULL;
CREATE INDEX IF NOT EXISTS "IX_orders_SourceId_ConsumerInstrumentId" ON lis_adapter.orders ("SourceId", "ConsumerInstrumentId");

ALTER TABLE lis_adapter.outbox ADD COLUMN IF NOT EXISTS "Kind" text NOT NULL DEFAULT 'OrderChanged';
ALTER TABLE lis_adapter.outbox ADD COLUMN IF NOT EXISTS "DestinationQueue" text;
ALTER TABLE lis_adapter.raw_data ADD COLUMN IF NOT EXISTS "IsWriteAttempt" boolean NOT NULL DEFAULT false;
ALTER TABLE lis_adapter.raw_data ADD COLUMN IF NOT EXISTS "Profile" integer;

CREATE TABLE IF NOT EXISTS lis_adapter.instrument_events (
    "Id" uuid NOT NULL,
    "ConsumerInstrumentId" uuid NOT NULL,
    "Kind" text NOT NULL,
    "TransportKey" text NOT NULL,
    "Payload" text NOT NULL,
    "StoredAt" timestamp with time zone NOT NULL,
    "ProcessingState" text NOT NULL,
    CONSTRAINT "PK_instrument_events" PRIMARY KEY ("Kind", "Id")
);

COMMIT;
