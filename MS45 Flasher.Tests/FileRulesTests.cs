using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 10: file loading rules (FileRules).</summary>
public class FileRulesTests
{
    private static readonly Checksums_Signatures Cs = new();

    // Item 64
    [Theory]
    [InlineData(0x1D000, true)]
    [InlineData(0x1E000, true)]
    [InlineData(0x20000, true)]
    [InlineData(0x1CFFF, false)]
    [InlineData(0x20001, false)]
    [InlineData(0, false)]
    [InlineData(0x100000, false)]
    public void TuneLength(int length, bool valid) => Assert.Equal(valid, FileRules.IsValidTuneLength(length));

    // Item 65
    [Theory]
    [InlineData(0x100000, true)]
    [InlineData(0xFFFFF, false)]
    [InlineData(0x100001, false)]
    [InlineData(0x70000, false)]
    [InlineData(0, false)]
    public void FullFlashLength(int length, bool valid) => Assert.Equal(valid, FileRules.IsValidFullFlashLength(length));

    [Theory]
    [InlineData(0x70000, true)]
    [InlineData(0x6FFFF, false)]
    [InlineData(0x70001, false)]
    [InlineData(0x100000, false)]
    [InlineData(0, false)]
    public void MpcLength(int length, bool valid) => Assert.Equal(valid, FileRules.IsValidMpcLength(length));

    // Item 66
    [Fact]
    public void SelectTuneImage_FullBinTicked_TakesSliceAt0x40000()
    {
        byte[] full = new byte[0x100000];
        SyntheticImage.FillPattern(full, 0, full.Length, 61);

        byte[] image = FileRules.SelectTuneImage(full, fullBinTicked: true);

        Assert.Equal(0x1D000, image.Length);
        Assert.Equal(full[0x40000..0x5D000], image);
    }

    [Fact]
    public void SelectTuneImage_OneMegabyteFileWithBoxUnticked_StillTakesTheSlice()
    {
        byte[] full = new byte[0x100000];
        SyntheticImage.FillPattern(full, 0, full.Length, 62);

        Assert.Equal(full[0x40000..0x5D000], FileRules.SelectTuneImage(full, fullBinTicked: false));
    }

    [Theory]
    [InlineData(0x1D000)]
    [InlineData(0x1E000)]
    [InlineData(0x20000)]
    [InlineData(0x40000)] // exactly the threshold: not larger than 0x40000, so the whole file
    public void SelectTuneImage_SmallFileWithBoxUnticked_UsesWholeFile(int length)
    {
        byte[] file = new byte[length];
        SyntheticImage.FillPattern(file, 0, length, 63);

        byte[] image = FileRules.SelectTuneImage(file, fullBinTicked: false);

        Assert.Equal(file, image);
        Assert.NotSame(file, image); // always a copy: later correction/signing must not modify the loaded file
    }

    [Fact]
    public void SelectTuneImage_JustOverThreshold_TakesSlice()
    {
        byte[] file = new byte[0x40001];
        SyntheticImage.FillPattern(file, 0, file.Length, 64);
        byte[] image = FileRules.SelectTuneImage(file, fullBinTicked: false);
        Assert.Equal(file.Skip(0x40000).Take(0x1D000).ToArray(), image); // only 1 byte available
        Assert.Single(image);
    }

    // Item 67: a tune file between 0x1D000 and 0x20000 bytes is validated with flashedLength 0x1D000,
    // and FlashBlock (0x2040000-0x205CFFF) sends only the first 0x1D000 bytes.
    [Fact]
    public void OversizedTuneFile_IsValidatedAs0x1D000_AndOnlyFirst0x1D000BytesAreSent()
    {
        byte[] tune = new byte[0x20000];
        byte[] valid = SyntheticImage.ValidTune(67);
        Buffer.BlockCopy(valid, 0, tune, 0, valid.Length);
        for (int i = 0x1D000; i < 0x20000; i++) tune[i] = 0xAA; // tail that must never be sent

        byte[] image = FileRules.SelectTuneImage(tune, fullBinTicked: false);
        Assert.Equal(0x20000, image.Length);
        Assert.Null(Cs.ValidateParameterLayout(image, FlashLayout.ParameterLength));

        Cs.SignMS45Parameters(Cs.CorrectParameterChecksums(image));

        var sent = FlashProtocol.BuildFlashPackets(image, FlashLayout.ParameterFlashStart, FlashLayout.ParameterFlashEnd).ToList();
        byte[] payload = sent.SelectMany(p => p.Data.Skip(21).Take(p.Length)).ToArray();

        Assert.Equal(FlashLayout.ParameterLength, payload.Length);
        Assert.Equal(image[..FlashLayout.ParameterLength], payload);
        Assert.DoesNotContain(sent, p => p.Address >= FlashLayout.ParameterFlashStart + FlashLayout.ParameterLength);
    }

    [Theory]
    [InlineData("a.bin", true)]
    [InlineData("a.BIN", true)]
    [InlineData("a.Bin", true)]
    [InlineData("a.ori", false)]
    [InlineData("a.hex", false)]
    [InlineData("a.bin.bak", false)]
    [InlineData("bin", false)]
    [InlineData(null, false)]
    public void IsBinFile(string? path, bool expected) => Assert.Equal(expected, FileRules.IsBinFile(path));

    [Fact]
    public void BinSavePath_AlwaysEndsInBin_AndNeverReplacesAFileTheDialogDidNotAskAbout()
    {
        Assert.Equal("read.bin", FileRules.BinSavePath("read.bin", _ => true));
        Assert.Equal("read.ori.bin", FileRules.BinSavePath("read.ori", _ => false));
        Assert.Equal("read_1.bin", FileRules.BinSavePath("read", p => p == "read.bin"));
    }
}
