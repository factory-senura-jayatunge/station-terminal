-- Station terminal production database (SQL Server 2016 or later, LocalDB works for tests).
-- Statements are separated by GO lines.

CREATE TABLE dbo.WorkOrder (
    Barcode          NVARCHAR(64)  NOT NULL PRIMARY KEY,
    SequenceNumber   NVARCHAR(32)  NOT NULL,
    ProductionNumber NVARCHAR(32)  NOT NULL,
    NeedsTime        DATETIME2     NOT NULL,
    PartsGroup       NVARCHAR(32)  NOT NULL,
    Model            NVARCHAR(128) NULL
);
GO

CREATE TABLE dbo.Worker (
    Badge  NVARCHAR(32)  NOT NULL PRIMARY KEY,
    Name   NVARCHAR(128) NOT NULL,
    Active BIT           NOT NULL DEFAULT 1
);
GO

CREATE TABLE dbo.WorkerPermission (
    Badge      NVARCHAR(32) NOT NULL REFERENCES dbo.Worker (Badge),
    Permission NVARCHAR(64) NOT NULL,
    PRIMARY KEY (Badge, Permission)
);
GO

-- Release codes are stored as SHA-256 of the UTF-16 code: HASHBYTES('SHA2_256', N'<code>').
CREATE TABLE dbo.ReleaseCode (
    Workplace     NVARCHAR(16)  NOT NULL,
    CodeHash      VARBINARY(32) NOT NULL,
    ValidUntilUtc DATETIME2     NULL,
    PRIMARY KEY (Workplace, CodeHash)
);
GO

CREATE TABLE dbo.CycleResult (
    CycleId         BIGINT IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    Workplace       NVARCHAR(16) NOT NULL,
    StationRevision INT          NOT NULL,
    OrderBarcode    NVARCHAR(64) NULL,
    WorkerBadge     NVARCHAR(32) NULL,
    Result          NVARCHAR(16) NOT NULL,
    StartedUtc      DATETIME2    NOT NULL,
    FinishedUtc     DATETIME2    NOT NULL
);
GO

CREATE TABLE dbo.CycleStep (
    CycleId      BIGINT        NOT NULL REFERENCES dbo.CycleResult (CycleId),
    Position     INT           NOT NULL,
    StepId       NVARCHAR(64)  NOT NULL,
    ActivityType NVARCHAR(64)  NOT NULL,
    Status       NVARCHAR(16)  NOT NULL,
    Message      NVARCHAR(400) NULL,
    PRIMARY KEY (CycleId, Position)
);
GO

CREATE TABLE dbo.Downtime (
    DowntimeId      BIGINT IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    Workplace       NVARCHAR(16) NOT NULL,
    OrderBarcode    NVARCHAR(64) NULL,
    StartedUtc      DATETIME2    NOT NULL,
    ReleasedUtc     DATETIME2    NOT NULL,
    ReleaseAttempts INT          NOT NULL
);
GO
