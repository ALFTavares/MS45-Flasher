using System.Text;
using EdiabasLib;
using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 12: result parsing and miscellaneous helpers.</summary>
public class ResultParsingTests
{
    private static EdiabasNet.ResultData Str(string name, object? value) => new(EdiabasNet.ResultType.TypeS, name, value);
    private static EdiabasNet.ResultData Bytes(string name, object? value) => new(EdiabasNet.ResultType.TypeY, name, value);

    private static List<Dictionary<string, EdiabasNet.ResultData>> Sets(params (string key, EdiabasNet.ResultData data)[][] sets) =>
        sets.Select(set => set.ToDictionary(e => e.key, e => e.data)).ToList();

    // Item 75
    [Fact]
    public void String_ReturnsMatchingResult()
    {
        var sets = Sets(new[] { ("A", Str("VIN", "WBA123")), ("B", Str("OTHER", "x")) });
        Assert.Equal("WBA123", EdiabasResults.GetString("VIN", sets));
    }

    [Fact]
    public void String_NullSets_MissingName_AndWrongType_ReturnEmptyString()
    {
        Assert.Equal("", EdiabasResults.GetString("VIN", null!));
        Assert.Equal("", EdiabasResults.GetString("VIN", new()));
        Assert.Equal("", EdiabasResults.GetString("VIN", Sets(new[] { ("A", Str("OTHER", "x")) })));
        Assert.Equal("", EdiabasResults.GetString("VIN", Sets(new[] { ("A", Bytes("VIN", new byte[] { 1 })) }))); // not a string
    }

    [Fact]
    public void ByteArray_ReturnsMatchingResult_AndNullForNullSetsOrMissingName()
    {
        var sets = Sets(new[] { ("A", Bytes("DATEN", new byte[] { 1, 2, 3 })) });
        Assert.Equal(new byte[] { 1, 2, 3 }, EdiabasResults.GetByteArray("DATEN", sets));
        Assert.Null(EdiabasResults.GetByteArray("DATEN", null!));
        Assert.Null(EdiabasResults.GetByteArray("DATEN", new()));
        Assert.Null(EdiabasResults.GetByteArray("NOPE", sets));
        Assert.Null(EdiabasResults.GetByteArray("DATEN", Sets(new[] { ("A", Str("DATEN", "text")) }))); // not a byte[]
    }

    [Fact]
    public void WhenNameAppearsInSeveralSets_TheLastOneInSetOrderWins()
    {
        var sets = Sets(
            new[] { ("A", Str("VIN", "first")) },
            new[] { ("A", Str("VIN", "second")) });
        Assert.Equal("second", EdiabasResults.GetString("VIN", sets));

        var byteSets = Sets(
            new[] { ("A", Bytes("D", new byte[] { 1 })) },
            new[] { ("A", Bytes("D", new byte[] { 2 })) });
        Assert.Equal(new byte[] { 2 }, EdiabasResults.GetByteArray("D", byteSets));
    }

    [Fact]
    public void WithinOneSet_TheLastKeyInSortedOrderWins()
    {
        // dictionary insertion order is B, A but keys are visited in sorted order: A then B
        var sets = Sets(new[] { ("B", Str("VIN", "from B")), ("A", Str("VIN", "from A")) });
        Assert.Equal("from B", EdiabasResults.GetString("VIN", sets));
    }

    // Item 76
    [Fact]
    public void ByteArray_NullOpData_DoesNotThrow()
    {
        var sets = Sets(new[] { ("A", Bytes("DATEN", null)) });
        Assert.Null(EdiabasResults.GetByteArray("DATEN", sets));
        Assert.Equal("", EdiabasResults.GetString("DATEN", sets));
    }
}

public class MiscTests
{
    // Item 77
    [Theory]
    [InlineData("~")]
    [InlineData("~/Ediabas/Ecu")]
    [InlineData("~/")]
    public void ExpandHome_ExpandsTildeToUserProfile(string input)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal(home + input.Substring(1), Global.ExpandHome(input));
        Assert.DoesNotContain("~", Global.ExpandHome(input));
    }

    [Theory]
    [InlineData("~user/x")]
    [InlineData("/opt/Ediabas/Ecu")]
    [InlineData("Ediabas/Ecu")]
    [InlineData("./~/x")]
    [InlineData("")]
    [InlineData("a~")]
    public void ExpandHome_LeavesOtherPathsUnchanged(string input)
    {
        Assert.Equal(input, Global.ExpandHome(input));
    }

    [Fact]
    public void ExpandHome_Null_StaysNull()
    {
        Assert.Null(Global.ExpandHome(null!));
    }

    // Item 78
    [Fact]
    public void SleepInhibitor_Acquire_ReturnsDisposable_AndDoubleDisposeIsSafe()
    {
        using var inhibitor = SleepInhibitor.Acquire("unit test");
        Assert.NotNull(inhibitor);
        inhibitor.Dispose();
        inhibitor.Dispose();
    }

    [Fact]
    public void SleepInhibitor_Acquire_WithoutSystemdInhibitOnPath_StillReturnsDisposable()
    {
        string? oldPath = Environment.GetEnvironmentVariable("PATH");
        string empty = Path.Combine(Path.GetTempPath(), "ms45-empty-path-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(empty);
        try
        {
            Environment.SetEnvironmentVariable("PATH", empty);
            var inhibitor = SleepInhibitor.Acquire("unit test");
            Assert.NotNull(inhibitor);
            inhibitor.Dispose();
            inhibitor.Dispose();
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", oldPath);
            Directory.Delete(empty);
        }
    }

    // Item 79: EdiabasLib's static initialiser needs code page 1252 (Program.Main registers the provider)
    [Fact]
    public void CodePage1252_IsAvailableAfterRegisteringTheProvider()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding enc = Encoding.GetEncoding(1252);
        Assert.Equal(1252, enc.CodePage);
        Assert.Equal(new byte[] { 0x80 }, enc.GetBytes("€")); // a character that only exists in 1252, not in Latin-1
    }
}
