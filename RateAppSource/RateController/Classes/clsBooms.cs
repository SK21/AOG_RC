using RateController.Language;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RateController.Classes
{
    // A boom is a group of products that share the same sections (Design Docs\Product_Sections_Plan.md § 2).
    // Strips are RC's sections (Sections page, unchanged); a boom section is a run of strips.
    public class clsBoom
    {
        public int ID;                          // 0-based
        public string Name = "";
        public List<int> Products = new List<int>();    // product IDs, 0-based, no fans
        public List<int[]> Runs = new List<int[]>();    // { start, end } strip IDs, 0-based; empty = one section per strip
        public int SwitchID = -1;               // boom switch, 0-15 (shown 1-16), -1 = none

        // the boom's sections as strip runs: the stored runs, or one per strip (follows the Sections page)
        public List<int[]> Sections()
        {
            List<int[]> Result = Runs;
            if (Runs.Count == 0)
            {
                Result = new List<int[]>();
                int Count = Core.Sections.Count;
                for (int i = 0; i < Count; i++)
                {
                    Result.Add(new int[] { i, i });
                }
            }
            return Result;
        }
    }

    public class clsBooms
    {
        public const int MaxBooms = 5;      // one per product (decided 2026-12-18)
        public static readonly int MaxBoomProducts = Props.MaxProducts - 2;     // the last two products are fans

        public IList<clsBoom> Items;
        private List<clsBoom> cBooms = new List<clsBoom>();

        public clsBooms()
        {
            Items = cBooms.AsReadOnly();
            SetDefault();
        }

        // the boom a product is on, null for a fan or an unknown product
        public clsBoom BoomOf(int ProductID)
        {
            clsBoom Result = null;
            foreach (clsBoom Bm in cBooms)
            {
                if (Bm.Products.Contains(ProductID))
                {
                    Result = Bm;
                    break;
                }
            }
            return Result;
        }

        // the boom's switch is on, or it has none (on while calibrating, as every switchbox switch)
        public bool BoomSwitchOn(clsBoom Bm)
        {
            return Bm.SwitchID < 0 || Core.SwitchBox.SectionSwitchOn(Bm.SwitchID);
        }

        // the boom (0-based ID) whose switch is Sw (0-15), -1 = none
        public int BoomWithSwitch(int Sw)
        {
            int Result = -1;
            foreach (clsBoom Bm in cBooms)
            {
                if (Sw >= 0 && Bm.SwitchID == Sw)
                {
                    Result = Bm.ID;
                    break;
                }
            }
            return Result;
        }

        // where the Sections page uses switch Sw (0-15): "Zone 2" with zones on, else "Section 3"; "" = not used.
        // One target per switch: a strip / zone or a boom (plan § 3, decided 2026-12-19).
        public static string SwitchOnSections(int Sw)
        {
            string Result = "";
            if (Sw >= 0)
            {
                if (Props.UseZones)
                {
                    foreach (clsZone Zn in Core.Zones.Items)
                    {
                        if (Zn.Enabled && Zn.SwitchID == Sw)
                        {
                            Result = Lang.lgZone + " " + (Zn.ID + 1).ToString();
                            break;
                        }
                    }
                }
                else
                {
                    foreach (clsSection Sec in Core.Sections.Items)
                    {
                        if (Sec.Enabled && Sec.SwitchID == Sw)
                        {
                            Result = Lang.lgSection + " " + (Sec.ID + 1).ToString();
                            break;
                        }
                    }
                }
            }
            return Result;
        }

        public void Load()
        {
            try
            {
                cBooms.Clear();
                int.TryParse(Props.GetProp("BoomCount"), out int Count);
                if (Count > MaxBooms) Count = MaxBooms;

                for (int b = 0; b < Count; b++)
                {
                    clsBoom Bm = new clsBoom();
                    Bm.ID = b;
                    Bm.Name = Props.GetProp(Key(b, "Name"));
                    if (Bm.Name == "") Bm.Name = "Boom " + (b + 1).ToString();
                    Bm.Products = ParseProducts(Props.GetProp(Key(b, "Products")));
                    Bm.Runs = ParseRuns(Props.GetProp(Key(b, "Sections")));
                    if (!int.TryParse(Props.GetProp(Key(b, "SwitchID")), out Bm.SwitchID)) Bm.SwitchID = -1;
                    if (Bm.SwitchID < -1 || Bm.SwitchID >= Props.MaxSwitches) Bm.SwitchID = -1;
                    cBooms.Add(Bm);
                }

                if (cBooms.Count == 0)
                {
                    SetDefault();
                }
                else
                {
                    CleanUp();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsBooms/Load: " + ex.Message);
                SetDefault();
            }
        }

        // the Boom page's columns: one per zone when zones are on (and built), else one per strip; { first, last } strip, 0-based
        public static List<int[]> Columns()
        {
            List<int[]> Result = new List<int[]>();
            if (Props.UseZones)
            {
                foreach (clsZone Zn in Core.Zones.Items)
                {
                    if (Zn.Start > 0 && Zn.End >= Zn.Start && Zn.End <= Core.Sections.Count)
                    {
                        Result.Add(new int[] { Zn.Start - 1, Zn.End - 1 });
                    }
                }
            }
            if (Result.Count == 0)
            {
                for (int i = 0; i < Core.Sections.Count; i++) Result.Add(new int[] { i, i });
            }
            return Result;
        }

        // booms (1-based numbers) whose sections no longer match the strips / zones, e.g. after a Sections page change
        public List<int> InvalidBooms()
        {
            List<int> Result = new List<int>();
            List<int[]> Cols = Columns();
            foreach (clsBoom Bm in cBooms)
            {
                if (!Matches(Bm, Cols)) Result.Add(Bm.ID + 1);
            }
            return Result;
        }

        // a boom matches when its sections cover every strip exactly once and, unless every section is a single strip,
        // start and end on column edges (zones). No stored sections = one per strip: always matches.
        public bool Matches(clsBoom Bm, List<int[]> Cols)
        {
            bool Result = true;
            if (Bm.Runs.Count > 0)
            {
                int Count = Core.Sections.Count;
                int[] Hits = new int[Count];
                foreach (int[] Run in Bm.Runs)
                {
                    if (Run[1] >= Count)
                    {
                        Result = false;
                    }
                    else
                    {
                        for (int s = Run[0]; s <= Run[1]; s++) Hits[s]++;
                    }
                }
                if (Hits.Any(h => h != 1)) Result = false;

                if (Result && !Bm.Runs.All(Rn => Rn[0] == Rn[1]))
                {
                    foreach (int[] Run in Bm.Runs)
                    {
                        if (!Cols.Any(c => c[0] == Run[0]) || !Cols.Any(c => c[1] == Run[1])) Result = false;
                    }
                }
            }
            return Result;
        }

        // width of the product's boom sections that are on (master on, boom switch on, any strip of the section on); a
        // strip in none of the boom's sections (the strip count grew) counts as its own section, so no width is lost.
        // Boom switch off: 0, so the product has no target and is off; AOG's sections and the strips aren't touched.
        public float ProductWorkingWidth(int ProductID, bool ReturnFeet = false)
        {
            float Result = 0;
            clsBoom Bm = BoomOf(ProductID);
            if (Bm == null)
            {
                Result = Core.Sections.WorkingWidth(ReturnFeet);
            }
            else if (Core.SwitchBox.MasterOn && BoomSwitchOn(Bm) && SectionsReady())
            {
                float cm = 0;
                foreach (int[] Run in Bm.Sections())
                {
                    if (RunIsOn(Run)) cm += RunWidth_cm(Run);
                }
                foreach (int s in UncoveredStrips(Bm))
                {
                    if (Core.Sections.Item(s).IsON) cm += Core.Sections.Item(s).Width_cm;
                }
                Result = ToUnits(cm, ReturnFeet);
            }
            return Result;
        }

        // full width of the product's boom, strips in none of its sections included
        public float ProductTotalWidth(int ProductID, bool ReturnFeet = false)
        {
            float Result = 0;
            clsBoom Bm = BoomOf(ProductID);
            if (Bm == null)
            {
                Result = Core.Sections.TotalWidth(ReturnFeet);
            }
            else if (SectionsReady())
            {
                float cm = 0;
                foreach (int[] Run in Bm.Sections())
                {
                    cm += RunWidth_cm(Run);
                }
                foreach (int s in UncoveredStrips(Bm))
                {
                    cm += Core.Sections.Item(s).Width_cm;
                }
                Result = ToUnits(cm, ReturnFeet);
            }
            return Result;
        }

        public void Save()
        {
            try
            {
                Props.SetProp("BoomCount", cBooms.Count.ToString());
                for (int b = 0; b < MaxBooms; b++)
                {
                    if (b < cBooms.Count)
                    {
                        clsBoom Bm = cBooms[b];
                        Props.SetProp(Key(b, "Name"), Bm.Name);
                        Props.SetProp(Key(b, "Products"), string.Join(",", Bm.Products.Select(p => (p + 1).ToString())));
                        Props.SetProp(Key(b, "Sections"), string.Join(",", Bm.Runs.Select(r => (r[0] + 1).ToString() + "-" + (r[1] + 1).ToString())));
                        Props.SetProp(Key(b, "SwitchID"), Bm.SwitchID.ToString());
                    }
                    else
                    {
                        Props.SetProp(Key(b, "Name"), "");
                        Props.SetProp(Key(b, "Products"), "");
                        Props.SetProp(Key(b, "Sections"), "");
                        Props.SetProp(Key(b, "SwitchID"), "-1");
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsBooms/Save: " + ex.Message);
            }
        }

        // the booms as given (Boom page, step 3), cleaned up the same way as on Load
        public void SetBooms(List<clsBoom> NewBooms)
        {
            cBooms.Clear();
            for (int b = 0; b < NewBooms.Count && b < MaxBooms; b++)
            {
                NewBooms[b].ID = b;
                cBooms.Add(NewBooms[b]);
            }
            if (cBooms.Count == 0) SetDefault(); else CleanUp();
        }

        private static string Key(int Boom, string Name)
        {
            return "Boom" + (Boom + 1).ToString() + "_" + Name;
        }

        // a product on two booms stays on the first; a product on none follows the new-product rule:
        // the first boom when there is only one boom, otherwise its own boom (decided 2026-12-18)
        private void CleanUp()
        {
            List<int> Seen = new List<int>();
            foreach (clsBoom Bm in cBooms)
            {
                Bm.Products = Bm.Products.Where(p => p >= 0 && p < MaxBoomProducts && !Seen.Contains(p)).Distinct().ToList();
                Seen.AddRange(Bm.Products);
            }

            for (int p = 0; p < MaxBoomProducts; p++)
            {
                if (!Seen.Contains(p))
                {
                    if (cBooms.Count == 1 || cBooms.Count >= MaxBooms)
                    {
                        cBooms[0].Products.Add(p);
                    }
                    else
                    {
                        clsBoom Bm = new clsBoom();
                        Bm.ID = cBooms.Count;
                        Bm.Name = "Boom " + (Bm.ID + 1).ToString();
                        Bm.Products.Add(p);
                        cBooms.Add(Bm);
                    }
                    Seen.Add(p);
                }
            }

            foreach (clsBoom Bm in cBooms) Bm.Products.Sort();
        }

        private List<int> ParseProducts(string Text)
        {
            List<int> Result = new List<int>();
            foreach (string Part in (Text ?? "").Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(Part.Trim(), out int P)) Result.Add(P - 1);
            }
            return Result;
        }

        // "1-1,2-2,3-3" (1-based strips) -> 0-based runs; a bad or reversed run is dropped
        private List<int[]> ParseRuns(string Text)
        {
            List<int[]> Result = new List<int[]>();
            foreach (string Part in (Text ?? "").Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] Ends = Part.Split('-');
                if (Ends.Length == 2 && int.TryParse(Ends[0].Trim(), out int S) && int.TryParse(Ends[1].Trim(), out int E))
                {
                    S--;
                    E--;
                    if (S >= 0 && E >= S && E < Props.MaxSections) Result.Add(new int[] { S, E });
                }
            }
            return Result;
        }

        private bool RunIsOn(int[] Run)
        {
            bool Result = false;
            for (int i = Run[0]; i <= Run[1] && i < Props.MaxSections; i++)
            {
                if (Core.Sections.Item(i).IsON)
                {
                    Result = true;
                    break;
                }
            }
            return Result;
        }

        // strips past the strip count (not enabled) add nothing
        private float RunWidth_cm(int[] Run)
        {
            float Result = 0;
            for (int i = Run[0]; i <= Run[1] && i < Props.MaxSections; i++)
            {
                clsSection Sec = Core.Sections.Item(i);
                if (Sec.Enabled) Result += Sec.Width_cm;
            }
            return Result;
        }

        private bool SectionsReady()
        {
            return Core.Sections != null && Core.Sections.Items.Count >= Props.MaxSections;
        }

        // one boom, every product, one section per strip: today's behaviour
        private void SetDefault()
        {
            cBooms.Clear();
            clsBoom Bm = new clsBoom();
            Bm.ID = 0;
            Bm.Name = "Boom 1";
            for (int p = 0; p < MaxBoomProducts; p++) Bm.Products.Add(p);
            cBooms.Add(Bm);
        }

        // enabled strips in none of the boom's sections; none for a boom with no stored sections (one per strip)
        private List<int> UncoveredStrips(clsBoom Bm)
        {
            List<int> Result = new List<int>();
            if (Bm.Runs.Count > 0)
            {
                int Count = Core.Sections.Count;
                for (int s = 0; s < Count; s++)
                {
                    if (!Bm.Runs.Any(Rn => s >= Rn[0] && s <= Rn[1])) Result.Add(s);
                }
            }
            return Result;
        }

        private static float ToUnits(float cm, bool ReturnFeet)
        {
            return ReturnFeet ? (float)(cm * 0.032808) : (float)(cm * 0.01);
        }
    }
}
