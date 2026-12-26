using Shouldly;
using VoxScribe.Core;
using Xunit;

namespace VoxScribe.CoreTests;

public sealed class EndpointAddressTests
{
    [Theory]
    [InlineData("http://192.168.1.100:4000/v1", "http://192.168.1.100:4000/v1")]
    [InlineData("https://gateway.test/v1/", "https://gateway.test/v1/")]
    [InlineData("192.168.1.100:4000/v1", "http://192.168.1.100:4000/v1")]
    [InlineData("localhost:4000/v1", "http://localhost:4000/v1")]
    [InlineData("  gateway/v1 ", "http://gateway/v1")]
    public void An_address_is_completed_with_its_scheme(string typed, string used) =>
        EndpointAddress.Complete(typed).ShouldBe(used);

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("http://")]
    [InlineData("ftp://gateway/v1")]
    [InlineData("my gateway")]
    public void What_is_no_web_address_gives_none(string? typed) =>
        EndpointAddress.Complete(typed).ShouldBeNull();
}
