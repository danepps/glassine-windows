using System.Reflection;
using System.Reflection.Emit;

namespace Glassine.Viewer.Tests;

public class BuildStampTests
{
    [Fact]
    public void SaysWhatItWasBuiltFrom() =>
        Assert.Equal("Glassine 0.1.0\nCommit 0123456\nBuilt 2026-05-04", new BuildStamp("0.1.0", "0123456789abcdef0123456789abcdef01234567", "2026-05-04").Text);

    [Fact]
    public void SaysWhenNobodySaid()
    {
        Assert.Equal("Glassine 0.1.0\nLocal build\nBuilt 2026-05-04", new BuildStamp("0.1.0", null, "2026-05-04").Text);
        Assert.Equal("Glassine 0.1.0\nCommit 0123", new BuildStamp("0.1.0", "0123", null).Text);
    }

    [Fact]
    public void ReadsItFromTheApp()
    {
        static CustomAttributeBuilder Says(string key, string value) => new(typeof(AssemblyMetadataAttribute).GetConstructors()[0], [key, value]);
        var name = new AssemblyName("Stamped") { Version = new(2, 3, 4, 5) };
        Assert.Equal(new("2.3.4", "abcdef0", "2026-05-04"), BuildStamp.Of(AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run, [Says("Commit", "abcdef0"), Says("Built", "2026-05-04")])));
        Assert.Equal(new("2.3.4", null, null), BuildStamp.Of(AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run, [Says("Commit", "")])));
    }

    [Theory]
    [InlineData(@"C:\Users\reader\AppData\Local\Glassine\errors.log", @"%LOCALAPPDATA%\Glassine\errors.log")]
    [InlineData(@"c:\users\READER\appdata\local\Glassine\errors.log", @"%LOCALAPPDATA%\Glassine\errors.log")]
    [InlineData(@"C:\Users\reader\AppData\LocalLow\errors.log", @"C:\Users\reader\AppData\LocalLow\errors.log")]
    public void ShowsAPathWithoutTheAccount(string path, string shown)
    {
        Assert.Equal(shown, BuildStamp.Shown(path, @"C:\Users\reader\AppData\Local"));
        Assert.Equal(path, BuildStamp.Shown(path, ""));
    }
}
