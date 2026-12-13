using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>Phase 13: regression tests for TODO-bugs.md (bugs #1, #2 and #3).</summary>
public class Bug1_ParameterChecksumTests
{
    private static readonly Checksums_Signatures Cs = new();
    private const uint CsBase = SyntheticImage.ParamChecksumBase;

    // Item 80
    [Theory]
    [InlineData(2u)]
    [InlineData(3u)]
    [InlineData(16u)]
    public void ChecksumTableWithMoreThanOneSegment_IsRejected(uint count)
    {
        byte[] t = SyntheticImage.ValidTune();
        // The synthetic case that confirmed the bug: 0xFFE40200-0xFFE40FFF and 0xFFE41000-0xFFE41FFF
        SyntheticImage.SetParameterChecksumTable(t, 0xFFFFFFFF, (CsBase + 0x200, CsBase + 0xFFF), (CsBase + 0x1000, CsBase + 0x1FFF));
        SyntheticImage.WriteBE32(t, 0x104, count);

        string? error = Cs.ValidateParameterLayout(t, SyntheticImage.TuneLength);

        Assert.NotNull(error);
        Assert.Contains("unsupported checksum segment count", error);
        Assert.Contains("(" + count + ", expected 1)", error);
    }

    [Fact]
    public void TheConfirmedBug_TwoSegmentsUseSegment1StartAsInitialValue_IsStillTrueOfTheChecksumCode_ButValidationBlocksIt()
    {
        byte[] t = SyntheticImage.ValidTune();
        SyntheticImage.SetParameterChecksumTable(t, 0xFFFFFFFF, (CsBase + 0x200, CsBase + 0xFFF), (CsBase + 0x1000, CsBase + 0x1FFF));

        Assert.NotNull(Cs.ValidateParameterLayout(t, SyntheticImage.TuneLength)); // blocked before anything is erased

        // Characterises the underlying behaviour that makes validation necessary: the initial value comes from 0x110,
        // which is segment 1's start address (0xFFE41000) here.
        Cs.CorrectParameterChecksums(t);
        uint expected = Cs.Crc32(t[0x1000..0x2000], Cs.Crc32(t[0x200..0x1000], 0xFFE41000));
        Assert.Equal(expected, SyntheticImage.ReadBE32(t, 0x100));
    }

    // ---- Golden helpers: every .bin under Resources/ (the pazi88 stock ROMs plus our own dumps) ----

    private static IEnumerable<(string name, byte[] data)> AllBins()
    {
        if (!Directory.Exists(TestData.Directory)) yield break;
        foreach (string path in Directory.EnumerateFiles(TestData.Directory, "*.bin", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
            yield return (Path.GetRelativePath(TestData.Directory, path), File.ReadAllBytes(path));
    }

    /// <summary>Tune images: files of tune length, plus the 0x40000 slice of full flashes.</summary>
    private static List<(string name, byte[] tune)> TuneImages() =>
        AllBins().SelectMany(f =>
            FileRules.IsValidTuneLength(f.data.Length) ? new[] { (f.name, f.data) }
            : FileRules.IsValidFullFlashLength(f.data.Length) ? new[] { (f.name + " [slice 0x40000]", FileRules.SelectTuneImage(f.data, true)) }
            : Array.Empty<(string, byte[])>()).ToList();

    // Item 81
    [SkippableFact]
    public void Golden_EveryStockTune_HasOneChecksumSegment_InitialAllOnes_AndIsAccepted()
    {
        var tunes = TuneImages();
        Skip.If(tunes.Count == 0, "No tune images in Resources/ (run Resources/fetch_stock_roms.py).");

        foreach (var (name, tune) in tunes)
        {
            Assert.True(SyntheticImage.ReadBE32(tune, 0x104) == 1, $"{name}: checksum segment count is not 1");
            Assert.True(SyntheticImage.ReadBE32(tune, 0x110) == 0xFFFFFFFF, $"{name}: initial value at 0x110 is not 0xFFFFFFFF");
            Assert.True(Cs.ValidateParameterLayout(tune, FlashLayout.ParameterLength) == null, $"{name}: rejected by ValidateParameterLayout");
        }
    }

    // Item 82 (tunes)
    [SkippableFact]
    public void Golden_EveryTuneImage_ReproducesStoredChecksumAndSignature()
    {
        var tunes = TuneImages();
        Skip.If(tunes.Count == 0, "No tune images in Resources/ (run Resources/fetch_stock_roms.py).");

        foreach (var (name, tune) in tunes)
        {
            byte[] image = tune.Take(FlashLayout.ParameterLength).ToArray();
            byte[] copy = (byte[])image.Clone();
            Array.Clear(copy, 0x100, 4);
            Array.Clear(copy, 0x174, 0x40);

            Cs.SignMS45Parameters(Cs.CorrectParameterChecksums(copy));

            Assert.True(image.SequenceEqual(copy), $"{name}: checksum/signature not reproduced");
        }
    }

    // Item 82 (flash + MPC pairs)
    [SkippableFact]
    public void Golden_EveryMatchedFlashMpcPair_ReproducesProgramChecksumsAndSignature()
    {
        var bins = AllBins().ToList();
        var flashes = bins.Where(f => FileRules.IsValidFullFlashLength(f.data.Length)).ToList();
        var mpcs = bins.Where(f => FileRules.IsValidMpcLength(f.data.Length)).ToList();
        Skip.If(flashes.Count == 0 || mpcs.Count == 0, "No full flash + MPC pair in Resources/ (run Resources/fetch_stock_roms.py).");

        int pairs = 0;
        foreach (var f in flashes)
            foreach (var m in mpcs.Where(m => ImageChecks.VerifyFlashMPCMatch(f.data, m.data)))
            {
                pairs++;
                byte[] flash = (byte[])f.data.Clone();
                byte[] mpc = (byte[])m.data.Clone();
                Array.Clear(flash, 0x60000, 4);
                Array.Clear(flash, 0x60340, 4);
                Array.Clear(flash, 0x60074, 0x40);

                Cs.SignMS45Program(Cs.CorrectProgramChecksums(flash, mpc), mpc);

                Assert.True(f.data.SequenceEqual(flash), $"{f.name} + {m.name}: program checksums/signature not reproduced");
            }
        Skip.If(pairs == 0, "No flash and MPC in Resources/ match each other (VerifyFlashMPCMatch).");
    }
}

public class SessionTests
{
    private const string HwA = "0044560", HwB = "0044570";
    private const string SwA = "0044560BM00S", SwB = "0044570BM00S";
    private const string SwA2 = "0044560BN00S"; // same variant as A, different software

    private static Func<string, Task<bool>> NoPromptExpected => q => throw new Xunit.Sdk.XunitException("unexpected prompt: " + q);
    private static Func<string, Task<bool>> Answer(bool yes, List<string>? asked = null) => q => { asked?.Add(q); return Task.FromResult(yes); };

    private static void Put(byte[] b, int offset, string ascii) => Buffer.BlockCopy(Encoding.ASCII.GetBytes(ascii), 0, b, offset, ascii.Length);

    private static readonly Checksums_Signatures Cs = new();

    // Correct ROM sum (when the version is known), data CRC and signature
    private static byte[] Signed(byte[] tune)
    {
        Cs.SignMS45Parameters(Cs.CorrectParameterChecksums(Cs.CorrectRomTestSum(tune)));
        return tune;
    }

    private static FlashSession Identified(string hw, string sw, string vin = "VIN1")
    {
        var s = new FlashSession();
        s.BeginIdent();
        s.CompleteIdent(vin, hw, sw, "BMW-FAST", true);
        return s;
    }

    private static byte[] TuneFor(string swRef)
    {
        byte[] t = SyntheticImage.ValidTune();
        Put(t, 0x10, swRef + "0QA1G"); // the full 17-character field
        return Signed(t);
    }

    private static (byte[] flash, byte[] mpc) ProgramFor(string hwRef, int mpcNumber = 1000000000, string swRef = SwA)
    {
        var (flash, mpc) = SyntheticImage.ValidProgram();
        TuneFor(swRef).CopyTo(flash, 0x40000); // the tune inside the full binary
        Put(flash, 0x6031C, hwRef + "BMxxx");
        Put(flash, 0x60310, (mpcNumber + 500).ToString("D10"));
        Put(mpc, 0x100, mpcNumber.ToString("D10"));
        Cs.SignMS45Program(Cs.CorrectProgramChecksums(flash, mpc), mpc);
        return (flash, mpc);
    }

    private static void AssertEverythingDisabled(FlashSession s)
    {
        Assert.False(s.CanRead);
        Assert.False(s.CanLoad);
        Assert.False(s.CanFlashTune);
        Assert.False(s.CanFlashProgram);
    }

    // ---- Bug #2 ----

    // Item 83
    [Fact]
    public async Task IdentifyingADifferentDme_DropsTheLoadedTune_AndItNeedsTheWarningAgain()
    {
        var s = Identified(HwA, SwA);
        var result = await s.LoadFlashFile("file.bin", TuneFor(SwA), fullBin: false, NoPromptExpected);
        Assert.Equal(LoadOutcome.Loaded, result.Outcome);
        Assert.True(s.CanFlashTune);
        Assert.True(s.FilesMatchCurrentIdentity());

        s.BeginIdent();
        IdentOutcome outcome = s.CompleteIdent("VIN2", HwA, SwB, "BMW-FAST", true); // DME B: different SW ref

        Assert.Equal(IdentOutcome.IdentifiedFilesCleared, outcome);
        Assert.Null(s.OpenedFlash);
        Assert.False(s.CanFlashTune);
        Assert.False(s.FilesMatchCurrentIdentity());

        // Loading A's tune again now reports a mismatch against B and asks first
        var asked = new List<string>();
        await s.LoadFlashFile("file.bin", TuneFor(SwA), fullBin: false, Answer(true, asked));
        Assert.Equal(new[] { FlashSession.TuneMismatchPrompt }, asked);
    }

    // Item 84
    [Fact]
    public async Task IdentifyingADifferentDme_DropsTheLoadedProgram_AndFullFlashCannotStart()
    {
        var s = Identified(HwA, SwA);
        var (flash, mpc) = ProgramFor(HwA);
        Assert.Equal(LoadOutcome.Loaded, (await s.LoadFlashFile("file.bin", flash, fullBin: true, NoPromptExpected)).Outcome);
        Assert.Equal(LoadOutcome.Loaded, (await s.LoadMpcFile("mpc.bin", mpc, NoPromptExpected)).Outcome);
        Assert.True(s.CanFlashProgram);
        Assert.True(s.FilesMatchCurrentIdentity());

        s.BeginIdent();
        IdentOutcome outcome = s.CompleteIdent("VIN2", HwB, SwB, "BMW-FAST", true); // DME B: different HW ref

        Assert.Equal(IdentOutcome.IdentifiedFilesCleared, outcome);
        Assert.Null(s.OpenedFlash);
        Assert.Null(s.OpenedMpc);
        Assert.False(s.CanFlashProgram);
        Assert.False(s.CanFlashTune);
        Assert.False(s.FilesMatchCurrentIdentity());
    }

    // Item 85: chosen behaviour -- identifying the same DME again keeps the files and the button states
    [Fact]
    public async Task IdentifyingTheSameDmeAgain_KeepsLoadedFilesAndFlashButtons()
    {
        var s = Identified(HwA, SwA);
        var (flash, mpc) = ProgramFor(HwA);
        await s.LoadFlashFile("file.bin", flash, fullBin: true, NoPromptExpected);
        await s.LoadMpcFile("mpc.bin", mpc, NoPromptExpected);

        s.BeginIdent();
        IdentOutcome outcome = s.CompleteIdent("VIN1", HwA, SwA, "BMW-FAST", true);

        Assert.Equal(IdentOutcome.Identified, outcome);
        Assert.Same(flash, s.OpenedFlash);
        Assert.Same(mpc, s.OpenedMpc);
        Assert.True(s.CanFlashTune);
        Assert.True(s.CanFlashProgram);
        Assert.True(s.CanRead);
        Assert.True(s.CanLoad);
        Assert.True(s.FilesMatchCurrentIdentity());
    }

    [Fact]
    public async Task IdentifyingTheSameDmeAgain_KeepsAFlashButtonThatWasOff()
    {
        var s = Identified(HwA, SwA);
        await s.LoadFlashFile("file.bin", TuneFor(SwA), fullBin: false, NoPromptExpected); // tune only: program stays off
        Assert.True(s.CanFlashTune);
        Assert.False(s.CanFlashProgram);

        s.BeginIdent();
        s.CompleteIdent("VIN1", HwA, SwA, "BMW-FAST", true);

        Assert.True(s.CanFlashTune);
        Assert.False(s.CanFlashProgram);
    }

    // Item 86 (session-level: MainWindow.FlashDME_Data / Flashfull call FilesMatchCurrentIdentity before any EDIABAS job)
    [Fact]
    public void FilesMatchCurrentIdentity_RequiresTheRecordedIdentityToEqualTheCurrentOne()
    {
        var s = Identified(HwA, SwA);
        Assert.False(s.FilesMatchCurrentIdentity()); // nothing recorded

        s.FilesCheckedFor = s.CurrentIdentity();
        Assert.True(s.FilesMatchCurrentIdentity());

        s.FilesCheckedFor = "VIN1|" + HwA + "|other";
        Assert.False(s.FilesMatchCurrentIdentity());
    }

    [Fact]
    public void FilesMatchCurrentIdentity_IsFalseWhenTheCurrentIdentityIsNull_EvenIfTheRecordedOneIsToo()
    {
        var s = new FlashSession(); // never identified
        Assert.Null(s.CurrentIdentity());
        Assert.Null(s.FilesCheckedFor);
        Assert.False(s.FilesMatchCurrentIdentity()); // null == null must not count as a match
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CurrentIdentity_IsNullForBlankHwRef(string? hw)
    {
        var s = new FlashSession { VIN = "VIN1", HwRef = hw, SwRef = "sw" };
        Assert.Null(s.CurrentIdentity());
    }

    [Fact]
    public void CurrentIdentity_IsVinHwSw_AndAllowsBlankSwRef()
    {
        Assert.Equal("VIN1|0044560|0044560BM00S", new FlashSession { VIN = "VIN1", HwRef = HwA, SwRef = SwA }.CurrentIdentity());
        Assert.Equal("VIN1|0044560|", new FlashSession { VIN = "VIN1", HwRef = HwA, SwRef = "" }.CurrentIdentity());
        Assert.Equal("|0044560|", new FlashSession { VIN = "", HwRef = HwA, SwRef = "" }.CurrentIdentity());
    }

    [Fact]
    public void GlobalCurrentIdentity_ForwardsToTheSharedSession()
    {
        var saved = Global.Session;
        try
        {
            Global.Session = Identified(HwB, SwB, "VIN9");
            Assert.Equal("VIN9|0044570|0044570BM00S", Global.CurrentIdentity());
            Assert.Equal("VIN9", Global.VIN);
            Assert.Equal(HwB, Global.HW_Ref);
        }
        finally { Global.Session = saved; }
    }

    // ---- Bug #3 ----

    // Item 89
    [Fact]
    public async Task SecondIdentWithBlankHwRef_DisablesEverything_ClearsIdentityAndFiles()
    {
        var s = Identified(HwA, SwA);
        await s.LoadFlashFile("file.bin", TuneFor(SwA), fullBin: false, NoPromptExpected);
        Assert.True(s.CanFlashTune);

        s.BeginIdent();
        AssertEverythingDisabled(s); // already off while the ident is running
        IdentOutcome outcome = s.CompleteIdent("VIN1", "", SwA, "BMW-FAST", true); // hardware_referenz_lesen failed

        Assert.Equal(IdentOutcome.Unsupported, outcome);
        AssertEverythingDisabled(s);
        Assert.Null(s.CurrentIdentity());
        Assert.Null(s.HwRef);
        Assert.Null(s.OpenedFlash);
        Assert.Null(s.OpenedMpc);
        Assert.Null(s.FilesCheckedFor);
    }

    [Fact]
    public async Task SecondIdentWithBlankSwRef_StillSucceeds_AndTheTuneMatchCheckWarns()
    {
        var s = Identified(HwA, SwA);

        s.BeginIdent();
        IdentOutcome outcome = s.CompleteIdent("VIN1", HwA, "", "BMW-FAST", true); // daten_referenz_lesen failed

        Assert.Equal(IdentOutcome.Identified, outcome); // recovery flashing stays possible
        Assert.True(s.CanRead);
        Assert.True(s.CanLoad);
        Assert.NotNull(s.CurrentIdentity());

        var asked = new List<string>();
        var result = await s.LoadFlashFile("file.bin", TuneFor(SwA), fullBin: false, Answer(true, asked));
        Assert.Equal(new[] { FlashSession.TuneMismatchPrompt }, asked); // mismatch reported
        Assert.Equal(LoadOutcome.Loaded, result.Outcome);              // and the user can confirm
        Assert.True(s.CanFlashTune);
    }

    // Item 90
    [Fact]
    public async Task SecondIdentThatFailsEarly_DisablesEverything_AndLeavesNoOldIdentity()
    {
        var s = Identified(HwA, SwA);
        await s.LoadFlashFile("file.bin", TuneFor(SwA), fullBin: false, NoPromptExpected);

        s.BeginIdent();
        IdentOutcome outcome = s.CompleteIdent("VINx", HwB, SwB, "BMW-FAST", complete: false); // DIAGNOSEPROTOKOLL_LESEN failed

        Assert.Equal(IdentOutcome.Failed, outcome);
        AssertEverythingDisabled(s);
        // none of the new values leak into the session, and the old ones are gone
        Assert.Null(s.VIN);
        Assert.Null(s.HwRef);
        Assert.Null(s.SwRef);
        Assert.Null(s.DiagProtocol);
        Assert.Null(s.CurrentIdentity());
        Assert.Null(s.OpenedFlash);
        Assert.False(s.FilesMatchCurrentIdentity());
    }

    // Item 91
    [Theory]
    [InlineData("0043210")] // not an MS45 reference
    [InlineData("0044550")]
    [InlineData("0044560 ")]
    [InlineData("0044560BM")]
    public void IdentOfUnsupportedHwRef_AfterASuccessfulMs451Ident_DisablesEverything(string hw)
    {
        var s = Identified(HwB, SwB);
        Assert.True(s.CanRead);

        s.BeginIdent();
        IdentOutcome outcome = s.CompleteIdent("VIN1", hw, "sw", "BMW-FAST", true);

        Assert.Equal(IdentOutcome.Unsupported, outcome);
        AssertEverythingDisabled(s);
        Assert.Null(s.CurrentIdentity());
    }

    [Theory]
    [InlineData(HwA, "MS45.0")]
    [InlineData(HwB, "MS45.1")]
    [InlineData("", "Unknown / Unsuppported")]
    [InlineData("0043210", "Unknown / Unsuppported")]
    public void DmeType(string hw, string expected) => Assert.Equal(expected, FlashSession.DmeType(hw));

    // ---- Load flow (extra coverage for the extracted logic) ----

    [Fact]
    public async Task LoadTune_InvalidLength_IsRejected_WithStatusMessage()
    {
        var s = Identified(HwA, SwA);
        var result = await s.LoadFlashFile("file.bin", new byte[0x1CFFF], fullBin: false, NoPromptExpected);
        Assert.Equal(LoadOutcome.InvalidLength, result.Outcome);
        Assert.Equal("Invalid tune file length", result.Message);
        Assert.Null(s.OpenedFlash);
        Assert.False(s.CanFlashTune);
    }

    [Fact]
    public async Task LoadFullFlash_InvalidLength_IsRejected_WithStatusMessage()
    {
        var s = Identified(HwA, SwA);
        var result = await s.LoadFlashFile("file.bin", new byte[0x1D000], fullBin: true, NoPromptExpected);
        Assert.Equal(LoadOutcome.InvalidLength, result.Outcome);
        Assert.Equal("Invalid flash file length", result.Message);
        Assert.Null(s.OpenedFlash);
    }

    [Fact]
    public async Task LoadMpc_InvalidLength_IsRejected_WithStatusMessage()
    {
        var s = Identified(HwA, SwA);
        var result = await s.LoadMpcFile("mpc.bin", new byte[0x6FFFF], NoPromptExpected);
        Assert.Equal(LoadOutcome.InvalidLength, result.Outcome);
        Assert.Equal("Invalid mpc file length", result.Message);
        Assert.Null(s.OpenedMpc);
    }

    [Fact]
    public async Task DecliningAMismatchWarning_ClearsEverything()
    {
        var s = Identified(HwA, SwA);
        var result = await s.LoadFlashFile("file.bin", TuneFor(SwA2), fullBin: false, Answer(false));

        Assert.Equal(LoadOutcome.Declined, result.Outcome);
        Assert.Null(s.OpenedFlash);
        Assert.False(s.CanFlashTune);
        Assert.Null(s.FilesCheckedFor);
    }

    [Fact]
    public async Task FullFlashForTheOtherVariant_IsRejectedWithoutAsking()
    {
        var s = Identified(HwA, SwA);
        var (flash, _) = ProgramFor(HwB, swRef: SwB);

        var result = await s.LoadFlashFile("x.bin", flash, fullBin: true, NoPromptExpected);

        Assert.Equal(LoadOutcome.WrongVariant, result.Outcome);
        Assert.Equal("x.bin is an MS45.1 file but the DME is an MS45.0.", result.Message);
        Assert.Null(s.OpenedFlash);
    }

    [Fact]
    public async Task MismatchedMpcPair_AsksBeforeItCanBeFlashed()
    {
        var s = Identified(HwA, SwA);
        var (flash, mpc) = ProgramFor(HwA);
        await s.LoadFlashFile("file.bin", flash, fullBin: true, NoPromptExpected);
        Assert.False(s.CanFlashProgram); // no MPC yet
        Assert.False(s.CanFlashTune);

        byte[] badMpc = (byte[])mpc.Clone();
        Put(badMpc, 0x100, "1000000001"); // not 500 below the flash
        var asked = new List<string>();
        await s.LoadMpcFile("mpc.bin", badMpc, Answer(true, asked));
        Assert.Equal(new[] { FlashSession.PairMismatchPrompt }, asked);
    }

    // Bug 6: Flash Tune on a full binary writes the 0x40000 slice, so it gets the same tune-vs-DME check as a stand-alone tune
    [Fact]
    public async Task FullBinaryWithATuneForAnotherDme_AsksBeforeItCanBeFlashed()
    {
        var s = Identified(HwA, SwA);
        var (flash, mpc) = ProgramFor(HwA, swRef: SwA2);
        var asked = new List<string>();
        await s.LoadFlashFile("file.bin", flash, fullBin: true, Answer(true, asked));
        Assert.Equal(new[] { FlashSession.TuneMismatchPrompt }, asked);
        Assert.True(s.FilesMatchCurrentIdentity());
    }

    [Fact]
    public async Task FullBinaryWithATuneForAnotherDme_DecliningClearsEverything()
    {
        var s = Identified(HwA, SwA);
        var (flash, _) = ProgramFor(HwA, swRef: SwA2);
        var result = await s.LoadFlashFile("file.bin", flash, fullBin: true, Answer(false));
        Assert.Equal(LoadOutcome.Declined, result.Outcome);
        Assert.Null(s.OpenedFlash);
        Assert.False(s.CanFlashTune);
    }

    [Fact]
    public async Task CancellingTheFlashFileDialog_DisablesTuneFlash_AndDropsTheFlashFile()
    {
        var s = Identified(HwA, SwA);
        await s.LoadFlashFile("file.bin", TuneFor(SwA), fullBin: false, NoPromptExpected);

        s.CancelFlashFileLoad();

        Assert.Null(s.OpenedFlash);
        Assert.False(s.CanFlashTune);
    }

    // ---- .bin only, real MS45 images only ----

    [Theory]
    [InlineData("tune.ori")]
    [InlineData("tune.bin.bak")]
    [InlineData("tune")]
    public async Task NonBinFile_IsRejected_AndDropsThePreviouslyLoadedFile(string name)
    {
        var s = Identified(HwA, SwA);
        await s.LoadFlashFile("good.BIN", TuneFor(SwA), fullBin: false, NoPromptExpected);
        Assert.True(s.CanFlashTune);

        var result = await s.LoadFlashFile(name, TuneFor(SwA), fullBin: false, NoPromptExpected);

        Assert.Equal(LoadOutcome.WrongFileType, result.Outcome);
        Assert.Null(s.OpenedFlash);
        Assert.False(s.CanFlashTune);
        Assert.Null(s.FilesCheckedFor);
    }

    [Fact]
    public async Task BlankImage_IsNotAnEcuFile()
    {
        var s = Identified(HwA, SwA);
        byte[] blank = Enumerable.Repeat((byte)0xFF, 0x1D000).ToArray();

        var result = await s.LoadFlashFile("blank.bin", blank, fullBin: false, NoPromptExpected);

        Assert.Equal(LoadOutcome.NotAnEcuFile, result.Outcome);
        Assert.Equal("blank.bin is not an MS45 tune: the file is blank.", result.Message);
        Assert.Null(s.OpenedFlash);
    }

    [Fact]
    public async Task TuneForTheOtherVariant_IsRejectedWithoutAsking()
    {
        var s = Identified(HwA, SwA);
        var result = await s.LoadFlashFile("b.bin", TuneFor(SwB), fullBin: false, NoPromptExpected);
        Assert.Equal(LoadOutcome.WrongVariant, result.Outcome);
        Assert.False(s.CanFlashTune);
    }

    // ---- checksum gate ----

    [Fact]
    public async Task ValidTune_CanBeFlashed_AndNeedsNoFix()
    {
        var s = Identified(HwA, SwA);
        await s.LoadFlashFile("t.bin", TuneFor(SwA), fullBin: false, NoPromptExpected);
        Assert.True(s.CanFlashTune);
        Assert.False(s.CanFixChecksums);
    }

    [Fact]
    public async Task EditedTune_CannotBeFlashedUntilFixedAndReloaded()
    {
        var s = Identified(HwA, SwA);
        string dir = Directory.CreateTempSubdirectory("ms45-gate-").FullName;
        try
        {
            byte[] edited = TuneFor(SwA);
            edited[0x4100] ^= 0xFF;
            string input = Path.Combine(dir, "t.bin");
            File.WriteAllBytes(input, edited);

            await s.LoadFlashFile(input, edited, fullBin: false, NoPromptExpected);
            Assert.False(s.CanFlashTune);
            Assert.True(s.CanFixChecksums);

            string output = ChecksumReport.FixedPath(input);
            Assert.Equal(Path.Combine(dir, "t_fixed.bin"), output);
            ChecksumReport.FixToFile(s.FlashFilePath, output);
            await s.LoadFlashFile(output, File.ReadAllBytes(output), fullBin: false, NoPromptExpected);

            Assert.Equal(output, s.FlashFilePath);
            Assert.True(s.CanFlashTune);
            Assert.False(s.CanFixChecksums);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ProgramEdit_BlocksFlashProgramButNotFlashTune_AndCanBeFixed()
    {
        var s = Identified(HwA, SwA);
        var (flash, mpc) = ProgramFor(HwA);
        flash[0x60400] ^= 0xFF;

        await s.LoadFlashFile("f.bin", flash, fullBin: true, NoPromptExpected);
        await s.LoadMpcFile("m.bin", mpc, NoPromptExpected);
        Assert.False(s.CanFlashProgram);
        Assert.True(s.CanFlashTune);
        Assert.True(s.CanFixChecksums);

        await s.LoadFlashFile("f_fixed.bin", ChecksumReport.Fix(flash, mpc).Fixed, fullBin: true, NoPromptExpected);
        Assert.True(s.CanFlashProgram);
        Assert.False(s.CanFixChecksums);
    }

    [Fact]
    public async Task RomSumThatCannotBeFixed_LeavesBothButtonsOff_AndSaysWhy()
    {
        var s = Identified(HwA, SwA);
        byte[] t = TuneFor(SwA);
        SyntheticImage.WriteBE32(t, 0x5780, 0xDEADBEEF);

        await s.LoadFlashFile("t.bin", t, fullBin: false, NoPromptExpected);

        Assert.False(s.CanFlashTune);
        Assert.False(s.CanFixChecksums);
        Assert.Contains("ROM test sum", s.ChecksumFixError);
    }

    [Fact]
    public async Task UnknownSoftwareVersion_WithValidCrcAndSignature_IsFlashable()
    {
        var s = Identified(HwA, "0044560BG20S");
        await s.LoadFlashFile("t.bin", TuneFor("0044560BG20S"), fullBin: false, NoPromptExpected);
        Assert.True(s.CanFlashTune);
    }

    [Fact]
    public async Task ReIdentOfTheSameDme_KeepsTheChecksumGate()
    {
        var s = Identified(HwA, SwA);
        byte[] edited = TuneFor(SwA);
        edited[0x4100] ^= 0xFF;
        await s.LoadFlashFile("t.bin", edited, fullBin: false, NoPromptExpected);

        s.BeginIdent();
        Assert.False(s.CanFixChecksums);
        s.CompleteIdent("VIN1", HwA, SwA, "BMW-FAST", true);

        Assert.False(s.CanFlashTune);
        Assert.True(s.CanFixChecksums);
    }
}
