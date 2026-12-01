using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>
/// Builds small, in-memory ECU images for tests that don't need real BMW dumps.
/// All multi-byte values are big-endian, as in the real binaries.
/// Buffers start zero-filled; the Set*Table helpers write the segment tables the
/// checksum/signing/validation code reads, at the same offsets that code uses.
/// </summary>
internal static class SyntheticImage
{
    public const int TuneLength = 0x1D000;
    public const int FlashLength = 0x100000;
    public const int MpcLength = 0x70000;

    // CPU address bases (see CLAUDE.md)
    public const uint ParamChecksumBase = 0xFFE40000;
    public const uint ParamSignatureBase = 0xFFF40000;
    public const uint ExternalBase = 0xFFF00000;

    // ---- buffers ----
    public static byte[] ZeroTune() => new byte[TuneLength];
    public static byte[] ZeroFlash() => new byte[FlashLength];
    public static byte[] ZeroMpc() => new byte[MpcLength];

    // ---- big-endian helpers ----
    public static void WriteBE32(byte[] b, int offset, uint value)
    {
        b[offset] = (byte)(value >> 24);
        b[offset + 1] = (byte)(value >> 16);
        b[offset + 2] = (byte)(value >> 8);
        b[offset + 3] = (byte)value;
    }

    public static uint ReadBE32(byte[] b, int offset) =>
        (uint)(b[offset] << 24 | b[offset + 1] << 16 | b[offset + 2] << 8 | b[offset + 3]);

    /// <summary>Fills [offset, offset+length) with a deterministic non-trivial pattern (seeded).</summary>
    public static void FillPattern(byte[] b, int offset, int length, int seed = 1)
    {
        var rng = new Random(seed);
        var chunk = new byte[length];
        rng.NextBytes(chunk);
        Buffer.BlockCopy(chunk, 0, b, offset, length);
    }

    // ---- parameter (tune) tables ----

    /// <summary>
    /// Parameter checksum table: count at 0x104, (start,end) pairs from 0x108, initial value at 0x110.
    /// NOTE: 0x110 is both the initial value and segment 1's start address when there is more than one
    /// segment (TODO-bugs.md #1). The initial value is written first, then the table, so with 2+ segments
    /// the table wins -- exactly what CorrectParameterChecksums reads back.
    /// </summary>
    public static void SetParameterChecksumTable(byte[] tune, uint initial, params (uint start, uint end)[] segments)
    {
        WriteBE32(tune, 0x110, initial);
        WriteBE32(tune, 0x104, (uint)segments.Length);
        for (int i = 0; i < segments.Length; i++)
        {
            WriteBE32(tune, 0x108 + 8 * i, segments[i].start);
            WriteBE32(tune, 0x10C + 8 * i, segments[i].end);
        }
    }

    /// <summary>
    /// Parameter signature table: count at 0x130, segment starts at 0x134 + 8i, lengths at 0x144 + 4i.
    /// Starts and lengths overlap for 3+ segments, so at most 2 are supported here.
    /// </summary>
    public static void SetParameterSignatureTable(byte[] tune, params (uint start, uint length)[] segments)
    {
        if (segments.Length > 2)
            throw new ArgumentException("parameter signature table: starts (0x134+8i) and lengths (0x144+4i) overlap for 3+ segments");
        WriteBE32(tune, 0x130, (uint)segments.Length);
        for (int i = 0; i < segments.Length; i++)
        {
            WriteBE32(tune, 0x134 + 8 * i, segments[i].start);
            WriteBE32(tune, 0x144 + 4 * i, segments[i].length);
        }
    }

    /// <summary>
    /// A tune with random data in 0x200..end plus valid tables: one checksum segment
    /// (0xFFE40200..end, initial 0xFFFFFFFF) and two signature segments. Passes ValidateParameterLayout.
    /// </summary>
    public static byte[] ValidTune(int seed = 1)
    {
        byte[] tune = ZeroTune();
        FillPattern(tune, 0x200, TuneLength - 0x200, seed);
        SetParameterChecksumTable(tune, 0xFFFFFFFF, (ParamChecksumBase + 0x200, ParamChecksumBase + TuneLength - 1));
        SetParameterSignatureTable(tune,
            (ParamSignatureBase + 0x200, 0x1000),
            (ParamSignatureBase + 0x4000, 0x2000));
        return tune;
    }

    // ---- program tables ----

    /// <summary>
    /// Program checksum tables. Checksum 1: initial @0x60004, starts @0x60008/0x6000C, ends @0x60010/0x60014.
    /// Checksum 2: initial @0x60358, starts @0x60348/0x60350, ends @0x6034C/0x60354.
    /// </summary>
    public static void SetProgramChecksumTables(byte[] flash,
        uint initial1, (uint start, uint end) seg1a, (uint start, uint end) seg1b,
        uint initial2, (uint start, uint end) seg2a, (uint start, uint end) seg2b)
    {
        WriteBE32(flash, 0x60004, initial1);
        WriteBE32(flash, 0x60008, seg1a.start);
        WriteBE32(flash, 0x60010, seg1a.end);
        WriteBE32(flash, 0x6000C, seg1b.start);
        WriteBE32(flash, 0x60014, seg1b.end);

        WriteBE32(flash, 0x60358, initial2);
        WriteBE32(flash, 0x60348, seg2a.start);
        WriteBE32(flash, 0x6034C, seg2a.end);
        WriteBE32(flash, 0x60350, seg2b.start);
        WriteBE32(flash, 0x60354, seg2b.end);
    }

    /// <summary>
    /// Program signature table: count at 0x60030, starts at 0x60034 + 8i, lengths at 0x6004C + 4i.
    /// Starts and lengths overlap for 4+ segments, so at most 3 are supported here.
    /// </summary>
    public static void SetProgramSignatureTable(byte[] flash, params (uint start, uint length)[] segments)
    {
        if (segments.Length > 3)
            throw new ArgumentException("program signature table: starts (0x60034+8i) and lengths (0x6004C+4i) overlap for 4+ segments");
        WriteBE32(flash, 0x60030, (uint)segments.Length);
        for (int i = 0; i < segments.Length; i++)
        {
            WriteBE32(flash, 0x60034 + 8 * i, segments[i].start);
            WriteBE32(flash, 0x6004C + 4 * i, segments[i].length);
        }
    }

    /// <summary>
    /// A flash + MPC pair with random data and valid tables. Checksum segment A is in the MPC
    /// (0x100..0x6FFFF), segment B in external flash (0xFFF60400..0xFFFFFF3F); both checksums use the same
    /// ranges and initial value (like stock). Two signature segments: one MPC, one external.
    /// Passes ValidateProgramLayout. The table region 0x60000..0x603FF is left as built by the tables.
    /// </summary>
    public static (byte[] flash, byte[] mpc) ValidProgram(int seed = 1)
    {
        byte[] flash = ZeroFlash();
        byte[] mpc = ZeroMpc();
        FillPattern(flash, 0x60400, FlashLength - 0x60400, seed);
        FillPattern(mpc, 0, MpcLength, seed + 1000);

        var mpcSeg = (start: 0x100u, end: 0x6FFFFu);
        var extSeg = (start: ExternalBase + 0x60400, end: 0xFFFFFF3Fu);
        SetProgramChecksumTables(flash, 0xFFFFFFFF, mpcSeg, extSeg, 0xFFFFFFFF, mpcSeg, extSeg);
        SetProgramSignatureTable(flash,
            (0x100u, 0x6000u),
            (ExternalBase + 0x60400, 0x1000u));
        return (flash, mpc);
    }
}

public class SyntheticImageTests
{
    private static readonly Checksums_Signatures Cs = new();

    [Fact]
    public void ZeroBuffers_HaveExpectedSizes()
    {
        Assert.Equal(0x1D000, SyntheticImage.ZeroTune().Length);
        Assert.Equal(0x100000, SyntheticImage.ZeroFlash().Length);
        Assert.Equal(0x70000, SyntheticImage.ZeroMpc().Length);
        Assert.All(SyntheticImage.ZeroTune(), x => Assert.Equal(0, x));
    }

    [Fact]
    public void BigEndianHelpers_RoundTrip()
    {
        var b = new byte[8];
        SyntheticImage.WriteBE32(b, 2, 0x01020304);
        Assert.Equal(new byte[] { 0, 0, 1, 2, 3, 4, 0, 0 }, b);
        Assert.Equal(0x01020304u, SyntheticImage.ReadBE32(b, 2));
    }

    [Fact]
    public void ValidTune_PassesLayoutValidation()
    {
        Assert.Null(Cs.ValidateParameterLayout(SyntheticImage.ValidTune(), SyntheticImage.TuneLength));
    }

    [Fact]
    public void ValidProgram_PassesLayoutValidation()
    {
        var (flash, mpc) = SyntheticImage.ValidProgram();
        Assert.Null(Cs.ValidateProgramLayout(flash, mpc));
    }

    [Fact]
    public void SignatureTables_RejectOverlappingSegmentCounts()
    {
        Assert.Throws<ArgumentException>(() =>
            SyntheticImage.SetParameterSignatureTable(SyntheticImage.ZeroTune(), (0u, 1u), (0u, 1u), (0u, 1u)));
        Assert.Throws<ArgumentException>(() =>
            SyntheticImage.SetProgramSignatureTable(SyntheticImage.ZeroFlash(), (0u, 1u), (0u, 1u), (0u, 1u), (0u, 1u)));
    }
}
