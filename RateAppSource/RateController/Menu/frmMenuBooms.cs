using AgOpenGPS;
using RateController.Classes;
using RateController.Language;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RateController.Menu
{
    // Boom page (Design Docs\Product_Sections_Plan.md § 3): which boom each product is on and each boom's sections,
    // drawn as bars under a ruler of AOG's strips (zones when zones are on). Every boom covers the whole width; the
    // booms differ only in how the strips are grouped into sections. Taps: in a bar, the nearest line between two
    // cells joins / splits them; the boom's name line turns Per strip on / off (every strip its own section, today's
    // behaviour). Changes are staged here and applied on Save.
    public partial class frmMenuBooms : Form
    {
        // 5 booms + the ruler fill the panel (372): BoomH stays 66 with the products line added (Option 3 doc § 10.5)
        private const int BarH = 20;
        private const int BoomH = LabelH + ProductsH + LabelGap + BarH + 2;     // name line, products line, gap, bar, gap to the next boom
        private const int LabelGap = 4;         // between the products line and the bar: a tap here does nothing
        private const int LabelH = 22;
        private const int ProductsH = 18;       // Outputs per product tick and the boom's products: a tap on the tick toggles it
        private const int MinColW = 30;
        private const int RulerH = 40;
        private const int SwitchW = 110;        // "Switch: n" at the right end of the name line: a tap opens the number pad

        private int[] BoomSwitch = new int[clsBooms.MaxBooms];          // 0-15, -1 = none
        private bool cEdited;
        private int ColW = MinColW;
        private Font DrawFont = new Font("Microsoft Sans Serif", 9.75F);
        private Font DrawFontBold = new Font("Microsoft Sans Serif", 9.75F, FontStyle.Bold);
        private bool Initializing = false;
        private bool[][] JoinRight = new bool[clsBooms.MaxBooms][];      // per boom: column c joined to c + 1
        private string LoadedFingerprint = "";
        private frmMenu MainMenu;
        private bool[] Mismatch = new bool[clsBooms.MaxBooms];          // stored sections don't fit the strips: drawn red until Save
        private bool[] PerProduct = new bool[clsBooms.MaxBooms];        // Outputs per product
        private int[] PerProductRight = new int[clsBooms.MaxBooms];     // right end of the tick and its text, from the last paint
        private bool[] PerStrip = new bool[clsBooms.MaxBooms];
        private int[] ProductBoom = new int[clsBooms.MaxBoomProducts];   // 1-based boom number
        private List<int[]> RowStrips = new List<int[]>();               // { first, last } strip of each column, 0-based
        private int ScrollX = 0;
        private bool ZoneColumns = false;

        public frmMenuBooms(frmMenu menu)
        {
            Initializing = true;
            InitializeComponent();
            MainMenu = menu;
            this.Tag = false;
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            UpdateForm();
            SetButtons(false);
        }

        private void btnOK_Click(object sender, EventArgs e)
        {
            try
            {
                // a switch taken on the Sections page since it was set here: refused, the page stays as it is
                string Refused = "";
                foreach (int b in UsedBooms())
                {
                    if (Refused == "") Refused = SwitchRefused(b, BoomSwitch[b]);
                }

                if (Refused == "")
                {
                    // Section relays whose output would drive something else: listed, OK saves, Cancel keeps the
                    // page as it is, unsaved (Booms_Option3_Output_Numbering.md § 5.1)
                    List<clsBoom> NewBooms = BuildBooms();
                    int Count = Core.Sections.Count;
                    if (clsBooms.ConfirmOutputChanges(Core.Booms.Items, Count, NewBooms, Count))
                    {
                        Core.Booms.SetBooms(NewBooms);
                        Core.Booms.Save();
                        SetButtons(false);
                        UpdateForm();
                    }
                }
                else
                {
                    Props.ShowMessage(Refused, Lang.lgBooms, 15000);
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuBooms/btnOK_Click: " + ex.Message);
            }
        }

        // the staged drawing as booms: used boom numbers in order, renumbered from 1
        private List<clsBoom> BuildBooms()
        {
            List<clsBoom> NewBooms = new List<clsBoom>();
            foreach (int b in UsedBooms())
            {
                clsBoom Bm = new clsBoom();
                Bm.Name = Lang.lgBoom + " " + (NewBooms.Count + 1).ToString();
                Bm.SwitchID = BoomSwitch[b];
                Bm.PerProduct = PerProduct[b];
                for (int p = 0; p < ProductBoom.Length; p++)
                {
                    if (ProductBoom[p] == b + 1) Bm.Products.Add(p);
                }

                List<int[]> Runs = new List<int[]>();
                foreach (int[] Sec in Sections(b))
                {
                    if (PerStrip[b])
                    {
                        for (int s = RowStrips[Sec[0]][0]; s <= RowStrips[Sec[1]][1]; s++) Runs.Add(new int[] { s, s });
                    }
                    else
                    {
                        Runs.Add(new int[] { RowStrips[Sec[0]][0], RowStrips[Sec[1]][1] });
                    }
                }

                // one section per strip over every strip = the default, stored as no runs so it follows the section count
                bool AllSingle = Runs.Count == Core.Sections.Count;
                for (int i = 0; i < Runs.Count && AllSingle; i++)
                {
                    AllSingle = Runs[i][0] == i && Runs[i][1] == i;
                }
                Bm.Runs = AllSingle ? new List<int[]>() : Runs;

                NewBooms.Add(Bm);
            }
            return NewBooms;
        }

        private void DGVProducts_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            try
            {
                if (e.RowIndex >= 0 && e.RowIndex < ProductBoom.Length && e.ColumnIndex == 1 && ProductEnabled(e.RowIndex))
                {
                    using (var form = new FormNumeric(1, clsBooms.MaxBooms, ProductBoom[e.RowIndex]))
                    {
                        if (form.ShowDialog() == DialogResult.OK)
                        {
                            // refused when it would take the outputs over the limit (a moved product can bring back a
                            // boom with each section separate)
                            int Was = ProductBoom[e.RowIndex];
                            int Before = StagedOutputs();
                            ProductBoom[e.RowIndex] = (int)form.ReturnValue;
                            string Refused = OutputLimitRefused(Before);
                            if (Refused == "")
                            {
                                SetButtons(true);
                            }
                            else
                            {
                                ProductBoom[e.RowIndex] = Was;
                                Props.ShowMessage(Refused, Lang.lgBooms, 15000);
                            }
                            ShowProducts();
                            SetHint();
                            pnlBooms.Invalidate();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuBooms/DGVProducts_CellClick: " + ex.Message);
            }
        }

        private void frmMenuBooms_FormClosed(object sender, FormClosedEventArgs e)
        {
            MainMenu.MenuMoved -= MainMenu_MenuMoved;
            Props.SaveFormLocation(this);
            DrawFont.Dispose();
            DrawFontBold.Dispose();
        }

        private void frmMenuBooms_Load(object sender, EventArgs e)
        {
            SubMenuLayout.SetFormLayout(this, MainMenu, null);
            btnOK.Left = this.Width - 84;
            btnOK.Top = this.Height - 84;
            btnCancel.Left = btnOK.Left - 78;
            btnCancel.Top = btnOK.Top;
            MainMenu.StyleControls(this);
            // StyleControls sets every label to MenuFontSmall; the hint keeps its family at a smaller size
            lbHint.Font = new Font(Properties.Settings.Default.MenuFontSmall.FontFamily, 11.25F, FontStyle.Regular);
            SetLanguage();
            MainMenu.MenuMoved += MainMenu_MenuMoved;
            this.BackColor = Properties.Settings.Default.MainBackColour;
            PositionForm();

            DGVProducts.BackgroundColor = DGVProducts.DefaultCellStyle.BackColor;
            DGVProducts.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            UpdateForm();
        }

        private void hsBooms_Scroll(object sender, ScrollEventArgs e)
        {
            ScrollX = e.NewValue;
            pnlBooms.Invalidate();
        }

        // a boom's stored sections as joins between columns; false when they don't fall on column edges (the zones
        // changed). Strips a stored boom leaves out (only possible from an edited profile) are shown, and saved, as covered.
        private bool LoadBoom(clsBoom Bm, int b)
        {
            bool Result = true;
            int n = RowStrips.Count;
            if (Bm.Runs.Count == 0)
            {
                PerStrip[b] = true;
            }
            else if (Bm.Runs.All(Rn => Rn[0] == Rn[1]))
            {
                PerStrip[b] = true;
                HashSet<int> Strips = new HashSet<int>(Bm.Runs.Select(Rn => Rn[0]));
                for (int c = 0; c < n && Result; c++)
                {
                    int Count = 0;
                    for (int s = RowStrips[c][0]; s <= RowStrips[c][1]; s++)
                    {
                        if (Strips.Contains(s)) Count++;
                    }
                    if (Count > 0 && Count < RowStrips[c][1] - RowStrips[c][0] + 1) Result = false;
                }
            }
            else
            {
                PerStrip[b] = false;
                foreach (int[] Rn in Bm.Runs)
                {
                    int First = -1;
                    int Last = -1;
                    for (int c = 0; c < n && Result; c++)
                    {
                        bool Inside = RowStrips[c][0] >= Rn[0] && RowStrips[c][1] <= Rn[1];
                        bool Overlaps = RowStrips[c][1] >= Rn[0] && RowStrips[c][0] <= Rn[1];
                        if (Inside)
                        {
                            if (First < 0) First = c;
                            Last = c;
                        }
                        else if (Overlaps)
                        {
                            Result = false;
                        }
                    }
                    if (First < 0 || RowStrips[First][0] != Rn[0] || RowStrips[Last][1] != Rn[1])
                    {
                        Result = false;
                    }
                    else
                    {
                        for (int c = First; c < Last; c++) JoinRight[b][c] = true;
                    }
                    if (!Result) break;
                }
            }
            return Result;
        }

        private void MainMenu_MenuMoved(object sender, EventArgs e)
        {
            PositionForm();
        }

        private void pnlBooms_MouseClick(object sender, MouseEventArgs e)
        {
            try
            {
                List<int> Used = ShownBooms();
                int Slot = (e.Y - RulerH) / BoomH;
                int InSlot = (e.Y - RulerH) % BoomH;
                int n = RowStrips.Count;
                if (e.Y >= RulerH && Slot < Used.Count && n > 0)
                {
                    int b = Used[Slot];
                    if (InSlot < LabelH && e.X >= pnlBooms.ClientSize.Width - SwitchW)
                    {
                        // the boom switch: 1-16, 0 = none; refused when the Sections page or another boom uses it
                        using (var form = new FormNumeric(0, Props.MaxSwitches, BoomSwitch[b] + 1))
                        {
                            if (form.ShowDialog() == DialogResult.OK)
                            {
                                int Sw = (int)form.ReturnValue - 1;
                                string Refused = SwitchRefused(b, Sw);
                                if (Refused == "")
                                {
                                    if (BoomSwitch[b] != Sw)
                                    {
                                        BoomSwitch[b] = Sw;
                                        SetButtons(true);
                                    }
                                }
                                else
                                {
                                    Props.ShowMessage(Refused, Lang.lgBooms, 15000);
                                }
                            }
                        }
                    }
                    else if (InSlot < LabelH)
                    {
                        // name line: Per strip on / off; off starts with one section per column. Refused over the output limit.
                        bool[] WasJoined = JoinRight[b];
                        int Before = StagedOutputs();
                        PerStrip[b] = !PerStrip[b];
                        if (!PerStrip[b]) JoinRight[b] = new bool[Math.Max(n - 1, 0)];
                        string Refused = OutputLimitRefused(Before);
                        if (Refused == "")
                        {
                            SetButtons(true);
                        }
                        else
                        {
                            PerStrip[b] = !PerStrip[b];
                            JoinRight[b] = WasJoined;
                            Props.ShowMessage(Refused, Lang.lgBooms, 15000);
                        }
                    }
                    else if (InSlot < LabelH + ProductsH)
                    {
                        // products line: only the tick and its text toggle Outputs per product (refused over the limit);
                        // the product names do nothing (products are moved in the grid above)
                        if (e.X <= PerProductRight[b])
                        {
                            int Before = StagedOutputs();
                            PerProduct[b] = !PerProduct[b];
                            string Refused = OutputLimitRefused(Before);
                            if (Refused == "")
                            {
                                SetButtons(true);
                            }
                            else
                            {
                                PerProduct[b] = !PerProduct[b];
                                Props.ShowMessage(Refused, Lang.lgBooms, 15000);
                            }
                        }
                    }
                    else if (InSlot >= LabelH + ProductsH + LabelGap && InSlot < LabelH + ProductsH + LabelGap + BarH && !PerStrip[b])
                    {
                        // a bar: the nearest line joins / splits; the left half of a cell works its left line, the
                        // right half its right line. No change with Per strip on (the lines are greyed).
                        int x = e.X + ScrollX;
                        int c = x / ColW;
                        if (c < n)
                        {
                            int Edge = (x % ColW < ColW / 2) ? c - 1 : c;     // the line between column Edge and Edge + 1
                            if (Edge >= 0 && Edge < n - 1)
                            {
                                // a split refused over the output limit
                                int Before = StagedOutputs();
                                JoinRight[b][Edge] = !JoinRight[b][Edge];
                                string Refused = OutputLimitRefused(Before);
                                if (Refused == "")
                                {
                                    SetButtons(true);
                                }
                                else
                                {
                                    JoinRight[b][Edge] = !JoinRight[b][Edge];
                                    Props.ShowMessage(Refused, Lang.lgBooms, 15000);
                                }
                            }
                        }
                    }
                    pnlBooms.Invalidate();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuBooms/pnlBooms_MouseClick: " + ex.Message);
            }
        }

        private void pnlBooms_Paint(object sender, PaintEventArgs e)
        {
            try
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                int n = RowStrips.Count;
                StringFormat Centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.None, FormatFlags = StringFormatFlags.NoWrap };
                string Unit = Props.UseMetric ? " cm" : " in";

                // ruler: strips or zones, number and width
                for (int c = 0; c < n; c++)
                {
                    Rectangle R = new Rectangle(c * ColW - ScrollX, 2, ColW, RulerH - 6);
                    g.FillRectangle(SystemBrushes.Control, R);
                    g.DrawRectangle(Pens.Gray, R);
                    int First = RowStrips[c][0] + 1;
                    int Last = RowStrips[c][1] + 1;
                    string Name = ZoneColumns ? (c + 1).ToString() + ": " + First.ToString() + "-" + Last.ToString() : First.ToString();
                    float cm = 0;
                    for (int s = RowStrips[c][0]; s <= RowStrips[c][1]; s++) cm += Core.Sections.Item(s).Width_cm;
                    string Width = (Props.UseMetric ? cm : cm / 2.54).ToString("N0") + (ColW >= 60 ? Unit : "");
                    g.DrawString(Name, DrawFontBold, Brushes.Black, new RectangleF(R.X, R.Y, R.Width, R.Height / 2), Centre);
                    g.DrawString(Width, DrawFont, Brushes.Black, new RectangleF(R.X, R.Y + R.Height / 2, R.Width, R.Height / 2), Centre);
                }

                // the staged outputs: their numbers go in the groups (Booms_Option3_Output_Numbering.md § 4)
                List<int> Saved = UsedBooms();
                List<clsOutput> Outs = clsBooms.OutputsOf(BuildBooms(), Core.Sections.Count);

                List<int> Used = ShownBooms();
                for (int Slot = 0; Slot < Used.Count; Slot++)
                {
                    int b = Used[Slot];
                    int Top = RulerH + Slot * BoomH;

                    // name line (fixed, not scrolled): Boom n, the Each section separate box, the switch
                    string BoomName = Lang.lgBoom + " " + (b + 1).ToString();
                    int NameW = (int)g.MeasureString(BoomName, DrawFontBold).Width;
                    int TextY = Top + (LabelH - DrawFont.Height) / 2;
                    Rectangle Box = new Rectangle(2 + NameW + 8, Top + (LabelH - 18) / 2, 18, 18);
                    g.DrawString(BoomName, DrawFontBold, Mismatch[b] ? Brushes.Red : Brushes.Black, 2, TextY);
                    ControlPaint.DrawCheckBox(g, Box, PerStrip[b] ? ButtonState.Checked | ButtonState.Flat : ButtonState.Flat);
                    g.DrawString(Lang.lgPerStrip, DrawFont, Brushes.Black, Box.Right + 3, TextY);
                    int SwitchX = pnlBooms.ClientSize.Width - SwitchW;

                    // products line: the Outputs per product tick, then the boom's products (Option 3 doc § 10.5)
                    int LineTop = Top + LabelH;
                    int LineY = LineTop + (ProductsH - DrawFont.Height) / 2;
                    Rectangle PBox = new Rectangle(4, LineTop + (ProductsH - 15) / 2, 15, 15);
                    ControlPaint.DrawCheckBox(g, PBox, PerProduct[b] ? ButtonState.Checked | ButtonState.Flat : ButtonState.Flat);
                    string Tick = Lang.lgPerProduct + ":";
                    SizeF TickSize = g.MeasureString(Tick, DrawFont);
                    g.DrawString(Tick, DrawFont, Brushes.Black, PBox.Right + 3, LineY);
                    PerProductRight[b] = PBox.Right + 3 + (int)TickSize.Width;
                    string Products = string.Join(", ", Enumerable.Range(0, ProductBoom.Length)
                        .Where(p => ProductBoom[p] == b + 1 && ProductEnabled(p)).Select(p => Core.Products.Item(p).ProductName));
                    float ProductsX = PerProductRight[b] + 6;
                    using (StringFormat Clip = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    {
                        g.DrawString(Products, DrawFont, Brushes.DarkBlue, new RectangleF(ProductsX, LineY, Math.Max(pnlBooms.ClientSize.Width - 4 - ProductsX, 0), ProductsH), Clip);
                    }

                    // the boom switch, at the right end: "Switch: n", "Switch: -" for none
                    string SwitchText = Lang.lgSwitch + ": " + (BoomSwitch[b] < 0 ? "-" : (BoomSwitch[b] + 1).ToString());
                    Rectangle SwitchBox = new Rectangle(SwitchX, Top + 1, SwitchW - 2, LabelH - 2);
                    g.FillRectangle(SystemBrushes.Control, SwitchBox);
                    g.DrawRectangle(Pens.Gray, SwitchBox);
                    g.DrawString(SwitchText, DrawFont, Brushes.Black, SwitchBox, Centre);

                    int BarTop = Top + LabelH + ProductsH + LabelGap;

                    // groups: one cell over their columns, with their output numbers ("4"; "4-6" for a zone with each
                    // section separate; "4, 6, 8" with Outputs per product and more than one group)
                    int SavedID = Saved.IndexOf(b);
                    foreach (int[] Sec in Sections(b))
                    {
                        int S0 = RowStrips[Sec[0]][0];
                        int S1 = RowStrips[Sec[1]][1];
                        List<int> Nums = Enumerable.Range(0, Outs.Count)
                            .Where(o => Outs[o].Boom == SavedID && Outs[o].First >= S0 && Outs[o].Last <= S1).Select(o => o + 1).ToList();
                        string Number = Ranges(Nums);
                        Rectangle R = new Rectangle(Sec[0] * ColW - ScrollX + 1, BarTop, (Sec[1] - Sec[0] + 1) * ColW - 2, BarH - 1);
                        g.FillRectangle(Brushes.LightGreen, R);
                        g.DrawRectangle(PerStrip[b] ? Pens.Gray : Pens.Black, R);

                        // per strip inside a zone: a thin line between its strips
                        if (PerStrip[b] && ZoneColumns)
                        {
                            for (int c = Sec[0]; c <= Sec[1]; c++)
                            {
                                int Strips = RowStrips[c][1] - RowStrips[c][0] + 1;
                                for (int k = 1; k < Strips; k++)
                                {
                                    int x = c * ColW - ScrollX + k * ColW / Strips;
                                    g.DrawLine(Pens.DarkGray, x, BarTop + 4, x, BarTop + BarH - 5);
                                }
                            }
                        }
                        g.DrawString(Number, DrawFont, Brushes.Black, R, Centre);
                    }

                    // doesn't fit the strips: a red outline around the whole bar until Save
                    if (Mismatch[b])
                    {
                        using (Pen Red = new Pen(Color.Red, 2))
                        {
                            g.DrawRectangle(Red, -ScrollX + 1, BarTop - 2, n * ColW - 2, BarH + 3);
                        }
                    }
                }
                Centre.Dispose();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuBooms/pnlBooms_Paint: " + ex.Message);
            }
        }

        private void PositionForm()
        {
            this.Top = MainMenu.Top + SubMenuLayout.TopOffset;
            this.Left = MainMenu.Left + SubMenuLayout.LeftOffset;
        }

        // a boom's sections as { first, last } columns, left to right: columns joined to the next form one section;
        // with Per strip on every column is its own section
        private List<int[]> Sections(int b)
        {
            List<int[]> Result = new List<int[]>();
            int n = RowStrips.Count;
            int Start = 0;
            for (int c = 0; c < n; c++)
            {
                bool Joined = !PerStrip[b] && c < n - 1 && JoinRight[b][c];
                if (!Joined)
                {
                    Result.Add(new int[] { Start, c });
                    Start = c + 1;
                }
            }
            return Result;
        }

        private void SetButtons(bool Edited)
        {
            if (!Initializing)
            {
                btnCancel.Enabled = Edited;
                btnOK.Enabled = Edited;
                cEdited = Edited;
                this.Tag = cEdited;
            }
        }

        // column width: the drawing filled up to 16 columns, past that 30 px each with the scroll bar
        private void SetColumns()
        {
            int n = RowStrips.Count;
            int Avail = pnlBooms.ClientSize.Width;
            ColW = (n > 0 && n * MinColW <= Avail) ? Avail / n : MinColW;
            int Total = n * ColW;
            hsBooms.Visible = Total > Avail;
            hsBooms.Minimum = 0;
            hsBooms.SmallChange = ColW;
            hsBooms.LargeChange = Math.Max(Avail, 1);
            hsBooms.Maximum = Math.Max(Total - 1, 0);
            ScrollX = 0;
            hsBooms.Value = 0;
        }

        private void SetLanguage()
        {
            this.Text = Lang.lgBooms;
            ColProduct.HeaderText = Lang.lgProduct;
            ColProductBoom.HeaderText = Lang.lgBoom;
        }

        // what the page shows from other pages: columns, widths, units, product names. A change reloads the page.
        private static string Fingerprint()
        {
            System.Text.StringBuilder Sb = new System.Text.StringBuilder();
            foreach (int[] Col in clsBooms.Columns())
            {
                Sb.Append(Col[0]).Append('-').Append(Col[1]).Append(':');
                for (int s = Col[0]; s <= Col[1]; s++) Sb.Append(Props.NumberText(Core.Sections.Item(s).Width_cm)).Append(',');
                Sb.Append('|');
            }
            Sb.Append(Props.UseMetric).Append('|');
            for (int p = 0; p < clsBooms.MaxBoomProducts; p++) Sb.Append(Core.Products.Item(p).ProductName).Append(ProductEnabled(p)).Append('|');
            return Sb.ToString();
        }

        // brought to the front again (pages stay open behind each other): reload when the sections, units or
        // product names changed since the last load; unsaved boom changes were drawn on the old strips, so they go too
        private void frmMenuBooms_Activated(object sender, EventArgs e)
        {
            try
            {
                if (!Initializing && Fingerprint() != LoadedFingerprint)
                {
                    UpdateForm();
                    SetButtons(false);
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuBooms/Activated: " + ex.Message);
            }
        }

        private void SetRows()
        {
            RowStrips = clsBooms.Columns();
            ZoneColumns = RowStrips.Any(Rw => Rw[1] > Rw[0]);
        }

        private void ShowProducts()
        {
            DGVProducts.Rows.Clear();
            for (int p = 0; p < ProductBoom.Length; p++)
            {
                bool On = ProductEnabled(p);
                int Row = DGVProducts.Rows.Add(Core.Products.Item(p).ProductName, On ? ProductBoom[p].ToString() : "--");
                if (!On)
                {
                    DGVProducts.Rows[Row].DefaultCellStyle.ForeColor = SystemColors.GrayText;
                    DGVProducts.Rows[Row].DefaultCellStyle.SelectionForeColor = SystemColors.GrayText;
                }
            }
            DGVProducts.ClearSelection();
        }

        // a disabled product shows "--", can't be moved and isn't listed or drawn; it keeps its stored boom
        private static bool ProductEnabled(int ProductID)
        {
            return Core.Products.Item(ProductID).Enabled;
        }

        // boom indexes (0-based) with an enabled product, in order: the bars drawn
        private List<int> ShownBooms()
        {
            return Enumerable.Range(0, ProductBoom.Length).Where(p => ProductEnabled(p) && ProductBoom[p] >= 1 && ProductBoom[p] <= clsBooms.MaxBooms)
                .Select(p => ProductBoom[p] - 1).Distinct().OrderBy(n => n).ToList();
        }

        private void UpdateForm()
        {
            Initializing = true;
            SetRows();
            LoadedFingerprint = Fingerprint();
            int n = RowStrips.Count;

            // every boom starts as the default: per strip
            for (int b = 0; b < clsBooms.MaxBooms; b++)
            {
                PerStrip[b] = true;
                JoinRight[b] = new bool[Math.Max(n - 1, 0)];
            }

            for (int p = 0; p < ProductBoom.Length; p++)
            {
                clsBoom Bm = Core.Booms.BoomOf(p);
                ProductBoom[p] = (Bm == null) ? 1 : Bm.ID + 1;
            }

            for (int b = 0; b < clsBooms.MaxBooms; b++)
            {
                BoomSwitch[b] = -1;
                PerProduct[b] = false;
            }
            foreach (clsBoom Bm in Core.Booms.Items)
            {
                if (Bm.ID < clsBooms.MaxBooms)
                {
                    BoomSwitch[Bm.ID] = Bm.SwitchID;
                    PerProduct[Bm.ID] = Bm.PerProduct;
                }
            }

            // a boom whose stored sections don't fit the strips / zones is drawn red (the Sections page already said so):
            // reset to per strip when they can't be shown, else shown with an uncovered strip as its own section
            for (int b = 0; b < clsBooms.MaxBooms; b++) Mismatch[b] = false;
            foreach (clsBoom Bm in Core.Booms.Items)
            {
                if (Bm.ID < clsBooms.MaxBooms)
                {
                    if (!LoadBoom(Bm, Bm.ID))
                    {
                        PerStrip[Bm.ID] = true;
                        JoinRight[Bm.ID] = new bool[Math.Max(n - 1, 0)];
                        Mismatch[Bm.ID] = true;
                    }
                    else if (!Core.Booms.Matches(Bm, RowStrips))
                    {
                        Mismatch[Bm.ID] = true;
                    }
                }
            }

            ShowProducts();
            SetColumns();
            pnlBooms.Invalidate();
            SetHint();
            Initializing = false;
        }

        // the hint: a boom that doesn't fit the strips: what to do; outputs of booms not drawn (only disabled
        // products): their numbers; otherwise how to group sections
        private void SetHint()
        {
            string Hint = Lang.lgBoomsUsage;
            List<int> Shown = ShownBooms();
            if (Shown.Any(b => Mismatch[b]))
            {
                Hint = Lang.lgBoomsHint;
            }
            else
            {
                List<int> Saved = UsedBooms();
                List<clsOutput> Outs = clsBooms.OutputsOf(BuildBooms(), Core.Sections.Count);
                List<int> Hidden = Enumerable.Range(0, Outs.Count).Where(o => !Shown.Contains(Saved[Outs[o].Boom])).Select(o => o + 1).ToList();
                if (Hidden.Count > 0) Hint = string.Format(Lang.lgOutputsHidden, Ranges(Hidden));
            }
            lbHint.Text = Hint;
        }

        // 1, 2, 3, 5 -> "1-3, 5"
        private static string Ranges(List<int> Numbers)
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

        // the number of outputs the staged drawing gives
        private int StagedOutputs()
        {
            return clsBooms.OutputsOf(BuildBooms(), Core.Sections.Count).Count;
        }

        // over the output limit (§ 6) after an edit that added outputs: the message, else "". An edit that doesn't add
        // any is allowed, so a setup already over the limit can be brought back under it.
        private string OutputLimitRefused(int Before)
        {
            string Result = "";
            int After = StagedOutputs();
            if (After > clsBooms.MaxOutputs && After > Before) Result = string.Format(Lang.lgOutputLimit, After, clsBooms.MaxOutputs);
            return Result;
        }

        // why boom b (0-based) can't have switch Sw (0-15): used on the Sections page or by another boom on this page;
        // "" = allowed (also for none). One target per switch (plan § 3).
        private string SwitchRefused(int b, int Sw)
        {
            string Result = "";
            if (Sw >= 0)
            {
                string OnSections = clsBooms.SwitchOnSections(Sw);
                if (OnSections != "")
                {
                    Result = string.Format(Lang.lgSwitchOnSections, Sw + 1, OnSections);
                }
                else
                {
                    foreach (int Other in UsedBooms())
                    {
                        if (Other != b && BoomSwitch[Other] == Sw)
                        {
                            Result = string.Format(Lang.lgSwitchOnBoom, Sw + 1, Lang.lgBoom + " " + (Other + 1).ToString());
                            break;
                        }
                    }
                }
            }
            return Result;
        }

        // boom indexes (0-based) that have a product, enabled or not, in order: the booms saved
        private List<int> UsedBooms()
        {
            return ProductBoom.Where(n => n >= 1 && n <= clsBooms.MaxBooms).Select(n => n - 1).Distinct().OrderBy(n => n).ToList();
        }
    }

    // the Boom page's drawing: a panel painted without flicker
    public class BoomPanel : Panel
    {
        public BoomPanel()
        {
            this.DoubleBuffered = true;
            this.ResizeRedraw = true;
        }
    }
}
