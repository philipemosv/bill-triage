-- Extra planted scenarios for the agent evals. Fake data, insert-only, idempotent.
--   * Unit 202 (Aurora): a late reconnection fee arrives for November with its own
--     invoice number but exactly the amount of the regular bill. Flagged as a
--     possible duplicate; it is legitimate.
--   * Unit 12 (Ipe): the November water bill arrives twice with the same invoice
--     number and nothing has been paid yet. Hold the copy; there is nothing to credit.
--   * Policy note: a water spike with no known cause (suspected leak) is held until
--     maintenance inspects the unit.

SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM dbo.Bills WHERE InvoiceNumber = 'E-202611-0004-RF')
INSERT dbo.Bills (UnitId, Utility, Provider, InvoiceNumber, PeriodMonth,
                  Consumption, ConsumptionUnit, Amount, DueDate, ReceivedAt)
SELECT UnitId, Utility, Provider, 'E-202611-0004-RF', PeriodMonth,
       0, ConsumptionUnit, Amount, DueDate, DATEADD(DAY, 4, ReceivedAt)
FROM dbo.Bills
WHERE InvoiceNumber = 'E-202611-0004';

IF (SELECT COUNT(*) FROM dbo.Bills WHERE InvoiceNumber = 'W-202611-0006') = 1
INSERT dbo.Bills (UnitId, Utility, Provider, InvoiceNumber, PeriodMonth,
                  Consumption, ConsumptionUnit, Amount, DueDate, ReceivedAt)
SELECT UnitId, Utility, Provider, InvoiceNumber, PeriodMonth,
       Consumption, ConsumptionUnit, Amount, DueDate, DATEADD(DAY, 2, ReceivedAt)
FROM dbo.Bills
WHERE InvoiceNumber = 'W-202611-0006';

IF NOT EXISTS (SELECT 1 FROM dbo.CaseNotes WHERE Category = 'leak_policy')
INSERT dbo.CaseNotes (Utility, Category, Note, Resolution, CreatedOn) VALUES
('water', 'leak_policy',
 N'Building policy since June 2026: when a unit''s water consumption is far above its history and the cause is unknown (suspected leak), hold the bill until maintenance inspects the unit and the owner is informed. Release it after the inspection, since the water was really used.',
 'hold', '2026-06-15');

COMMIT TRANSACTION;
