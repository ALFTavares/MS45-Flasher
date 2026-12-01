using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 11: EDIABAS packet building and flash/erase/read constants. These guard the flash addresses.</summary>
public class FlashProtocolTests
{
    private static uint ReadLE32(byte[] b, int offset) => BitConverter.ToUInt32(b, offset);

    // Verbatim copy of the loop FlashBlock used before it was refactored into BuildFlashPackets
    private static List<byte[]> OriginalFlashLoop(byte[] toFlash, uint blockStart, uint blockEnd)
    {
        var result = new List<byte[]>();
        uint blockStartOrig = blockStart;
        uint blockLength = blockEnd - blockStart + 1;
        byte[] flashHeader = new byte[21];
        byte[] three = { 3 };
        int flashSegLength = 0xFD;
        flashHeader[0] = 1;
        flashHeader[13] = (byte)flashSegLength;
        while (blockLength > 0)
        {
            if (blockLength < flashSegLength)
            {
                flashSegLength = (int)blockLength;
                flashHeader[13] = (byte)flashSegLength;
            }
            BitConverter.GetBytes(blockStart).CopyTo(flashHeader, 17);
            result.Add(flashHeader.Concat(toFlash.Skip((int)(blockStart) - (int)blockStartOrig).Take(flashSegLength)).Concat(three).ToArray());
            blockStart += (uint)flashSegLength;
            blockLength -= (uint)flashSegLength;
        }
        return result;
    }

    private static byte[] Data(int length, int seed = 1)
    {
        var b = new byte[length];
        new Random(seed).NextBytes(b);
        return b;
    }

    // ---- Item 68: erase command ----

    [Theory]
    [InlineData(0x2040000u, 0x20000u)]
    [InlineData(0x2060000u, 0xA0000u)]
    public void EraseCommand_Layout(uint start, uint length)
    {
        byte[] cmd = FlashProtocol.BuildEraseCommand(start, length);

        Assert.Equal(22, cmd.Length);
        Assert.Equal(1, cmd[0]);
        Assert.Equal(0xFE, cmd[4]);
        Assert.Equal(length, ReadLE32(cmd, 13));
        Assert.Equal(start, ReadLE32(cmd, 17));

        for (int i = 0; i < cmd.Length; i++)
            if (i != 0 && i != 4 && !(i >= 13 && i <= 20))
                Assert.True(cmd[i] == 0, $"erase command byte {i} should be zero");
    }

    [Theory]
    [InlineData(0x2040000u, 0x20000u, "01000000FE" + "0000000000000000" + "00000200" + "00000402" + "00")]
    [InlineData(0x2060000u, 0xA0000u, "01000000FE" + "0000000000000000" + "00000A00" + "00000602" + "00")]
    public void EraseCommand_ExactBytes(uint start, uint length, string expectedHex)
    {
        Assert.Equal(expectedHex, Convert.ToHexString(FlashProtocol.BuildEraseCommand(start, length)));
    }

    // ---- Item 69: flash address command ----

    [Theory]
    [InlineData(0x2040000u, 0x1D000u)]
    [InlineData(0x2060000u, 0x9FF40u)]
    [InlineData(0u, 0x70000u)]
    public void FlashAddressCommand_Layout(uint start, uint length)
    {
        byte[] cmd = FlashProtocol.BuildFlashAddressCommand(start, length);

        Assert.Equal(22, cmd.Length);
        Assert.Equal(1, cmd[0]);
        Assert.Equal(3, cmd[21]);
        Assert.Equal(length, ReadLE32(cmd, 13));
        Assert.Equal(start, ReadLE32(cmd, 17));
        for (int i = 1; i < 21; i++)
            if (!(i >= 13 && i <= 20))
                Assert.True(cmd[i] == 0, $"flash address byte {i} should be zero");
    }

    // ---- Items 70-72: data chunking ----

    private static uint End(uint start, int length) => start + (uint)length - 1;

    [Theory]
    [InlineData(1)]
    [InlineData(0xFC)]
    [InlineData(0xFD)]
    [InlineData(0xFE)]
    [InlineData(0xFD * 2)]
    [InlineData(0xFD * 10 + 1)]
    [InlineData(1000)]
    [InlineData(0x1D000)]
    [InlineData(0x9FF40)]
    [InlineData(0x70000)]
    public void FlashPackets_Structure(int length)
    {
        const uint start = 0x2040000;
        byte[] data = Data(length, length);

        var packets = FlashProtocol.BuildFlashPackets(data, start, End(start, length)).ToList();

        int expectedCount = (length + 0xFD - 1) / 0xFD;
        Assert.Equal(expectedCount, packets.Count);

        for (int i = 0; i < packets.Count; i++)
        {
            FlashPacket p = packets[i];
            int expectedLen = i < packets.Count - 1 ? 0xFD : (length % 0xFD == 0 ? 0xFD : length % 0xFD);
            uint expectedAddr = start + (uint)(i * 0xFD);

            Assert.Equal(expectedLen, p.Length);
            Assert.Equal(expectedAddr, p.Address);
            Assert.Equal(21 + expectedLen + 1, p.Data.Length);
            Assert.Equal(1, p.Data[0]);
            Assert.Equal((byte)expectedLen, p.Data[13]);
            Assert.Equal(expectedAddr, ReadLE32(p.Data, 17));
            Assert.Equal(3, p.Data[^1]);
            for (int h = 1; h < 21; h++)
                if (h != 13 && !(h >= 17 && h <= 20))
                    Assert.True(p.Data[h] == 0, $"header byte {h} should be zero");
        }
    }

    // Item 71
    [Theory]
    [InlineData(0x2040000u, FlashLayout.ParameterLength)]
    [InlineData(0x2060000u, FlashLayout.ProgramLength)]
    [InlineData(0u, FlashLayout.MpcLength)]
    public void FlashPackets_JoinedPayloads_EqualInputExactly(uint start, int length)
    {
        byte[] data = Data(length, 71);

        var packets = FlashProtocol.BuildFlashPackets(data, start, End(start, length)).ToList();
        byte[] joined = packets.SelectMany(p => p.Data.Skip(21).Take(p.Length)).ToArray();

        Assert.Equal(data, joined);
        // no gaps or overlaps: each packet starts where the previous one ended
        for (int i = 1; i < packets.Count; i++)
            Assert.Equal(packets[i - 1].Address + (uint)packets[i - 1].Length, packets[i].Address);
        Assert.Equal(start, packets[0].Address);
        Assert.Equal(End(start, length), packets[^1].Address + (uint)packets[^1].Length - 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0xFC)]
    [InlineData(0xFD)]
    [InlineData(0xFE)]
    [InlineData(0xFD * 7)]
    [InlineData(0xFD * 7 + 1)]
    [InlineData(0x1D000)]
    [InlineData(0x9FF40)]
    public void FlashPackets_AreIdenticalToTheOriginalLoop(int length)
    {
        const uint start = 0x2060000;
        byte[] data = Data(length, 72);

        var expected = OriginalFlashLoop(data, start, End(start, length));
        var actual = FlashProtocol.BuildFlashPackets(data, start, End(start, length)).Select(p => p.Data).ToList();

        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
            Assert.True(expected[i].SequenceEqual(actual[i]), $"packet {i} differs from the original implementation");
    }

    // Item 72
    [Fact]
    public void FlashPackets_ExactlyDivisibleBlock_HasNoEmptyTrailingPacket()
    {
        const uint start = 0x2040000;
        int length = 0xFD * 5;
        var packets = FlashProtocol.BuildFlashPackets(Data(length), start, End(start, length)).ToList();
        Assert.Equal(5, packets.Count);
        Assert.All(packets, p => Assert.Equal(0xFD, p.Length));
    }

    [Fact]
    public void FlashProgress_SingleByteBlock_DoesNotDivideByZero()
    {
        // blockEnd == blockStart used to throw DivideByZeroException
        Assert.Equal(100u, FlashProtocol.FlashProgress(0x2040001, 0x2040000, 0x2040000));
    }

    [Fact]
    public void FlashProgress_IsMonotonic_AndNeverExceeds100()
    {
        const uint start = 0x2060000;
        int length = FlashLayout.ProgramLength;
        uint end = End(start, length);
        uint last = 0;
        foreach (var p in FlashProtocol.BuildFlashPackets(Data(length), start, end))
        {
            uint progress = FlashProtocol.FlashProgress(p.Address + (uint)p.Length, start, end);
            Assert.InRange(progress, last, 100u);
            last = progress;
        }
        Assert.True(last >= 99, $"final progress was {last}");
    }

    // ---- Item 73: read chunking ----

    [Theory]
    [InlineData("ROMX", FlashLayout.ParameterReadStart, FlashLayout.ParameterReadEnd)]
    [InlineData("ROMX", FlashLayout.ExternalReadStart, FlashLayout.ExternalReadEnd)]
    [InlineData("LAR", FlashLayout.MpcReadStart, FlashLayout.MpcReadEnd)]
    public void ReadChunks_Cover_ExactlyTheRange(string segment, uint start, uint end)
    {
        var chunks = FlashProtocol.PlanReadChunks(start, end).ToList();
        uint total = end - start + 1;

        Assert.Equal(total, (uint)chunks.Sum(c => (long)c.Length));
        Assert.Equal((int)((total + 253) / 254), chunks.Count);
        Assert.Equal(start, chunks[0].Start);
        Assert.StartsWith(segment + ";" + start + ";", FlashProtocol.BuildReadArgument(segment, chunks[0].Start, chunks[0].Length));
        for (int i = 0; i < chunks.Count - 1; i++)
            Assert.Equal(254u, chunks[i].Length);
        uint lastLen = total % 254 == 0 ? 254 : total % 254;
        Assert.Equal(lastLen, chunks[^1].Length);
        for (int i = 1; i < chunks.Count; i++)
            Assert.Equal(chunks[i - 1].Start + chunks[i - 1].Length, chunks[i].Start);
        Assert.Equal(end, chunks[^1].Start + chunks[^1].Length - 1);
    }

    [Fact]
    public void ReadArgument_Format_IsSegmentStartLength_InDecimal()
    {
        Assert.Equal("ROMX;262144;254", FlashProtocol.BuildReadArgument("ROMX", 0x40000, 254));
        Assert.Equal("LAR;0;166", FlashProtocol.BuildReadArgument("LAR", 0, 166));

        var first = FlashProtocol.PlanReadChunks(FlashLayout.ParameterReadStart, FlashLayout.ParameterReadEnd).First();
        Assert.Equal("ROMX;262144;254", FlashProtocol.BuildReadArgument(FlashLayout.ExternalSegment, first.Start, first.Length));
    }

    [Fact]
    public void ReadChunkAttempts_RetriesButIsBounded()
    {
        Assert.Equal(5, FlashProtocol.ReadChunkAttempts);
    }

    [Fact]
    public void ReadChunks_SingleByteRange_IsOneChunk()
    {
        Assert.Equal(new[] { (5u, 1u) }, FlashProtocol.PlanReadChunks(5, 5).ToArray());
    }

    // ---- Item 74: constants ----

    [Fact]
    public void FlashAndEraseConstants_AreUnchanged()
    {
        // Tune / parameters
        Assert.Equal(0x2040000u, FlashLayout.ParameterEraseStart);
        Assert.Equal(0x20000u, FlashLayout.ParameterEraseBlock);
        Assert.Equal(0x2040000u, FlashLayout.ParameterFlashStart);
        Assert.Equal(0x205CFFFu, FlashLayout.ParameterFlashEnd);
        Assert.Equal(0x1D000, FlashLayout.ParameterLength);
        Assert.Equal(0x1D000u, FlashLayout.ParameterFlashEnd - FlashLayout.ParameterFlashStart + 1);

        // Program (external)
        Assert.Equal(0x2060000u, FlashLayout.ProgramEraseStart);
        Assert.Equal(0xA0000u, FlashLayout.ProgramEraseBlock);
        Assert.Equal(0x2060000u, FlashLayout.ProgramFlashStart);
        Assert.Equal(0x20FFF3Fu, FlashLayout.ProgramFlashEnd);
        Assert.Equal(0x60000, FlashLayout.ProgramOffsetInFile);
        Assert.Equal(0x9FF40, FlashLayout.ProgramLength);
        Assert.Equal((uint)FlashLayout.ProgramLength, FlashLayout.ProgramFlashEnd - FlashLayout.ProgramFlashStart + 1);

        // Program (MPC)
        Assert.Equal(0u, FlashLayout.MpcFlashStart);
        Assert.Equal(0x6FFFFu, FlashLayout.MpcFlashEnd);
        Assert.Equal((uint)FlashLayout.MpcLength, FlashLayout.MpcFlashEnd - FlashLayout.MpcFlashStart + 1);
    }

    [Fact]
    public void ReadConstants_AreUnchanged()
    {
        Assert.Equal("ROMX", FlashLayout.ExternalSegment);
        Assert.Equal("LAR", FlashLayout.MpcSegment);
        Assert.Equal(0x40000u, FlashLayout.ParameterReadStart);
        Assert.Equal(0x5CFFFu, FlashLayout.ParameterReadEnd);
        Assert.Equal(0x00000u, FlashLayout.ExternalReadStart);
        Assert.Equal(0xFFFFFu, FlashLayout.ExternalReadEnd);
        Assert.Equal(0x00000u, FlashLayout.MpcReadStart);
        Assert.Equal(0x6FFFFu, FlashLayout.MpcReadEnd);
        Assert.Equal(0x40000, FlashLayout.ParameterOffsetInFullFlash);
    }

    [Fact]
    public void FileSizeConstants_AreUnchanged()
    {
        Assert.Equal(0x1D000, FlashLayout.TuneMinLength);
        Assert.Equal(0x20000, FlashLayout.TuneMaxLength);
        Assert.Equal(0x100000, FlashLayout.FullFlashLength);
        Assert.Equal(0x70000, FlashLayout.MpcLength);
    }

    [Fact]
    public void ProgramSlice_FitsInsideTheExternalFlashImage_AndMatchesTheFlashRange()
    {
        Assert.True(FlashLayout.ProgramOffsetInFile + FlashLayout.ProgramLength <= FlashLayout.FullFlashLength);
        // external flash is mapped at 0x2000000 in the DME: file offset 0x60000 <-> 0x2060000
        Assert.Equal(FlashLayout.ProgramFlashStart - 0x2000000, (uint)FlashLayout.ProgramOffsetInFile);
        Assert.Equal(FlashLayout.ParameterFlashStart - 0x2000000, (uint)FlashLayout.ParameterOffsetInFullFlash);
    }
}
