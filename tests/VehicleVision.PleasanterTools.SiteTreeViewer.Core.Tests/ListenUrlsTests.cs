namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class ListenUrlsTests
{
    [Theory]
    [InlineData("http://127.0.0.1:5280", true)]
    [InlineData("http://localhost:5280", true)]
    [InlineData("http://[::1]:5280", true)]
    [InlineData("http://127.0.0.1:5280;http://localhost:5281", true)]
    [InlineData("http://*:5280", false)]
    [InlineData("http://+:5280", false)]
    [InlineData("http://0.0.0.0:5280", false)]
    [InlineData("http://[::]:5280", false)]
    [InlineData("http://192.168.1.10:5280", false)]
    [InlineData("http://example.test:5280", false)]
    [InlineData("http://127.0.0.1:5280;http://0.0.0.0:5281", false)]
    public void Only_loopback_urls_are_loopback(string urls, bool expected) =>
        Assert.Equal(expected, ListenUrls.IsLoopbackOnly(ListenUrls.Split(urls)));

    [Fact]
    public void An_empty_list_is_the_default_loopback_listener() => Assert.True(ListenUrls.IsLoopbackOnly([]));

    [Theory]
    [InlineData("https://0.0.0.0:443", true)]
    [InlineData("https://0.0.0.0:443;http://0.0.0.0:80", false)]
    [InlineData("", false)]
    public void Https_is_detected_only_when_every_url_is_https(string urls, bool expected) =>
        Assert.Equal(expected, ListenUrls.AllHttps(ListenUrls.Split(urls)));
}

public sealed class HostAllowListTests
{
    [Fact]
    public void Hosts_are_compared_without_port_and_case()
    {
        var allowed = HostAllowList.Parse("Tools.Example.Test, [::1]", "S");
        Assert.True(HostAllowList.IsAllowed("tools.example.test:8443", allowed));
        Assert.True(HostAllowList.IsAllowed("TOOLS.example.test", allowed));
        Assert.True(HostAllowList.IsAllowed("[::1]:5280", allowed));
        Assert.False(HostAllowList.IsAllowed("evil.example", allowed));
        Assert.False(HostAllowList.IsAllowed("tools.example.test.evil.example", allowed));
        Assert.False(HostAllowList.IsAllowed(null, allowed));
        Assert.False(HostAllowList.IsAllowed("", allowed));
    }

    [Theory]
    [InlineData("https://tools.example.test")]
    [InlineData("tools.example.test:8443")]
    [InlineData("*.example.test")]
    [InlineData("tools.example.test/x")]
    public void Values_that_are_not_plain_host_names_are_rejected(string value) =>
        Assert.Throws<InvalidOperationException>(() => HostAllowList.Parse(value, "S"));
}
