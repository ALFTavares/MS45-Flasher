using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MS45_Flasher
{
    internal enum CheckStatus { Ok, Failed, NotChecked }

    //Which flash action a check belongs to: Flash Tune writes the tune block, Flash Program the program
    internal enum CheckPart { Tune, Program }

    internal sealed record IntegrityCheck(string Name, CheckStatus Status, string Detail, CheckPart Part);

    //One checksum or signature field as written by Fix; offset is in the file that was fixed
    internal sealed record ChecksumFix(string Name, int Offset, byte[] Before, byte[] After)
    {
        internal bool Changed => !Before.SequenceEqual(After);
    }

    internal sealed class ChecksumResult
    {
        internal string Description { get; init; }                 //what the file was recognised as
        internal IReadOnlyList<IntegrityCheck> Checks { get; init; } = Array.Empty<IntegrityCheck>();
        internal IReadOnlyList<ChecksumFix> Fixes { get; init; } = Array.Empty<ChecksumFix>();
        internal byte[] Fixed { get; init; }                       //Fix only: the corrected image, null when it was refused
        internal string Error { get; init; }                       //why the file can't be checked or fixed, else null
        internal bool AllOk => Error == null && Checks.All(c => c.Status != CheckStatus.Failed);
        //NotChecked doesn't block (unknown ROM sum location, program checks without an MPC)
        internal bool TuneOk => PartOk(CheckPart.Tune);
        internal bool ProgramOk => PartOk(CheckPart.Program);
        private bool PartOk(CheckPart part) => Error == null && Checks.All(c => c.Part != part || c.Status != CheckStatus.Failed);

        internal string Format()
        {
            var sb = new StringBuilder();
            if (Description != null)
                sb.AppendLine(Description).AppendLine();
            foreach (IntegrityCheck c in Checks)
            {
                string tag = c.Status == CheckStatus.Ok ? "OK" : c.Status == CheckStatus.Failed ? "WRONG" : "not checked";
                sb.AppendLine(tag + ": " + c.Name + (string.IsNullOrEmpty(c.Detail) ? "" : " (" + c.Detail + ")"));
            }
            if (Error != null)
                sb.AppendLine().AppendLine(Error);
            return sb.ToString().TrimEnd();
        }
    }

    //Offline checksum / signature check and correction of a tune file, or a full external flash with or without its MPC file.
    //Each check runs the same correction code the flash flows use on a copy and compares the field it writes with what is
    //stored, so "OK" means "the flasher would write exactly these bytes". No DME is involved.
    internal static class ChecksumReport
    {
        private sealed record Step(string Name, int Offset, int Length, Func<byte[], byte[]> Apply);

        internal static ChecksumResult Validate(byte[] image, byte[] mpc = null) => Run(image, mpc, fix: false);

        //Never modifies the arrays passed in. The result's Fixed holds the corrected image, or is null if any check is
        //blocked (layout, ROM sum location that doesn't fit) -- then Error says why.
        internal static ChecksumResult Fix(byte[] image, byte[] mpc = null) => Run(image, mpc, fix: true);

        private static ChecksumResult Run(byte[] image, byte[] mpc, bool fix)
        {
            var cs = new Checksums_Signatures();
            var checks = new List<IntegrityCheck>();
            var fixes = new List<ChecksumFix>();
            var blocked = new List<string>();

            if (image == null)
                return new ChecksumResult { Error = "No file." };
            bool full = FileRules.IsValidFullFlashLength(image.Length);
            if (!full && !FileRules.IsValidTuneLength(image.Length))
                return new ChecksumResult { Error = "Not an MS45 tune (0x1D000-0x20000 bytes) or full flash (0x100000 bytes): the file is 0x" + image.Length.ToString("X") + " bytes." };
            if (mpc != null && !FileRules.IsValidMpcLength(mpc.Length))
                return new ChecksumResult { Error = "The MPC file must be 0x70000 bytes, it is 0x" + mpc.Length.ToString("X") + "." };

            int cal = full ? FlashLayout.ParameterOffsetInFullFlash : 0;
            byte[] work = (byte[])image.Clone();
            byte[] tune = work.Skip(cal).Take(FlashLayout.ParameterLength).ToArray();
            string version = Checksums_Signatures.SoftwareVersion(tune);
            string printable = new string(version.Select(ch => ch >= 0x20 && ch < 0x7F ? ch : '?').ToArray());
            string description = (full ? "Full flash" : "Tune file") + ", software " + printable;

            //---- Tune (parameter) block ----
            string tuneLayout = cs.ValidateParameterLayout(tune, FlashLayout.ParameterLength);
            if (tuneLayout != null)
            {
                checks.Add(new IntegrityCheck("Tune layout", CheckStatus.Failed, tuneLayout, CheckPart.Tune));
                blocked.Add("tune layout invalid: " + tuneLayout);
            }
            else
            {
                var steps = new List<Step>();
                int? romOffset = Checksums_Signatures.RomTestSumOffset(tune);
                if (romOffset == null)
                    checks.Add(new IntegrityCheck("ROM test sum", CheckStatus.NotChecked, "location unknown for software " + printable, CheckPart.Tune));
                else if (ReadBE16(tune, romOffset.Value) != 0x0123)
                {
                    //Every stored sum starts 0x0123 (the seed's top bits). Anything else means the table entry doesn't fit this
                    //file, and writing there would overwrite calibration data.
                    checks.Add(new IntegrityCheck("ROM test sum", CheckStatus.Failed, "0x" + (cal + romOffset.Value).ToString("X") + " doesn't hold a ROM test sum", CheckPart.Tune));
                    blocked.Add("ROM test sum location doesn't fit this file");
                }
                else
                    steps.Add(new Step("ROM test sum", romOffset.Value, 8, t => cs.CorrectRomTestSum(t)));
                steps.Add(new Step("Tune checksum (data CRC)", 0x100, 4, t => cs.CorrectParameterChecksums(t)));
                steps.Add(new Step("Tune signature", 0x174, 0x40, t => cs.SignMS45Parameters(t)));

                tune = RunSteps(tune, steps, CheckPart.Tune, cal, fix, checks, fixes);
                Buffer.BlockCopy(tune, 0, work, cal, tune.Length);
            }

            //---- Program (external flash + MPC) ----
            //A tune file holds no program, so there is nothing to check
            string[] programNames = { "Program checksum 1", "Program checksum 2", "Program signature" };
            if (!full)
            {
            }
            else if (mpc == null)
                foreach (string name in programNames)
                    checks.Add(new IntegrityCheck(name, CheckStatus.NotChecked, "needs the MPC file", CheckPart.Program));
            else
            {
                string programLayout = cs.ValidateProgramLayout(work, mpc);
                if (programLayout != null)
                {
                    checks.Add(new IntegrityCheck("Program layout", CheckStatus.Failed, programLayout, CheckPart.Program));
                    blocked.Add("program layout invalid: " + programLayout);
                }
                else
                {
                    var steps = new List<Step>
                    {
                        new Step(programNames[0], 0x60000, 4, f => cs.CorrectProgramChecksums(f, mpc)),
                        new Step(programNames[1], 0x60340, 4, f => cs.CorrectProgramChecksums(f, mpc)),
                        new Step(programNames[2], 0x60074, 0x40, f => cs.SignMS45Program(f, mpc)),
                    };
                    work = RunSteps(work, steps, CheckPart.Program, 0, fix, checks, fixes);
                }
            }

            if (!fix)
                return new ChecksumResult { Description = description, Checks = checks };
            if (blocked.Count > 0)
                return new ChecksumResult { Description = description, Checks = checks, Error = "Not fixed: " + string.Join("; ", blocked) + "." };
            return new ChecksumResult { Description = description, Checks = checks, Fixes = fixes, Fixed = work };
        }

        //Runs the steps in order. Validate: each step is checked against the file as it is. Fix: each step's correction is
        //kept, so later steps (e.g. the CRC after the ROM sum, the signature after the CRC) cover the corrected bytes.
        //baseOffset turns offsets in `data` into offsets in the file.
        private static byte[] RunSteps(byte[] data, List<Step> steps, CheckPart part, int baseOffset, bool fix, List<IntegrityCheck> checks, List<ChecksumFix> fixes)
        {
            byte[] current = data;
            foreach (Step step in steps)
            {
                byte[] corrected = step.Apply((byte[])current.Clone());
                byte[] before = current.Skip(step.Offset).Take(step.Length).ToArray();
                byte[] after = corrected.Skip(step.Offset).Take(step.Length).ToArray();
                bool ok = before.SequenceEqual(after);
                string detail = step.Length <= 8
                    ? "at 0x" + (baseOffset + step.Offset).ToString("X") + ": stored " + Hex(before) + (ok ? "" : ", calculated " + Hex(after))
                    : "at 0x" + (baseOffset + step.Offset).ToString("X") + (ok ? "" : ": stored and calculated differ");
                checks.Add(new IntegrityCheck(step.Name, ok ? CheckStatus.Ok : CheckStatus.Failed, detail, part));
                if (fix)
                {
                    fixes.Add(new ChecksumFix(step.Name, baseOffset + step.Offset, before, after));
                    current = corrected;
                }
            }
            return current;
        }

        //Fixes `input` (and checks it against `mpcPath` when given) and writes the result to `output`, which must not be the
        //input or the MPC file. Written through a temporary file, then re-checked from disk. Nothing is written when Fix refuses.
        internal static (ChecksumResult fix, ChecksumResult recheck) FixToFile(string input, string output, string mpcPath = null)
        {
            string outFull = Path.GetFullPath(output);
            if (outFull == Path.GetFullPath(input) || (mpcPath != null && outFull == Path.GetFullPath(mpcPath)))
                throw new ArgumentException("The fixed file must not overwrite the original.");

            byte[] mpc = mpcPath == null ? null : File.ReadAllBytes(mpcPath);
            ChecksumResult result = Fix(File.ReadAllBytes(input), mpc);
            if (result.Fixed == null)
                return (result, null);

            string tmp = outFull + ".tmp";
            File.WriteAllBytes(tmp, result.Fixed);
            File.Move(tmp, outFull, overwrite: true);
            return (result, Validate(File.ReadAllBytes(outFull), mpc));
        }

        internal static string FixedPath(string input) =>
            Path.Combine(Path.GetDirectoryName(input) ?? "", Path.GetFileNameWithoutExtension(input) + "_fixed" + Path.GetExtension(input));

        private static int ReadBE16(byte[] b, int offset) => b[offset] << 8 | b[offset + 1];

        private static string Hex(byte[] b) => "0x" + Convert.ToHexString(b);
    }
}
