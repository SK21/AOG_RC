using RateController.Language;
using RateController.PGNs;
using RateController.RateMap;
using System;
using System.Diagnostics;

namespace RateController.Classes
{
    // why an ISOBUS product isn't on RC's rate (Group2_Step3_Prescription_State_Design.md § 4, cases 1-6)
    public enum RxCases
    {
        None = 0,           // on RC's rate, or nothing to report
        TurnedOff = 1,      // the implement turned prescription control (DDI 158) off after it was on
        Refused = 2,        // the implement refused 158 on
        Error = 3,          // the implement reports 158 = 2
        NoReply = 4,        // no reply from the implement after AOG-TC's resends
        NoTC = 5,           // no 0xF5 from AOG-TaskController for 3 s
        NoMatch = 6,        // AOG-TaskController is running, but no implement element is matched to the channel
        // 7-9: this product asks for the module's own rate, but the module isn't on it (0xF5 states byte), whatever VR is
        Shared = 7,         // its 158 is shared with a product on RC's rate: on its default rate, or the last rate
        NotReleased = 8,    // the module answered 158 = 0 with 1 or 2: it keeps RC control (default or last rate)
        LastRate = 9        // no 158 and no default rate: the module keeps RC's last rate
    }

    public class clsProduct
    {
        public byte CoverageUnits = 0;
        public PGN32500 ModuleRateSettings;
        public PGN32400 RateSensorData;
        private double AccumulatedLast = 0;
        private bool AccumulatedSeeded = false;
        private ApplicationMode cAppMode = ApplicationMode.ControlledUPM;
        private clsCalibrate cCalibrateOjbect = null;
        private ControlTypeEnum cControlType = 0;
        private int cCountsRev;
        private double cCurrentTankAmount = 0;
        private bool cEnabled = false;
        private bool cEnableProdDensity = false;
        private bool cFanOn;
        private double cHectaresPerMinute;
        private int cImplementAreaM2 = -1;      // ISOBUS: the implement's area at the last update, -1 = none yet
        private readonly Stopwatch cImplementAreaWatch = new Stopwatch();     // ISOBUS: time since cImplementAreaM2
        private double cImplementTotalLast = -1;     // ISOBUS: the implement's total at the last update, -1 = no base yet
        private double cImplementUPMLast = 0;        // ISOBUS: the implement's rate at the last change of its total
        private readonly Stopwatch cImplementTotalWatch = new Stopwatch();     // ISOBUS: time since cImplementTotalLast changed
        private double cHours1;
        private double cHours2;
        private int cManualPWM;
        private double cManualUPM = 0;
        private double cMeterCal = 0;
        private double cVirtualQuantity = 0;
        private double cMinUPM;
        private double cMinUPMbySpeed;
        private int cModuleID = -1;
        private byte cOffRateSetting;
        private bool cOnScreen;
        private double Coverage = 0;
        private double Coverage2 = 0;
        private double cProdDensity = 0;
        private int cProductID;
        private string cProductName = "";
        private string cQuantityDescription = "Lbs";
        private double cRateAlt = 100;
        private double cRateSet = 0;
        private int cSensorID = -1;
        private clsSensorSettings cSensorSettings;
        private int cSensorSettingsID = -1;
        private double cSessionTotalHectares = 0;
        private double cTankSize = 0;
        private QuantityUnits cQuantityUnit = QuantityUnits.Other;
        private ushort cQuantityDDI = 0;        // Other only: ISO rate DDI, 0 = none
        private double cQuantityFactor = 0;     // Other only: litres, kg or seeds in one unit
        private double cUnitsApplied = 0;
        private double cUnitsApplied2 = 0;
        private double CurrentWorkedArea_Hc = 0;
        private bool cUseAltRate = false;
        private bool cUseMinUPMbySpeed = false;
        private bool cUseOffRateAlarm;
        private PGN32502 SensorControlSettings;
        private Stopwatch UpdateStopWatch;

        public clsProduct(int ProdID)
        {
            cProductID = ProdID;
            RateSensorData = new PGN32400(this);
            ModuleRateSettings = new PGN32500(this);
            SensorControlSettings = new PGN32502(this);

            if (cProductID > Props.MaxProducts - 3)
            {
                cControlType = ControlTypeEnum.Fan;
            }

            UpdateStopWatch = new Stopwatch();
        }

        #region Control edit

        public byte Brakepoint
        {
            get { return cSensorSettings.BrakePoint; }
            set
            {
                cSensorSettings.BrakePoint = value;
            }
        }

        public byte Deadband
        {
            get { return cSensorSettings.DeadBand; }
            set
            {
                cSensorSettings.DeadBand = value;
            }
        }

        public int KI
        {
            get { return cSensorSettings.KI; }
            set
            {
                cSensorSettings.KI = (byte)value;
            }
        }

        public int KP
        {
            get { return cSensorSettings.KP; }
            set
            {
                cSensorSettings.KP = (byte)value;
            }
        }

        public byte MaxMotorIntegral
        {
            get { return cSensorSettings.MaxIntegral; }
            set
            {
                cSensorSettings.MaxIntegral = value;
            }
        }

        public int MaxPWMadjust
        {
            get { return cSensorSettings.MaxPWM; }
            set
            {
                cSensorSettings.MaxPWM = (byte)value;
            }
        }

        public int MinPWMadjust
        {
            get { return cSensorSettings.MinPWM; }
            set
            {
                cSensorSettings.MinPWM = (byte)value;
            }
        }

        public byte PIDslowAdjust
        {
            get { return cSensorSettings.PIDslowAdjust; }
            set
            {
                cSensorSettings.PIDslowAdjust = value;
            }
        }

        public byte PIDtime
        {
            get { return cSensorSettings.PIDtime; }
            set
            {
                cSensorSettings.PIDtime = value;
            }
        }

        public UInt16 PulseMaxHz
        {
            get { return cSensorSettings.PulseMaxHz; }
            set { cSensorSettings.PulseMaxHz = value; }
        }

        public byte PulseMinHz
        {
            get { return cSensorSettings.PulseMinHz; }
            set
            { cSensorSettings.PulseMinHz = value; }
        }

        public byte PulseSampleSize
        {
            get { return cSensorSettings.PulseSampleSize; }
            set { cSensorSettings.PulseSampleSize = value; }
        }

        public clsSensorSettings RateSensor
        { get { return cSensorSettings; } }

        public byte SlewRate
        {
            get { return cSensorSettings.SlewRate; }
            set
            {
                cSensorSettings.SlewRate = value;
            }
        }

        public UInt16 TimedAdjust
        {
            get { return cSensorSettings.TimedAdjust; }
            set
            {
                cSensorSettings.TimedAdjust = value;
            }
        }

        public byte TimedMinStart
        {
            get { return cSensorSettings.TimedMinStart; }
            set
            {
                cSensorSettings.TimedMinStart = value;
            }
        }

        public int TimedPause
        {
            get { return cSensorSettings.TimedPause; }
            set
            {
                if (value >= 20 && value <= 2000) cSensorSettings.TimedPause = (ushort)value;
            }
        }

        #endregion Control edit

        public ApplicationMode AppMode
        {
            // ISOBUS mode: always Controlled UPM; the stored mode is kept for RC boards mode
            get { return Props.IsobusMode ? ApplicationMode.ControlledUPM : cAppMode; }
            set
            { cAppMode = value; }
        }

        public clsCalibrate CalibrateOjbect
        {
            get { return cCalibrateOjbect; }
            set { cCalibrateOjbect = value; }
        }

        public ControlTypeEnum ControlType
        {
            get
            {
                if (cProductID > Props.MaxProducts - 3)
                {
                    return ControlTypeEnum.Fan;
                }
                else
                {
                    return cControlType;
                }
            }
            set
            {
                if (cProductID > Props.MaxProducts - 3)
                {
                    cControlType = ControlTypeEnum.Fan;
                }
                else
                {
                    bool wasMotor = cControlType != ControlTypeEnum.Valve && cControlType != ControlTypeEnum.ComboClose && cControlType != ControlTypeEnum.ComboCloseTimed;
                    bool isValve = value == ControlTypeEnum.Valve || value == ControlTypeEnum.ComboClose || value == ControlTypeEnum.ComboCloseTimed;
                    if (wasMotor && isValve) cManualPWM = 0;
                    cControlType = value;
                }
            }
        }

        public bool BinEmpty
        { get { return RateSensorData.BinEmpty; } }

        public int CountsRev
        {
            get { return cCountsRev; }
            set
            {
                if (value >= 0 && value < 10000)
                {
                    cCountsRev = value;
                }
            }
        }

        public double CurrentTankAmount
        {
            get { return cCurrentTankAmount; }
            set
            {
                if (value > 0)
                {
                    cCurrentTankAmount = value;
                    if (cCurrentTankAmount > TankSize) cCurrentTankAmount = TankSize;
                }
                else
                {
                    cCurrentTankAmount = 0;
                }
            }
        }

        public double ElapsedTime
        { get { return RateSensorData.ElapsedTime(); } }

        public bool Enabled
        {
            get { return cEnabled; }
            set
            {
                cEnabled = value;
            }
        }

        public bool EnableProdDensity
        { get { return cEnableProdDensity; } set { cEnableProdDensity = value; } }

        /// <summary>Density applies: on, set, and the quantity is mass (lb, kg, t, or an Other unit of mass type).
        /// An Other unit with no type counts too, so an older profile keeps working. As the ISOBUS firmware's
        /// TC_QtyIsMass: with a volume unit the meter is already volumetric, seeds are counted.</summary>
        public bool DensityActive()
        {
            ushort DDI = QuantityDDI;
            return cEnableProdDensity && cProdDensity > 0 && (DDI == 6 || DDI == 0);
        }

        public bool EraseAccumulatedUnits { get; set; }

        // fan started by the operator from the main screen. Not saved: a fan is stopped
        // every time the app starts.
        public bool FanOn
        {
            get { return cFanOn; }
            set
            {
                if (value && !cFanOn) FanStartTime = DateTime.Now;
                cFanOn = value;
            }
        }

        // when the fan was last started, for the off-rate alarm's spin-up grace
        public DateTime FanStartTime { get; private set; } = DateTime.MinValue;

        // fan set to Control Speed on Products > Settings (Monitor Only = Document Applied)
        public bool FanControlSpeed
        { get { return cControlType == ControlTypeEnum.Fan && AppMode != ApplicationMode.DocumentApplied; } }

        // fan the module should drive to its Target RPM, regardless of master, sections,
        // speed and auto/manual
        public bool FanRunning
        { get { return FanControlSpeed && cEnabled && cFanOn; } }

        public double Hours1
        { get { return cHours1; } }

        public double Hours2
        { get { return cHours2; } }

        public int ID
        { get { return cProductID; } }

        public int ManualPWM
        {
            get { return cManualPWM; }
            set
            {
                if (cControlType == ControlTypeEnum.Valve || cControlType == ControlTypeEnum.ComboClose
                    || cControlType == ControlTypeEnum.ComboCloseTimed)
                {
                    if (value < -255) cManualPWM = -255;
                    else if (value > 255) cManualPWM = 255;
                    else cManualPWM = value;
                }
                else
                {
                    if (value < 0) cManualPWM = 0;
                    else if (value > 255) cManualPWM = 255;
                    else cManualPWM = (byte)value;
                }
            }
        }

        public double ManualUPM
        {
            get { return cManualUPM; }
            set
            {
                if (value >= 0 && value < 50001) cManualUPM = value;
            }
        }

        public double MeterCal
        {
            get { return cMeterCal; }
            set
            {
                if (value > 0 && value < 16701)
                {
                    cMeterCal = value;
                }
            }
        }

        public double MinUPM
        {
            get { return cMinUPM; }
            set
            {
                if (value >= 0 && value < 1000)
                {
                    cMinUPM = value;
                }
                else
                {
                    throw new ArgumentException("Invalid value.");
                }
            }
        }

        public double MinUPMbySpeed
        {
            get { return cMinUPMbySpeed; }
            set
            {
                if (value >= 0 && value < 50)
                {
                    cMinUPMbySpeed = value;
                }
                else
                {
                    throw new ArgumentException("Invalid value.");
                }
            }
        }

        public int ModuleID
        {
            get { return cModuleID; }
            set
            {
                if (value >= 0 && value < Props.MaxModules)
                {
                    cModuleID = value;
                }
            }
        }

        public bool ModuleSending
        { get { return RateSensorData.ModuleSending(); } }

        public byte OffRateSetting
        {
            get { return cOffRateSetting; }
            set
            {
                if (value >= 0 && value <= 60)
                {
                    cOffRateSetting = value;
                }
                else
                {
                    throw new ArgumentException("Invalid Off-rate setting.");
                }
            }
        }

        public double ProdDensity
        { get { return cProdDensity; } set { cProdDensity = value; } }

        public string ProductName
        {
            get
            {
                if (cControlType == ControlTypeEnum.Fan)
                {
                    cProductName = "Fan " + (3 + cProductID - Props.MaxProducts).ToString();
                }
                return cProductName;
            }
            set
            {
                if (cControlType == ControlTypeEnum.Fan)
                {
                    cProductName = "Fan " + (3 + cProductID - Props.MaxProducts).ToString();
                }
                else
                {
                    cProductName = Core.Tls.ClipText(value, 20);
                    if (cProductName.Length == 0)
                    {
                        cProductName = Lang.lgProduct + " " + (char)('A' + cProductID);
                    }
                }
            }
        }

        public string QuantityDescription
        {
            get { return cQuantityDescription; }
            set
            {
                if (value.Length > 20)
                {
                    cQuantityDescription = value.Substring(0, 20);
                }
                else if (value.Length == 0)
                {
                    cQuantityDescription = "Lbs";
                }
                else
                {
                    cQuantityDescription = value;
                }
            }
        }

        public double RateAlt
        {
            get { return cRateAlt; }
            set
            {
                if (value >= 0 && value < 151) cRateAlt = value;
            }
        }

        public double RateSet
        {
            get { return cRateSet; }
            set
            {
                if (value >= 0 && value < 50001 && (cRateSet != value))
                {
                    cRateSet = value;
                }
            }
        }

        public byte SensorID
        {
            get { return (byte)cSensorID; }
            set
            {
                if (value >= 0 && value < Props.MaxSensorsPerModule) cSensorID = value;
            }
        }

        public double TankSize
        {
            get { return cTankSize; }
            set { cTankSize = value; }
        }

        // Quantity units, in QuantityUnits order: the name RC shows (QuantityDescription), its abbreviation
        // for the quantity label and for rates (RateAbbr + "/" + coverage), the ISO rate DDI sent to a task
        // controller (1 volume, 6 mass, 11 count per area) and how many litres, kg or seeds one unit is.
        // Other: the user's own name, DDI and factor; its name is clipped where an abbreviation is shown.
        private static readonly (string Name, string Abbr, string RateAbbr, ushort DDI, double Factor)[] UnitTable =
        {
            ("Gallons", "gal", "gal", 1, 4.54609),          // Imp. gallons
            ("Gallons", "gal", "gal", 1, 3.785411784),      // US gallons
            ("Litres", "L", "L", 1, 1),
            ("Lbs", "lb", "lb", 6, 0.45359237),
            ("kg", "kg", "kg", 6, 1),
            ("Tonnes", "t", "t", 6, 1000),
            ("Seeds", "sds", "seeds", 11, 1),
            ("kSeeds", "ks", "ks", 11, 1000),               // 1000 seeds
            ("", "", "", 0, 0),                             // Other
        };

        /// <summary>The quantity's short form for the quantity label: "L", "lb", "sds" …; an Other unit's
        /// typed name clipped to 3 characters.</summary>
        public string QuantityAbbr()
        {
            return cQuantityUnit == QuantityUnits.Other ? Core.Tls.ClipText(cQuantityDescription, 3) : UnitTable[(int)cQuantityUnit].Abbr;
        }

        public QuantityUnits QuantityUnit
        {
            get { return cQuantityUnit; }
            set
            {
                if ((int)value >= 0 && (int)value < UnitTable.Length)
                {
                    cQuantityUnit = value;
                    if (value != QuantityUnits.Other) cQuantityDescription = UnitTable[(int)value].Name;
                }
            }
        }

        /// <summary>Other only: the ISO rate DDI (1, 6 or 11), 0 = none. Standard units return their own.</summary>
        public ushort QuantityDDI
        {
            get { return cQuantityUnit == QuantityUnits.Other ? cQuantityDDI : UnitTable[(int)cQuantityUnit].DDI; }
            set { if (value == 0 || value == 1 || value == 6 || value == 11) cQuantityDDI = value; }
        }

        /// <summary>Litres, kg or seeds in one unit: the table's for a standard unit, OtherFactor for Other.</summary>
        public static double UnitFactor(QuantityUnits Unit, double OtherFactor)
        {
            return Unit == QuantityUnits.Other ? OtherFactor
                : ((int)Unit >= 0 && (int)Unit < UnitTable.Length ? UnitTable[(int)Unit].Factor : 0);
        }

        /// <summary>The ISO rate DDI (1, 6 or 11) of a standard unit, 0 for Other.</summary>
        public static ushort UnitDDI(QuantityUnits Unit)
        {
            return Unit != QuantityUnits.Other && (int)Unit >= 0 && (int)Unit < UnitTable.Length ? UnitTable[(int)Unit].DDI : (ushort)0;
        }

        /// <summary>Other only: litres, kg or seeds in one unit. Standard units return their own.</summary>
        public double QuantityFactor
        {
            get { return cQuantityUnit == QuantityUnits.Other ? cQuantityFactor : UnitTable[(int)cQuantityUnit].Factor; }
            set { if (value >= 0 && value <= 1000000) cQuantityFactor = value; }
        }

        // the unit an older profile's free-text quantity name stands for; "Gallons" is US or Imp, so Other
        public static QuantityUnits UnitFromText(string Text)
        {
            QuantityUnits Result = QuantityUnits.Other;
            switch ((Text ?? "").Trim().ToLowerInvariant())
            {
                case "l":
                case "litre":
                case "litres":
                case "liter":
                case "liters":
                    Result = QuantityUnits.Litres;
                    break;

                case "lb":
                case "lbs":
                case "pound":
                case "pounds":
                    Result = QuantityUnits.Lbs;
                    break;

                case "kg":
                    Result = QuantityUnits.Kg;
                    break;

                case "seeds":
                    Result = QuantityUnits.Seeds;
                    break;
            }
            return Result;
        }

        public bool UseAltRate
        { get { return cUseAltRate; } set { cUseAltRate = value; } }

        /// <summary>VR for this product: the one global VR (Rx) button in both modes (Rx_HandBack_vs_OffMap_Design.md
        /// § 7.1; per product in ISOBUS mode from b81057ef until 2026-12-04). ISOBUS mode: a product whose module changed
        /// (clsIsobusProducts.Reconfigured, § 10 e) gets no Rx request until checked.</summary>
        public bool VariableRate()
        {
            bool Result = Props.VariableRateEnabled;
            if (Result && Props.IsobusMode && Core.TCrate?.IsobusProducts != null && Core.TCrate.IsobusProducts.Reconfigured(cProductID)) Result = false;
            return Result;
        }

        public bool UseMinUPMbySpeed
        {
            get { return cUseMinUPMbySpeed; }
            set { cUseMinUPMbySpeed = value; }
        }

        public bool UseOffRateAlarm
        { get { return cUseOffRateAlarm; } set { cUseOffRateAlarm = value; } }

        private string IDname
        { get { return "Product_" + cProductID.ToString() + "_"; } }

        public double AverageRate()
        {
            if (ProductOn() && Coverage > 0)
            {
                double V = (cUnitsApplied / Coverage);
                if (DensityActive()) V *= cProdDensity;
                return V;
            }
            else
            {
                return 0;
            }
        }

        public string CoverageDescription()
        {
            return Props.CoverageDescriptions[CoverageUnits];
        }

        public double CurrentCoverage()
        {
            return Coverage;
        }

        public double CurrentCoverage2()
        {
            return Coverage2;
        }

        public double CurrentRate()
        {
            if (ProductOn())
            {
                double V = RateApplied();
                if (DensityActive()) V *= cProdDensity;
                return V;
            }
            else
            {
                return 0;
            }
        }

        /// <summary>The rate for a map row: on / off from the live section state, not the worked width of the
        /// last product update (up to 1 s old), so the row's edge sits where the sections switched. In ISOBUS
        /// mode (RC's sections mean nothing) and for a fan, the same as CurrentRate.</summary>
        public double MapRate()
        {
            double Result = 0;
            if (Props.IsobusMode || ControlType == ControlTypeEnum.Fan)
            {
                Result = CurrentRate();
            }
            else if (RateSensorData.Connected() && (Core.Outputs.ProductWorkingWidth(cProductID) > 0 || Props.RateCalibrationOn))
            {
                Result = RateApplied();
                if (DensityActive()) Result *= cProdDensity;
            }
            return Result;
        }

        public double Hz()
        {
            return RateSensorData.Hz;
        }

        public bool IsNew()
        {
            bool Result = true;
            if (bool.TryParse(Props.GetProp(IDname + "IsNew"), out bool nw)) Result = nw;
            return Result;
        }

        public void Load()
        {
            int tmp;

            Props.TryParseNumber(Props.GetProp(IDname + "Coverage"), out Coverage);
            Props.TryParseNumber(Props.GetProp(IDname + "Coverage2"), out Coverage2);
            byte.TryParse(Props.GetProp(IDname + "CoverageUnits"), out CoverageUnits);

            Props.TryParseNumber(Props.GetProp(IDname + "QuantityApplied"), out cUnitsApplied);
            Props.TryParseNumber(Props.GetProp(IDname + "QuantityApplied2"), out cUnitsApplied2);

            if (Props.TryParseNumber(Props.GetProp(IDname + "AccumulatedLast"), out double oa))
            {
                AccumulatedLast = oa;
                AccumulatedSeeded = true;
            }

            cQuantityDescription = Props.GetProp(IDname + "QuantityDescription");
            if (cQuantityDescription == "") cQuantityDescription = "Lbs";

            // the unit; an older profile has only the name, which is matched and kept as it is
            if (Enum.TryParse(Props.GetProp(IDname + "QuantityUnit"), true, out QuantityUnits qu) && Enum.IsDefined(typeof(QuantityUnits), qu))
            {
                cQuantityUnit = qu;
            }
            else
            {
                cQuantityUnit = UnitFromText(cQuantityDescription);
            }
            if (cQuantityUnit != QuantityUnits.Other) cQuantityDescription = UnitTable[(int)cQuantityUnit].Name;
            cQuantityDDI = 0;
            if (ushort.TryParse(Props.GetProp(IDname + "QuantityDDI"), out ushort qd)) QuantityDDI = qd;
            cQuantityFactor = 0;
            if (Props.TryParseNumber(Props.GetProp(IDname + "QuantityFactor"), out double qf)) QuantityFactor = qf;

            Props.TryParseNumber(Props.GetProp(IDname + "RateSet"), out cRateSet);
            if (cRateSet < 0 || cRateSet > 50000) cRateSet = 0;

            Props.TryParseNumber(Props.GetProp(IDname + "RateAlt"), out cRateAlt);

            Props.TryParseNumber(Props.GetProp(IDname + "cProdDensity"), out cProdDensity);
            bool.TryParse(Props.GetProp(IDname + "cEnableProdDensity"), out cEnableProdDensity);

            Props.TryParseNumber(Props.GetProp(IDname + "FlowCal"), out cMeterCal);
            if (Props.TryParseNumber(Props.GetProp(IDname + "TankSize"), out double ts)) cTankSize = ts;

            if (Props.TryParseNumber(Props.GetProp(IDname + "ManualUPM"), out double mu)) cManualUPM = mu;

            cProductName = Props.GetProp(IDname + "ProductName");

            int.TryParse(Props.GetProp(IDname + "CountsRev"), out cCountsRev);

            bool.TryParse(Props.GetProp(IDname + "OffRateAlarm"), out cUseOffRateAlarm);
            byte.TryParse(Props.GetProp(IDname + "OffRateSetting"), out cOffRateSetting);

            Props.TryParseNumber(Props.GetProp(IDname + "MinUPM"), out cMinUPM);
            Props.TryParseNumber(Props.GetProp(IDname + "MinUPMbySpeed"), out cMinUPMbySpeed);
            if (bool.TryParse(Props.GetProp(IDname + "UseMinUPMbySpeed"), out bool ms)) cUseMinUPMbySpeed = ms;

            tmp = 0;
            int.TryParse(Props.GetProp(IDname + "ManualPWM"), out tmp);
            cManualPWM = tmp;

            if (ID > Props.MaxProducts - 3)
            {
                cControlType = ControlTypeEnum.Fan;
            }
            else
            {
                Enum.TryParse(Props.GetProp(IDname + "ValveType"), true, out cControlType);
            }

            if (bool.TryParse(Props.GetProp(IDname + "OnScreen"), out bool OS))
            {
                cOnScreen = OS;
            }
            else
            {
                cOnScreen = true;
            }

            if (Props.TryParseNumber(Props.GetProp(IDname + "Hours1"), out double h1)) cHours1 = h1;
            if (Props.TryParseNumber(Props.GetProp(IDname + "Hours2"), out double h2)) cHours2 = h2;
            if (Enum.TryParse(Props.GetProp(IDname + "AppMode"), true, out ApplicationMode am)) cAppMode = am;

            // a fan is either Monitor Only (Document Applied) or Control Speed (Controlled UPM);
            // a mode left from when the Mode page applied to fans counts as Control Speed
            if (cControlType == ControlTypeEnum.Fan && cAppMode != ApplicationMode.DocumentApplied) cAppMode = ApplicationMode.ControlledUPM;

            if (int.TryParse(Props.GetProp(IDname + "SensorSettings"), out int ss)) cSensorSettingsID = ss;
            if (bool.TryParse(Props.GetProp(IDname + "Enabled"), out bool pe)) cEnabled = pe;

            if (int.TryParse(Props.GetProp(IDname + "ModuleID"), out int mi)) ModuleID = mi;
            if (int.TryParse(Props.GetProp(IDname + "SensorID"), out int si)) SensorID = (byte)si;

            CurrentTankAmount = Props.TryParseNumber(Props.GetProp(IDname + "CurrentTankAmount"), out double ta) ? ta : 0;

            LoadSensorSettings();
        }

        public void LoadSensorSettings()
        {
            cSensorSettings = new clsSensorSettings(cSensorSettingsID);
            cSensorSettingsID = cSensorSettings.ID; // for new records
        }

        public double MinUPMinUse()
        {
            double Result = cMinUPM;
            if (cUseMinUPMbySpeed)
            {
                Result = FloorUPMfromSpeed(cMinUPMbySpeed);
            }

            // Scale the floor to the active working width so a partial-width pass
            // isn't floored to the full-implement minimum (which over-applies on the
            // sections still on). All sections on -> factor 1 -> unchanged.
            // FloorUPMfromSpeed/SpeedFromFloorUPM stay on full configured width for the
            // UI preview (sections are off while parked in the menu); the active-width
            // scaling lives here, on the runtime-only path (PGN32500 via ProductOn).
            // Widths are the product's boom (the default boom = all of RC's sections).
            // Constant UPM is not scaled: each dispenser keeps its speed when others shut off.
            double fullWidth = Core.Outputs.ProductTotalWidth(cProductID);
            if (fullWidth > 0 && AppMode != ApplicationMode.ConstantUPM) Result *= Core.Outputs.ProductWorkingWidth(cProductID) / fullWidth;

            return Result;
        }

        // Manual (mode 5) flow scaled to the sections currently on. The typed value is
        // total machine output with every section running; flow tracks width because a
        // single product is applied uniformly across the implement, so one dispenser of
        // N shutting off removes its share of both the flow and the ground covered.
        // Requires one section per dispenser (see the warning on frmMenuMode).
        // Master off -> WorkingWidth is 0 -> no flow, same as a real sensor would read.
        // Widths are the product's boom (the default boom = all of RC's sections).
        public double ManualUPMinUse()
        {
            double Result = 0;
            double fullWidth = Core.Outputs.ProductTotalWidth(cProductID);
            if (fullWidth > 0) Result = cManualUPM * Core.Outputs.ProductWorkingWidth(cProductID) / fullWidth;
            return Result;
        }

        // The UPM floor produced by holding control down to a given minimum ground
        // speed, at the current target rate and active section width.
        // minSpeed is in the user's display units (mph or km/h).
        public double FloorUPMfromSpeed(double minSpeed)
        {
            double KPH = minSpeed;
            if (!Props.UseMetric) KPH *= Props.MPHtoKPH;
            double HPM = Core.Outputs.ProductTotalWidth(cProductID) * KPH / 600.0;   // hectares per minute, the product's full boom
            double Result = TargetRate() * HPM;
            if (CoverageUnits == 0) Result *= 2.47105;
            return Result;
        }

        // The minimum ground speed (user display units) that a given UPM floor
        // corresponds to, at the current target rate and active section width.
        // Returns 0 when it cannot be resolved (no target rate / zero width).
        public double SpeedFromFloorUPM(double upm)
        {
            double Result = 0;
            double upmPerUnitSpeed = FloorUPMfromSpeed(1.0);   // linear, so this is the slope
            if (upmPerUnitSpeed > 0) Result = upm / upmPerUnitSpeed;
            return Result;
        }

        public bool ProductOn(bool IncludeCalibration = true)
        {
            bool Result = false;
            if (ControlType == ControlTypeEnum.Fan)
            {
                Result = RateSensorData.Connected();
            }
            else
            {
                if (IncludeCalibration)
                {
                    Result = (RateSensorData.Connected() && (cHectaresPerMinute > 0 || Props.RateCalibrationOn));
                }
                else
                {
                    Result = (RateSensorData.Connected() && cHectaresPerMinute > 0);
                }
            }
            return Result;
        }

        public double Pulses(double MeterCal)
        {
            // applied total as pulses at the given cal factor, use the same cal at both ends of a difference
            return cUnitsApplied * MeterCal;
        }

        public double PWM()
        {
            return RateSensorData.PWMsetting;
        }

        public double RateApplied()
        {
            double Result = 0;
            switch (CoverageUnits)
            {
                case 0:
                    // acres
                    if (AppMode == ApplicationMode.ControlledUPM || AppMode == ApplicationMode.DocumentApplied)
                    {
                        // section controlled UPM or Document applied
                        if (cHectaresPerMinute > 0) Result = RateSensorData.UPM / (cHectaresPerMinute * 2.47105);
                    }
                    else if (AppMode == ApplicationMode.ConstantUPM)
                    {
                        // Constant UPM
                        // same upm no matter how many sections are on
                        double HPM = Core.Outputs.ProductTotalWidth(cProductID) * Props.Speed_KMH / 600.0;   // the product's full boom
                        if (HPM > 0) Result = RateSensorData.UPM / (HPM * 2.47105);
                    }
                    else if (AppMode == ApplicationMode.DocumentAppliedManual)
                    {
                        // manually entered flow, no sensor/module
                        // Deliberately total width, not working width: sections off cut the
                        // flow and the ground covered by the same fraction, so the two cancel
                        // and rate/area is unchanged. Scaling the flow then dividing by
                        // working width gives the identical answer but divides by zero when
                        // parked with everything off.
                        double HPM = Core.Outputs.ProductTotalWidth(cProductID) * Props.Speed_KMH / 600.0;   // the product's full boom
                        if (HPM > 0) Result = cManualUPM / (HPM * 2.47105);
                    }
                    else
                    {
                        // Document target rate
                        Result = TargetRate();
                    }
                    break;

                case 1:
                    // hectares
                    if (AppMode == ApplicationMode.ControlledUPM || AppMode == ApplicationMode.DocumentApplied)
                    {
                        // section controlled UPM or Document applied
                        if (cHectaresPerMinute > 0) Result = RateSensorData.UPM / cHectaresPerMinute;
                    }
                    else if (AppMode == ApplicationMode.ConstantUPM)
                    {
                        // Constant UPM
                        // same upm no matter how many sections are on
                        double HPM = Core.Outputs.ProductTotalWidth(cProductID) * Props.Speed_KMH / 600.0;   // the product's full boom
                        if (HPM > 0) Result = RateSensorData.UPM / HPM;
                    }
                    else if (AppMode == ApplicationMode.DocumentAppliedManual)
                    {
                        // manually entered flow, no sensor/module
                        // total width, not working width - see the acres case above
                        double HPM = Core.Outputs.ProductTotalWidth(cProductID) * Props.Speed_KMH / 600.0;   // the product's full boom
                        if (HPM > 0) Result = cManualUPM / HPM;
                    }
                    else
                    {
                        // Document target rate
                        Result = TargetRate();
                    }
                    break;

                case 2:
                    // minutes
                    if (AppMode == ApplicationMode.DocumentTarget)
                    {
                        // document target rate
                        Result = TargetRate();
                    }
                    else if (AppMode == ApplicationMode.DocumentAppliedManual)
                    {
                        Result = ManualUPMinUse();
                    }
                    else
                    {
                        Result = RateSensorData.UPM;
                    }
                    break;

                default:
                    // hours
                    if (AppMode == ApplicationMode.DocumentTarget)
                    {
                        // document target rate
                        Result = TargetRate();
                    }
                    else if (AppMode == ApplicationMode.DocumentAppliedManual)
                    {
                        Result = ManualUPMinUse() * 60;
                    }
                    else
                    {
                        Result = RateSensorData.UPM * 60;
                    }
                    break;
            }

            return Result;
        }

        public void ResetApplied()
        {
            cUnitsApplied = 0;
            EraseAccumulatedUnits = true;
        }

        public void ResetApplied2()
        {
            cUnitsApplied2 = 0;
        }

        public void ResetCoverage()
        {
            Coverage = 0;
        }

        public void ResetCoverage2()
        {
            Coverage2 = 0;
        }

        public void ResetHours1()
        {
            cHours1 = 0;
        }

        public void ResetHours2()
        {
            cHours2 = 0;
        }

        public void Save()
        {
            Props.SetProp(IDname + "IsNew", "false");
            Props.SetProp(IDname + "Coverage", Props.NumberText(Coverage));
            Props.SetProp(IDname + "Coverage2", Props.NumberText(Coverage2));
            Props.SetProp(IDname + "CoverageUnits", CoverageUnits.ToString());

            Props.SetProp(IDname + "QuantityDescription", cQuantityDescription);

            Props.SetProp(IDname + "QuantityApplied", Props.NumberText(cUnitsApplied));
            Props.SetProp(IDname + "QuantityApplied2", Props.NumberText(cUnitsApplied2));
            Props.SetProp(IDname + "AccumulatedLast", Props.NumberText(AccumulatedLast));

            Props.SetProp(IDname + "cProdDensity", Props.NumberText(cProdDensity));
            Props.SetProp(IDname + "cEnableProdDensity", cEnableProdDensity.ToString());

            Props.SetProp(IDname + "RateSet", Props.NumberText(cRateSet));
            Props.SetProp(IDname + "RateAlt", Props.NumberText(cRateAlt));
            Props.SetProp(IDname + "FlowCal", Props.NumberText(cMeterCal));
            Props.SetProp(IDname + "TankSize", Props.NumberText(TankSize));
            Props.SetProp(IDname + "QuantityUnit", cQuantityUnit.ToString());
            Props.SetProp(IDname + "QuantityDDI", cQuantityDDI.ToString());
            Props.SetProp(IDname + "QuantityFactor", Props.NumberText(cQuantityFactor));
            Props.SetProp(IDname + "ManualUPM", Props.NumberText(cManualUPM));
            Props.SetProp(IDname + "ValveType", cControlType.ToString());

            Props.SetProp(IDname + "ProductName", cProductName);

            Props.SetProp(IDname + "CountsRev", cCountsRev.ToString());

            Props.SetProp(IDname + "OffRateAlarm", cUseOffRateAlarm.ToString());
            Props.SetProp(IDname + "OffRateSetting", cOffRateSetting.ToString());

            Props.SetProp(IDname + "MinUPM", Props.NumberText(cMinUPM));
            Props.SetProp(IDname + "MinUPMbySpeed", Props.NumberText(cMinUPMbySpeed));
            Props.SetProp(IDname + "UseMinUPMbySpeed", cUseMinUPMbySpeed.ToString());

            Props.SetProp(IDname + "ManualPWM", cManualPWM.ToString());

            Props.SetProp(IDname + "OnScreen", cOnScreen.ToString());

            Props.SetProp(IDname + "Hours1", Props.NumberText(cHours1));
            Props.SetProp(IDname + "Hours2", Props.NumberText(cHours2));

            Props.SetProp(IDname + "AppMode", cAppMode.ToString());

            Props.SetProp(IDname + "SensorSettings", cSensorSettingsID.ToString());
            Props.SetProp(IDname + "Enabled", cEnabled.ToString());

            Props.SetProp(IDname + "ModuleID", cModuleID.ToString());
            Props.SetProp(IDname + "SensorID", cSensorID.ToString());

            Props.SetProp(IDname + "CurrentTankAmount", Props.NumberText(cCurrentTankAmount));

            cSensorSettings.Save();

            string RxPath = JobManager.MapPath(JobManager.CurrentJob?.ID ?? -1);
            if (!string.IsNullOrEmpty(RxPath)) Core.Products.SaveSidecar(RxPath);
        }

        public void SendSensorSettings()
        {
            SensorControlSettings.Send();
        }

        public double SessionTotalHectares()
        {
            return cSessionTotalHectares;
        }

        public double TargetRate(bool UseRateSet = false)
        {
            double Result = 0;
            if (cEnabled && cControlType == ControlTypeEnum.Fan)
            {
                // a fan runs at its Target RPM: no rate map, no alternate rate
                Result = cRateSet;
            }
            else if (cEnabled)
            {
                if (VariableRate() && !Props.RateCalibrationOn && !UseRateSet)
                {
                    Result = MapController.GetRateWithLookAhead(ID);
                }
                else
                {
                    Result = cRateSet;
                    if (UseAltRate) Result *= cRateAlt * 0.01;
                }
            }
            return Result;
        }

        /// <summary>True when the unit can go to a task controller: it has an ISO type and a factor,
        /// the product is a rate product (not a fan) and the rate is per area (acres or hectares).</summary>
        public bool TCcanSend()
        {
            return QuantityDDI != 0 && QuantityFactor > 0 && cControlType != ControlTypeEnum.Fan && CoverageUnits <= 1;
        }

        /// <summary>True when this product's rate is sent to the task controller.</summary>
        public bool TCsending()
        {
            return Props.IsobusMode && TCcanSend();
        }

        /// <summary>The ISO rate DDI sent to the task controller: 1 volume, 6 mass, 11 count per area; 0 = not sent.</summary>
        public ushort TCddi()
        {
            return TCsending() ? QuantityDDI : (ushort)0;
        }

        /// <summary>The target rate in the ISO unit of TCddi(): DDI 1 0.01 mm³/m² (1 L/ha = 10000),
        /// DDI 6 1 mg/m² (1 kg/ha = 100), DDI 11 0.001 /m² (1 seed/ha = 0.1). 0 when disabled or not sent.</summary>
        public int TCvalue()
        {
            int Result = 0;
            if (TCsending() && cEnabled)
            {
                double PerHa = TargetRate() * QuantityFactor;    // litres, kg or seeds per coverage unit
                if (CoverageUnits == 0) PerHa *= 2.47105;          // per acre -> per ha

                double Scale;
                switch (QuantityDDI)
                {
                    case 1: Scale = 10000; break;
                    case 6: Scale = 100; break;
                    default: Scale = 0.1; break;
                }

                double Raw = PerHa * Scale;
                if (Raw > 0) Result = Raw >= int.MaxValue ? int.MaxValue : (int)Math.Round(Raw);
            }
            return Result;
        }

        /// <summary>The implement's own base rate (its default rate, on our board the VT base rate; 0xF5) in this product's
        /// units per coverage unit: the inverse of TCvalue(). False when not in ISOBUS mode or not known.</summary>
        public bool ImplementBaseRate(out double Rate)
        {
            bool Result = false;
            Rate = 0;
            if (TCsending() && QuantityFactor > 0 && Core.TCrate != null && Core.TCrate.ImplementDefaultRate(cProductID, out int Raw))
            {
                double Scale;
                switch (QuantityDDI)
                {
                    case 1: Scale = 10000; break;
                    case 6: Scale = 100; break;
                    default: Scale = 0.1; break;
                }
                double PerHa = Raw / Scale / QuantityFactor;        // quantity units per ha
                Rate = (CoverageUnits == 0) ? PerHa / 2.47105 : PerHa;
                Result = true;
            }
            return Result;
        }

        /// <summary>The rate the area remaining divides the tank by, per coverage unit; false when not known. In ISOBUS mode
        /// while the implement runs its own rate (the target shows "Implement"): its VT base rate, as the VT's Area left
        /// (2026-12-06: RC divided by the map rate, 58 instead of 3.6). Otherwise TargetRate().</summary>
        public bool AreaRemainingRate(out double Rate)
        {
            bool Result;
            if (Props.IsobusMode && ImplementOwnRate())
            {
                Result = ImplementBaseRate(out Rate) && Rate > 0;
            }
            else
            {
                Rate = TargetRate();
                Result = Rate > 0;
            }
            return Result;
        }

        /// <summary>Metered units (what a module's flow cal counts) per litre, kg or seed of the product's ISO type:
        /// 1 / (quantity factor x density when on). 0 when the unit has no ISO type. Used for the implement's
        /// actuals (PGN 0xF5).</summary>
        public double TCunitsPerISO()
        {
            double Result = 0;
            if (cControlType != ControlTypeEnum.Fan && QuantityDDI != 0 && QuantityFactor > 0)
            {
                double PerMetered = QuantityFactor;     // litres, kg or seeds in one quantity unit
                if (DensityActive()) PerMetered *= cProdDensity;
                Result = 1.0 / PerMetered;
            }
            return Result;
        }

        // The implement's actuals for this product (PGN 0xF5 through AOG-TaskController), when its ISOBUS button
        // is on and they are fresh: its rate in metered units per minute at RC's hectares per minute, and its
        // total in metered units (TotalValid false when the implement reports none).
        // Step 3: the request for prescription control (VR on, a channel announced with VR on, or Ask again) and
        // whether the implement has reported 158 = 1 since, which tells "turned off" (case 1) from "refused" (case 2)
        private const double RxPendingSeconds = 5;     // an AOG-TC without the states byte: its confirm with resends takes about 4 s
        private const double RxFrameSeconds = 1.5;     // with the states byte: a 0xF5 built before AOG-TC had the request
        private DateTime cRxRequestTime = DateTime.MinValue;
        private bool cRxSeen1;

        /// <summary>A new request for prescription control on this product's channel.</summary>
        public void RxRequest()
        {
            cRxSeen1 = false;
            cRxRequestTime = DateTime.Now;
        }

        /// <summary>DDI 288 Actual Prescription Mode as the implement reports it (1 TC rate, 2 manual, 3 peer,
        /// 4/5 max/min override); 0 = unknown, not present, or no fresh 0xF5.</summary>
        public byte ImplementRxMode()
        {
            byte Result = 0;
            if (Core.TCrate != null && Core.TCrate.ImplementStatus(cProductID, out bool Matched, out bool Extended,
                out _, out _, out _, out byte Mode) && Matched && Extended)
            {
                Result = Mode;
            }
            return Result;
        }

        /// <summary>Why this ISOBUS product isn't on RC's rate (cases 1-6), or None. Cases 1-4 only with RC's rate
        /// (RcRate: VR on, and on the map in ISOBUS mode: a hand-back RC chose isn't a refusal);
        /// 5 and 6 whatever VR is. An old 15-byte 0xF5, or a channel without DDI 158, gives none of 1-4. 7-9 (from the 0xF5
        /// states byte, whatever VR is): the module isn't on its own rate although this product asks for it. While a 158
        /// command waits for its answer (states bit 5) no case 1-4 is shown.</summary>
        public RxCases RxCase()
        {
            RxCases Result = RxCases.None;
            if (Core.TCrate != null && Core.TCrate.Announced(cProductID))
            {
                bool Fresh = Core.TCrate.ImplementStatus(cProductID, out bool Matched, out bool Extended,
                    out byte State, out bool Has158, out bool NoReply, out _);
                if (!Fresh)
                {
                    if (!Core.TCrate.StartupHold) Result = RxCases.NoTC;
                }
                else if (!Matched)
                {
                    Result = RxCases.NoMatch;
                }
                else
                {
                    // the states byte (AOG-TC with shared 158 groups): Confirming = a 158 command waits for its answer,
                    // so the 158 bits may predate it; an older AOG-TC sends none, and the RxPendingSeconds guess is used
                    bool HasStates = Core.TCrate.ImplementStates(cProductID, out byte States);
                    bool Confirming = HasStates && (States & clsTaskControllerRate.StateBits.Confirming) != 0;
                    double SinceRequest = (DateTime.Now - cRxRequestTime).TotalSeconds;
                    bool Pending = HasStates ? (Confirming || SinceRequest < RxFrameSeconds) : SinceRequest < RxPendingSeconds;

                    if (RcRate() && Extended && Has158)
                    {
                        if (Confirming)
                        {
                            // waiting for the module's answer
                        }
                        else if (NoReply)
                        {
                            Result = RxCases.NoReply;
                        }
                        else if (State == 2)
                        {
                            Result = RxCases.Error;
                        }
                        else if (State == 0)    // 3 = not installed (e.g. disabled on our VT): not in use, no Rx case
                        {
                            if (cRxSeen1)
                            {
                                Result = RxCases.TurnedOff;
                            }
                            else if (!Pending)
                            {
                                Result = RxCases.Refused;
                            }
                        }
                    }

                    if (Result == RxCases.None && HasStates)
                    {
                        if ((States & clsTaskControllerRate.StateBits.NotReleased) != 0)
                        {
                            Result = RxCases.NotReleased;
                        }
                        else if ((States & clsTaskControllerRate.StateBits.LastRate) != 0)
                        {
                            Result = RxCases.LastRate;
                        }
                        else if ((States & clsTaskControllerRate.StateBits.Shared) != 0)
                        {
                            Result = RxCases.Shared;
                        }
                    }
                }
            }
            return Result;
        }

        /// <summary>True when a shared or not-released product's module keeps the last rate (no default rate known).</summary>
        public bool RxHeldRate()
        {
            return Core.TCrate != null && Core.TCrate.ImplementStates(cProductID, out byte States)
                && (States & clsTaskControllerRate.StateBits.HeldRate) != 0;
        }

        /// <summary>The dialog / popup text for an Rx case; "" for None. HeldRate: cases 7 and 8 keep the last rate
        /// instead of the default rate.</summary>
        public static string RxCaseText(RxCases Case, bool HeldRate = false)
        {
            string Result;
            switch (Case)
            {
                case RxCases.Shared: Result = HeldRate ? Lang.lgRxSharedHeld : Lang.lgRxShared; break;
                case RxCases.NotReleased: Result = HeldRate ? Lang.lgRxNotReleasedHeld : Lang.lgRxNotReleased; break;
                case RxCases.LastRate: Result = Lang.lgRxLastRate; break;
                case RxCases.TurnedOff: Result = Lang.lgRxTurnedOff; break;
                case RxCases.Refused: Result = Lang.lgRxRefused; break;
                case RxCases.Error: Result = Lang.lgRxError; break;
                case RxCases.NoReply: Result = Lang.lgRxNoReply; break;
                case RxCases.NoTC: Result = Lang.lgRxNoTC; break;
                case RxCases.NoMatch: Result = Lang.lgRxNoMatch; break;
                default: Result = ""; break;
            }
            return Result;
        }

        /// <summary>What it means or what to check for an Rx case (the dialog's smaller second line); "" for None.</summary>
        public static string RxCaseAdvice(RxCases Case)
        {
            string Result;
            switch (Case)
            {
                case RxCases.TurnedOff:
                case RxCases.Refused: Result = Lang.lgRxAdvOwnRate; break;
                case RxCases.Error: Result = Lang.lgRxAdvCheckImplement; break;
                case RxCases.NoReply: Result = Lang.lgRxAdvCheckConnected; break;
                case RxCases.NoTC: Result = Lang.lgRxAdvCheckTC; break;
                case RxCases.NoMatch: Result = Lang.lgRxAdvCheckAssign; break;
                case RxCases.Shared: Result = Lang.lgRxAdvShared; break;
                case RxCases.NotReleased: Result = Lang.lgRxAdvNotReleased; break;
                case RxCases.LastRate: Result = Lang.lgRxAdvLastRate; break;
                default: Result = ""; break;
            }
            return Result;
        }

        /// <summary>True when the implement isn't using RC's rate for this ISOBUS product: VR off or off the map
        /// (RcRate false), or cases 1-4. The target then shows "Implement". Cases 5 and 6 aren't included: nothing
        /// reports the implement's state.</summary>
        public bool ImplementOwnRate()
        {
            bool Result = false;
            if (Core.TCrate != null && Core.TCrate.Announced(cProductID))
            {
                RxCases Case = RxCase();
                Result = !RcRate() || (Case >= RxCases.TurnedOff && Case <= RxCases.NoReply) || Case >= RxCases.Shared;
            }
            return Result;
        }

        /// <summary>True when RC's rate goes to the implement: VR on and, in ISOBUS mode, the target comes from a map
        /// zone. Off the map (base rate) ISOBUS mode hands back (DDI 158 = 0), so the implement runs its own base rate
        /// set on its VT (RC_Isobus_Mode_Design.md § 12a). Reads the zone state of the last TargetRate().</summary>
        public bool RcRate()
        {
            return VariableRate() && (!Props.IsobusMode || MapController.InZone(cProductID));
        }

        // Update(): note 158 = 1 when the implement reports it
        private void UpdateRxSeen()
        {
            if (Core.TCrate != null && Core.TCrate.ImplementStatus(cProductID, out bool Matched, out bool Extended,
                out byte State, out bool Has158, out _, out _) && Matched && Extended && Has158 && State == 1)
            {
                cRxSeen1 = true;
            }
        }

        /// <summary>The implement's working width for this product, m (ISOBUS mode, 0xF5 § 12b); 0 when not known.</summary>
        public double ImplementWidthM()
        {
            double Result = 0;
            if (Props.IsobusMode && TCsending() && Core.TCrate != null &&
                Core.TCrate.ImplementWidthArea(cProductID, out double WidthM, out bool WidthValid, out _, out _) && WidthValid)
            {
                Result = WidthM;
            }
            return Result;
        }

        // hectares per minute this product works: in ISOBUS mode the implement's own width (RC's sections mean
        // nothing there, RC_Isobus_Mode_Design.md § 12b), else the working width of the product's boom
        // (Product_Sections_Plan.md § 2; the default boom = RC's working width)
        private double ProductHectaresPerMinute()
        {
            double Result;
            if (Props.IsobusMode)
            {
                Result = ImplementWidthM() * Props.Speed_KMH / 600.0;
            }
            else
            {
                Result = Core.Outputs.ProductWorkingWidth(cProductID) * Props.Speed_KMH / 600.0;
            }
            return Result;
        }

        // ISOBUS: the area the implement worked since the last update, ha, from its absolute area (0xF5). A drop is a
        // reset on the implement (e.g. the VT's Reset Area) and the first value after start or a relink is the base:
        // both count 0. So does a rise the implement can't have worked since the last value (more than twice its width x
        // speed x the time, plus 100 m2): a new base, e.g. its stored total arriving after a reconnect (2026-12-06: the
        // area doubled, then tripled, after firmware loads). False without an area: the caller uses width x speed x time.
        private bool ImplementAreaIncrement(out double AreaHa)
        {
            bool Result = false;
            AreaHa = 0;
            if (Props.IsobusMode && TCsending() && Core.TCrate != null &&
                Core.TCrate.ImplementWidthArea(cProductID, out double WidthM, out bool WidthValid, out int AreaM2, out bool AreaValid) && AreaValid)
            {
                if (cImplementAreaM2 >= 0 && AreaM2 > cImplementAreaM2)
                {
                    double RiseM2 = AreaM2 - cImplementAreaM2;
                    double Seconds = cImplementAreaWatch.Elapsed.TotalSeconds;
                    double MaxM2 = 2.0 * WidthM * (Props.Speed_KMH / 3.6) * Seconds + 100.0;
                    if (WidthValid && WidthM > 0 && RiseM2 > MaxM2)
                    {
                        Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (cProductID + 1).ToString() + " area rose " +
                            (RiseM2 / 10000.0).ToString("N3") + " ha in " + Seconds.ToString("N1") + " s, more than it can work: taken as the base, not counted");
                    }
                    else
                    {
                        AreaHa = RiseM2 / 10000.0;
                    }
                }
                // the time counts from the last change: Update runs more often than the area comes (0xF5, 1 s)
                if (AreaM2 != cImplementAreaM2) cImplementAreaWatch.Restart();
                cImplementAreaM2 = AreaM2;
                Result = true;
            }
            else
            {
                cImplementAreaM2 = -1;
            }
            return Result;
        }

        // ISOBUS: the part of the implement's absolute total to count (as ImplementAreaIncrement for the area).
        // The first total after a start or a lost link is the base; a drop is a new base (reset, task start);
        // a rise above what the implement can have applied is a new base too (a restored total, AOG-TC #192)
        private double ImplementTotalIncrement(double Total, double UPM)
        {
            double Result = 0;
            if (cImplementTotalLast >= 0 && Total > cImplementTotalLast)
            {
                double Rise = Total - cImplementTotalLast;
                double Seconds = cImplementTotalWatch.Elapsed.TotalSeconds;
                double MaxRise = 2.0 * Math.Max(UPM, cImplementUPMLast) * (Seconds + 2.0) / 60.0;
                if (Rise > MaxRise)
                {
                    Core.PgnLog.Note(PgnLink.TC, "ISOBUS: product " + (cProductID + 1).ToString() + " total rose " +
                        Rise.ToString("N1") + " in " + Seconds.ToString("N1") + " s, more than it can apply: taken as the base, not counted");
                }
                else
                {
                    Result = Rise;
                }
            }

            if (Total != cImplementTotalLast)
            {
                cImplementTotalWatch.Restart();
                cImplementUPMLast = UPM;
            }
            cImplementTotalLast = Total;
            return Result;
        }

        private bool ImplementActuals(out double UPM, out double Total, out bool TotalValid)
        {
            bool Result = false;
            UPM = 0;
            Total = 0;
            TotalValid = false;
            double PerISO = TCunitsPerISO();
            if (TCsending() && PerISO > 0 && Core.TCrate != null &&
                Core.TCrate.ImplementActuals(cProductID, out ushort ActualDDI, out int Rate, out bool RateValid, out ushort TotalDDI, out int TotalRaw, out bool TotalOK))
            {
                Result = true;
                if (RateValid && Rate > 0)
                {
                    // DDI 2: 0.01 mm³/m² (1 L/ha = 10000), DDI 7: 1 mg/m² (1 kg/ha = 100), DDI 12: 0.001 /m² (1 seed/ha = 0.1)
                    double PerHa;
                    switch (ActualDDI)
                    {
                        case 2: PerHa = Rate / 10000.0; break;
                        case 7: PerHa = Rate / 100.0; break;
                        default: PerHa = Rate * 10.0; break;
                    }
                    UPM = PerHa * PerISO * ProductHectaresPerMinute();
                }
                if (TotalOK)
                {
                    // mL (351) and g (352) -> L and kg; count (82) as is
                    double ISO = (TotalDDI == 82) ? TotalRaw : TotalRaw / 1000.0;
                    Total = ISO * PerISO;
                    TotalValid = true;
                }
            }
            return Result;
        }

        public double TargetUPM() // returns units per minute set rate
        {
            double Result = 0;
            switch (CoverageUnits)
            {
                case 0:
                    // acres
                    if (AppMode == ApplicationMode.ConstantUPM)
                    {
                        // Constant UPM
                        // same upm no matter how many sections are on
                        double HPM = Core.Outputs.ProductTotalWidth(cProductID) * Props.Speed_KMH / 600.0;   // the product's full boom
                        if (cHectaresPerMinute < 0.0001 && !Props.RateCalibrationOn) HPM = 0;   // all sections off
                        Result = TargetRate() * HPM * 2.47105;
                    }
                    else
                    {
                        // section controlled UPM, Document applied or Document target
                        Result = TargetRate() * cHectaresPerMinute * 2.47105;
                    }
                    break;

                case 1:
                    // hectares
                    if (AppMode == ApplicationMode.ConstantUPM)
                    {
                        // Constant UPM
                        // same upm no matter how many sections are on
                        double HPM = Core.Outputs.ProductTotalWidth(cProductID) * Props.Speed_KMH / 600.0;   // the product's full boom
                        if (cHectaresPerMinute < 0.0001 && !Props.RateCalibrationOn) HPM = 0;
                        Result = TargetRate() * HPM;
                    }
                    else
                    {
                        // section controlled UPM, Document applied or Document target
                        Result = TargetRate() * cHectaresPerMinute;
                    }
                    break;

                case 2:
                    // minutes
                    Result = TargetRate();
                    break;

                default:
                    // hours
                    Result = TargetRate() / 60;
                    break;
            }

            // added this back in to change from lb/min to ft^3/min, Moved from PGN32614.
            if (DensityActive()) { Result /= cProdDensity; }

            return Result;
        }

        public void UDPcommFromArduino(byte[] data, int PGN)
        {
            try
            {
                // block the real module for a document-target product, and always in ISOBUS mode (fans too):
                // applied data comes only from the implement (RC_Isobus_Mode_Design.md § 13)
                if (AppMode != ApplicationMode.DocumentTarget && !Props.IsobusMode)
                {
                    switch (PGN)
                    {
                        case 32400:
                            // only from a board the identity list accepts (PGN 32403, §5)
                            if (Core.ModulesBoardID.Accepted(cModuleID) && RateSensorData.ParseByteData(data)) UpdateUnitsApplied();
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsProduct/UDPcomFromArduino: " + ex.Message);
            }
        }

        public string Units()
        {
            // a known unit's rate abbreviation ("L/ha", "lb/ac"); an Other unit's name clipped to 2 characters
            string uq = cQuantityUnit == QuantityUnits.Other ? Core.Tls.ClipText(cQuantityDescription, 2) : UnitTable[(int)cQuantityUnit].RateAbbr;
            string s = uq + "/" + Props.CoverageAbbr[CoverageUnits];
            return s;
        }

        public string UnitsAbbr()
        {
            return Props.CoverageAbbr[CoverageUnits];
        }

        public double UnitsApplied()
        {
            double Result = cUnitsApplied;
            if (DensityActive()) Result *= cProdDensity;
            return Result;
        }

        public double UnitsApplied2()
        {
            double Result = cUnitsApplied2;
            if (DensityActive()) Result *= cProdDensity;
            return Result;
        }

        /// <summary>The quantity unit changed (ISOBUS units follow the implement, Units_Plan.md § 11): the tank size, the
        /// tank left and the quantities applied are multiplied by Factor (old unit's factor / new unit's), so the amounts
        /// stay the same. The size first: the tank left is held to it.</summary>
        public void ScaleQuantities(double Factor)
        {
            if (Factor > 0 && !double.IsInfinity(Factor))
            {
                double Left = cCurrentTankAmount * Factor;
                cTankSize *= Factor;
                CurrentTankAmount = Left;
                cUnitsApplied *= Factor;
                cUnitsApplied2 *= Factor;
            }
        }

        // unit names that tell the gallons apart (the VT's), in QuantityUnits order; for the job CSV and logs
        private static readonly string[] UnitNames = { "Imp Gal", "US Gal", "L", "lb", "kg", "t", "seeds", "ks" };

        /// <summary>The rate unit with the gallons told apart, e.g. "US Gal/ac", "kg/ha"; an Other unit by its name.</summary>
        public string RateUnitText()
        {
            return RateUnitText(cQuantityUnit, CoverageUnits, cQuantityDescription);
        }

        public static string RateUnitText(QuantityUnits Unit, byte Coverage, string OtherName = "")
        {
            string Quantity = (int)Unit < UnitNames.Length ? UnitNames[(int)Unit] : OtherName;
            return Quantity + "/" + Props.CoverageAbbr[Math.Min(Coverage, (byte)3)];
        }

        /// <summary>A rate unit text as RateUnitText writes it: litres, kg or seeds per hectare in one of its units, and its
        /// ISO rate DDI (1, 6, 11). False for an Other unit or text it doesn't know.</summary>
        public static bool RateUnitPerHa(string Text, out double PerHa, out ushort DDI)
        {
            bool Result = false;
            PerHa = 0;
            DDI = 0;
            int Slash = (Text ?? "").LastIndexOf('/');
            if (Slash > 0)
            {
                int q = Array.IndexOf(UnitNames, Text.Substring(0, Slash));
                int c = Array.IndexOf(Props.CoverageAbbr, Text.Substring(Slash + 1));
                if (q >= 0 && (c == 0 || c == 1))
                {
                    PerHa = UnitTable[q].Factor * (c == 0 ? 2.47105 : 1);
                    DDI = UnitTable[q].DDI;
                    Result = true;
                }
            }
            return Result;
        }

        public void Update()
        {
            bool Implement = ImplementActuals(out double ImplementUPM, out double ImplementTotal, out bool ImplementTotalValid);
            if (!Implement) cImplementTotalLast = -1;     // no TC link: the next total is a new base
            if (Props.IsobusMode) UpdateRxSeen();
            if (RateSensorData.ModuleSending() || Implement || AppMode == ApplicationMode.DocumentTarget || AppMode == ApplicationMode.DocumentAppliedManual)
            {
                double CurrentMinutes = UpdateStopWatch.ElapsedMilliseconds / 60000.0;
                UpdateStopWatch.Restart();

                // update worked area
                cHectaresPerMinute = ProductHectaresPerMinute();
                // primed and stopped: no ground covered. flow, quantity and time coverage still count.
                // Once moving, area counts at the real speed.
                CurrentWorkedArea_Hc = (Core.SectionControl.PrimeOn && Props.RealSpeed_KMH < 0.1) ? 0 : cHectaresPerMinute * CurrentMinutes;
                if (ImplementAreaIncrement(out double AreaHa)) CurrentWorkedArea_Hc = AreaHa;     // ISOBUS: the implement's own area
                cSessionTotalHectares += CurrentWorkedArea_Hc;

                //coverage
                if (cHectaresPerMinute > 0 || CurrentWorkedArea_Hc > 0)    // Is application on?
                {
                    switch (CoverageUnits)
                    {
                        case 0:
                            // acres
                            Coverage += CurrentWorkedArea_Hc * 2.47105;
                            Coverage2 += CurrentWorkedArea_Hc * 2.47105;
                            break;

                        case 1:
                            // hectares
                            Coverage += CurrentWorkedArea_Hc;
                            Coverage2 += CurrentWorkedArea_Hc;
                            break;

                        case 2:
                            // minutes
                            Coverage += CurrentMinutes;
                            Coverage2 += CurrentMinutes;
                            break;

                        default:
                            // hours
                            Coverage += CurrentMinutes / 60;
                            Coverage2 += CurrentMinutes / 60;
                            break;
                    }

                    cHours1 += CurrentMinutes / 60.0;
                    cHours2 += CurrentMinutes / 60.0;
                }

                // send to arduino
                // a disabled product sends nothing: it may share its module and sensor with an
                // enabled one. A running calibration disables its own product, so it still sends
                if (Enabled || (CalibrateOjbect?.PowerOn ?? false)) ModuleRateSettings.Send();

                if (Implement || AppMode == ApplicationMode.DocumentTarget || AppMode == ApplicationMode.DocumentAppliedManual)
                {
                    // send pgn from virtual module (no real sensor/module for this product, or an ISOBUS
                    // implement reports what it applied: Group2_Step2_Recording_Design.md)
                    // heartbeat always goes out so Connected() stays true, but reported flow
                    // is 0 (like a real sensor would read) unless actually applying
                    double VirtualUPM = 0;
                    if (Implement)
                    {
                        // the implement's own rate and total; only the rises of its absolute total that it can
                        // have applied are added, so a reset, the task-start drop to 0 and a restored total
                        // (AOG-TC tasks per field) are not counted (ImplementTotalIncrement)
                        if (cHectaresPerMinute > 0) VirtualUPM = ImplementUPM;
                        if (ImplementTotalValid)
                        {
                            cVirtualQuantity += ImplementTotalIncrement(ImplementTotal, ImplementUPM);
                        }
                        else
                        {
                            cImplementTotalLast = -1;
                            cVirtualQuantity += VirtualUPM * CurrentMinutes;
                        }
                    }
                    else if (cHectaresPerMinute > 0)
                    {
                        VirtualUPM = AppMode == ApplicationMode.DocumentTarget ? TargetUPM() : ManualUPMinUse();
                        cVirtualQuantity += VirtualUPM * CurrentMinutes;
                    }

                    byte[] Data = new byte[15];
                    Data[0] = 144;
                    Data[1] = 126;
                    Data[2] = Core.Tls.BuildModSenID((byte)cModuleID, (byte)cSensorID);

                    double UPMx1000 = VirtualUPM * 1000.0;
                    Data[3] = (byte)((int)UPMx1000);
                    Data[4] = (byte)((int)UPMx1000 >> 8);
                    Data[5] = (byte)((int)UPMx1000 >> 16);

                    double Qx10 = cVirtualQuantity * 10.0;
                    Data[6] = (byte)((int)Qx10);
                    Data[7] = (byte)((int)Qx10 >> 8);
                    Data[8] = (byte)((int)Qx10 >> 16);

                    Data[11] = 0b00000001; // sensor connected

                    double Hzx10 = (VirtualUPM * MeterCal / 60.0) * 10;
                    Data[12] = (byte)((int)Hzx10);
                    Data[13] = (byte)((int)Hzx10 >> 8);

                    Data[14] = Core.Tls.CRC(Data, 14);
                    if (RateSensorData.ParseByteData(Data)) UpdateUnitsApplied();
                }
            }
            else
            {
                // connection lost
                UpdateStopWatch.Reset();
            }

            if (cControlType == ControlTypeEnum.MotorWeights)
            {
                UpdateUnitsApplied();
            }
        }

        public double UPMapplied()
        {
            return RateSensorData.UPM;
        }

        private void UpdateUnitsApplied()
        {
            double AccumulatedUnits = RateSensorData.AccumulatedQuantity;

            if (AccumulatedSeeded)
            {
                double Diff = AccumulatedUnits - AccumulatedLast;
                if (Diff < 0 || Diff > 1000) Diff = 0;
                AccumulatedLast = AccumulatedUnits;

                // a bypass prime sends the product back to the tank: not applied, the tank unchanged (decision 25)
                double NewApplied = Core.SectionControl.BypassPrimeOn ? 0 : Diff;

                double BoomWidth = Core.Outputs.ProductTotalWidth(cProductID);
                // not in a bypass prime: every section is shut, so the share would be all of Diff and Applied would go
                // negative (2026-12-21)
                if (AppMode == ApplicationMode.ConstantUPM && BoomWidth > 0 && !Props.RateCalibrationOn && !Core.SectionControl.BypassPrimeOn)
                {
                    // constant upm, subtract amount for the product's boom sections that are off
                    double Offset = (1.0 - (Core.Outputs.ProductWorkingWidth(cProductID) / BoomWidth)) * Diff;
                    NewApplied -= Offset;
                }

                cUnitsApplied += NewApplied;
                cUnitsApplied2 += NewApplied;

                // the tank is set and shown in the quantity unit: metered units x density (as the ISOBUS firmware's
                // TC_PulsesToQuantity); applied stays metered, UnitsApplied() converts it
                double Drawn = NewApplied;
                if (DensityActive()) Drawn *= cProdDensity;
                CurrentTankAmount = CurrentTankAmount - Drawn;
            }
            else
            {
                AccumulatedLast = AccumulatedUnits;
                AccumulatedSeeded = true;
            }
        }
    }
}