using RateController.Forms;
using RateController.Language;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Reflection;
using System.Windows.Forms;

namespace RateController.Classes
{
    public enum ApplicationMode
    { ControlledUPM, ConstantUPM, DocumentApplied, DocumentTarget, DocumentAppliedManual }

    public enum CanDriver
    { SLCAN, InnoMaker, PCAN, CandleLight, CanHub }

    public enum ControlTypeEnum
    { Valve, ComboClose, Motor, MotorWeights, Fan, ComboCloseTimed }

    // a product's quantity unit, in clsProduct.UnitTable order (stored by name)
    public enum QuantityUnits
    { GallonsImp, GallonsUS, Litres, Lbs, Kg, Tonnes, Seeds, Seeds1000, Other }

    // a saved "TwoWireInvertFlowMaster" (removed 2026-12-18: it sent the same as ThreeWire) no longer parses and
    // loads as ThreeWire; that valve is now Main Valve + Main Valve with Invert (Relay_Types_Simplification_Plan.md § 3.2)
    public enum FlowMasterValveMode
    { ThreeWire, TwoWire };

    public enum MasterSwitchMode
    { Standard, Override };

    public enum ModuleTypes
    {
        unknown,
        Teensy_Rate,
        Nano_Rate,
        Nano_SwitchBox,
        ESP_Rate
    }

    public enum ProductState
    { Off, On, Sending, Error }

    public enum RateType
    { Applied, Target }

    public enum RelayTypes
    { Section, Slave, Master, Power, Invert_Section, HydUp, HydDown, TramRight, TramLeft, GeoStop, Switch, None, Invert_Master, Bypass, FlowMaster, Invert_FlowMaster };

    public enum SpeedType
    { GPS, Wheel, Simulated, ISOBUS }

    public enum SwIDs
    {
        // 0 Used to be AutoSwitch. It was replaced with AutoSection and AutoRate.
        NotUsed, MasterOn, MasterOff, RateUp, RateDown, sw0, sw1, sw2, sw3, sw4, sw5,

        sw6, sw7, sw8, sw9, sw10, sw11, sw12, sw13, sw14, sw15, AutoSection, AutoRate, WorkSwitch
    };

    public static class Props
    {
        public static readonly int MaxModules = 8;
        public const byte NewModuleID = 25;    // firmware ID of an unassigned board (above every real ID 0-15; must match the firmwares' NewModuleID)
        public static readonly int MaxProducts = 7;
        public static readonly int MaxRelays = 16;
        public static readonly int MaxSections = 128;
        public static readonly int MaxSensorsPerModule = 16;
        public static readonly int MaxSwitches = 16;
        public static readonly double MPHtoKPH = 1.609344;
        public static string[] CoverageAbbr = new string[] { "ac", "ha", "min", "hr" };
        public static string[] CoverageDescriptions = new string[] { Lang.lgAcres, Lang.lgHectares, Lang.lgMinutes, Lang.lgHours };
        public static bool cShowCoverageRemaining;
        public static bool cShowQuantityRemaining;

        public static string[] TypeDescriptions = new string[] { Lang.lgOutput, Lang.lgSlave, Lang.lgMaster, Lang.lgPower,
            Lang.lgInvertSection,Lang.lgHydUp,Lang.lgHydDown,Lang.lgTramRight,
            Lang.lgTramLeft,Lang.lgGeoStop,Lang.lgSwitch, Lang.lgNone,Lang.lgInvert_Master,Lang.lgBypass,Lang.lgFlowMaster,Lang.lgInvert_FlowMaster};

        private static string cActivityFileName = "";
        private static string cAppDate = "30-Dec-2026";
        private static string cAppName = "RateController";
        private static SortedDictionary<string, string> cAppProps = new SortedDictionary<string, string>();
        private static string cAppPropsFileName = "";
        private static string cAppVersion = "5.0.0";
        private static bool cCanEnabled = false;
        private static string cCanHubAddress = Can.CanHubInterface.DefaultAddress;
        private static string cCanPort = "COM7";
        private static bool cCompactDisplay = false;
        private static CanDriver cCurrentCanDriver = CanDriver.SLCAN;
        private static int cInnoMakerDevice = 0;
        private static string cCurrentMenuName = "";
        private static int cCurrentProduct;
        private static string cDataFolder;
        private static int cDefaultProduct;
        private static string cErrorsFileName = "";
        private static bool cIsobusMode = false;       // RC ISOBUS mode, read once at start-up (StartMode)
        private static bool cLogPID = false;
        private static bool cModeRead = false;
        private static bool cMapPreview = false;
        private static bool cMasterMaintained = false;
        private static MasterSwitchMode cMasterSwitchMode = MasterSwitchMode.Standard;
        private static int cPrimeDelay = 3;
        private static bool cPrimeEndOnMovement;
        private static bool cPrimeThroughBypass;
        private static double cPrimeEndSpeed = 0.8;
        private static int cPrimeRatePct = 100;
        private static double cPrimeTime = 20;
        private static SortedDictionary<string, string> cProps = new SortedDictionary<string, string>();
        private static bool cRateCalibrationOn = false;
        private static bool cRateRecordEnabled;
        private static bool cReadOnly = false;
        private static bool cResumeAfterPrime;
        private static int cSensorSettingsMaxID = -1;
        private static bool cShowCanDiagnostics = false;
        private static bool[] cShowDisplay = new bool[MaxProducts];
        private static bool cShowPressure;
        private static bool[] cShowScale = new bool[4];
        private static bool cShowSwitches;
        private static double cSimSpeed = 0;
        private static SpeedType cSpeedMode = SpeedType.GPS;
        private static bool cUseMetric;
        private static bool cUseVariableRate = false;
        private static bool cUseZones = false;
        private static string[] LanguageIDs = new string[] { "en", "de", "hu", "nl", "pl", "ru", "fr", "lt" };
        private static string lastMessage = "";
        private static DateTime lastMessageTime = DateTime.MinValue;

        #region pressure calibration

        // cal 0    module 0, low voltage
        // cal 1    module 0, low pressure
        // cal 2    module 0, high voltage
        // cal 3    module 0, high pressure
        // cal 4    module 0, minimum voltage, below is 0 pressure
        // continues for each module, up to 8 modules

        private static double[] MaxPressure = new double[Props.MaxModules];
        private static double[] PressureCals = new double[40];

        #endregion pressure calibration

        #region flow adjustment defaults

        public static readonly byte BrakePointDefault = 35;
        public static readonly byte DeadbandDefault = 15;
        public static readonly byte KIdefault = 60;
        public static readonly byte KPdefault = 40;
        public static readonly byte MaxIntegralDefault = 250;
        public static readonly byte MaxPWMdefault = 100;
        public static readonly byte MinPWMdefault = 5;
        public static readonly byte PIDslowAdjustDefault = 60;
        public static readonly byte PIDtimeDefault = 150;
        public static readonly UInt16 PulseMaxHzDefault = 1500;
        public static readonly byte PulseMinHzDefault = 10;
        public static readonly byte PulseSampleSizeDefault = 40;   // flow window: 40 centiseconds = 400 ms
        public static readonly byte SlewRateDefault = 25;
        public static readonly byte TimedAdjustDefault = 80;
        public static readonly byte TimedMinStartDefault = 50;
        public static readonly UInt16 TimedPauseDefault = 400;

        #endregion flow adjustment defaults

        public static event EventHandler UnitsChanged;

        #region MainProperties

        private static clsJobDataCollector cJobCollector;

        public static string ApplicationFolder
        { get { return Path.Combine(DataFolder, "Application"); } }

        public static bool CanEnabled
        {
            get { return cCanEnabled; }
            set
            {
                cCanEnabled = value;
                SetAppProp("CanEnabled", cCanEnabled.ToString());
            }
        }

        // the CAN hub's host name or IP address, with an optional :port
        public static string CanHubAddress
        {
            get { return cCanHubAddress; }
            set
            {
                if (cCanHubAddress != value)
                {
                    cCanHubAddress = value;
                    SetAppProp("CanHubAddress", cCanHubAddress);
                }
            }
        }

        public static string CanPort
        {
            get { return cCanPort; }
            set
            {
                if (cCanPort != value)
                {
                    cCanPort = value;
                    SetAppProp("CanPort", cCanPort);
                }
            }
        }

        // true - the arrow on the main display collapses it to the rates, false - it
        // minimizes to the small restore window
        public static bool CompactDisplay
        {
            get { return cCompactDisplay; }
            set
            {
                cCompactDisplay = value;
                SetAppProp("CompactDisplay", cCompactDisplay.ToString());
            }
        }

        // 0-based InnoMaker port: 0 = CAN0 (or a USB2CAN-Cable), 1 = CAN1 of an X2. Each port can be
        // open in only one program, so with AgIsoVirtualTerminal on CAN0 and AOG-TaskController on CAN1,
        // RC takes CAN1 while TC is closed.
        public static int InnoMakerDevice
        {
            get { return cInnoMakerDevice; }
            set
            {
                if (value < 0) value = 0;
                if (cInnoMakerDevice != value)
                {
                    cInnoMakerDevice = value;
                    SetAppProp("InnoMakerDevice", cInnoMakerDevice.ToString());
                }
            }
        }

        public static CanDriver CurrentCanDriver
        {
            get { return cCurrentCanDriver; }
            set
            {
                if (cCurrentCanDriver != value)
                {
                    cCurrentCanDriver = value;
                    SetAppProp("CanDriver", cCurrentCanDriver.ToString());
                }
            }
        }

        public static string CurrentFile
        {
            get
            {
                string fldr;
                if (cIsobusMode)
                {
                    fldr = IsobusFile;
                }
                else
                {
                    string filename = Path.GetFileName(Properties.Settings.Default.CurrentFile);
                    string subfolder = Path.GetFileNameWithoutExtension(filename);
                    fldr = Path.Combine(DataFolder, "Profiles", subfolder, filename);
                }
                return fldr;
            }
            set
            {
                // ISOBUS mode always uses IsobusFile; the remembered RC boards profile is kept for switching back
                if (!cIsobusMode)
                {
                    string filename = Path.GetFileName(value);
                    string subfolder = Path.GetFileNameWithoutExtension(filename);
                    string fldr = Path.Combine(DataFolder, "Profiles", subfolder);
                    if (IsValidWindowsFolderPath(fldr))
                    {
                        Properties.Settings.Default.CurrentFile = filename;
                        Properties.Settings.Default.Save();
                    }
                }
            }
        }

        /// <summary>ISOBUS mode's one settings file (board setup pages), outside Profiles so the profile list never shows it.</summary>
        public static string IsobusFile
        { get { return Path.Combine(DataFolder, "Isobus", "Isobus.rcs"); } }

        /// <summary>RC ISOBUS mode (RC_Isobus_Mode_Design.md § 7): decided once at start-up; a change
        /// (IsobusModeAtRestart) takes effect after a restart.</summary>
        public static bool IsobusMode
        { get { return cIsobusMode; } }

        /// <summary>The mode RC starts in next time (Options page, General tab).</summary>
        public static bool IsobusModeAtRestart
        {
            get { return bool.TryParse(GetAppProp("IsobusMode"), out bool im) ? im : false; }
            set { SetAppProp("IsobusMode", value.ToString()); }
        }

        public static string CurrentMenuName
        {
            get { return cCurrentMenuName; }
            set
            {
                cCurrentMenuName = value;
            }
        }

        public static int CurrentProduct
        {
            get { return cCurrentProduct; }
            set
            {
                if (value >= 0 && value < MaxProducts - 2)
                {
                    cCurrentProduct = value;
                    SetProp("CurrentProduct", cCurrentProduct.ToString());
                }
            }
        }

        public static int DefaultProduct
        {
            get { return cDefaultProduct; }
            set
            {
                if (value >= 0 && value < MaxProducts - 2)
                {
                    cDefaultProduct = value;
                    SetProp("DefaultProduct", cDefaultProduct.ToString());
                }
            }
        }

        public static string FieldNamesPath
        { get { return Path.Combine(ApplicationFolder, "FieldNames.txt"); } }

        public static clsJobDataCollector JobCollector
        {
            get
            {
                if (cJobCollector == null) cJobCollector = new clsJobDataCollector();
                return cJobCollector;
            }
        }

        public static bool LogPID
        {
            // whether module PID diagnostics (PGN 32402) are being recorded
            get { return cLogPID; }
            set
            {
                if (cLogPID != value)
                {
                    cLogPID = value;
                    SetAppProp("LogPID", cLogPID.ToString());
                }
            }
        }

        public static bool MasterMaintained
        {
            // whether the master switch is momentary or maintained
            get { return cMasterMaintained; }
            set
            {
                cMasterMaintained = value;
                SetAppProp("MasterMaintained", cMasterMaintained.ToString());
            }
        }

        public static MasterSwitchMode MasterSwitchMode
        {
            get { return cMasterSwitchMode; }
            set
            {
                cMasterSwitchMode = value;
                SetProp("MasterSwitchMode", cMasterSwitchMode.ToString());
            }
        }

        public static int NextSensorSettingsID
        {
            get
            {
                cSensorSettingsMaxID++;
                SetProp("SensorSettingsMaxID", cSensorSettingsMaxID.ToString());
                return cSensorSettingsMaxID;
            }
        }

        public static int PrimeDelay
        {
            get { return cPrimeDelay; }
            set
            {
                if (value >= 3 && value < 9)
                {
                    cPrimeDelay = value;
                    SetProp("PrimeDelay", cPrimeDelay.ToString());
                }
            }
        }

        // prime ends once the machine is really moving (PrimeEndSpeed_KMH), instead of
        // only when PrimeTime runs out
        public static bool PrimeEndOnMovement
        {
            get { return cPrimeEndOnMovement; }
            set
            {
                cPrimeEndOnMovement = value;
                SetProp("PrimeEndOnMovement", cPrimeEndOnMovement.ToString());
            }
        }

        // prime through the bypass (section valves shut, bypass open) instead of the sections (decision 25)
        public static bool PrimeThroughBypass
        {
            get { return cPrimeThroughBypass; }
            set
            {
                cPrimeThroughBypass = value;
                SetProp("PrimeThroughBypass", cPrimeThroughBypass.ToString());
            }
        }

        public static double PrimeEndSpeed_KMH
        {
            get { return cPrimeEndSpeed; }
            set
            {
                if (value >= 0.3 && value <= 5)
                {
                    cPrimeEndSpeed = value;
                    SetProp("PrimeEndSpeed", NumberText(cPrimeEndSpeed));
                }
            }
        }

        // rate while primed and stopped, as a % of the rate at SimSpeed_KMH
        public static int PrimeRatePct
        {
            get { return cPrimeRatePct; }
            set
            {
                if (value >= 0 && value <= 100)
                {
                    cPrimeRatePct = value;
                    SetProp("PrimeRatePct", cPrimeRatePct.ToString());
                }
            }
        }

        public static double PrimeTime
        {
            get { return cPrimeTime; }
            set
            {
                if (value >= 0 && value <= 300)
                {
                    cPrimeTime = value;
                    SetProp("PrimeTime", NumberText(cPrimeTime));
                }
            }
        }

        public static string ProfilesFolder
        { get { return Path.Combine(DataFolder, "Profiles"); } }

        public static bool RateCalibrationOn
        {
            get { return cRateCalibrationOn; }
            set { cRateCalibrationOn = value; }
        }

        public static bool ReadOnly
        {
            get { return cReadOnly; }
            set
            {
                bool Changed = cReadOnly != value;
                cReadOnly = value;
                if (Changed) Save(cProps, Props.CurrentFile);
            }
        }

        // the speed from the selected source, never faked by prime
        public static double RealSpeed_KMH
        {
            get
            {
                double Result = 0;
                // ISOBUS mode: the board takes its speed from the TC (AOG 242 → DDI 397), so RC uses AOG's too.
                // The stored SpeedMode is kept for RC boards mode.
                SpeedType Mode = IsobusMode ? SpeedType.GPS : cSpeedMode;
                switch (Mode)
                {
                    case SpeedType.Wheel:
                        if (UseMetric)
                        {
                            Result = Core.ModulesStatus.WheelSpeed(Core.WheelSpeed.WheelModule);
                        }
                        else
                        {
                            Result = Core.ModulesStatus.WheelSpeed(Core.WheelSpeed.WheelModule) * MPHtoKPH;
                        }
                        break;

                    case SpeedType.Simulated:
                        Result = SimSpeed_KMH;
                        break;

                    case SpeedType.ISOBUS:
                        // ISOBUS speed source removed — fall through to GPS
                        Result = Core.GPS.Speed_KMH;
                        break;

                    default:
                        Result = Core.GPS.Speed_KMH;
                        break;
                }
                if (Result < 0 || Result > 10000) Result = 0;
                return Result;
            }
        }

        public static bool ResumeAfterPrime
        {
            get { return cResumeAfterPrime; }
            set
            {
                cResumeAfterPrime = value;
                SetProp("ResumeAfterPrime", cResumeAfterPrime.ToString());
            }
        }

        public static bool ShowCanDiagnostics
        {
            get { return cShowCanDiagnostics; }
            set
            {
                if (cShowCanDiagnostics != value)
                {
                    cShowCanDiagnostics = value;
                    SetAppProp("CanDiagnostics", cShowCanDiagnostics.ToString());
                }
            }
        }

        public static bool ShowCoverageRemaining
        {
            get { return cShowCoverageRemaining; }
            set
            {
                cShowCoverageRemaining = value;
                SetProp("ShowCoverageRemaining", cShowCoverageRemaining.ToString());
            }
        }

        public static bool ShowPressure
        {
            get { return cShowPressure; }
            set
            {
                cShowPressure = value;
                SetAppProp("ShowPressure", value.ToString());
                DisplayPressure();
            }
        }

        public static bool ShowQuantityRemaining
        {
            get { return cShowQuantityRemaining; }
            set
            {
                cShowQuantityRemaining = value;
                SetProp("ShowQuantityRemaining", cShowQuantityRemaining.ToString());
            }
        }

        public static bool ShowSwitches
        {
            get { return cShowSwitches; }
            set
            {
                cShowSwitches = value;
                Props.SetAppProp("ShowSwitches", cShowSwitches.ToString());
                DisplaySwitches();
            }
        }

        public static int SwitchCount
        {
            get
            {
                int sc = int.TryParse(GetAppProp("SwitchCount"), out int v) ? v : 4;
                return (sc == 4 || sc == 8 || sc == 12 || sc == 16) ? sc : 4;
            }
            set { SetAppProp("SwitchCount", value.ToString()); }
        }

        public static bool RateSwitchesOnly
        {
            // show only the rate up/down buttons on the on-screen switch box
            get { return bool.TryParse(GetAppProp("RateSwitchesOnly"), out bool v) ? v : false; }
            set { SetAppProp("RateSwitchesOnly", value.ToString()); }
        }

        public static bool TabletHotspot
        {
            // start the Windows Mobile Hotspot with the app, for the phone page
            get { return bool.TryParse(GetAppProp("TabletHotspot"), out bool v) ? v : false; }
            set { SetAppProp("TabletHotspot", value.ToString()); }
        }

        public static int WebServerPort
        {
            // phone remote switches page
            get
            {
                int p = int.TryParse(GetAppProp("WebServerPort"), out int v) ? v : 8080;
                return (p >= 1024 && p <= 65535) ? p : 8080;
            }
            set { SetAppProp("WebServerPort", value.ToString()); }
        }

        public static double SimSpeed_KMH
        {
            get { return cSimSpeed; }
            set
            {
                if (value >= 0 && value < 40)
                {
                    cSimSpeed = value;
                    SetAppProp("SimSpeed", NumberText(cSimSpeed));
                }
            }
        }

        // the speed the rate is worked out from. Primed and stopped: the prime rate, as
        // PrimeRatePct of the rate at the sim speed (the rate is proportional to speed).
        // Moving, or not priming: the real speed.
        public static double Speed_KMH
        {
            get
            {
                double Result = RealSpeed_KMH;
                if (Core.SectionControl.PrimeOn && Result < 0.1)
                {
                    Result = SimSpeed_KMH * cPrimeRatePct / 100.0;
                }
                return Result;
            }
        }

        public static SpeedType SpeedMode
        {
            get { return cSpeedMode; }
            set
            {
                cSpeedMode = value;
                SetAppProp("SpeedMode", cSpeedMode.ToString());
            }
        }

        public static bool UseMapPreview
        {
            get { return cMapPreview; }
            set
            {
                if (cMapPreview != value)
                {
                    cMapPreview = value;
                    SetAppProp("MapPreview", cMapPreview.ToString());
                }
            }
        }

        // opacity of the popup displays, percent (20-100)
        public static int DisplayOpacity
        {
            get
            {
                int v = int.TryParse(GetAppProp("DisplayOpacity"), out int o) ? o : 100;
                return Math.Max(20, Math.Min(100, v));
            }
            set { SetAppProp("DisplayOpacity", Math.Max(20, Math.Min(100, value)).ToString()); }
        }

        public static void ApplyOpacity(System.Windows.Forms.Form frm)
        {
            frm.Opacity = DisplayOpacity / 100.0;
        }

        public static bool UseMetric
        {
            get { return cUseMetric; }
            set
            {
                if (cUseMetric != value)
                {
                    cUseMetric = value;
                    SetAppProp("UseMetric", cUseMetric.ToString());
                    UnitsChanged?.Invoke(null, EventArgs.Empty);
                }
            }
        }

        public static bool UseZones
        {
            get { return cUseZones; }
            set
            {
                cUseZones = value;
                SetProp("UseZones", cUseZones.ToString());
            }
        }

        public static bool VariableRateEnabled
        {
            get { return cUseVariableRate; }
            set
            {
                cUseVariableRate = value;
                SetProp("UseVariableRate_" + CurrentFileName(), cUseVariableRate.ToString());
            }
        }

        public static string AppVersion()
        {
            return cAppVersion;
        }

        public static string ControlTypeDescription(ControlTypeEnum CT)
        {
            string Result = "";
            switch (CT)
            {
                case ControlTypeEnum.Valve:
                    Result = Lang.lgStandard;
                    break;

                case ControlTypeEnum.ComboClose:
                    Result = Lang.lgComboClose;
                    break;

                case ControlTypeEnum.Motor:
                    Result = Lang.lgMotor;
                    break;

                case ControlTypeEnum.MotorWeights:
                    Result = Lang.lgMotorWeight;
                    break;

                case ControlTypeEnum.Fan:
                    Result = Lang.lgFan;
                    break;

                case ControlTypeEnum.ComboCloseTimed:
                    Result = Lang.lgComboTimed;
                    break;
            }
            return Result;
        }

        public static string CurrentFileName()
        {
            return Path.GetFileNameWithoutExtension(Props.CurrentFile);
        }

        public static string ParseDate(string input)
        {
            // input = ddmmy, no leading 0
            // output = v2025.7.1, year, month, day
            string Result = "";
            if (input.Length > 3)
            {
                int YR = int.Parse(input.Substring(input.Length - 1)) + 2020;
                int MN = int.Parse(input.Substring(input.Length - 3, 2));
                int DY = int.Parse(input.Substring(0, input.Length - 3));

                if (DY > 0 && DY < 32 && MN > 0 && MN < 13)
                {
                    Result = "v" + YR.ToString() + "." + MN.ToString("D2") + "." + DY.ToString("D2");
                }
            }
            return Result;
        }

        public static void ShowMessage(string Message, string Title = "Help", int timeInMsec = 20000, bool LogError = false, bool Modal = false, bool PlayErrorSound = false)
        {
            if (!LogError || Message != lastMessage || (DateTime.Now - lastMessageTime).TotalSeconds > 60)
            {
                var Hlp = new frmHelp(Message, Title, timeInMsec);
                if (Modal)
                {
                    Hlp.ShowDialog();
                }
                else
                {
                    Hlp.Show();
                }

                if (LogError) Props.WriteErrorLog(Message);
                if (PlayErrorSound) SystemSounds.Exclamation.Play();

                lastMessage = Message;
                lastMessageTime = DateTime.Now;
            }
        }

        public static frmHelp ShowMessageForm(string Message, string Title = "Help", int timeInMsec = 20000)
        {
            var Hlp = new frmHelp(Message, Title, timeInMsec);
            Hlp.Show();
            return Hlp;
        }

        public static string VersionDate()
        {
            return cAppDate;
        }

        #endregion MainProperties

        public static string DataFolder { get { return cDataFolder; } }

        public static int ChangeDataFolder(string NewFolder, bool overwrite, bool copy)
        {
            int Result = 0;
            string CurrentFolder = DataFolder;
            try
            {
                //NewFolder = Path.Combine(NewFolder, "RateController");
                if (IsValidWindowsFolderPath(NewFolder))
                {
                    Directory.CreateDirectory(NewFolder);
                    if (copy)
                    {
                        if (overwrite || (!Directory.EnumerateFileSystemEntries(NewFolder).Any()))
                        {
                            if (!IsSubfolder(CurrentFolder, NewFolder))
                            {
                                if (CopyFolder(CurrentFolder, NewFolder))
                                {
                                    Properties.Settings.Default.DataFolder = NewFolder;
                                    Properties.Settings.Default.Save();
                                    cDataFolder = NewFolder;
                                    Result = 5;
                                    Core.RequestRestart();
                                }
                                else
                                {
                                    Result = 4;
                                }
                            }
                            else
                            {
                                Result = 3;
                            }
                        }
                        else
                        {
                            Result = 2;
                        }
                    }
                    else
                    {
                        Properties.Settings.Default.DataFolder = NewFolder;
                        Properties.Settings.Default.Save();
                        cDataFolder = NewFolder;
                        Result = 5;
                        Core.RequestRestart();
                    }
                }
                else
                {
                    Result = 1;
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/ChangeDataFolder: " + ex.Message);
            }
            return Result;
        }

        public static bool ClearReadOnly(string FilePath)
        {
            // a copied profile is the user's own file and must not inherit the read only flag
            bool Result = false;
            try
            {
                if (File.Exists(FilePath))
                {
                    var Kept = new List<string>();
                    bool Found = false;
                    foreach (string Line in File.ReadAllLines(FilePath))
                    {
                        if (Line.StartsWith("ReadOnly=", StringComparison.OrdinalIgnoreCase)) Found = true;
                        else Kept.Add(Line);
                    }

                    if (Found)
                    {
                        File.WriteAllLines(FilePath, Kept);
                        Result = true;
                    }
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/ClearReadOnly: " + ex.Message);
            }
            return Result;
        }

        public static bool IsReadOnlyFile(string FilePath)
        {
            // reads the flag without opening the profile
            bool Result = false;
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string Line in File.ReadAllLines(FilePath))
                    {
                        if (Line.StartsWith("ReadOnly=", StringComparison.OrdinalIgnoreCase))
                        {
                            Result = bool.TryParse(Line.Substring(9), out bool rd) && rd;
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/IsReadOnlyFile: " + ex.Message);
            }
            return Result;
        }

        public static List<string> EditableProfiles()
        {
            // profile files that are not flagged read only
            var Result = new List<string>();
            try
            {
                if (Directory.Exists(ProfilesFolder))
                {
                    foreach (string Sub in Directory.GetDirectories(ProfilesFolder))
                    {
                        string FileName = Sub + "\\" + Path.GetFileName(Sub) + ".rcs";
                        if (File.Exists(FileName) && !IsReadOnlyFile(FileName)) Result.Add(FileName);
                    }
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/EditableProfiles: " + ex.Message);
            }
            return Result;
        }

        public static bool CheckFolders()
        {
            bool Result = false;
            try
            {
                // check for data folder
                string stored = Properties.Settings.Default.DataFolder;
                if (!Directory.Exists(stored))
                {
                    stored = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), cAppName);
                    Properties.Settings.Default.DataFolder = stored;
                    Properties.Settings.Default.Save();
                }
                cDataFolder = stored;

                // application folder
                string name = cDataFolder + "\\Application";
                if (!Directory.Exists(name)) Directory.CreateDirectory(name);

                if (!cModeRead)
                {
                    // the mode is decided once, before the profile file is chosen (CurrentFile depends on it)
                    var StartProps = new SortedDictionary<string, string>();
                    string AppPropsFile = Path.Combine(name, "AppData.txt");
                    if (File.Exists(AppPropsFile)) Load(StartProps, AppPropsFile);
                    cIsobusMode = StartProps.TryGetValue("IsobusMode", out string im) && bool.TryParse(im, out bool On) && On;
                    cModeRead = true;
                }

                if (cIsobusMode)
                {
                    string IsobusFolder = Path.GetDirectoryName(IsobusFile);
                    if (!Directory.Exists(IsobusFolder)) Directory.CreateDirectory(IsobusFolder);
                    if (!File.Exists(IsobusFile)) File.WriteAllText(IsobusFile, "");
                }

                // profiles folder
                name = cDataFolder + "\\Profiles";
                if (!Directory.Exists(name)) Directory.CreateDirectory(name);

                string DefaultProfile = name + "\\" + "Default";
                if (!Directory.Exists(DefaultProfile)) Directory.CreateDirectory(DefaultProfile);
                if (!File.Exists(DefaultProfile + "\\Default.rcs")) File.WriteAllBytes(DefaultProfile + "\\Default.rcs", Properties.Resources.Default);
                if (!File.Exists(DefaultProfile + "\\DefaultPressureData.csv")) File.WriteAllText(DefaultProfile + "\\DefaultPressureData.csv", string.Empty);

                // check user files, current profile
                // Default is the read only reference profile, never leave the user sitting in it.
                // Example is an editable working copy of it, restored whenever it is needed
                if (!File.Exists(Props.CurrentFile) || IsReadOnlyFile(Props.CurrentFile))
                {
                    // use a profile the user already has, only build Example when there are none
                    var Editable = EditableProfiles();
                    string WorkingFile = Editable.Count > 0 ? Editable[0] : "";

                    if (WorkingFile == "")
                    {
                        string ExampleProfile = name + "\\Example";
                        if (!Directory.Exists(ExampleProfile)) Directory.CreateDirectory(ExampleProfile);
                        if (!File.Exists(ExampleProfile + "\\Example.rcs")) File.Copy(DefaultProfile + "\\Default.rcs", ExampleProfile + "\\Example.rcs");
                        if (!File.Exists(ExampleProfile + "\\ExamplePressureData.csv")) File.WriteAllText(ExampleProfile + "\\ExamplePressureData.csv", string.Empty);
                        ClearReadOnly(ExampleProfile + "\\Example.rcs");
                        WorkingFile = ExampleProfile + "\\Example.rcs";
                    }

                    Props.CurrentFile = WorkingFile;
                    Properties.Settings.Default.Save();
                }

                Result = true;
            }
            catch (Exception)
            {
            }
            return Result;
        }

        public static bool DeleteLogs()
        {
            bool Result = false;
            try
            {
                string file1 = Path.Combine(ApplicationFolder, "Activity Log.txt");
                string file2 = Path.Combine(ApplicationFolder, "Error Log.txt");
                string file3 = Path.Combine(ApplicationFolder, "Ethernet Log.txt");

                File.Create(file1);
                File.Create(file2);
                File.Create(file3);

                Result = true;
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/DeleteFile: " + ex.Message);
            }
            return Result;
        }

        public static void DisplayMapPreview()
        {
            if (cMapPreview)
            {
                FormManager.ShowForm(new frmMap());
            }
            else
            {
                FormManager.CloseForm<frmMap>();
            }
        }

        // One display window per product, each keyed by its product ID so they get
        // separate registry entries and separate saved screen positions. The window
        // shows a rate or, for the two fan slots, RPM - it works that out from the ID.
        // A disabled product gets no window whatever its checkbox says, so this is
        // called from every point that can change either input: startup, the Settings
        // page enable toggle, and a profile change (which reloads every product's
        // Enabled flag).
        public static void DisplayProducts()
        {
            if (Core.Products != null)
            {
                for (int i = 0; i < MaxProducts; i++)
                {
                    if (cShowDisplay[i] && Core.Products.Items[i].Enabled)
                    {
                        FormManager.ShowForm(new frmProductDisplay(i), i.ToString());
                    }
                    else
                    {
                        FormManager.CloseForm<frmProductDisplay>(i.ToString());
                    }
                }
            }
        }

        public static void DisplayPressure()
        {
            // ISOBUS mode: the VT shows the pressure with the board's own calibration (VT_Pressure_Design.md § 4)
            if (cShowPressure && !cIsobusMode)
            {
                FormManager.ShowForm(new frmPressureDisplay());
            }
            else
            {
                FormManager.CloseForm<frmPressureDisplay>();
            }
        }

        public static bool GetShowDisplay(int ProductID)
        {
            bool Result = false;
            if (ProductID >= 0 && ProductID < MaxProducts) Result = cShowDisplay[ProductID];
            return Result;
        }

        public static void SetShowDisplay(int ProductID, bool Show)
        {
            if (ProductID >= 0 && ProductID < MaxProducts)
            {
                cShowDisplay[ProductID] = Show;
                SetAppProp("ShowDisplay" + ProductID.ToString(), Show.ToString());
                DisplayProducts();
            }
        }

        public static void DisplaySwitches()
        {
            if (cShowSwitches)
            {
                FormManager.ShowForm(new frmSwitches());
            }
            else
            {
                FormManager.CloseForm<frmSwitches>();
            }
        }

        public static void DrawGroupBox(GroupBox box, Graphics g, Color BackColor, Color textColor, Color borderColor, float borderWidth = 1)
        {
            // useage:
            // point the Groupbox paint event to this sub:
            // private void groupBox1_Paint(object sender, PaintEventArgs e)
            //{
            //    GroupBox box = sender as GroupBox;
            // mf.Tls.DrawGroupBox(box, e.Graphics, this.BackColor, Color.Black, Color.Red, 3); // Red border with thickness 3
            //}
            if (box != null)
            {
                using (Brush textBrush = new SolidBrush(textColor))
                using (Pen borderPen = new Pen(borderColor, borderWidth))
                {
                    SizeF strSize = g.MeasureString(box.Text, box.Font);
                    Rectangle rect = new Rectangle(box.ClientRectangle.X,
                                                   box.ClientRectangle.Y + (int)(strSize.Height / 2),
                                                   box.ClientRectangle.Width - 1,
                                                   box.ClientRectangle.Height - (int)(strSize.Height / 2) - 1);

                    // Clear text and border
                    g.Clear(BackColor);

                    // Draw text
                    g.DrawString(box.Text, box.Font, textBrush, box.Padding.Left, 0);

                    // Drawing Border
                    // Left
                    g.DrawLine(borderPen, rect.Location, new System.Drawing.Point(rect.X, rect.Y + rect.Height));
                    // Right
                    g.DrawLine(borderPen, new System.Drawing.Point(rect.X + rect.Width, rect.Y), new System.Drawing.Point(rect.X + rect.Width, rect.Y + rect.Height));
                    // Bottom
                    g.DrawLine(borderPen, new System.Drawing.Point(rect.X, rect.Y + rect.Height), new System.Drawing.Point(rect.X + rect.Width, rect.Y + rect.Height));
                    // Top1
                    g.DrawLine(borderPen, new System.Drawing.Point(rect.X, rect.Y), new System.Drawing.Point(rect.X + box.Padding.Left, rect.Y));
                    // Top2
                    g.DrawLine(borderPen, new System.Drawing.Point(rect.X + box.Padding.Left + (int)(strSize.Width), rect.Y), new System.Drawing.Point(rect.X + rect.Width, rect.Y));
                }
            }
        }

        public static string FlowMaster2WirePropName(int moduleID)
        {
            return "FlowMaster2Wire_M" + moduleID.ToString();
        }

        public static string FlowMasterValveModePropName(int moduleID)
        {
            return "FlowMasterValveMode_M" + moduleID.ToString();
        }

        public static String GetAppProp(string key)
        {
            return cAppProps.TryGetValue(key, out var value) ? value : string.Empty;
            //string prop = cAppProps.TryGetValue(key, out var value) ? value : string.Empty;
            //return int.TryParse(prop, out var vl) ? vl : -1;
        }

        public static double GetMaxPressure(int ModuleID)
        {
            double Result = 0;
            if (ModuleID >= 0 && ModuleID < MaxModules) Result = MaxPressure[ModuleID];
            return Result;
        }

        public static double GetPressureCal(int Index)
        {
            return PressureCals[Index];
        }

        public static string GetProp(string key)
        {
            return cProps.TryGetValue(key, out var value) ? value : string.Empty;
        }

        public static string NumberText(double Value)
        {
            // decimal settings are saved invariant (dot decimal) so a language change can't misread them
            return Value.ToString(CultureInfo.InvariantCulture);
        }

        public static string NumberText(float Value)
        {
            return Value.ToString(CultureInfo.InvariantCulture);
        }

        public static bool TryParseNumber(string Text, out double Value)
        {
            // also reads a comma decimal, from files saved in a comma-decimal language before saves were invariant.
            // a saved number never has group separators, so a comma can only be the decimal mark
            return double.TryParse((Text ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out Value);
        }

        public static bool TryParseNumber(string Text, out float Value)
        {
            return float.TryParse((Text ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out Value);
        }

        public static bool IsFormNameValid(string formName)
        {
            bool Result = false;
            if (!string.IsNullOrWhiteSpace(formName))
            {
                var assembly = Assembly.GetExecutingAssembly();

                foreach (var type in assembly.GetTypes())
                {
                    if (type.IsSubclassOf(typeof(Form)) && type.Name.Equals(formName, StringComparison.OrdinalIgnoreCase))
                    {
                        Result = true;
                        break;
                    }
                }
            }
            return Result;
        }

        public static Form IsFormOpen(string Name, bool SetFocus = true)
        {
            Form Result = null;
            foreach (Form frm in Application.OpenForms)
            {
                if (frm.Name == Name)
                {
                    Result = frm;
                    if (SetFocus) frm.Focus();
                    break;
                }
            }
            return Result;
        }

        public static bool IsOnScreen(Control Ctrl, bool MakeOnScreen = true)
        {
            try
            {
                if (Ctrl == null)
                    return false;

                // Thread-safe: marshal to UI thread if needed
                if (Ctrl.InvokeRequired)
                {
                    return (bool)Ctrl.Invoke(new Func<bool>(() => IsOnScreen(Ctrl, MakeOnScreen)));
                }

                // --- Now we are guaranteed to be on the UI thread ---

                // If handle not created yet (e.g., before Show), assume valid
                if (!(Ctrl is Form) && !Ctrl.IsHandleCreated)
                    return true;

                Rectangle rect;

                if (Ctrl is Form frm)
                {
                    rect = new Rectangle(frm.Left, frm.Top, frm.Width, frm.Height);
                }
                else
                {
                    rect = Ctrl.RectangleToScreen(new Rectangle(System.Drawing.Point.Empty, Ctrl.Size));
                }

                bool result = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect));

                if (!result && MakeOnScreen && Ctrl is Form theForm)
                {
                    CenterForm(theForm);
                }

                return result;
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/IsOnScreen: " + ex.Message);
                return false;
            }
        }

        public static bool IsPathSafe(string candidatePath)
        {
            bool result = false;
            try
            {
                if (!string.IsNullOrEmpty(candidatePath))
                {
                    string candidateFullPath = Path.GetFullPath(candidatePath);
                    string safeBaseFullPath = DataFolder;

                    // If the candidate is a file, use its parent folder for the containment check.
                    if (File.Exists(candidateFullPath))
                    {
                        candidateFullPath = Path.GetDirectoryName(candidateFullPath);
                    }

                    // Normalize paths
                    candidateFullPath = candidateFullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    safeBaseFullPath = safeBaseFullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                    // Check if the candidate path is within the safe base folder
                    string safeBaseWithSeparator = safeBaseFullPath + Path.DirectorySeparatorChar;
                    result = candidateFullPath.StartsWith(safeBaseWithSeparator, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/IsPathSafe: " + ex.Message);
            }
            return result;
        }

        public static string LanguageDescription(int ID)
        {
            string Result = LanguageIDs[0];

            if (ID >= 0 && ID < LanguageIDs.Count())
            {
                Result = LanguageIDs[ID];
            }

            return Result;
        }

        public static bool LanguageIsSupported(string descriptor)
        {
            bool Result = false;

            for (int i = 0; i < LanguageIDs.Count(); i++)
            {
                if (LanguageIDs[i] == descriptor)
                {
                    Result = true;
                    break;
                }
            }

            return Result;
        }

        public static void LoadFormLocation(Form frm, string Instance = "")
        {
            try
            {
                if (frm == null)
                    return;

                // Thread-safe: marshal to UI thread if needed
                if (frm.InvokeRequired)
                {
                    frm.Invoke(new Action(() => LoadFormLocation(frm, Instance)));
                    return;
                }

                // --- Now we are guaranteed to be on the UI thread ---

                string name = frm.Name + Instance + ".Left";
                int left = int.TryParse(GetAppProp(name), out int vl) ? vl : -1;

                name = frm.Name + Instance + ".Top";
                int top = int.TryParse(GetAppProp(name), out int tp) ? tp : -1;

                if (left == -1 || top == -1)
                {
                    CenterForm(frm);
                }
                else
                {
                    frm.Left = left;
                    frm.Top = top;
                }

                IsOnScreen(frm);
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/LoadFormLocation: " + ex.Message);
            }
        }

        public static void LoadProperties()
        {
            // profile properties

            cReadOnly = bool.TryParse(GetProp("ReadOnly"), out bool rd) ? rd : false;
            cUseVariableRate = bool.TryParse(GetProp("UseVariableRate_" + CurrentFileName()), out bool vr) ? vr : false;
            cMasterSwitchMode = Enum.TryParse(GetProp("MasterSwitchMode"), out MasterSwitchMode msm) ? msm : MasterSwitchMode.Standard;

            cDefaultProduct = int.TryParse(GetProp("DefaultProduct"), out int dp) ? dp : 0;
            CurrentProduct = cDefaultProduct;

            cPrimeDelay = int.TryParse(GetProp("PrimeDelay"), out int pd) ? pd : 3;
            cPrimeEndOnMovement = bool.TryParse(GetProp("PrimeEndOnMovement"), out bool pem) ? pem : false;
            cPrimeThroughBypass = bool.TryParse(GetProp("PrimeThroughBypass"), out bool ptb) ? ptb : false;
            cPrimeEndSpeed = TryParseNumber(GetProp("PrimeEndSpeed"), out double pes) && pes >= 0.3 && pes <= 5 ? pes : 0.8;
            cPrimeRatePct = int.TryParse(GetProp("PrimeRatePct"), out int prp) && prp >= 0 && prp <= 100 ? prp : 100;
            cPrimeTime = TryParseNumber(GetProp("PrimeTime"), out double pt) ? pt : 20;
            cResumeAfterPrime = bool.TryParse(GetProp("ResumeAfterPrime"), out bool rp) ? rp : false;
            cUseZones = bool.TryParse(GetProp("UseZones"), out bool uz) ? uz : false;
            cShowQuantityRemaining = bool.TryParse(GetProp("ShowQuantityRemaining"), out bool qr) ? qr : false;
            cShowCoverageRemaining = bool.TryParse(GetProp("ShowCoverageRemaining"), out bool cr) ? cr : false;
            cRateRecordEnabled = bool.TryParse(GetProp("RecordRates"), out bool rc) ? rc : true;
            cSensorSettingsMaxID = int.TryParse(GetProp("SensorSettingsMaxID"), out int mi) ? mi : 0;
            cCurrentMenuName = GetProp("LastScreen");

            bool NewVal = false;
            for (int i = 0; i < cShowScale.Count(); i++)
            {
                cShowScale[i] = bool.TryParse(GetProp("ShowScale_" + i.ToString()), out NewVal) ? NewVal : false;
            }

            for (int i = 0; i < 40; i++)
            {
                string key = "PressureCal_" + i.ToString();
                PressureCals[i] = TryParseNumber(GetProp(key), out double pc) ? pc : 0;
            }

            for (int i = 0; i < MaxModules; i++)
            {
                MaxPressure[i] = TryParseNumber(GetProp("MaxPressure_" + i.ToString()), out double maxp) ? maxp : 0;
            }

            // application properties
            cSimSpeed = TryParseNumber(GetAppProp("SimSpeed"), out double spd) ? spd : 8;
            cSpeedMode = Enum.TryParse(GetAppProp("SpeedMode"), out SpeedType spt) ? spt : SpeedType.GPS;
            cCanEnabled = bool.TryParse(GetAppProp("CanEnabled"), out bool ibe) ? ibe : false;
            cCompactDisplay = bool.TryParse(GetAppProp("CompactDisplay"), out bool cd) ? cd : false;
            cUseMetric = bool.TryParse(GetAppProp("UseMetric"), out bool mt) ? mt : false;
            cShowPressure = bool.TryParse(GetAppProp("ShowPressure"), out bool sp) ? sp : false;

            for (int i = 0; i < MaxProducts; i++)
            {
                cShowDisplay[i] = bool.TryParse(GetAppProp("ShowDisplay" + i.ToString()), out bool sf) ? sf : false;
            }
            cShowSwitches = bool.TryParse(GetAppProp("ShowSwitches"), out bool ss) ? ss : false;
            cMapPreview = bool.TryParse(GetAppProp("MapPreview"), out bool mp) ? mp : false;
            cCurrentCanDriver = Enum.TryParse(GetAppProp("CanDriver"), out CanDriver dr) ? dr : CanDriver.SLCAN;
            cShowCanDiagnostics = bool.TryParse(GetAppProp("CanDiagnostics"), out bool di) ? di : false;
            string port = GetAppProp("CanPort");
            cCanPort = string.IsNullOrEmpty(port) ? "COM7" : port;
            string hub = GetAppProp("CanHubAddress");
            cCanHubAddress = string.IsNullOrEmpty(hub) ? Can.CanHubInterface.DefaultAddress : hub;
            cInnoMakerDevice = int.TryParse(GetAppProp("InnoMakerDevice"), out int imd) && imd >= 0 ? imd : 0;
            cMasterMaintained = bool.TryParse(GetAppProp("MasterMaintained"), out bool mm) ? mm : false;
            cLogPID = bool.TryParse(GetAppProp("LogPID"), out bool lp) ? lp : false;
        }

        public static bool OpenFile(string FileName, bool IsNew = false)
        {
            bool Result = false;
            try
            {
                CheckFolders();

                if (IsNew) File.WriteAllText(FileName, ""); // Create empty property file

                if (File.Exists(FileName))
                {
                    Props.CurrentFile = FileName;
                    Properties.Settings.Default.Save();
                    Load(cProps, Props.CurrentFile);
                    string CurrentDir = Path.GetDirectoryName(Props.CurrentFile);

                    cAppPropsFileName = Path.Combine(ApplicationFolder, "AppData.txt");
                    if (!File.Exists(cAppPropsFileName)) File.WriteAllText(cAppPropsFileName, "");
                    Load(cAppProps, cAppPropsFileName);

                    cErrorsFileName = Path.Combine(ApplicationFolder, "Error Log.txt");
                    if (!File.Exists(cErrorsFileName)) File.WriteAllText(cErrorsFileName, "");

                    cActivityFileName = Path.Combine(ApplicationFolder, "Activity Log.txt");
                    if (!File.Exists(cActivityFileName)) File.WriteAllText(cActivityFileName, "");

                    LoadProperties();
                    Result = true;
                }
            }
            catch (Exception ex)
            {
                ShowMessage("Can not load profile: " + ex.Message);
            }
            return Result;
        }

        public static double PressureReading(int ModuleID, double Reading)
        {
            // y = Mx + B
            // M = (y2-y1)/(x2-x1)
            // B = y - Mx

            double Result = 0;
            try
            {
                double MinVol = GetPressureCal(ModuleID * 5);       // x1
                double MinPres = GetPressureCal(ModuleID * 5 + 1);  // y1
                double MaxVol = GetPressureCal(ModuleID * 5 + 2);   // x2
                double MaxPres = GetPressureCal(ModuleID * 5 + 3);  // y2
                double ZeroValue = GetPressureCal(ModuleID * 5 + 4);
                // Reading of 0 means no sensor signal, show 0 instead of the intercept
                if ((MaxPres - MinPres) > 0 && Reading > 0 && Reading >= ZeroValue)
                {
                    double M = (MaxPres - MinPres) / (MaxVol - MinVol);
                    double B = MaxPres - M * MaxVol;
                    Result = M * Reading + B;
                    if (Result < 0) Result = 0;
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/PressureReading: " + ex.Message);
            }
            return Result;
        }

        public static void SaveFormLocation(Form frm, string Instance = "")
        {
            try
            {
                if (frm == null)
                    return;

                // Thread-safe: marshal to UI thread if needed
                if (frm.InvokeRequired)
                {
                    frm.Invoke(new Action(() => SaveFormLocation(frm, Instance)));
                    return;
                }

                // --- Now we are guaranteed to be on the UI thread ---

                if (frm.WindowState == FormWindowState.Normal)
                {
                    string name = frm.Name + Instance + ".Left";
                    SetAppProp(name, frm.Left.ToString());

                    name = frm.Name + Instance + ".Top";
                    SetAppProp(name, frm.Top.ToString());
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/SaveFormLocation: " + ex.Message);
            }
        }

        public static void SetAppProp(string key, string value)
        {
            try
            {
                if (value != null)
                {
                    if (!cAppProps.TryGetValue(key, out var existingValue) || existingValue != value)
                    {
                        cAppProps[key] = value;
                        Save(cAppProps, cAppPropsFileName);
                    }
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("SetAppProp: " + ex.Message);
            }
        }

        public static void SetMaxPressure(int ModuleID, double NewMax)
        {
            if (ModuleID >= 0 && ModuleID < MaxModules && NewMax >= 0 && NewMax < 100000)
            {
                MaxPressure[ModuleID] = NewMax;
                SetProp("MaxPressure_" + ModuleID, NumberText(NewMax));
            }
        }

        public static void SetPressureCal(int Index, double Value)
        {
            PressureCals[Index] = Value;
            string key = "PressureCal_" + Index.ToString();
            SetProp(key, NumberText(Value));
        }

        public static void SetProp(string key, string value, bool IgnoreReadOnly = false)
        {
            try
            {
                if (value != null && (!ReadOnly || IgnoreReadOnly))
                {
                    if (!cProps.TryGetValue(key, out var existingValue) || existingValue != value)
                    {
                        cProps[key] = value;
                        Save(cProps, Props.CurrentFile);
                    }
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/Set: " + ex.Message);
            }
        }

        public static bool ShowFile(string FileName, string Location = null)
        {
            bool Result = false;
            try
            {
                string Name = "";
                if (Location == null)
                {
                    Name = ApplicationFolder + "\\" + FileName;
                }
                else
                {
                    Name = Location + "\\" + FileName;
                }

                if (File.Exists(Name))
                {
                    Process.Start(new ProcessStartInfo(Name) { UseShellExecute = true });
                    Result = true;
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Tools: OpenFile: " + ex.Message);
            }
            return Result;
        }

        public static bool ShowScaleGet(int ID)
        {
            bool result = false;
            if (ID >= 0 && ID < cShowScale.Count())
            {
                result = cShowScale[ID];
            }
            return result;
        }

        public static void ShowScales()
        {
            for (int i = 0; i < cShowScale.Count(); i++)
            {
                if (cShowScale[i])
                {
                    FormManager.ShowForm(new frmScaleDisplay(i), i.ToString());
                }
                else
                {
                    FormManager.CloseForm<frmScaleDisplay>(i.ToString());
                }
            }
        }

        public static void ShowScaleSet(int ID, bool NewVal)
        {
            if (ID >= 0 && ID < cShowScale.Count())
            {
                cShowScale[ID] = NewVal;
                SetProp("ShowScale_" + ID.ToString(), cShowScale[ID].ToString());
            }
            ShowScales();
        }

        public static void WriteActivityLog(string Message, bool Newline = false, bool NoDate = false)
        {
            string Line = "";
            string DF;
            try
            {
                TrimFile(cActivityFileName);

                if (Newline) Line = "\r\n";

                if (NoDate)
                {
                    DF = "hh:mm:ss";
                }
                else
                {
                    DF = "MMM-dd hh:mm:ss";
                }

                File.AppendAllText(cActivityFileName, Line + DateTime.Now.ToString(DF) + "  -  " + Message + "\r\n");
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/WriteActivityLog: " + ex.Message);
            }
        }

        public static void WriteErrorLog(string error)
        {
            try
            {
                TrimFile(cErrorsFileName);
                File.AppendAllText(cErrorsFileName, DateTime.Now.ToString("MMM-dd hh:mm:ss") + "  -  " + error + "\r\n\r\n");
            }
            catch (Exception)
            {
            }
        }

        public static void WriteLog(string LogName, string Message, bool NewLine = false, bool UseDate = false)
        {
            string Line = "";
            string DF = "";
            if (Message == null) Message = "";
            try
            {
                string FileName = ApplicationFolder + "\\" + LogName;
                TrimFile(FileName);

                if (NewLine) Line = "\r\n";

                if (UseDate)
                {
                    DF = "MMM-dd hh:mm:ss";
                }
                else
                {
                    DF = "hh:mm:ss";
                }

                if (UseDate || Message.Length > 0)
                {
                    File.AppendAllText(FileName, Line + DateTime.Now.ToString(DF) + "  -  " + Message + "\r\n");
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Tools: WriteLog: " + ex.Message);
            }
        }

        private static void CenterForm(Form form)
        {
            try
            {
                if (form == null)
                    return;

                // Thread-safe: marshal to UI thread if needed
                if (form.InvokeRequired)
                {
                    form.Invoke(new Action(() => CenterForm(form)));
                    return;
                }

                // --- Now we are guaranteed to be on the UI thread ---

                int screenWidth = Screen.PrimaryScreen.Bounds.Width;
                int screenHeight = Screen.PrimaryScreen.Bounds.Height;

                int formWidth = form.Width;
                int formHeight = form.Height;

                int xPosition = (screenWidth / 2) - (formWidth / 2);
                int yPosition = (screenHeight / 2) - (formHeight / 2);

                form.Location = new System.Drawing.Point(xPosition, yPosition);
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/CenterForm: " + ex.Message);
            }
        }

        private static bool CopyFolder(string sourcePath, string destinationPath)
        {
            try
            {
                Directory.CreateDirectory(destinationPath);

                // Copy all files
                foreach (string file in Directory.GetFiles(sourcePath))
                {
                    string destFile = Path.Combine(destinationPath, Path.GetFileName(file));
                    File.Copy(file, destFile, overwrite: true);
                }

                // Copy all subdirectories recursively
                foreach (string directory in Directory.GetDirectories(sourcePath))
                {
                    string destDir = Path.Combine(destinationPath, Path.GetFileName(directory));

                    // If any subfolder fails, bubble the failure upward
                    if (!CopyFolder(directory, destDir)) return false;
                }

                return true; // If we reached here, everything succeeded
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/CopyFolder: " + ex.Message);
                return false;
            }
        }

        private static bool IsSubfolder(string parentPath, string childPath)
        {
            // Normalize both paths (removes trailing slashes, resolves "..", etc.)
            string parent = Path.GetFullPath(parentPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

            string child = Path.GetFullPath(childPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

            return child.StartsWith(parent, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsValidWindowsFolderPath(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                    return false;

                // Check invalid characters
                if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                    return false;

                // Normalize path (throws if malformed)
                string full = Path.GetFullPath(path);

                // Check that the drive/root exists (e.g., "C:\")
                string root = Path.GetPathRoot(full);
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                    return false;

                // Check if folder exists OR can be created
                // (We test write permission by trying to create a temp file)
                string testDir = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
                if (string.IsNullOrEmpty(testDir))
                    return false;

                // Permission test: try writing a temp file
                string testFile = Path.Combine(testDir, Path.GetRandomFileName());
                try
                {
                    using (File.Create(testFile, 1, FileOptions.DeleteOnClose)) { }
                }
                catch
                {
                    return false; // cannot write here
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void Load(SortedDictionary<string, string> PropsDct, string DctPath)
        {
            try
            {
                PropsDct.Clear();
                foreach (var line in File.ReadLines(DctPath))
                {
                    int separatorIndex = line.IndexOf('=');
                    if (separatorIndex > 0 && separatorIndex < line.Length - 1)
                    {
                        string key = line.Substring(0, separatorIndex).Trim();
                        string value = line.Substring(separatorIndex + 1).Trim();
                        PropsDct[key] = value;
                    }
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/Load: " + ex.Message);
            }
        }

        private static void Save(SortedDictionary<string, string> PropsDct, string DctPath)
        {
            try
            {
                if (PropsDct.Count > 0 || !string.IsNullOrEmpty(DctPath))
                {
                    var lines = new List<string>();
                    foreach (var pair in PropsDct)
                    {
                        lines.Add($"{pair.Key}={pair.Value}");
                    }

                    File.WriteAllLines(DctPath, lines);
                }
            }
            catch (Exception ex)
            {
                WriteErrorLog("Props/Save: " + ex.Message);
            }
        }

        private static void TrimFile(string FileName, int MaxSize = 100000)
        {
            try
            {
                if (File.Exists(FileName))
                {
                    long FileSize = new FileInfo(FileName).Length;
                    if (FileSize > MaxSize)
                    {
                        // trim file
                        string[] Lines = File.ReadAllLines(FileName);
                        int Len = (int)Lines.Length;
                        int St = (int)(Len * .1); // skip first 10% of old lines
                        string[] NewLines = new string[Len - St];
                        Array.Copy(Lines, St, NewLines, 0, Len - St);
                        File.Delete(FileName);
                        File.AppendAllLines(FileName, NewLines);
                    }
                }
            }
            catch (Exception)
            {
            }
        }
    }

    public static class SubMenuLayout
    {
        public const int ButtonLeftOffset = 458;

        public const int ButtonSpacing = 76;

        public const int ButtonTopOffset = 603;

        public const int HeightOffset = -2;

        public const int LeftOffset = 240;

        public const int MainMenuHeight = 680;

        // main menu 782,680
        // sub menu 540,598
        // button 70,63
        public const int MainMenuWidth = 782;

        public const int TopOffset = 1;
        public const int WidthOffset = -242;

        public static void SetFormLayout(Form Sub, Form Main, Button btn)
        {
            try
            {
                if (Sub == null || Main == null)
                    return;

                // Thread-safe: marshal to UI thread if needed
                if (Sub.InvokeRequired)
                {
                    Sub.Invoke(new Action(() => SetFormLayout(Sub, Main, btn)));
                    return;
                }

                // --- Now we are guaranteed to be on the UI thread ---

                Sub.Left = Main.Left + LeftOffset;
                Sub.Top = Main.Top + TopOffset;
                Sub.Width = Main.Width + WidthOffset;
                Sub.Height = Main.Height + HeightOffset;

                if (btn != null)
                {
                    btn.Left = ButtonLeftOffset;
                    btn.Top = ButtonTopOffset;
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("Props/SetFormLayout: " + ex.Message);
            }
        }
    }
}