using System;
using System.IO;
using MS45_Flasher;
using Xunit;

namespace MS45_Flasher.Tests
{
    public class SgbdLocatorTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "sgbdlocator-" + Guid.NewGuid().ToString("N"));

        public SgbdLocatorTests() => Directory.CreateDirectory(_root);

        public void Dispose() => Directory.Delete(_root, true);

        private string MakeDir(string name)
        {
            string path = Path.Combine(_root, name);
            Directory.CreateDirectory(path);
            return path;
        }

        [Fact]
        public void ExistingConfiguredFolderWins()
        {
            string configured = MakeDir("configured");
            string fallback = MakeDir("fallback");
            Assert.Equal(configured, SgbdLocator.ResolveEcuPath(configured, new[] { fallback }));
        }

        [Fact]
        public void MissingConfiguredFolderFallsBackToFirstExistingCandidate()
        {
            string fallback = MakeDir("fallback");
            string missing = Path.Combine(_root, "missing");
            Assert.Equal(fallback, SgbdLocator.ResolveEcuPath(missing, new[] { Path.Combine(_root, "nope"), fallback }));
        }

        [Fact]
        public void NothingFoundKeepsConfiguredFolderForTheErrorMessage()
        {
            string missing = Path.Combine(_root, "missing");
            Assert.Equal(missing, SgbdLocator.ResolveEcuPath(missing, new[] { Path.Combine(_root, "nope") }));
        }

        [Fact]
        public void DefaultCandidatesAreEdiabasEcuFolders()
        {
            foreach (string dir in SgbdLocator.DefaultDirs())
                Assert.EndsWith(Path.Combine("ediabas", "Ecu"), dir);
        }
    }
}
