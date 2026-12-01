using System.Security.Cryptography;
using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 6: SignMS45Program (signature at 0x60074..0x600B3 of the external flash).</summary>
public class ProgramSignatureTests
{
    private static readonly Checksums_Signatures Cs = new();
    private const uint Ext = SyntheticImage.ExternalBase;
    private const int SigStart = 0x60074;
    private const int SigEnd = 0x600B4; // exclusive

    private static byte[] StoredSignature(byte[] flash) => flash[SigStart..SigEnd];

    /// <summary>MD5 over the segments: start &lt; 0xFFF00000 reads the MPC, otherwise flash at (start - 0xFFF00000).</summary>
    internal static byte[] ReferenceHash(byte[] flash, byte[] mpc)
    {
        uint count = SyntheticImage.ReadBE32(flash, 0x60030);
        var data = new List<byte>();
        for (int i = 0; i < count; i++)
        {
            uint start = SyntheticImage.ReadBE32(flash, 0x60034 + 8 * i);
            int length = (int)SyntheticImage.ReadBE32(flash, 0x6004C + 4 * i);
            if (start < Ext) data.AddRange(mpc[(int)start..((int)start + length)]);
            else data.AddRange(flash[(int)(start - Ext)..((int)(start - Ext) + length)]);
        }
        return MD5.HashData(data.ToArray());
    }

    private static byte[] Sign(byte[] flash, byte[] mpc)
    {
        var f = (byte[])flash.Clone();
        Cs.SignMS45Program(f, (byte[])mpc.Clone());
        return StoredSignature(f);
    }

    // ---- Golden ----

    // Item 36
    [SkippableFact]
    public void Golden_ResigningStockPair_GivesIdenticalSignature()
    {
        byte[] stockFlash = TestData.TryLoad(TestData.StockFlash);
        byte[] mpc = TestData.TryLoad(TestData.StockMpc);
        byte[] flash = (byte[])stockFlash.Clone();
        Array.Clear(flash, SigStart, SigEnd - SigStart);

        Cs.SignMS45Program(flash, mpc);

        Assert.Equal(StoredSignature(stockFlash), StoredSignature(flash));
    }

    // Item 37: the Flashfull pipeline (CorrectProgramChecksums, SignMS45Program, slice 0x60000 + 0x9FF40)
    [SkippableFact]
    public void Golden_FlashfullPipeline_GivesStockBytesForFlashedRegion()
    {
        byte[] stockFlash = TestData.TryLoad(TestData.StockFlash);
        byte[] stockMpc = TestData.TryLoad(TestData.StockMpc);
        byte[] flash = (byte[])stockFlash.Clone();
        byte[] mpc = (byte[])stockMpc.Clone();
        Array.Clear(flash, 0x60000, 4);
        Array.Clear(flash, 0x60340, 4);
        Array.Clear(flash, SigStart, SigEnd - SigStart);

        Cs.SignMS45Program(Cs.CorrectProgramChecksums(flash, mpc), mpc);

        Assert.Equal(stockFlash[0x60000..(0x60000 + 0x9FF40)], flash[0x60000..(0x60000 + 0x9FF40)]);
        Assert.Equal(stockMpc, mpc);
    }

    // ---- Synthetic ----

    // Item 38
    [Fact]
    public void SegmentsBelow0xFFF00000AreHashedFromMpc_TheRestFromFlashMinusBase()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(31); // seg0: MPC 0x100 len 0x6000, seg1: ext 0x60400 len 0x1000
        byte[] f = (byte[])flash.Clone();

        Cs.SignMS45Program(f, mpc);

        var expected = ParameterSignatureTests.ReferenceSignature(ReferenceHash(flash, mpc));
        Assert.Equal(expected, StoredSignature(f));
    }

    [Fact]
    public void SegmentOrderMatters()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(32);
        byte[] swapped = (byte[])flash.Clone();
        SyntheticImage.SetProgramSignatureTable(swapped, (Ext + 0x60400, 0x1000u), (0x100u, 0x6000u));

        Assert.NotEqual(Sign(flash, mpc), Sign(swapped, mpc));
    }

    // Item 39
    [Fact]
    public void ChangingMpcByteInsideSignedSegment_ChangesSignature_OutsideDoesNot()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(33); // MPC signed range: 0x100..0x60FF
        byte[] baseline = Sign(flash, mpc);

        foreach (int inside in new[] { 0x100, 0x60FF })
        {
            byte[] m = (byte[])mpc.Clone();
            m[inside] ^= 0xFF;
            Assert.False(baseline.SequenceEqual(Sign(flash, m)), $"mpc 0x{inside:X} should be signed");
        }
        foreach (int outside in new[] { 0xFF, 0x6100, 0x6FFFF })
        {
            byte[] m = (byte[])mpc.Clone();
            m[outside] ^= 0xFF;
            Assert.True(baseline.SequenceEqual(Sign(flash, m)), $"mpc 0x{outside:X} should not be signed");
        }
    }

    [Fact]
    public void ChangingFlashByteInsideSignedSegment_ChangesSignature()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(34); // external signed range: 0x60400..0x613FF
        byte[] baseline = Sign(flash, mpc);

        byte[] inside = (byte[])flash.Clone();
        inside[0x60400] ^= 0xFF;
        Assert.False(baseline.SequenceEqual(Sign(inside, mpc)));

        byte[] outside = (byte[])flash.Clone();
        outside[0x61400] ^= 0xFF;
        Assert.True(baseline.SequenceEqual(Sign(outside, mpc)));
    }

    // Item 40
    [Fact]
    public void OnlySignatureBytesOfFlashChange_AndMpcIsNotModified()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram(35);
        byte[] flashBefore = (byte[])flash.Clone();
        byte[] mpcBefore = (byte[])mpc.Clone();

        Cs.SignMS45Program(flash, mpc);

        for (int i = 0; i < flash.Length; i++)
            if (i < SigStart || i >= SigEnd)
                Assert.True(flashBefore[i] == flash[i], $"flash byte 0x{i:X} changed");
        Assert.False(flashBefore[SigStart..SigEnd].SequenceEqual(StoredSignature(flash)));
        Assert.Equal(mpcBefore, mpc);
    }
}
