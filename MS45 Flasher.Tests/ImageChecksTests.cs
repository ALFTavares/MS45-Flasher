using System.Linq;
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

    // ---- is it an MS45 image at all? ----

    [Fact]
    public void ValidateEcuImage_AcceptsValidSyntheticImages()
    {
        var (flash, mpc) = EcuImages();
        Assert.Null(ImageChecks.ValidateEcuImage(flash.Skip(0x40000).Take(0x1D000).ToArray(), EcuImageKind.Tune));
        Assert.Null(ImageChecks.ValidateEcuImage(flash, EcuImageKind.FullFlash));
        Assert.Null(ImageChecks.ValidateEcuImage(mpc, EcuImageKind.Mpc));
    }

    private static (byte[] flash, byte[] mpc) EcuImages()
    {
        var (flash, mpc) = ChecksumImages.Program("0044560BO00S0QA1G");
        System.Text.Encoding.ASCII.GetBytes("0044560").CopyTo(flash, 0x6031C);
        return (flash, mpc);
    }

    [Theory]
    [InlineData(0x40010, "xxxxxxx", "software reference")]
    [InlineData(0x40104, "\0\0\0\u0002", "layout")]
    [InlineData(0x6031C, "0043210", "hardware reference")]
    [InlineData(0x60310, "12345abcde", "program number")]
    [InlineData(0x6031C, "0044570", "MS45.0 but its program is for MS45.1")]
    public void ValidateEcuImage_RejectsABadFullFlash_WithTheReason(int offset, string ascii, string reason)
    {
        var (flash, _) = EcuImages();
        System.Text.Encoding.ASCII.GetBytes(ascii).CopyTo(flash, offset);
        Assert.Contains(reason, ImageChecks.ValidateEcuImage(flash, EcuImageKind.FullFlash));
    }

    [Theory]
    [InlineData((byte)0x00)]
    [InlineData((byte)0xFF)]
    public void ValidateEcuImage_RejectsBlankImages(byte fill)
    {
        byte[] blank = Enumerable.Repeat(fill, 0x70000).ToArray();
        Assert.Equal("the file is blank", ImageChecks.ValidateEcuImage(blank, EcuImageKind.Mpc));
    }

    [Fact]
    public void ValidateEcuImage_RejectsAnMpcWithoutAProgramNumber()
    {
        var (_, mpc) = EcuImages();
        mpc[0x100] = (byte)'x';
        Assert.Contains("program number", ImageChecks.ValidateEcuImage(mpc, EcuImageKind.Mpc));
    }

    [SkippableFact]
    public void Golden_EveryStockFileIsAccepted()
    {
        int seen = 0;
        foreach (var (name, data) in ChecksumImages.AllBins())
        {
            EcuImageKind? kind = FileRules.IsValidTuneLength(data.Length) ? EcuImageKind.Tune
                : FileRules.IsValidFullFlashLength(data.Length) ? EcuImageKind.FullFlash
                : FileRules.IsValidMpcLength(data.Length) ? EcuImageKind.Mpc : null;
            if (kind == null) continue;
            string? problem = ImageChecks.ValidateEcuImage(data, kind.Value);
            Assert.True(problem == null, name + ": " + problem);
            seen++;
        }
        Skip.If(seen == 0, "No images in Resources/ (run Resources/fetch_stock_roms.py).");
    }
}
