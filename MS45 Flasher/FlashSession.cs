using System;
using System.IO;
using System.Threading.Tasks;

namespace MS45_Flasher
{
    internal enum IdentOutcome
    {
        Identified,             //Complete, supported ident; loaded files (if any) still valid for this DME
        IdentifiedFilesCleared, //Complete, supported ident, but a different DME than the loaded files were checked against
        Failed,                 //DIAGNOSEPROTOKOLL_LESEN failed (cable, ignition, wrong SGBD ...)
        Unsupported             //Not an MS45.0 / MS45.1 hardware reference (also true when hardware_referenz_lesen failed)
    }

    internal enum LoadOutcome { Loaded, InvalidLength, Declined, WrongFileType, NotAnEcuFile, WrongVariant }

    internal readonly struct LoadResult
    {
        internal LoadResult(LoadOutcome outcome, string message = null) { Outcome = outcome; Message = message; }
        internal LoadOutcome Outcome { get; }
        internal string Message { get; }   //why the file was rejected
    }

    //The identified DME, the loaded files, and which actions are allowed. Pulled out of MainWindow/Global so the rules can be
    //unit tested; MainWindow mirrors CanRead/CanLoad/CanFlashTune/CanFlashProgram onto its buttons.
    internal sealed class FlashSession
    {
        internal const string TuneMismatchPrompt = "Loaded tune does not match DME's program.\n\nDo you wish to flash anyway?";
        internal const string PairMismatchPrompt = "External flash and MPC flash do not match. Flashing anyway may permanently brick your DME.\n\nDo you wish to continue?";

        internal string VIN { get; set; }
        internal string HwRef { get; set; }
        internal string SwRef { get; set; }
        internal string DiagProtocol { get; set; }

        internal byte[] OpenedFlash { get; private set; }
        internal byte[] OpenedMpc { get; private set; }
        internal string FlashFilePath { get; private set; }
        internal string MpcFilePath { get; private set; }

        //Checksum / signature check of the loaded files; null when no tune or flash file is loaded
        internal ChecksumResult Checksums { get; private set; }
        //Why Fix Checksums can't correct the loaded file, else null
        internal string ChecksumFixError { get; private set; }
        private bool _fixable;

        //Identity (VIN|HW ref|SW ref) the loaded files were match-checked against; null = nothing loaded.
        //Flashing is refused if the identified DME has changed since, so a file checked against one DME can't be written to another.
        internal string FilesCheckedFor { get; set; }

        internal bool CanRead { get; private set; }
        internal bool CanLoad { get; private set; }
        //A file can only be flashed once its stored checksums and signature match what the flasher calculates.
        //A full flash also needs its MPC file loaded, for Flash Tune as well as Flash Program.
        internal bool CanFlashTune => CanLoad && OpenedFlash != null && (!IsFullFlashLoaded || OpenedMpc != null)
            && Checksums?.TuneOk == true;
        internal bool CanFlashProgram => CanLoad && IsFullFlashLoaded && OpenedMpc != null && Checksums?.ProgramOk == true;
        internal bool CanFixChecksums => CanLoad && _fixable;

        private bool IsFullFlashLoaded => OpenedFlash != null && FileRules.IsValidFullFlashLength(OpenedFlash.Length);

        //null when the DME hasn't been fully identified
        internal string CurrentIdentity()
        {
            if (string.IsNullOrWhiteSpace(HwRef))
                return null;
            return VIN + "|" + HwRef + "|" + SwRef;
        }

        //Last line of defence before flashing: files are only match-checked when loaded
        internal bool FilesMatchCurrentIdentity()
        {
            string current = CurrentIdentity();
            return current != null && FilesCheckedFor == current;
        }

        internal static string DmeType(string hwRef)
        {
            if (hwRef == "0044560")
                return "MS45.0";
            if (hwRef == "0044570")
                return "MS45.1";
            return "Unknown / Unsuppported";
        }

        // ---- Ident ----

        //Start from "not identified": nothing can be read, loaded or flashed until this ident fully succeeds,
        //so a failed or partial ident can't leave the buttons enabled with blank/stale DME details
        internal void BeginIdent()
        {
            CanRead = CanLoad = false;
            VIN = null;
            HwRef = null;
            SwRef = null;
            DiagProtocol = null;
        }

        //VIN and SW ref may legitimately be unreadable (e.g. a DME whose tune flash failed and needs recovering), so they
        //don't block ident. A blank SW ref makes the tune match check warn instead.
        internal IdentOutcome CompleteIdent(string vin, string hwRef, string swRef, string diagProtocol, bool complete)
        {
            bool supported = DmeType(hwRef) != DmeType(null); //Also false when hardware_referenz_lesen failed (blank HW ref)

            if (!complete || !supported)
            {
                ClearLoadedFiles(); //They can't be vouched for against a DME we couldn't identify
                return !complete ? IdentOutcome.Failed : IdentOutcome.Unsupported; //Identity stays null and every DME action stays disabled
            }

            VIN = vin;
            HwRef = hwRef;
            SwRef = swRef;
            DiagProtocol = diagProtocol;

            CanRead = true;
            CanLoad = true;

            if ((OpenedFlash != null || OpenedMpc != null) && FilesCheckedFor != CurrentIdentity())
            {
                ClearLoadedFiles();
                return IdentOutcome.IdentifiedFilesCleared;
            }
            return IdentOutcome.Identified; //Same DME as the loaded files were checked against: keep them
        }

        internal void ClearLoadedFiles()
        {
            OpenedFlash = null;
            OpenedMpc = null;
            FlashFilePath = null;
            MpcFilePath = null;
            FilesCheckedFor = null;
            Recheck();
        }

        // ---- Loading ----

        //Called once a load has finished its match checks: the loaded files are now vouched for against the current DME
        private void RecordFilesCheckedFor()
        {
            FilesCheckedFor = (OpenedFlash != null || OpenedMpc != null) ? CurrentIdentity() : null;
        }

        private void Recheck()
        {
            Checksums = OpenedFlash == null ? null : ChecksumReport.Validate(OpenedFlash, OpenedMpc);
            ChecksumResult fix = Checksums == null || Checksums.AllOk ? null : ChecksumReport.Fix(OpenedFlash, OpenedMpc);
            _fixable = fix?.Fixed != null;
            ChecksumFixError = fix?.Error;
        }

        //The file dialog was cancelled
        internal void CancelFlashFileLoad()
        {
            DropFlashFile();
        }

        private void DropFlashFile()
        {
            OpenedFlash = null;
            FlashFilePath = null;
            Recheck();
            RecordFilesCheckedFor();
        }

        private void DropMpcFile()
        {
            OpenedMpc = null;
            MpcFilePath = null;
            Recheck();
            RecordFilesCheckedFor();
        }

        //Checks made before any question is asked: .bin name, length, really an MS45 image, right variant for this DME.
        //Returns null when the file is acceptable.
        private LoadResult? Reject(string path, byte[] file, EcuImageKind kind)
        {
            string name = Path.GetFileName(path);
            if (!FileRules.IsBinFile(path))
                return new LoadResult(LoadOutcome.WrongFileType, name + " is not a .bin file. MS45 Flasher only loads .bin files " +
                    "(the tune, full flash or MPC as saved by Read DME or TunerPro).");

            bool lengthOk = kind == EcuImageKind.Tune ? FileRules.IsValidTuneLength(file.Length)
                : kind == EcuImageKind.FullFlash ? FileRules.IsValidFullFlashLength(file.Length)
                : FileRules.IsValidMpcLength(file.Length);
            string what = kind == EcuImageKind.Tune ? "tune" : kind == EcuImageKind.FullFlash ? "flash" : "mpc";
            if (!lengthOk)
                return new LoadResult(LoadOutcome.InvalidLength, "Invalid " + what + " file length");

            string problem = ImageChecks.ValidateEcuImage(file, kind);
            if (problem != null)
                return new LoadResult(LoadOutcome.NotAnEcuFile, name + " is not an MS45 " +
                    (kind == EcuImageKind.Tune ? "tune" : kind == EcuImageKind.FullFlash ? "full flash" : "MPC file") + ": " + problem + ".");

            //The MPC file carries no hardware reference; it is paired with the flash instead
            if (kind != EcuImageKind.Mpc && ImageChecks.Variant(file, kind) != HwRef)
                return new LoadResult(LoadOutcome.WrongVariant, name + " is an " + DmeType(ImageChecks.Variant(file, kind)) +
                    " file but the DME is an " + DmeType(HwRef) + ".");
            return null;
        }

        private LoadResult Decline()
        {
            ClearLoadedFiles();
            return new LoadResult(LoadOutcome.Declined);
        }

        //Tune (fullBin false) or full external flash (fullBin true). 'confirm' asks the user a Yes/No question.
        internal async Task<LoadResult> LoadFlashFile(string path, byte[] file, bool fullBin, Func<string, Task<bool>> confirm)
        {
            LoadResult? rejected = Reject(path, file, fullBin ? EcuImageKind.FullFlash : EcuImageKind.Tune);
            if (rejected != null)
            {
                DropFlashFile();
                return rejected.Value;
            }

            //Flash Tune on a full binary writes the slice at 0x40000, so check that tune against the DME like a stand-alone tune
            byte[] tune = fullBin ? FileRules.SelectTuneImage(file, true) : file;
            if (!ImageChecks.VerifyParameterMatch(tune, SwRef) && !await confirm(TuneMismatchPrompt))
                return Decline();

            if (fullBin && OpenedMpc != null && !ImageChecks.VerifyFlashMPCMatch(file, OpenedMpc) && !await confirm(PairMismatchPrompt))
                return Decline();

            OpenedFlash = file;
            FlashFilePath = path;
            await Task.Run(Recheck);
            RecordFilesCheckedFor();
            return new LoadResult(LoadOutcome.Loaded);
        }

        //CPU-internal flash (MPC)
        internal async Task<LoadResult> LoadMpcFile(string path, byte[] file, Func<string, Task<bool>> confirm)
        {
            LoadResult? rejected = Reject(path, file, EcuImageKind.Mpc);
            if (rejected != null)
            {
                DropMpcFile();
                return rejected.Value;
            }

            if (IsFullFlashLoaded && !ImageChecks.VerifyFlashMPCMatch(OpenedFlash, file) && !await confirm(PairMismatchPrompt))
                return Decline();

            OpenedMpc = file;
            MpcFilePath = path;
            await Task.Run(Recheck);
            RecordFilesCheckedFor();
            return new LoadResult(LoadOutcome.Loaded);
        }
    }
}
