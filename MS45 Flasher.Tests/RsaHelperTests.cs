using System.Numerics;
using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 4: Append0 and ToFixedLength64.</summary>
public class RsaHelperTests
{
    // Item 25
    [Fact]
    public void Append0_AddsOneTrailingZero_AndKeepsInput()
    {
        byte[] input = { 1, 2, 3 };
        byte[] result = Checksums_Signatures.Append0(input);
        Assert.Equal(new byte[] { 1, 2, 3, 0 }, result);
        Assert.Equal(new byte[] { 1, 2, 3 }, input); // input untouched
    }

    [Fact]
    public void Append0_MakesHashWithTopBitSetPositive()
    {
        byte[] hash = Enumerable.Repeat((byte)0xFF, 16).ToArray(); // MD5-sized, top bit set
        Assert.True(new BigInteger(hash) < 0); // would be negative without the extra byte

        BigInteger value = new BigInteger(Checksums_Signatures.Append0(hash));

        Assert.True(value > 0);
        Assert.Equal(BigInteger.Pow(2, 128) - 1, value);
    }

    [Fact]
    public void Append0_EmptyArray_GivesSingleZero()
    {
        Assert.Equal(new byte[] { 0 }, Checksums_Signatures.Append0(Array.Empty<byte>()));
    }

    // Item 26
    [Fact]
    public void ToFixedLength64_ValueNeeding64BytesPlusSignByte_ReturnsExactly64Bytes()
    {
        BigInteger value = BigInteger.Pow(2, 512) - 1; // 64 bytes of 0xFF
        Assert.Equal(65, value.ToByteArray().Length);  // precondition: sign byte present

        byte[] result = Checksums_Signatures.ToFixedLength64(value);

        Assert.Equal(64, result.Length);
        Assert.All(result, b => Assert.Equal(0xFF, b));
    }

    [Fact]
    public void ToFixedLength64_Full64ByteValue_KeepsLittleEndianOrder()
    {
        byte[] le = Enumerable.Range(1, 64).Select(i => (byte)i).ToArray(); // top byte 0x40, no sign byte
        BigInteger value = new BigInteger(le);

        Assert.Equal(le, Checksums_Signatures.ToFixedLength64(value));
    }

    // Item 27
    [Fact]
    public void ToFixedLength64_One_IsZeroPaddedTo64Bytes()
    {
        byte[] result = Checksums_Signatures.ToFixedLength64(BigInteger.One);

        Assert.Equal(64, result.Length);
        Assert.Equal(1, result[0]);
        Assert.All(result.Skip(1), b => Assert.Equal(0, b));
    }

    [Theory]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(0x01020304)]
    public void ToFixedLength64_SmallValues_ArePaddedAndRoundTrip(long v)
    {
        byte[] result = Checksums_Signatures.ToFixedLength64(v);

        Assert.Equal(64, result.Length);
        Assert.Equal(new BigInteger(v), new BigInteger(result.Append((byte)0).ToArray()));
    }

    // Item 28
    [Fact]
    public void ToFixedLength64_Zero_Returns64ZeroBytes()
    {
        byte[] result = Checksums_Signatures.ToFixedLength64(BigInteger.Zero);

        Assert.Equal(new byte[64], result);
    }
}
