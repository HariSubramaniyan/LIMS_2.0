using Registration.DevTokens;

// Development-only. Usage:
//   dotnet run --project Registration.DevTokens -- new-key
//   dotnet run --project Registration.DevTokens -- issue --tenant 2 --branch 2 --user 2 [--minutes 30] [--permissions a,b]
// The signing key is read from REGISTRATION_DEV_SIGNING_KEY. DOTNET_ENVIRONMENT must be Development.
// The token is printed to standard output only; nothing is written to disk.

if (args.Length == 0)
{
    Console.Error.WriteLine("Commands: new-key | issue --tenant N --branch N --user N [--minutes M] [--permissions a,b]");
    return 2;
}

try
{
    if (args[0] == "new-key")
    {
        Console.WriteLine(DevTokenIssuer.NewKey());
        return 0;
    }

    if (args[0] == "issue")
    {
        string? Option(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        int Number(string name, int? fallback = null) =>
            int.TryParse(Option(name), out var n) ? n : fallback ?? throw new ArgumentException($"{name} is required and must be a number.");

        var permissions = Option("--permissions") is { } list
            ? list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : DevTokenIssuer.KnownPermissions.ToArray();
        var request = new DevTokenRequest(
            Number("--tenant"), Number("--branch"), Number("--user"),
            Number("--minutes", DevTokenIssuer.DefaultMinutes), permissions);

        var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        Console.WriteLine(DevTokenIssuer.Issue(
            request, Environment.GetEnvironmentVariable("REGISTRATION_DEV_SIGNING_KEY"), environment, TimeProvider.System));
        return 0;
    }

    Console.Error.WriteLine($"Unknown command '{args[0]}'.");
    return 2;
}
catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
