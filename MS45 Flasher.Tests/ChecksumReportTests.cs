using System.Text;
using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 14: ROM test sum and the offline Validate / Fix checksums report (ChecksumReport).</summary>
public class RomTestSumTests
{
    private static readonly Checksums_Signatures Cs = new();

    [Fact]
    public void ZeroWindow_GivesTheSeed()
    {
        Assert.Equal(0x0123456789ABCDEFUL, Checksums_Signatures.ComputeRomTestSum(SyntheticImage.ZeroTune()));
    }

    [Fact]
    public void SumsBigEndianWords_WithCarryIntoTheHighWord()
    {
        byte[] t = SyntheticImage.ZeroTune();
        for (int o = 0x240; o < 0x7C8; o += 4)
            SyntheticImage.WriteBE32(t, o, 0xFFFFFFFF);
        int words = (0x7C8 - 0x240) / 4;
        ulong expected = 0x0123456789ABCDEFUL + (ulong)words * 0xFFFFFFFFUL;

        Assert.Equal(expected, Checksums_Signatures.ComputeRomTestSum(t));
    }

    [Fact]
    public void BytesOutsideTheWindow_AreIgnored()
    {
        byte[] t = SyntheticImage.ZeroTune();
        t[0x23F] = 0xFF;
        t[0x7C8] = 0xFF;
        Assert.Equal(0x0123456789ABCDEFUL, Checksums_Signatures.ComputeRomTestSum(t));
    }

    [Fact]
    public void Correct_WritesBigEndianAtTheVersionsOffset_AndNothingElse()
    {
        byte[] t = ChecksumImages.Tune("0044560BO00S", correct: false);
        byte[] before = (byte[])t.Clone();

        Cs.CorrectRomTestSum(t);

        ulong sum = Checksums_Signatures.ComputeRomTestSum(t);
        Assert.Equal((uint)(sum >> 32), SyntheticImage.ReadBE32(t, 0x5820));
        Assert.Equal((uint)sum, SyntheticImage.ReadBE32(t, 0x5824));
        for (int i = 0; i < t.Length; i++)
            if (i < 0x5820 || i >= 0x5828)
                Assert.True(before[i] == t[i], $"byte 0x{i:X} changed");
    }

    [Fact]
    public void Correct_UnknownVersion_LeavesTheImageUnchanged()
    {
        byte[] t = ChecksumImages.Tune("0044560BG20S", correct: false);
        byte[] before = (byte[])t.Clone();
        Cs.CorrectRomTestSum(t);
        Assert.Equal(before, t);
        Assert.Null(Checksums_Signatures.RomTestSumOffset(t));
    }

    [Fact]
    public void OffsetTable_IsPinned()
    {
        // Changing an offset writes 8 bytes somewhere else in a tune: it must be a deliberate test edit
        var expected = new Dictionary<string, int>
        {
            ["0044560BL00S"] = 0x587C, ["0044560BL30S"] = 0x589C, ["0044560BM00S"] = 0x5780, ["0044560BN00S"] = 0x57AC,
            ["0044560BO00S"] = 0x5820, ["0044570LM00S"] = 0x5714, ["0044570LN00S"] = 0x5740, ["0044570LO00S"] = 0x57DC,
        };
        Assert.Equal(expected.OrderBy(k => k.Key), Checksums_Signatures.RomTestSumOffsets.OrderBy(k => k.Key));
    }

    [SkippableFact]
    public void Golden_EveryTableEntry_IsBackedByAStockFileWithAValidSum_AndCorrectionLeavesStockUnchanged()
    {
        var tunes = ChecksumImages.StockTunes();
        Skip.If(tunes.Count == 0, "No tune images in Resources/ (run Resources/fetch_stock_roms.py).");

        var seen = new HashSet<string>();
        foreach (var (name, tune) in tunes)
        {
            int? offset = Checksums_Signatures.RomTestSumOffset(tune);
            if (offset == null)
                continue;
            Assert.True(Checksums_Signatures.ReadRomTestSum(tune, offset.Value) == Checksums_Signatures.ComputeRomTestSum(tune),
                $"{name}: stored ROM test sum doesn't match");
            byte[] copy = (byte[])tune.Clone();
            Assert.True(tune.SequenceEqual(Cs.CorrectRomTestSum(copy)), $"{name}: correction changed a stock file");
            seen.Add(Checksums_Signatures.SoftwareVersion(tune));
        }
        Skip.If(seen.Count == 0, "No stock tune of a version in the table.");
        Assert.Equal(Checksums_Signatures.RomTestSumOffsets.Keys.OrderBy(k => k), seen.OrderBy(k => k));
    }
}

public class ChecksumReportTests
{
    private static readonly Checksums_Signatures Cs = new();

    private static CheckStatus Status(ChecksumResult r, string name) => r.Checks.Single(c => c.Name == name).Status;
    private const string Rom = "ROM test sum", Crc = "Tune checksum (data CRC)", Sig = "Tune signature";
    private const string P1 = "Program checksum 1", P2 = "Program checksum 2", PSig = "Program signature";

    // ---- tune files ----

    [Fact]
    public void ValidTune_AllOk()
    {
        ChecksumResult r = ChecksumReport.Validate(ChecksumImages.Tune("0044560BN00S"));
        Assert.True(r.AllOk, r.Format());
        Assert.Equal(new[] { Rom, Crc, Sig }, r.Checks.Select(c => c.Name));
        Assert.All(r.Checks, c => Assert.Equal(CheckStatus.Ok, c.Status));
    }

    [Fact]
    public void EditOutsideRomWindow_FailsCrcAndSignature_NotRomSum()
    {
        byte[] t = ChecksumImages.Tune("0044560BN00S");
        t[0x4100] ^= 0xFF;

        ChecksumResult r = ChecksumReport.Validate(t);

        Assert.False(r.AllOk);
        Assert.Equal(CheckStatus.Ok, Status(r, Rom));
        Assert.Equal(CheckStatus.Failed, Status(r, Crc));
        Assert.Equal(CheckStatus.Failed, Status(r, Sig));
    }

    [Fact]
    public void EditInRomWindow_FailsAllThree()
    {
        byte[] t = ChecksumImages.Tune("0044560BN00S");
        t[0x300] ^= 0x01;

        ChecksumResult r = ChecksumReport.Validate(t);

        Assert.Equal(CheckStatus.Failed, Status(r, Rom));
        Assert.Equal(CheckStatus.Failed, Status(r, Crc));
        Assert.Equal(CheckStatus.Failed, Status(r, Sig));
    }

    [Theory]
    [InlineData(0x300)]   // in the ROM window
    [InlineData(0x4100)]  // elsewhere in the CRC and signature segments
    public void Fix_MakesEverythingOk_AndChangesOnlyTheEditAndTheChecksumFields(int editAt)
    {
        byte[] stock = ChecksumImages.Tune("0044560BN00S");
        byte[] edited = (byte[])stock.Clone();
        edited[editAt] ^= 0x5A;
        byte[] input = (byte[])edited.Clone();

        ChecksumResult r = ChecksumReport.Fix(edited);

        Assert.NotNull(r.Fixed);
        Assert.Equal(input, edited);                         // input untouched
        Assert.True(ChecksumReport.Validate(r.Fixed).AllOk);
        var fields = new[] { (0x57AC, 8), (0x100, 4), (0x174, 0x40) };
        for (int i = 0; i < stock.Length; i++)
        {
            bool inField = i == editAt || fields.Any(f => i >= f.Item1 && i < f.Item1 + f.Item2);
            if (!inField)
                Assert.True(stock[i] == r.Fixed[i], $"byte 0x{i:X} changed");
        }
        Assert.Contains(r.Fixes, f => f.Changed && f.Name == Crc);
        Assert.Contains(r.Fixes, f => f.Changed && f.Name == Sig);
        Assert.Equal(editAt < 0x7C8, r.Fixes.Single(f => f.Name == Rom).Changed);
    }

    [Fact]
    public void Fix_IsIdempotent()
    {
        byte[] t = ChecksumImages.Tune("0044570LO00S");
        t[0x300] ^= 0x01;
        byte[] once = ChecksumReport.Fix(t).Fixed;
        ChecksumResult twice = ChecksumReport.Fix(once);
        Assert.Equal(once, twice.Fixed);
        Assert.DoesNotContain(twice.Fixes, f => f.Changed);
    }

    [Fact]
    public void UnknownVersion_RomSumNotChecked_AndNeverWritten()
    {
        byte[] t = ChecksumImages.Tune("0044560BG20S");
        t[0x300] ^= 0x01;
        byte[] romBefore = t.Skip(0x57AC).Take(8).ToArray();

        Assert.Equal(CheckStatus.NotChecked, Status(ChecksumReport.Validate(t), Rom));
        ChecksumResult r = ChecksumReport.Fix(t);
        Assert.NotNull(r.Fixed);
        Assert.Equal(romBefore, r.Fixed.Skip(0x57AC).Take(8).ToArray());
        Assert.DoesNotContain(r.Fixes, f => f.Name == Rom);
        Assert.True(ChecksumReport.Validate(r.Fixed).AllOk);
    }

    [Fact]
    public void RomSumLocationNotHoldingASum_FailsAndFixRefuses()
    {
        byte[] t = ChecksumImages.Tune("0044560BN00S");
        SyntheticImage.WriteBE32(t, 0x57AC, 0xDEADBEEF);   // e.g. a different layout under a known version string

        Assert.Equal(CheckStatus.Failed, Status(ChecksumReport.Validate(t), Rom));
        ChecksumResult r = ChecksumReport.Fix(t);
        Assert.Null(r.Fixed);
        Assert.Contains("ROM test sum", r.Error);
    }

    [Fact]
    public void InvalidLayout_FailsAndFixRefuses()
    {
        byte[] t = ChecksumImages.Tune("0044560BN00S");
        SyntheticImage.WriteBE32(t, 0x104, 2);

        ChecksumResult v = ChecksumReport.Validate(t);
        Assert.Equal(CheckStatus.Failed, Status(v, "Tune layout"));
        ChecksumResult r = ChecksumReport.Fix(t);
        Assert.Null(r.Fixed);
        Assert.Contains("tune layout invalid", r.Error);
    }

    [Theory]
    [InlineData(0x1CFFF)]
    [InlineData(0x20001)]
    [InlineData(0x70000)]
    public void WrongSize_IsAnError(int length)
    {
        ChecksumResult r = ChecksumReport.Validate(new byte[length]);
        Assert.False(r.AllOk);
        Assert.NotNull(r.Error);
    }

    [Fact]
    public void LargerTuneFile_OnlyTheFlashedPartIsChecked_TheRestIsKept()
    {
        byte[] t = ChecksumImages.Tune("0044560BN00S");
        byte[] big = new byte[0x20000];
        t.CopyTo(big, 0);
        big[0x1F000] = 0x77;
        big[0x4100] ^= 0xFF;

        ChecksumResult r = ChecksumReport.Fix(big);

        Assert.Equal(0x20000, r.Fixed.Length);
        Assert.Equal(0x77, r.Fixed[0x1F000]);
        Assert.True(ChecksumReport.Validate(r.Fixed).AllOk);
    }

    // ---- full flash + MPC ----

    [Fact]
    public void ValidFullFlashAndMpc_AllOk()
    {
        var (flash, mpc) = ChecksumImages.Program("0044560BO00S");
        ChecksumResult r = ChecksumReport.Validate(flash, mpc);
        Assert.True(r.AllOk, r.Format());
        Assert.Equal(new[] { Rom, Crc, Sig, P1, P2, PSig }, r.Checks.Select(c => c.Name));
    }

    [Fact]
    public void FullFlashWithoutMpc_ProgramChecksNotChecked()
    {
        var (flash, _) = ChecksumImages.Program("0044560BO00S");
        ChecksumResult r = ChecksumReport.Validate(flash);
        Assert.True(r.AllOk);
        Assert.Equal(CheckStatus.NotChecked, Status(r, P1));
        Assert.Equal(CheckStatus.NotChecked, Status(r, P2));
        Assert.Equal(CheckStatus.NotChecked, Status(r, PSig));
    }

    [Fact]
    public void TuneEditInFullFlash_FixesTheSameBytesAsATuneFile()
    {
        var (flash, mpc) = ChecksumImages.Program("0044560BO00S");
        flash[0x40000 + 0x300] ^= 0x10;
        byte[] tuneOnly = flash.Skip(0x40000).Take(0x1D000).ToArray();

        ChecksumResult full = ChecksumReport.Fix(flash, mpc);
        ChecksumResult tune = ChecksumReport.Fix(tuneOnly);

        Assert.Equal(tune.Fixed, full.Fixed.Skip(0x40000).Take(0x1D000).ToArray());
        Assert.Equal(0x40000 + 0x100, full.Fixes.Single(f => f.Name == Crc).Offset);
        Assert.DoesNotContain(full.Fixes, f => f.Changed && f.Name.StartsWith("Program"));
        Assert.True(ChecksumReport.Validate(full.Fixed, mpc).AllOk);
    }

    [Fact]
    public void ProgramEdit_FailsChecksum1AndSignature_FixRestores_MpcUntouched()
    {
        var (flash, mpc) = ChecksumImages.Program("0044560BO00S");
        byte[] good = (byte[])flash.Clone();
        byte[] mpcBefore = (byte[])mpc.Clone();
        flash[0x60400] ^= 0xFF;   // in the external checksum segment and signature segment

        ChecksumResult v = ChecksumReport.Validate(flash, mpc);
        Assert.Equal(CheckStatus.Failed, Status(v, P1));
        Assert.Equal(CheckStatus.Failed, Status(v, P2));
        Assert.Equal(CheckStatus.Failed, Status(v, PSig));
        Assert.Equal(CheckStatus.Ok, Status(v, Crc));

        ChecksumResult r = ChecksumReport.Fix(flash, mpc);
        Assert.True(ChecksumReport.Validate(r.Fixed, mpc).AllOk);
        Assert.Equal(mpcBefore, mpc);
        for (int i = 0; i < good.Length; i++)
        {
            bool inField = i == 0x60400 || (i >= 0x60000 && i < 0x60004) || (i >= 0x60340 && i < 0x60344) || (i >= 0x60074 && i < 0x600B4);
            if (!inField)
                Assert.True(good[i] == r.Fixed[i], $"byte 0x{i:X} changed");
        }
    }

    [Fact]
    public void Results_AreSplitIntoTuneAndProgram()
    {
        var (flash, mpc) = ChecksumImages.Program("0044560BO00S");
        flash[0x60400] ^= 0xFF;
        ChecksumResult r = ChecksumReport.Validate(flash, mpc);
        Assert.True(r.TuneOk);
        Assert.False(r.ProgramOk);
    }

    [Fact]
    public void WrongMpcSize_IsAnError()
    {
        var (flash, _) = ChecksumImages.Program("0044560BO00S");
        Assert.NotNull(ChecksumReport.Validate(flash, new byte[0x1000]).Error);
    }

    // ---- files ----

    [Fact]
    public void FixToFile_WritesTheFixedFile_RechecksIt_AndLeavesTheInput()
    {
        string dir = Directory.CreateTempSubdirectory("ms45-checksum-").FullName;
        try
        {
            byte[] t = ChecksumImages.Tune("0044560BN00S");
            t[0x300] ^= 0x01;
            string input = Path.Combine(dir, "tune.bin");
            File.WriteAllBytes(input, t);
            string output = ChecksumReport.FixedPath(input);
            Assert.Equal(Path.Combine(dir, "tune_fixed.bin"), output);

            var (fix, recheck) = ChecksumReport.FixToFile(input, output);

            Assert.Equal(t, File.ReadAllBytes(input));
            Assert.Equal(fix.Fixed, File.ReadAllBytes(output));
            Assert.True(recheck.AllOk, recheck.Format());
            Assert.False(File.Exists(output + ".tmp"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void FixToFile_RefusesToOverwriteTheInput()
    {
        string dir = Directory.CreateTempSubdirectory("ms45-checksum-").FullName;
        try
        {
            string input = Path.Combine(dir, "tune.bin");
            byte[] t = ChecksumImages.Tune("0044560BN00S");
            t[0x300] ^= 0x01;
            File.WriteAllBytes(input, t);

            Assert.Throws<ArgumentException>(() => ChecksumReport.FixToFile(input, input));
            Assert.Equal(t, File.ReadAllBytes(input));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void FixToFile_RefusedFix_WritesNothing()
    {
        string dir = Directory.CreateTempSubdirectory("ms45-checksum-").FullName;
        try
        {
            string input = Path.Combine(dir, "tune.bin");
            byte[] t = ChecksumImages.Tune("0044560BN00S");
            SyntheticImage.WriteBE32(t, 0x104, 2);
            File.WriteAllBytes(input, t);
            string output = Path.Combine(dir, "out.bin");

            var (fix, recheck) = ChecksumReport.FixToFile(input, output);

            Assert.Null(fix.Fixed);
            Assert.Null(recheck);
            Assert.False(File.Exists(output));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---- golden ----

    [SkippableFact]
    public void Golden_EveryStockTuneImage_ValidatesWithoutFailures()
    {
        var tunes = ChecksumImages.StockTunes();
        Skip.If(tunes.Count == 0, "No tune images in Resources/ (run Resources/fetch_stock_roms.py).");
        foreach (var (name, tune) in tunes)
        {
            ChecksumResult r = ChecksumReport.Validate(tune);
            Assert.True(r.AllOk, $"{name}:\n{r.Format()}");
            Assert.Equal(Checksums_Signatures.RomTestSumOffset(tune) == null ? CheckStatus.NotChecked : CheckStatus.Ok, Status(r, Rom));
        }
    }

    [SkippableFact]
    public void Golden_EveryMatchedFlashMpcPair_ValidatesAllOk_AndFixChangesNothing()
    {
        var bins = ChecksumImages.AllBins().ToList();
        var flashes = bins.Where(f => FileRules.IsValidFullFlashLength(f.data.Length)).ToList();
        var mpcs = bins.Where(f => FileRules.IsValidMpcLength(f.data.Length)).ToList();
        int pairs = 0;
        foreach (var f in flashes)
            foreach (var m in mpcs.Where(m => ImageChecks.VerifyFlashMPCMatch(f.data, m.data)))
            {
                pairs++;
                ChecksumResult r = ChecksumReport.Validate(f.data, m.data);
                Assert.True(r.AllOk, $"{f.name} + {m.name}:\n{r.Format()}");
                Assert.Equal(CheckStatus.Ok, Status(r, PSig));
                ChecksumResult fix = ChecksumReport.Fix(f.data, m.data);
                Assert.True(f.data.SequenceEqual(fix.Fixed), $"{f.name}: Fix changed a stock file");
            }
        Skip.If(pairs == 0, "No matched full flash + MPC pair in Resources/ (run Resources/fetch_stock_roms.py).");
    }
}

/// <summary>Synthetic images with valid checksums and signatures, and the stock files from Resources/.</summary>
internal static class ChecksumImages
{
    private static readonly Checksums_Signatures Cs = new();

    /// <summary>SyntheticImage.ValidTune with a software version at 0x10 and, when correct, a valid ROM sum, CRC and signature.</summary>
    public static byte[] Tune(string version, bool correct = true, int seed = 1)
    {
        byte[] t = SyntheticImage.ValidTune(seed);
        Encoding.ASCII.GetBytes(version).CopyTo(t, 0x10);
        if (correct)
            Cs.SignMS45Parameters(Cs.CorrectParameterChecksums(Cs.CorrectRomTestSum(t)));
        return t;
    }

    /// <summary>A full flash (with Tune(version) at 0x40000) and a paired MPC, all checksums and signatures valid.</summary>
    public static (byte[] flash, byte[] mpc) Program(string version)
    {
        var (flash, mpc) = SyntheticImage.ValidProgram();
        Tune(version).CopyTo(flash, 0x40000);
        Encoding.ASCII.GetBytes("0000001500").CopyTo(flash, 0x60310);
        Encoding.ASCII.GetBytes("0000001000").CopyTo(mpc, 0x100);
        Cs.SignMS45Program(Cs.CorrectProgramChecksums(flash, mpc), mpc);
        return (flash, mpc);
    }

    public static IEnumerable<(string name, byte[] data)> AllBins()
    {
        if (!Directory.Exists(TestData.Directory)) yield break;
        foreach (string path in Directory.EnumerateFiles(TestData.Directory, "*.bin", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
            yield return (Path.GetRelativePath(TestData.Directory, path), File.ReadAllBytes(path));
    }

    /// <summary>Tune files, plus the 0x40000 slice of full flashes (0x1D000 bytes each).</summary>
    public static List<(string name, byte[] tune)> StockTunes() =>
        AllBins().SelectMany(f =>
            FileRules.IsValidTuneLength(f.data.Length) ? new[] { (f.name, f.data.Take(FlashLayout.ParameterLength).ToArray()) }
            : FileRules.IsValidFullFlashLength(f.data.Length) ? new[] { (f.name + " [slice 0x40000]", FileRules.SelectTuneImage(f.data, true)) }
            : Array.Empty<(string, byte[])>()).ToList();
}
