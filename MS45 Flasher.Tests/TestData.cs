using System.Runtime.CompilerServices;
using Xunit;

namespace MS45_Flasher.Tests;

/// <summary>
/// Access to the gitignored golden files in the repository's Resources/ folder (stock BMW dumps).
/// Tests that need them are skipped, not failed, when a file is missing.
/// Use [SkippableFact] / [SkippableTheory] on such tests.
/// </summary>
internal static class TestData
{
    // Paths relative to Resources/. The pair must be from the same software version (VerifyFlashMPCMatch).
    public const string StockTune = "Own/tunes/stock_tune.bin";   // 0x1D000 bytes
    public const string StockFlash = "StockROMs/MS45.0/full-flash/B605613_E60-3.0_MS45.0_0044560_fullread.bin"; // 0x100000 bytes
    public const string StockMpc = "StockROMs/MS45.0/mpc/B605613_E60-3.0_MS45.0_0044560_MPC.bin";               // 0x70000 bytes

    /// <summary>The Resources directory (repo root), located relative to this source file so it works from any output folder.</summary>
    public static string Directory { get; } = Path.GetFullPath(Path.Combine(SourceDir(), "..", "Resources"));

    private static string SourceDir([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    /// <summary>Returns the file's bytes, or null if it doesn't exist.</summary>
    public static byte[]? Find(string name)
    {
        string path = Path.Combine(Directory, name);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    /// <summary>Returns the file's bytes, or skips the calling test with a message naming the missing file.</summary>
    public static byte[] TryLoad(string name)
    {
        byte[]? data = Find(name);
        Skip.If(data == null, $"Missing golden file: Resources/{name} (run Resources/fetch_stock_roms.py, see README 'Unit tests').");
        return data!;
    }
}
