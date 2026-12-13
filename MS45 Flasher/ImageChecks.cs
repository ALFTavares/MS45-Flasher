using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MS45_Flasher
{
    //File / DME match checks, pulled out of MainWindow so they can be unit tested without a window.
    internal enum EcuImageKind { Tune, FullFlash, Mpc }

    internal static class ImageChecks
    {
        //MS45.0 / MS45.1 hardware reference, then 10 more characters, e.g. 0044560BM00S0QA1G
        private static readonly Regex SoftwareRef = new Regex("^00445[67]0[A-Z0-9]{10}$");
        private static readonly Regex ProgramNumber = new Regex("^[0-9]{10}$");

        //Is this an MS45 image at all? A .bin of the right size can still be another ECU, a blank chip read or a broken
        //download. `data` must already have the right length for `kind`. Returns null, or what is wrong.
        internal static string ValidateEcuImage(byte[] data, EcuImageKind kind)
        {
            if (data.All(b => b == 0x00) || data.All(b => b == 0xFF))
                return "the file is blank";

            if (kind == EcuImageKind.Mpc)
                return ProgramNumber.IsMatch(Ascii(data, 0x100, 10)) ? null : "no program number at offset 0x100";

            int cal = kind == EcuImageKind.FullFlash ? FlashLayout.ParameterOffsetInFullFlash : 0;
            byte[] tune = data.Skip(cal).Take(FlashLayout.ParameterLength).ToArray();
            string swRef = Ascii(tune, 0x10, 17);
            if (!SoftwareRef.IsMatch(swRef))
                return "no MS45 software reference at offset 0x" + (cal + 0x10).ToString("X");
            string layout = new Checksums_Signatures().ValidateParameterLayout(tune, FlashLayout.ParameterLength);
            if (layout != null)
                return "invalid tune layout: " + layout;
            if (kind == EcuImageKind.Tune)
                return null;

            string hwRef = Ascii(data, 0x6031C, 7);
            if (hwRef != "0044560" && hwRef != "0044570")
                return "no MS45 hardware reference at offset 0x6031C";
            if (!ProgramNumber.IsMatch(Ascii(data, 0x60310, 10)))
                return "no program number at offset 0x60310";
            if (!swRef.StartsWith(hwRef, StringComparison.Ordinal))
                return "its tune is for " + FlashSession.DmeType(swRef.Substring(0, 7)) + " but its program is for " + FlashSession.DmeType(hwRef);
            return null;
        }

        //The hardware variant (0044560 / 0044570) a file that passed ValidateEcuImage is for
        internal static string Variant(byte[] data, EcuImageKind kind) =>
            Ascii(data, kind == EcuImageKind.FullFlash ? 0x6031C : 0x10, 7);

        private static string Ascii(byte[] data, int offset, int length) => Encoding.ASCII.GetString(data, offset, length);

        //A blank/unknown DME reference is never a match (it previously made VerifyProgramMatch always pass, since x.Contains("") is true)
        internal static bool VerifyParameterMatch(byte[] flash, string swref)
        {
            bool match = false;

            if (string.IsNullOrWhiteSpace(swref))
                return false;

            string binref = Encoding.ASCII.GetString(flash.Skip(0x10).Take(0xC).ToArray());

            if (swref.Contains(binref))
                match = true;

            return match;
        }

        internal static bool VerifyProgramMatch(byte[] flash, string hwref)
        {
            bool match = false;

            if (string.IsNullOrWhiteSpace(hwref))
                return false;

            string binref = System.Text.Encoding.ASCII.GetString(flash.Skip(0x6031C).Take(0xC).ToArray());

            if (binref.Contains(hwref))
                match = true;

            return match;
        }

        internal static bool VerifyFlashMPCMatch(byte[] flash, byte[] mpc)
        {
            bool match = false;

            string flashstring = System.Text.Encoding.ASCII.GetString(flash.Skip(0x60310).Take(0xA).ToArray());
            string mpcstring = System.Text.Encoding.ASCII.GetString(mpc.Skip(0x100).Take(0xA).ToArray());

            //Non-numeric data here (wrong or corrupt file) is a mismatch, not an error
            if (ulong.TryParse(flashstring, out ulong flashNumber) && ulong.TryParse(mpcstring, out ulong mpcNumber)
                && flashNumber > mpcNumber && flashNumber - mpcNumber == 500)
                match = true;

            return match;
        }
    }
}
