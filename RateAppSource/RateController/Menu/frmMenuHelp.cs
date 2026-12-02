using RateController.Classes;
using RateController.Forms;
using RateController.Language;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace RateController.Menu
{
    public partial class frmMenuHelp : Form
    {
        private string AppURL = "https://github.com/SK21/AOG_RC";
        private int cModuleID;
        private bool FreezeUpdate;
        private frmMenu MainMenu;
        private string PCBsetupURL = "https://github.com/SK21/PCBsetup";
        private string PCBsURL = "https://github.com/AgOpenGPS-Official/Rate_Control";

        public frmMenuHelp(frmMenu menu)
        {
            InitializeComponent();
            MainMenu = menu;
            this.Tag = false;
        }

        private void AppLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            try
            {
                VisitLink(AppURL);
                AppLink.LinkVisited = true;
            }
            catch (Exception ex)
            {
                Props.ShowMessage(ex.Message, "Help", 15000, true);
            }
        }

        private void btnLeft_Click(object sender, EventArgs e)
        {
            if (cModuleID > 0)
            {
                cModuleID--;
                UpdateForm();
            }
        }

        private void btnRight_Click(object sender, EventArgs e)
        {
            if (cModuleID < Props.MaxModules - 1)
            {
                cModuleID++;
                UpdateForm();
            }
        }

        private void btnStart_Click(object sender, EventArgs e)
        {
            if (FreezeUpdate)
            {
                FreezeUpdate = false;
                btnStart.Image = Properties.Resources.Pause;
            }
            else
            {
                FreezeUpdate = true;
                btnStart.Image = Properties.Resources.Start;
            }
        }

        private void butActivity_Click(object sender, EventArgs e)
        {
            if (!Props.ShowFile("Activity Log.txt"))
            {
                Props.ShowMessage("File not found.");
            }
        }

        private void butErrors_Click(object sender, EventArgs e)
        {
            if (!Props.ShowFile("Error Log.txt"))
            {
                Props.ShowMessage("File not found.");
            }
        }

        private void butGraph_Click(object sender, EventArgs e)
        {
            Form fs = Props.IsFormOpen("frmMenuRateGraph");

            if (fs == null)
            {
                Form frm = new frmMenuRateGraph();
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butNet_Click(object sender, EventArgs e)
        {
            // the PGN Log window (every link, with filters), PGN_Log_Design.md
            Form fs = Props.IsFormOpen("frmMenuPgnLog");

            if (fs == null)
            {
                Form frm = new frmMenuPgnLog();
                frm.Show();
            }
            else
            {
                fs.Focus();
            }
        }

        private void butVersion_Click(object sender, EventArgs e)
        {
            Form fs = Props.IsFormOpen("frmVersion");

            if (fs == null)
            {
                Form frm = new frmVersion();
                frm.Show();
            }
        }

        private void frmMenuEthernet_FormClosed(object sender, FormClosedEventArgs e)
        {
            Props.SaveFormLocation(this);
            timer1.Enabled = false;
        }

        private void frmMenuEthernet_Load(object sender, EventArgs e)
        {
            SubMenuLayout.SetFormLayout(this, MainMenu, null);
            MainMenu.StyleControls(this);
            SetLanguage();
            MainMenu.MenuMoved += MainMenu_MenuMoved;
            this.BackColor = Properties.Settings.Default.MainBackColour;
            PositionForm();
            butGraph.Visible = !Props.IsobusMode;   // ISOBUS mode: no rate graph, the implement controls the rate (§ 5)
            timer1.Enabled = true;
            lbIP.Text = Core.UDPmodules.SubNet;
            lbAppVersion.Text = Props.AppVersion();
            lbDate.Text = Props.VersionDate();

            lbModID.Font = new System.Drawing.Font("Tahoma", 14, System.Drawing.FontStyle.Bold);
            lbInoID.Font = new System.Drawing.Font("Tahoma", 14, System.Drawing.FontStyle.Bold);
            lbTime.Font = new System.Drawing.Font("Tahoma", 14, System.Drawing.FontStyle.Bold);
            lbIP.Font = new System.Drawing.Font("Tahoma", 14, System.Drawing.FontStyle.Bold);
            lbAppVersion.Font = new System.Drawing.Font("Tahoma", 14, System.Drawing.FontStyle.Bold);
            lbDate.Font = new System.Drawing.Font("Tahoma", 14, System.Drawing.FontStyle.Bold);
            lbFile.Font = new System.Drawing.Font("Tahoma", 14, System.Drawing.FontStyle.Bold);
            lbLon.Font = new System.Drawing.Font("Tahoma", 14, System.Drawing.FontStyle.Bold);
            lbLat.Font = new System.Drawing.Font("Tahoma", 14, System.Drawing.FontStyle.Bold);
            ModuleIndicator.BackColor = this.BackColor;
            cModuleID = Core.ModulesStatus.ConnectedModuleOr(Core.Products.Item(Props.CurrentProduct).ModuleID);

            // reflect persisted state; setting Checked fires CheckedChanged, which syncs PidLogger
            ckPidLog.Checked = Props.LogPID;
        }

        private void MainMenu_MenuMoved(object sender, EventArgs e)
        {
            PositionForm();
        }

        private void PCBsetupLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            try
            {
                VisitLink(PCBsetupURL);
                PCBsetupLink.LinkVisited = true;
            }
            catch (Exception ex)
            {
                Props.ShowMessage(ex.Message, "Help", 15000, true);
            }
        }

        private void PCBsLink_Clicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            try
            {
                VisitLink(PCBsURL);
                PCBsLink.LinkVisited = true;
            }
            catch (Exception ex)
            {
                Props.ShowMessage(ex.Message, "Help", 15000, true);
            }
        }

        private void PositionForm()
        {
            this.Top = MainMenu.Top + SubMenuLayout.TopOffset;
            this.Left = MainMenu.Left + SubMenuLayout.LeftOffset;
        }

        private void SetLanguage()
        {
            butNet.Text = Lang.lgPgnLog;
            butActivity.Text = Lang.lgActivity;
            butErrors.Text = Lang.lgErrors;
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            UpdateForm();
        }

        private void UpdateForm()
        {
            lbModID.Text = cModuleID.ToString();
            if (!Core.ModulesStatus.Connected(cModuleID))
            {
                lbInoID.Text = "--";
                lbTime.Text = "--";
            }
            else
            {
                lbInoID.Text = Core.ModulesBoardID.ModuleVersion(cModuleID);
                lbTime.Text = (Core.ModulesStatus.ElapsedTime(cModuleID) / 1000.0).ToString("N3");
            }

            if (!FreezeUpdate)
            {
                tbEthernet.Text = RecentPgns();
                // the start of the last line: newest line in view, scrolled fully left
                tbEthernet.Select(tbEthernet.GetFirstCharIndexFromLine(Math.Max(0, tbEthernet.Lines.Length - 1)), 0);
                tbEthernet.ScrollToCaret();
            }

            lbIP.Text = Core.UDPmodules.SubNet;
            lbFile.Text = Path.GetFileNameWithoutExtension(Props.CurrentFile);

            if (Core.SwitchBox.RealConnected())
            {
                ModuleIndicator.Image = Properties.Resources.On;
            }
            else
            {
                ModuleIndicator.Image = Properties.Resources.Off;
            }

            lbLon.Text = Core.GPS.Longitude.ToString("N7");
            lbLat.Text = Core.GPS.Latitude.ToString("N7");
        }

        // the last lines of the PGN log, every link but AgIO, unfiltered (the PGN Log window has the filters)
        private string RecentPgns()
        {
            const int MaxLines = 200;
            List<clsPgnLog.Entry> Entries = Core.PgnLog.Snapshot();
            List<string> Lines = new List<string>();
            for (int i = Entries.Count - 1; i >= 0 && Lines.Count < MaxLines; i--)
            {
                if (Entries[i].Link != PgnLink.AOG) Lines.Add(clsPgnLog.Line(Entries[i]));
            }
            Lines.Reverse();
            return string.Join(Environment.NewLine, Lines);
        }

        private void VisitLink(string Link)
        {
            System.Diagnostics.Process.Start(Link);
        }

        private void btnUserManual_Click(object sender, EventArgs e)
        {
            if (!Props.ShowFile("RateController User Manual.pdf", AppDomain.CurrentDomain.BaseDirectory))
            {
                Props.ShowMessage("File not found.");
            }
        }

        private void btnResetLogs_Click(object sender, EventArgs e)
        {
            var Hlp = new frmMsgBox("Reset log files?", "Help", true);
            Hlp.ShowDialog();
            bool Result = Hlp.Result;
            Hlp.Close();
            if (Result)
            {
                Props.DeleteLogs();
                Core.PgnLog.DeleteFile();
            }
        }

        private void ckPidLog_CheckedChanged(object sender, EventArgs e)
        {
            // Props.LogPID sets command bit 5 in PGN 32500, telling the module to send PGN 32402.
            Props.LogPID = ckPidLog.Checked;
            if (ckPidLog.Checked)
            {
                Core.PidLogger.Start();
            }
            else
            {
                Core.PidLogger.Stop();
            }
        }
    }
}