-- Core read model: buildings, units, bills, payments and notes from past cases.
-- Idempotent: each table is created only if it does not exist yet.

IF OBJECT_ID('dbo.Buildings') IS NULL
CREATE TABLE dbo.Buildings (
    Id    INT IDENTITY PRIMARY KEY,
    Name  NVARCHAR(100) NOT NULL,
    City  NVARCHAR(60)  NOT NULL
);

IF OBJECT_ID('dbo.Units') IS NULL
CREATE TABLE dbo.Units (
    Id          INT IDENTITY PRIMARY KEY,
    BuildingId  INT NOT NULL REFERENCES dbo.Buildings (Id),
    Number      NVARCHAR(10) NOT NULL,
    AreaM2      DECIMAL(6, 2) NOT NULL,
    Residents   TINYINT NOT NULL,
    CONSTRAINT UQ_Units_Building_Number UNIQUE (BuildingId, Number)
);

-- No unique constraint on InvoiceNumber on purpose: duplicates do happen in real
-- data, and detecting them is the application's job.
IF OBJECT_ID('dbo.Bills') IS NULL
CREATE TABLE dbo.Bills (
    Id               INT IDENTITY PRIMARY KEY,
    UnitId           INT NOT NULL REFERENCES dbo.Units (Id),
    Utility          VARCHAR(12) NOT NULL CHECK (Utility IN ('water', 'electricity')),
    Provider         NVARCHAR(60) NOT NULL,
    InvoiceNumber    VARCHAR(30) NOT NULL,
    PeriodMonth      DATE NOT NULL CHECK (DAY(PeriodMonth) = 1),
    Consumption      DECIMAL(10, 2) NOT NULL,
    ConsumptionUnit  VARCHAR(5) NOT NULL CHECK (ConsumptionUnit IN ('m3', 'kWh')),
    Amount           DECIMAL(10, 2) NOT NULL CHECK (Amount >= 0),
    DueDate          DATE NOT NULL,
    ReceivedAt       DATETIME2(0) NOT NULL,
    CONSTRAINT CK_Bills_Unit_Matches_Utility CHECK (
        (Utility = 'water' AND ConsumptionUnit = 'm3')
        OR (Utility = 'electricity' AND ConsumptionUnit = 'kWh'))
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID('dbo.Bills') AND name = 'IX_Bills_Unit_Utility_Period')
CREATE INDEX IX_Bills_Unit_Utility_Period ON dbo.Bills (UnitId, Utility, PeriodMonth);

IF OBJECT_ID('dbo.Payments') IS NULL
CREATE TABLE dbo.Payments (
    Id      INT IDENTITY PRIMARY KEY,
    BillId  INT NOT NULL REFERENCES dbo.Bills (Id),
    PaidOn  DATE NOT NULL,
    Amount  DECIMAL(10, 2) NOT NULL CHECK (Amount > 0)
);

-- Short write-ups of past investigations, used by the agent as precedent.
IF OBJECT_ID('dbo.CaseNotes') IS NULL
CREATE TABLE dbo.CaseNotes (
    Id          INT IDENTITY PRIMARY KEY,
    Utility     VARCHAR(12) NOT NULL CHECK (Utility IN ('water', 'electricity')),
    Category    VARCHAR(30) NOT NULL,
    Note        NVARCHAR(1000) NOT NULL,
    Resolution  VARCHAR(10) NOT NULL CHECK (Resolution IN ('release', 'hold', 'credit')),
    CreatedOn   DATE NOT NULL
);
