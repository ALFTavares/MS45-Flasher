using System;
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

    internal enum LoadOutcome { Loaded, InvalidLength, Declined }

    internal readonly struct LoadResult
    {
        internal LoadResult(LoadOutcome outcome, string message = null) { Outcome = outcome; Message = message; }
        internal LoadOutcome Outcome { get; }
        internal string Message { get; }   //status text for InvalidLength
    }

    //The identified DME, the loaded files, and which actions are allowed. Pulled out of MainWindow/Global so the rules can be
    //unit tested; MainWindow mirrors CanRead/CanLoad/CanFlashTune/CanFlashProgram onto its buttons.
    internal sealed class FlashSession
    {
        internal const string TuneMismatchPrompt = "Loaded tune does not match DME's program.\n\nDo you wish to flash anyway?";
        internal const string ProgramMismatchPrompt = "Loaded program does not match DME hardware.\n\nDo you wish to flash anyway?";
        internal const string PairMismatchPrompt = "External flash and MPC flash do not match. Flashing anyway may permanently brick your DME.\n\nDo you wish to continue?";

        internal string VIN { get; set; }
        internal string HwRef { get; set; }
        internal string SwRef { get; set; }
        internal string DiagProtocol { get; set; }

        internal byte[] OpenedFlash { get; set; }
        internal byte[] OpenedMpc { get; set; }

        //Identity (VIN|HW ref|SW ref) the loaded files were match-checked against; null = nothing loaded.
        //Flashing is refused if the identified DME has changed since, so a file checked against one DME can't be written to another.
        internal string FilesCheckedFor { get; set; }

        internal bool CanRead { get; private set; }
        internal bool CanLoad { get; private set; }
        internal bool CanFlashTune { get; private set; }
        internal bool CanFlashProgram { get; private set; }

        private bool _tuneWasFlashable;
        private bool _programWasFlashable;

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
            _tuneWasFlashable = CanFlashTune;
            _programWasFlashable = CanFlashProgram;
            CanRead = CanLoad = CanFlashTune = CanFlashProgram = false;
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

            if (OpenedFlash != null || OpenedMpc != null)
            {
                if (FilesCheckedFor == CurrentIdentity())
                {
                    //Same DME as the loaded files were checked against: keep them
                    CanFlashTune = _tuneWasFlashable;
                    CanFlashProgram = _programWasFlashable;
                }
                else
                {
                    ClearLoadedFiles();
                    return IdentOutcome.IdentifiedFilesCleared;
                }
            }
            return IdentOutcome.Identified;
        }

        internal void ClearLoadedFiles()
        {
            OpenedFlash = null;
            OpenedMpc = null;
            FilesCheckedFor = null;
            CanFlashTune = false;
            CanFlashProgram = false;
        }

        // ---- Loading ----

        //Called once a load has finished its match checks: the loaded files are now vouched for against the current DME
        private void RecordFilesCheckedFor()
        {
            FilesCheckedFor = (OpenedFlash != null || OpenedMpc != null) ? CurrentIdentity() : null;
        }

        //The file dialog was cancelled
        internal void CancelFlashFileLoad()
        {
            CanFlashTune = false;
            OpenedFlash = null;
            RecordFilesCheckedFor();
        }

        //Tune (fullBin false) or full external flash (fullBin true). 'confirm' asks the user a Yes/No question.
        internal async Task<LoadResult> LoadFlashFile(byte[] file, bool fullBin, Func<string, Task<bool>> confirm)
        {
            OpenedFlash = file;
            string invalid = null;

            if (!fullBin)
            {
                if (FileRules.IsValidTuneLength(OpenedFlash.Length))
                {
                    if (!ImageChecks.VerifyParameterMatch(OpenedFlash, SwRef))
                    {
                        if (!await confirm(TuneMismatchPrompt))
                        {
                            ClearLoadedFiles();
                            return new LoadResult(LoadOutcome.Declined);
                        }
                    }
                    CanFlashTune = true;
                }
                else
                {
                    invalid = "Invalid tune file length";
                    CanFlashTune = false;
                    OpenedFlash = null;
                }
            }
            else if (!FileRules.IsValidFullFlashLength(OpenedFlash.Length))
            {
                invalid = "Invalid flash file length";
                CanFlashTune = false;
                OpenedFlash = null;
            }

            if (fullBin && OpenedFlash != null)
            {
                if (!ImageChecks.VerifyProgramMatch(OpenedFlash, HwRef))
                {
                    if (!await confirm(ProgramMismatchPrompt))
                    {
                        ClearLoadedFiles();
                        return new LoadResult(LoadOutcome.Declined);
                    }
                }

                //Flash Tune on a full binary writes the slice at 0x40000, so check that tune against the DME like a stand-alone tune
                if (!ImageChecks.VerifyParameterMatch(FileRules.SelectTuneImage(OpenedFlash, true), SwRef))
                {
                    if (!await confirm(TuneMismatchPrompt))
                    {
                        ClearLoadedFiles();
                        return new LoadResult(LoadOutcome.Declined);
                    }
                }

                if (OpenedMpc != null)
                {
                    if (!ImageChecks.VerifyFlashMPCMatch(OpenedFlash, OpenedMpc))
                    {
                        if (!await confirm(PairMismatchPrompt))
                        {
                            ClearLoadedFiles();
                            return new LoadResult(LoadOutcome.Declined);
                        }
                    }
                    CanFlashTune = true;
                    CanFlashProgram = true;
                }
            }

            RecordFilesCheckedFor();
            return invalid != null ? new LoadResult(LoadOutcome.InvalidLength, invalid) : new LoadResult(LoadOutcome.Loaded);
        }

        //CPU-internal flash (MPC)
        internal async Task<LoadResult> LoadMpcFile(byte[] file, Func<string, Task<bool>> confirm)
        {
            OpenedMpc = file;
            string invalid = null;

            if (!FileRules.IsValidMpcLength(OpenedMpc.Length))
            {
                invalid = "Invalid mpc file length";
                CanFlashTune = false;
                OpenedMpc = null;
            }

            if (OpenedMpc != null && OpenedFlash != null)
            {
                if (!ImageChecks.VerifyFlashMPCMatch(OpenedFlash, OpenedMpc))
                {
                    if (!await confirm(PairMismatchPrompt))
                    {
                        ClearLoadedFiles();
                        return new LoadResult(LoadOutcome.Declined);
                    }
                }
                CanFlashTune = true;
                CanFlashProgram = true;
            }

            RecordFilesCheckedFor();
            return invalid != null ? new LoadResult(LoadOutcome.InvalidLength, invalid) : new LoadResult(LoadOutcome.Loaded);
        }
    }
}
