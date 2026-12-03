using System.Linq;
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

    [Fact]
    public void AssemblyDeclaresTrimmableMetadata()
    {
        var assembly = typeof(ParquetFileWriter).Assembly;
        var metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>();
        Assert.Contains(metadata, attr => attr is { Key: "IsTrimmable", Value: "True" });
    }
}
