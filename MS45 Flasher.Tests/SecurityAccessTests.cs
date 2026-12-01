using System.Numerics;
using System.Security.Cryptography;
using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 7: GetSecurityAccessMessage and the serial number extraction.</summary>
public class SecurityAccessTests
{
    private static readonly Checksums_Signatures Cs = new();

    // Level 3 key, as in GetSecurityAccessMessage
    private static readonly BigInteger N = BigInteger.Parse("8972339025878534711764289273376673716657892103603163846525142300863027035823902824753024958104010374518577719658056297243325957293507856591918471309133927");
    private static readonly BigInteger D = BigInteger.Parse("3845288153947943447898981117161431592853382330115641648510775271798440158210161294390718397115404567798616968157688687573437683643982238798574542074351303");

    private static readonly byte[] Header = { 01, 00, 00, 00, 0x0A, 00, 00, 00, 00, 00, 00, 00, 00, 0x44, 00, 00, 00, 00, 00, 00, 00, 00, 00, 00, 0x10 };

    private static readonly byte[] UserId = { 0x11, 0x22, 0x33, 0x44 };
    private static readonly byte[] Serial = { 0xAA, 0xBB, 0xCC, 0xDD };
    private static readonly byte[] Seed = { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 };

    /// <summary>Hand-computed payload: RSA(MD5(user ++ serial ++ seed)) as 64 LE bytes with each 4-byte word reversed.</summary>
    private static byte[] ReferencePayload(byte[] user, byte[] serial, byte[] seed)
    {
        byte[] hash = MD5.HashData(user.Concat(serial).Concat(seed).ToArray());
        BigInteger s = BigInteger.ModPow(new BigInteger(hash.Append((byte)0).ToArray()), D, N);
        byte[] le = new byte[64];
        byte[] raw = s.ToByteArray();
        Array.Copy(raw, le, Math.Min(raw.Length, 64));
        byte[] payload = new byte[64];
        for (int w = 0; w < 16; w++)
            for (int k = 0; k < 4; k++)
                payload[4 * w + k] = le[4 * w + 3 - k];
        return payload;
    }

    // Item 41
    [Fact]
    public void Message_Is90Bytes_WithFixedHeaderAndTrailing0x03()
    {
        byte[] msg = Cs.GetSecurityAccessMessage(UserId, Serial, Seed);

        Assert.Equal(25 + 65, msg.Length);
        Assert.Equal(Header, msg[..25]);
        Assert.Equal(0x03, msg[^1]);
    }

    // Item 42. CHARACTERISATION: this vector was captured from the current code, NOT from a hardware session.
    // It guards against regressions only. Replace it with a vector from a session that worked on a car when you have one.
    [Fact]
    public void Characterisation_FixedInputs_GiveKnownMessage()
    {
        byte[] msg = Cs.GetSecurityAccessMessage(UserId, Serial, Seed);

        Assert.Equal(KnownMessageHex, Convert.ToHexString(msg));
    }

    private const string KnownMessageHex = "010000000A000000000000000044000000000000000000001092958A39437E1970A38277AB96CA7B5E6B0FA206D28057996F8ED7D31A204B6E9342C311817841A0A541DEEF36A394E2CF6C96BE8F6F236BB691AD9101BFC75303";

    // Item 43
    [Fact]
    public void HashInput_IsUserIdThenSerialThenSeed()
    {
        byte[] msg = Cs.GetSecurityAccessMessage(UserId, Serial, Seed);
        Assert.Equal(ReferencePayload(UserId, Serial, Seed), msg[25..89]);
    }

    [Fact]
    public void ChangingAnyInput_ChangesPayload()
    {
        byte[] baseline = Cs.GetSecurityAccessMessage(UserId, Serial, Seed)[25..89];

        byte[] u = (byte[])UserId.Clone(); u[0] ^= 1;
        byte[] s = (byte[])Serial.Clone(); s[3] ^= 1;
        byte[] e = (byte[])Seed.Clone(); e[7] ^= 1;

        Assert.NotEqual(baseline, Cs.GetSecurityAccessMessage(u, Serial, Seed)[25..89]);
        Assert.NotEqual(baseline, Cs.GetSecurityAccessMessage(UserId, s, Seed)[25..89]);
        Assert.NotEqual(baseline, Cs.GetSecurityAccessMessage(UserId, Serial, e)[25..89]);
    }

    [Fact]
    public void ArgumentOrderMatters()
    {
        // user ++ serial ++ seed is not commutative
        Assert.NotEqual(
            Cs.GetSecurityAccessMessage(UserId, Serial, Seed)[25..89],
            Cs.GetSecurityAccessMessage(Serial, UserId, Seed)[25..89]);
    }

    // Item 44: same word swap as SignMS45Parameters (item 33)
    [Fact]
    public void PayloadWords_AreByteSwappedLikeTheSigningCode()
    {
        byte[] payload = Cs.GetSecurityAccessMessage(UserId, Serial, Seed)[25..89];

        byte[] le = new byte[64];
        for (int w = 0; w < 16; w++)
            for (int k = 0; k < 4; k++)
                le[4 * w + k] = payload[4 * w + 3 - k];
        BigInteger fromPayload = new BigInteger(le.Append((byte)0).ToArray());
        byte[] hash = MD5.HashData(UserId.Concat(Serial).Concat(Seed).ToArray());
        BigInteger expected = BigInteger.ModPow(new BigInteger(hash.Append((byte)0).ToArray()), D, N);

        Assert.Equal(expected, fromPayload);
    }

    // Item 45
    [Fact]
    public void ExtractSerialNumber_TakesFourBytesBeforeTheLastByte()
    {
        byte[] reply = { 0x80, 0xF1, 0x12, 0x09, 0x61, 0x01, 0x02, 0x03, 0x04, 0xCC };
        Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0x04 }, FlashProtocol.ExtractSerialNumber(reply));
    }

    [Fact]
    public void ExtractSerialNumber_ExactlyFiveBytes_DropsOnlyTheLast()
    {
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, FlashProtocol.ExtractSerialNumber(new byte[] { 1, 2, 3, 4, 5 }));
    }

    [Fact]
    public void ExtractSerialNumber_ShortReply_DoesNotThrow()
    {
        // Existing behaviour (Skip with a negative count skips nothing): take up to the first 4 bytes.
        Assert.Equal(new byte[] { 1, 2, 3 }, FlashProtocol.ExtractSerialNumber(new byte[] { 1, 2, 3 }));
        Assert.Empty(FlashProtocol.ExtractSerialNumber(Array.Empty<byte>()));
    }
}
