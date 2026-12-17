-- Database user for the API's managed identity (no password: Entra ID auth).
-- WITH OBJECT_ID lets SQL create the user without querying Microsoft Graph.
-- $(AppName) and $(AppObjectId) are filled in by apply.cs.
-- Read-only for now; the ledger step grants INSERT on the ledger table only.

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = '$(AppName)')
    CREATE USER [$(AppName)] FROM EXTERNAL PROVIDER WITH OBJECT_ID = '$(AppObjectId)';

ALTER ROLE db_datareader ADD MEMBER [$(AppName)];
