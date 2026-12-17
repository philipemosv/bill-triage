-- Human approval and the append-only ledger.
-- Proposals: what the agent proposed (only proposals that passed validation).
-- Decisions: one human decision per proposal.
-- LedgerEntries: money adjustments. Corrections are new rows (for example a
-- reversal entry), never UPDATE or DELETE; the app identity is denied both.

IF OBJECT_ID('dbo.Proposals') IS NULL
CREATE TABLE dbo.Proposals (
    Id             INT IDENTITY PRIMARY KEY,
    BillId         INT NOT NULL REFERENCES dbo.Bills (Id),
    Action         VARCHAR(10) NOT NULL CHECK (Action IN ('release', 'hold', 'credit')),
    Explanation    NVARCHAR(2000) NOT NULL,
    EvidenceJson   NVARCHAR(MAX) NOT NULL,
    CreditAmount   DECIMAL(10, 2) NULL CHECK (CreditAmount > 0),
    Model          VARCHAR(60) NOT NULL,
    ToolCallsJson  NVARCHAR(MAX) NOT NULL,
    InputTokens    INT NULL,
    OutputTokens   INT NULL,
    CreatedAt      DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    -- A credit always carries its amount; other actions never do.
    CONSTRAINT CK_Proposals_Credit CHECK ((Action = 'credit' AND CreditAmount IS NOT NULL)
                                         OR (Action <> 'credit' AND CreditAmount IS NULL))
);

IF OBJECT_ID('dbo.Decisions') IS NULL
CREATE TABLE dbo.Decisions (
    Id          INT IDENTITY PRIMARY KEY,
    ProposalId  INT NOT NULL REFERENCES dbo.Proposals (Id),
    Decision    VARCHAR(10) NOT NULL CHECK (Decision IN ('approve', 'reject')),
    DecidedBy   NVARCHAR(100) NOT NULL,
    Note        NVARCHAR(500) NULL,
    DecidedAt   DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT UQ_Decisions_Proposal UNIQUE (ProposalId)   -- one decision per proposal
);

-- IdempotencyKey identifies the adjustment itself (for a credit: unit, utility,
-- month and invoice), so the same overpayment can never be credited twice, even
-- from two different proposals or a repeated request.
IF OBJECT_ID('dbo.LedgerEntries') IS NULL
CREATE TABLE dbo.LedgerEntries (
    Id              INT IDENTITY PRIMARY KEY,
    IdempotencyKey  VARCHAR(200) NOT NULL,
    EntryType       VARCHAR(20) NOT NULL CHECK (EntryType IN ('credit')),
    UnitId          INT NOT NULL REFERENCES dbo.Units (Id),
    BillId          INT NOT NULL REFERENCES dbo.Bills (Id),
    ProposalId      INT NOT NULL REFERENCES dbo.Proposals (Id),
    DecisionId      INT NOT NULL REFERENCES dbo.Decisions (Id),
    Amount          DECIMAL(10, 2) NOT NULL CHECK (Amount > 0),
    CreatedAt       DATETIME2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT UQ_LedgerEntries_IdempotencyKey UNIQUE (IdempotencyKey)
);

-- The API may read everything (db_datareader, script 003) and insert into these
-- three tables only. UPDATE and DELETE are explicitly denied, so "append-only" is
-- enforced by the database, not just by the code.
GRANT INSERT ON dbo.Proposals TO [$(AppName)];
GRANT INSERT ON dbo.Decisions TO [$(AppName)];
GRANT INSERT ON dbo.LedgerEntries TO [$(AppName)];
DENY UPDATE, DELETE ON dbo.Proposals TO [$(AppName)];
DENY UPDATE, DELETE ON dbo.Decisions TO [$(AppName)];
DENY UPDATE, DELETE ON dbo.LedgerEntries TO [$(AppName)];
