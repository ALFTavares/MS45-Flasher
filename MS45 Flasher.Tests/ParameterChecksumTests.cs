using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 2: CorrectParameterChecksums / GetChecksum.</summary>
public class ParameterChecksumTests
{
    private static readonly Checksums_Signatures Cs = new();
    private const uint Base = SyntheticImage.ParamChecksumBase;

    private static uint StoredChecksum(byte[] tune) => SyntheticImage.ReadBE32(tune, 0x100);

    // ---- Golden (need Resources/Own/tunes/stock_tune.bin) ----

    // Item 10
    [SkippableFact]
    public void Golden_StockTune_IsUnchangedByCorrection()
    {
        byte[] stock = TestData.TryLoad(TestData.StockTune);
        byte[] copy = (byte[])stock.Clone();

        byte[] result = Cs.CorrectParameterChecksums(copy);

        Assert.Equal(stock, result);
    }

    // Item 11
    [SkippableFact]
    public void Golden_ChangingByteInsideSegment_ChangesChecksum_AndCorrectionIsIdempotent()
    {
        byte[] stock = TestData.TryLoad(TestData.StockTune);
        uint stockChecksum = StoredChecksum(stock);

        // Segment 1 covers [start, end] from the stock table; pick a byte well inside it.
        uint start = SyntheticImage.ReadBE32(stock, 0x108) - Base;
        uint end = SyntheticImage.ReadBE32(stock, 0x10C) - Base;
        int offset = (int)((start + end) / 2);

        byte[] modified = (byte[])stock.Clone();
        modified[offset] ^= 0xFF;

        Cs.CorrectParameterChecksums(modified);
        uint changed = StoredChecksum(modified);
        Assert.NotEqual(stockChecksum, changed);

        // Second correction leaves everything as it is
        byte[] again = Cs.CorrectParameterChecksums((byte[])modified.Clone());
        Assert.Equal(modified, again);
    }

    // ---- Synthetic ----

    // Item 12
    [Fact]
    public void SingleSegment_ChecksumEqualsCrcOfSegmentWithInitialFrom0x110()
    {
        byte[] tune = SyntheticImage.ZeroTune();
        SyntheticImage.FillPattern(tune, 0x200, 0x2000, seed: 7);
        const uint initial = 0xFFFFFFFF;
        SyntheticImage.SetParameterChecksumTable(tune, initial, (Base + 0x200, Base + 0x11FF));

        Cs.CorrectParameterChecksums(tune);

        // end is inclusive: 0x200..0x11FF = 0x1000 bytes
        uint expected = Cs.Crc32(tune[0x200..0x1200], initial);
        Assert.Equal(expected, StoredChecksum(tune));
    }

    [Fact]
    public void SingleSegment_NonDefaultInitialValue_IsUsed()
    {
        byte[] tune = SyntheticImage.ZeroTune();
        SyntheticImage.FillPattern(tune, 0x200, 0x100, seed: 8);
        SyntheticImage.SetParameterChecksumTable(tune, 0x12345678, (Base + 0x200, Base + 0x2FF));

        Cs.CorrectParameterChecksums(tune);

        Assert.Equal(Cs.Crc32(tune[0x200..0x300], 0x12345678), StoredChecksum(tune));
    }

    // Item 13. Goes through GetChecksum with an explicit initial value, because
    // CorrectParameterChecksums reads its initial value from 0x110, which is segment 1's
    // start address once there is more than one segment (TODO-bugs.md #1).
    [Fact]
    public void GetChecksum_MultipleSegments_ChainsInTableOrder()
    {
        byte[] tune = SyntheticImage.ZeroTune();
        SyntheticImage.FillPattern(tune, 0x200, 0x3000, seed: 9);
        SyntheticImage.SetParameterChecksumTable(tune, 0, (Base + 0x200, Base + 0x9FF), (Base + 0x1000, Base + 0x1FFF), (Base + 0x2000, Base + 0x20FF));
        const uint initial = 0xFFFFFFFF;

        uint actual = Cs.GetChecksum(tune, 0x104, initial, Base);

        uint expected = Cs.Crc32(tune[0x200..0xA00], initial);
        expected = Cs.Crc32(tune[0x1000..0x2000], expected);
        expected = Cs.Crc32(tune[0x2000..0x2100], expected);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void GetChecksum_SegmentOrderMatters()
    {
        byte[] a = SyntheticImage.ZeroTune();
        SyntheticImage.FillPattern(a, 0x200, 0x3000, seed: 10);
        byte[] b = (byte[])a.Clone();
        SyntheticImage.SetParameterChecksumTable(a, 0, (Base + 0x200, Base + 0x9FF), (Base + 0x1000, Base + 0x1FFF));
        SyntheticImage.SetParameterChecksumTable(b, 0, (Base + 0x1000, Base + 0x1FFF), (Base + 0x200, Base + 0x9FF));

        Assert.NotEqual(Cs.GetChecksum(a, 0x104, 0xFFFFFFFF, Base), Cs.GetChecksum(b, 0x104, 0xFFFFFFFF, Base));
    }

    // Item 14
    [Fact]
    public void OnlyBytes0x100To0x103Change()
    {
        byte[] tune = SyntheticImage.ValidTune(seed: 11);
        byte[] before = (byte[])tune.Clone();

        Cs.CorrectParameterChecksums(tune);

        for (int i = 0; i < tune.Length; i++)
        {
            if (i >= 0x100 && i <= 0x103) continue;
            Assert.True(before[i] == tune[i], $"byte 0x{i:X} changed");
        }
        Assert.NotEqual(0u, StoredChecksum(tune)); // sanity: a checksum was written
    }

    [Fact]
    public void ChecksumIsWrittenBigEndian()
    {
        byte[] tune = SyntheticImage.ValidTune(seed: 12);
        Cs.CorrectParameterChecksums(tune);
        uint value = StoredChecksum(tune);
        Assert.Equal(new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value }, tune[0x100..0x104]);
    }

    // Item 15 (>1 segment reads initial from 0x110) is the confirmed bug in TODO-bugs.md #1;
    // its regression tests are items 80-82.
}
