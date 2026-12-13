using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

using EdiabasLib;

namespace MS45_Flasher
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {

        public MainWindow()
        {
            InitializeComponent();
        }


        private async void IdentifyDME_Click(object sender, RoutedEventArgs e)
        {
            UpdateProgressBar(0);
            await RunGuarded("Identify", () => IdentDME());
        }

        private async void LoadSGBD_Click(object sender, RoutedEventArgs e)
        {
            await RunGuarded("Load SGBD", showActivity: false, action: async () =>
            {
                string fileName = await Dialogs.OpenFileAsync(this, Global.ecuPath, Dialogs.SgbdFileTypes);
                if (fileName != null)
                {
                    Global.ecuPath = System.IO.Path.GetDirectoryName(fileName);
                    Global.sgbd = System.IO.Path.GetFileName(fileName);
                }
            });
        }

        private async void ReadTune_Click(object sender, RoutedEventArgs e)
        {
            await RunGuarded("Read", ReadDME);
        }

        private async void LoadFile_Click(object sender, RoutedEventArgs e)
        {
            UpdateProgressBar(0);
            await RunGuarded("Load", LoadFile_1, showActivity: false);
        }

        private async void LoadFile2_Click(object sender, RoutedEventArgs e)
        {
            UpdateProgressBar(0);
            await RunGuarded("Load", LoadFile_2, showActivity: false);
        }

        private async void FlashData_Click(object sender, RoutedEventArgs e)
        {
            await RunGuarded("Flash", FlashDME_Data);
        }

        private async void FlashProgram_Click(object sender, RoutedEventArgs e)
        {
            await RunGuarded("Flash", Flashfull);
        }

        private async void FixChecksums_Click(object sender, RoutedEventArgs e)
        {
            UpdateProgressBar(0);
            await RunGuarded("Fix checksums", FixChecksumsAndReload, showActivity: false);
        }

        //Writes <name>_fixed.bin next to the loaded file and loads it in its place, through the same checks as Load File.
        //No DME is involved; the MPC file is never changed.
        private async Task FixChecksumsAndReload()
        {
            string input = Global.Session.FlashFilePath;
            if (!Global.Session.CanFixChecksums || input == null)
                return;
            string mpcPath = Global.Session.MpcFilePath;
            string output = ChecksumReport.FixedPath(input);
            if (File.Exists(output) && !await Dialogs.ConfirmAsync(this, "Fix checksums",
                    Path.GetFileName(output) + " already exists. Overwrite it?"))
                return;

            var (fix, _) = await Task.Run(() => ChecksumReport.FixToFile(input, output, mpcPath));
            if (fix.Fixed == null)   //the file changed on disk since it was loaded
            {
                SetStatus("Checksums not fixed");
                await Dialogs.ShowMessageAsync(this, "Fix checksums", fix.Format());
                return;
            }

            LoadResult result = await Global.Session.LoadFlashFile(output, File.ReadAllBytes(output), FullBin_CheckBox.IsChecked == true,
                question => Dialogs.ConfirmAsync(this, "Warning", question));
            RefreshButtons();
            if (result.Outcome != LoadOutcome.Loaded)
            {
                SetStatus("Saved " + Path.GetFileName(output) + ", but it was not loaded");
                if (result.Message != null)
                    await Dialogs.ShowMessageAsync(this, "Fix checksums", result.Message);
                return;
            }

            ChecksumResult check = Global.Session.Checksums;
            string changed = string.Join("\n", fix.Fixes.Where(f => f.Changed).Select(f => "  " + f.Name + " at 0x" + f.Offset.ToString("X")));
            SetStatus(check.AllOk
                ? "Fixed checksums saved to " + Path.GetFileName(output) + " and loaded" + (Global.Session.CanFlashTune ? " -- ready to flash" : "")
                : "Saved and loaded " + Path.GetFileName(output) + ", but the checksums are still wrong");
            await Dialogs.ShowMessageAsync(this, "Fix checksums",
                "Saved " + output + "\n\nCorrected:\n" + changed + (check.AllOk ? "" : "\n\n" + check.Format()));
        }

        //True while an operation (ident, read, load, flash) is running. EdiabasLib shares ONE static serial port between all
        //EdiabasNet instances and closing any of them closes it, so a second operation started mid-flash would cut the
        //connection after the erase. While busy every control is disabled and every handler refuses to start.
        private bool _busy;

        //An exception escaping an async void handler terminates the app; report it instead
        //showActivity: animate the progress bar while the operation talks to the DME (off for file dialogs)
        private async Task RunGuarded(string operation, Func<Task> action, bool showActivity = true)
        {
            if (_busy)
            {
                SetStatus("Busy -- wait for the current operation to finish");
                return;
            }
            _busy = true;
            RefreshButtons();
            if (showActivity)
                ShowActivity();
            //Operations that talk to the DME (the ones with showActivity) get the cable's latency timer at 1 ms for their
            //duration only; the old value is put back afterwards for other programs that use the same cable
            LatencyTimer latency = showActivity ? LatencyTimer.Apply(Global.Port) : null;
            if (latency?.Message != null)
            {
                Console.Error.WriteLine(latency.Message);
                SetStatus(latency.Message);
            }
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(operation + " failed: " + ex);
                SetStatus(operation + " failed: " + ex.Message);
                await Dialogs.ShowMessageAsync(this, "Error", operation + " failed:\n\n" + ex.Message);
            }
            finally
            {
                latency?.Dispose();
                _busy = false;
                StopActivity();
                RefreshButtons();
            }
        }

        private void SetStatus(string text)
        {
            Dispatcher.UIThread.Invoke(() => statusTextBlock.Text = text);
        }

        private void FullBin_CheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;
            Global.Session.ClearLoadedFiles();
            UpdateProgressBar(0);
            statusTextBlock.Text = null;
            RefreshButtons();
        }

        //flashResult: set when called straight after a flash. The DME is probably still rebooting, so wait 5 s before each of up to
        //3 ident attempts, and keep the flash result on screen instead of replacing it with an ident message.
        private async Task IdentDME(string flashResult = null)
        {
            Global.Session.BeginIdent();
            RefreshButtons();
            DMEType_Box.Content = null;
            HWRef_Box.Content = null;
            SWRef_Box.Content = null;
            programStatus_Box.Content = null;
            VIN_Box.Content = null;
            diagProtocol_Box.Content = null;

            //Straight after a flash the DME is probably still restarting: wait 5 s, try, and on failure wait 5 s and try again,
            //3 attempts in all. A normal ident is a single attempt.
            int attempts = flashResult != null ? 3 : 1;
            (string vin, string hwRef, string swRef, string programmingStatus, string diagProtocol, bool complete) ident = default;
            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                if (flashResult != null)
                {
                    SetStatus(flashResult + " -- waiting for the DME to restart (identify attempt " + attempt + " of " + attempts + ")");
                    await Task.Delay(5000);
                }

                //Blocking EDIABAS jobs run off the UI thread so the window stays responsive
                ident = await Task.Run(() =>
                {
                    using (EdiabasNet ediabas = StartEdiabas())
                    {
                        //VIN and SW ref may legitimately be unreadable (e.g. a DME whose tune flash failed and needs recovering),
                        //so they don't block ident. A blank SW ref makes the tune match check warn instead.
                        ExecuteJob(ediabas, "aif_lesen", string.Empty);
                        string vin = GetResult_String("AIF_FG_NR", ediabas.ResultSets);

                        ExecuteJob(ediabas, "hardware_referenz_lesen", string.Empty);
                        string hwRef = GetResult_String("HARDWARE_REFERENZ", ediabas.ResultSets);

                        ExecuteJob(ediabas, "daten_referenz_lesen", string.Empty);
                        string swRef = GetResult_String("DATEN_REFERENZ", ediabas.ResultSets);

                        ExecuteJob(ediabas, "flash_programmier_status_lesen", string.Empty);
                        string programmingStatus = GetResult_String("FLASH_PROGRAMMIER_STATUS_TEXT", ediabas.ResultSets);

                        bool complete = ExecuteJob(ediabas, "DIAGNOSEPROTOKOLL_LESEN", string.Empty);
                        string diagProtocol = GetResult_String("DIAG_PROT_IST", ediabas.ResultSets);
                        return (vin, hwRef, swRef, programmingStatus, diagProtocol, complete);
                    }
                });

                //Complete, supported ident = done; otherwise try again if attempts are left
                if (ident.complete && FlashSession.DmeType(ident.hwRef) != FlashSession.DmeType(null))
                    break;
            }

            DMEType_Box.Content = FlashSession.DmeType(ident.hwRef);
            HWRef_Box.Content = ident.hwRef;
            SWRef_Box.Content = ident.swRef;
            programStatus_Box.Content = ident.programmingStatus;
            VIN_Box.Content = ident.vin;
            diagProtocol_Box.Content = ident.diagProtocol;

            IdentOutcome outcome = Global.Session.CompleteIdent(ident.vin, ident.hwRef, ident.swRef, ident.diagProtocol, ident.complete);
            RefreshButtons();

            string prefix = flashResult != null ? flashResult + " -- " : "";
            if (outcome == IdentOutcome.Failed)
                SetStatus(prefix + "Identification failed -- check cable and ignition, wait a few seconds, then identify again");
            else if (outcome == IdentOutcome.Unsupported)
                SetStatus(prefix + "Unsupported DME");
            else if (outcome == IdentOutcome.IdentifiedFilesCleared)
                SetStatus(prefix + "A different DME was identified -- loaded files were cleared, load them again");
            else if (flashResult != null)
                SetStatus(flashResult);
        }

        //Mirror what the session allows onto the buttons. While an operation is running nothing is allowed.
        private void RefreshButtons()
        {
            FlashSession session = Global.Session;
            bool idle = !_busy;
            IdentifyDME.IsEnabled = idle;
            LoadSGBD.IsEnabled = idle;
            ReadTune.IsEnabled = idle && session.CanRead;
            LoadFile.IsEnabled = idle && session.CanLoad;
            FullBin_CheckBox.IsEnabled = idle && session.CanLoad;
            LoadFile2.IsEnabled = idle && session.CanLoad && FullBin_CheckBox.IsChecked == true;
            FlashDME.IsEnabled = idle && session.CanFlashTune;
            FlashProgram.IsEnabled = idle && session.CanFlashProgram;
            FixChecksums.IsEnabled = idle && session.CanFixChecksums;
        }

        //Last line of defence: files are only match-checked when loaded, so refuse to flash if the DME has changed since
        private bool LoadedFilesMatchCurrentDME()
        {
            if (Global.Session.FilesMatchCurrentIdentity())
                return true;
            SetStatus("The identified DME has changed since the file was loaded -- identify the DME and load the file again");
            return false;
        }

        private async Task LoadFile_1()
        {
            string fileName = await Dialogs.OpenFileAsync(this, System.IO.Path.GetDirectoryName(System.AppDomain.CurrentDomain.BaseDirectory), Dialogs.BinaryFileTypes);
            if (fileName == null)
            {
                Global.Session.CancelFlashFileLoad();
                RefreshButtons();
                return;
            }

            LoadResult result = await Global.Session.LoadFlashFile(fileName, File.ReadAllBytes(fileName), FullBin_CheckBox.IsChecked == true,
                question => Dialogs.ConfirmAsync(this, "Warning", question));
            await ShowLoadResult(result, fileName);
        }

        private async Task LoadFile_2()
        {
            string fileName = await Dialogs.OpenFileAsync(this, System.IO.Path.GetDirectoryName(System.AppDomain.CurrentDomain.BaseDirectory), Dialogs.BinaryFileTypes);
            if (fileName == null) //Cancelled -- previously this could crash with no MPC loaded
                return;

            LoadResult result = await Global.Session.LoadMpcFile(fileName, File.ReadAllBytes(fileName),
                question => Dialogs.ConfirmAsync(this, "Warning", question));
            await ShowLoadResult(result, fileName);
        }

        private async Task ShowLoadResult(LoadResult result, string fileName)
        {
            RefreshButtons();
            if (result.Outcome == LoadOutcome.Declined)
                return;
            if (result.Outcome != LoadOutcome.Loaded)
            {
                SetStatus(result.Message);
                if (result.Outcome != LoadOutcome.InvalidLength)
                    await Dialogs.ShowMessageAsync(this, "Error", result.Message);
                return;
            }

            string loaded = "Loaded " + Path.GetFileName(fileName);
            ChecksumResult check = Global.Session.Checksums;
            if (check == null)   //MPC file only: nothing to check until the flash file is loaded
                SetStatus(loaded);
            else if (check.AllOk)
                SetStatus(loaded + " -- checksums OK");
            else
            {
                SetStatus(loaded + (Global.Session.CanFixChecksums
                    ? " -- checksums wrong, press Fix Checksums"
                    : " -- checksums wrong and can't be fixed: " + Global.Session.ChecksumFixError));
                await Dialogs.ShowMessageAsync(this, "Checksums", check.Format());
            }
        }

        //All three post at the same priority, so they apply in the order they were called

        //Real progress (reads and flash writes): show the percentage
        private void UpdateProgressBar(uint progress)
        {
            Dispatcher.UIThread.Post(() =>
            {
                ProgressDME.IsIndeterminate = false;
                ProgressDME.ShowProgressText = true;
                ProgressDME.Value = progress;
            }, DispatcherPriority.Background);
        }

        //A step with no progress to report (ident, security access, erase, checks after a flash): show the busy animation
        private void ShowActivity()
        {
            Dispatcher.UIThread.Post(() =>
            {
                ProgressDME.ShowProgressText = false;
                ProgressDME.IsIndeterminate = true;
            }, DispatcherPriority.Background);
        }

        //Operation finished, or waiting for the user: stop the animation and leave the last value showing
        private void StopActivity()
        {
            Dispatcher.UIThread.Post(() =>
            {
                ProgressDME.IsIndeterminate = false;
                ProgressDME.ShowProgressText = true;
            }, DispatcherPriority.Background);
        }




        //Read, Write, Erase

        //Keeps the system awake for a whole read/flash (including erase and post-flash checks). Null if it can't be done and the user declined.
        private async Task<SleepInhibitor> AcquireSleepLock(string why, bool required)
        {
            SleepInhibitor inhibitor = SleepInhibitor.Acquire(why);
            if (!inhibitor.IsActive && required)
            {
                bool carryOn = await Dialogs.ConfirmAsync(this, "Warning",
                    "Could not stop the computer from going to sleep (systemd-inhibit failed). If it sleeps mid-flash the DME can be left unusable.\n\nContinue anyway?");
                if (!carryOn)
                {
                    inhibitor.Dispose();
                    return null;
                }
            }
            return inhibitor;
        }

        //Best effort: take the DME back out of programming mode / 115200 baud after a failed operation, so the next ident can work
        private void RestoreDefaultSession(EdiabasNet ediabas)
        {
            if (Global.diagProtocol == "BMW-FAST")
                return;
            if (ExecuteJob(ediabas, "diagnose_mode", "DEFAULT;PC9600"))
                ExecuteJob(ediabas, "SET_PARAMETER", ";9600");
        }

        private async Task ReadDME() //Could probably simplify this by separating full and partial reads. Might make it easier to add RAM dumping in the future.
        {
            bool full = FullBin_CheckBox.IsChecked == true;
            byte[] memoryDump = null;
            byte[] mpcDump = null;

            using SleepInhibitor sleepLock = await AcquireSleepLock("Reading DME", required: false);

            using (EdiabasNet ediabas = StartEdiabas())
            {
                if (Global.diagProtocol != "BMW-FAST")
                {
                    bool granted = false;
                    await Task.Run(() => granted = RequestSecurityAccess(ediabas));
                    if (!granted)
                    {
                        SetStatus("Security Access Denied -- nothing was read");
                        await Task.Run(() => RestoreDefaultSession(ediabas));
                        return;
                    }
                }

                SetStatus(full ? "Reading External Flash" : "Reading parameters");
                if (full)
                    await Task.Run(() => memoryDump = ReadMemory(ediabas, FlashLayout.ExternalReadStart, FlashLayout.ExternalReadEnd, FlashLayout.ExternalSegment));
                else
                    await Task.Run(() => memoryDump = ReadMemory(ediabas, FlashLayout.ParameterReadStart, FlashLayout.ParameterReadEnd, FlashLayout.ExternalSegment));

                if (memoryDump != null && full)
                {
                    SetStatus("Reading Internal Flash");
                    await Task.Run(() => mpcDump = ReadMemory(ediabas, FlashLayout.MpcReadStart, FlashLayout.MpcReadEnd, FlashLayout.MpcSegment));
                }

                ShowActivity();
                await Task.Run(() => RestoreDefaultSession(ediabas));
                StopActivity();

                //A failed or short read must never be offered for saving: it would look like a complete backup
                if (memoryDump == null || (full && mpcDump == null))
                {
                    SetStatus("Read failed -- nothing was saved. Check the cable and ignition, and that the cable's USB latency timer is 1 ms, then try again");
                    return;
                }

                SetStatus("Read complete");
                string saveDirectory = System.IO.Path.GetDirectoryName(System.AppDomain.CurrentDomain.BaseDirectory);
                string baseName = Global.VIN + "_" + Global.HW_Ref;

                await SaveDump(saveDirectory, full ? baseName + "_Flash" : baseName, memoryDump);
                if (full)
                    await SaveDump(saveDirectory, baseName + "_MPC", mpcDump);
            }
        }

        private async Task SaveDump(string directory, string suggestedName, byte[] data)
        {
            try
            {
                string fileName = await Dialogs.SaveFileAsync(this, directory, suggestedName, Dialogs.BinaryFileTypes);
                if (fileName != null)
                    File.WriteAllBytes(FileRules.BinSavePath(fileName, File.Exists), data);
            }
            catch (Exception ex)
            {
                Console.WriteLine("Exception caught in process: {0}", ex);
                await Dialogs.ShowMessageAsync(this, "Error", "Error trying to save file: " + ex.Message);
            }
        }

        //Returns the complete range, or null if any chunk failed or came back the wrong size
        private byte[] ReadMemory(EdiabasNet ediabas, uint start, uint end, string MemSegment)
        {
            uint length = end - start + 1;
            byte[] dump = new byte[length];
            uint bytesRead = 0;

            foreach (var chunk in FlashProtocol.PlanReadChunks(start, end))
            {
                //Reads change nothing on the DME, so a chunk lost to line noise (EDIABAS_IFH_0003) is simply asked for again
                byte[] data = null;
                for (int attempt = 1; attempt <= FlashProtocol.ReadChunkAttempts && data == null; attempt++)
                {
                    if (!ExecuteJob(ediabas, "speicher_lesen_ascii", FlashProtocol.BuildReadArgument(MemSegment, chunk.Start, chunk.Length)))
                        continue;
                    data = GetResult_ByteArray("DATEN", ediabas.ResultSets);
                    if (data != null && data.Length != chunk.Length)
                        data = null; //A short reply would silently shift everything after it
                }
                if (data == null)
                {
                    Console.Error.WriteLine(MemSegment + " read failed at 0x" + chunk.Start.ToString("X") + " after " + FlashProtocol.ReadChunkAttempts + " attempts");
                    return null;
                }

                Buffer.BlockCopy(data, 0, dump, (int)bytesRead, data.Length);
                bytesRead += chunk.Length;
                UpdateProgressBar(bytesRead * 100 / length);
            }
            return dump;
        }

        private async Task FlashDME_Data()
        {
            Checksums_Signatures ChecksumsSignatures = new Checksums_Signatures();
            const int parameterLength = FlashLayout.ParameterLength; //flashStart..flashEnd below

            //Build, validate, checksum and sign the image BEFORE talking to the DME, so a bad file can never leave it erased
            if (Global.openedFlash == null)
            {
                SetStatus("No tune loaded");
                return;
            }
            if (!LoadedFilesMatchCurrentDME())
                return;

            byte[] toFlash = FileRules.SelectTuneImage(Global.openedFlash, FullBin_CheckBox.IsChecked == true);

            string layoutError = ChecksumsSignatures.ValidateParameterLayout(toFlash, parameterLength);
            if (layoutError != null)
            {
                SetStatus("Tune file rejected, nothing was erased: " + layoutError);
                return;
            }

            toFlash = ChecksumsSignatures.CorrectParameterChecksums(toFlash);
            toFlash = ChecksumsSignatures.SignMS45Parameters(toFlash);

            using SleepInhibitor sleepLock = await AcquireSleepLock("Flashing DME", required: true);
            if (sleepLock == null)
                return;

            {
                bool success = true;
                using (EdiabasNet ediabas = StartEdiabas())
                {

                    await Task.Run(() =>
                    {
                        if (!RequestSecurityAccess(ediabas))
                        {
                            success = false;
                            Dispatcher.UIThread.Invoke(() =>
                            {
                                statusTextBlock.Text = "Security Access Denied";
                            });
                        }
                    });
                    if (!success)
                    {
                        await Task.Run(() => RestoreDefaultSession(ediabas));
                        return; //Never erase without security access
                    }

                    uint eraseStart = FlashLayout.ParameterEraseStart;
                    uint eraseBlock = FlashLayout.ParameterEraseBlock;
                    uint flashStart = FlashLayout.ParameterFlashStart;
                    uint flashEnd = FlashLayout.ParameterFlashEnd;


                    if (Global.diagProtocol == "BMW-FAST")
                    {
                        if (!ExecuteJob(ediabas, "normaler_datenverkehr", "nein;nein;ja"))
                            return;
                        if (!ExecuteJob(ediabas, "normaler_datenverkehr", "ja;nein;nein"))
                            return;
                    }

                    Dispatcher.UIThread.Invoke(() =>
                    {
                        statusTextBlock.Text = "Erasing Flash";
                    });
                    await Task.Run(() => success = EraseECU(ediabas, eraseBlock, eraseStart));
                    if (!success)
                    {
                        await Task.Run(() => RestoreDefaultSession(ediabas));
                        return; //EraseECU has set the status text
                    }



                    Dispatcher.UIThread.Invoke(() =>
                    {
                        statusTextBlock.Text = "Flashing ECU";
                    });
                    await Task.Run(() => success = FlashBlock(ediabas, toFlash, flashStart, flashEnd));
                    ShowActivity(); //post-flash checks and ident report no progress

                    if (success)
                    {
                        await Task.Run(() =>
                        {
                            if (Global.diagProtocol != "BMW-FAST")
                            {
                                if (!ExecuteJob(ediabas, "diagnose_mode", "DEFAULT;PC9600"))
                                {
                                    success = false;
                                    return;
                                }
                                if (!ExecuteJob(ediabas, "SET_PARAMETER", ";9600"))
                                {
                                    success = false;
                                    return;
                                }
                            }
                            else
                            {
                                if (!ExecuteJob(ediabas, "diagnose_mode", "DEFAULT"))
                                {
                                    success = false;
                                    return;
                                }

                                if (!ExecuteJob(ediabas, "normaler_datenverkehr", "ja;nein;ja"))
                                {
                                    success = false;
                                    return;
                                }
                            }

                            if (!ExecuteJob(ediabas, "FLASH_PROGRAMMIER_STATUS_LESEN", String.Empty))
                            {
                                success = false;
                                return;
                            }

                            Dispatcher.UIThread.Invoke(() =>
                            {
                                statusTextBlock.Text = "Checking signature";
                            });
                            if (!ExecuteJob(ediabas, "FLASH_SIGNATUR_PRUEFEN", "Daten;64"))
                            {
                                Dispatcher.UIThread.Invoke(() =>
                                {
                                    statusTextBlock.Text = "Signature check failed";
                                });
                                success = false;

                                if (!ExecuteJob(ediabas, "STEUERGERAETE_RESET", String.Empty))
                                {
                                    return;
                                }
                                return;
                            }
                            if (!ExecuteJob(ediabas, "FLASH_PROGRAMMIER_STATUS_LESEN", String.Empty))
                            {
                                success = false;
                                return;
                            }
                            Dispatcher.UIThread.Invoke(() =>
                            {
                                statusTextBlock.Text = "Resetting ECU";
                            });
                            if (!ExecuteJob(ediabas, "STEUERGERAETE_RESET", String.Empty))
                            {
                                return;
                            }
                        });

                        if (success)
                        {

                            Dispatcher.UIThread.Invoke(() =>
                            {
                                statusTextBlock.Text = "Flash successful";
                            });

                        }
                        else
                        {
                            SetStatus(FailureText());
                        }
                    }
                    else
                    {
                        SetStatus(FailureText()); //FlashBlock has set the detail
                    }
                    if (!success)
                        await Task.Run(() => RestoreDefaultSession(ediabas));
                    await IdentDME(statusTextBlock.Text);
                    return;
                }
            }
        }

        private async Task Flashfull()
        {
            Checksums_Signatures ChecksumsSignatures = new Checksums_Signatures();
            bool success = true;

            //Build, validate, checksum and sign the image BEFORE talking to the DME, so a bad file can never leave it erased
            if (Global.openedFlash == null || Global.openedMPC == null)
            {
                SetStatus("Both the external flash and the MPC file must be loaded");
                return;
            }
            if (!LoadedFilesMatchCurrentDME())
                return;

            //Work on private copies: checksum correction and signing modify the arrays in place, and the image that is
            //signed must be exactly the one that is written
            byte[] externalImage = (byte[])Global.openedFlash.Clone();
            byte[] mpcImage = (byte[])Global.openedMPC.Clone();

            string layoutError = ChecksumsSignatures.ValidateProgramLayout(externalImage, mpcImage);
            if (layoutError != null)
            {
                SetStatus("Program files rejected, nothing was erased: " + layoutError);
                return;
            }

            byte[] toFlash = null;

            toFlash = ChecksumsSignatures.CorrectProgramChecksums(externalImage, mpcImage);
            toFlash = ChecksumsSignatures.SignMS45Program(toFlash, mpcImage).Skip(FlashLayout.ProgramOffsetInFile).Take(FlashLayout.ProgramLength).ToArray();

            using SleepInhibitor sleepLock = await AcquireSleepLock("Flashing DME", required: true);
            if (sleepLock == null)
                return;

            using (EdiabasNet ediabas = StartEdiabas())
            {

                await Task.Run(() =>
                {
                    if (!RequestSecurityAccess(ediabas))
                    {
                        success = false;
                        Dispatcher.UIThread.Invoke(() =>
                        {
                            statusTextBlock.Text = "Security Access Denied";
                        });
                    }
                });
                if (!success)
                {
                    await Task.Run(() => RestoreDefaultSession(ediabas));
                    return; //Never erase without security access
                }

                uint eraseStart = FlashLayout.ProgramEraseStart;
                uint eraseBlock = FlashLayout.ProgramEraseBlock;
                uint flashStart = FlashLayout.ProgramFlashStart;
                uint flashEnd = FlashLayout.ProgramFlashEnd;

                uint flashMPCStart = FlashLayout.MpcFlashStart;
                uint flashMPCEnd = FlashLayout.MpcFlashEnd;

                if (Global.diagProtocol == "BMW-FAST")
                {
                    if (!ExecuteJob(ediabas, "normaler_datenverkehr", "nein;nein;ja"))
                        return;
                    if (!ExecuteJob(ediabas, "normaler_datenverkehr", "ja;nein;nein"))
                        return;
                }

                Dispatcher.UIThread.Invoke(() =>
                {
                    statusTextBlock.Text = "Erasing Flash";
                });
                await Task.Run(() => success = EraseECU(ediabas, eraseBlock, eraseStart));
                if (!success)
                {
                    await Task.Run(() => RestoreDefaultSession(ediabas));
                    return; //EraseECU has set the status text
                }



                Dispatcher.UIThread.Invoke(() =>
                {
                    statusTextBlock.Text = "Flashing External Program";
                });
                await Task.Run(() => success = FlashBlock(ediabas, toFlash, flashStart, flashEnd));
                ShowActivity(); //MPC address setup (or the re-ident after a failure) reports no progress
                if (!success)
                {
                    //FlashBlock has set the status text and reset the DME; don't go on to the MPC. The external program is
                    //now erased or half written, so say so and re-identify to show the DME's state.
                    SetStatus(FailureText());
                    await IdentDME(statusTextBlock.Text);
                    return;
                }


                toFlash = mpcImage; //The same MPC that SignMS45Program hashed

                Dispatcher.UIThread.Invoke(() =>
                {
                    statusTextBlock.Text = "Flashing Internal Program";
                });

                await Task.Run(() => success = FlashBlock(ediabas, toFlash, flashMPCStart, flashMPCEnd));
                ShowActivity(); //post-flash checks and ident report no progress

                if (success)
                {
                    await Task.Run(() =>
                    {
                        if (Global.diagProtocol != "BMW-FAST")
                        {
                            if (!ExecuteJob(ediabas, "diagnose_mode", "DEFAULT;PC9600"))
                            {
                                success = false;
                                return;
                            }
                            if (!ExecuteJob(ediabas, "SET_PARAMETER", ";9600"))
                            {
                                success = false;
                                return;
                            }
                        }
                        else
                        {
                            if (!ExecuteJob(ediabas, "normaler_datenverkehr", "ja;nein;ja"))
                            {
                                success = false;
                                return;
                            }
                        }

                        if (!ExecuteJob(ediabas, "FLASH_PROGRAMMIER_STATUS_LESEN", String.Empty))
                        {
                            success = false;
                            return;
                        }

                        Dispatcher.UIThread.Invoke(() =>
                        {
                            statusTextBlock.Text = "Checking signature";
                        });
                        if (!ExecuteJob(ediabas, "FLASH_SIGNATUR_PRUEFEN", "Programm;64"))
                        {
                            Dispatcher.UIThread.Invoke(() =>
                            {
                                statusTextBlock.Text = "Signature check failed";
                            });
                            success = false;

                            if (!ExecuteJob(ediabas, "STEUERGERAETE_RESET", String.Empty))
                            {
                                return;
                            }
                            return;
                        }
                        if (!ExecuteJob(ediabas, "FLASH_PROGRAMMIER_STATUS_LESEN", String.Empty))
                        {
                            success = false;
                            return;
                        }
                        Dispatcher.UIThread.Invoke(() =>
                        {
                            statusTextBlock.Text = "Resetting ECU";
                        });
                        if (!ExecuteJob(ediabas, "STEUERGERAETE_RESET", String.Empty))
                        {
                            return;
                        }
                    });

                    if (success)
                    {

                        Dispatcher.UIThread.Invoke(() =>
                        {
                            statusTextBlock.Text = "Flash successful";
                        });
                    }
                    else
                    {
                        SetStatus(FailureText());
                    }
                }
                else
                {
                    SetStatus(FailureText()); //FlashBlock has set the detail
                }
                if (!success)
                    await Task.Run(() => RestoreDefaultSession(ediabas));
                await IdentDME(statusTextBlock.Text);
                return;
            }
        }

        //"Flash failed" plus whatever detail the failing step put in the status line
        private string FailureText()
        {
            string detail = statusTextBlock.Text;
            if (string.IsNullOrEmpty(detail))
                return "Flash failed";
            return detail.StartsWith("Flash failed") ? detail : "Flash failed (" + detail + ")";
        }

        private bool FlashBlock(EdiabasNet ediabas, byte[] toFlash, uint blockStart, uint blockEnd)
        {
            uint blockStartOrig = blockStart;
            uint blockLength = blockEnd - blockStart + 1;

            byte[] flashAddressSet = FlashProtocol.BuildFlashAddressCommand(blockStart, blockLength);
            //See ediabas comments on flash_schreiben_adresse to see details on how this array should be set

            string flashAddressJob = "flash_schreiben_adresse";
            string flashJob = "flash_schreiben";
            string flashEndJob = "flash_schreiben_ende";
            
            if (!ExecuteJob(ediabas, flashAddressJob, flashAddressSet))
            {
                Dispatcher.UIThread.Invoke(() =>
                {
                    statusTextBlock.Text = "Failed to set flash address";
                });
                return false;
            }

            foreach (FlashPacket packet in FlashProtocol.BuildFlashPackets(toFlash, blockStartOrig, blockEnd))
            {
                if (!ExecuteJob(ediabas, flashJob, packet.Data)) //See Ediabas comments for details on what the flash message should look like
                {
                    Dispatcher.UIThread.Invoke(() =>
                    {
                        statusTextBlock.Text = "Flash failed at 0x" + packet.Address.ToString("X") + ". Resetting DME.";
                    });
                    if (!ExecuteJob(ediabas, "STEUERGERAETE_RESET", String.Empty))
                    {
                        Dispatcher.UIThread.Invoke(() =>
                        {
                            statusTextBlock.Text = "Error Resetting ECU";
                        });
                        return false;
                    }
                    return false;
                }

                UpdateProgressBar(FlashProtocol.FlashProgress(packet.Address + (uint)packet.Length, blockStartOrig, blockEnd));
            }
            if (!ExecuteJob(ediabas, flashEndJob, flashAddressSet))
            {
                Dispatcher.UIThread.Invoke(() =>
                {
                    statusTextBlock.Text = "Failed to end flash job";
                });
                return false;
            }
            return true;
        }

        private bool EraseECU(EdiabasNet ediabas, uint blockLength, uint blockStart)
        {
            string flashEraseJob = "flash_loeschen";

            byte[] eraseCommand = FlashProtocol.BuildEraseCommand(blockStart, blockLength);
            if (!ExecuteJob(ediabas, flashEraseJob, eraseCommand))
            {
                Dispatcher.UIThread.Invoke(() =>
                {
                    statusTextBlock.Text = "Erase failed";
                });
                return false;
            }
            return true;
        }


        //Security Access
        private bool RequestSecurityAccess(EdiabasNet ediabas)
        {
            Checksums_Signatures ChecksumsSignatures = new Checksums_Signatures();

            Dispatcher.UIThread.Invoke(() =>
            {
                statusTextBlock.Text = "Requesting Security Access";
            });
            if (!ExecuteJob(ediabas, "seriennummer_lesen", string.Empty))
                return false;
            byte[] serialReply = GetResult_ByteArray("_TEL_ANTWORT", ediabas.ResultSets);
            byte[] serialNumber = FlashProtocol.ExtractSerialNumber(serialReply); //DME uses last 4 bytes of serial number in authentication message
            byte[] userID = new byte[4]; //user ID can be any 4 bytes. 
            Random rng = new Random();
            rng.NextBytes(userID); //Probably a bit wasteful to use a random number generator over pulling 4 bytes out of my ass, but whatever.

            if (!ExecuteJob(ediabas, "authentisierung_zufallszahl_lesen", "3;0x" + BitConverter.ToUInt32(userID.Reverse().ToArray(), 0).ToString("X")))//Request random number, passing the "userID" generated above as an argument
                return false;
            byte[] seed = GetResult_ByteArray("ZUFALLSZAHL", ediabas.ResultSets); //DME sends a random number


            if (!ExecuteJob(ediabas, "authentisierung_start", ChecksumsSignatures.GetSecurityAccessMessage(userID, serialNumber, seed))) //Sign message using level 3 private key. If DME decrypts successfully and it matches its own calculation, security access is granted
                return false;

            if (Global.diagProtocol != "BMW-FAST") //If not using the BMW-FAST protocol (BN2000 cars, i.e E60/E65 MS45), raise baudrate (from 9600 default) to 115200
            {                                      //Could add an option to lower baudrate for scenarios where it doesn't work. 
                                                   //On the other hand, probably shouldn't encourage flashing with an unstable connection

                if (!ExecuteJob(ediabas, "diagnose_mode", "ECUPM;PC115200")) //Request ECUProgramming mode @ baudrate 115200
                {
                    return false;
                }
                if (!ExecuteJob(ediabas, "SET_PARAMETER", ";115200")) //Sets serial port baudrate to 115200
                {
                    return false;
                }
                if (!ExecuteJob(ediabas, "ACCESS_TIMING_PARAMETER", "00;120;24;240;00")) //WinKFP does this -- not 100% sure of what it actually changes. If job is skipped, communications don't work
                                                                                         //If not set to what the specific module wants, the job doesn't execute. 
                {
                    return false;
                }

                if (!ExecuteJob(ediabas, "SET_PARAMETER", ";115200;;15"))
                {
                    return false;
                }

            }

            else //"BMW-FAST" cars communicate @ 115200 natively and don't need all those parameters set
            {
                if (!ExecuteJob(ediabas, "diagnose_mode", "ECUPM"))
                {
                    return false;
                }
            }
            return true;//Should be in ECU Programming Mode now

        }


        //The below is basically ripped straight out of example ediabaslib code
        private EdiabasNet StartEdiabas()
        {
            EdiabasNet ediabas = new EdiabasNet();
            EdInterfaceBase edInterface;
            edInterface = new EdInterfaceObd();


            ediabas.EdInterfaceClass = edInterface;
            ediabas.ProgressJobFunc = ProgressJobFunc;
            ediabas.ErrorRaisedFunc = ErrorRaisedFunc;

            ((EdInterfaceObd)edInterface).ComPort = Global.Port;

            ediabas.ArgBinary = null;
            ediabas.ArgBinaryStd = null;
            ediabas.ResultsRequests = string.Empty;

            ediabas.SetConfigProperty("EcuPath", Global.ecuPath);
            ediabas.ResultsRequests = string.Empty;

            //Without a resolved SGBD every job fails, which used to show up only as a vague "identification failed"
            try
            {
                ediabas.ResolveSgbdFile(Global.sgbd);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("ResolveSgbdFile failed: " + EdiabasNet.GetExceptionText(ex));
                ediabas.Dispose();
                throw new InvalidOperationException("Couldn't load the SGBD " + Global.sgbd + " from " + Global.ecuPath +
                    ". Put the EDIABAS Ecu files in the project's ediabas/Ecu folder, set ecuPath in the .config file, or use Load SGBD.", ex);
            }

            return ediabas;
        }

        private static void ProgressJobFunc(EdiabasNet ediabas)
        {
            string infoProgressText = ediabas.InfoProgressText;
            int infoProgressPercent = ediabas.InfoProgressPercent;
            string text = string.Empty;
            if (infoProgressPercent >= 0)
            {
                text += string.Format("{0,3}% ", infoProgressPercent);
            }
            if (infoProgressText.Length > 0)
            {
                text += string.Format("'{0}'", infoProgressText);
            }
            if (text.Length > 0)
            {
                System.Diagnostics.Debug.WriteLine("Progress: " + text);
            }
        }

        private static void ErrorRaisedFunc(EdiabasNet.ErrorCodes error)
        {
            string errorDescription = EdiabasNet.GetErrorDescription(error);
            System.Diagnostics.Debug.WriteLine("Error occured: 0x{0:X08} {1}", new object[]
            {
        (uint)error,
        errorDescription
            });
        }

        private static string GetResult_String(string resultName, List<Dictionary<string, EdiabasNet.ResultData>> resultSets)
            => EdiabasResults.GetString(resultName, resultSets);

        private static byte[] GetResult_ByteArray(string resultName, List<Dictionary<string, EdiabasNet.ResultData>> resultSets)
            => EdiabasResults.GetByteArray(resultName, resultSets);

        private static bool ExecuteJob(EdiabasNet ediabas, string Job, string Arg)
        {
            ediabas.ArgString = Arg;
            try
            {
                ediabas.ExecuteJob(Job);
            }
            catch (Exception ex)
            {
                if (ediabas.ErrorCodeLast == EdiabasNet.ErrorCodes.EDIABAS_ERR_NONE)
                {
                    System.Diagnostics.Debug.WriteLine("Job execution failed: " + EdiabasNet.GetExceptionText(ex));
                    System.Diagnostics.Debug.WriteLine("");

                }
                return false;
            }
            return (GetResult_String("JOB_STATUS", ediabas.ResultSets) == "OKAY");
        }

        private static bool ExecuteJob(EdiabasNet ediabas, string Job, byte[] Arg)
        {
            ediabas.ArgBinary = Arg;
            try
            {
                ediabas.ExecuteJob(Job);
            }
            catch (Exception ex)
            {
                if (ediabas.ErrorCodeLast == EdiabasNet.ErrorCodes.EDIABAS_ERR_NONE)
                {
                    System.Diagnostics.Debug.WriteLine("Job execution failed: " + EdiabasNet.GetExceptionText(ex));
                    System.Diagnostics.Debug.WriteLine("");
                }
                return false;
            }
            return (GetResult_String("JOB_STATUS", ediabas.ResultSets) == "OKAY");
        }
    }
}


