using NuGetDoctor.Services;
using Xunit;

namespace NuGetDoctor.Tests;

public sealed class SemVerComparerTests
{
    [Theory]
    [InlineData("1.0.0", "2.0.0", -1)]
    [InlineData("2.1.0", "2.0.9", 1)]
    [InlineData("1.2.3", "1.2.3", 0)]
    [InlineData("10.0.0-rc.1", "10.0.0", -1)]
    [InlineData("10.0.0", "10.0.0-preview.2", 1)]
    [InlineData("1.0.0-alpha.1", "1.0.0-beta.1", -1)]
    [InlineData("1.0.0-rc.2", "1.0.0-rc.10", -1)]
    public void Compare_OrdersVersionsCorrectly(string left, string right, int expectedSign)
    {
        var result = SemVerComparer.Instance.Compare(left, right);
        Assert.Equal(expectedSign, Math.Sign(result));
    }

    [Fact]
    public void PickHighest_SelectsHighestStableVersion()
    {
        var versions = new[] { "8.0.1", "10.0.0-rc.1", "9.0.4", "10.0.0", "8.0.12" };
        Assert.Equal("10.0.0", SemVerComparer.PickHighest(versions));
    }
}
