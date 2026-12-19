using System;
using System.Collections.Generic;

namespace RateController.Classes
{
    public class clsRelays
    {
        private readonly List<clsRelay> cRelays = new List<clsRelay>();
        private int[] cInvertedRelays;
        private IList<clsRelay> cItems;
        private int[] cPowerRelays;
        private bool IsLower;
        private bool IsRaise;
        private byte LastTrigger;
        private DateTime LowerStart;
        private byte LowerTimer;
        private DateTime RaiseStart;
        private byte RaiseTimer;

        public clsRelays()
        {
            Items = cRelays.AsReadOnly();
            cPowerRelays = new int[Props.MaxModules];
            cInvertedRelays = new int[Props.MaxModules];
        }

        public IList<clsRelay> Items { get => cItems; set => cItems = value; }

        // any section on the machine is on, or this module is calibrating. One answer for the
        // whole machine, matching the width the rate target is worked from. Also sent to the
        // modules as the flow-path flag (PGN 32500 byte 12).
        public bool AnySectionOn(int ModuleID)
        {
            bool Result = Props.RateCalibrationOn && Core.Products.CalibrationOnModule(ModuleID);
            for (int i = 0; i < Props.MaxSections && !Result; i++)
            {
                Result = Core.Sections.Item(i).IsON;
            }
            return Result;
        }

        public int Count()
        {
            return cRelays.Count;
        }

        public int InvertedRelays(int ModuleID)
        {
            int Result = 0;
            if (ModuleID >= 0 && ModuleID < Props.MaxModules) Result = cInvertedRelays[ModuleID];
            return Result;
        }

        public clsRelay Item(int RelayID, int ModuleID)
        {
            int IDX = ListID(RelayID, ModuleID);
            if (IDX == -1) throw new ArgumentOutOfRangeException();
            return cRelays[IDX];
        }

        public void Load(bool LoadfromFile = true)
        {
            cRelays.Clear();
            for (int m = 0; m < Props.MaxModules; m++)
            {
                for (int r = 0; r < Props.MaxRelays; r++)
                {
                    clsRelay Rly = new clsRelay(r, m);
                    cRelays.Add(Rly);
                    if (LoadfromFile) Rly.Load();
                }
            }
            BuildPowerRelays();
            BuildInvertedRelays();
        }

        public int PowerRelays(int ModuleID)
        {
            int Result = 0;
            if (ModuleID >= 0 && ModuleID < Props.MaxModules) Result = cPowerRelays[ModuleID];
            return Result;
        }

        public RelayTypes RelayTypeID(string Description)
        {
            RelayTypes Result = RelayTypes.None;
            var index = Array.IndexOf(Props.TypeDescriptions, Description);
            if (index != -1) Result = (RelayTypes)index;
            return Result;
        }

        // Relays page (Relay_Types_Simplification_Plan.md § 2): a stored type is shown as a base type plus an
        // Invert box. The four inverted types are saved as before, so profiles don't change.

        // the type shown on the Relays page: an inverted type's own type, any other type as it is
        public static RelayTypes BaseType(RelayTypes Type)
        {
            RelayTypes Result = Type;
            switch (Type)
            {
                case RelayTypes.Invert_Section:
                    Result = RelayTypes.Section;
                    break;

                case RelayTypes.Bypass:
                    Result = RelayTypes.Slave;
                    break;

                case RelayTypes.Invert_Master:
                    Result = RelayTypes.Master;
                    break;

                case RelayTypes.Invert_FlowMaster:
                    Result = RelayTypes.FlowMaster;
                    break;
            }
            return Result;
        }

        // a base type that has an inverted form
        public static bool CanInvert(RelayTypes Type)
        {
            return Type == RelayTypes.Section || Type == RelayTypes.Slave
                || Type == RelayTypes.Master || Type == RelayTypes.FlowMaster;
        }

        // the type to store for a base type and the Invert box; Invert is ignored for a type without an inverted form
        public static RelayTypes CombinedType(RelayTypes Type, bool Invert)
        {
            RelayTypes Result = Type;
            if (Invert)
            {
                switch (Type)
                {
                    case RelayTypes.Section:
                        Result = RelayTypes.Invert_Section;
                        break;

                    case RelayTypes.Slave:
                        Result = RelayTypes.Bypass;
                        break;

                    case RelayTypes.Master:
                        Result = RelayTypes.Invert_Master;
                        break;

                    case RelayTypes.FlowMaster:
                        Result = RelayTypes.Invert_FlowMaster;
                        break;
                }
            }
            return Result;
        }

        public static bool IsInverted(RelayTypes Type)
        {
            return BaseType(Type) != Type;
        }

        public void Renumber(int StartRelay, int StartModule, int StartSection)
        {
            try
            {
                int CurrentSection = StartSection;
                int FirstRelay;
                for (int j = StartModule; j < 8; j++)
                {
                    if (j == StartModule)
                    {
                        FirstRelay = StartRelay;
                    }
                    else
                    {
                        FirstRelay = 0;
                    }
                    for (int i = FirstRelay; i < 16; i++)
                    {
                        clsRelay Rly = Item(i, j);
                        int tmp = Rly.SectionID;
                        //if (Rly.Type == RelayTypes.None && CurrentSection < mf.MaxSections) Rly.Type = RelayTypes.Section;
                        if (Rly.Type == RelayTypes.Section || Rly.Type == RelayTypes.Invert_Section
                            || ((Rly.Type == RelayTypes.TramRight || Rly.Type == RelayTypes.TramLeft) && tmp > 0))
                        {
                            if (CurrentSection < Props.MaxSections)
                            {
                                Rly.SectionID = CurrentSection;
                                CurrentSection++;
                            }
                            else
                            {
                                Rly.Type = RelayTypes.None;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsRelays/Renumber: " + ex.Message);
            }
        }

        public void Reset()
        {
            Load(false);
        }

        public void Save(int RelayID = 0, int ModuleID = 0)
        {
            if (IsValid())
            {
                if (RelayID == 0)
                {
                    // save all
                    for (int i = 0; i < cRelays.Count; i++)
                    {
                        cRelays[i].Save();
                    }
                }
                else
                {
                    // save selected
                    cRelays[ListID(RelayID, ModuleID)].Save();
                }
                BuildPowerRelays();
                BuildInvertedRelays();
            }
            else
            {
                throw new ArgumentException("Relay definitions are not valid.");
            }
        }

        public int SetRelays(int ModuleID)
        {
            int Result = 0;

            try
            {
                // calibration forces relays only on the module actually calibrating;
                // other modules keep their normal relay states
                bool CalibratingModule = Props.RateCalibrationOn && Core.Products.CalibrationOnModule(ModuleID);

                bool SectionsOn = AnySectionOn(ModuleID);
                bool MasterOn = Core.SectionControl.MasterOn || CalibratingModule;
                bool FlowEnabled = Props.Speed_KMH > 0.1 || Core.SectionControl.PrimeOn;    // a low prime % can be below 0.1
                bool FlowMasterOn;

                if (CalibratingModule)
                {
                    FlowMasterOn = true;
                }
                else if (Core.SwitchBox.AutoSectionOn)
                {
                    FlowMasterOn = Core.SwitchBox.MasterOn && FlowEnabled;
                }
                else
                {
                    FlowMasterOn = Core.SwitchBox.MasterOn;
                }

                // hydraulic handled separately
                HydUPDown(ModuleID);

                for (int i = 0; i < cRelays.Count; i++)
                {
                    clsRelay Rly = cRelays[i];

                    if (Rly.ModuleID != ModuleID) continue;

                    bool state = false;

                    switch (Rly.Type)
                    {
                        case RelayTypes.Master:
                            state = MasterOn;
                            break;

                        case RelayTypes.FlowMaster:
                            state = FlowMasterOn;
                            break;

                        case RelayTypes.Invert_Master:
                            state = !MasterOn;
                            break;

                        case RelayTypes.Invert_FlowMaster:
                            state = !FlowMasterOn;
                            break;

                        case RelayTypes.Section:
                            // Number = an output (Booms_Option3_Output_Numbering.md § 2): without booms output n = section n.
                            // Calibration forces it on whatever the output's state (§ 2.7).
                            state = (Rly.SectionID >= 0 && (Core.Booms.OutputOn(Rly.SectionID) || CalibratingModule));
                            break;

                        case RelayTypes.Invert_Section:
                            // "not Section", also while calibrating: off while the module calibrates, as the other
                            // inverted types (user 2026-12-18, Relay_Types_Simplification_Plan.md § 5.1). No section or
                            // no such output: off (Booms_Option3_Output_Numbering.md § 2.5).
                            state = (Rly.SectionID >= 0 && Rly.SectionID < Core.Booms.Outputs().Count
                                && !(Core.Booms.OutputOn(Rly.SectionID) || CalibratingModule));
                            break;

                        case RelayTypes.HydUp:
                        case RelayTypes.HydDown:
                            state = Rly.IsON;
                            break;

                        case RelayTypes.Slave:
                            state = SectionsOn;
                            break;

                        case RelayTypes.Power:
                            state = true;
                            break;

                        case RelayTypes.Bypass:
                            state = !SectionsOn;
                            break;

                        case RelayTypes.Switch:
                            state = Core.SwitchBox.SwitchIsOn((SwIDs)(Rly.SwitchID + 5));
                            break;

                        case RelayTypes.TramLeft:
                            state = Core.MachineData.TramLeft;
                            break;

                        case RelayTypes.TramRight:
                            state = Core.MachineData.TramRight;
                            break;

                        case RelayTypes.GeoStop:
                            state = Core.MachineData.GeoStop;
                            break;
                    }

                    Rly.IsON = state;

                    if (state)
                    {
                        Result |= (1 << Rly.ID);
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsRelays/SetRelays: " + ex.Message);
            }

            return Result;
        }

        private void BuildInvertedRelays()
        {
            // a list of relays that should be powered on by the module in case of comm failure with the app
            for (int i = 0; i < Props.MaxModules; i++)
            {
                cInvertedRelays[i] = 0;
                for (int j = 0; j < cRelays.Count; j++)
                {
                    clsRelay Rly = cRelays[j];
                    if ((Rly.Type == RelayTypes.Invert_Section || Rly.Type == RelayTypes.Invert_Master
                        || Rly.Type == RelayTypes.Invert_FlowMaster || Rly.Type == RelayTypes.Bypass) && Rly.ModuleID == i) cInvertedRelays[i] |= (int)Math.Pow(2, Rly.ID);
                }
            }
        }

        private void BuildPowerRelays()
        {
            // 16 bit list indicating which relays are power type
            // needed for example when powering off a combo close valve in case of comm failure with the app
            for (int i = 0; i < Props.MaxModules; i++)
            {
                cPowerRelays[i] = 0;
                for (int j = 0; j < cRelays.Count; j++)
                {
                    clsRelay Rly = cRelays[j];
                    if (Rly.Type == RelayTypes.Power && Rly.ModuleID == i) cPowerRelays[i] |= (int)Math.Pow(2, Rly.ID);
                }
            }
        }

        private void HydUPDown(int ModuleID)
        {
            byte HydLift = Core.MachineData.HydLift;
            if (HydLift != LastTrigger && (HydLift == 1 || HydLift == 2))
            {
                LastTrigger = HydLift;
                LowerTimer = 0;
                RaiseTimer = 0;
            }

            switch (HydLift)
            {
                case 1:
                    RaiseTimer = 1;
                    LowerStart = DateTime.Now;
                    break;

                case 2:
                    LowerTimer = 1;
                    RaiseStart = DateTime.Now;
                    break;
            }

            if (RaiseTimer > 0)
            {
                RaiseTimer = (byte)(Core.MachineConfig.RaiseTime - (byte)(DateTime.Now - RaiseStart).TotalSeconds);
                LowerTimer = 0;
            }

            if (LowerTimer > 0)
            {
                LowerTimer = (byte)(Core.MachineConfig.LowerTime - (byte)(DateTime.Now - LowerStart).TotalSeconds);
            }

            if ((HydLift == 1 || HydLift == 2) && Core.MachineData.Connected() && (LowerTimer <= 0 || RaiseTimer <= 0))
            {
                // adjust
                IsLower = (LowerTimer > 0);
                IsRaise = (RaiseTimer > 0);
            }
            else
            {
                // turn off
                LowerTimer = 0;
                RaiseTimer = 0;
                LastTrigger = 0;
                IsLower = false;
                IsRaise = false;
            }

            // adjust on/off for HydEnable, ActiveHigh
            IsRaise = IsRaise && Core.MachineConfig.HydEnable;
            if (!Core.MachineConfig.ActiveHigh) IsRaise = !IsRaise;

            IsLower = IsLower && Core.MachineConfig.HydEnable;
            if (!Core.MachineConfig.ActiveHigh) IsLower = !IsLower;

            for (int i = 0; i < cRelays.Count; i++)
            {
                clsRelay Rly = cRelays[i];
                if (Rly.Type == RelayTypes.HydUp && Rly.ModuleID == ModuleID) Rly.IsON = IsRaise;
                if (Rly.Type == RelayTypes.HydDown && Rly.ModuleID == ModuleID) Rly.IsON = IsLower;
            }
        }

        private bool IsValid()
        {
            bool Result = false;
            // need to check validity before save
            //throw new NotImplementedException();
            Result = true;
            return Result;
        }

        private int ListID(int RelayID, int ModuleID)
        {
            for (int i = 0; i < cRelays.Count; i++)
            {
                if (cRelays[i].ID == RelayID && cRelays[i].ModuleID == ModuleID) return i;
            }
            return -1;
        }
    }
}
