// Applies db/*.sql in file-name order to an Azure SQL database.
// Auth: Microsoft Entra ID via DefaultAzureCredential (your `az login` locally),
// so no password is involved.
//
// Usage: dotnet run db/apply.cs -- <server-name> <database> [Name=value ...]
//   Name=value pairs replace $(Name) placeholders in the scripts.
#:package Microsoft.Data.SqlClient@8.0.0
#:package Microsoft.Data.SqlClient.Extensions.Azure@8.0.0
// Pin a patched version of a transitive dependency (NU1903 on 10.0.15).
#:package Microsoft.Bcl.Cryptography@10.0.16

using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: dotnet run db/apply.cs -- <server-name> <database> [Name=value ...]");
    return 1;
}

// Values are restricted to letters, digits and hyphens (names and GUIDs), so they
// can be pasted into SQL text without any risk of injection.
var variables = new Dictionary<string, string>();
foreach (var arg in args.Skip(2))
{
    var parts = arg.Split('=', 2);
    if (parts.Length != 2 || !Regex.IsMatch(parts[1], @"^[A-Za-z0-9-]+$"))
    {
        Console.Error.WriteLine($"Invalid variable '{arg}': expected Name=value with letters, digits or '-'.");
        return 1;
    }
    variables[parts[0]] = parts[1];
}

var connectionString = new SqlConnectionStringBuilder
{
    DataSource = $"tcp:{args[0]}.database.windows.net,1433",
    InitialCatalog = args[1],
    Authentication = SqlAuthenticationMethod.ActiveDirectoryDefault,
    Encrypt = SqlConnectionEncryptOption.Mandatory,
    ConnectTimeout = 90, // a paused serverless database can take a minute to resume
}.ConnectionString;

var scriptDir = Path.GetDirectoryName(Path.GetFullPath(
    AppContext.GetData("EntryPointFilePath") as string ?? "db/apply.cs"))!;
var scripts = Directory.GetFiles(scriptDir, "*.sql").Order().ToList();

await using var connection = new SqlConnection(connectionString);
connection.InfoMessage += (_, e) => Console.WriteLine($"    {e.Message}");
await connection.OpenAsync();

foreach (var path in scripts)
{
    Console.WriteLine($"==> {Path.GetFileName(path)}");
    var sql = Regex.Replace(File.ReadAllText(path), @"\$\((\w+)\)", m =>
        variables.TryGetValue(m.Groups[1].Value, out var v)
            ? v
            : throw new InvalidOperationException($"Missing value for $({m.Groups[1].Value}) in {Path.GetFileName(path)}"));

    // Split on GO lines, like sqlcmd does.
    foreach (var batch in Regex.Split(sql, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
    {
        if (string.IsNullOrWhiteSpace(batch)) continue;
        await using var command = new SqlCommand(batch, connection) { CommandTimeout = 120 };
        await command.ExecuteNonQueryAsync();
    }
}

Console.WriteLine("Done.");
return 0;
