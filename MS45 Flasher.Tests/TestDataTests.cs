using Xunit;

namespace MS45_Flasher.Tests;

public class TestDataTests
{
    [SkippableFact]
    public void TryLoad_SkipsWhenFileMissing()
    {
        // Demonstrates the skip path; reported as Skipped, never Failed.
        TestData.TryLoad("this_file_does_not_exist.bin");
    }

    [Fact]
    public void InternalsAreVisibleToTestProject()
    {
        Assert.NotNull(typeof(Checksums_Signatures));
    }
}
