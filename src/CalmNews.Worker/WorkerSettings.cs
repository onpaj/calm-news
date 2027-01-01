using System.Globalization;

namespace CalmNews.Worker;

/// <summary>The owner has to change something before the worker can run. The message says what.</summary>
public class WorkerSetupException(string message) : Exception(message);

public record WorkerSettings(Uri Server, string Key, int Concurrency)
{
    private const string UrlVariable = "CALM_SERVER_URL";
    private const string KeyVariable = "CALM_WORKER_KEY";
    private const string ConcurrencyVariable = "CALM_CONCURRENCY";
    private const int DefaultConcurrency = 4;
    private const int MaxConcurrency = 16;

    /// <exception cref="WorkerSetupException">A variable is missing or cannot be used.</exception>
    public static WorkerSettings From(IReadOnlyDictionary<string, string> environment) =>
        new(ReadServer(Required(environment, UrlVariable)),
            ReadKey(Required(environment, KeyVariable)),
            ReadConcurrency(environment.GetValueOrDefault(ConcurrencyVariable)));

    private static string Required(IReadOnlyDictionary<string, string> environment, string name) =>
        environment.GetValueOrDefault(name) is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new WorkerSetupException($"{name} is not set.");

    // The messages leave the value out, because it may contain a password.
    private static Uri ReadServer(string value)
    {
        // Plain http would show the key to anyone on the way.
        if (!Uri.TryCreate(value, UriKind.Absolute, out var url)
            || !(url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback)))
        {
            throw new WorkerSetupException($"{UrlVariable} must be an https address, or http on this machine.");
        }

        return url is { PathAndQuery: "/", Fragment: "", UserInfo: "" }
            ? url
            : throw new WorkerSetupException($"{UrlVariable} must be only a scheme, a host and a port, such as https://example.com.");
    }

    // The message of the HTTP client about such a key would contain it.
    private static string ReadKey(string value) =>
        value.All(c => c is > ' ' and <= '~')
            ? value
            : throw new WorkerSetupException($"{KeyVariable} may contain only ASCII characters without spaces.");

    private static int ReadConcurrency(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return DefaultConcurrency;
        }

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var concurrency)
            && concurrency is >= 1 and <= MaxConcurrency
                ? concurrency
                : throw new WorkerSetupException($"{ConcurrencyVariable} must be a number from 1 to {MaxConcurrency}.");
    }
}
