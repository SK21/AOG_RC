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
        public bool PerProduct = false;         // Outputs per product: each group gives one output per product (Option 3 doc § 10)

        // the boom's sections as strip runs: the stored runs, or one per strip (follows the Sections page)
        public List<int[]> Sections()
        {
            return Sections(Core.Sections.Count);
        }

        // the same for a given section count (the Sections page's staged count)
        public List<int[]> Sections(int SectionCount)
        {
            List<int[]> Result = Runs;
            if (Runs.Count == 0)
            {
                Result = new List<int[]>();
                for (int i = 0; i < SectionCount; i++)
                {
                    Result.Add(new int[] { i, i });
                }
            }
            return Result;
        }
    }

    // an output: one group of a boom (Design Docs\Booms_Option3_Output_Numbering.md § 1). A Section relay's
    // Number is an output. Worked out from the booms and sections, never stored.
    public class clsOutput
    {
        public int Boom;        // index in the boom list, 0-based
        public int First;       // strips, 0-based
        public int Last;
        public int Product = -1;    // Outputs per product: the product it belongs to, 0-based; -1 = shared by the boom's products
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

        // ---- outputs (Booms_Option3_Output_Numbering.md) ----

        // at most 128 outputs, as Section relay numbers (§ 6)
        public static readonly int MaxOutputs = Props.MaxSections;

        private List<clsOutput> cOutputs = null;
        private int cOutputsCount = -1;

        // the outputs, in order: Boom 1 first, each boom's groups left to right (§ 1.3). Booms with only disabled
        // products count too, so disabling a product moves no numbers. Rebuilt after a boom or section count change.
        public List<clsOutput> Outputs()
        {
            int Count = Core.Sections.Count;
            if (cOutputs == null || cOutputsCount != Count)
            {
                cOutputs = OutputsOf(cBooms, Count);
                cOutputsCount = Count;
            }
            return cOutputs;
        }

        public static List<clsOutput> OutputsOf(IList<clsBoom> Booms, int SectionCount)
        {
            List<clsOutput> Result = new List<clsOutput>();
            for (int b = 0; b < Booms.Count; b++)
            {
                List<int[]> Runs = Booms[b].Sections(SectionCount).OrderBy(r => r[0]).ToList();
                if (Booms[b].PerProduct)
                {
                    // product by product (product number order), each product's groups left to right (§ 10.3)
                    foreach (int p in Booms[b].Products.OrderBy(p => p))
                    {
                        foreach (int[] Run in Runs)
                        {
                            Result.Add(new clsOutput { Boom = b, First = Run[0], Last = Run[1], Product = p });
                        }
                    }
                }
                else
                {
                    foreach (int[] Run in Runs)
                    {
                        Result.Add(new clsOutput { Boom = b, First = Run[0], Last = Run[1] });
                    }
                }
            }
            return Result;
        }

        // output o (0-based) is on: a strip of its group on, its boom not switched off and, with 2 or more booms, a
        // product on its boom enabled. One boom keeps today's behaviour (relays follow the sections whatever the
        // products are; decided 2026-12-19). No such output: off.
        public bool OutputOn(int o)
        {
            bool Result = false;
            List<clsOutput> Outs = Outputs();
            if (o >= 0 && o < Outs.Count && SectionsReady())
            {
                clsOutput Ot = Outs[o];
                clsBoom Bm = cBooms[Ot.Boom];
                bool Products;
                if (Ot.Product >= 0)
                {
                    Products = ProductApplying(Ot.Product);
                }
                else
                {
                    Products = cBooms.Count < 2 || Bm.Products.Any(p => Core.Products.Item(p).Enabled);
                }
                Result = Products && RunIsOn(new int[] { Ot.First, Ot.Last }) && BoomSwitchOn(Bm);
            }
            return Result;
        }

        // a per-product output's product (§ 10.4): enabled and its target rate (per area) above 0, so a 0 rate or a
        // 0 map zone lets a clutch go off. Monitor only (Document Applied) doesn't control the rate: enabled is enough.
        private static bool ProductApplying(int p)
        {
            clsProduct Prd = Core.Products.Item(p);
            return Prd.Enabled && (Prd.AppMode == ApplicationMode.DocumentApplied || Prd.TargetRate() > 0);
        }

        // what output o (0-based) drives, for hints and messages: "Section 3" with one boom, else
        // "Boom 2 (Seed, Fert), Section 1-3"; "" = no such output
        public static string OutputText(IList<clsBoom> Booms, int SectionCount, int o)
        {
            string Result = "";
            List<clsOutput> Outs = OutputsOf(Booms, SectionCount);
            if (o >= 0 && o < Outs.Count)
            {
                clsOutput Ot = Outs[o];
                string Range = (Ot.First + 1).ToString() + (Ot.Last > Ot.First ? "-" + (Ot.Last + 1).ToString() : "");
                Result = Lang.lgSection + " " + Range;
                if (Ot.Product >= 0)
                {
                    // per product: "Boom 2, Tank 2, Section 1-3"
                    Result = Lang.lgBoom + " " + (Ot.Boom + 1).ToString() + ", " + Core.Products.Item(Ot.Product).ProductName + ", " + Result;
                }
                else if (Booms.Count > 1)
                {
                    clsBoom Bm = Booms[Ot.Boom];
                    List<string> Names = Bm.Products.Where(p => Core.Products.Item(p).Enabled).Select(p => Core.Products.Item(p).ProductName).ToList();
                    Result = Lang.lgBoom + " " + (Ot.Boom + 1).ToString() + " (" + (Names.Count > 0 ? string.Join(", ", Names) : "--") + "), " + Result;
                }
            }
            return Result;
        }

        // output o drives the same thing before and after a Save: both missing, or both there with the same strips and
        // - per product: the same product;
        // - shared: at least one product on it both times (products joining or leaving a boom don't change its outputs)
        private static bool SameOutput(List<clsOutput> OldOuts, IList<clsBoom> OldBooms, List<clsOutput> NewOuts, IList<clsBoom> NewBooms, int o)
        {
            bool Result;
            bool InOld = o >= 0 && o < OldOuts.Count;
            bool InNew = o >= 0 && o < NewOuts.Count;
            if (!InOld || !InNew)
            {
                Result = InOld == InNew;
            }
            else
            {
                clsOutput Was = OldOuts[o];
                clsOutput Now = NewOuts[o];
                Result = Was.First == Now.First && Was.Last == Now.Last && (Was.Product >= 0) == (Now.Product >= 0);
                if (Result)
                {
                    if (Was.Product >= 0)
                    {
                        Result = Was.Product == Now.Product;
                    }
                    else
                    {
                        Result = OldBooms[Was.Boom].Products.Intersect(NewBooms[Now.Boom].Products).Any();
                    }
                }
            }
            return Result;
        }

        // the Save check (§ 5.1): every Section relay whose output would drive something else, one line each
        // ("M0 R4: Boom 2 (Seed), Section 1-3 -> Boom 1 (NH3), Section 4"); "" = nothing changes for a relay
        public static string OutputChanges(IList<clsBoom> OldBooms, int OldCount, IList<clsBoom> NewBooms, int NewCount)
        {
            List<string> Lines = new List<string>();
            List<clsOutput> OldOuts = OutputsOf(OldBooms, OldCount);
            List<clsOutput> NewOuts = OutputsOf(NewBooms, NewCount);
            foreach (clsRelay Rly in Core.RelayObjects.Items)
            {
                if ((Rly.Type == RelayTypes.Section || Rly.Type == RelayTypes.Invert_Section) && Rly.SectionID >= 0)
                {
                    int o = Rly.SectionID;
                    if (!SameOutput(OldOuts, OldBooms, NewOuts, NewBooms, o))
                    {
                        string Was = OutputText(OldBooms, OldCount, o);
                        string Now = OutputText(NewBooms, NewCount, o);
                        Lines.Add("M" + Rly.ModuleID.ToString() + " R" + (Rly.ID + 1).ToString() + ": "
                            + (Was == "" ? Lang.lgNoOutput : Was) + " -> " + (Now == "" ? Lang.lgNoOutput : Now));
                    }
                }
            }
            return string.Join("\n", Lines);
        }

        // asks before a Save that changes what Section relays drive (§ 5.1): true = go on (also when nothing changes)
        public static bool ConfirmOutputChanges(IList<clsBoom> OldBooms, int OldCount, IList<clsBoom> NewBooms, int NewCount)
        {
            bool Result = true;
            string Changes = OutputChanges(OldBooms, OldCount, NewBooms, NewCount);
            if (Changes != "")
            {
                // the full-size box: one line per relay can be a long list
                using (var Hlp = new frmMsgBox(string.Format(Lang.lgOutputsChanged, "\n" + Changes + "\n"), Lang.lgBooms))
                {
                    Hlp.TopMost = true;
                    Hlp.ShowDialog();
                    Result = Hlp.Result;
                }
            }
            return Result;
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
                cOutputs = null;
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
                    bool.TryParse(Props.GetProp(Key(b, "PerProduct")), out Bm.PerProduct);     // no key (older profile) = off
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
                        Props.SetProp(Key(b, "PerProduct"), Bm.PerProduct.ToString());
                    }
                    else
                    {
                        Props.SetProp(Key(b, "Name"), "");
                        Props.SetProp(Key(b, "Products"), "");
                        Props.SetProp(Key(b, "Sections"), "");
                        Props.SetProp(Key(b, "SwitchID"), "-1");
                        Props.SetProp(Key(b, "PerProduct"), "False");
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
            cOutputs = null;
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
            cOutputs = null;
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
