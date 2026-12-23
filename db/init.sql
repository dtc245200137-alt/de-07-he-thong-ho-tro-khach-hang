-- Schema initialization for Support Ticket System (PostgreSQL)
-- Matches Support.Infrastructure.Data.SupportDbContext EF Core model

CREATE TABLE IF NOT EXISTS "Tickets" (
    "Id" UUID PRIMARY KEY,
    "RequesterId" VARCHAR(100) NOT NULL,
    "RequesterName" VARCHAR(150) NOT NULL,
    "Title" VARCHAR(200) NOT NULL,
    "Description" TEXT NOT NULL,
    "Priority" VARCHAR(20) NOT NULL,
    "Status" VARCHAR(20) NOT NULL,
    "AssignedGroup" VARCHAR(100) NULL,
    "Assignee" VARCHAR(100) NULL,
    "CorrelationId" VARCHAR(100) NOT NULL,
    "CreatedAt" TIMESTAMPTZ NOT NULL,
    "UpdatedAt" TIMESTAMPTZ NOT NULL
);

CREATE INDEX IF NOT EXISTS "IX_Tickets_RequesterId" ON "Tickets" ("RequesterId");
CREATE INDEX IF NOT EXISTS "IX_Tickets_Status_Priority" ON "Tickets" ("Status", "Priority");
CREATE INDEX IF NOT EXISTS "IX_Tickets_CreatedAt" ON "Tickets" ("CreatedAt" DESC);

CREATE TABLE IF NOT EXISTS "TicketHistory" (
    "Id" UUID PRIMARY KEY,
    "TicketId" UUID NOT NULL,
    "EventType" VARCHAR(60) NOT NULL,
    "FromStatus" VARCHAR(20) NULL,
    "ToStatus" VARCHAR(20) NOT NULL,
    "AssignedGroup" VARCHAR(100) NULL,
    "Assignee" VARCHAR(100) NULL,
    "Actor" VARCHAR(120) NOT NULL,
    "Note" TEXT NULL,
    "CorrelationId" VARCHAR(100) NOT NULL,
    "OccurredAt" TIMESTAMPTZ NOT NULL,
    CONSTRAINT "FK_TicketHistory_Tickets_TicketId"
        FOREIGN KEY ("TicketId") REFERENCES "Tickets" ("Id") ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS "IX_TicketHistory_TicketId_OccurredAt" ON "TicketHistory" ("TicketId", "OccurredAt");

CREATE TABLE IF NOT EXISTS "ProcessedEvents" (
    "EventId" UUID NOT NULL,
    "ConsumerName" VARCHAR(100) NOT NULL,
    "EventType" VARCHAR(60) NOT NULL,
    "CorrelationId" VARCHAR(100) NOT NULL,
    "ProcessedAt" TIMESTAMPTZ NOT NULL,
    PRIMARY KEY ("EventId", "ConsumerName")
);

CREATE INDEX IF NOT EXISTS "IX_ProcessedEvents_ProcessedAt" ON "ProcessedEvents" ("ProcessedAt" DESC);
