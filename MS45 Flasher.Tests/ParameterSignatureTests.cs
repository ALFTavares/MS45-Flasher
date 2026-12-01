using System.Numerics;
using System.Security.Cryptography;
using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 5: SignMS45Parameters (signature at 0x174..0x1B3, 64 bytes).</summary>
public class ParameterSignatureTests
{
    private static readonly Checksums_Signatures Cs = new();

    // Same key as the production code (modulus / private exponent)
    internal static readonly BigInteger N = BigInteger.Parse("8470472580328006956677424405159809178175955696534718361218518906571634405286747173565502454089691240931470915432212928785673566143706092135925769557255439");
    internal static readonly BigInteger D = BigInteger.Parse("7260405068852577391437792347279836438436533454172615738187301919918543775959908116508429649500721130520546364846625732843778800986047617824899475327781303");

    private const int SigStart = 0x174;
    private const int SigEnd = 0x1B4; // exclusive

    /// <summary>MD5 over the listed segments in table order (count@0x130, start@0x134+8i - 0xFFF40000, length@0x144+4i).</summary>
    internal static byte[] ReferenceHash(byte[] bin)
    {
        uint count = SyntheticImage.ReadBE32(bin, 0x130);
        var data = new List<byte>();
        for (int i = 0; i < count; i++)
        {
            int start = (int)(SyntheticImage.ReadBE32(bin, 0x134 + 8 * i) - SyntheticImage.ParamSignatureBase);
            int length = (int)SyntheticImage.ReadBE32(bin, 0x144 + 4 * i);
            data.AddRange(bin[start..(start + length)]);
        }
        return MD5.HashData(data.ToArray());
    }

    /// <summary>Hand-computed signature as stored in the file: RSA result as 64 little-endian bytes, each 4-byte word reversed.</summary>
    internal static byte[] ReferenceSignature(byte[] hash)
    {
        BigInteger m = new BigInteger(hash.Append((byte)0).ToArray());
        BigInteger s = BigInteger.ModPow(m, D, N);
        byte[] le = new byte[64];
        byte[] raw = s.ToByteArray();
        Array.Copy(raw, le, Math.Min(raw.Length, 64));
        byte[] file = new byte[64];
        for (int w = 0; w < 16; w++)
            for (int k = 0; k < 4; k++)
                file[4 * w + k] = le[4 * w + 3 - k];
        return file;
    }

    private static byte[] StoredSignature(byte[] bin) => bin[SigStart..SigEnd];

    // ---- Golden (need Resources/Own/tunes/stock_tune.bin) ----

    // Item 29
    [SkippableFact]
    public void Golden_ResigningStockTune_GivesIdenticalSignature()
    {
        byte[] stock = TestData.TryLoad(TestData.StockTune);
        byte[] copy = (byte[])stock.Clone();
        // wipe the signature so a no-op can't pass
        Array.Clear(copy, SigStart, SigEnd - SigStart);

        Cs.SignMS45Parameters(copy);

        Assert.Equal(StoredSignature(stock), StoredSignature(copy));
        Assert.Equal(stock, copy);
    }

    // Item 30
    [SkippableFact]
    public void Golden_CorrectChecksumsThenSign_MatchesStockFile()
    {
        byte[] stock = TestData.TryLoad(TestData.StockTune);
        byte[] copy = (byte[])stock.Clone();
        Array.Clear(copy, 0x100, 4);
        Array.Clear(copy, SigStart, SigEnd - SigStart);

        // Same order as FlashDME_Data
        Cs.SignMS45Parameters(Cs.CorrectParameterChecksums(copy));

        Assert.Equal(stock, copy);
    }

    // ---- Synthetic ----

    // Item 31
    [Fact]
    public void SignatureCoversListedSegmentsInTableOrder()
    {
        byte[] tune = SyntheticImage.ValidTune(seed: 21);

        Cs.SignMS45Parameters(tune);

        Assert.Equal(ReferenceSignature(ReferenceHash(tune)), StoredSignature(tune));
    }

    [Fact]
    public void ReorderingTheSegments_ChangesTheSignature()
    {
        var segA = (start: SyntheticImage.ParamSignatureBase + 0x200, length: 0x1000u);
        var segB = (start: SyntheticImage.ParamSignatureBase + 0x4000, length: 0x2000u);

        byte[] ab = SyntheticImage.ValidTune(seed: 22);
        byte[] ba = (byte[])ab.Clone();
        SyntheticImage.SetParameterSignatureTable(ab, segA, segB);
        SyntheticImage.SetParameterSignatureTable(ba, segB, segA);

        Cs.SignMS45Parameters(ab);
        Cs.SignMS45Parameters(ba);

        Assert.NotEqual(StoredSignature(ab), StoredSignature(ba));
        Assert.Equal(ReferenceSignature(ReferenceHash(ba)), StoredSignature(ba));
    }

    // Item 32
    [Fact]
    public void ByteOutsideAllSignedSegments_DoesNotChangeSignature_ByteInsideDoes()
    {
        byte[] baseline = SyntheticImage.ValidTune(seed: 23);
        Cs.SignMS45Parameters(baseline);

        // Signed: 0x200..0x11FF and 0x4000..0x5FFF. 0x3000 is in a gap, 0x1CF00 is past the end.
        foreach (int outside in new[] { 0x1200, 0x3000, 0x3FFF, 0x6000, 0x1CF00 })
        {
            byte[] t = SyntheticImage.ValidTune(seed: 23);
            t[outside] ^= 0xFF;
            Cs.SignMS45Parameters(t);
            Assert.True(StoredSignature(baseline).SequenceEqual(StoredSignature(t)), $"byte 0x{outside:X} should not be signed");
        }

        foreach (int inside in new[] { 0x200, 0x11FF, 0x4000, 0x5FFF })
        {
            byte[] t = SyntheticImage.ValidTune(seed: 23);
            t[inside] ^= 0xFF;
            Cs.SignMS45Parameters(t);
            Assert.False(StoredSignature(baseline).SequenceEqual(StoredSignature(t)), $"byte 0x{inside:X} should be signed");
        }
    }

    // Item 33
    [Fact]
    public void SignatureByteOrder_EachWordOfLittleEndianResultIsReversed()
    {
        byte[] tune = SyntheticImage.ValidTune(seed: 24);
        Cs.SignMS45Parameters(tune);

        // Undo the word reversal from the file and read the result as a little-endian number
        byte[] stored = StoredSignature(tune);
        byte[] le = new byte[64];
        for (int w = 0; w < 16; w++)
            for (int k = 0; k < 4; k++)
                le[4 * w + k] = stored[4 * w + 3 - k];

        BigInteger fromFile = new BigInteger(le.Append((byte)0).ToArray());
        BigInteger expected = BigInteger.ModPow(new BigInteger(ReferenceHash(tune).Append((byte)0).ToArray()), D, N);
        Assert.Equal(expected, fromFile);
    }

    // Item 34. The code only has the private exponent. Neither 65537 nor 3 verifies; a search of
    // e < 300000 found e = 7 (found with this key, not documented anywhere in the repo).
    private const int PublicExponent = 7;

    [Fact]
    public void SignatureVerifiesWithPublicExponent()
    {
        byte[] tune = SyntheticImage.ValidTune(seed: 25);
        Cs.SignMS45Parameters(tune);

        byte[] stored = StoredSignature(tune);
        byte[] le = new byte[64];
        for (int w = 0; w < 16; w++)
            for (int k = 0; k < 4; k++)
                le[4 * w + k] = stored[4 * w + 3 - k];
        BigInteger sig = new BigInteger(le.Append((byte)0).ToArray());
        BigInteger hash = new BigInteger(ReferenceHash(tune).Append((byte)0).ToArray());

        Assert.Equal(hash, BigInteger.ModPow(sig, PublicExponent, N));
    }

    // Item 35
    [Fact]
    public void OnlyBytes0x174To0x1B3Change()
    {
        byte[] tune = SyntheticImage.ValidTune(seed: 26);
        byte[] before = (byte[])tune.Clone();

        Cs.SignMS45Parameters(tune);

        for (int i = 0; i < tune.Length; i++)
        {
            if (i >= SigStart && i < SigEnd) continue;
            Assert.True(before[i] == tune[i], $"byte 0x{i:X} changed");
        }
        Assert.False(before[SigStart..SigEnd].SequenceEqual(StoredSignature(tune)));
    }
}
