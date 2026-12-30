using RateController.Classes;
using RateController.Classes.Isobus;
using RateController.Language;
using RateController.Menu;
using RateController.RateMap;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace RateController.Forms
{
    /// <summary>The main screen in ISOBUS mode (RC_Isobus_Mode_Design.md § 6, § 12a 4b), chosen at start-up instead of
    /// frmMain. Same size and look: product tabs 1-5, the shown product's rate, target, quantity and area, the AOG and
    /// TC indicators. No machine controls (master, auto, sections, fans, rate steps): the implement and its VT own
    /// them. VR is the shown product's own (4c).</summary>
    public partial class frmIsobusMain : frmMainBase
    {
        private const int Products = 5;

        private int AlarmButtonCountDown = 5;
        private bool FlashState;
        private int NoteStep;       // the product name line alternates with its notes
        private int LastAlarm = -1;
        private AlarmKind LastAlarmKind = AlarmKind.None;
        private bool LastAogConnected;
        private bool LastTCLinked;
        private ProductState[] LastState = new ProductState[Products];
        private bool LastUseLight;
        private bool FirstIcons = true;
        private int LastRxImage = -1;       // VR button: 0 off, 1 on, 2 on with an Rx case (red)
        private Font TargetFont;            // the target box's normal font, put back when it shows a number again
        private Font ImplementFont;         // the largest size of it that fits "Implement" in the box
        private int ImplementFontWidth;     // the box width ImplementFont was fitted to
        private Font NameFont;              // the product name line's normal font, and the one that fits its text now
        private Font NameFitFont;
        private Point MouseDownLocation;
        private Point NameDownForm;         // the form's place when the product name line was pressed: moved = a drag, not a tap
        private PictureBox[] ProductIcons;

        private readonly Image[] ImagesError = new Image[] { Properties.Resources.Error1, Properties.Resources.Error2,
            Properties.Resources.Error3, Properties.Resources.Error4, Properties.Resources.Error5 };

        private readonly Image[] ImagesErrorLight = new Image[] { Properties.Resources.ErrorLightP1, Properties.Resources.ErrorLightP2,
            Properties.Resources.ErrorLightP3, Properties.Resources.ErrorLightP4, Properties.Resources.ErrorLightP5 };

        private readonly Image[] ImagesOff = new Image[] { Properties.Resources.Offp1, Properties.Resources.Offp2,
            Properties.Resources.Offp3, Properties.Resources.Offp4, Properties.Resources.Offp5 };

        private readonly Image[] ImagesOffLight = new Image[] { Properties.Resources.Off1Light, Properties.Resources.Off2Light,
            Properties.Resources.Off3Light, Properties.Resources.Off4Light, Properties.Resources.Off5Light };

        private readonly Image[] ImagesOn = new Image[] { Properties.Resources.OnP1, Properties.Resources.OnP2,
            Properties.Resources.OnP3, Properties.Resources.OnP4, Properties.Resources.OnP5 };

        private readonly Image[] ImagesOnLight = new Image[] { Properties.Resources.OnLightP1, Properties.Resources.OnLightP2,
            Properties.Resources.OnLightP3, Properties.Resources.OnLightP4, Properties.Resources.OnLightP5 };

        private readonly Image[] ImagesRCV = new Image[] { Properties.Resources.RCV1, Properties.Resources.RCV2,
            Properties.Resources.RCV3, Properties.Resources.RCV4, Properties.Resources.RCV5 };

        private readonly Image[] ImagesRCVlight = new Image[] { Properties.Resources.RCVlightP1, Properties.Resources.RCVlightP2,
            Properties.Resources.RCVlightP3, Properties.Resources.RCVlightP4, Properties.Resources.RCVlightP5 };

        public frmIsobusMain()
        {
            InitializeComponent();
        }

        private void frmIsobusMain_Load(object sender, EventArgs e)
        {
            MainMini = new RCRestore();
            Core.Initialize(this);

            Core.UpdateStatus += Core_UpdateStatus;
            Core.ColorChanged += Core_ColorChanged;

            ProductIcons = new PictureBox[] { prod1, prod2, prod3, prod4, prod5 };
            if (Props.CurrentProduct < 0 || Props.CurrentProduct >= Products) Props.CurrentProduct = 0;

            // location is restored in Core.Initialize, before the floating display forms open
            SetColors();
            UpdateForm();

            // Touchscreen only: clear focus and hover state after every button tap.
            if (IsTabletPC())
            {
                foreach (Control c in Controls)
                {
                    c.Click += (s, ea) =>
                    {
                        ActiveControl = null;
                        Cursor.Position = PointToScreen(new Point(0, 0));
                    };
                }
            }
            FlashTimer.Start();

            if (JobManager.ShowJobs)
            {
                frmMenu menu = new frmMenu(false);
                menu.Show();
                Form frm = new frmMenuJobs(menu);
                frm.Owner = menu;
                frm.Show();
            }

            bool sm = bool.TryParse(Props.GetAppProp("StartMinimized"), out bool mm) ? mm : false;
            if (sm)
            {
                OnMinimize();
                Core.SetMainDisplay(false);
            }
        }

        private void frmIsobusMain_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (Core.AppShutDown(e))
            {
                Core.UpdateStatus -= Core_UpdateStatus;
                Core.ColorChanged -= Core_ColorChanged;
                Props.SaveFormLocation(this);
                FlashTimer.Stop();
                Props.SetAppProp("StartMinimized", MainMini.Visible.ToString());
            }
            else
            {
                e.Cancel = true;
            }
        }

        private void Core_ColorChanged(object sender, EventArgs e)
        {
            SetColors();
            UpdateForm();
            Invalidate();
        }

        private void Core_UpdateStatus(object sender, EventArgs e)
        {
            UpdateForm();
        }

        private void FlashTimer_Tick(object sender, EventArgs e)
        {
            ShowAlarmButton();
            CheckBoards();      // our Group 3 board is still set up from RC (design § 5)
        }

        #region Buttons

        private void btAlarm_Click(object sender, EventArgs e)
        {
            Core.RCalarm.Silence();
        }

        private void btnCoverage_Click(object sender, EventArgs e)
        {
            Props.ShowCoverageRemaining = !Props.ShowCoverageRemaining;
            UpdateForm();
        }

        private void btnMap_Click(object sender, EventArgs e)
        {
            Form fs = Props.IsFormOpen("frmMap");
            if (fs == null)
            {
                fs = new frmMap();
                fs.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void btnMenu_Click(object sender, EventArgs e)
        {
            frmMenu fs = (frmMenu)Props.IsFormOpen("frmMenu");
            if (fs == null)
            {
                fs = new frmMenu();
                fs.Show();
            }
            fs.Focus();
        }

        private void btnMinimize_Click(object sender, EventArgs e)
        {
            OnMinimize();
            Core.SetMainDisplay(false);
        }

        private void btnQuantity_Click(object sender, EventArgs e)
        {
            Props.ShowQuantityRemaining = !Props.ShowQuantityRemaining;
            UpdateForm();
        }

        private void btnResetAcres_Click(object sender, EventArgs e)
        {
            using (var Hlp = new frmMsgBox("Reset area?", "Reset", true))
            {
                Hlp.TopMost = true;
                Hlp.ShowDialog();
                if (Hlp.Result)
                {
                    Core.Products.Item(Props.CurrentProduct).ResetCoverage();
                    UpdateForm();
                }
            }
        }

        private void btnUnits_Click(object sender, EventArgs e)
        {
            Props.CurrentMenuName = "frmMenuSettings";     // no Rate page in ISOBUS mode
            btnMenu_Click(sender, e);
        }

        // one VR (Rx) button for all products, RC's global VR (Rx_HandBack_vs_OffMap_Design.md § 7.1). Red (any product
        // in an Rx case): the dialog with Ask again or Use module's rate (VR off, all products); closing it changes
        // nothing, so one refusal doesn't stop the map for the other products.
        private void btnVR_Click(object sender, EventArgs e)
        {
            if (Props.VariableRateEnabled && AnyRxCase())
            {
                var Entries = Core.TCrate.RxLines(out bool CanAskAgain);
                using (frmRxDialog Dlg = new frmRxDialog(Entries, CanAskAgain))
                {
                    Dlg.ShowDialog(this);
                    if (Dlg.Choice == frmRxDialog.Choices.AskAgain) Core.TCrate.AskAgainAll();
                    else if (Dlg.Choice == frmRxDialog.Choices.VROff) Props.VariableRateEnabled = false;
                }
            }
            else
            {
                Props.VariableRateEnabled = !Props.VariableRateEnabled;
                RateMap.MapController.WarnMapUnits();
            }
            UpdateForm();
        }

        // a product with VR on isn't on RC's rate (cases 1-6)
        private bool AnyRxCase()
        {
            bool Result = false;
            if (Core.TCrate != null)
            {
                for (int i = 0; i < Props.MaxProducts - 2 && !Result; i++) Result = Core.TCrate.RxCaseOn(i);
            }
            return Result;
        }

        private void butPowerOff_Click(object sender, EventArgs e)
        {
            Core.RequestUserExit();
        }

        private void ResetQuantity_Click(object sender, EventArgs e)
        {
            Form fs = Props.IsFormOpen("frmResetQuantity");
            if (fs != null)
            {
                fs.Focus();
            }
            else
            {
                Form frm = new frmResetQuantity();
                frm.Show();
                UpdateForm();
            }
        }

        #endregion Buttons

        #region Products

        // a product holds implement elements (its channel has a DDI) and is enabled
        private bool Usable(int ID)
        {
            return Core.Products.Item(ID).Enabled && Core.TCrate != null && Core.TCrate.ChannelDDI(ID) != 0;
        }

        // VR on: the products the map isn't used for, its rates being in another type of unit (Map_Units_Design.md § 4); they
        // run at the implement's own rate
        private List<int> MapNotUsed()
        {
            List<int> Result = new List<int>();
            if (Props.VariableRateEnabled && MapController.ZnOverlays != null)
            {
                for (int i = 0; i < Products; i++)
                {
                    if (Usable(i) && !MapController.ZnOverlays.UnitMatches(i)) Result.Add(i);
                }
            }
            return Result;
        }

        // a tap on the product name line: the check first, then why there is no task controller or implement, else the map
        // page's zones tab while a map note shows
        private void NameTapped()
        {
            clsIsobusProducts IP = Core.TCrate?.IsobusProducts;
            if (IP != null && Usable(Props.CurrentProduct) && IP.Reconfigured(Props.CurrentProduct))
            {
                CheckProduct();
            }
            else if (Core.TCrate != null && Core.TCrate.NoTaskController())
            {
                Props.ShowMessage(Lang.lgNoTCtext, Lang.lgNoTCnote);
            }
            else if (Core.TCrate != null && Core.TCrate.NoImplement())
            {
                Props.ShowMessage(Lang.lgNoImplementText, Lang.lgNoImplementNote);
            }
            else if (MapNotUsed().Count > 0)
            {
                btnMap_Click(this, EventArgs.Empty);
                if (Props.IsFormOpen("frmMap") is frmMap Map) Map.ShowZones();
            }
        }

        // the product name line while it shows "Check: tap": the check (No_Layout_No_Assign_Design.md § 4). OK = the product's
        // record is its outputs now, Rx requests start again if VR is on
        private void CheckProduct()
        {
            int ID = Props.CurrentProduct;
            clsIsobusProducts IP = Core.TCrate?.IsobusProducts;
            if (IP != null && Usable(ID) && IP.Reconfigured(ID))
            {
                string Outputs = IP.OutputLines(ID, out List<string> Keys);
                using (var Hlp = new frmMsgBox(string.Format(Lang.lgChangedCheck, ID + 1, Outputs).Replace("\r\n", "\n"), Lang.lgChangedTitle))
                {
                    Hlp.TopMost = true;
                    Hlp.ShowDialog(this);
                    if (Hlp.Result)
                    {
                        IP.Checked(ID, Keys);
                        UpdateForm();
                    }
                }
            }
        }

        private void PickProduct(int ID)
        {
            if (Usable(ID))
            {
                Props.CurrentProduct = ID;
                UpdateForm();
            }
            else
            {
                Props.ShowMessage(Core.Products.Item(ID).ProductName + ": no module assigned.", "Products", 5000);
            }
        }

        private void prod1_Click(object sender, EventArgs e) { PickProduct(0); }

        private void prod2_Click(object sender, EventArgs e) { PickProduct(1); }

        private void prod3_Click(object sender, EventArgs e) { PickProduct(2); }

        private void prod4_Click(object sender, EventArgs e) { PickProduct(3); }

        private void prod5_Click(object sender, EventArgs e) { PickProduct(4); }

        // the shown product may have lost its implement: move to the first one that has one
        private void KeepUsableProduct()
        {
            if (!Usable(Props.CurrentProduct))
            {
                int First = -1;
                for (int i = 0; i < Products && First < 0; i++)
                {
                    if (Usable(i)) First = i;
                }
                if (First >= 0) Props.CurrentProduct = First;
            }
        }

        #endregion Products

        #region Display

        private void SetColors()
        {
            BackColor = Properties.Settings.Default.DisplayBackColour;
            Props.ApplyOpacity(this);
            foreach (Control c in Controls)
            {
                if (c == barQuantity) continue;
                c.ForeColor = Properties.Settings.Default.DisplayForeColour;
            }
            barQuantity.BackColor = Properties.Settings.Default.MainBackColour;
            barQuantity.BorderColor = Properties.Settings.Default.DisplayForeColour;
            UL1.BackColor = Properties.Settings.Default.DisplayForeColour;
        }

        private void ShowAlarmButton()
        {
            if (Core.RCalarm.AlarmIsOn)
            {
                if (!btAlarm.Visible) AlarmButtonCountDown--;
                btAlarm.Visible = (AlarmButtonCountDown < 1);
                if (btAlarm.Visible)
                {
                    btAlarm.BringToFront();
                    FlashState = !FlashState;

                    // in ISOBUS mode RC raises only the Rx alarm (design § 12)
                    AlarmKind kind = Core.RCalarm.Announced(out int idx);
                    if (kind != AlarmKind.None && idx >= 0 && idx < Products)
                    {
                        // a newly announced alarm switches the display to its product, once
                        if (LastAlarmKind != kind || LastAlarm != idx)
                        {
                            LastAlarmKind = kind;
                            LastAlarm = idx;
                            Props.CurrentProduct = idx;
                            UpdateForm();
                        }

                        string family = (kind == AlarmKind.Rx) ? "Module Rate" : "Rate Alarm";
                        string specific = Core.Tls.ClipText((idx + 1).ToString() + ". " + Core.Products.Item(idx).ProductName, 20);
                        int count = Core.RCalarm.ActiveCount;
                        if (count > 1) family += " (" + count.ToString() + ")";
                        btAlarm.Text = FlashState ? family : specific;
                    }
                }
            }
            else
            {
                btAlarm.Visible = false;
                LastAlarm = -1;
                LastAlarmKind = AlarmKind.None;
                AlarmButtonCountDown = 5;
            }
        }

        private void UnderlineProduct()
        {
            UL1.Left = ProductIcons[Props.CurrentProduct].Left + 16;
        }

        private void UpdateForm()
        {
            KeepUsableProduct();
            UpdateProduct();
            UpdateStatusIcons();
            UnderlineProduct();
        }

        private static string Number(double Value, double Big)
        {
            return Math.Abs(Value) > Big ? Value.ToString("N0") : Value.ToString("N1");
        }

        // the product name line, in the largest font from its normal size down to 10 pt that fits the text
        private void ShowName(string Text)
        {
            if (NameFont == null) NameFont = lbProductName.Font;
            if (lbProductName.Text != Text || NameFitFont == null)
            {
                const float SmallestSize = 10;
                float FitSize = NameFont.Size;
                Font Fit = NameFont;
                while (FitSize > SmallestSize && TextRenderer.MeasureText(Text, Fit).Width > lbProductName.ClientSize.Width)
                {
                    FitSize = Math.Max(FitSize - 0.5F, SmallestSize);
                    if (Fit != NameFont) Fit.Dispose();
                    Fit = new Font(NameFont.FontFamily, FitSize, NameFont.Style);
                }
                Font Old = NameFitFont;
                NameFitFont = Fit;
                lbProductName.Font = Fit;
                lbProductName.Text = Text;
                if (Old != null && Old != NameFont && Old != Fit) Old.Dispose();
            }
        }

        private void UpdateProduct()
        {
            try
            {
                clsProduct Prd = Core.Products.Item(Props.CurrentProduct);
                clsIsobusProducts IP = Core.TCrate?.IsobusProducts;
                bool Changed = IP != null && IP.Reconfigured(Prd.ID);

                // a module of a grouped product not applying alternates with the name ("Boom R not in use", "Boom R
                // disabled"), and so does "2. Disabled on VT" when every output of the product is (plain status, no alarm)
                string Note = IP != null ? IP.OutputNote(Prd.ID) : "";
                if (Note == "Disabled on VT") Note = (Prd.ID + 1).ToString() + ". " + Note;     // every output of the product

                // and so does "2. Map not used", for any product, whichever is shown; with several notes, one after the other
                List<string> Notes = MapNotUsed().ConvertAll(i => (i + 1).ToString() + ". " + Lang.lgMapNotUsedNote);
                if (Note != "") Notes.Insert(0, Note);

                // and so does AOG-TaskController not answering, or no implement on it: first, a tap tells about it
                if (Core.TCrate != null && Core.TCrate.NoTaskController())
                {
                    Notes.Insert(0, Lang.lgNoTCnote);
                }
                else if (Core.TCrate != null && Core.TCrate.NoImplement())
                {
                    Notes.Insert(0, Lang.lgNoImplementNote);
                }
                NoteStep = (NoteStep + 1) % Math.Max(2 * Notes.Count, 1);       // even = the name, odd = a note

                if (Changed)
                {
                    ShowName((Prd.ID + 1).ToString() + ". " + Lang.lgChangedTap);     // until checked: lbProductName_MouseUp
                }
                else if (NoteStep % 2 == 1)
                {
                    ShowName(Notes[NoteStep / 2]);
                }
                else
                {
                    ShowName(Core.Tls.ClipText((Prd.ID + 1).ToString() + ". " + Prd.ProductName, 20));
                }
                lbProductName.ForeColor = Changed || Notes.Count > 0 ? Color.OrangeRed : Properties.Settings.Default.DisplayForeColour;

                // current rate: the implement's (0xF5); none while it isn't reporting (design § 6: never a working
                // product at 0)
                bool Reporting = Core.TCrate != null && Core.TCrate.ImplementStatus(Prd.ID, out bool Matched, out _, out _, out _, out _, out _) && Matched;
                lbRateType.Text = Core.Tls.ClipText(Prd.Units(), 8);
                lbRateAmount.Text = Reporting ? Number(Prd.CurrentRate(), 999) : "--";
                btnUnits.Text = Core.Tls.ClipText(Lang.lgCurrentRate, 14);

                // target: the map rate, or "Implement" while the implement runs its own (VT) rate
                lbTargetType.Text = Core.Tls.ClipText(Prd.Units(), 8);
                btnTarget.Text = Prd.VariableRate() ? "Rx Target" : Core.Tls.ClipText(Lang.lgTargetRate, 14);
                if (TargetFont == null) TargetFont = lbTargetAmount.Font;
                if (Prd.ImplementOwnRate())
                {
                    // a word, not a number: the largest size up to the normal one that fits the box
                    lbTargetAmount.Text = Lang.lgImplement;
                    if (ImplementFont == null || ImplementFontWidth != lbTargetAmount.ClientSize.Width)
                    {
                        ImplementFontWidth = lbTargetAmount.ClientSize.Width;
                        float FitSize = TargetFont.Size;
                        Font Fit = TargetFont;
                        while (FitSize > 8 && TextRenderer.MeasureText(Lang.lgImplement, Fit).Width > ImplementFontWidth)
                        {
                            FitSize -= 0.5F;
                            if (Fit != TargetFont) Fit.Dispose();
                            Fit = new Font(TargetFont.FontFamily, FitSize, TargetFont.Style);
                        }
                        if (ImplementFont != null && ImplementFont != TargetFont && ImplementFont != lbTargetAmount.Font) ImplementFont.Dispose();
                        ImplementFont = Fit;
                    }
                    if (lbTargetAmount.Font != ImplementFont) lbTargetAmount.Font = ImplementFont;
                }
                else
                {
                    if (lbTargetAmount.Font != TargetFont) lbTargetAmount.Font = TargetFont;
                    lbTargetAmount.Text = Number(Prd.TargetRate(), 999);
                }

                // quantity
                lbQuantityType.Text = Prd.QuantityAbbr();
                double Tnk;
                if (Props.ShowQuantityRemaining)
                {
                    btnQuantity.Text = Core.Tls.ClipText(Lang.lgTank_Remaining, 14);
                    Tnk = Prd.CurrentTankAmount;
                }
                else
                {
                    btnQuantity.Text = Core.Tls.ClipText(Lang.lgQuantityApplied, 14);
                    Tnk = Prd.UnitsApplied();
                }
                lbQuantityAmount.Text = Number(Tnk, 9999);

                // area
                lbCoverageType.Text = Core.Tls.ClipText(Prd.UnitsAbbr(), 2);
                if (Props.ShowCoverageRemaining)
                {
                    btnCoverage.Text = Core.Tls.ClipText(Lang.lgAreaRemain, 14);
                    // the rate the implement applies: its VT base rate while it runs its own, else the map rate
                    lbCoverageAmount.Text = Prd.AreaRemainingRate(out double RT) ? (Prd.CurrentTankAmount / RT).ToString("N1") : "--";
                }
                else
                {
                    btnCoverage.Text = Core.Tls.ClipText(Lang.lgAreaApplied, 14);
                    lbCoverageAmount.Text = Prd.CurrentCoverage().ToString("N1");
                }

                // tank level
                double Rem = Prd.CurrentTankAmount;
                double Size = Prd.TankSize;
                if (Size < 0.01 || Size < Rem) Size = Rem * 2;
                if (Size < 0.01) Size = 100;
                barQuantity.Value = Math.Max(0, Math.Min(100, (int)(Rem / Size * 100)));
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmIsobusMain/UpdateProduct: " + ex.Message);
            }
        }

        private void UpdateStatusIcons()
        {
            bool UseLight = Core.Tls.UseLightContrast();
            bool ThemeChanged = (UseLight != LastUseLight) || FirstIcons;
            LastUseLight = UseLight;
            FirstIcons = false;

            // products
            for (int i = 0; i < Products; i++)
            {
                ProductState CurrentState = Usable(i) ? Core.Products.ProductsState(i) : ProductState.Off;
                if (Usable(i) && Core.TCrate.IsobusProducts != null && Core.TCrate.IsobusProducts.Reconfigured(i)) CurrentState = ProductState.Error;  // outputs changed, not checked
                if (CurrentState != LastState[i] || ThemeChanged)
                {
                    Image img;
                    switch (CurrentState)
                    {
                        case ProductState.On:
                            img = UseLight ? ImagesOnLight[i] : ImagesOn[i];
                            break;

                        case ProductState.Sending:
                            img = UseLight ? ImagesRCVlight[i] : ImagesRCV[i];
                            break;

                        case ProductState.Error:
                            img = UseLight ? ImagesErrorLight[i] : ImagesError[i];
                            break;

                        default:
                            img = UseLight ? ImagesOffLight[i] : ImagesOff[i];
                            break;
                    }
                    ProductIcons[i].Image = img;
                    LastState[i] = CurrentState;
                }
            }

            // VR button, all products: off, on, red = on and any product in an Rx case (not on RC's rate)
            int RxImage = 0;
            if (Props.VariableRateEnabled) RxImage = AnyRxCase() ? 2 : 1;
            if (ThemeChanged || RxImage != LastRxImage)
            {
                LastRxImage = RxImage;
                switch (RxImage)
                {
                    case 2:
                        btnVR.Image = UseLight ? Properties.Resources.VRerrorLight : Properties.Resources.VRerror;
                        break;

                    case 1:
                        btnVR.Image = UseLight ? Properties.Resources.VRonLight : Properties.Resources.VRon;
                        break;

                    default:
                        btnVR.Image = UseLight ? Properties.Resources.VRoffLight : Properties.Resources.VRoff;
                        break;
                }
            }

            if (ThemeChanged)
            {
                btnMenu.Image = UseLight ? Properties.Resources.MenuLight : Properties.Resources.article;
                btnMinimize.Image = UseLight ? Properties.Resources.MinimizeLight : Properties.Resources.arrow_circle_down_right;
                butPowerOff.Image = UseLight ? Properties.Resources.SwitchOffLight : Properties.Resources.SwitchOff;
                btnMap.Image = UseLight ? Properties.Resources.polygonLight : Properties.Resources.polygon;            }

            // AOG (position and speed)
            bool AogConnected = Core.GPS.TWOLconnected() || Core.AutoSteerPGN.Connected();
            if (ThemeChanged || AogConnected != LastAogConnected)
            {
                LastAogConnected = AogConnected;
                if (AogConnected)
                {
                    pbAOGstatus.Image = UseLight ? Properties.Resources.AOG_On_Light : Properties.Resources.AOG_On;
                }
                else
                {
                    pbAOGstatus.Image = UseLight ? Properties.Resources.AOG_Off_Light : Properties.Resources.AOG_Off;
                }
            }

            // AOG-TaskController link (0xF5 within 3 s)
            bool TCLinked = Core.TCrate != null && Core.TCrate.TCLinked();
            if (ThemeChanged || TCLinked != LastTCLinked)
            {
                LastTCLinked = TCLinked;
                if (TCLinked)
                {
                    pbTCstatus.Image = UseLight ? Properties.Resources.TC_On_Light : Properties.Resources.TC_On;
                }
                else
                {
                    pbTCstatus.Image = UseLight ? Properties.Resources.TC_Off_Light : Properties.Resources.TC_Off;
                }
            }
        }

        #endregion Display

        #region Moving

        private void Icon_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) MouseDownLocation = e.Location;
        }

        private void Icon_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) Location = new Point(Left + e.X - MouseDownLocation.X, Top + e.Y - MouseDownLocation.Y);
        }

        private void lbProductName_MouseDown(object sender, MouseEventArgs e)
        {
            NameDownForm = Location;
            mouseMove_MouseDown(sender, e);
        }

        // the line also moves the form: a tap may shift it a few pixels
        private void lbProductName_MouseUp(object sender, MouseEventArgs e)
        {
            const int TapPixels = 10;
            if (e.Button == MouseButtons.Left && Math.Abs(Left - NameDownForm.X) <= TapPixels && Math.Abs(Top - NameDownForm.Y) <= TapPixels) NameTapped();
        }

        private void mouseMove_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Left) MouseDownLocation = e.Location;
        }

        private void mouseMove_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Left) Location = new Point(Left + e.X - MouseDownLocation.X, Top + e.Y - MouseDownLocation.Y);
        }

        #endregion Moving
    }
}
