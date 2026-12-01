using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 8: ValidateParameterLayout / ValidateProgramLayout.</summary>
public class LayoutValidationTests
{
    private static readonly Checksums_Signatures Cs = new();
    private const int Len = SyntheticImage.TuneLength;
    private const uint CsBase = SyntheticImage.ParamChecksumBase;
    private const uint SigBase = SyntheticImage.ParamSignatureBase;
    private const uint Ext = SyntheticImage.ExternalBase;

    private static string? ValidateTune(byte[] t) => Cs.ValidateParameterLayout(t, Len);

    private static byte[] TuneWithCs(uint start, uint end)
    {
        byte[] t = SyntheticImage.ValidTune();
        SyntheticImage.SetParameterChecksumTable(t, 0xFFFFFFFF, (start, end));
        return t;
    }

    private static byte[] TuneWithSig(uint start, uint length)
    {
        byte[] t = SyntheticImage.ValidTune();
        SyntheticImage.SetParameterSignatureTable(t, (start, length));
        return t;
    }

    // ================= Parameters =================

    // Item 46
    [SkippableFact]
    public void Golden_StockTune_Passes()
    {
        Assert.Null(ValidateTune(TestData.TryLoad(TestData.StockTune)));
    }

    [SkippableFact]
    public void Golden_StockFlashAndMpc_Pass()
    {
        byte[] flash = TestData.TryLoad(TestData.StockFlash);
        byte[] mpc = TestData.TryLoad(TestData.StockMpc);
        Assert.Null(Cs.ValidateProgramLayout(flash, mpc));
    }

    // Item 47
    [Fact]
    public void Parameters_NullOrTooShort_IsFileTooShort()
    {
        Assert.Equal("file too short", Cs.ValidateParameterLayout(null!, Len));
        Assert.Equal("file too short", Cs.ValidateParameterLayout(new byte[Len - 1], Len));
        Assert.Equal("file too short", Cs.ValidateParameterLayout(Array.Empty<byte>(), Len));
    }

    // Item 48
    [Theory]
    [InlineData(0u)]
    [InlineData(2u)]
    [InlineData(16u)]
    public void Parameters_ChecksumSegmentCountOtherThanOne_IsRejected(uint count)
    {
        byte[] t = SyntheticImage.ValidTune();
        SyntheticImage.WriteBE32(t, 0x104, count);
        string? error = ValidateTune(t);
        Assert.NotNull(error);
        Assert.Contains("unsupported checksum segment count", error);
    }

    [Fact]
    public void Parameters_ChecksumSegmentCountOne_IsAccepted()
    {
        Assert.Null(ValidateTune(SyntheticImage.ValidTune()));
    }

    // Item 49
    [Fact]
    public void Parameters_ChecksumSegmentBounds()
    {
        Assert.NotNull(ValidateTune(TuneWithCs(CsBase - 1, CsBase + 0x100)));        // start below base
        Assert.NotNull(ValidateTune(TuneWithCs(CsBase + 0x200, CsBase + 0x1FF)));    // end < start
        Assert.NotNull(ValidateTune(TuneWithCs(CsBase + 0x200, CsBase + Len)));      // end one past the last byte
        Assert.Null(ValidateTune(TuneWithCs(CsBase + 0x200, CsBase + Len - 1)));     // end at flashedLength - 1
        Assert.Null(ValidateTune(TuneWithCs(CsBase, CsBase)));                        // single byte at 0
        Assert.Null(ValidateTune(TuneWithCs(CsBase + 0x200, CsBase + 0x200)));       // start == end is allowed
    }

    // Item 50
    [Theory]
    [InlineData(0u)]
    [InlineData(17u)]
    [InlineData(0xFFFFFFFFu)]
    public void Parameters_SignatureSegmentCountOutOfRange_IsRejected(uint count)
    {
        byte[] t = SyntheticImage.ValidTune();
        SyntheticImage.WriteBE32(t, 0x130, count);
        string? error = ValidateTune(t);
        Assert.NotNull(error);
        Assert.Contains("invalid signature segment count", error);
    }

    // Item 51
    [Fact]
    public void Parameters_SignatureSegmentBounds()
    {
        Assert.NotNull(ValidateTune(TuneWithSig(SigBase - 1, 0x100)));                  // start below base
        Assert.NotNull(ValidateTune(TuneWithSig(SigBase + 0x200, 0)));                  // length 0
        Assert.NotNull(ValidateTune(TuneWithSig(SigBase + 0x200, 0x80000000)));         // length > int.MaxValue
        Assert.NotNull(ValidateTune(TuneWithSig(SigBase + 0x1000, (uint)(Len - 0x1000) + 1))); // one byte past the end
        Assert.Null(ValidateTune(TuneWithSig(SigBase + 0x1000, (uint)(Len - 0x1000))));        // start + length == flashedLength
        Assert.Null(ValidateTune(TuneWithSig(SigBase, (uint)Len)));                             // whole image
    }

    // Item 52
    [Theory]
    [InlineData(0xFFFFFFFFu, 0xFFFFFFFFu)]
    [InlineData(0xFFFFFFFFu, 0x7FFFFFFFu)] // start-base + length wraps in 32-bit arithmetic
    [InlineData(0xFFF40010u, 0x7FFFFFFFu)]
    [InlineData(0xFFFFFFFFu, 1u)]
    public void Parameters_NearUintLimits_DoNotWrapAround(uint start, uint length)
    {
        Assert.NotNull(ValidateTune(TuneWithSig(start, length)));
    }

    [Fact]
    public void Parameters_ChecksumEndNearUintLimit_IsRejected()
    {
        Assert.NotNull(ValidateTune(TuneWithCs(CsBase + 0x200, 0xFFFFFFFF)));
        Assert.NotNull(ValidateTune(TuneWithCs(0xFFFFFFFF, 0xFFFFFFFF)));
    }

    // ================= Program =================

    private static readonly int[] StartPointers = { 0x60008, 0x6000C, 0x60348, 0x60350 };
    private static readonly int[] EndPointers = { 0x60010, 0x60014, 0x6034C, 0x60354 };

    // Item 53
    [Fact]
    public void Program_WrongSizesOrNull_AreRejected()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram();
        Assert.Contains("external", Cs.ValidateProgramLayout(null!, mpc));
        Assert.Contains("external", Cs.ValidateProgramLayout(new byte[0x100001], mpc));
        Assert.Contains("external", Cs.ValidateProgramLayout(new byte[0xFFFFF], mpc));
        Assert.Contains("MPC", Cs.ValidateProgramLayout(flash, null!));
        Assert.Contains("MPC", Cs.ValidateProgramLayout(flash, new byte[0x70001]));
        Assert.Contains("MPC", Cs.ValidateProgramLayout(flash, new byte[0x6FFFF]));
    }

    // Item 54: each range rejected independently, for the external and the MPC branch
    [Theory]
    [InlineData(0, true)] [InlineData(1, true)] [InlineData(2, true)] [InlineData(3, true)]
    [InlineData(0, false)] [InlineData(1, false)] [InlineData(2, false)] [InlineData(3, false)]
    public void Program_ChecksumRangeOutOfRange_IsRejectedIndependently(int range, bool external)
    {
        var (flash, mpc) = SyntheticImage.ValidProgram();
        Assert.Null(Cs.ValidateProgramLayout(flash, mpc));

        uint start = external ? Ext + 0x60400 : 0x100u;
        int startPtr = StartPointers[range], endPtr = EndPointers[range];
        SyntheticImage.WriteBE32(flash, startPtr, start);

        // End one past the last valid byte. For external flash that address (0x100000000) doesn't fit in
        // 32 bits, so only the MPC branch can run past its buffer; external is limited by end < start.
        if (!external)
        {
            SyntheticImage.WriteBE32(flash, endPtr, 0x70000u);
            string? past = Cs.ValidateProgramLayout(flash, mpc);
            Assert.NotNull(past);
            Assert.Contains("0x" + startPtr.ToString("X"), past);
        }

        // End before start
        SyntheticImage.WriteBE32(flash, endPtr, start - 1);
        string? before = Cs.ValidateProgramLayout(flash, mpc);
        Assert.NotNull(before);
        Assert.Contains("0x" + startPtr.ToString("X"), before);

        // Last valid byte is accepted. For external flash that is the last byte that gets written (0xFFFFFF3F), not the end of the file.
        SyntheticImage.WriteBE32(flash, endPtr, external ? 0xFFFFFF3Fu : 0x6FFFFu);
        Assert.Null(Cs.ValidateProgramLayout(flash, mpc));
        if (external)
        {
            SyntheticImage.WriteBE32(flash, endPtr, 0xFFFFFF40u); // first byte past the flashed region
            Assert.NotNull(Cs.ValidateProgramLayout(flash, mpc));
        }
    }

    // Item 55
    [Theory]
    [InlineData(0u)]
    [InlineData(17u)]
    [InlineData(0xFFFFFFFFu)]
    public void Program_SignatureSegmentCountOutOfRange_IsRejected(uint count)
    {
        var (flash, mpc) = SyntheticImage.ValidProgram();
        SyntheticImage.WriteBE32(flash, 0x60030, count);
        string? error = Cs.ValidateProgramLayout(flash, mpc);
        Assert.NotNull(error);
        Assert.Contains("invalid program signature segment count", error);
    }

    private static string? ProgramWithSig(uint start, uint length)
    {
        var (flash, mpc) = SyntheticImage.ValidProgram();
        SyntheticImage.SetProgramSignatureTable(flash, (start, length));
        return Cs.ValidateProgramLayout(flash, mpc);
    }

    // Bug 8: a checksum range may not cover the checksum words / signature that are rewritten after it is computed
    [Theory]
    [InlineData(0u, 0x60000u + 0x10)]
    [InlineData(0u, 0x60074u)]
    [InlineData(0x60340u, 0x60500u)]
    public void Program_ChecksumRangeOverlappingRewrittenBytes_IsRejected(uint startOffset, uint endOffset)
    {
        var (flash, mpc) = SyntheticImage.ValidProgram();
        SyntheticImage.WriteBE32(flash, 0x60008, Ext + Math.Max(startOffset, 0x60000u));
        SyntheticImage.WriteBE32(flash, 0x60010, Ext + endOffset);
        Assert.NotNull(Cs.ValidateProgramLayout(flash, mpc));
    }

    // Bug 8 guard: tightening the validator must not reject any real stock pair
    [SkippableFact]
    public void Golden_EveryStockFullFlashAndMpcPair_PassesProgramLayoutValidation()
    {
        string root = Path.Combine(TestData.Directory, "StockROMs");
        Skip.IfNot(Directory.Exists(root), "stock ROMs not fetched");
        var flashes = Directory.GetFiles(root, "*.bin", SearchOption.AllDirectories)
            .Where(f => new FileInfo(f).Length == 0x100000).ToList();
        var mpcs = Directory.GetFiles(root, "*.bin", SearchOption.AllDirectories)
            .Where(f => new FileInfo(f).Length == 0x70000).ToList();
        int pairs = 0;
        foreach (string f in flashes)
        {
            byte[] flash = File.ReadAllBytes(f);
            foreach (string m in mpcs)
            {
                byte[] mpc = File.ReadAllBytes(m);
                if (!ImageChecks.VerifyFlashMPCMatch(flash, mpc))
                    continue;
                pairs++;
                Assert.Null(Cs.ValidateProgramLayout(flash, mpc));
            }
        }
        Skip.If(pairs == 0, "no matching stock pairs found");
        Assert.True(pairs >= 10, $"only {pairs} stock pairs were found");
    }

    [Fact]
    public void Program_SignatureSegmentBounds_Mpc()
    {
        Assert.Null(ProgramWithSig(0, 0x70000));            // whole MPC
        Assert.NotNull(ProgramWithSig(0, 0x70001));         // one past
        Assert.NotNull(ProgramWithSig(0x6FFFF, 2));
        Assert.Null(ProgramWithSig(0x6FFFF, 1));
        Assert.NotNull(ProgramWithSig(0x100, 0));           // length 0
        Assert.NotNull(ProgramWithSig(0x100, 0x80000000));  // > int.MaxValue
    }

    [Fact]
    public void Program_SignatureSegmentBounds_External()
    {
        // Only 0x60000..0xFFF3F of the external file is written to the DME (bug 8)
        Assert.Null(ProgramWithSig(Ext + 0x60000 + 0x200, 0x9FF40 - 0x200));  // up to the last written byte
        Assert.NotNull(ProgramWithSig(Ext + 0x60000 + 0x200, 0x9FF40 - 0x200 + 1));
        Assert.NotNull(ProgramWithSig(Ext, 0x100000));          // the whole file
        Assert.NotNull(ProgramWithSig(Ext, 0x100));             // below the written region
        Assert.NotNull(ProgramWithSig(Ext + 0x5FFFF, 1));
        Assert.Null(ProgramWithSig(Ext + 0xFFF3F, 1));          // last written byte (0xFFFFFF3F)
        Assert.NotNull(ProgramWithSig(Ext + 0xFFF3F, 2));
        Assert.NotNull(ProgramWithSig(Ext + 0xFFF40, 1));       // first byte past it
        Assert.NotNull(ProgramWithSig(Ext + 0xFFFFF, 1));
        Assert.NotNull(ProgramWithSig(0xFFFFFFFF, 1));
        // The signature bytes themselves (0x60074..0x600B3) can't be inside the hashed data
        Assert.NotNull(ProgramWithSig(Ext + 0x60070, 0x10));
        Assert.NotNull(ProgramWithSig(Ext + 0x600B3, 1));
        Assert.Null(ProgramWithSig(Ext + 0x600B4, 1));
        Assert.NotNull(ProgramWithSig(Ext + 0x60400, 0));
        Assert.NotNull(ProgramWithSig(Ext + 0x60400, 0x80000000));
    }

    [Theory]
    [InlineData(0xFFFFFFFFu, 0xFFFFFFFFu)]
    [InlineData(0xFFFFFFFFu, 0x7FFFFFFFu)]
    [InlineData(0xFFF00010u, 0x7FFFFFFFu)]
    public void Program_SignatureSegment_NearUintLimits_DoNotWrapAround(uint start, uint length)
    {
        Assert.NotNull(ProgramWithSig(start, length));
    }

    // Item 56: messages name the segment and the offending values
    [Fact]
    public void RejectionMessages_NameTheSegmentAndValues()
    {
        string cs = ValidateTune(TuneWithCs(CsBase + 0x200, CsBase + 0x100))!;
        Assert.Contains("checksum segment 0", cs);
        Assert.Contains("0xFFE40200", cs);
        Assert.Contains("0xFFE40100", cs);

        string sig = ValidateTune(TuneWithSig(SigBase + 0x200, 0x12345678))!;
        Assert.Contains("signature segment 0", sig);
        Assert.Contains("0xFFF40200", sig);
        Assert.Contains("0x12345678", sig);

        string psig = ProgramWithSig(Ext + 0x60400, 0x7FFFFFF0)!;
        Assert.Contains("program signature segment 0", psig);
        Assert.Contains("0xFFF60400", psig);
        Assert.Contains("0x7FFFFFF0", psig);

        var (flash, mpc) = SyntheticImage.ValidProgram();
        SyntheticImage.WriteBE32(flash, 0x6034C, 0x1);
        string pcs = Cs.ValidateProgramLayout(flash, mpc)!;
        Assert.Contains("0x60348", pcs);
        Assert.Contains("0x00000001", pcs);

        Assert.Contains("0x100000", Cs.ValidateProgramLayout(new byte[1], mpc)!);
        Assert.Contains("0x70000", Cs.ValidateProgramLayout(flash, new byte[1])!);
    }

    // Item 57: whatever the validators accept, the checksum and signing code processes without throwing and
    // reads exactly the bytes the table describes (the references slice with ranges, which throw out of bounds).
    [Fact]
    public void Property_AcceptedParameterImages_AreProcessedWithinBounds()
    {
        var rng = new Random(1234);
        int accepted = 0;
        for (int iter = 0; iter < 400; iter++)
        {
            byte[] t = SyntheticImage.ValidTune(seed: iter);
            uint csStart = CsBase + RandNear(rng, Len);
            uint csEnd = csStart + RandNear(rng, Len);
            SyntheticImage.SetParameterChecksumTable(t, (uint)rng.Next(), (csStart, csEnd));
            int n = rng.Next(0, 4);
            var segs = Enumerable.Range(0, Math.Min(n, 2)).Select(_ => (SigBase + RandNear(rng, Len), RandNear(rng, Len))).ToArray();
            if (segs.Length > 0) SyntheticImage.SetParameterSignatureTable(t, segs);
            else SyntheticImage.WriteBE32(t, 0x130, (uint)n);

            if (ValidateTune(t) != null) continue;
            accepted++;

            // References are computed from the state each step sees (a segment may cover the bytes the step writes)
            uint init = SyntheticImage.ReadBE32(t, 0x110);
            int s = (int)(SyntheticImage.ReadBE32(t, 0x108) - CsBase), e = (int)(SyntheticImage.ReadBE32(t, 0x10C) - CsBase);
            uint expectedCs = Cs.Crc32(t[s..(e + 1)], init); // throws if out of bounds
            Cs.CorrectParameterChecksums(t);
            Assert.Equal(expectedCs, SyntheticImage.ReadBE32(t, 0x100));

            byte[] expectedSig = ParameterSignatureTests.ReferenceSignature(ParameterSignatureTests.ReferenceHash(t));
            Cs.SignMS45Parameters(t);
            Assert.Equal(expectedSig, t[0x174..0x1B4]);
        }
        Assert.True(accepted > 20, $"only {accepted} random images were accepted; the property check is too weak");
    }

    [Fact]
    public void Property_AcceptedProgramImages_AreProcessedWithinBounds()
    {
        var rng = new Random(4321);
        int accepted = 0;
        for (int iter = 0; iter < 400; iter++)
        {
            var (flash, mpc) = SyntheticImage.ValidProgram(seed: iter);
            var cs = new (uint, uint)[4];
            for (int i = 0; i < 4; i++)
            {
                bool ext = rng.Next(2) == 0;
                uint start = ext ? Ext + 1 + RandNear(rng, 0x100000) : RandNear(rng, 0x70000);
                cs[i] = (start, start + RandNear(rng, 0x10000));
            }
            SyntheticImage.SetProgramChecksumTables(flash, (uint)rng.Next(), cs[0], cs[1], (uint)rng.Next(), cs[2], cs[3]);
            int n = rng.Next(0, 4);
            var segs = Enumerable.Range(0, n).Select(_ => (rng.Next(2) == 0 ? Ext + RandNear(rng, 0x100000) : RandNear(rng, 0x70000), RandNear(rng, 0x10000))).ToArray();
            if (n > 0) SyntheticImage.SetProgramSignatureTable(flash, segs); else SyntheticImage.WriteBE32(flash, 0x60030, 0);

            if (Cs.ValidateProgramLayout(flash, mpc) != null) continue;
            accepted++;

            // Checksum 1 recomputed with explicit slices (throws if out of bounds), from the pre-correction state
            uint c = SyntheticImage.ReadBE32(flash, 0x60004);
            foreach (var (sp, ep) in new[] { (0x60008, 0x60010), (0x6000C, 0x60014) })
            {
                uint s = SyntheticImage.ReadBE32(flash, sp), e = SyntheticImage.ReadBE32(flash, ep);
                c = s > Ext ? Cs.Crc32(flash[(int)(s - Ext)..(int)(e - Ext + 1)], c) : Cs.Crc32(mpc[(int)s..(int)(e + 1)], c);
            }
            Cs.CorrectProgramChecksums(flash, mpc);
            Assert.Equal(c, SyntheticImage.ReadBE32(flash, 0x60000));

            byte[] expectedSig = ParameterSignatureTests.ReferenceSignature(ProgramSignatureTests.ReferenceHash(flash, mpc));
            Cs.SignMS45Program(flash, mpc);
            Assert.Equal(expectedSig, flash[0x60074..0x600B4]);
        }
        Assert.True(accepted > 20, $"only {accepted} random images were accepted; the property check is too weak");
    }

    /// <summary>Random value mostly inside [0, limit], sometimes slightly past it, so both outcomes occur.</summary>
    private static uint RandNear(Random rng, int limit) => (uint)rng.Next(0, rng.Next(10) == 0 ? limit + 0x100 : limit);
}
