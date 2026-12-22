using GMap.NET;
using RateController.RateMap;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace RateController.Classes
{
    // Product fore/aft offsets (Design Docs\Product_Offsets_Edit_List.md § 3). A running distance and a record of AOG's
    // section bits by distance, so a product some metres behind the front-most one can follow AOG's signal as it was
    // that many metres ago. Also the tool point for the map (M3).
    public class clsOffsets
    {
        private const double MarginM = 5;               // kept past the largest offset
        private const double SwitchOnHoldM = 1.5;       // after a switch comes on, recorded on until AOG turns the section on
        private const double MetresPerDegLat = 111320.0;
        private const double ReverseStepM = 0.3;        // travel needed before the direction is judged again
        private const int TickMs = 100;                 // E1

        private readonly System.Windows.Forms.Timer Ticker;
        private readonly Stopwatch Clock = new Stopwatch();
        private readonly List<Entry> Record = new List<Entry>();
        private double cDistance = 0;
        private bool cReversing = false;
        private bool HasAnchor = false;
        private double AnchorLat;
        private double AnchorLon;
        private bool[] LastBits = null;
        private bool[] LastSwitches = null;
        private readonly bool[] WasAllowed = new bool[Props.MaxSections];
        private readonly double[] HoldUntil = new double[Props.MaxSections];
        private string LastDelayed = "";
        private double[] PrevRates = null;              // last tick's map rates and masks (Section_Edge_Rows_Edit_List.md E2, E3)
        private bool[][] PrevMasks = null;
        private string LastToolState = null;            // E1: last tick's masks at the tool point
        private bool[][] LastToolMasks = null;
        private string LastShownState = null;           // E5: last tick's mask of the shown product

        public clsOffsets()
        {
            Clock.Start();
            Ticker = new System.Windows.Forms.Timer();
            Ticker.Interval = TickMs;
            Ticker.Tick += Ticker_Tick;
            Ticker.Enabled = true;
        }

        // metres travelled forward since start (E1)
        public double Distance
        { get { return cDistance; } }

        public bool Reversing
        { get { return cReversing; } }

        // M3: the tool's distance from the GPS position, m; behind > 0, ahead (front boom) < 0. Per profile.
        public const double MaxToolBehindM = 50;
        public const double MaxToolAheadM = 20;

        public static double ToolBehindM
        {
            get
            {
                double Result = 0;
                if (Props.TryParseNumber(Props.GetProp("ToolBehindM"), out double V)) Result = Math.Max(-MaxToolAheadM, Math.Min(MaxToolBehindM, V));
                return Result;
            }
            set
            {
                double V = Math.Max(-MaxToolAheadM, Math.Min(MaxToolBehindM, value));
                Props.SetProp("ToolBehindM", Props.NumberText(V));
            }
        }

        // the vehicle heading, degrees: AOG's (24-byte PGN 100) or, without it, the map's travel heading
        public static double Heading()
        {
            double Result = MapController.TravelHeading;
            double H = Core.GPS.GPS0.Fix2FixHeading;
            if (H >= 0 && H <= 360) Result = H;
            return Result;
        }

        // Pos moved Metres along HeadingDeg (negative = back)
        public static PointLatLng Shift(PointLatLng Pos, double HeadingDeg, double Metres)
        {
            double Rad = HeadingDeg * Math.PI / 180.0;
            double Lat = Pos.Lat + Metres * Math.Cos(Rad) / MetresPerDegLat;
            double Lon = Pos.Lng + Metres * Math.Sin(Rad) / Math.Max(1.0, MetresPerDegLat * Math.Cos(Pos.Lat * Math.PI / 180.0));
            return new PointLatLng(Lat, Lon);
        }

        // M3: the front-most product's point of application, from the GPS position
        public static PointLatLng ToolPoint(PointLatLng GpsPos)
        {
            return Shift(GpsPos, Heading(), -ToolBehindM);
        }

        public const int RecordedSwitches = 16;         // switchbox switches 1-16 (0-based 0-15)

        // E3: section s as it was OffsetM metres ago (AOG's auto, master and switches together, Q1)
        public bool AOGBitAt(int s, double OffsetM)
        {
            bool Result = Core.Sections.Item(s).IsON;
            if (Record.Count > 0 && s >= 0 && s < Props.MaxSections) Result = Record[EntryAt(OffsetM)].Bits[s];
            return Result;
        }

        // switch Sw (0-based) as it was OffsetM metres ago, so a product's own cell switch and product switch are delayed
        // like its sections (2026-12-21: they acted at once on a product behind)
        public bool SwitchAt(int Sw, double OffsetM)
        {
            bool Result = Core.SwitchBox.SectionSwitchOn(Sw);
            if (Record.Count > 0 && Sw >= 0 && Sw < RecordedSwitches) Result = Record[EntryAt(OffsetM)].Switches[Sw];
            return Result;
        }

        // the record entry in force OffsetM metres ago (before the record starts: its oldest entry)
        private int EntryAt(double OffsetM)
        {
            double At = cDistance - OffsetM;
            int Found = 0;
            int Lo = 0;
            int Hi = Record.Count - 1;
            while (Lo <= Hi)
            {
                int Mid = (Lo + Hi) / 2;
                if (Record[Mid].At <= At)
                {
                    Found = Mid;
                    Lo = Mid + 1;
                }
                else
                {
                    Hi = Mid - 1;
                }
            }
            return Found;
        }

        // adds the distance since the last call and records the bits if they changed (called on the tick and on every
        // section change, so a change is recorded where it happened)
        public void Sample()
        {
            try
            {
                double Secs = Clock.Elapsed.TotalSeconds;
                Clock.Restart();
                if (!cReversing) cDistance += Math.Max(0, Props.RealSpeed_KMH) / 3.6 * Secs;

                bool[] Bits = CurrentBits();
                bool[] Switches = CurrentSwitches();
                bool Changed = LastBits == null || LastSwitches == null;
                for (int s = 0; s < Bits.Length && !Changed; s++) Changed = Bits[s] != LastBits[s];
                for (int w = 0; w < Switches.Length && !Changed; w++) Changed = Switches[w] != LastSwitches[w];
                if (Changed)
                {
                    Record.Add(new Entry { At = cDistance, Bits = Bits, Switches = Switches });
                    LastBits = Bits;
                    LastSwitches = Switches;
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsOffsets/Sample: " + ex.Message);
            }
        }

        // the bits recorded now: what was on (AOG's auto, master and switches together), so every product starts and
        // stops at the same ground point (Q1, decided 2026-12-20)
        private bool[] CurrentBits()
        {
            bool[] Result = new bool[Props.MaxSections];
            clsSectionControl Sc = Core.SectionControl;
            bool Auto = Sc != null && Sc.AutoFromAOG;
            for (int s = 0; s < Result.Length; s++)
            {
                bool Allowed = Sc != null && Sc.RCAllows(s);
                bool AOGon = Core.AOGsections.SectionIsOn(s);

                // a switch or master just came on: AOG takes a moment to turn the section back on. That moment is held
                // as on (up to SwitchOnHoldM), or a product behind would blink off when it gets there
                if (Allowed && !WasAllowed[s]) HoldUntil[s] = cDistance + SwitchOnHoldM;
                if (AOGon || !Allowed) HoldUntil[s] = 0;
                WasAllowed[s] = Allowed;

                Result[s] = Core.Sections.Item(s).IsON || (Auto && cDistance < HoldUntil[s]);
            }
            return Result;
        }

        // the switchbox switches 1-16 now (on-screen, phone or switchbox)
        private static bool[] CurrentSwitches()
        {
            bool[] Result = new bool[RecordedSwitches];
            for (int w = 0; w < Result.Length; w++) Result[w] = Core.SwitchBox.SectionSwitchOn(w);
            return Result;
        }

        // drops entries no product can reach any more (one before the oldest reachable point is kept)
        private void Prune()
        {
            double Keep = cDistance - Core.Outputs.MaxOffset() - MarginM;
            int Drop = 0;
            while (Drop + 1 < Record.Count && Record[Drop + 1].At <= Keep) Drop++;
            if (Drop > 0) Record.RemoveRange(0, Drop);
        }

        // Section_Edge_Rows_Edit_List.md E1: a change of any product's sections or on / off at the tool point (Q1, Q2) gives
        // a row at once: a closing row with the previous tick's state, or, coming on from all off, a row with the new
        // state (E4). E5: the shown product's own (delayed) change gives the live trail a point. Standard mode only.
        private void CheckEdges(double[] RatesNow, bool[][] MasksNow)
        {
            // stopped (master off while parked …): no edge, a row on the same spot would draw only a sliver
            if (Props.IsobusMode || PrevRates == null || PrevMasks == null || Props.RealSpeed_KMH < 0.1)
            {
                LastToolState = null;
                LastShownState = null;
            }
            else
            {
                bool[][] ToolMasks = Core.Products.ProductSectionMasks(true);
                string ToolState = MasksText(ToolMasks);
                if (LastToolState != null && ToolState != LastToolState)
                {
                    if (AnyOn(LastToolMasks))
                    {
                        MapController.RecordEdge(PrevRates, PrevMasks, true);
                    }
                    else
                    {
                        MapController.RecordEdge(RatesNow, MasksNow, false);
                    }
                }
                LastToolState = ToolState;
                LastToolMasks = ToolMasks;

                int P = MapController.ProductFilter;
                if (P >= 0 && P < MasksNow.Length && P < PrevMasks.Length)
                {
                    string Shown = MasksText(new bool[][] { MasksNow[P] });
                    if (LastShownState != null && Shown != LastShownState)
                    {
                        bool WasOn = PrevMasks[P] != null && PrevMasks[P].Any(B => B) && P < PrevRates.Length && PrevRates[P] > 0;
                        if (WasOn)
                        {
                            MapController.LiveEdge(PrevRates, PrevMasks[P]);
                        }
                        else
                        {
                            MapController.LiveEdge(RatesNow, MasksNow[P]);
                        }
                    }
                    LastShownState = Shown;
                }
            }
        }

        private static bool AnyOn(bool[][] Masks)
        {
            return Masks != null && Masks.Any(M => M != null && M.Any(B => B));
        }

        // the masks as one text, to notice a change ('-' = no mask)
        private static string MasksText(bool[][] Masks)
        {
            System.Text.StringBuilder Result = new System.Text.StringBuilder();
            if (Masks != null)
            {
                foreach (bool[] M in Masks)
                {
                    if (M == null)
                    {
                        Result.Append('-');
                    }
                    else
                    {
                        foreach (bool B in M) Result.Append(B ? '1' : '0');
                    }
                    Result.Append('|');
                }
            }
            return Result.ToString();
        }

        private void Ticker_Tick(object sender, EventArgs e)
        {
            try
            {
                if (Core.SectionControl != null && Core.Outputs != null && Core.Sections != null && Core.GPS != null && Core.Products != null)
                {
                    UpdateReverse();
                    Core.SectionControl.UpdateHalted();
                    Sample();
                    Prune();

                    // M2: a product behind fills in the saved rows when it reaches them (a closing row from the previous
                    // tick, Section_Edge_Rows_Edit_List.md E3)
                    double[] RatesNow = Core.Products.ProductAppliedRates();
                    bool[][] MasksNow = Core.Products.ProductSectionMasks();
                    MapController.RateCollector?.FillPending(cDistance, RatesNow, MasksNow, PrevRates, PrevMasks);

                    CheckEdges(RatesNow, MasksNow);
                    PrevRates = RatesNow;
                    PrevMasks = MasksNow;

                    // E6: a recorded change reached a product's offset
                    string Delayed = Core.Outputs.DelayedState();
                    if (Delayed != LastDelayed)
                    {
                        bool Send = LastDelayed != "";
                        LastDelayed = Delayed;
                        if (Send)
                        {
                            Core.SendRelays();

                            // a product running on after master off has finished: its motor stops with its relays
                            if (!Core.SectionControl.MasterOn && !Props.IsobusMode) Core.SendRateSettings();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsOffsets/Ticker_Tick: " + ex.Message);
            }
        }

        // E5: reversing when the direction between positions points more than 90 degrees from AOG's vehicle heading.
        // Only with the 24-byte PGN 100; without it, never reversing.
        private void UpdateReverse()
        {
            double H = Core.GPS.GPS0.Fix2FixHeading;
            if (H < 0 || H > 360)
            {
                cReversing = false;
                HasAnchor = false;
            }
            else
            {
                double Lat = Core.GPS.GPS0.Latitude;
                double Lon = Core.GPS.GPS0.Longitude;
                if (!HasAnchor)
                {
                    AnchorLat = Lat;
                    AnchorLon = Lon;
                    HasAnchor = true;
                }
                else
                {
                    double North = (Lat - AnchorLat) * MetresPerDegLat;
                    double East = (Lon - AnchorLon) * MetresPerDegLat * Math.Cos(Lat * Math.PI / 180.0);
                    if (Math.Sqrt(North * North + East * East) >= ReverseStepM)
                    {
                        double Bearing = Math.Atan2(East, North) * 180.0 / Math.PI;
                        double Diff = Math.Abs(((Bearing - H) % 360.0 + 540.0) % 360.0 - 180.0);
                        cReversing = Diff > 90.0;
                        AnchorLat = Lat;
                        AnchorLon = Lon;
                    }
                }
            }
        }

        private class Entry
        {
            public double At;
            public bool[] Bits;
            public bool[] Switches;
        }
    }
}
