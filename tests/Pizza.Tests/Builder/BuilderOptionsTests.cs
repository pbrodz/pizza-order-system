using Pizza.Builder;

namespace Pizza.Tests.Builder;

public class BuilderOptionsTests
{
    private static string? NoEnvironment(string _) => null;

    [Fact]
    public void Defaults_ToLocalService()
    {
        var options = BuilderOptions.From([], NoEnvironment);
        Assert.Equal("http://localhost:5203/", options.ServiceUrl.ToString());
        Assert.Equal(TimeSpan.FromSeconds(10), options.Timeout);
    }

    [Fact]
    public void Environment_OverridesDefault_AndArgumentOverridesEnvironment()
    {
        string? env(string name) => name == "PIZZA_SERVICE_URL" ? "http://env-host:1" : null;

        Assert.Equal("http://env-host:1/", BuilderOptions.From([], env).ServiceUrl.ToString());
        Assert.Equal("http://arg-host:2/", BuilderOptions.From(["--service-url", "http://arg-host:2"], env).ServiceUrl.ToString());
    }

    [Theory]
    [InlineData("--service-url", "not a url")]
    [InlineData("--timeout-seconds", "0")]
    public void InvalidSettings_AreRejected(string name, string value) =>
        Assert.Throws<ArgumentException>(() => BuilderOptions.From([name, value], NoEnvironment));
}
