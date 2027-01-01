using RateController.Classes.Can;
using RateController.Forms;
using RateController.Language;
using RateController.PGNs;
using RateController.RateMap;
using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace RateController.Classes
{
    public static class Core
    {
        public static PGN229 AOGsections;
        public static PGN254 AutoSteerPGN;
        public static clsCalibrationSession CalSession;
        public static CanBridgeComm CanBridgeComm;
        public static FirmwareUpdater FirmwareUpdate;     // set while a firmware update runs (frmFirmwareUpdate)
        public static PGN208 GPS;
        public static PGN238 MachineConfig;
        public static PGN239 MachineData;
        public static frmMainBase MainForm;     // frmMain, or frmIsobusMain in ISOBUS mode
        public static PGN32700 ModuleConfig;
        public static PGN32507 SensorPins;
        public static PGN32401 ModulesStatus;
        public static PGN32403 ModulesBoardID;
        public static clsPgnLog PgnLog = new clsPgnLog();     // every link's PGN traffic (PGN_Log_Design.md)
        public static PGN32402 PgnPidLog;
        public static PidLogger PidLogger;
        public static clsProducts Products;
        public static clsAlarm RCalarm;
        public static clsRelays RelayObjects;
        public static PGN32501[] RelaySettings;
        public static PGN32296 ScaleIndicator;
        public static clsSectionControl SectionControl;
        public static clsOffsets Offsets;   // product fore/aft offsets: distance and AOG's section record (Product_Offsets_Edit_List.md)
        public static clsRateAdjustController RateAdjustController;
        public static clsSections Sections;
        public static clsOutputs Outputs;   // each product's outputs and switches per section (Outputs page, Session_2026-12-20.md)
        public static clsTaskControllerRate TCrate;
        public static PGN235 SectionsPGN;
        public static PGN32618 SwitchBox;
        public static clsTools Tls = new clsTools();
        public static UDPComm UDPaog;
        public static clsElevationLog ElevationLog;
        public static clsGpsListener GpsListener;           // PGN 214, for the elevation log
        public static UDPComm UDPmodules;
        public static clsVirtualSwitchBox vSwitchBox;
        public static clsWebServer WebServer;
        public static PGN32504 WheelSpeed;
        public static clsZones Zones;
        public static bool IsRestarting { get; private set; }
        public static bool IsShuttingDown { get; private set; }
        public static bool IsUserExitRequested { get; private set; }

        #region private variables

        private static DateTime cStartTime;
        private static System.Windows.Forms.Timer MainTimer;

        #endregion private variables

        #region events

        public static event EventHandler AppExit;

        public static event EventHandler ColorChanged;

        public static event EventHandler ProfileChanged;

        public static event EventHandler RestoreMain;

        public static event EventHandler UpdateStatus;

        public static event EventHandler ModuleDataReceived;

        #endregion events

        public static bool AppShutDown(FormClosingEventArgs e)
        {
            bool Result = false;

            if (IsUserExitRequested || IsRestarting || e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing)
            {
                IsShuttingDown = true;

                SafeTry(() => MainTimer.Enabled = false);
                SafeTry(() => TCrate?.Dispose());
                SafeTry(() => UDPaog.Stop());
                SafeTry(() => GpsListener?.Stop());
                SafeTry(() => UDPmodules.Stop());

                SafeTry(() => CanBridgeComm?.Stop());
                SafeTry(() => PgnLog.Flush());
                SafeTry(() => WebServer?.Stop());
                SafeTry(() => CalSession?.Close());     // restores calibrating products before the app saves and exits

                SafeTry(() => SafeEvent.Raise(AppExit));
                SafeTry(() => Sections.Save());
                SafeTry(() => LogRunTime());
                Result = true;
            }

            return Result;
        }

        public static void ChangeProfile(string NewProfile)
        {
            CalSession?.Close();    // restore calibrating products into the profile they came from
            bool FileOpened = false;
            FileOpened = OpenFile(NewProfile);
            if (!FileOpened) FileOpened = OpenFile(Props.ProfilesFolder + "\\Default\\Default.rcs");

            if (FileOpened)
            {
                SafeEvent.Raise(ProfileChanged);

                // The new profile brings its own product Enabled flags, which decide
                // whether a product display window should be up.
                Props.DisplayProducts();
            }
            else
            {
                MessageBox.Show("The application must shut down due to an unexpected error.",
                    "Fatal Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Application.Exit();
            }
        }

        public static void Initialize(frmMainBase frm)
        {
            try
            {
                MainForm = frm;

                if (Tls.PrevInstance()) Application.Exit();

                Props.CheckFolders();
                Props.OpenFile(Props.CurrentFile);

                // Restore the main window position here, as soon as the app properties are loaded
                // (OpenFile loads them) and before anything below can open a floating display form.
                // Those forms latch onto the main form by testing whether they overlap it, so they
                // must see its saved position, not the default one it was created at.
                Props.LoadFormLocation(MainForm);

                AutoSteerPGN = new PGN254();
                SectionsPGN = new PGN235();
                MachineConfig = new PGN238();
                MachineData = new PGN239();

                SwitchBox = new PGN32618();
                ModulesStatus = new PGN32401();
                ModulesBoardID = new PGN32403();
                PgnPidLog = new PGN32402();
                PidLogger = new PidLogger();
                // LogPID persists across restarts and already sets PGN 32500 bit 5 (module sends
                // PGN 32402), so start the CSV writer here too - otherwise logging only began when
                // the help page opened and fired ckPidLog.CheckedChanged.
                if (Props.LogPID) PidLogger.Start();

                Sections = new clsSections();
                Outputs = new clsOutputs();     // the default rows until a profile is opened
                RCalarm = new clsAlarm();

                Products = new clsProducts();
                Products.Load();
                CalSession = new clsCalibrationSession();

                // speed source left on simulated by an interrupted calibration run
                if (Enum.TryParse(Props.GetAppProp(clsCalibrationSession.SpeedRestoreKey), out SpeedType StartSpeed))
                {
                    Props.SpeedMode = StartSpeed;
                    Props.SetAppProp(clsCalibrationSession.SpeedRestoreKey, "");
                    Props.WriteErrorLog("Core/Initialize: speed source restored after an interrupted calibration");
                }

                RelayObjects = new clsRelays();

                RelaySettings = new PGN32501[Props.MaxModules];
                for (int i = 0; i < Props.MaxModules; i++)
                {
                    RelaySettings[i] = new PGN32501(i);
                }

                vSwitchBox = new clsVirtualSwitchBox();
                Zones = new clsZones();
                ModuleConfig = new PGN32700();
                SensorPins = new PGN32507();
                AOGsections = new PGN229();
                SectionControl = new clsSectionControl();
                Offsets = new clsOffsets();
                RateAdjustController = new clsRateAdjustController();
                ScaleIndicator = new PGN32296();
                GPS = new PGN208();
                WheelSpeed = new PGN32504();

                ChangeProfile(Props.CurrentFile);

                ParcelManager.Initialize();
                JobManager.Initialize();
                MapController.Initialize();
                Props.JobCollector.Enabled = true;

                UDPaog = new UDPComm(MainForm, 17777, 15555, 1460, "UDPaog", "127.255.255.255");        // AOG
                UDPmodules = new UDPComm(MainForm, 29999, 28888, 1480, "UDPmodules", "", true);         // arduino, also sends to subnets modules are heard on
                CanBridgeComm = new CanBridgeComm();

                UDPmodules.Start();
                if (!UDPmodules.IsRunning)
                {
                    Props.ShowMessage("UDPnetwork failed to start.", "", 3000, true, true);
                }

                UDPaog.Start();
                if (!UDPaog.IsRunning)
                {
                    Props.ShowMessage("UDPagio failed to start.", "", 3000, true, true);
                }

                ElevationLog = new clsElevationLog();
                GpsListener = new clsGpsListener(MainForm, ElevationLog.ParseByteData);
                GpsListener.Start();        // failure is logged only

                if (Props.CanEnabled)
                {
                    CanBridgeComm.Start(Props.CurrentCanDriver, Props.CanPort);
                }

                WebServer = new clsWebServer();
                // phone remote switches, failure is logged only. Not in ISOBUS mode: no switch box there and calibration
                // is on the VT. The object stays for the tablet hotspot (a mode change restarts the app).
                if (!Props.IsobusMode) WebServer.Start(Props.WebServerPort);
                if (Props.TabletHotspot)
                {
                    WebServer.HotspotAsync("start", null);     // Windows doesn't keep it across a reboot, watchdog keeps it on
                }
                else
                {
                    WebServer.HotspotAsync("status", null);    // a hotspot already on is adopted (clsWebServer.ApplyHotspot)
                }

                Props.DisplayPressure();
                Props.DisplayProducts();
                //Props.DisplayMapPreview();

                // UI thread timer: product updates and saves must not run alongside received packets and edits
                MainTimer = new System.Windows.Forms.Timer();
                MainTimer.Interval = 1000;
                MainTimer.Tick += MainTimer_Tick;
                MainTimer.Enabled = true;

                TCrate = new clsTaskControllerRate();      // products set to a task controller unit only
                TCrate.Start();

                Props.WriteActivityLog("Started", true);
                cStartTime = DateTime.Now;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not start: " + ex.Message, "Fatal Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Application.Exit();
            }
        }

        public static void RaiseModuleDataReceived()
        {
            SafeEvent.Raise(ModuleDataReceived);
        }

        public static void RaiseColorChanged()
        {
            SafeEvent.Raise(ColorChanged);
        }

        public static void SetMainDisplay(bool ShowNormal)
        {
            if (ShowNormal)
            {
                Props.SaveFormLocation(MainForm.MainMini);
                MainForm.MainMini.Hide();
                MainForm.WindowState = FormWindowState.Normal;
                SafeEvent.Raise(RestoreMain);
            }
            else
            {
                MainForm.MainMini.Show();
                MainForm.WindowState = FormWindowState.Minimized;
            }
        }

        public static void RequestRestart()
        {
            IsRestarting = true;
            Program.ReleaseInstanceLock();
            Application.Restart();
        }

        public static void RequestUserExit()
        {
            bool Result = false;

            if (!Products.Connected())
            {
                Result = true;
            }
            else
            {
                using (var Hlp = new frmMsgBox("Confirm Exit?", "Exit", true))
                {
                    Hlp.TopMost = true;
                    Hlp.ShowDialog();
                    Result = Hlp.Result;
                }
            }

            if (Result)
            {
                IsUserExitRequested = true;
                Application.Exit();
            }
        }
        public static void SendRateSettings()
        {
            foreach (clsProduct Prd in Products.Items)
            {
                if (Prd.Enabled) Prd.ModuleRateSettings.Send();
            }
        }
        public static void SendRelays()
        {
            for (int i = 0; i < Props.MaxModules; i++)
            {
                if (ModulesStatus.Connected(i)) RelaySettings[i].Send();
            }
        }

        public static string ModuleConfigDescription()
        {
            // identifies which module the config pages (Config/Comm/Pins/Relay Pins/Valves)
            // are editing: ID, board label while the module is reporting one, connection state
            byte id = ModuleConfig.GetData()[2];
            string Result = "Module " + id.ToString();
            // only what the board itself is reporting now (its description, or its MAC label):
            // the cache keeps the last board's label after an ID change, a board that sends
            // none (Nano) never replaces it, and the app's saved description belongs to the
            // ID number, not the board - so nothing received means nothing shown
            string label = "";
            if (ModulesBoardID.Received(id)) label = ModulesBoardID.BoardLabel(id);
            if (label.Length > 0) Result += " - " + label;
            string state = ModulesBoardID.Rejected(id) ? Lang.lgFirmwareUpdateRequired
                : ModulesStatus.Connected(id) ? Lang.lgConnected : Lang.lgNotConnected;
            Result += "  (" + state + ")";
            return Result;
        }

        // A module is in use when a board is reporting at it, including a rejected (old
        // firmware) board, which is still physically there. A board can only be assigned to
        // a module that is not in use. A board that is powered off isn't seen (Phase 2 MAC map).
        public static bool ModuleInUse(int moduleID)
        {
            return ModulesBoardID.AnyLiveAt(moduleID) || ModulesBoardID.Rejected(moduleID);
        }

        // in use, or the target of a pending ID change: no other board may be lined up for it
        public static bool ModuleTaken(int moduleID)
        {
            PendingBoard p = PendingIDChange();
            return ModuleInUse(moduleID) || (p != null && p.NewID == moduleID);
        }

        // New board setup (design New_Board_Setup_Prompt.md): the one board a first install
        // can set up with a yes/no. Only when the board list holds nothing but this new board.
        // Boards already asked this session (Yes or No) are never asked twice. After Yes the
        // board still reports at 25 until its deferred restart, and stays live for 5 s.
        // Two or more new boards seen together are all marked asked: when one restarts after
        // its assign, the other would otherwise look like the only board.
        // No prompt for AssignHoldSeconds after any ID assign (PGN 32508): a board restarting
        // to its new ID is not live for a few seconds, and the board list looks emptier than it is.
        private static readonly HashSet<ulong> cSetupAsked = new HashSet<ulong>();
        private const double AssignHoldSeconds = 30;
        public static DateTime LastIDAssign = DateTime.MinValue;

        // set while the Comm page's WiFi setup runs (UI thread): the module joins the network at
        // ID 25 before the setup gives it its module, so no board prompt meanwhile. Its end starts
        // the same hold as an ID assign (WifiSetupEnded).
        public static bool WifiSetupRunning = false;

        public static void WifiSetupEnded()
        {
            WifiSetupRunning = false;
            LastIDAssign = DateTime.Now;
        }

        // the main form's board prompts wait: just after an ID assign, or during WiFi setup
        private static bool HoldingPrompts()
        {
            return WifiSetupRunning || (DateTime.Now - LastIDAssign).TotalSeconds < AssignHoldSeconds;
        }

        public static BoardInfo NewBoardToSetUp()
        {
            BoardInfo Result = null;
            List<BoardInfo> nb = ModulesBoardID.NewBoards();
            if (nb.Count > 1)
            {
                foreach (BoardInfo b in nb) cSetupAsked.Add(b.MAC);
            }
            bool holding = HoldingPrompts();
            if (nb.Count == 1 && !holding && !HasPendingBoards && !cSetupAsked.Contains(nb[0].MAC)
                && clsPresets.Has((ModuleTypes)nb[0].InoType))
            {
                bool other = false;
                for (int id = 0; id < Props.MaxModules && !other; id++)
                {
                    other = ModulesBoardID.AnyLiveAt(id) || ModulesBoardID.Rejected(id);
                }
                if (!other) Result = nb[0];
            }
            return Result;
        }

        public static void NewBoardSetupAsked(ulong MAC) => cSetupAsked.Add(MAC);

        // A board that has a module but is heard on a network this PC has no adapter on (e.g. set
        // up over CAN, still on the default 192.168.1, then plugged into Ethernet): it can't be
        // reached there, so the main form asks to move it (frmMain.CheckBoardNetworks). Once per
        // board per session. With an adapter on its network the app reaches it where it is, and
        // moving it is a choice left to the Boards page.
        private static readonly HashSet<ulong> cMoveAsked = new HashSet<ulong>();

        public static BoardInfo BoardToMoveNetwork()
        {
            BoardInfo Result = null;
            bool holding = HoldingPrompts();
            if (!holding && !HasPendingBoards)
            {
                for (int id = 0; id < Props.MaxModules && Result == null; id++)
                {
                    List<BoardInfo> here = ModulesBoardID.BoardsAt(id);
                    if (!ModulesBoardID.Rejected(id) && here.Count == 1 && here[0].OtherNetwork
                        && !here[0].CanStayOnNetwork && !cMoveAsked.Contains(here[0].MAC)) Result = here[0];
                }
            }
            return Result;
        }

        public static void MoveNetworkAsked(ulong MAC) => cMoveAsked.Add(MAC);

        // A board with a module whose firmware doesn't go with the app's mode (BoardInfo.ModeMismatch): it looks
        // connected but can't be controlled, so the main form says so (frmMainBase.CheckFirmwareMode). Once per board
        // per session, and again when the board was right in between.
        private static readonly HashSet<ulong> cMismatchTold = new HashSet<ulong>();

        public static BoardInfo MismatchedBoard()
        {
            BoardInfo Result = null;
            if (!HoldingPrompts() && !HasPendingBoards && FirmwareUpdate == null)
            {
                for (int id = 0; id < Props.MaxModules; id++)
                {
                    foreach (BoardInfo Brd in ModulesBoardID.BoardsAt(id))
                    {
                        if (!Brd.ModeMismatch)
                        {
                            cMismatchTold.Remove(Brd.MAC);
                        }
                        else if (Result == null && !cMismatchTold.Contains(Brd.MAC))
                        {
                            Result = Brd;
                        }
                    }
                }
            }
            return Result;
        }

        public static void MismatchTold(ulong MAC) => cMismatchTold.Add(MAC);

        // One install, one board, with firmware too old for this app (frmMain.CheckOldFirmware):
        // offer the firmware update, after which the board comes back as a new board and the new
        // board setup prompt takes over. Ethernet only, no other board, once per module per
        // session. CanUpdate: a Teensy (or a board that sent no type: an old Teensy in CommMode 2)
        // on the app's network, which the old update method reaches; any other gets a message.
        private static readonly HashSet<int> cOldFirmwareAsked = new HashSet<int>();

        public static int OldBoardToUpdate(out bool CanUpdate)
        {
            int Result = -1;
            CanUpdate = false;
            bool holding = HoldingPrompts();
            if (!Props.CanEnabled && !holding && !HasPendingBoards && FirmwareUpdate == null
                && ModulesBoardID.NewBoards().Count == 0 && !ModulesBoardID.Rejected(Props.NewModuleID))
            {
                int Old = -1;
                int OldCount = 0;
                bool Other = false;
                for (int id = 0; id < Props.MaxModules; id++)
                {
                    if (ModulesBoardID.AnyLiveAt(id)) Other = true;
                    if (ModulesBoardID.Rejected(id))
                    {
                        Old = id;
                        OldCount++;
                    }
                }
                if (!Other && OldCount == 1 && !cOldFirmwareAsked.Contains(Old))
                {
                    Result = Old;
                    ModuleTypes Type = ModulesStatus.OldFirmwareType(Old);
                    CanUpdate = (Type == ModuleTypes.unknown || Type == ModuleTypes.Teensy_Rate)
                        && ModulesBoardID.RejectedNetwork(Old) == UDPmodules.SubNet;
                }
            }
            return Result;
        }

        public static void OldFirmwareAsked(int ModuleID) => cOldFirmwareAsked.Add(ModuleID);

        // the board's own ID with the app's network, to every network so it reaches the board
        // where it is: it keeps its module and its settings, restarts and reconnects
        public static void MoveBoardNetwork(BoardInfo Brd)
        {
            UDPmodules.AllNetworks = true;
            try
            {
                new PGN32508().Send(Brd.MAC, Brd.ID, UDPmodules.SubNet);
            }
            finally
            {
                UDPmodules.AllNetworks = false;
            }
        }

        // module 0, the board's preset, then the same sends as frmMenu.SendModuleConfig.
        // MoveNetwork: the board also takes the app's module network (only asked when
        // Brd.OtherNetwork, New_Board_Any_Network.md). A board on another network is sent
        // to on every network for this Send, so its ID and settings still reach it.
        public static void SetUpNewBoard(BoardInfo Brd, frmMenu Menu, bool MoveNetwork = false)
        {
            const byte Module = 0;
            BoardInfo live = ModulesBoardID.LiveBoard(Brd.MAC);
            if (live == null || ModuleInUse(Module))
            {
                Props.ShowMessage(live == null ? Lang.lgBoardGone
                    : string.Format(Lang.lgModuleInUse, Module), "Boards", 15000);
                return;
            }
            bool other = live.OtherNetwork;
            bool hotspot = live.OnOwnHotspot;
            byte oldID = live.ID;
            string oldNetwork = live.Network;

            ModuleConfig.ModuleID = Module;
            ModuleConfig.Save();
            clsPresets.Load((ModuleTypes)live.InoType, Menu);

            UDPmodules.AllNetworks = other;
            try
            {
                new PGN32508().Send(live.MAC, Module, (other && MoveNetwork) ? UDPmodules.SubNet : null);
                SensorPins.Send();
                ModuleConfig.Send();
            }
            finally
            {
                UDPmodules.AllNetworks = false;
            }

            Menu?.HighlightUpdateButton(false);
            string msg = string.Format(Lang.lgIDSent, Module);
            if (other && !MoveNetwork) msg += " " + string.Format(Lang.lgBoardStaysOnNetwork, oldNetwork);
            Props.ShowMessage(msg, "Config", 15000);

            if (hotspot) RejoinModuleHotspot(oldID, Module);
        }

        // An ESP32's hotspot is named <APname>_<ID>_<MAC suffix>, so it is renamed when its ID
        // changes and the PC drops off it at the restart. Rejoin the new name on the adapter
        // that was on the old one. An open hotspot (the default) is rejoined in the background;
        // a secured one can't be (Windows won't give the key back), so the user is told.
        public static void RejoinModuleHotspot(byte OldID, byte NewID)
        {
            try
            {
                string tag = "_" + OldID.ToString() + "_";
                foreach (Wlan.Adapter a in Wlan.Adapters())
                {
                    Wlan.Network n = Wlan.ConnectedNetwork(a.Guid);
                    int at = (n != null && n.Ssid != null) ? n.Ssid.LastIndexOf(tag) : -1;
                    if (at > 0)
                    {
                        string newSsid = n.Ssid.Substring(0, at) + "_" + NewID.ToString() + "_"
                            + n.Ssid.Substring(at + tag.Length);
                        if (n.Secured)
                        {
                            Props.ShowMessage(string.Format(Lang.lgJoinHotspot, newSsid), "Boards", 20000);
                        }
                        else
                        {
                            Guid g = a.Guid;
                            System.Threading.Tasks.Task.Run(() => RejoinWorker(g, newSsid));
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("Core/RejoinModuleHotspot: " + ex.Message);
            }
        }

        private static void RejoinWorker(Guid Adapter, string Ssid)
        {
            // background thread: the board restarts about 1.5 s after the Send and its
            // hotspot takes a few seconds to come up under the new name
            bool ok = false;
            string err = "";
            try
            {
                System.Threading.Thread.Sleep(3000);
                Wlan.TrySetProfile(Adapter, Ssid, "", out _);
                DateTime end = DateTime.Now.AddSeconds(30);
                while (!ok && DateTime.Now < end)
                {
                    ok = Wlan.ConnectAndWait(Adapter, Ssid, Ssid, 5000, out err);
                    if (!ok)
                    {
                        Wlan.RequestScan(Adapter);
                        System.Threading.Thread.Sleep(1000);
                    }
                }
            }
            catch (Exception ex)
            {
                err = ex.Message;
            }

            try
            {
                MainForm?.BeginInvoke((Action)(() =>
                {
                    if (ok)
                    {
                        Props.WriteActivityLog("Boards: rejoined the module hotspot " + Ssid, false, true);
                    }
                    else
                    {
                        Props.WriteErrorLog("Core/RejoinWorker: " + Ssid + " " + err);
                        Props.ShowMessage(string.Format(Lang.lgJoinHotspot, Ssid), "Boards", 20000);
                    }
                }));
            }
            catch (InvalidOperationException)
            {
                // main form closing
            }
        }

        // Board changes saved on the Boards page and sent with the next Send, keyed by MAC.
        // In memory only: dropped if the app closes before Send.
        private static readonly Dictionary<ulong, PendingBoard> cPendingBoards = new Dictionary<ulong, PendingBoard>();

        public static bool HasPendingBoards => cPendingBoards.Count > 0;

        public static List<PendingBoard> PendingBoards() => new List<PendingBoard>(cPendingBoards.Values);

        public static PendingBoard PendingFor(ulong MAC)
        {
            cPendingBoards.TryGetValue(MAC, out PendingBoard Result);
            return Result;
        }

        // the one board waiting for a new ID (one per Send: Send gives settings to one module)
        public static PendingBoard PendingIDChange()
        {
            PendingBoard Result = null;
            foreach (PendingBoard p in cPendingBoards.Values)
            {
                if (p.NewID >= 0)
                {
                    Result = p;
                    break;
                }
            }
            return Result;
        }

        // NewID -1 = keep the board's ID; Description null = keep its description.
        // Nothing left to change removes the entry.
        public static void SetPending(ulong MAC, int NewID, string Description)
        {
            if (NewID < 0 && Description == null)
            {
                cPendingBoards.Remove(MAC);
            }
            else
            {
                cPendingBoards[MAC] = new PendingBoard { MAC = MAC, NewID = NewID, Description = Description };
            }
        }

        public static void ClearPending(ulong MAC)
        {
            cPendingBoards.Remove(MAC);
        }

        public static bool DuplicateModule(int moduleID)
        {
            // two boards with different MACs report this ID (PGN 32403)
            return ModulesBoardID.DuplicateID(moduleID);
        }

        public static int MaxSensorsForModule(int moduleID)
        {
            // Nano hardware (InoType 2) is 2 products; everything else (Teensy, ESP32,
            // offline/unknown) allows up to 6 so a module can be configured before it
            // is connected or flashed. Safe for old firmware: every firmware clamps
            // SensorCount to its own MaxProductCount at boot.
            int Result = 6;
            if (ModulesBoardID.ModuleType(moduleID) == 2) Result = 2;
            return Result;
        }

        public static void SendPressureGate()
        {
            PGN32505 gate = new PGN32505();
            for (int i = 0; i < Props.MaxModules; i++)
            {
                if (ModulesStatus.Connected(i)) gate.Send(i);
            }
        }

        public static int UseCanComm(bool enable)
        {
            int Result = -1;

            // Nothing is sent to the modules: a Teensy listens on both links and replies on the
            // one it hears the app on, within a few seconds. (Teensy firmware before that only
            // changes link from a Config Send, PGN 32700 byte 31.)
            if (enable)
            {
                // use CanBus
                // Start CAN bridge — ensure clean state first
                Core.CanBridgeComm?.Stop();

                bool started = Core.CanBridgeComm?.Start(Props.CurrentCanDriver, Props.CanPort) ?? false;
                if (started)
                {
                    Props.CanEnabled = true;
                    Props.ShowMessage("CAN Bridge started.", "Help", 10000);
                    Result = 1;
                }
                else
                {
                    Result = 2;
                }
            }

            if (Result != 1)
            {
                // use Ethernet
                if (Props.CanEnabled)
                {
                    CanBridgeComm?.Stop();
                    Props.CanEnabled = false;
                }
                Result += 1;
            }
            return Result;
        }

        private static void LogRunTime()
        {
            Props.WriteActivityLog("Stopped");
            string mes = "Run time (hours): " + ((DateTime.Now - cStartTime).TotalSeconds / 3600.0).ToString("N1");
            Props.WriteActivityLog(mes);
        }

        private static void MainTimer_Tick(object sender, EventArgs e)
        {
            RateAdjustController.Update();
            SafeEvent.Raise(UpdateStatus);
            SendRelays();
            RCalarm.CheckAlarms();
            PgnLog.FlushIfDue();        // PGN Log.txt every 60 s
        }

        private static Boolean OpenFile(string NewProfile)
        {
            bool Result = false;
            if (Props.OpenFile(NewProfile))
            {
                Sections.Load();
                Outputs.Load();
                Sections.CheckSwitchDefinitions();
                RelayObjects.Load();
                Zones.Load();
                Props.DisplaySwitches();
                Products.Load();
                Products.UpdateSensorSettings();
                SendPressureGate();
                Props.ShowScales();
                Result = true;
            }

            return Result;
        }

        private static void SafeTry(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                try
                {
                    Props.WriteActivityLog("Shutdown error: " + ex.Message);
                }
                catch
                {
                    // Last line of defense: swallow everything
                    // because shutdown must continue no matter what
                }
            }
        }
    }

    public static class FormManager
    {
        private static readonly Dictionary<string, Form> forms = new Dictionary<string, Form>();

        public static void CloseForm<T>() where T : Form
        {
            CloseForm<T>("default");
        }

        public static void CloseForm<T>(string instance) where T : Form
        {
            string key = MakeKey(typeof(T), instance);

            Form frm;
            if (forms.TryGetValue(key, out frm) && !frm.IsDisposed)
            {
                frm.Close();
            }
        }

        // ---------------------------
        // SINGLE‑INSTANCE API
        // ---------------------------
        public static void ShowForm(Form frm)
        {
            ShowForm(frm, "default");
        }

        // ---------------------------
        // MULTI‑INSTANCE API
        // ---------------------------
        public static void ShowForm(Form frm, string instance)
        {
            string key = MakeKey(frm.GetType(), instance);

            var main = Core.MainForm;
            if (main == null || main.IsDisposed || !main.IsHandleCreated)
                return;

            if (main.InvokeRequired)
            {
                main.BeginInvoke((Action)(() => ShowForm(frm, instance)));
                return;
            }

            Form existing;
            if (forms.TryGetValue(key, out existing) && !existing.IsDisposed)
            {
                existing.BringToFront();
                return;
            }

            forms[key] = frm;

            frm.FormClosed += (s, e) => forms.Remove(key);
            frm.Show();
        }

        private static string MakeKey(Type t, string instance)
        {
            return t.FullName + "_" + instance;
        }
    }

    public static class SafeEvent
    {
        public static void Raise(EventHandler evt, EventArgs args = null, object sender = null)
        {
            if (evt == null)
                return;

            if (args == null)
                args = EventArgs.Empty;

            if (sender == null)
                sender = typeof(Core);

            foreach (EventHandler handler in evt.GetInvocationList())
            {
                InvokeHandler(handler, sender, args);
            }
        }

        private static void InvokeHandler(EventHandler handler, object sender, EventArgs args)
        {
            // Try to get the target as a Control
            if (handler.Target is Control ctrl)
            {
                if (ctrl.IsDisposed || ctrl.Disposing || !ctrl.IsHandleCreated)
                    return;

                if (ctrl.InvokeRequired)
                {
                    ctrl.BeginInvoke(new Action(() => handler(sender, args)));
                }
                else
                {
                    handler(sender, args);
                }
            }
            else
            {
                // Non‑UI subscriber
                handler(sender, args);
            }
        }
    }
}