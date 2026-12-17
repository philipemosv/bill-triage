-- Fake data only. Two buildings, eight units, twelve months (Dec 2025 – Nov 2026) of
-- water and electricity bills. Deterministic: no RAND(), same data every run.
--
-- Planted scenarios, all in the latest month (November 2026), whose bills
-- arrived in early December and fall due on 20 December:
--   * Unit 102 (Aurora): water consumption about 3x its history (likely leak).
--   * Unit 201 (Aurora): electricity bill received twice, same invoice number,
--     and both copies were paid by auto-debit (true duplicate, paid twice).
--   * Unit 22 (Ipe): vacant, billed the minimum tariff every month, so the
--     amount repeats although it is legitimate.
--   * Ipe building: electricity up exactly 20% over October for every occupied
--     unit (heat wave), so a raw jump must be compared with the building before
--     calling it an anomaly.
-- Bills up to October are paid; November bills are open, except unit 201's
-- duplicated electricity bill.
-- Runs in one transaction: a failure leaves the tables empty, so a rerun retries.

IF EXISTS (SELECT 1 FROM dbo.Buildings)
BEGIN
    PRINT 'Seed skipped: data already present.';
    RETURN;
END;

SET XACT_ABORT ON;
BEGIN TRANSACTION;

SET IDENTITY_INSERT dbo.Buildings ON;
INSERT dbo.Buildings (Id, Name, City) VALUES
    (1, N'Aurora Residence', N'São Paulo'),
    (2, N'Ipe Tower',        N'Curitiba');
SET IDENTITY_INSERT dbo.Buildings OFF;

SET IDENTITY_INSERT dbo.Units ON;
INSERT dbo.Units (Id, BuildingId, Number, AreaM2, Residents) VALUES
    (1, 1, N'101', 62.0, 2),
    (2, 1, N'102', 75.5, 3),
    (3, 1, N'201', 48.0, 1),
    (4, 1, N'202', 90.0, 4),
    (5, 2, N'11',  55.0, 2),
    (6, 2, N'12',  70.0, 3),
    (7, 2, N'21',  55.0, 2),
    (8, 2, N'22',  70.0, 0);   -- vacant
SET IDENTITY_INSERT dbo.Units OFF;

-- Tariffs (fake): water R$ 45.00 fixed + R$ 12.50/m3, minimum 10 m3 billed;
-- electricity R$ 12.00 public lighting fee + R$ 0.92/kWh, minimum 30 kWh billed.
WITH Months AS (
    SELECT m = 1 UNION ALL SELECT m + 1 FROM Months WHERE m < 12
),
Base AS (
    SELECT
        u.Id AS UnitId, u.BuildingId, u.Residents, mo.m,
        PeriodMonth = DATEADD(MONTH, mo.m - 1, CAST('2025-12-01' AS DATE)),  -- m = 12 is Nov 2026
        -- deterministic jitter of -10%..+10% (water) and -8%..+8% (electricity)
        WaterJitter = ((u.Id * 7 + mo.m * 13) % 21 - 10) / 100.0,
        -- Ipe's latest month reuses the previous month's jitter, so the jump is exactly 20%.
        PowerJitter = ((u.Id * 11 + IIF(u.BuildingId = 2 AND mo.m = 12, 11, mo.m) * 5) % 17 - 8) / 100.0
    FROM dbo.Units u CROSS JOIN Months mo
),
Readings AS (
    SELECT b.*,
        WaterM3 = CAST(CASE
            WHEN b.Residents = 0 THEN 0.6 + b.m % 3 * 0.2
            ELSE (6 + b.Residents * 4) * (1 + b.WaterJitter)
                 * CASE WHEN b.UnitId = 2 AND b.m = 12 THEN 3.2 ELSE 1 END
            END AS DECIMAL(10, 2)),
        PowerKwh = CAST(CASE
            WHEN b.Residents = 0 THEN 3 + b.m % 4
            ELSE (90 + b.Residents * 70) * (1 + b.PowerJitter)
                 * CASE WHEN b.BuildingId = 2 AND b.m = 12 THEN 1.2 ELSE 1 END
            END AS DECIMAL(10, 2))
    FROM Base b
)
INSERT dbo.Bills (UnitId, Utility, Provider, InvoiceNumber, PeriodMonth,
                  Consumption, ConsumptionUnit, Amount, DueDate, ReceivedAt)
SELECT r.UnitId, x.Utility, x.Provider,
       CONCAT(x.Prefix, '-', FORMAT(r.PeriodMonth, 'yyyyMM'), '-', FORMAT(r.UnitId, '0000')),
       r.PeriodMonth, x.Consumption, x.ConsumptionUnit, x.Amount,
       DATEADD(DAY, 19, DATEADD(MONTH, 1, r.PeriodMonth)),
       DATEADD(HOUR, 9, CAST(DATEADD(DAY, 2, DATEADD(MONTH, 1, r.PeriodMonth)) AS DATETIME2(0)))
FROM Readings r
CROSS APPLY (VALUES
    ('water', N'Valley Water Co.', 'W', r.WaterM3, 'm3',
        CAST(45.00 + 12.50 * IIF(r.WaterM3 < 10, 10, r.WaterM3) AS DECIMAL(10, 2))),
    ('electricity', N'North Light Energy', 'E', r.PowerKwh, 'kWh',
        CAST(12.00 + 0.92 * IIF(r.PowerKwh < 30, 30, r.PowerKwh) AS DECIMAL(10, 2)))
) x (Utility, Provider, Prefix, Consumption, ConsumptionUnit, Amount)
ORDER BY r.PeriodMonth, r.UnitId, x.Utility;

-- True duplicate: the November electricity bill of unit 201 arrives again two
-- days later with the same invoice number and amount.
INSERT dbo.Bills (UnitId, Utility, Provider, InvoiceNumber, PeriodMonth,
                  Consumption, ConsumptionUnit, Amount, DueDate, ReceivedAt)
SELECT UnitId, Utility, Provider, InvoiceNumber, PeriodMonth,
       Consumption, ConsumptionUnit, Amount, DueDate, DATEADD(DAY, 2, ReceivedAt)
FROM dbo.Bills
WHERE UnitId = 3 AND Utility = 'electricity' AND PeriodMonth = '2026-11-01';

-- Everything up to October was paid in full two days before the due date.
INSERT dbo.Payments (BillId, PaidOn, Amount)
SELECT Id, DATEADD(DAY, -2, DueDate), Amount
FROM dbo.Bills
WHERE PeriodMonth < '2026-11-01';

-- Both copies of unit 201's November electricity bill were auto-debited.
INSERT dbo.Payments (BillId, PaidOn, Amount)
SELECT Id, CAST(DATEADD(DAY, 1, ReceivedAt) AS DATE), Amount
FROM dbo.Bills
WHERE UnitId = 3 AND Utility = 'electricity' AND PeriodMonth = '2026-11-01';

INSERT dbo.CaseNotes (Utility, Category, Note, Resolution, CreatedOn) VALUES
('water', 'leak',
 N'Unit water bill tripled in one month with no change in residents. Maintenance found a running toilet valve. Bill was correct (water was really used); paid in full and the owner was notified.',
 'release', '2025-08-14'),
('water', 'reading_error',
 N'Consumption jumped 4x and dropped back next month. Provider confirmed a meter misread and issued a corrected bill. The first bill was held until the correction arrived.',
 'hold', '2025-10-03'),
('electricity', 'duplicate',
 N'Same invoice number received twice, two days apart, identical amount. The second copy had already been paid by mistake; a credit equal to the duplicated amount was posted.',
 'credit', '2025-11-20'),
('water', 'minimum_tariff',
 N'Vacant unit charged the same amount every month. This is the provider minimum tariff (10 m3), not a duplicate: invoice numbers and periods differ.',
 'release', '2026-03-09'),
('electricity', 'seasonal',
 N'Electricity up about 20% in one month across the whole building (air conditioning during a heat wave). Unit was in line with the building increase; no action needed.',
 'release', '2026-01-22'),
('electricity', 'duplicate',
 N'Two bills with the same amount in the same month, but different invoice numbers: one was the regular bill and the other a late reconnection fee that happened to match. Not a duplicate.',
 'release', '2026-05-30');

COMMIT TRANSACTION;
