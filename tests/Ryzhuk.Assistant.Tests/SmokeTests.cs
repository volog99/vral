using Ryzhuk.Assistant.Contracts;
using Xunit;

namespace Ryzhuk.Assistant.Tests;

public sealed class SmokeTests
{
    [Fact]
    public void ContractVersion_is_declared()
    {
        Assert.Equal("1.0", ContractVersion.ProtocolVersion);
    }
}
