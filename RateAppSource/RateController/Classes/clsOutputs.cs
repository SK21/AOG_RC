using RateController.Language;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RateController.Classes
{
    // One product's row on the Outputs page (Design Docs\Session_2026-12-20.md, ProductSections_Edit_List.md § 1).
    // A cell is one column (a Sections page section, or a zone with zones on) of the product: an output number and a
    // switch. Cells with the same output form a group, all or nothing.
    public class clsProductRow
    {
        public List<int> Outputs = new List<int>();     // per column, 1-128
        public List<int> Switches = new List<int>();    // per column, 0-15, -1 = none ("-")
        public int ProductSwitch = -1;                  // 0-15, -1 = none
        public int ProductOutput = -1;                  // 1-128, -1 = none
        public bool SectionsHold = false;
        public double OffsetM = 0;                      // metres behind the front-most product, 0 = follows AOG (Product_Offsets_Edit_List.md D1)

        public const double MaxOffsetM = 30;            // D2

        public clsProductRow Copy()
        {
            clsProductRow Result = new clsProductRow();
            Result.Outputs = new List<int>(Outputs);
            Result.Switches = new List<int>(Switches);
            Result.ProductSwitch = ProductSwitch;
            Result.ProductOutput = ProductOutput;
            Result.SectionsHold = SectionsHold;
            Result.OffsetM = OffsetM;
            return Result;
        }

        // one switch per group (decision 27): every cell takes the switch of the first cell with its output number.
        // AOG can't turn off part of a group, so a different switch inside one would have nothing to act on.
        public void SharedSwitches()
        {
            for (int c = 0; c < Outputs.Count && c < Switches.Count; c++)
            {
                int First = Outputs.IndexOf(Outputs[c]);
                if (First < Switches.Count) Switches[c] = Switches[First];
            }
        }

        // the switch of output Num's group, -2 = no cell uses Num (cells SkipFirst-SkipLast left out of the search)
        public int GroupSwitch(int Num, int SkipFirst = -1, int SkipLast = -1)
        {
            int Result = -2;
            for (int c = 0; c < Outputs.Count && c < Switches.Count && Result == -2; c++)
            {
                if (Outputs[c] == Num && (c < SkipFirst || c > SkipLast)) Result = Switches[c];
            }
            return Result;
        }

        // the output numbers the row uses, the product output included
        public IEnumerable<int> UsedOutputs()
        {
            IEnumerable<int> Result = Outputs.Distinct();
            if (ProductOutput > 0) Result = Result.Concat(new int[] { ProductOutput });
            return Result.Distinct();
        }
    }

    public class clsOutputs
    {
        public static readonly int MaxOutputs = Props.MaxSections;                  // 128, as relay numbers
        public static readonly int MaxRowProducts = Props.MaxProducts - 2;          // the last two products are fans

        private bool[] cHeld = new bool[Props.MaxSections + 1];        // per output number: its last state (Sections hold)
        private clsProductRow[] cRows = new clsProductRow[MaxRowProducts];

        public clsOutputs()
        {
            for (int p = 0; p < MaxRowProducts; p++) cRows[p] = null;
        }

        // ---- columns ----

        // the page's columns: one per zone when zones are on (and built), else one per section; { first, last } section, 0-based
        public static List<int[]> Columns()
        {
            List<int[]> Result = new List<int[]>();
            if (Props.UseZones && Core.Zones != null)
            {
                foreach (clsZone Zn in Core.Zones.Items)
                {
                    if (Zn.Enabled && Zn.Start > 0 && Zn.End >= Zn.Start && Zn.End <= Core.Sections.Count)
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

        // the default row for n columns: output c + 1 and switch c (none past 16) for column c
        public static clsProductRow DefaultRow(int n)
        {
            clsProductRow Result = new clsProductRow();
            for (int c = 0; c < n; c++)
            {
                Result.Outputs.Add(c + 1);
                Result.Switches.Add(c < Props.MaxSwitches ? c : -1);
            }
            return Result;
        }

        // a row brought to n columns: cells past its end come from Template (product 1's row, or the default)
        public static clsProductRow Fitted(clsProductRow Row, int n, clsProductRow Template)
        {
            clsProductRow Result = Row.Copy();
            if (Result.Outputs.Count > n) Result.Outputs.RemoveRange(n, Result.Outputs.Count - n);
            if (Result.Switches.Count > n) Result.Switches.RemoveRange(n, Result.Switches.Count - n);
            while (Result.Outputs.Count < n)
            {
                int c = Result.Outputs.Count;
                Result.Outputs.Add(c < Template.Outputs.Count ? Template.Outputs[c] : c + 1);
            }
            while (Result.Switches.Count < n)
            {
                int c = Result.Switches.Count;
                Result.Switches.Add(c < Template.Switches.Count ? Template.Switches[c] : (c < Props.MaxSwitches ? c : -1));
            }
            Result.SharedSwitches();
            return Result;
        }

        // the rows for n columns, as stored (a product with no stored row takes product 1's, decision 12)
        public List<clsProductRow> RowsFor(int n)
        {
            List<clsProductRow> Result = new List<clsProductRow>();
            clsProductRow First = Fitted(cRows[0] ?? DefaultRow(n), n, DefaultRow(n));
            Result.Add(First);
            for (int p = 1; p < MaxRowProducts; p++)
            {
                Result.Add(cRows[p] == null ? First.Copy() : Fitted(cRows[p], n, First));
            }
            return Result;
        }

        // product p's row for the current columns
        public clsProductRow Row(int p)
        {
            int n = Columns().Count;
            clsProductRow First = Fitted(cRows[0] ?? DefaultRow(n), n, DefaultRow(n));
            clsProductRow Result = First;
            if (p > 0 && p < MaxRowProducts && cRows[p] != null) Result = Fitted(cRows[p], n, First);
            return Result;
        }

        public void SetRows(List<clsProductRow> Rows)
        {
            for (int p = 0; p < MaxRowProducts && p < Rows.Count; p++) cRows[p] = Rows[p].Copy();
        }

        // ---- switches and cells ----

        private static bool SwitchOn(int Sw)
        {
            return Sw < 0 || Core.SwitchBox.SectionSwitchOn(Sw);
        }

        private static bool ProductEnabled(int p)
        {
            return Core.Products.Item(p).Enabled;
        }

        // the product switch is on, or the product has none
        public bool ProductSwitchOn(clsProductRow Rw)
        {
            return SwitchOn(Rw.ProductSwitch);
        }

        // column c's sections may come on: an enabled product's cell there has its switch on (or none) and its product
        // switch is on (or none). No product enabled: none (decided 2026-12-20, Q1).
        public bool SectionAllowed(int c)
        {
            bool Result = false;
            int n = Columns().Count;
            List<clsProductRow> Rows = RowsFor(n);
            for (int p = 0; p < MaxRowProducts && !Result; p++)
            {
                if (ProductEnabled(p) && c >= 0 && c < n)
                {
                    Result = ProductSwitchOn(Rows[p]) && SwitchOn(Rows[p].Switches[c]);
                }
            }
            return Result;
        }

        // the column of section s (0-based), -1 = none
        public static int ColumnOf(int s, List<int[]> Cols)
        {
            int Result = -1;
            for (int c = 0; c < Cols.Count; c++)
            {
                if (s >= Cols[c][0] && s <= Cols[c][1])
                {
                    Result = c;
                    break;
                }
            }
            return Result;
        }

        // a column is on for a product when one of its sections is on as that product sees it: AOG's signal from
        // OffsetM metres ago (C1, C2); offset 0 is the section's own state
        private static bool ColumnOn(int[] Col, double OffsetM)
        {
            bool Result = false;
            for (int s = Col[0]; s <= Col[1] && s < Props.MaxSections; s++)
            {
                if (Core.SectionControl.SectionOnFor(s, OffsetM))
                {
                    Result = true;
                    break;
                }
            }
            return Result;
        }

        private static float ColumnWidth_cm(int[] Col)
        {
            float Result = 0;
            for (int s = Col[0]; s <= Col[1] && s < Props.MaxSections; s++)
            {
                clsSection Sec = Core.Sections.Item(s);
                if (Sec.Enabled) Result += Sec.Width_cm;
            }
            return Result;
        }

        // product p's cell in column c is on: the column's sections on (master, AOG / manual, AOG delayed by the
        // product's offset), its switch and the product switch on, both delayed by the offset too (2026-12-21)
        private bool CellOn(clsProductRow Rw, List<int[]> Cols, int c)
        {
            return ColumnOn(Cols[c], Rw.OffsetM) && SwitchOnFor(Rw.Switches[c], Rw.OffsetM) && SwitchOnFor(Rw.ProductSwitch, Rw.OffsetM);
        }

        // switch Sw as a product OffsetM metres behind sees it; "-" (none) is always on
        private static bool SwitchOnFor(int Sw, double OffsetM)
        {
            return Sw < 0 || Core.SectionControl.SwitchOnFor(Sw, OffsetM);
        }

        // product p's offset behind the front-most product, m (fans: 0)
        public double OffsetOf(int p)
        {
            double Result = 0;
            if (p >= 0 && p < MaxRowProducts) Result = Row(p).OffsetM;
            return Result;
        }

        // the largest offset of an enabled product, m
        public double MaxOffset()
        {
            double Result = 0;
            List<clsProductRow> Rows = RowsFor(Columns().Count);
            for (int p = 0; p < MaxRowProducts; p++)
            {
                if (ProductEnabled(p)) Result = Math.Max(Result, Rows[p].OffsetM);
            }
            return Result;
        }

        // every product's state of every column as it sees it (cells on), for clsOffsets to notice a delayed change
        public string DelayedState()
        {
            System.Text.StringBuilder Result = new System.Text.StringBuilder();
            if (SectionsReady())
            {
                List<int[]> Cols = Columns();
                List<clsProductRow> Rows = RowsFor(Cols.Count);
                for (int p = 0; p < MaxRowProducts; p++)
                {
                    if (ProductEnabled(p) && Rows[p].OffsetM > 0)
                    {
                        for (int c = 0; c < Cols.Count; c++) Result.Append(ColumnOn(Cols[c], Rows[p].OffsetM) ? '1' : '0');
                        for (int c = 0; c < Cols.Count; c++) Result.Append(SwitchOnFor(Rows[p].Switches[c], Rows[p].OffsetM) ? '1' : '0');
                        Result.Append(SwitchOnFor(Rows[p].ProductSwitch, Rows[p].OffsetM) ? '1' : '0');
                    }
                    Result.Append('|');
                }
            }
            return Result.ToString();
        }

        private bool AnyCellOn(clsProductRow Rw, List<int[]> Cols)
        {
            bool Result = false;
            for (int c = 0; c < Cols.Count && !Result; c++) Result = CellOn(Rw, Cols, c);
            return Result;
        }

        // the rate allows output: enabled and a target rate (per area) above 0, so a 0 rate or a 0 map zone stops it
        // (rate only, not overlap). Monitor only (Document Applied) doesn't control the rate: enabled is enough.
        private static bool RateOn(int p)
        {
            clsProduct Prd = Core.Products.Item(p);
            return Prd.Enabled && (Prd.AppMode == ApplicationMode.DocumentApplied || Prd.TargetRate() > 0);
        }

        // Master went off while moving and product p, behind the front-most one, hasn't reached that ground yet: it keeps
        // applying until it does (Product_Offsets_Edit_List.md Q1: every product stops at the same ground point)
        public bool RunsOn(int p)
        {
            bool Result = false;
            if (!Core.SectionControl.MasterOn && !Props.IsobusMode && p >= 0 && p < MaxRowProducts && SectionsReady())
            {
                clsProductRow Rw = Row(p);
                Result = ProductEnabled(p) && Rw.OffsetM > 0 && AnyCellOn(Rw, Columns());
            }
            return Result;
        }

        // a product runs on after master off: on this module, or on any (-1)
        public bool AnyRunsOn(int ModuleID = -1)
        {
            bool Result = false;
            for (int p = 0; p < MaxRowProducts && !Result; p++)
            {
                Result = (ModuleID < 0 || Core.Products.Item(p).ModuleID == ModuleID) && RunsOn(p);
            }
            return Result;
        }

        // product p is really applying (decision 19): master on (or running on after it), in auto moving or priming, a cell on, rate on
        public bool Applying(int p)
        {
            bool Result = false;
            if (p >= 0 && p < MaxRowProducts && SectionsReady())
            {
                List<int[]> Cols = Columns();
                clsProductRow Rw = Row(p);
                bool Moving = !Core.SwitchBox.AutoSectionOn || Props.Speed_KMH > 0.1 || Core.SectionControl.PrimeOn;
                Result = (Core.SectionControl.MasterOn || RunsOn(p)) && Moving && AnyCellOn(Rw, Cols) && RateOn(p);
            }
            return Result;
        }

        // ---- widths ----

        // width of the product's groups with a cell on (a group counts whole, decision 3 rules); 0 with its switch off,
        // or while a bypass prime skips it. Fans: RC's working width.
        public float ProductWorkingWidth(int ProductID, bool ReturnFeet = false)
        {
            float Result = 0;
            if (ProductID < 0 || ProductID >= MaxRowProducts)
            {
                Result = Core.Sections.WorkingWidth(ReturnFeet);
            }
            else if (SectionsReady() && !(Core.SectionControl.BypassPrimeOn && !HasBypass(ProductID)))
            {
                List<int[]> Cols = Columns();
                clsProductRow Rw = Row(ProductID);
                float cm = 0;
                foreach (int Out in Rw.Outputs.Distinct())
                {
                    bool On = false;
                    float GroupCm = 0;
                    for (int c = 0; c < Cols.Count; c++)
                    {
                        if (Rw.Outputs[c] == Out)
                        {
                            GroupCm += ColumnWidth_cm(Cols[c]);
                            if (!On) On = CellOn(Rw, Cols, c);
                        }
                    }
                    if (On) cm += GroupCm;
                }
                Result = ToUnits(cm, ReturnFeet);
            }
            return Result;
        }

        // ---- section masks (Section_Mapping_Edit_List.md S1) ----

        public const int MaxMaskSections = 64;      // CSV Sections1-5: 16 hex characters (plan question 6)

        // product p's sections on now, one per enabled section left to right: a group counts whole, as
        // ProductWorkingWidth (one output, all or nothing), with the offset delay, switches and product switch. null:
        // ISOBUS mode, fans, no sections or more than 64 (drawn full width). AtTool: at the tool point, before the
        // product's offset delay (Section_Edge_Rows_Edit_List.md E1, Q2)
        public bool[] ProductSectionMask(int p, bool AtTool = false)
        {
            bool[] Result = null;
            if (p >= 0 && p < MaxRowProducts && !Props.IsobusMode && SectionsReady())
            {
                int n = Core.Sections.Count;
                if (n > 0 && n <= MaxMaskSections)
                {
                    Result = new bool[n];
                    if (!(Core.SectionControl.BypassPrimeOn && !HasBypass(p)))
                    {
                        List<int[]> Cols = Columns();
                        clsProductRow Rw = Row(p);
                        foreach (int Out in Rw.Outputs.Distinct())
                        {
                            bool On = false;
                            for (int c = 0; c < Cols.Count && !On; c++)
                            {
                                if (Rw.Outputs[c] == Out)
                                {
                                    On = AtTool ? ColumnOn(Cols[c], 0) && SwitchOn(Rw.Switches[c]) && ProductSwitchOn(Rw)
                                        : CellOn(Rw, Cols, c);
                                }
                            }
                            if (On)
                            {
                                for (int c = 0; c < Cols.Count; c++)
                                {
                                    if (Rw.Outputs[c] == Out)
                                    {
                                        for (int s = Cols[c][0]; s <= Cols[c][1] && s < n; s++) Result[s] = true;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            return Result;
        }

        // the enabled sections' widths, cm, left to right, as the masks see them; null when there is no mask
        public int[] SectionWidths_cm()
        {
            int[] Result = null;
            if (!Props.IsobusMode && SectionsReady())
            {
                int n = Core.Sections.Count;
                if (n > 0 && n <= MaxMaskSections)
                {
                    Result = new int[n];
                    for (int s = 0; s < n; s++) Result[s] = (int)Math.Round(Core.Sections.Item(s).Width_cm);
                }
            }
            return Result;
        }

        // every column's width (each product covers the whole width)
        public float ProductTotalWidth(int ProductID, bool ReturnFeet = false)
        {
            float Result = 0;
            if (ProductID < 0 || ProductID >= MaxRowProducts)
            {
                Result = Core.Sections.TotalWidth(ReturnFeet);
            }
            else if (SectionsReady())
            {
                float cm = 0;
                foreach (int[] Col in Columns()) cm += ColumnWidth_cm(Col);
                Result = ToUnits(cm, ReturnFeet);
            }
            return Result;
        }

        // ---- flow path and outputs ----

        // PGN 32500 byte 12 (decision 18): a cell of the product on, its module calibrating, or a bypass prime priming it
        public bool FlowExpected(int ProductID)
        {
            bool Result = false;
            clsProduct Prd = Core.Products.Item(ProductID);
            if (Props.RateCalibrationOn && Core.Products.CalibrationOnModule(Prd.ModuleID))
            {
                Result = true;
            }
            else if (ProductID < 0 || ProductID >= MaxRowProducts)
            {
                Result = Core.Sections.WorkingWidth() > 0;
            }
            else if (SectionsReady())
            {
                if (Core.SectionControl.BypassPrimeOn)
                {
                    Result = HasBypass(ProductID) && ProductWorkingWidth(ProductID) > 0;
                }
                else
                {
                    Result = AnyCellOn(Row(ProductID), Columns());
                }
            }
            return Result;
        }

        // output o (0-based, a relay's Number - 1) is on (O7, O8). Off during a bypass prime (section and product
        // outputs shut, their inverted relays open). No such output: off.
        public bool OutputOn(int o)
        {
            bool Result = false;
            int Num = o + 1;
            if (Num >= 1 && Num <= MaxOutputs && SectionsReady() && !Core.SectionControl.BypassPrimeOn)
            {
                List<int[]> Cols = Columns();
                List<clsProductRow> Rows = RowsFor(Cols.Count);
                bool ProductPart = false;
                bool CellPart = false;
                bool AnyCells = false;
                bool AllHold = true;
                for (int p = 0; p < MaxRowProducts; p++)
                {
                    if (!ProductEnabled(p)) continue;       // a disabled product drives nothing
                    clsProductRow Rw = Rows[p];
                    bool Uses = Rw.Outputs.Contains(Num);
                    bool IsApplying = (Uses || Rw.ProductOutput == Num) && Applying(p);
                    if (Rw.ProductOutput == Num && IsApplying) ProductPart = true;
                    if (Uses)
                    {
                        AnyCells = true;
                        if (!(Rw.SectionsHold && HoldAllowed(p, Rw) && !IsApplying)) AllHold = false;
                        if (!CellPart && RateOn(p))     // product switch: in CellOn, delayed by the offset
                        {
                            for (int c = 0; c < Cols.Count && !CellPart; c++)
                            {
                                if (Rw.Outputs[c] == Num) CellPart = CellOn(Rw, Cols, c);
                            }
                        }
                    }
                }

                if (AnyCells)
                {
                    if (AllHold)
                    {
                        CellPart = cHeld[Num];      // Sections hold: the state just before the products stopped
                    }
                    else
                    {
                        cHeld[Num] = CellPart;
                    }
                }
                Result = ProductPart || CellPart;
            }
            return Result;
        }

        // Sections hold can act: something stops the flow while the sections hold. A product output (shut-off valve),
        // or a control type the module shuts by itself when the product stops (combo-close valve, motor / pump).
        // A standard valve with no product output would keep flowing through held sections: the tick is greyed and
        // has no effect (kept as stored).
        public static bool HoldAllowed(int p, clsProductRow Rw)
        {
            return Rw.ProductOutput > 0 || Core.Products.Item(p).ControlType != ControlTypeEnum.Valve;
        }

        // the numbers any product uses (cells or product output), enabled or not
        public List<int> UsedOutputs()
        {
            List<clsProductRow> Rows = RowsFor(Columns().Count);
            return Rows.SelectMany(Rw => Rw.UsedOutputs()).Distinct().OrderBy(n => n).ToList();
        }

        public bool OutputUsed(int o)
        {
            return UsedOutputs().Contains(o + 1);
        }

        // any output on (Slave, decision 5; Bypass = not this)
        public bool AnyOutputOn()
        {
            bool Result = false;
            foreach (int Num in UsedOutputs())
            {
                if (OutputOn(Num - 1)) Result = true;      // every output is worked out, so each keeps its held state
            }
            return Result;
        }

        // ---- bypass ----

        // product p has a bypass: a relay with Invert on its product output, or a machine Bypass relay (decision 26)
        public bool HasBypass(int p)
        {
            bool Result = MachineBypass();
            if (!Result && p >= 0 && p < MaxRowProducts)
            {
                int Out = Row(p).ProductOutput;
                if (Out > 0)
                {
                    Result = Core.RelayObjects.Items.Any(Rly => Rly.Type == RelayTypes.Invert_Section && Rly.SectionID == Out - 1);
                }
            }
            return Result;
        }

        public static bool MachineBypass()
        {
            return Core.RelayObjects.Items.Any(Rly => Rly.Type == RelayTypes.Bypass);
        }

        // any relay is a bypass: the machine's or a product's
        public bool AnyBypass()
        {
            bool Result = MachineBypass();
            for (int p = 0; p < MaxRowProducts && !Result; p++) Result = HasBypass(p);
            return Result;
        }

        // enabled products a bypass prime skips (no bypass), by name
        public List<string> NotPrimedByBypass()
        {
            List<string> Result = new List<string>();
            for (int p = 0; p < MaxRowProducts; p++)
            {
                if (ProductEnabled(p) && !HasBypass(p)) Result.Add(Core.Products.Item(p).ProductName);
            }
            return Result;
        }

        // ---- switches used ----

        // every switch the rows use (cells and product switches), for the main screen's master
        public List<int> UsedSwitches()
        {
            List<int> Result = new List<int>();
            foreach (clsProductRow Rw in RowsFor(Columns().Count))
            {
                Result.AddRange(Rw.Switches.Where(Sw => Sw >= 0));
                if (Rw.ProductSwitch >= 0) Result.Add(Rw.ProductSwitch);
            }
            return Result.Where(Sw => Sw < Props.MaxSwitches).Distinct().ToList();
        }

        // ---- text ----

        // 1, 2, 3, 5 -> "1-3, 5"
        public static string Ranges(List<int> Numbers)
        {
            List<string> Parts = new List<string>();
            int i = 0;
            while (i < Numbers.Count)
            {
                int j = i;
                while (j + 1 < Numbers.Count && Numbers[j + 1] == Numbers[j] + 1) j++;
                Parts.Add(j > i ? Numbers[i].ToString() + "-" + Numbers[j].ToString() : Numbers[i].ToString());
                i = j + 1;
            }
            return string.Join(", ", Parts);
        }

        // the sections (1-based) under the cells of Rw with output Num: "Section 1-3"
        private static string CellsText(clsProductRow Rw, List<int[]> Cols, int Num)
        {
            List<int> Secs = new List<int>();
            for (int c = 0; c < Cols.Count; c++)
            {
                if (Rw.Outputs[c] == Num)
                {
                    for (int s = Cols[c][0]; s <= Cols[c][1]; s++) Secs.Add(s + 1);
                }
            }
            return Lang.lgSection + " " + Ranges(Secs.Distinct().OrderBy(s => s).ToList());
        }

        // what output Num (1-based) drives with these rows, for hints and messages: "Tank 2, Section 1-3",
        // "NH3 (whole product)", shared: "Product 1, Product 2, Section 3"; "" = not used
        public static string OutputText(List<clsProductRow> Rows, List<int[]> Cols, int Num)
        {
            // products on the same sections are listed together: "Product 1, Product 2, Section 3"
            Dictionary<string, List<string>> ByCells = new Dictionary<string, List<string>>();
            List<string> Order = new List<string>();
            List<string> Whole = new List<string>();
            for (int p = 0; p < Rows.Count && p < MaxRowProducts; p++)
            {
                if (ProductEnabled(p))
                {
                    string Name = Core.Products.Item(p).ProductName;
                    if (Rows[p].Outputs.Contains(Num))
                    {
                        string Cells = CellsText(Rows[p], Cols, Num);
                        if (!ByCells.ContainsKey(Cells))
                        {
                            ByCells[Cells] = new List<string>();
                            Order.Add(Cells);
                        }
                        ByCells[Cells].Add(Name);
                    }
                    if (Rows[p].ProductOutput == Num) Whole.Add(Name + " (" + Lang.lgWholeProduct + ")");
                }
            }
            List<string> Parts = Order.Select(Cells => string.Join(", ", ByCells[Cells]) + ", " + Cells).ToList();
            Parts.AddRange(Whole);
            return string.Join("; ", Parts);
        }

        public string OutputText(int Num)
        {
            List<int[]> Cols = Columns();
            return OutputText(RowsFor(Cols.Count), Cols, Num);
        }

        // ---- page reminders (decision 23): a menu button highlighted until its page is opened, kept in the profile ----

        // the Outputs page: the Sections page changed the columns
        public static bool CheckOutputs
        {
            get { return Props.GetProp("CheckOutputsPage") == "True"; }
            set { Props.SetProp("CheckOutputsPage", value.ToString()); }
        }

        // the Relays page: an Output relay now drives something else
        public static bool CheckRelays
        {
            get { return Props.GetProp("CheckRelaysPage") == "True"; }
            set { Props.SetProp("CheckRelaysPage", value.ToString()); }
        }

        // ---- Save message (decision 23, shortened 2026-12-20; only what a Save adds) ----

        // an Output relay drives something else with the new rows
        public static bool RelaysChange(List<clsProductRow> OldRows, List<int[]> OldCols, List<clsProductRow> NewRows, List<int[]> NewCols)
        {
            bool Result = false;
            foreach (clsRelay Rly in Core.RelayObjects.Items)
            {
                if ((Rly.Type == RelayTypes.Section || Rly.Type == RelayTypes.Invert_Section) && Rly.SectionID >= 0)
                {
                    int Num = Rly.SectionID + 1;
                    if (OutputText(OldRows, OldCols, Num) != OutputText(NewRows, NewCols, Num)) Result = true;
                }
            }
            return Result;
        }

        // outputs that cover different sections in different products
        private static List<int> SharedOutputs(List<clsProductRow> Rows, List<int[]> Cols)
        {
            List<int> Result = new List<int>();
            List<int> Nums = Rows.Take(MaxRowProducts).SelectMany(Rw => Rw.Outputs).Distinct().OrderBy(n => n).ToList();
            foreach (int Num in Nums)
            {
                List<string> Covers = new List<string>();
                for (int p = 0; p < Rows.Count && p < MaxRowProducts; p++)
                {
                    if (ProductEnabled(p) && Rows[p].Outputs.Contains(Num)) Covers.Add(CellsText(Rows[p], Cols, Num));
                }
                if (Covers.Distinct().Count() > 1) Result.Add(Num);
            }
            return Result;
        }

        // switches (1-16) used as a product switch and a section switch
        private static List<int> SwitchesBoth(List<clsProductRow> Rows)
        {
            List<int> Result = new List<int>();
            for (int Sw = 0; Sw < Props.MaxSwitches; Sw++)
            {
                bool AsProduct = false;
                bool AsSection = false;
                for (int p = 0; p < Rows.Count && p < MaxRowProducts; p++)
                {
                    if (!ProductEnabled(p)) continue;
                    if (Rows[p].ProductSwitch == Sw) AsProduct = true;
                    if (Rows[p].Switches.Contains(Sw)) AsSection = true;
                }
                if (AsProduct && AsSection) Result.Add(Sw + 1);
            }
            return Result;
        }

        // the lines a Save adds, "" = none: shared outputs and product-and-section switches that were not there before
        public static string SaveMessage(List<clsProductRow> OldRows, List<int[]> OldCols, List<clsProductRow> NewRows, List<int[]> NewCols)
        {
            List<string> Lines = new List<string>();
            List<int> Shared = SharedOutputs(NewRows, NewCols).Except(SharedOutputs(OldRows, OldCols)).ToList();
            if (Shared.Count > 0) Lines.Add(string.Format(Lang.lgSharedOutput, string.Join(", ", Shared)));
            List<int> Both = SwitchesBoth(NewRows).Except(SwitchesBoth(OldRows)).ToList();
            if (Both.Count > 0) Lines.Add(string.Format(Lang.lgSwitchBoth, string.Join(", ", Both)));
            return string.Join("\n", Lines);
        }

        // after an Outputs page Save: the Relays page highlighted when an Output relay drives something else; a short
        // message only for new shared outputs or new product-and-section switches
        public static void AfterSave(List<clsProductRow> OldRows, List<int[]> OldCols, List<clsProductRow> NewRows, List<int[]> NewCols)
        {
            if (RelaysChange(OldRows, OldCols, NewRows, NewCols)) CheckRelays = true;
            string Text = SaveMessage(OldRows, OldCols, NewRows, NewCols);
            if (Text != "") Props.ShowMessage(Text, Lang.lgOutputs, 10000);
        }

        // the same columns (count and section ranges)
        public static bool SameColumns(List<int[]> A, List<int[]> B)
        {
            bool Result = A.Count == B.Count;
            for (int c = 0; c < A.Count && Result; c++) Result = A[c][0] == B[c][0] && A[c][1] == B[c][1];
            return Result;
        }

        // the outputs a set of rows gives, for the 128 limit
        public static int HighestOutput(List<clsProductRow> Rows)
        {
            int Result = 0;
            foreach (clsProductRow Rw in Rows)
            {
                foreach (int n in Rw.UsedOutputs()) if (n > Result) Result = n;
            }
            return Result;
        }

        // ---- storage (decision 22: old Boom* keys are not read) ----

        private static string Key(int p, string Name)
        {
            return "P" + (p + 1).ToString() + "_" + Name;
        }

        public void Load()
        {
            try
            {
                for (int p = 0; p < MaxRowProducts; p++)
                {
                    cRows[p] = null;
                    string Outs = Props.GetProp(Key(p, "Outputs"));
                    if (Outs != "")
                    {
                        clsProductRow Rw = new clsProductRow();
                        Rw.Outputs = ParseList(Outs).Select(n => Math.Max(1, Math.Min(MaxOutputs, n))).ToList();
                        Rw.Switches = ParseList(Props.GetProp(Key(p, "Switches"))).Select(n => (n >= 1 && n <= Props.MaxSwitches) ? n - 1 : -1).ToList();
                        if (int.TryParse(Props.GetProp(Key(p, "ProductSwitch")), out int Ps) && Ps >= 1 && Ps <= Props.MaxSwitches) Rw.ProductSwitch = Ps - 1;
                        if (int.TryParse(Props.GetProp(Key(p, "ProductOutput")), out int Po) && Po >= 1 && Po <= MaxOutputs) Rw.ProductOutput = Po;
                        bool.TryParse(Props.GetProp(Key(p, "SectionsHold")), out Rw.SectionsHold);
                        if (Props.TryParseNumber(Props.GetProp(Key(p, "Offset")), out double Off)) Rw.OffsetM = Math.Max(0, Math.Min(clsProductRow.MaxOffsetM, Off));
                        cRows[p] = Rw;
                    }
                }
                Array.Clear(cHeld, 0, cHeld.Length);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsOutputs/Load: " + ex.Message);
            }
        }

        // the rows as shown (every product), stored 1-based; 0 = none for switches and the product output
        public void Save()
        {
            try
            {
                int n = Columns().Count;
                List<clsProductRow> Rows = RowsFor(n);
                for (int p = 0; p < MaxRowProducts; p++)
                {
                    clsProductRow Rw = Rows[p];
                    Props.SetProp(Key(p, "Outputs"), string.Join(",", Rw.Outputs));
                    Props.SetProp(Key(p, "Switches"), string.Join(",", Rw.Switches.Select(Sw => Sw + 1)));
                    Props.SetProp(Key(p, "ProductSwitch"), (Rw.ProductSwitch + 1).ToString());
                    Props.SetProp(Key(p, "ProductOutput"), Math.Max(Rw.ProductOutput, 0).ToString());
                    Props.SetProp(Key(p, "SectionsHold"), Rw.SectionsHold.ToString());
                    Props.SetProp(Key(p, "Offset"), Props.NumberText(Rw.OffsetM));
                    cRows[p] = Rw.Copy();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsOutputs/Save: " + ex.Message);
            }
        }

        private static List<int> ParseList(string Text)
        {
            List<int> Result = new List<int>();
            foreach (string Part in (Text ?? "").Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(Part.Trim(), out int V)) Result.Add(V);
            }
            return Result;
        }

        // everything the outputs are worked out from exists (start-up order in Core.Initialize)
        private static bool SectionsReady()
        {
            return Core.Sections != null && Core.Sections.Items.Count >= Props.MaxSections && Core.SectionControl != null
                && Core.RelayObjects != null && Core.Products != null;
        }

        private static float ToUnits(float cm, bool ReturnFeet)
        {
            return ReturnFeet ? (float)(cm * 0.032808) : (float)(cm * 0.01);
        }
    }
}
