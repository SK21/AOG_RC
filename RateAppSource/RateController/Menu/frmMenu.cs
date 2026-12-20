using RateController.Classes;
using RateController.Forms;
using RateController.Language;
using RateController.Menu;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace RateController
{
    public partial class frmMenu : Form
    {
        public const int StartLeft = 100;
        public const int StartTop = 100;
        private const int SubFirstSpacing = 75;
        private const int SubOffset = 10;
        private const int SubSpacing = 55;

        // Prevent intermediate repaints while updating visibility/positions
        private const int WM_SETREDRAW = 0x000B;

        private clsProduct cCurrentProduct;
        private string cLastScreen = "";
        private bool cMenuNetworkHasRan = false;
        private Timer cNewBoardTimer;
        private bool cNewBoardShown = false;     // the Boards button has the new-board border
        private bool Expanded = false;
        private bool LoadLast = false;
        private Point MouseDownLocation;

        public frmMenu(bool LoadLst = true)
        {
            InitializeComponent();

            // Reduce flicker by enabling double buffering and painting optimizations
            this.SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            this.UpdateStyles();

            ChangeProduct(Props.CurrentProduct);
            LoadLast = LoadLst;
            JobManager.JobChanged += Props_JobChanged;
            Core.ProfileChanged += Core_ProfileChanged;
        }

        public event EventHandler MenuMoved;

        public event EventHandler ModuleDefaultsSet;

        public event EventHandler ProductChanged;

        public event EventHandler ProductEnabled;

        public event EventHandler SelectionChanged;

        public clsProduct CurrentProduct
        {
            get { return cCurrentProduct; }
        }

        public string LastScreen
        { get { return cLastScreen; } }

        public bool MenuNetworkHasRan
        { get { return cMenuNetworkHasRan; } set { cMenuNetworkHasRan = value; } }

        // Reduce flicker across parent/children by clipping and composited painting
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style |= 0x02000000;     // WS_CLIPCHILDREN
                cp.ExStyle |= 0x02000000;   // WS_EX_COMPOSITED
                return cp;
            }
        }

        public void butFile_Click(object sender, EventArgs e)
        {
            if (ClosedOwned())
            {
                using (new RedrawScope(this))
                {
                    // Suspend layout to avoid multiple repaints while changing many control properties
                    this.SuspendLayout();
                    try
                    {
                        bool Profiles = !Props.IsobusMode;      // ISOBUS mode has one fixed settings file, no profiles
                        butProfiles.Visible = !Expanded && Profiles;
                        butJobs.Visible = !Expanded;
                        butMap.Visible = !Expanded;
                        butDisplay.Visible = !Expanded;
                        butLanguage.Visible = !Expanded;
                        butColor.Visible = !Expanded;
                        butFolders.Visible = !Expanded;
                        if (Expanded)
                        {
                            Expanded = false;
                            butFile.Visible = true;
                            butProducts.Visible = true;
                            butMachine.Visible = !Props.IsobusMode;
                            butModules.Visible = true;
                            butHelpScreen.Visible = true;
                        }
                        else
                        {
                            Expanded = true;
                            butFile.Visible = true;
                            butProducts.Visible = false;
                            butMachine.Visible = false;
                            butModules.Visible = false;
                            butHelpScreen.Visible = false;

                            int Pos = butFile.Top + SubFirstSpacing;
                            if (Profiles)
                            {
                                butProfiles.Visible = true;
                                butProfiles.Left = butFile.Left + SubOffset;
                                butProfiles.Top = Pos;
                                Pos += SubSpacing;
                            }

                            butJobs.Visible = true;
                            butJobs.Left = butFile.Left + SubOffset;
                            butJobs.Top = Pos;

                            butMap.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing + 5;
                            butMap.Top = Pos;

                            butDisplay.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing + 5;
                            butDisplay.Top = Pos;

                            butLanguage.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butLanguage.Top = Pos;

                            butColor.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butColor.Top = Pos;

                            butFolders.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butFolders.Top = Pos;

                            if (Profiles)
                            {
                                butProfiles.PerformClick();
                            }
                            else
                            {
                                butJobs.PerformClick();
                            }
                        }
                    }
                    finally
                    {
                        this.ResumeLayout(true);
                    }
                }
            }
        }

        public void butJobs_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuJobs");
            HighlightButton(butJobs);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuJobs(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        // the fan last shown in the menu, so the menu opened from the main screen's fan
        // view comes back to it (the main screen shows both fans at once)
        public static int LastFan { get; private set; } = Props.MaxProducts - 2;

        public void ChangeProduct(int NewID, bool NoFans = false)
        {
            if (NewID < 0) NewID = 0;
            if (NewID > Props.MaxProducts - 1) NewID = Props.MaxProducts - 1;
            // ISOBUS mode: fans are hidden (RC_Isobus_Mode_Design.md § 5)
            if ((NoFans || Props.IsobusMode) && NewID > Props.MaxProducts - 3) NewID = Props.MaxProducts - 3;
            cCurrentProduct = Core.Products.Item(NewID);

            // Mode, Monitoring and Data don't apply to a fan; Control (PID) and Mode don't apply to an ISOBUS
            // product, whose rate is applied by the implement (Isobus_Product_Design.md). Calibrate covers every
            // product on its own page, which greys an ISOBUS product's power button.
            bool Fan = cCurrentProduct.ControlType == ControlTypeEnum.Fan;
            bool Isobus = Props.IsobusMode;
            if (Fan) LastFan = NewID;
            butMode.Enabled = !Fan && !Isobus;
            butMonitor.Enabled = !Fan;
            butData.Enabled = !Fan;
            butControl.Enabled = !Isobus;

            ProductChanged?.Invoke(this, EventArgs.Empty);
        }

        public void DefaultsSet()
        {
            ModuleDefaultsSet?.Invoke(this, EventArgs.Empty);
        }

        // saved changes not yet sent to the module (the Send button is highlighted)
        public bool ChangesWaitingToSend { get; private set; }

        // a module page (or a preset) was saved since the last Send. A Boards page Save sets
        // only the highlight (BoardsOnly), so a Send with nothing else waiting can send just
        // the board descriptions (SendDescriptionsOnly).
        private bool cConfigWaiting = false;

        public void HighlightUpdateButton(bool Highlight = true, bool BoardsOnly = false)
        {
            ChangesWaitingToSend = Highlight;
            if (!Highlight) cConfigWaiting = false;
            else if (!BoardsOnly) cConfigWaiting = true;
            if (Highlight)
            {
                butUpdateModules.FlatAppearance.BorderSize = 4;
                butUpdateModules.FlatAppearance.BorderColor = Color.DarkGreen;
            }
            else
            {
                butUpdateModules.FlatAppearance.BorderSize = 0;
            }
        }

        // a module page (Config, Pins, Relay Pins, Valves) or a preset was saved: its settings go
        // to the board at the module being edited. With no (accepted) board there, Send would be
        // refused, so it isn't lit. A new board set up at that module later gets them with its ID.
        public void HighlightModuleSave()
        {
            if (Core.ModulesStatus.Connected(Core.ModuleConfig.GetData()[2])) HighlightUpdateButton();
        }

        public void RaiseEventProductEnabled()
        {
            ProductEnabled?.Invoke(this, EventArgs.Empty);
        }

        public void ShowProfile()
        {
            int max = 25;
            string Nm = Props.CurrentFileName().Length <= max ? Props.CurrentFileName() : Props.CurrentFileName().Substring(0, max) + "...";
            lbFileName.Text = "[" + Nm + "]";
            ShowChecks();       // the reminders are kept per profile

            if (Props.ReadOnly)
            {
                lbFileName.BackColor = Color.Red;
            }
            else
            {
                lbFileName.BackColor = Properties.Settings.Default.MainBackColour;
            }

            string job = JobManager.CurrentJobDescription;
            Nm = job.Length <= max ? job : job.Substring(0, max) + "...";
            lbJob.Text = "[" + Nm + "]";
        }

        public void StyleControls(Control Parent)
        {
            if (Parent is Form frm)
            {
                frm.BackColor = Properties.Settings.Default.MainBackColour;
            }

            foreach (Control con in Parent.Controls)
            {
                if (con is Label ctl)
                {
                    ctl.ForeColor = Properties.Settings.Default.MainForeColour;
                    ctl.BackColor = Properties.Settings.Default.MainBackColour;
                    ctl.Font = Properties.Settings.Default.MenuFontSmall;
                }

                if (con is Button but)
                {
                    but.ForeColor = Properties.Settings.Default.MainForeColour;
                    but.BackColor = Properties.Settings.Default.MainBackColour;
                    but.FlatAppearance.MouseDownBackColor = Properties.Settings.Default.MouseDown;
                }

                if (con is ComboBox cbox)
                {
                    cbox.ForeColor = Properties.Settings.Default.MainForeColour;
                    cbox.BackColor = Properties.Settings.Default.MainBackColour;
                    cbox.Font = Properties.Settings.Default.MenuFontSmall;
                }

                if (con is CheckBox cb)
                {
                    cb.ForeColor = Properties.Settings.Default.MainForeColour;
                    cb.BackColor = Properties.Settings.Default.MainBackColour;
                    cb.FlatAppearance.CheckedBackColor = Color.LightGreen;
                }

                if (con.HasChildren) StyleControls(con);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            // Draw border inside client rectangle; avoid overlap with controls at form edge
            var rect = this.ClientRectangle;
            if (rect.Width <= 0 || rect.Height <= 0) return;

            Color borderColor = Properties.Settings.Default.MainForeColour;
            int borderWidth = 1;

            ControlPaint.DrawBorder(
                e.Graphics,
                rect,
                borderColor, borderWidth, ButtonBorderStyle.Solid,
                borderColor, borderWidth, ButtonBorderStyle.Solid,
                borderColor, borderWidth, ButtonBorderStyle.Solid,
                borderColor, borderWidth, ButtonBorderStyle.Solid
            );
        }

        // Avoid background erase flicker; paint background ourselves
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (var b = new SolidBrush(Properties.Settings.Default.MainBackColour))
            {
                e.Graphics.FillRectangle(b, this.ClientRectangle);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Ensure border gets repainted after layout changes
            this.Invalidate();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private void btnHelp_Click(object sender, EventArgs e)
        {
            string exeDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string FileName = exeDirectory + "Help\\" + cLastScreen + ".pdf";

            if (cLastScreen == "frmMenuPins" || cLastScreen == "frmMenuRelayPins")
            {
                FileName = exeDirectory + "Help\\frmMenuConfig.pdf";
            }

            try
            {
                if (File.Exists(FileName))
                {
                    Process.Start(new ProcessStartInfo { FileName = FileName, UseShellExecute = true });
                }
                else
                {
                    Props.ShowMessage("No help available.");
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenu/bthHelp_Click: " + ex.Message);
            }
        }

        private void btnPressure_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuPressure");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuPressure(this);
                frm.Owner = this;
                frm.Show();
            }
        }

        private void butCalibrate_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuCalibrate");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuCalibrate(this);
                frm.Owner = this;
                frm.Show();
            }
        }

        private void butClose_Click(object sender, EventArgs e)
        {
            if (ClosedOwned()) this.Close();
        }

        private void butColor_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuColor");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuColor(this);
                frm.Owner = this;
                frm.Show();
            }
        }

        private void butComm_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuComm");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuComm(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butConfig_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuConfig");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuConfig(this);
                frm.Owner = this;
                frm.Show();
            }
        }

        private void butControl_Click(object sender, EventArgs e)
        {
            if (CheckEdited())
            {
                SaveLastScreen("frmMenuControl");
                if (sender is Button button) HighlightButton(button);
                Form fs = Props.IsFormOpen(cLastScreen);

                if (fs == null)
                {
                    Form frm = new frmMenuControl(this);
                    frm.Owner = this;
                    frm.Show();
                }
            }
        }

        private void butData_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuData");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuData(this);
                frm.Owner = this;
                frm.Show();
            }
        }

        private void butDisplay_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuOptions");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuOptions(this);
                frm.Owner = this;
                frm.Show();
            }
        }

        private void butFolders_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuFolders");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuFolders(this);
                frm.Owner = this;
                frm.Show();
            }
        }

        private void butHelpScreen_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuHelp");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuHelp(this);
                frm.Owner = this;
                frm.Show();
            }
        }

        private void butLanguage_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuLanguage");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuLanguage(this);
                frm.Owner = this;
                frm.Show();
            }
        }

        private void butMachine_Click(object sender, EventArgs e)
        {
            if (ClosedOwned())
            {
                using (new RedrawScope(this))
                {
                    // Suspend layout to avoid flicker while repositioning and showing submenu items
                    this.SuspendLayout();
                    try
                    {
                        butSections.Visible = !Expanded;
                        butOutputs.Visible = !Expanded;
                        butRelays.Visible = !Expanded;
                        butCalibrate.Visible = !Expanded;
                        butSwitches.Visible = !Expanded;
                        butPrimed.Visible = !Expanded;
                        btnPressure.Visible = !Expanded;
                        butUpdateModules.Visible = false;   // pressure page shows it on demand

                        if (Expanded)
                        {
                            Expanded = false;
                            butFile.Visible = true;
                            butProducts.Visible = true;
                            butMachine.Visible = !Props.IsobusMode;
                            butModules.Visible = true;
                            butHelpScreen.Visible = true;
                            butMachine.Top = (int)butMachine.Tag;
                        }
                        else
                        {
                            Expanded = true;
                            butFile.Visible = false;
                            butProducts.Visible = false;
                            butMachine.Visible = !Props.IsobusMode;
                            butModules.Visible = false;
                            butHelpScreen.Visible = false;
                            butMachine.Tag = butMachine.Top;
                            butMachine.Top = butFile.Top;

                            int Pos = butFile.Top;
                            butSections.Left = butFile.Left + SubOffset;
                            Pos += SubFirstSpacing;
                            butSections.Top = Pos;

                            // right after Sections (decision 10): what each product's sections drive
                            butOutputs.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butOutputs.Top = Pos;

                            butRelays.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butRelays.Top = Pos;

                            butSwitches.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butSwitches.Top = Pos;

                            btnPressure.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            btnPressure.Top = Pos;

                            butPrimed.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butPrimed.Top = Pos;

                            butCalibrate.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butCalibrate.Top = Pos;

                            butSections.PerformClick();
                        }
                    }
                    finally
                    {
                        this.ResumeLayout(true);
                    }
                }
            }
        }

        private void butMap_Click(object sender, EventArgs e)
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

        private void butMode_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuMode");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuMode(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        public void ShowCommWifi()
        {
            // from the link on Options -> Phone. One group is open at a time (shared Expanded):
            // collapse File first, which closes Options, then expand Modules, which opens Comm.
            // The handlers are called directly, PerformClick ignores a hidden button. If a form
            // refused to close, Expanded stays set and nothing more is done
            try
            {
                if (Expanded && butComm.Visible)
                {
                    butComm_Click(butComm, EventArgs.Empty);
                }
                else
                {
                    if (Expanded && butJobs.Visible) butFile_Click(butFile, EventArgs.Empty);
                    if (!Expanded) butModules_Click(butModules, EventArgs.Empty);
                }

                if (Props.IsFormOpen("frmMenuComm") is frmMenuComm Comm) Comm.SelectWifiTab();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenu/ShowCommWifi: " + ex.Message);
            }
        }

        private void butModules_Click(object sender, EventArgs e)
        {
            if (ClosedOwned())
            {
                using (new RedrawScope(this))
                {
                    // Suspend layout to prevent multiple layout passes while updating module submenu
                    this.SuspendLayout();
                    try
                    {
                        butNetwork.Visible = !Expanded;
                        butConfig.Visible = !Expanded;
                        butPins.Visible = !Expanded;
                        butRelayPins.Visible = !Expanded;
                        butValves.Visible = !Expanded;
                        butUpdateModules.Visible = !Expanded;
                        butComm.Visible = !Expanded;

                        if (Expanded)
                        {
                            Expanded = false;
                            butFile.Visible = true;
                            butProducts.Visible = true;
                            butMachine.Visible = !Props.IsobusMode;
                            butModules.Visible = true;
                            butHelpScreen.Visible = true;
                            butModules.Top = (int)butModules.Tag;
                        }
                        else
                        {
                            Expanded = true;
                            butFile.Visible = false;
                            butProducts.Visible = false;
                            butMachine.Visible = false;
                            butModules.Visible = true;
                            butHelpScreen.Visible = false;
                            butModules.Tag = butModules.Top;
                            butModules.Top = butFile.Top;

                            int Pos = butFile.Top;
                            butComm.Left = butFile.Left + SubOffset;
                            Pos += SubFirstSpacing;
                            butComm.Top = Pos;

                            butNetwork.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butNetwork.Top = Pos;

                            butConfig.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butConfig.Top = Pos;

                            butPins.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butPins.Top = Pos;

                            butRelayPins.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butRelayPins.Top = Pos;

                            butValves.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butValves.Top = Pos;

                            butUpdateModules.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butUpdateModules.Top = Pos;

                            butComm.PerformClick();
                        }
                    }
                    finally
                    {
                        this.ResumeLayout(true);
                    }
                }
            }
        }

        private void butMonitor_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuMonitoring");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuMonitoring(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                ProductChanged?.Invoke(this, EventArgs.Empty);  // to get form to update
                fs.Focus();
            }
        }

        private void butNetwork_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuNetwork");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuNetwork(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butPins_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuPins");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuPins(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butPrimed_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuPrimed");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuPrimed(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butProducts_Click(object sender, EventArgs e)
        {
            if (ClosedOwned())
            {
                using (new RedrawScope(this))
                {
                    // Suspend layout to reduce repaints while arranging product submenu
                    this.SuspendLayout();
                    try
                    {
                        // ISOBUS mode: no Control (PID) or Mode, the implement applies the rate (§ 5)
                        butRate.Visible = !Expanded && !Props.IsobusMode;     // ISOBUS: nothing of RC's left there (tank size on Reset Quantity)
                        butControl.Visible = !Expanded && !Props.IsobusMode;
                        butSettings.Visible = !Expanded;
                        butMode.Visible = !Expanded && !Props.IsobusMode;
                        butMonitor.Visible = !Expanded;
                        butData.Visible = !Expanded;

                        if (Expanded)
                        {
                            Expanded = false;
                            butFile.Visible = true;
                            butProducts.Visible = true;
                            butMachine.Visible = !Props.IsobusMode;
                            butModules.Visible = true;
                            butHelpScreen.Visible = true;
                            butProducts.Top = (int)butProducts.Tag;
                        }
                        else
                        {
                            Expanded = true;
                            butFile.Visible = false;
                            butProducts.Visible = true;
                            butMachine.Visible = false;
                            butModules.Visible = false;
                            butHelpScreen.Visible = false;
                            butProducts.Tag = butProducts.Top;
                            butProducts.Top = butFile.Top;

                            int Pos = butFile.Top;
                            butSettings.Left = butFile.Left + SubOffset;
                            Pos += SubFirstSpacing;
                            butSettings.Top = Pos;

                            if (!Props.IsobusMode)
                            {
                                butRate.Left = butFile.Left + SubOffset;
                                Pos += SubSpacing;
                                butRate.Top = Pos;
                            }

                            if (!Props.IsobusMode)
                            {
                                butControl.Left = butFile.Left + SubOffset;
                                Pos += SubSpacing;
                                butControl.Top = Pos;

                                butMode.Left = butFile.Left + SubOffset;
                                Pos += SubSpacing;
                                butMode.Top = Pos;
                            }

                            butMonitor.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butMonitor.Top = Pos;

                            butData.Left = butFile.Left + SubOffset;
                            Pos += SubSpacing;
                            butData.Top = Pos;

                            butSettings.PerformClick();
                        }
                    }
                    finally
                    {
                        this.ResumeLayout(true);
                    }
                }
            }
        }

        private void butProfiles_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuProfiles");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuProfiles(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butRate_Click(object sender, EventArgs e)
        {
            if (CheckEdited())
            {
                SaveLastScreen("frmMenuRate");
                if (sender is Button button) HighlightButton(button);
                Form fs = Props.IsFormOpen(cLastScreen);

                if (fs == null)
                {
                    Form frm = new frmMenuRate(this);
                    frm.Owner = this;
                    frm.Show();
                }
                else
                {
                    fs.Focus();
                }
            }
        }

        private void butRelayPins_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuRelayPins");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuRelayPins(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butRelays_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuRelays");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuRelays(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butOutputs_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuOutputs");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuOutputs(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butSections_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuSections");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuSections(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        // Mode, Monitoring and Data don't apply to a fan: those pages move to Settings
        // when a fan is selected on them
        public void ShowSettings()
        {
            butSettings_Click(butSettings, EventArgs.Empty);

            // the disabled page button would keep focus, and a focused flat button draws
            // a border, so it would look highlighted next to Settings
            ActiveControl = butSettings;
        }

        private void butSettings_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuSettings");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuSettings(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butSwitches_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuSwitches");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuSwitches(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butUpdateModules_Click(object sender, EventArgs e)
        {
            try
            {
                if (cLastScreen == "frmMenuPressure")
                {
                    // the pressure page borrows Send to push only the over-pressure
                    // gate (32505) - no board label, pins or 32700, so no restart
                    Core.SendPressureGate();
                    Props.ShowMessage("Pressure settings sent", "Pressure", 10000);
                    HighlightUpdateButton(false);
                }
                else if (Core.PendingIDChange() == null && Core.HasPendingBoards && !cConfigWaiting)
                {
                    SendDescriptionsOnly();
                }
                else
                {
                    SendModuleConfig();
                }
            }
            catch (Exception ex)
            {
                Props.ShowMessage("frmModuleConfig/btnSendToModule  " + ex.Message, "Help", 10000, true, true);
            }
        }

        // Send: board changes saved on the Boards page first, then the settings of the module
        // being edited. A new ID (32508) defers the board's restart (~1.5 s), so the rest of
        // this Send still reaches it at its new ID. A board that already had an ID (0-7) gets
        // only its new ID and description: it keeps its own settings. A new board (25) gets
        // the module's settings too. 32700 restarts the module immediately on
        // receipt, so the sensor pins (32507) must go out before it or they would be lost.
        private void SendModuleConfig()
        {
            PGNs.PendingBoard move = Core.PendingIDChange();
            bool proceed = true;
            string msg = "Settings sent to module";
            byte editID = Core.ModuleConfig.GetData()[2];
            bool allNetworks = false;       // the moved board is on another network
            string stays = null;            // its network, when the user keeps it there
            int hotspotOldID = -1;          // the moved board's ID, when heard on its own hotspot
            bool idOnly = false;            // a board that already has an ID: only its ID (and description) go

            // nothing pending, but the module's board is heard on another network (set up over
            // CAN, or plugged into Ethernet later, still on the default 192.168.1): Send moves it
            // to the app's network, keeping its ID and its own settings
            PGNs.BoardInfo away = null;
            if (move == null && !Core.ModulesBoardID.Rejected(editID))
            {
                List<PGNs.BoardInfo> here = Core.ModulesBoardID.BoardsAt(editID);
                if (here.Count == 1 && here[0].OtherNetwork) away = here[0];
            }

            if (move == null && away == null)
            {
                // no board change: the module being edited must have an accepted board.
                // Old firmware would apply 32507/32700 and restart while its rate commands
                // are blocked (design §5 item 3); with no board the settings go nowhere.
                // Nothing is sent, and pending descriptions are dropped.
                if (Core.ModulesBoardID.Rejected(editID))
                {
                    Props.ShowMessage("Module " + editID.ToString() + ": " + Lang.lgFirmwareUpdateRequired,
                        "Config", 15000);
                    DropPendingBoards();
                    proceed = false;
                }
                else if (!Core.ModulesStatus.Connected(editID))
                {
                    Props.ShowMessage("Module " + editID.ToString() + ": " + Lang.lgNotConnected,
                        "Config", 15000);
                    DropPendingBoards();
                    proceed = false;
                }
            }

            if (move != null)
            {
                PGNs.BoardInfo brd = Core.ModulesBoardID.LiveBoard(move.MAC);
                if (brd == null || Core.ModuleInUse(move.NewID))
                {
                    // gone, or a board turned up at the target since Save: the module's
                    // settings were meant for the moved board, so nothing is sent
                    Props.ShowMessage(brd == null ? Lang.lgBoardGone
                        : string.Format(Lang.lgModuleInUse, move.NewID), "Boards", 15000);
                    DropPendingBoards();
                    proceed = false;
                }
                else if (brd.ID != Props.NewModuleID)
                {
                    // a board that already has an ID keeps its own settings: the user changed
                    // only its ID, and the app's saved module settings (one set, whichever
                    // module is being edited) may not match what is on the board. A new
                    // board (25) has none, so it gets the app's.
                    idOnly = true;
                }
                else if (Core.ModuleConfig.GetData()[2] != move.NewID)
                {
                    // the pages moved to another module after Save: the settings to send
                    // are the moved board's
                    if (AnyPageEdited())
                    {
                        Props.ShowMessage(Lang.lgSaveOrCancelFirst, "Boards", 10000);
                        proceed = false;
                    }
                    else
                    {
                        Core.ModuleConfig.ModuleID = (byte)move.NewID;
                        Core.ModuleConfig.Save();
                        DefaultsSet();
                    }
                }

                if (proceed)
                {
                    // a board heard on another network moves to the app's network; the user
                    // chooses only when this PC also has an adapter on the board's network.
                    // Either way this Send goes to every network so its ID and settings reach
                    // it (New_Board_Any_Network.md)
                    allNetworks = brd.OtherNetwork;
                    bool moveNetwork = allNetworks && MoveToAppNetwork(brd);
                    if (allNetworks && !moveNetwork) stays = brd.Network;
                    hotspotOldID = brd.OnOwnHotspot ? brd.ID : -1;

                    Core.UDPmodules.AllNetworks = allNetworks;
                    new PGNs.PGN32508().Send(brd.MAC, (byte)move.NewID, moveNetwork ? Core.UDPmodules.SubNet : null);
                    msg = string.Format(idOnly ? Lang.lgIDOnlySent : Lang.lgIDSent, move.NewID);
                }
            }
            else if (away != null)
            {
                if (MoveToAppNetwork(away))
                {
                    // its own ID again, with the app's network, to every network so it reaches
                    // the board where it is. Like any board that has an ID it keeps its own
                    // settings: module pages saved meanwhile go with the next Send.
                    allNetworks = true;
                    idOnly = true;
                    Core.MoveBoardNetwork(away);
                    Core.UDPmodules.AllNetworks = true;     // descriptions below reach it too
                    msg = string.Format(Lang.lgNetworkMoveSent, away.ID, Core.UDPmodules.SubNet);
                }
                else
                {
                    Props.ShowMessage(string.Format(Lang.lgBoardStaysOnNetwork, away.Network), "Boards", 15000);
                    proceed = false;
                }
            }

            if (proceed)
            {
                try
                {
                    SendPendingDescriptions(move);
                    if (!idOnly)
                    {
                        Core.SensorPins.Send();
                        Core.ModuleConfig.Send();
                    }
                }
                finally
                {
                    Core.UDPmodules.AllNetworks = false;
                }

                if (stays != null) msg += " " + string.Format(Lang.lgBoardStaysOnNetwork, stays);
                Props.ShowMessage(msg, "Config", 15000);

                // module pages saved before an ID-only Send stay waiting: the next Send gives
                // them to the board at its new ID
                if (!(idOnly && cConfigWaiting)) HighlightUpdateButton(false);

                // an ESP32 set up over its own hotspot: the hotspot is renamed with the ID
                if (hotspotOldID >= 0) Core.RejoinModuleHotspot((byte)hotspotOldID, (byte)move.NewID);
            }
        }

        // A board heard on another network moves to the app's network. The user chooses only when
        // this PC also has an adapter on the board's network (keeping it there is then a real
        // choice); otherwise it is moved without asking (New_Board_Any_Network.md).
        private bool MoveToAppNetwork(PGNs.BoardInfo Brd)
        {
            bool Result = true;
            if (Brd.CanStayOnNetwork)
            {
                using (var Hlp = new frmMsgBox(string.Format(Lang.lgMoveBoardNetwork,
                    Core.UDPmodules.SubNet, Brd.Network), "Boards", true))
                {
                    Hlp.TopMost = true;
                    Hlp.ShowDialog();
                    Result = Hlp.Result;
                }
            }
            return Result;
        }

        // a refused Send drops every pending board change: kept, it would go out on a later
        // Send the user meant for something else. The user can save it again if needed.
        // Not used for the Save/Cancel-first prompt, where the user sends again at once.
        private void DropPendingBoards()
        {
            foreach (PGNs.PendingBoard p in Core.PendingBoards()) Core.ClearPending(p.MAC);
        }

        // Only descriptions saved on the Boards page, no ID change and no module page saved:
        // 32506 alone to each board. No 32507/32700, so the board doesn't restart, and the
        // module the config pages are on doesn't matter.
        private void SendDescriptionsOnly()
        {
            int sent = SendPendingDescriptions(null);
            Props.ShowMessage(sent > 0 ? "Description sent" : Lang.lgBoardGone, "Boards", 10000);
            HighlightUpdateButton(false);
        }

        // 32506 to each board with a saved description: at its new ID for the board just
        // moved (Move), else at its ID when that reaches only it (0-15, not a duplicate).
        // Every pending change is cleared once this Send has gone. Returns the number sent.
        private int SendPendingDescriptions(PGNs.PendingBoard Move)
        {
            int sent = 0;
            foreach (PGNs.PendingBoard p in Core.PendingBoards())
            {
                if (p.Description != null)
                {
                    int id = -1;
                    if (Move != null && p.MAC == Move.MAC)
                    {
                        id = Move.NewID;
                    }
                    else
                    {
                        PGNs.BoardInfo brd = Core.ModulesBoardID.LiveBoard(p.MAC);
                        if (brd != null && brd.ID < Props.MaxModules && !Core.ModulesBoardID.DuplicateID(brd.ID)) id = brd.ID;
                    }
                    if (id >= 0)
                    {
                        new PGNs.PGN32506().Send(id, p.Description);
                        sent++;
                    }
                }
                Core.ClearPending(p.MAC);
            }
            return sent;
        }

        // true when any open module page other than Except holds unsaved edits (each page
        // keeps its edited state in Tag); a board change or a preset reloads them all
        public bool AnyPageEdited(Form Except = null)
        {
            bool edited = false;
            foreach (Form frm in OwnedForms)
            {
                if (frm != Except && frm.Tag is bool b && b) edited = true;
            }
            return edited;
        }

        // While a new board (ID 25) is reporting, the Boards menu button gets an orange
        // border so the user finds it from any page. Orange, not blue: blue marks the
        // page that is open (HighlightButton), which clears every border on a page change,
        // so this is put back on each tick.
        private void NewBoardTimer_Tick(object sender, EventArgs e)
        {
            bool newBoard = Core.ModulesBoardID.NewBoards().Count > 0;
            if (newBoard)
            {
                if (butNetwork.FlatAppearance.BorderSize != 4 || butNetwork.FlatAppearance.BorderColor != Color.DarkOrange)
                {
                    butNetwork.FlatAppearance.BorderSize = 4;
                    butNetwork.FlatAppearance.BorderColor = Color.DarkOrange;
                }
            }
            else if (cNewBoardShown)
            {
                // back to the page highlight if the Boards page is open, else none
                bool open = cLastScreen == "frmMenuNetwork";
                butNetwork.FlatAppearance.BorderSize = open ? 1 : 0;
                butNetwork.FlatAppearance.BorderColor = Color.Blue;
            }
            cNewBoardShown = newBoard;
        }

        private void ShowPressureSend(string Name)
        {
            // the pressure page borrows the Modules-submenu Send button; the
            // Modules screens are left alone - their expansion logic owns it
            switch (Name)
            {
                case "frmMenuPressure":
                    butUpdateModules.Left = butFile.Left + SubOffset;
                    butUpdateModules.Top = butCalibrate.Top + SubSpacing;
                    butUpdateModules.Visible = true;
                    break;

                case "frmMenuComm":
                case "frmMenuNetwork":
                case "frmMenuConfig":
                case "frmMenuPins":
                case "frmMenuRelayPins":
                case "frmMenuValves":
                    break;

                default:
                    butUpdateModules.Visible = false;
                    break;
            }
        }

        private void butValves_Click(object sender, EventArgs e)
        {
            SaveLastScreen("frmMenuValves");
            if (sender is Button button) HighlightButton(button);
            Form fs = Props.IsFormOpen(cLastScreen);

            if (fs == null)
            {
                Form frm = new frmMenuValves(this);
                frm.Owner = this;
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private bool CheckEdited()
        {
            bool Result = true;
            foreach (Form OwnedForm in this.OwnedForms)
            {
                if ((bool)OwnedForm.Tag)
                {
                    var Hlp = new frmMsgBox("Unsaved Changes, Confirm Exit?", "Exit", true);
                    Hlp.TopMost = true;

                    Hlp.ShowDialog();
                    bool Res = Hlp.Result;
                    Hlp.Close();
                    if (Res)
                    {
                        // move from form
                        OwnedForm.Close();
                    }
                    else
                    {
                        // don't move from form
                        Result = false;
                        break;
                    }
                }
            }
            return Result;
        }

        private bool ClosedOwned()
        {
            foreach (Form ownedForm in this.OwnedForms)
            {
                ownedForm.Close();
            }
            return !Convert.ToBoolean(OwnedForms.Length);    // check if all closed, could be unsaved data
        }

        private void Core_ProfileChanged(object sender, EventArgs e)
        {
            ChangeProduct(0);
            ShowProfile();
        }

        private void frmMenu_FormClosed(object sender, FormClosedEventArgs e)
        {
            if (cNewBoardTimer != null)
            {
                cNewBoardTimer.Stop();
                cNewBoardTimer.Dispose();
                cNewBoardTimer = null;
            }
            Props.SaveFormLocation(this);
            if (cLastScreen != "" && cLastScreen != null) Props.SetProp("LastScreen", cLastScreen);
        }

        private void frmMenu_Load(object sender, EventArgs e)
        {
            Props.LoadFormLocation(this);
            this.Width = SubMenuLayout.MainMenuWidth;
            this.Height = SubMenuLayout.MainMenuHeight;
            // Leave a 1px padding so our custom border is not covered by edge-aligned controls
            this.Padding = new Padding(1);
            StyleControls(this);
            btnHelp.Left = 28;
            btnHelp.Top = this.Height - 75;
            butClose.Left = 120;
            butClose.Top = this.Height - 75;
            if (Props.IsobusMode)
            {
                // ISOBUS mode: every Machine page is RC-board machine control (§ 5), so Machine goes and
                // Modules and Help move up a slot
                int Slot = butModules.Top - butMachine.Top;
                butMachine.Visible = false;
                butModules.Top -= Slot;
                butHelpScreen.Top -= Slot;
            }
            if (LoadLast) LoadLastScreen();
            SetLanguage();
            ShowProfile();

            Font ValFont = new Font(lbFileName.Font.FontFamily, 12, FontStyle.Regular);
            lbFileName.Font = ValFont;
            lbJob.Font = ValFont;

            cNewBoardTimer = new Timer();
            cNewBoardTimer.Interval = 1000;
            cNewBoardTimer.Tick += NewBoardTimer_Tick;
            cNewBoardTimer.Start();
        }

        private void frmMenu_LocationChanged(object sender, EventArgs e)
        {
            MenuMoved?.Invoke(this, EventArgs.Empty);
        }

        private void frmMenu_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Left) MouseDownLocation = e.Location;
        }

        private void frmMenu_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Left) this.Location = new Point(this.Left + e.X - MouseDownLocation.X, this.Top + e.Y - MouseDownLocation.Y);
        }

        private void HighlightButton(Button btn)
        {
            // clear hightlights
            foreach (Control cntrl in this.Controls)
            {
                if (cntrl is Button but)
                {
                    but.FlatAppearance.BorderSize = 0;
                }
            }

            // highlight btn
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = Color.Blue;

            // a page shown clears its reminder (decision 23)
            if (btn == butOutputs && clsOutputs.CheckOutputs) clsOutputs.CheckOutputs = false;
            if (btn == butRelays && clsOutputs.CheckRelays) clsOutputs.CheckRelays = false;
            ShowChecks();
        }

        // the Outputs / Relays buttons in light amber while their page needs a look (decision 23)
        public void ShowChecks()
        {
            Color Amber = Color.FromArgb(250, 228, 180);
            butOutputs.BackColor = clsOutputs.CheckOutputs ? Amber : Properties.Settings.Default.MainBackColour;
            butRelays.BackColor = clsOutputs.CheckRelays ? Amber : Properties.Settings.Default.MainBackColour;
        }

        // pages not shown in ISOBUS mode (RC_Isobus_Mode_Design.md § 5), so the last screen isn't reopened there
        private static bool IsobusHiddenPage(string Name)
        {
            bool Result = false;
            switch (Name)
            {
                case "frmMenuControl":
                case "frmMenuRate":
                case "frmMenuMode":
                case "frmMenuCalibrate":
                case "frmMenuRateGraph":
                case "frmMenuSections":
                case "frmMenuOutputs":
                case "frmMenuRelays":
                case "frmMenuSwitches":
                case "frmMenuPrimed":
                case "frmMenuPressure":
                case "frmMenuProfiles":
                    Result = true;
                    break;
            }
            return Result;
        }

        private void LoadLastScreen()
        {
            try
            {
                string Last = Props.CurrentMenuName;
                if (Props.IsobusMode && IsobusHiddenPage(Last)) Last = "";
                if (Last == "frmMenuIsobusAssign") Last = "";     // page removed 2026-12-15
                if (Props.IsFormNameValid(Last) || Last == "")
                {
                    Form fs;
                    switch (Last)
                    {
                        case "frmMenuProfiles":
                            butFile.PerformClick();
                            HighlightButton(butProfiles);
                            break;

                        case "frmMenuJobs":
                            butFile.PerformClick();
                            fs = new frmMenuJobs(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butJobs);
                            fs.Show();
                            break;

                        case "frmMenuControl":
                            butProducts.PerformClick();
                            fs = new frmMenuControl(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butControl);
                            fs.Show();
                            break;

                        case "frmMenuSettings":
                            butProducts.PerformClick();
                            fs = new frmMenuSettings(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butSettings);
                            fs.Show();
                            break;

                        case "frmMenuMode":
                            butProducts.PerformClick();
                            fs = new frmMenuMode(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butMode);
                            fs.Show();
                            break;

                        case "frmMenuMonitoring":
                            butProducts.PerformClick();
                            fs = new frmMenuMonitoring(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butMonitor);
                            fs.Show();
                            break;

                        case "frmMenuData":
                            butProducts.PerformClick();
                            fs = new frmMenuData(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butData);
                            fs.Show();
                            break;

                        case "frmMenuSections":
                            butMachine.PerformClick();  // frmMenuSections opened by default
                            HighlightButton(butSections);
                            break;

                        case "frmMenuOutputs":
                            butMachine.PerformClick();
                            fs = new frmMenuOutputs(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butOutputs);
                            fs.Show();
                            break;

                        case "frmMenuRelays":
                            butMachine.PerformClick();
                            fs = new frmMenuRelays(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butRelays);
                            fs.Show();
                            break;

                        case "frmMenuPrimed":
                            butMachine.PerformClick();
                            fs = new frmMenuPrimed(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butPrimed);
                            fs.Show();
                            break;

                        case "frmMenuCalibrate":
                            butMachine.PerformClick();
                            fs = new frmMenuCalibrate(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butCalibrate);
                            fs.Show();
                            break;

                        case "frmMenuSwitches":
                            butMachine.PerformClick();
                            fs = new frmMenuSwitches(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butSwitches);
                            fs.Show();
                            break;

                        case "frmMenuComm":
                            butModules.PerformClick();// frmMenuComm opened by default
                            HighlightButton(butComm);
                            break;

                        case "frmMenuNetwork":
                            butModules.PerformClick();
                            fs = new frmMenuNetwork(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butNetwork);
                            fs.Show();
                            break;

                        case "frmMenuConfig":
                            butModules.PerformClick();
                            fs = new frmMenuConfig(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butConfig);
                            fs.Show();
                            break;

                        case "frmMenuPins":
                            butModules.PerformClick();
                            fs = new frmMenuPins(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butPins);
                            fs.Show();
                            break;

                        case "frmMenuRelayPins":
                            butModules.PerformClick();
                            fs = new frmMenuRelayPins(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butRelayPins);
                            fs.Show();
                            break;

                        case "frmMenuValves":
                            butModules.PerformClick();
                            fs = new frmMenuValves(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butValves);
                            fs.Show();
                            break;

                        case "frmMenuOptions":
                            butFile.PerformClick();
                            fs = new frmMenuOptions(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butDisplay);
                            fs.Show();
                            break;

                        case "frmMenuPressure":
                            butMachine.PerformClick();
                            fs = new frmMenuPressure(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(btnPressure);
                            fs.Show();
                            break;

                        case "frmMenuColor":
                            butFile.PerformClick();
                            fs = new frmMenuColor(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butColor);
                            fs.Show();
                            break;

                        case "frmMenuFolders":
                            butFile.PerformClick();
                            fs = new frmMenuFolders(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butFolders);
                            fs.Show();
                            break;

                        case "frmMenuHelp":
                            fs = new frmMenuHelp(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            fs.Show();
                            break;

                        case "frmMenuRate":
                            butProducts.PerformClick();
                            fs = new frmMenuRate(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butRate);
                            fs.Show();
                            break;

                        default:
                            butFile.PerformClick();
                            fs = new frmMenuLanguage(this);
                            fs.Owner = this;
                            SaveLastScreen(Last);
                            HighlightButton(butLanguage);
                            fs.Show();
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenu/LoadLastScreen: " + ex.Message);
            }
        }

        private void Props_JobChanged(object sender, EventArgs e)
        {
            ShowProfile();
        }

        private void SaveLastScreen(string Name)
        {
            cLastScreen = Name;
            Props.CurrentMenuName = cLastScreen;
            ShowPressureSend(Name);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        private void SetLanguage()
        {
            butFile.Text = Lang.lgFile;
            butProducts.Text = Lang.lgProductsMenu;
            butMachine.Text = Lang.lgMachine;
            butModules.Text = Lang.lgModules;
            butHelpScreen.Text = Lang.lgHelp;

            butJobs.Text = Lang.lgJobs;
            butProfiles.Text = Lang.lgProfiles;
            butRate.Text = Lang.lgRate;
            butControl.Text = Lang.lgControl;
            butSettings.Text = Lang.lgSettings;
            butMode.Text = Lang.lgMode;
            butMonitor.Text = Lang.lgMonitoring;
            butData.Text = Lang.lgData;
            butMap.Text = Lang.lgRateMap;

            butSections.Text = Lang.lgSections;
            butOutputs.Text = Lang.lgOutputs;
            butRelays.Text = Lang.lgRelays;
            butSwitches.Text = Lang.lgSwitches;
            butPrimed.Text = Lang.lgPrimedStart;
            butCalibrate.Text = Lang.lgCalibrate;
            butNetwork.Text = Lang.lgBoards;
            butConfig.Text = Lang.lgConfig;
            butPins.Text = Lang.lgPins;
            butRelayPins.Text = Lang.lgRelayPins;
            butValves.Text = Lang.lgValves;
            butUpdateModules.Text = Lang.lgSend;
            butDisplay.Text = Lang.lgOptions;
            butComm.Text = Lang.lgCommMenu;
            butLanguage.Text = Lang.lgLanguage;
            butColor.Text = Lang.lgColor;
            btnPressure.Text = Lang.lgPressure;
            butFolders.Text = Lang.lgFolders;
        }

        private sealed class RedrawScope : IDisposable
        {
            private readonly Control _control;

            public RedrawScope(Control control)
            {
                _control = control;
                if (control.IsHandleCreated)
                    SendMessage(control.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            }

            public void Dispose()
            {
                if (_control != null && _control.IsHandleCreated)
                {
                    SendMessage(_control.Handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                    _control.Refresh();
                }
            }
        }
    }
}