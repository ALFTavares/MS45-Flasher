using System.Text;
using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 9: file / DME match checks.</summary>
public class ImageChecksTests
{
    private static void Put(byte[] b, int offset, string ascii)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(ascii);
        Buffer.BlockCopy(bytes, 0, b, offset, bytes.Length);
    }

    private static byte[] TuneWithSwRef(string swRef12)
    {
        byte[] t = SyntheticImage.ZeroTune();
        Put(t, 0x10, swRef12);
        return t;
    }

    private static byte[] FlashWithHwRef(string field)
    {
        byte[] f = SyntheticImage.ZeroFlash();
        Put(f, 0x6031C, field);
        return f;
    }

    private static (byte[] flash, byte[] mpc) Pair(string flashNumber, string mpcNumber)
    {
        byte[] f = SyntheticImage.ZeroFlash();
        byte[] m = SyntheticImage.ZeroMpc();
        Put(f, 0x60310, flashNumber);
        Put(m, 0x100, mpcNumber);
        return (f, m);
    }

    // ---- VerifyParameterMatch ----

    // Item 58
    [Fact]
    public void ParameterMatch_SwRefInDmeContainsTuneRef()
    {
        byte[] tune = TuneWithSwRef("0044560BM00S"); // exactly 12 bytes, as in a stock tune
        Assert.True(ImageChecks.VerifyParameterMatch(tune, "0044560BM00S"));
        Assert.True(ImageChecks.VerifyParameterMatch(tune, "xx0044560BM00Syy")); // "contains"
    }

    [Fact]
    public void ParameterMatch_DifferentRef_IsMismatch()
    {
        byte[] tune = TuneWithSwRef("0044560BM00S");
        Assert.False(ImageChecks.VerifyParameterMatch(tune, "0044570BM00S"));
        Assert.False(ImageChecks.VerifyParameterMatch(tune, "0044560BM00"));  // DME ref shorter than the tune's
    }

    // Item 59 (and item 88 for the blank cases)
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void ParameterMatch_BlankOrNullSwRef_IsMismatch(string? swRef)
    {
        Assert.False(ImageChecks.VerifyParameterMatch(TuneWithSwRef("0044560BM00S"), swRef!));
        Assert.False(ImageChecks.VerifyParameterMatch(SyntheticImage.ZeroTune(), swRef!)); // blank tune too
    }

    [Theory]
    [InlineData("0044560BM0\0\0")] // NUL padded
    [InlineData("0044560BM0  ")]   // space padded
    public void ParameterMatch_PaddedTuneField_IsMismatch(string field)
    {
        Assert.False(ImageChecks.VerifyParameterMatch(TuneWithSwRef(field), "0044560BM0"));
    }

    [SkippableFact]
    public void Golden_StockTune_MatchesItsOwnSwRef()
    {
        byte[] stock = TestData.TryLoad(TestData.StockTune);
        string swRef = Encoding.ASCII.GetString(stock, 0x10, 12);
        Assert.True(ImageChecks.VerifyParameterMatch(stock, swRef));
    }

    // ---- VerifyProgramMatch ----

    // Item 60
    [Theory]
    [InlineData("0044560", "0044570")]
    [InlineData("0044570", "0044560")]
    public void ProgramMatch_MatchesOnlyItsOwnDme(string fileRef, string otherRef)
    {
        byte[] flash = FlashWithHwRef(fileRef + "BMxxx");
        Assert.True(ImageChecks.VerifyProgramMatch(flash, fileRef));
        Assert.False(ImageChecks.VerifyProgramMatch(flash, otherRef));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public void ProgramMatch_BlankOrNullHwRef_IsMismatch(string? hwRef)
    {
        // Item 87: Contains("") is always true, so a blank DME ref used to match every file
        Assert.False(ImageChecks.VerifyProgramMatch(FlashWithHwRef("0044560BMxxx"), hwRef!));
    }

    // ---- VerifyFlashMPCMatch ----

    // Item 61
    [Fact]
    public void FlashMpcMatch_ExactlyFiveHundredAbove_Matches()
    {
        var (f, m) = Pair("0044570500", "0044570000");
        Assert.True(ImageChecks.VerifyFlashMPCMatch(f, m));
    }

    [Theory]
    [InlineData("1000000499", "1000000000")] // 499
    [InlineData("1000000501", "1000000000")] // 501
    [InlineData("1000000000", "1000000500")] // mpc above flash
    [InlineData("1000000000", "1000000000")] // equal
    public void FlashMpcMatch_OtherDifferences_DoNotMatch(string flash, string mpc)
    {
        var (f, m) = Pair(flash, mpc);
        Assert.False(ImageChecks.VerifyFlashMPCMatch(f, m));
    }

    // Item 62
    [Theory]
    [InlineData("ABCDEFGHIJ", "0044570000")]
    [InlineData("0044570500", "ABCDEFGHIJ")]
    [InlineData("", "")]
    [InlineData("\0\0\0\0\0\0\0\0\0\0", "\0\0\0\0\0\0\0\0\0\0")]
    [InlineData("00445705\0\0", "0044570000")]
    public void FlashMpcMatch_NonNumericEmptyOrNulPadded_IsMismatchNotException(string flash, string mpc)
    {
        var (f, m) = Pair(flash, mpc);
        Assert.False(ImageChecks.VerifyFlashMPCMatch(f, m));
    }

    [Fact]
    public void FlashMpcMatch_ZeroFilledImages_IsMismatch()
    {
        Assert.False(ImageChecks.VerifyFlashMPCMatch(SyntheticImage.ZeroFlash(), SyntheticImage.ZeroMpc()));
    }

    // Item 63
    [SkippableFact]
    public void Golden_StockFlashAndMpcFromSameSoftware_Match()
    {
        byte[] flash = TestData.TryLoad(TestData.StockFlash);
        byte[] mpc = TestData.TryLoad(TestData.StockMpc);
        Assert.True(ImageChecks.VerifyFlashMPCMatch(flash, mpc));
    }
}
