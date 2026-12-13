using System;
using System.Collections.Generic;
using System.Linq;

namespace MS45_Flasher
{
    //Flash/erase/read addresses and sizes. A mistake here can brick an ECU: changing any value must be a deliberate
    //edit, and FlashLayoutTests asserts every one of them.
    internal static class FlashLayout
    {
        //Tune / parameter block
        internal const int ParameterLength = 0x1D000;          //bytes flashed
        internal const int ParameterOffsetInFullFlash = 0x40000; //file offset of the tune inside a full 1 MB flash
        internal const uint ParameterEraseStart = 0x2040000;
        internal const uint ParameterEraseBlock = 0x20000;
        internal const uint ParameterFlashStart = 0x2040000;
        internal const uint ParameterFlashEnd = 0x205CFFF;

        //Program (external flash)
        internal const int ProgramOffsetInFile = 0x60000;      //slice of the external flash image that gets flashed
        internal const int ProgramLength = 0x9FF40;
        internal const uint ProgramEraseStart = 0x2060000;
        internal const uint ProgramEraseBlock = 0xA0000;
        internal const uint ProgramFlashStart = 0x2060000;
        internal const uint ProgramFlashEnd = 0x20FFF3F;

        //Program (CPU-internal flash, MPC)
        internal const uint MpcFlashStart = 0;
        internal const uint MpcFlashEnd = 0x6FFFF;

        //Reads
        internal const string ExternalSegment = "ROMX";
        internal const string MpcSegment = "LAR";
        internal const uint ParameterReadStart = 0x40000;
        internal const uint ParameterReadEnd = 0x5CFFF;
        internal const uint ExternalReadStart = 0x00000;
        internal const uint ExternalReadEnd = 0xFFFFF;
        internal const uint MpcReadStart = 0x00000;
        internal const uint MpcReadEnd = 0x6FFFF;

        //File sizes
        internal const int TuneMinLength = 0x1D000;
        internal const int TuneMaxLength = 0x20000;
        internal const int FullFlashLength = 0x100000;
        internal const int MpcLength = 0x70000;
    }

    //Length and slicing rules for loaded files
    internal static class FileRules
    {
        //The tool only reads and writes .bin DME images (the SGBD .prg is not one)
        internal static bool IsBinFile(string path) =>
            path != null && System.IO.Path.GetExtension(path).Equals(".bin", System.StringComparison.OrdinalIgnoreCase);

        //Where to save a DME image the user named `path`: ".bin" is appended rather than refusing, so a read is never
        //lost. The save dialog only asked about overwriting `path`, so an appended name never replaces an existing file.
        internal static string BinSavePath(string path, System.Func<string, bool> exists)
        {
            if (IsBinFile(path))
                return path;
            string result = path + ".bin";
            for (int i = 1; exists(result); i++)
                result = path + "_" + i + ".bin";
            return result;
        }

        internal static bool IsValidTuneLength(int length) => length >= FlashLayout.TuneMinLength && length <= FlashLayout.TuneMaxLength;
        internal static bool IsValidFullFlashLength(int length) => length == FlashLayout.FullFlashLength;
        internal static bool IsValidMpcLength(int length) => length == FlashLayout.MpcLength;

        //Image used for a tune flash: the slice at 0x40000 when the "full bin" box is ticked or the file is larger than
        //0x40000 (a full flash), otherwise the whole file. Always a copy.
        internal static byte[] SelectTuneImage(byte[] file, bool fullBinTicked)
        {
            if (fullBinTicked || file.Length > FlashLayout.ParameterOffsetInFullFlash)
                return file.Skip(FlashLayout.ParameterOffsetInFullFlash).Take(FlashLayout.ParameterLength).ToArray();
            return file.ToArray();
        }
    }

    internal readonly struct FlashPacket
    {
        internal FlashPacket(uint address, int length, byte[] data) { Address = address; Length = length; Data = data; }
        internal uint Address { get; }   //DME address of the first data byte
        internal int Length { get; }     //data bytes in this packet
        internal byte[] Data { get; }    //21-byte header + data + 0x03, as sent to flash_schreiben
    }

    //Pure helpers pulled out of MainWindow so they can be unit tested without a DME or a window.
    internal static class FlashProtocol
    {
        internal const int FlashChunkSize = 0xFD;
        internal const uint ReadChunkSize = 254;
        //How many times one read chunk is requested before the read is abandoned (reads only; flash writes are never retried here)
        internal const int ReadChunkAttempts = 5;

        //The DME uses the last 4 bytes of the serial number in the authentication message.
        //The reply from "seriennummer_lesen" (_TEL_ANTWORT) ends with a checksum byte, so take the 4 bytes before it.
        internal static byte[] ExtractSerialNumber(byte[] serialReply)
        {
            return serialReply.Skip(serialReply.Length - 5).Take(4).ToArray();
        }

        //flash_loeschen. See the EDIABAS comments on the job for the layout.
        //Length doesn't really matter for erases: erasing anything in the program space erases the entire program space,
        //and anything in the parameter space erases the entire parameter space.
        internal static byte[] BuildEraseCommand(uint blockStart, uint blockLength)
        {
            byte[] eraseCommand = new byte[22];
            eraseCommand[0] = 1;
            eraseCommand[4] = 0xFE;
            BitConverter.GetBytes(blockStart).CopyTo(eraseCommand, 17);  //Start address
            BitConverter.GetBytes(blockLength).CopyTo(eraseCommand, 13); //Length
            return eraseCommand;
        }

        //flash_schreiben_adresse / flash_schreiben_ende
        internal static byte[] BuildFlashAddressCommand(uint blockStart, uint blockLength)
        {
            byte[] flashAddressSet = new byte[22];
            flashAddressSet[0] = 1;
            flashAddressSet[21] = 3;
            BitConverter.GetBytes(blockStart).CopyTo(flashAddressSet, 17);
            BitConverter.GetBytes(blockLength).CopyTo(flashAddressSet, 13);
            return flashAddressSet;
        }

        //flash_schreiben packets for [blockStart, blockEnd], reading the data from offset 0 of 'data'.
        //Every packet carries FlashChunkSize bytes except the last, which carries the remainder.
        internal static IEnumerable<FlashPacket> BuildFlashPackets(byte[] data, uint blockStart, uint blockEnd)
        {
            uint blockStartOrig = blockStart;
            uint blockLength = blockEnd - blockStart + 1;

            byte[] flashHeader = new byte[21];
            byte[] three = { 3 };
            int flashSegLength = FlashChunkSize;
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

                byte[] packet = flashHeader.Concat(data.Skip((int)(blockStart) - (int)blockStartOrig).Take(flashSegLength)).Concat(three).ToArray();
                yield return new FlashPacket(blockStart, flashSegLength, packet);

                blockStart += (uint)flashSegLength;
                blockLength -= (uint)flashSegLength;
            }
        }

        //Percent done after the last written address. A single-byte block has blockEnd == blockStartOrig, which used to divide by zero.
        internal static uint FlashProgress(uint nextBlockStart, uint blockStartOrig, uint blockEnd)
        {
            uint span = blockEnd - blockStartOrig;
            if (span == 0)
                return 100;
            return (nextBlockStart - blockStartOrig) * 100 / span;
        }

        //speicher_lesen_ascii chunks for the inclusive range [start, end]
        internal static IEnumerable<(uint Start, uint Length)> PlanReadChunks(uint start, uint end)
        {
            uint length = end - start + 1;
            uint lengthRemaining = length;
            uint segLength = ReadChunkSize;
            uint bytesRead = 0;

            while (bytesRead < length)
            {
                if (lengthRemaining < segLength)
                    segLength = lengthRemaining;
                yield return (start, segLength);

                bytesRead += segLength;
                start = start + segLength;
                lengthRemaining = lengthRemaining - segLength;
            }
        }

        internal static string BuildReadArgument(string memSegment, uint start, uint length)
        {
            return memSegment + ";" + start + ";" + length;
        }
    }
}
