using CalmNews.Worker;

namespace CalmNews.Tests.Worker;

public class WorkerSettingsTests
{
    private const string Url = "CALM_SERVER_URL";
    private const string Key = "CALM_WORKER_KEY";
    private const string Concurrency = "CALM_CONCURRENCY";

    private static readonly Dictionary<string, string> Valid = new() { [Url] = "https://calm.test", [Key] = "secret" };

    [Fact]
    public void Runs_four_requests_at_once_unless_told_otherwise() =>
        Assert.Equal(new WorkerSettings(new Uri("https://calm.test"), "secret", 4), WorkerSettings.From(Valid));

    [Theory]
    [InlineData("http://localhost:5080")]
    [InlineData("http://127.0.0.1:5080")]
    [InlineData("http://[::1]:5080/")]
    public void Plain_http_is_enough_on_this_machine(string url) =>
        Assert.Equal(new Uri(url), WorkerSettings.From(With(Url, url)).Server);

    [Theory]
    [InlineData("1", 1)]
    [InlineData("16", 16)]
    public void Reads_the_concurrency(string value, int expected) =>
        Assert.Equal(expected, WorkerSettings.From(With(Concurrency, value)).Concurrency);

    [Theory]
    [InlineData(Url)]
    [InlineData(Key)]
    public void Missing_variable_is_named(string name) =>
        AssertRefused(name, Valid.Where(v => v.Key != name).ToDictionary());

    [Theory]
    [InlineData(Url, " ")]
    [InlineData(Url, "calm.test")]
    [InlineData(Url, "http://calm.test")]
    [InlineData(Url, "file:///tmp")]
    [InlineData(Url, "http://localhost.evil.com")]
    [InlineData(Url, "http://127.0.0.1.evil.com")]
    [InlineData(Url, "http://localhost@evil.com")]
    [InlineData(Url, "https://calm.test/news")]
    [InlineData(Url, "https://calm.test/?a=1")]
    [InlineData(Url, "https://calm.test/#a")]
    [InlineData(Key, "")]
    [InlineData(Concurrency, "0")]
    [InlineData(Concurrency, "17")]
    [InlineData(Concurrency, "abc")]
    public void Unusable_variable_is_named(string name, string value) => AssertRefused(name, With(name, value));

    [Theory]
    [InlineData("top\nsecret")]
    [InlineData("topsecret ")]
    [InlineData("topsecretž")]
    public void Key_that_no_header_can_carry_is_refused_without_showing_it(string key) =>
        Assert.DoesNotContain("secret", AssertRefused(Key, With(Key, key)));

    [Fact]
    public void Address_with_a_login_is_refused_without_showing_it() =>
        Assert.DoesNotContain("secret", AssertRefused(Url, With(Url, "https://owner:secret@calm.test")));

    private static Dictionary<string, string> With(string name, string value) => new(Valid) { [name] = value };

    private static string AssertRefused(string name, Dictionary<string, string> environment)
    {
        var message = Assert.Throws<WorkerSetupException>(() => WorkerSettings.From(environment)).Message;
        Assert.Contains(name, message);
        return message;
    }
}
