using System.Text;
using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 1: Checksums_Signatures.Crc32 (CRC-32/MPEG-2 style: poly 0x04C11DB7, non-reflected, no final XOR).</summary>
public class Crc32Tests
{
    private static readonly Checksums_Signatures Cs = new();

    // Item 6
    [Theory]
    [InlineData(0x00000000u)]
    [InlineData(0xFFFFFFFFu)]
    [InlineData(0x12345678u)]
    public void EmptyBuffer_ReturnsInitialValueUnchanged(uint initial)
    {
        Assert.Equal(initial, Cs.Crc32(Array.Empty<byte>(), initial));
    }

    // Item 7
    [Fact]
    public void KnownVector_123456789_IsMpeg2CheckValue()
    {
        byte[] data = Encoding.ASCII.GetBytes("123456789");
        Assert.Equal(0x0376E6E7u, Cs.Crc32(data, 0xFFFFFFFF));
    }

    // Item 8
    [Fact]
    public void InitialValue_IsHonoured()
    {
        byte[] data = Encoding.ASCII.GetBytes("123456789");
        uint a = Cs.Crc32(data, 0xFFFFFFFF);
        uint b = Cs.Crc32(data, 0x00000000);
        uint c = Cs.Crc32(data, 0x00000001);
        Assert.NotEqual(a, b);
        Assert.NotEqual(b, c);
        Assert.NotEqual(a, c);
    }

    [Theory]
    [InlineData(0, 0xFFFFFFFFu)]
    [InlineData(1, 0xFFFFFFFFu)]
    [InlineData(5, 0x00000000u)]
    [InlineData(17, 0xDEADBEEFu)]
    [InlineData(100, 0xFFFFFFFFu)]
    public void Chaining_CrcOfConcatenation_EqualsChainedCrc(int split, uint init)
    {
        var rng = new Random(42);
        byte[] all = new byte[100];
        rng.NextBytes(all);
        byte[] a = all[..split];
        byte[] b = all[split..];

        uint whole = Cs.Crc32(all, init);
        uint chained = Cs.Crc32(b, Cs.Crc32(a, init));
        Assert.Equal(whole, chained);
    }

    // Item 9. The table is a local inside Crc32, so check it through the function:
    // with initial 0 and a single byte i, crc = table[i].
    [Fact]
    public void Table_Entry1_IsPolynomial()
    {
        Assert.Equal(0x04C11DB7u, Cs.Crc32(new byte[] { 1 }, 0));
    }

    [Fact]
    public void Table_AllEntries_MatchBitwiseCalculation()
    {
        for (int i = 0; i < 256; i++)
        {
            Assert.True(BitwiseTableEntry((byte)i) == Cs.Crc32(new[] { (byte)i }, 0),
                $"table entry {i} (0x{i:X2}) differs from the bitwise CRC");
        }
    }

    private static uint BitwiseTableEntry(byte index)
    {
        uint crc = (uint)index << 24;
        for (int bit = 0; bit < 8; bit++)
            crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
        return crc;
    }
}
