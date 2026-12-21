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
    // Outputs page (Design Docs\Session_2026-12-20.md decisions 11-17, 19-21; ProductSections_Edit_List.md § 2):
    // one block per enabled product under a header of the Sections page's sections (zones when zones are on).
    // Name line: name, Sections hold tick, product switch, product output. Join row: + between two groups (tap joins),
    // a bar inside a group (tap splits). Output line: the groups (neighbouring cells with the same output drawn as one
    // cell), a tap sets the group's number. Switch line: one switch per group (decision 27). Each block is a fifth of
    // the space, disabled products hidden. Changes are staged here and applied on Save.
    public partial class frmMenuOutputs : Form
    {
        private const int BoxW = 92;            // "Switch: n" / "Output: n" on the name line
        private const int GutterW = 64;         // "Output" / "Switch" labels left of the cells (not scrolled)
        private const int JoinH = 22;          // join row: + (join) or bar (split) at each line between two cells
        private const int LineH = 24;           // Output line, Switch line
        private const int MinColW = 34;
        private const int NameH = 24;
        private const int OffsetW = 62;         // "-1.5 m" on the name line, left of Switch
        private const double FeetPerMetre = 3.28084;
        private const int RulerH = 40;

        private int BlockH = NameH + JoinH + 2 * LineH + 8;     // the panel below the header divided by MaxRowProducts
        private bool cEdited;
        private List<int[]> Cols = new List<int[]>();       // { first, last } section of each column, 0-based
        private int ColW = MinColW;
        private Font DrawFont = new Font("Microsoft Sans Serif", 9.75F);
        private Font DrawFontBold = new Font("Microsoft Sans Serif", 9.75F, FontStyle.Bold);
        private bool Initializing = false;
        private static readonly Brush OutputBrush = new SolidBrush(Color.FromArgb(250, 228, 180));     // light amber: apart from the form's blue-grey and the grey switch cells
        private string LoadedFingerprint = "";
        private frmMenu MainMenu;
        private List<clsProductRow> Rows = new List<clsProductRow>();     // staged, every product
        private int ScrollX = 0;
        private bool ZoneColumns = false;

        public frmMenuOutputs(frmMenu menu)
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
                // saves; then the Relays button highlighted if an Output relay drives something else, and a short
                // message only for new shared outputs or new product-and-section switches (decision 23)
                List<clsProductRow> Saved = Core.Outputs.RowsFor(Cols.Count);
                List<clsProductRow> Staged = Rows;
                List<int[]> SavedCols = Cols;
                Core.Outputs.SetRows(Rows);
                Core.Outputs.Save();
                SetButtons(false);
                UpdateForm();
                clsOutputs.AfterSave(Saved, SavedCols, Staged, SavedCols);
                MainMenu.ShowChecks();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuOutputs/btnOK_Click: " + ex.Message);
            }
        }

        // what the page shows from other pages: columns, widths, units, product names and enabled. A change reloads it.
        private static string Fingerprint()
        {
            System.Text.StringBuilder Sb = new System.Text.StringBuilder();
            foreach (int[] Col in clsOutputs.Columns())
            {
                Sb.Append(Col[0]).Append('-').Append(Col[1]).Append(':');
                for (int s = Col[0]; s <= Col[1]; s++) Sb.Append(Props.NumberText(Core.Sections.Item(s).Width_cm)).Append(',');
                Sb.Append('|');
            }
            Sb.Append(Props.UseMetric).Append('|');
            for (int p = 0; p < clsOutputs.MaxRowProducts; p++) Sb.Append(Core.Products.Item(p).ProductName).Append(Core.Products.Item(p).Enabled).Append('|');
            return Sb.ToString();
        }

        // brought to the front again (pages stay open behind each other): reload when the sections, units or products
        // changed since the last load; unsaved changes were made on the old columns, so they go too
        private void frmMenuOutputs_Activated(object sender, EventArgs e)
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
                Props.WriteErrorLog("frmMenuOutputs/Activated: " + ex.Message);
            }
        }

        private void frmMenuOutputs_FormClosed(object sender, FormClosedEventArgs e)
        {
            MainMenu.MenuMoved -= MainMenu_MenuMoved;
            Props.SaveFormLocation(this);
            DrawFont.Dispose();
            DrawFontBold.Dispose();
        }

        private void frmMenuOutputs_Load(object sender, EventArgs e)
        {
            SubMenuLayout.SetFormLayout(this, MainMenu, null);
            btnOK.Left = this.Width - 84;
            btnOK.Top = this.Height - 84;
            btnCancel.Left = btnOK.Left - 78;
            btnCancel.Top = btnOK.Top;
            MainMenu.StyleControls(this);
            // StyleControls sets every label to MenuFontSmall; the hint keeps its family at a smaller size
            lbHint.Font = new Font(Properties.Settings.Default.MenuFontSmall.FontFamily, 11.25F, FontStyle.Regular);
            this.Text = Lang.lgOutputs;
            lbHint.Text = Lang.lgOutputsUsage;
            MainMenu.MenuMoved += MainMenu_MenuMoved;
            this.BackColor = Properties.Settings.Default.MainBackColour;
            PositionForm();
            UpdateForm();
        }

        private void hsOutputs_Scroll(object sender, ScrollEventArgs e)
        {
            ScrollX = e.NewValue;
            pnlOutputs.Invalidate();
        }

        private void MainMenu_MenuMoved(object sender, EventArgs e)
        {
            PositionForm();
        }

        private void PositionForm()
        {
            this.Top = MainMenu.Top + SubMenuLayout.TopOffset;
            this.Left = MainMenu.Left + SubMenuLayout.LeftOffset;
        }

        // ---- taps ----

        private void pnlOutputs_MouseClick(object sender, MouseEventArgs e)
        {
            try
            {
                List<int> Shown = ShownProducts();
                int y = e.Y - RulerH;
                int Slot = y / BlockH;
                int InSlot = y % BlockH;
                int n = Cols.Count;
                if (e.Y >= RulerH && y >= 0 && Slot < Shown.Count && n > 0)
                {
                    int p = Shown[Slot];
                    clsProductRow Rw = Rows[p];
                    lbHint.Text = Lang.lgOutputsUsage;      // any other tap puts the usual hint back
                    if (InSlot < NameH)
                    {
                        int HoldX = HoldLeft();
                        int OutX = HoldX - 8 - BoxW;
                        if (e.X >= HoldX)
                        {
                            // Sections hold: greyed (no effect) for a standard valve with no product output
                            if (clsOutputs.HoldAllowed(p, Rw))
                            {
                                Rw.SectionsHold = !Rw.SectionsHold;
                                SetButtons(true);
                                lbHint.Text = Lang.lgHintSectionsHold;
                            }
                        }
                        else if (e.X >= OutX && e.X < OutX + BoxW)
                        {
                            // the product output: 1-128, 0 = none
                            int Was = Rw.ProductOutput;
                            int Value = AskNumber(0, clsOutputs.MaxOutputs, Math.Max(Rw.ProductOutput, 0));
                            if (Value >= 0) Rw.ProductOutput = Value == 0 ? -1 : Value;
                            if (Rw.ProductOutput != Was) SetButtons(true);
                        }
                        else if (e.X >= OutX - 4 - BoxW && e.X < OutX - 4)
                        {
                            // the product switch: 1-16, 0 = none
                            int Was = Rw.ProductSwitch;
                            int Value = AskNumber(0, Props.MaxSwitches, Rw.ProductSwitch + 1);
                            if (Value >= 0) Rw.ProductSwitch = Value - 1;
                            if (Rw.ProductSwitch != Was) SetButtons(true);
                        }
                        else if (e.X >= OutX - 8 - BoxW - OffsetW && e.X < OutX - 8 - BoxW)
                        {
                            // the offset (P2): entered as shown, negative = behind, in the profile's units, one decimal
                            lbHint.Text = Lang.lgHintOffset;
                            double Factor = Props.UseMetric ? 1.0 : FeetPerMetre;
                            double Max = Math.Floor(clsProductRow.MaxOffsetM * Factor);
                            using (var form = new FormNumeric(-Max, 0, -Math.Round(Rw.OffsetM * Factor, 1)))
                            {
                                if (form.ShowDialog() == DialogResult.OK)
                                {
                                    double Metres = Math.Max(0, Math.Min(clsProductRow.MaxOffsetM, -Math.Round(form.ReturnValue, 1) / Factor));
                                    if (Math.Abs(Metres - Rw.OffsetM) > 0.001)
                                    {
                                        Rw.OffsetM = Metres;
                                        SetButtons(true);
                                    }
                                }
                            }
                        }
                    }
                    else if (e.X >= GutterW)
                    {
                        int x = e.X - GutterW + ScrollX;
                        int c = x / ColW;
                        if (InSlot < NameH + JoinH)
                        {
                            // join row: the nearest line between two cells
                            int Line = (int)Math.Round((double)x / ColW);
                            if (Line >= 1 && Line <= n - 1) JoinTap(Rw, Line - 1);
                        }
                        else if (c < n)
                        {
                            if (InSlot < NameH + JoinH + LineH)
                            {
                                OutputTap(Rw, c);
                            }
                            else if (InSlot < NameH + JoinH + 2 * LineH)
                            {
                                // a group's switch: 1-16, 0 = none, on every cell with its output (decision 27)
                                int Was = Rw.Switches[c];
                                int Value = AskNumber(0, Props.MaxSwitches, Rw.Switches[c] + 1);
                                if (Value >= 0 && Value - 1 != Was)
                                {
                                    for (int k = 0; k < n; k++)
                                    {
                                        if (Rw.Outputs[k] == Rw.Outputs[c]) Rw.Switches[k] = Value - 1;
                                    }
                                    SetButtons(true);
                                }
                            }
                        }
                    }
                    pnlOutputs.Invalidate();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuOutputs/pnlOutputs_MouseClick: " + ex.Message);
            }
        }

        // the join row, at the line between column Edge and Edge + 1: + joins (the right part takes the left number and
        // switch), the bar splits (the right part gets the highest number used + 1 and keeps its switch), decision 13
        private void JoinTap(clsProductRow Rw, int Edge)
        {
            int n = Cols.Count;
            int Right = Rw.Outputs[Edge + 1];
            int End = Edge + 1;
            while (End + 1 < n && Rw.Outputs[End + 1] == Right) End++;
            int NewNumber = Rw.Outputs[Edge];
            if (Rw.Outputs[Edge] == Right)
            {
                NewNumber = clsOutputs.HighestOutput(Rows) + 1;
            }
            if (NewNumber > clsOutputs.MaxOutputs)
            {
                Props.ShowMessage(string.Format(Lang.lgOutputLimit, NewNumber, clsOutputs.MaxOutputs), Lang.lgOutputs, 15000);
            }
            else
            {
                for (int k = Edge + 1; k <= End; k++) Rw.Outputs[k] = NewNumber;
                Rw.SharedSwitches();
                SetButtons(true);
            }
        }

        // the Output line: the number pad sets the group's number
        private void OutputTap(clsProductRow Rw, int c)
        {
            int n = Cols.Count;
            // the group's cells next to each other with this number
            int Num = Rw.Outputs[c];
            int First = c;
            int Last = c;
            while (First > 0 && Rw.Outputs[First - 1] == Num) First--;
            while (Last < n - 1 && Rw.Outputs[Last + 1] == Num) Last++;
            int Value = AskNumber(1, clsOutputs.MaxOutputs, Num);
            if (Value >= 1 && Value != Num)
            {
                // a number another group already uses: these cells join it and take its switch
                int Joined = Rw.GroupSwitch(Value, First, Last);
                for (int k = First; k <= Last; k++)
                {
                    Rw.Outputs[k] = Value;
                    if (Joined != -2) Rw.Switches[k] = Joined;
                }
                SetButtons(true);
            }
        }

        // the offset as shown (P1): "-1.5 m" / "-5 ft", "0 m" / "0 ft"
        private static string OffsetText(double OffsetM)
        {
            double V = Math.Round(OffsetM * (Props.UseMetric ? 1.0 : FeetPerMetre), 1);
            string Result = V > 0 ? "-" + V.ToString("0.#") : "0";
            return Result + (Props.UseMetric ? " m" : " ft");
        }

        // the number pad: the number chosen, -1 = cancelled
        private static int AskNumber(int Min, int Max, int Current)
        {
            int Result = -1;
            using (var form = new FormNumeric(Min, Max, Current))
            {
                if (form.ShowDialog() == DialogResult.OK) Result = (int)form.ReturnValue;
            }
            return Result;
        }

        // ---- drawing ----

        private void pnlOutputs_Paint(object sender, PaintEventArgs e)
        {
            try
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                int n = Cols.Count;
                int Right = pnlOutputs.ClientSize.Width;
                StringFormat Centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.None, FormatFlags = StringFormatFlags.NoWrap };
                string Unit = Props.UseMetric ? " cm" : " in";

                // the blocks first, the header over them; enabled products from the top, each a fifth of the space
                List<int> Shown = ShownProducts();
                for (int Slot = 0; Slot < Shown.Count; Slot++)
                {
                    int p = Shown[Slot];
                    clsProductRow Rw = Rows[p];
                    int Top = RulerH + Slot * BlockH;
                    // a line in the middle of the gap above the block
                    int Gap = BlockH - (NameH + JoinH + 2 * LineH);
                    if (Slot > 0) g.DrawLine(Pens.Gray, 0, Top - Gap / 2 - 1, Right, Top - Gap / 2 - 1);

                    // name line: name, Switch: n, Output: n, Sections hold tick at the right end
                    string Name = Core.Products.Item(p).ProductName;
                    int TextY = Top + (NameH - DrawFont.Height) / 2;
                    int HoldX = HoldLeft();
                    int OutX = HoldX - 8 - BoxW;
                    int SwX = OutX - 4 - BoxW;
                    int OffX = SwX - 4 - OffsetW;
                    g.DrawString(Name, DrawFontBold, Brushes.Black, new RectangleF(2, TextY, Math.Max(OffX - 6, 0), NameH), new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter });

                    // the offset behind the front-most product (P1), "-1.5 m"
                    DrawBox(g, new Rectangle(OffX, Top + 1, OffsetW - 2, NameH - 2), OffsetText(Rw.OffsetM), Centre);

                    DrawBox(g, new Rectangle(SwX, Top + 1, BoxW - 2, NameH - 2),
                        Lang.lgSwitch + ": " + (Rw.ProductSwitch < 0 ? "-" : (Rw.ProductSwitch + 1).ToString()), Centre);
                    DrawBox(g, new Rectangle(OutX, Top + 1, BoxW - 2, NameH - 2),
                        Lang.lgOutput + ": " + (Rw.ProductOutput < 1 ? "-" : Rw.ProductOutput.ToString()), Centre);

                    // greyed (no effect, kept as stored) for a standard valve with no product output
                    bool HoldOk = clsOutputs.HoldAllowed(p, Rw);
                    Rectangle Box = new Rectangle(HoldX, Top + (NameH - 16) / 2, 16, 16);
                    ButtonState State = (Rw.SectionsHold ? ButtonState.Checked : ButtonState.Normal) | ButtonState.Flat;
                    if (!HoldOk) State |= ButtonState.Inactive;
                    ControlPaint.DrawCheckBox(g, Box, State);
                    g.DrawString(Lang.lgSectionsHold, DrawFont, HoldOk ? Brushes.Black : Brushes.Gray, Box.Right + 3, TextY);

                    int JoinTop = Top + NameH;
                    int OutTop = JoinTop + JoinH;
                    int SwTop = OutTop + LineH;
                    g.DrawString(Lang.lgOutput, DrawFont, Brushes.Black, 2, OutTop + (LineH - DrawFont.Height) / 2);
                    g.DrawString(Lang.lgSwitch, DrawFont, Brushes.Black, 2, SwTop + (LineH - DrawFont.Height) / 2);

                    g.SetClip(new Rectangle(GutterW, Top, Math.Max(Right - GutterW, 0), BlockH));

                    // join row: at each line between two cells, a circle with + between two groups (tap joins) or with
                    // - inside a group (tap splits)
                    int Mid = JoinTop + JoinH / 2;
                    for (int k = 0; k < n - 1; k++)
                    {
                        int X = GutterW + (k + 1) * ColW - ScrollX;
                        Rectangle Circle = new Rectangle(X - 7, Mid - 7, 14, 14);
                        g.FillEllipse(Brushes.White, Circle);
                        g.DrawEllipse(Pens.DimGray, Circle);
                        g.DrawLine(Pens.DimGray, X - 4, Mid, X + 4, Mid);
                        if (Rw.Outputs[k] != Rw.Outputs[k + 1]) g.DrawLine(Pens.DimGray, X, Mid - 4, X, Mid + 4);
                    }

                    // Output line: neighbouring cells with the same number as one cell
                    int c = 0;
                    while (c < n)
                    {
                        int Last = c;
                        while (Last + 1 < n && Rw.Outputs[Last + 1] == Rw.Outputs[c]) Last++;
                        Rectangle R = new Rectangle(GutterW + c * ColW - ScrollX + 1, OutTop + 1, (Last - c + 1) * ColW - 2, LineH - 3);
                        g.FillRectangle(OutputBrush, R);     // neutral: a setup page, not live status
                        g.DrawRectangle(Pens.Black, R);
                        g.DrawString(Rw.Outputs[c].ToString(), DrawFont, Brushes.Black, R, Centre);
                        c = Last + 1;
                    }

                    // Switch line: one box under each group, as the Output line (decision 27)
                    c = 0;
                    while (c < n)
                    {
                        int Last = c;
                        while (Last + 1 < n && Rw.Outputs[Last + 1] == Rw.Outputs[c]) Last++;
                        Rectangle R = new Rectangle(GutterW + c * ColW - ScrollX + 1, SwTop + 1, (Last - c + 1) * ColW - 2, LineH - 3);
                        g.FillRectangle(SystemBrushes.Control, R);
                        g.DrawRectangle(Pens.Gray, R);
                        g.DrawString(Rw.Switches[c] < 0 ? "-" : (Rw.Switches[c] + 1).ToString(), DrawFont, Brushes.Black, R, Centre);
                        c = Last + 1;
                    }
                    g.ResetClip();
                }

                // header: sections or zones, number and width
                g.FillRectangle(SystemBrushes.Window, 0, 0, Right, RulerH);
                g.SetClip(new Rectangle(GutterW, 0, Math.Max(Right - GutterW, 0), RulerH));
                for (int k = 0; k < n; k++)
                {
                    Rectangle R = new Rectangle(GutterW + k * ColW - ScrollX, 2, ColW, RulerH - 6);
                    g.FillRectangle(SystemBrushes.Control, R);
                    g.DrawRectangle(Pens.Gray, R);
                    int First = Cols[k][0] + 1;
                    int Last = Cols[k][1] + 1;
                    // zones: the section range only (columns run in zone order); a label too wide for its column is
                    // drawn smaller, down to 7 pt
                    string Label = (ZoneColumns && Last > First) ? First.ToString() + "-" + Last.ToString() : First.ToString();
                    float cm = 0;
                    for (int s = Cols[k][0]; s <= Cols[k][1]; s++) cm += Core.Sections.Item(s).Width_cm;
                    string Width = (Props.UseMetric ? cm : cm / 2.54).ToString("N0") + (ColW >= 60 ? Unit : "");
                    float Size = DrawFontBold.Size;
                    Font LabelFont = new Font(DrawFontBold.FontFamily, Size, FontStyle.Bold);
                    while (Size > 7F && g.MeasureString(Label, LabelFont).Width > R.Width - 2)
                    {
                        Size -= 0.5F;
                        LabelFont.Dispose();
                        LabelFont = new Font(DrawFontBold.FontFamily, Size, FontStyle.Bold);
                    }
                    g.DrawString(Label, LabelFont, Brushes.Black, new RectangleF(R.X, R.Y, R.Width, R.Height / 2), Centre);
                    LabelFont.Dispose();
                    g.DrawString(Width, DrawFont, Brushes.Black, new RectangleF(R.X, R.Y + R.Height / 2, R.Width, R.Height / 2), Centre);
                }
                g.ResetClip();
                Centre.Dispose();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuOutputs/pnlOutputs_Paint: " + ex.Message);
            }
        }

        // left edge of the Sections hold tick: its tick and text end at the panel's right edge
        private int HoldLeft()
        {
            return pnlOutputs.ClientSize.Width - 16 - 3 - TextRenderer.MeasureText(Lang.lgSectionsHold, DrawFont).Width - 4;
        }

        private void DrawBox(Graphics g, Rectangle R, string Text, StringFormat Format)
        {
            g.FillRectangle(SystemBrushes.Control, R);
            g.DrawRectangle(Pens.Gray, R);
            g.DrawString(Text, DrawFont, Brushes.Black, R, Format);
        }

        // ---- state ----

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

        // column width: the cells fill the panel up to its width, past that MinColW each with the scroll bar. Block
        // height: the panel below the header divided by MaxRowProducts, however many are enabled.
        private void SetScrollBars()
        {
            int n = Cols.Count;
            int Avail = pnlOutputs.ClientSize.Width - GutterW;
            ColW = (n > 0 && n * MinColW <= Avail) ? Avail / n : MinColW;
            int Total = n * ColW;
            hsOutputs.Visible = Total > Avail;
            hsOutputs.Minimum = 0;
            hsOutputs.SmallChange = ColW;
            hsOutputs.LargeChange = Math.Max(Avail, 1);
            hsOutputs.Maximum = Math.Max(Total - 1, 0);
            ScrollX = 0;
            hsOutputs.Value = 0;

            int MinBlockH = NameH + JoinH + 2 * LineH + 4;
            BlockH = Math.Max(MinBlockH, (pnlOutputs.ClientSize.Height - RulerH) / clsOutputs.MaxRowProducts);
        }

        // enabled products (no fans), in order: the blocks drawn; a disabled product keeps its stored row
        private static List<int> ShownProducts()
        {
            return Enumerable.Range(0, clsOutputs.MaxRowProducts).Where(p => Core.Products.Item(p).Enabled).ToList();
        }

        private void UpdateForm()
        {
            Initializing = true;
            Cols = clsOutputs.Columns();
            ZoneColumns = Cols.Any(Col => Col[1] > Col[0]);
            LoadedFingerprint = Fingerprint();
            Rows = Core.Outputs.RowsFor(Cols.Count).Select(Rw => Rw.Copy()).ToList();
            SetScrollBars();
            pnlOutputs.Invalidate();
            Initializing = false;
        }
    }

    // the Outputs page's drawing: a panel painted without flicker
    public class OutputsPanel : Panel
    {
        public OutputsPanel()
        {
            this.DoubleBuffered = true;
            this.ResizeRedraw = true;
        }
    }
}
