using System.Linq;

namespace MS45_Flasher
{
    //File / DME match checks, pulled out of MainWindow so they can be unit tested without a window.
    internal static class ImageChecks
    {
        //A blank/unknown DME reference is never a match (it previously made VerifyProgramMatch always pass, since x.Contains("") is true)
        internal static bool VerifyParameterMatch(byte[] flash, string swref)
        {
            bool match = false;

            if (string.IsNullOrWhiteSpace(swref))
                return false;

            string binref = System.Text.Encoding.ASCII.GetString(flash.Skip(0x10).Take(0xC).ToArray());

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
