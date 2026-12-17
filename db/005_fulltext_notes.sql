-- Full-text search on case notes, so the agent finds notes by meaning-related
-- word forms ("leak", "leaking", "consumption") instead of exact substrings.
-- Idempotent. The key index is the primary key, whose name SQL Server generated.

IF NOT EXISTS (SELECT 1 FROM sys.fulltext_catalogs WHERE name = 'ftCaseNotes')
    CREATE FULLTEXT CATALOG ftCaseNotes;
GO

IF NOT EXISTS (SELECT 1 FROM sys.fulltext_indexes WHERE object_id = OBJECT_ID('dbo.CaseNotes'))
BEGIN
    DECLARE @pk sysname = (SELECT name FROM sys.indexes
                           WHERE object_id = OBJECT_ID('dbo.CaseNotes') AND is_primary_key = 1);
    DECLARE @sql nvarchar(max) =
        N'CREATE FULLTEXT INDEX ON dbo.CaseNotes (Category LANGUAGE 1033, Note LANGUAGE 1033) '
        + N'KEY INDEX ' + QUOTENAME(@pk) + N' ON ftCaseNotes WITH CHANGE_TRACKING AUTO;';
    EXEC sys.sp_executesql @sql;
END;
