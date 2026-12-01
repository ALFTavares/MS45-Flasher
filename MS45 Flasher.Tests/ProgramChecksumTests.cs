using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 3: CorrectProgramChecksums (checksum 1 at 0x60000, checksum 2 at 0x60340).</summary>
public class ProgramChecksumTests
{
    private static readonly Checksums_Signatures Cs = new();
    private const uint Ext = SyntheticImage.ExternalBase;

    private static uint Checksum1(byte[] flash) => SyntheticImage.ReadBE32(flash, 0x60000);
    private static uint Checksum2(byte[] flash) => SyntheticImage.ReadBE32(flash, 0x60340);

    /// <summary>Flash + MPC with random data and the same two ranges / initial value in both checksum tables.</summary>
    private static (byte[] flash, byte[] mpc) Build(uint initial, (uint start, uint end) a, (uint start, uint end) b, int seed = 3)
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(seed);
        SyntheticImage.SetProgramChecksumTables(flash, initial, a, b, initial, a, b);
        return (flash, mpc);
    }

    // ---- Golden ----

    // Item 16
    [SkippableFact]
    public void Golden_StockFlashAndMpc_AreUnchangedByCorrection()
    {
        byte[] stockFlash = TestData.TryLoad(TestData.StockFlash);
        byte[] stockMpc = TestData.TryLoad(TestData.StockMpc);
        byte[] flash = (byte[])stockFlash.Clone();
        byte[] mpc = (byte[])stockMpc.Clone();

        Cs.CorrectProgramChecksums(flash, mpc);

        Assert.Equal(stockFlash, flash); // checksum 1 (0x60000) and checksum 2 (0x60340) both reproduced
        Assert.Equal(stockMpc, mpc);
    }

    // ---- Synthetic ----

    // Item 17
    [Fact]
    public void BothSegmentsInExternalFlash_AreMappedWithMinus0xFFF00000()
    {
        var (flash, mpc) = Build(0xFFFFFFFF, (Ext + 0x60400, Ext + 0x607FF), (Ext + 0x70000, Ext + 0x700FF));

        Cs.CorrectProgramChecksums(flash, mpc);

        uint expected = Cs.Crc32(flash[0x60400..0x60800], 0xFFFFFFFF);
        expected = Cs.Crc32(flash[0x70000..0x70100], expected);
        Assert.Equal(expected, Checksum1(flash));
    }

    // Item 18
    [Fact]
    public void BothSegmentsInMpc_AreReadFromMpcAtRawAddress()
    {
        var (flash, mpc) = Build(0xFFFFFFFF, (0x100, 0x1FFF), (0x20000, 0x200FF));

        Cs.CorrectProgramChecksums(flash, mpc);

        uint expected = Cs.Crc32(mpc[0x100..0x2000], 0xFFFFFFFF);
        expected = Cs.Crc32(mpc[0x20000..0x20100], expected);
        Assert.Equal(expected, Checksum1(flash));
    }

    // Item 19
    [Fact]
    public void MixedSegments_Mpc1ThenExternal2_ChainCorrectly()
    {
        var (flash, mpc) = Build(0x12345678, (0x100, 0x1FFF), (Ext + 0x60400, Ext + 0x607FF));

        Cs.CorrectProgramChecksums(flash, mpc);

        uint expected = Cs.Crc32(mpc[0x100..0x2000], 0x12345678);
        expected = Cs.Crc32(flash[0x60400..0x60800], expected);
        Assert.Equal(expected, Checksum1(flash));
    }

    [Fact]
    public void MixedSegments_External1ThenMpc2_ChainCorrectly()
    {
        var (flash, mpc) = Build(0xFFFFFFFF, (Ext + 0x60400, Ext + 0x607FF), (0x100, 0x1FFF));

        Cs.CorrectProgramChecksums(flash, mpc);

        uint expected = Cs.Crc32(flash[0x60400..0x60800], 0xFFFFFFFF);
        expected = Cs.Crc32(mpc[0x100..0x2000], expected);
        Assert.Equal(expected, Checksum1(flash));
    }

    // Item 20
    [Theory]
    [InlineData(true)]  // segment 2 in external flash
    [InlineData(false)] // segment 2 in MPC
    public void EndAddressIsInclusive(bool external)
    {
        uint s2Start = external ? Ext + 0x70000 : 0x20000u;
        uint s2End = external ? Ext + 0x700FF : 0x200FFu;
        int endOffset = external ? 0x700FF : 0x200FF;

        uint Compute(Action<byte[], byte[]> mutate)
        {
            var (flash, mpc) = Build(0xFFFFFFFF, (0x100, 0x1FFF), (s2Start, s2End));
            mutate(flash, mpc);
            Cs.CorrectProgramChecksums(flash, mpc);
            return Checksum1(flash);
        }

        void Flip(byte[] flash, byte[] mpc, int offset) { if (external) flash[offset] ^= 0xFF; else mpc[offset] ^= 0xFF; }

        uint baseline = Compute((f, m) => { });
        Assert.NotEqual(baseline, Compute((f, m) => Flip(f, m, endOffset)));      // byte at `end` is covered
        Assert.Equal(baseline, Compute((f, m) => Flip(f, m, endOffset + 1)));     // byte at `end + 1` is not
    }

    // Item 21 (see TODO-bugs.md: checked, not a bug)
    [Fact]
    public void ChecksumRangeStartingAt0xFFF00000_IsRejectedByValidateProgramLayout()
    {
        var (flash, mpc) = Build(0xFFFFFFFF, (Ext, Ext + 0xFF), (Ext + 0x60400, Ext + 0x607FF));

        string? error = Cs.ValidateProgramLayout(flash, mpc);

        Assert.NotNull(error);
        Assert.Contains("0x60008", error);
    }

    [Fact]
    public void SignatureSegmentStartingAt0xFFF00000_IsRejectedByValidator_ButHashedFromExternalOffset0()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(5);
        SyntheticImage.SetProgramSignatureTable(flash, (Ext, 0x100u));
        // SignMS45Program itself still hashes from external offset 0, but that region isn't flashed, so the validator rejects it (bug 8)
        Assert.NotNull(Cs.ValidateProgramLayout(flash, mpc));

        byte[] sigOf(byte[] f, byte[] m) { var c = (byte[])f.Clone(); Cs.SignMS45Program(c, (byte[])m.Clone()); return c[0x60074..0x600B4]; }

        byte[] baseline = sigOf(flash, mpc);

        // external offset 0 is covered...
        byte[] f2 = (byte[])flash.Clone();
        f2[0] ^= 0xFF;
        Assert.NotEqual(baseline, sigOf(f2, mpc));

        // ...and MPC offset 0 is not
        byte[] m2 = (byte[])mpc.Clone();
        m2[0] ^= 0xFF;
        Assert.Equal(baseline, sigOf(flash, m2));
    }

    // Item 22
    [Fact]
    public void Checksum2_UsesItsOwnTable_AndWritesTo0x60340()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(6);
        // Different from table 1 in every field
        SyntheticImage.SetProgramChecksumTables(flash,
            0xFFFFFFFF, (0x100, 0x1FFF), (Ext + 0x60400, Ext + 0x607FF),
            0x0000ABCD, (0x2000, 0x2FFF), (Ext + 0x70000, Ext + 0x700FF));

        Cs.CorrectProgramChecksums(flash, mpc);

        uint exp1 = Cs.Crc32(flash[0x60400..0x60800], Cs.Crc32(mpc[0x100..0x2000], 0xFFFFFFFF));
        uint exp2 = Cs.Crc32(flash[0x70000..0x70100], Cs.Crc32(mpc[0x2000..0x3000], 0x0000ABCD));
        Assert.Equal(exp1, Checksum1(flash));
        Assert.Equal(exp2, Checksum2(flash));
        Assert.NotEqual(exp1, exp2);
    }

    [Fact]
    public void Checksum2_WithStockStyleIdenticalTables_EqualsChecksum1()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(7); // both tables identical
        Cs.CorrectProgramChecksums(flash, mpc);
        Assert.Equal(Checksum1(flash), Checksum2(flash));
    }

    // Item 23
    [Fact]
    public void OnlyChecksumBytesChange_AndMpcIsNotModified()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(8);
        byte[] flashBefore = (byte[])flash.Clone();
        byte[] mpcBefore = (byte[])mpc.Clone();

        Cs.CorrectProgramChecksums(flash, mpc);

        for (int i = 0; i < flash.Length; i++)
        {
            bool allowed = (i >= 0x60000 && i <= 0x60003) || (i >= 0x60340 && i <= 0x60343);
            if (!allowed)
                Assert.True(flashBefore[i] == flash[i], $"flash byte 0x{i:X} changed");
        }
        Assert.Equal(mpcBefore, mpc);
        Assert.NotEqual(0u, Checksum1(flash));
        Assert.NotEqual(0u, Checksum2(flash));
    }

    // Item 24 (checked, not a bug: a retry in Flashfull relies on in-place behaviour)
    [Fact]
    public void CorrectAndSign_ModifyInputInPlace_AndReturnTheSameArray()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(9);

        byte[] r1 = Cs.CorrectProgramChecksums(flash, mpc);
        byte[] r2 = Cs.SignMS45Program(flash, mpc);

        Assert.Same(flash, r1);
        Assert.Same(flash, r2);
    }

    [Fact]
    public void CorrectThenSign_RunTwice_IsByteIdentical()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(10);

        Cs.SignMS45Program(Cs.CorrectProgramChecksums(flash, mpc), mpc);
        byte[] firstFlash = (byte[])flash.Clone();
        byte[] firstMpc = (byte[])mpc.Clone();

        Cs.SignMS45Program(Cs.CorrectProgramChecksums(flash, mpc), mpc);

        Assert.Equal(firstFlash, flash);
        Assert.Equal(firstMpc, mpc);
    }
}
