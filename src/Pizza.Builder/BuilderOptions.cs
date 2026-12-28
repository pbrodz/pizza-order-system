namespace Pizza.Builder;

/// <summary>
/// Settings from the command line, then the environment, then defaults:
/// --service-url / PIZZA_SERVICE_URL (default http://localhost:5203) and
/// --timeout-seconds / PIZZA_TIMEOUT_SECONDS (default 10).
/// </summary>
public sealed record BuilderOptions(Uri ServiceUrl, TimeSpan Timeout)
{
    public static BuilderOptions From(string[] args, Func<string, string?> environment)
    {
        string url = Arg(args, "--service-url") ?? environment("PIZZA_SERVICE_URL") ?? "http://localhost:5203";
        string seconds = Arg(args, "--timeout-seconds") ?? environment("PIZZA_TIMEOUT_SECONDS") ?? "10";

        if (!Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var uri))
            throw new ArgumentException($"Service URL '{url}' is not a valid absolute URL.");
        if (!int.TryParse(seconds, out int timeout) || timeout < 1)
            throw new ArgumentException($"Timeout '{seconds}' must be a whole number of seconds, at least 1.");

        return new BuilderOptions(uri, TimeSpan.FromSeconds(timeout));
    }

    private static string? Arg(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
