using System.Reflection;
using Xunit;

namespace ParquetSharpRust.Test.Compatibility;

public sealed class AssemblyIdentityTests
{
    [Fact]
    public void AssemblyNameMatchesPackageIdentity()
    {
        var assembly = Assembly.Load("ParquetSharpRust");
        Assert.Equal("ParquetSharpRust", assembly.GetName().Name);
    }
}
