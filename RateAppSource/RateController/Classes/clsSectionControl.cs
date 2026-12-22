using RateController.Language;
using RateController.PGNs;
using System;
using System.Collections.Generic;

namespace RateController.Classes
{
    public class clsSectionControl
    {
        private const int TicksPerSecond = 5;        // PrimeTimer at 200 ms
        private readonly System.Windows.Forms.Timer PrimeTimer;
        private bool AutoSectionLast;
        private bool AutoSectionsChanged;
        private bool cHalted = true;                 // master went off, or was off, while stopped: no delay until master is on
        private bool cAutoFromAOG;                   // sections follow AOG's bits now (auto, AOG connected, not priming)
        private bool cPrimeOn;
        private bool ForceOff;
        private bool MasterIsOn;
        private bool MasterIsOnChanged;
        private bool MasterIsOnLast;
        private bool MasterSWOnPending;
        private int MovingTicks;                     // consecutive ticks at or above PrimeEndSpeed
        private DateTime OnFirstPressed;
        private bool PrimeInitialized;
        private bool PrimeRefused;
        private bool[] RCzoneOn;
        private bool[] SectionOnBySwitchBox;
        private int TimerCount;
        private bool WorkSWOnLast;

        public clsSectionControl()
        {
            SectionOnBySwitchBox = new bool[Props.MaxSections];
            RCzoneOn = new bool[8];

            Core.SwitchBox.SwitchPGNreceived += SwitchBox_SwitchPGNreceived;
            Core.AOGsections.SectionsChanged += AOGsections_SectionsChanged;

            MasterIsOn = false;
            ForceOff = true;
            MasterIsOnLast = true;   // force initial change detection

            PrimeTimer = new System.Windows.Forms.Timer();
            PrimeTimer.Interval = 1000 / TicksPerSecond;
            PrimeTimer.Tick += PrimingTimerTick;
            PrimeTimer.Enabled = false;
        }

        public bool MasterOn
        { get { return MasterIsOn; } }

        public bool PrimeOn
        { get { return cPrimeOn; } }

        // a prime through the bypass (decision 25): section and product outputs shut, bypass relays open
        public bool BypassPrimeOn
        { get { return cPrimeOn && Props.PrimeThroughBypass; } }

        public bool AutoFromAOG
        { get { return cAutoFromAOG; } }

        // RC itself lets section s come on: master on and its switch intent (section or zone) on
        public bool RCAllows(int s)
        {
            bool Result = false;
            if (MasterIsOn && s >= 0 && s < Props.MaxSections)
            {
                Result = Props.UseZones ? ZoneSwitchOnForSection(s) : SectionOnBySwitchBox[s];
            }
            return Result;
        }

        // the cases that act at once on every product, whatever its offset
        private bool NoDelay()
        {
            return cPrimeOn || Props.RateCalibrationOn || cHalted || (!MasterIsOn && Props.RealSpeed_KMH < 0.1);
        }

        // Master off while stopped, or stopping while a product behind still runs on after it: every product is off, and
        // stays off when the machine drives on, until master is on again (as the ISOBUS board, Board_Booms_P6_Design.md § 9)
        public void UpdateHalted()
        {
            if (MasterIsOn)
            {
                cHalted = false;
            }
            else if (Props.RealSpeed_KMH < 0.1)
            {
                cHalted = true;
            }
        }

        // section s as a product OffsetM metres behind sees it (Product_Offsets_Edit_List.md Q1, decided 2026-12-20): what
        // was on OffsetM metres ago (AOG's auto, master and switches, auto or manual), so every product starts and stops
        // at the same ground point. At once: prime, calibration, and master off while stopped (all off). Offset 0: now.
        public bool SectionOnFor(int s, double OffsetM)
        {
            bool Result = Core.Sections.Item(s).IsON;
            if (OffsetM > 0 && !NoDelay() && Core.Offsets != null)
            {
                Result = Core.Offsets.AOGBitAt(s, OffsetM);
            }
            return Result;
        }

        // switch Sw (0-based) as a product OffsetM metres behind sees it: as it was OffsetM metres ago, at once in the
        // same cases as SectionOnFor. Used for a product's cell switches and product switch (2026-12-21).
        public bool SwitchOnFor(int Sw, double OffsetM)
        {
            bool Result = Core.SwitchBox.SectionSwitchOn(Sw);
            if (OffsetM > 0 && !NoDelay() && Core.Offsets != null)
            {
                Result = Core.Offsets.SwitchAt(Sw, OffsetM);
            }
            return Result;
        }

        public void StartPrime()
        {
            if (!Props.MasterMaintained && Props.RealSpeed_KMH < 0.1 && BypassPrimeAllowed())
            {
                cPrimeOn = true;
                TimerCount = 0;
                MovingTicks = 0;
                PrimeTimer.Enabled = true;
            }
        }

        public void UpdateSectionStatusNoZones()
        {
            var inputs = ReadSwitchInputs();
            HandleMasterAndPrime(ref inputs);
            BuildSectionSwitchIntent();
            ApplySectionsNoZones(inputs);
            SyncAOGNoZones(inputs);
            Core.Offsets?.Sample();
        }

        public void UpdateSectionStatusWithZones()
        {
            var inputs = ReadSwitchInputs();
            HandleMasterAndPrime(ref inputs);
            BuildZoneSwitchIntent();
            ApplySectionsWithZones(inputs);
            SyncAOGWithZones(inputs);
            Core.Offsets?.Sample();
        }

        private void AOGsections_SectionsChanged(object sender, EventArgs e)
        {
            if (Props.UseZones)
            {
                UpdateSectionStatusWithZones();
            }
            else
            {
                UpdateSectionStatusNoZones();
            }

            Core.SendRelays();
        }

        private void ApplySectionsNoZones(SwitchInputs inputs)
        {
            cAutoFromAOG = !cPrimeOn && inputs.AOGConnected && inputs.AutoSectionOn;
            foreach (clsSection sec in Core.Sections.Items)
            {
                bool IsOn = false;
                if (sec.Enabled)
                {
                    if (cPrimeOn)
                    {
                        IsOn = MasterIsOn && SectionOnBySwitchBox[sec.ID];
                    }
                    else if (inputs.AOGConnected && inputs.AutoSectionOn)
                    {
                        IsOn = MasterIsOn && Core.AOGsections.SectionIsOn(sec.ID) && SectionOnBySwitchBox[sec.ID];
                    }
                    else
                    {
                        IsOn = MasterIsOn && SectionOnBySwitchBox[sec.ID];
                    }
                }
                sec.IsON = IsOn;
            }
        }

        private void ApplySectionsWithZones(SwitchInputs inputs)
        {
            cAutoFromAOG = !cPrimeOn && inputs.AOGConnected && inputs.AutoSectionOn;
            for (int i = 0; i < Props.MaxSections; i++)
            {
                bool zoneSwitchOn = ZoneSwitchOnForSection(i);
                bool isOn = false;

                if (cPrimeOn)
                {
                    isOn = MasterIsOn && zoneSwitchOn;
                }
                else if (inputs.AOGConnected && inputs.AutoSectionOn)
                {
                    isOn = MasterIsOn && zoneSwitchOn && Core.AOGsections.SectionIsOn(i);
                }
                else
                {
                    isOn = MasterIsOn && zoneSwitchOn;
                }

                Core.Sections.Item(i).IsON = isOn;
            }
        }

        // a section may come on when an enabled product's cell there has its switch on (or none) and its product switch
        // is on (Outputs page, decision 1); AOG is told it is off only when no product allows it
        private void BuildSectionSwitchIntent()
        {
            Array.Clear(SectionOnBySwitchBox, 0, SectionOnBySwitchBox.Length);
            List<int[]> Cols = clsOutputs.Columns();

            foreach (clsSection sec in Core.Sections.Items)
            {
                SectionOnBySwitchBox[sec.ID] = sec.Enabled && Core.Outputs.SectionAllowed(clsOutputs.ColumnOf(sec.ID, Cols));
            }
        }

        private void BuildZoneSwitchIntent()
        {
            Array.Clear(RCzoneOn, 0, RCzoneOn.Length);
            List<int[]> Cols = clsOutputs.Columns();

            foreach (clsZone zone in Core.Zones.Items)
            {
                RCzoneOn[zone.ID] = zone.Enabled && Core.Outputs.SectionAllowed(clsOutputs.ColumnOf(zone.Start - 1, Cols));
            }
        }

        private void HandleMasterAndPrime(ref SwitchInputs inputs)
        {
            if (inputs.MasterSWOn)
            {
                SetPriming();
            }
            else
            {
                PrimeInitialized = false;
                PrimeRefused = false;
            }

            if (cPrimeOn)
            {
                inputs.MasterSWOn = true;
            }
            else
            {
                if (inputs.MasterSWOff || ForceOff) MasterSWOnPending = false;
                if (inputs.MasterSWOn) MasterSWOnPending = true;

                inputs.MasterSWOff = inputs.MasterSWOff || !inputs.WorkSWOn || ForceOff;
                inputs.MasterSWOn = (inputs.MasterSWOn || MasterIsOn) && inputs.WorkSWOn;

                if (WorkSWOnLast != inputs.WorkSWOn)
                {
                    WorkSWOnLast = inputs.WorkSWOn;
                    if (inputs.WorkSWOn && MasterSWOnPending)
                    {
                        inputs.MasterSWOn = true;
                    }
                }
            }

            if (inputs.MasterSWOff)
            {
                MasterIsOn = false;
                cPrimeOn = false;
                PrimeTimer.Enabled = false;
                ForceOff = false;
            }
            else if (inputs.MasterSWOn)
            {
                MasterIsOn = true;
            }
            UpdateHalted();
        }

        private void PrimingTimerTick(object sender, EventArgs e)
        {
            bool endByMovement = false;
            // a bypass prime always ends on movement, at the end speed but 2 km/h at most (sections shut while moving)
            bool EndOnMovement = Props.PrimeEndOnMovement || BypassPrimeOn;
            double EndSpeed = BypassPrimeOn ? Math.Min(Props.PrimeEndSpeed_KMH, 2.0) : Props.PrimeEndSpeed_KMH;
            if (EndOnMovement)
            {
                if (Props.RealSpeed_KMH >= EndSpeed) MovingTicks++; else MovingTicks = 0;

                // moving for about 1 s: normal or AOG section control takes over
                endByMovement = MovingTicks >= TicksPerSecond;
            }

            // ending on movement, On Time is the longest prime may run while stopped
            if (!EndOnMovement || MovingTicks == 0) TimerCount++;

            if (endByMovement)
            {
                // hand over with Master on: normal or auto section control carries on
                TimerCount = 0;
                MovingTicks = 0;
                PrimeTimer.Enabled = false;
                cPrimeOn = false;
                PrimeInitialized = false;
                ForceOff = false;
            }
            else if (TimerCount > Props.PrimeTime * TicksPerSecond)
            {
                TimerCount = 0;
                PrimeTimer.Enabled = false;
                cPrimeOn = false;
                PrimeInitialized = false;

                ForceOff = !Props.ResumeAfterPrime;
                if (!Props.ResumeAfterPrime)
                {
                    if (Core.SwitchBox.RemoteActive)
                    {
                        Core.SwitchBox.RemotePrimeEnded();      // not a cab press, keep the phone in control
                    }
                    else
                    {
                        Core.vSwitchBox.PressSwitch(SwIDs.MasterOff);
                    }
                }
            }
        }

        // a bypass prime needs a bypass relay (refused with a message); products with no bypass of their own and no
        // machine bypass are named, they aren't primed (decision 26). A prime through the sections is always allowed.
        private bool BypassPrimeAllowed()
        {
            bool Result = true;
            if (Props.PrimeThroughBypass)
            {
                if (!Core.Outputs.AnyBypass())
                {
                    Result = false;
                    Props.ShowMessage(Lang.lgNoBypassRelay, Lang.lgPrimedStart, 10000);
                }
                else
                {
                    List<string> Skipped = Core.Outputs.NotPrimedByBypass();
                    if (Skipped.Count > 0) Props.ShowMessage(string.Format(Lang.lgPrimeSkipped, string.Join(", ", Skipped)), Lang.lgPrimedStart, 10000);
                }
            }
            return Result;
        }

        private SwitchInputs ReadSwitchInputs()
        {
            return new SwitchInputs
            {
                WorkSWOn = Core.SwitchBox.WorkOn,
                MasterSWOff = Core.SwitchBox.SwitchIsOn(SwIDs.MasterOff),
                MasterSWOn = Core.SwitchBox.SwitchIsOn(SwIDs.MasterOn),
                AutoSectionOn = Core.SwitchBox.AutoSectionOn,
                MachineIsMoving = Props.Speed_KMH > 0.1,
                AOGConnected = Core.AutoSteerPGN.Connected()
            };
        }

        private void SetPriming()
        {
            // turn sections on if master held in on position for a defined time
            if (Props.MasterMaintained)
            {
                // priming disabled with a maintained master switch
                cPrimeOn = false;
            }
            else
            {
                if (PrimeInitialized)
                {
                    if (!cPrimeOn && !PrimeRefused && (DateTime.Now - OnFirstPressed).TotalSeconds > Props.PrimeDelay && Core.SwitchBox.SwitchIsOn(SwIDs.MasterOn))
                    {
                        if (BypassPrimeAllowed())
                        {
                            cPrimeOn = true;
                            TimerCount = 0;
                            MovingTicks = 0;
                            PrimeTimer.Enabled = true;
                        }
                        else
                        {
                            PrimeRefused = true;    // said once per hold of the master switch
                        }
                    }
                }
                else
                {
                    // a prime already on (PRM button, phone) is left running
                    if (!cPrimeOn && Props.RealSpeed_KMH < 0.1)
                    {
                        PrimeInitialized = true;
                        OnFirstPressed = DateTime.Now;
                        cPrimeOn = false;
                        PrimeTimer.Enabled = false;
                    }
                }
            }
        }

        private void SwitchBox_SwitchPGNreceived(object sender, EventArgs e)
        {
            if (Props.UseZones)
            {
                UpdateSectionStatusWithZones();
            }
            else
            {
                UpdateSectionStatusNoZones();
            }

            Core.SendRelays();
        }

        private void SyncAOGNoZones(SwitchInputs inputs)
        {
            if (inputs.AOGConnected)
            {
                PGN234 ToAOG = new PGN234();
                int max = 16;
                if (Props.MaxSections < max) max = Props.MaxSections;

                if (MasterIsOnLast != MasterIsOn)
                {
                    MasterIsOnLast = MasterIsOn;
                    MasterIsOnChanged = true;
                }

                if (MasterIsOn)
                {
                    bool SectionsChanged = false;

                    for (int i = 0; i < max; i++)
                    {
                        if (SectionOnBySwitchBox[i] != Core.AOGsections.SectionIsOn(i))
                        {
                            SectionsChanged = true;
                            break;
                        }
                    }

                    if (AutoSectionLast != inputs.AutoSectionOn)
                    {
                        AutoSectionsChanged = true;
                        AutoSectionLast = inputs.AutoSectionOn;

                        if (AutoSectionLast)
                        {
                            ToAOG.Command = 1;   // auto on
                        }
                        else
                        {
                            ToAOG.Command = 2;   // auto off
                        }
                    }

                    if (SectionsChanged || MasterIsOnChanged || AutoSectionsChanged)
                    {
                        MasterIsOnChanged = false;
                        AutoSectionsChanged = false;

                        if (!inputs.AutoSectionOn)
                        {
                            for (int i = 0; i < max; i++)
                            {
                                if (SectionOnBySwitchBox[i])
                                {
                                    if (i < 8)
                                    {
                                        ToAOG.OnLo = Core.Tls.BitSet(ToAOG.OnLo, i);
                                    }
                                    else
                                    {
                                        ToAOG.OnHi = Core.Tls.BitSet(ToAOG.OnHi, i - 8);
                                    }
                                }
                            }
                        }
                    }

                    for (int i = 0; i < max; i++)
                    {
                        if (!SectionOnBySwitchBox[i])
                        {
                            if (i < 8)
                            {
                                ToAOG.OffLo = Core.Tls.BitSet(ToAOG.OffLo, i);
                            }
                            else
                            {
                                ToAOG.OffHi = Core.Tls.BitSet(ToAOG.OffHi, i - 8);
                            }
                        }
                    }
                }
                else
                {
                    if (MasterIsOnChanged)
                    {
                        MasterIsOnChanged = false;
                        ToAOG.Command = 2;  // auto off, once
                        AutoSectionLast = false;
                    }

                    // RC's master off: hold every AOG section off (15c, outstanding 8f). Sent on every call,
                    // so AOG's sections can't be turned on by hand and an ISOBUS implement gets no section
                    // on through AOG-TaskController.
                    ToAOG.OffLo = 255;
                    ToAOG.OffHi = 255;
                }

                ToAOG.Send();
            }
        }

        private void SyncAOGWithZones(SwitchInputs inputs)
        {
            if (inputs.AOGConnected)
            {
                PGN234 ToAOG = new PGN234();
                int max = 8;

                if (MasterIsOnLast != MasterIsOn)
                {
                    MasterIsOnLast = MasterIsOn;
                    MasterIsOnChanged = true;
                }

                if (MasterIsOn)
                {
                    bool SectionsChanged = false;

                    for (int i = 0; i < max; i++)
                    {
                        if (RCzoneOn[i] != Core.AOGsections.SectionIsOn(i))
                        {
                            SectionsChanged = true;
                            break;
                        }
                    }

                    if (AutoSectionLast != inputs.AutoSectionOn)
                    {
                        AutoSectionsChanged = true;
                        AutoSectionLast = inputs.AutoSectionOn;

                        ToAOG.Command = (byte)(AutoSectionLast ? 1 : 2);
                    }

                    if (SectionsChanged || MasterIsOnChanged || AutoSectionsChanged)
                    {
                        MasterIsOnChanged = false;
                        AutoSectionsChanged = false;

                        if (!inputs.AutoSectionOn)
                        {
                            for (int i = 0; i < max; i++)
                            {
                                if (RCzoneOn[i])
                                {
                                    ToAOG.OnLo = Core.Tls.BitSet(ToAOG.OnLo, i);
                                }
                            }
                        }
                    }

                    for (int i = 0; i < max; i++)
                    {
                        if (!RCzoneOn[i])
                        {
                            ToAOG.OffLo = Core.Tls.BitSet(ToAOG.OffLo, i);
                        }
                    }
                }
                else
                {
                    if (MasterIsOnChanged)
                    {
                        MasterIsOnChanged = false;
                        ToAOG.Command = 2;  // auto off, once
                        AutoSectionLast = false;
                    }

                    // RC's master off: hold every AOG section off (15c, outstanding 8f), as SyncAOGNoZones
                    ToAOG.OffLo = 255;
                    ToAOG.OffHi = 255;
                }

                ToAOG.Send();
            }
        }

        private bool ZoneSwitchOnForSection(int sectionIndex)
        {
            bool isOn = false;

            foreach (clsZone zone in Core.Zones.Items)
            {
                if (zone.Enabled && sectionIndex >= zone.Start - 1 && sectionIndex < zone.End)
                {
                    isOn = RCzoneOn[zone.ID];
                    break;
                }
            }

            return isOn;
        }

        private struct SwitchInputs
        {
            public bool AOGConnected;
            public bool AutoSectionOn;
            public bool MachineIsMoving;
            public bool MasterSWOff;
            public bool MasterSWOn;
            public bool WorkSWOn;
        }
    }
}
