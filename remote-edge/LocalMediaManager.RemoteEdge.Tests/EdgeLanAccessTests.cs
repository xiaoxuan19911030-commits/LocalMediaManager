using System.Net;
using LocalMediaManager.RemoteEdge;
using Xunit;

namespace LocalMediaManager.RemoteEdge.Tests;

public sealed class EdgeLanAccessTests
{
    [Theory]
    [InlineData("192.168.3.20", true)]
    [InlineData("10.2.3.4", true)]
    [InlineData("172.31.8.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("127.0.0.1", true)]
    [InlineData("fc00::1", true)]
    [InlineData("2001:4860:4860::8888", false)]
    public void LanAddressBoundary(string address, bool expected) =>
        Assert.Equal(expected, EdgeLanAccess.IsAllowed(IPAddress.Parse(address)));

    [Fact]
    public void MissingAddressIsRejected() => Assert.False(EdgeLanAccess.IsAllowed(null));
}
