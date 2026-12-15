using VehicleVision.PleasanterTools.SiteTreeViewer.Core;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class LoopbackHostPolicyTests
{
    [Theory]
    [InlineData("localhost")]
    [InlineData("localhost:5280")]
    [InlineData("LOCALHOST:80")]
    [InlineData("127.0.0.1:5280")]
    [InlineData("[::1]:5280")]
    [InlineData("[::1]")]
    [InlineData("app.localhost:5280")]
    public void localhost系は許す(string host) => Assert.True(LoopbackHostPolicy.IsAllowed(host));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("evil.example")]
    [InlineData("evil.example:5280")]
    [InlineData("localhost.evil.example")]
    [InlineData("127.0.0.1.evil.example")]
    [InlineData("192.168.0.10:5280")]
    public void それ以外は断る(string? host) => Assert.False(LoopbackHostPolicy.IsAllowed(host));
}
