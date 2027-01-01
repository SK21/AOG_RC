using RateController.Classes;
using RateController.Language;
using RateController.Menu;
using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RateController.Forms
{
    /// <summary>What Core and the floating displays need from the main form, whichever one the mode starts:
    /// frmMain (RC boards mode) or frmIsobusMain (ISOBUS mode, RC_Isobus_Mode_Design.md § 12a 4b). Also what both
    /// forms do the same way: the border, a second copy showing this one, and the board setup prompts.</summary>
    public class frmMainBase : Form
    {
        /// <summary>The small restore window shown while the main form is minimized.</summary>
        public RCRestore MainMini;

        private int cSetupTick = 0;
        private bool cSetupPromptOpen = false;

        /// <summary>Raised when the main form is minimized; the floating displays follow it.</summary>
        public event EventHandler Minimize;

        protected void OnMinimize()
        {
            Minimize?.Invoke(this, EventArgs.Empty);
        }

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        protected static bool IsTabletPC() => GetSystemMetrics(86) != 0; // SM_TABLETPC

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            // Define the border color and thickness
            Color borderColor = Properties.Settings.Default.DisplayForeColour;
            // a wider pen is centred on the edge pixels, so half of it is cut off on the top
            // and left but not on the right and bottom - 1 keeps all four sides the same
            int borderWidth = 1;

            // Draw the border
            using (Pen pen = new Pen(borderColor, borderWidth))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, this.ClientSize.Width - 1, this.ClientSize.Height - 1);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (Program.WM_SHOWINSTANCE != 0 && m.Msg == Program.WM_SHOWINSTANCE)
            {
                // a second copy was started; show this one instead
                if (WindowState == FormWindowState.Minimized)
                {
                    if (MainMini != null)
                    {
                        Core.SetMainDisplay(true);
                    }
                    else
                    {
                        WindowState = FormWindowState.Normal;
                    }
                }
                Activate();
            }
            base.WndProc(ref m);
        }

        /// <summary>The board prompts (new board setup, other network, old firmware, firmware and mode), every second call: call it
        /// from a 500 ms timer.</summary>
        protected void CheckBoards()
        {
            if (++cSetupTick >= 2)
            {
                cSetupTick = 0;
                CheckNewBoardSetup();
                CheckBoardNetworks();
                CheckOldFirmware();
                CheckFirmwareMode();
            }
        }

        // a board with ISOBUS firmware while ISOBUS mode is off, or the other way around: it looks connected but
        // nothing works. Stays open until the user presses OK. Only a notice, nothing is changed or blocked.
        private void CheckFirmwareMode()
        {
            if (!cSetupPromptOpen && !Application.OpenForms.OfType<frmFirmwareUpdate>().Any())
            {
                PGNs.BoardInfo Brd = Core.MismatchedBoard();
                frmMenu Menu = Application.OpenForms.OfType<frmMenu>().FirstOrDefault();

                // with unsaved module page edits it is shown once they are saved or cancelled
                if (Brd != null && (Menu == null || !Menu.AnyPageEdited()))
                {
                    cSetupPromptOpen = true;
                    try
                    {
                        Core.MismatchTold(Brd.MAC);
                        string Msg = string.Format(Brd.IsIsobus ? Lang.lgModeNeedsIsobus : Lang.lgModeNeedsNormal, Brd.ID);
                        Props.WriteActivityLog(Msg.Replace("\r\n", " ").Replace("\n", " "));
                        using (var Hlp = new frmMsgBox(Msg.Replace("\r\n", "\n"), "Boards", false, false))
                        {
                            Hlp.TopMost = true;
                            Hlp.ShowDialog();
                        }
                    }
                    catch (Exception ex)
                    {
                        Props.WriteErrorLog("frmMain/CheckFirmwareMode: " + ex.Message);
                    }
                    finally
                    {
                        cSetupPromptOpen = false;
                    }
                }
            }
        }

        // one install, one board with firmware too old for this app: offer the update instead of
        // leaving it to the Boards page. The board comes back as a new board (the old firmware's
        // update clears its settings) and CheckNewBoardSetup sets it up. Once per module per session.
        private void CheckOldFirmware()
        {
            if (!cSetupPromptOpen)
            {
                int ID = Core.OldBoardToUpdate(out bool CanUpdate);
                frmMenu Menu = Application.OpenForms.OfType<frmMenu>().FirstOrDefault();

                // with unsaved module page edits it is asked once they are saved or cancelled
                if (ID >= 0 && (Menu == null || !Menu.AnyPageEdited()))
                {
                    cSetupPromptOpen = true;
                    try
                    {
                        Core.OldFirmwareAsked(ID);      // whatever the answer
                        if (!CanUpdate)
                        {
                            // an ESP32 on another WiFi network comes back on its own hotspot
                            // (192.168.225.1), out of the app's sight. Heard on Ethernet or with
                            // this PC on its hotspot, the new board prompt follows the update.
                            bool Esp = Core.ModulesStatus.OldFirmwareType(ID) == ModuleTypes.ESP_Rate;
                            bool EspWifi = Esp && !Core.ModulesStatus.OldFirmwareOnEthernet(ID)
                                && !Core.ModulesBoardID.RejectedOnOwnHotspot(ID);
                            string Msg = EspWifi ? Lang.lgOldFwEspWifi : Esp ? Lang.lgOldFwEsp : Lang.lgOldFwManual;
                            Props.ShowMessage(string.Format(Msg, ID), "Boards", 30000);
                        }
                        else if (AskYesNo(string.Format(Lang.lgOldFwUpdate, ID)))
                        {
                            using (var frm = new frmFirmwareUpdate(0, ID))
                            {
                                frm.ShowDialog(this);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Props.WriteErrorLog("frmMain/CheckOldFirmware: " + ex.Message);
                    }
                    finally
                    {
                        cSetupPromptOpen = false;
                    }
                }
            }
        }

        // a board with a module on a network this PC can't reach (Core.BoardToMoveNetwork): ask
        // to move it, so the user needn't find it on the Boards page. Once per board per session.
        private void CheckBoardNetworks()
        {
            if (!cSetupPromptOpen)
            {
                PGNs.BoardInfo Brd = Core.BoardToMoveNetwork();
                frmMenu Menu = Application.OpenForms.OfType<frmMenu>().FirstOrDefault();

                // with unsaved module page edits it is asked once they are saved or cancelled
                if (Brd != null && (Menu == null || !Menu.AnyPageEdited()))
                {
                    cSetupPromptOpen = true;
                    try
                    {
                        Core.MoveNetworkAsked(Brd.MAC);     // whatever the answer
                        if (AskYesNo(string.Format(Lang.lgMoveModuleNetwork, Brd.ID, Brd.Text, Brd.Network, Core.UDPmodules.SubNet)))
                        {
                            Core.MoveBoardNetwork(Brd);
                            Props.ShowMessage(string.Format(Lang.lgNetworkMoveSent, Brd.ID, Core.UDPmodules.SubNet), "Boards", 15000);
                        }
                    }
                    catch (Exception ex)
                    {
                        Props.WriteErrorLog("frmMain/CheckBoardNetworks: " + ex.Message);
                    }
                    finally
                    {
                        cSetupPromptOpen = false;
                    }
                }
            }
        }

        // one install, one board: a single yes/no instead of the Boards page
        // (design New_Board_Setup_Prompt.md). Checked every 1 s; the menu may be closed.
        private void CheckNewBoardSetup()
        {
            if (cSetupPromptOpen) return;
            if (Application.OpenForms.OfType<frmFirmwareUpdate>().Any()) return;   // asked once the update page closes
            PGNs.BoardInfo Brd = Core.NewBoardToSetUp();
            if (Brd == null) return;

            frmMenu Menu = Application.OpenForms.OfType<frmMenu>().FirstOrDefault();
            if (Menu != null && Menu.AnyPageEdited()) return;   // asked again once saved or cancelled

            cSetupPromptOpen = true;
            try
            {
                Core.NewBoardSetupAsked(Brd.MAC);   // asked once per session, whatever the answer
                if (AskYesNo(string.Format(Lang.lgNewBoardSetup, Brd.Text, 0)))
                {
                    // a board on its Ethernet address on another network is moved to the app's
                    // network; asked only when this PC also has an adapter on the board's network,
                    // otherwise the board would be out of reach (New_Board_Any_Network.md)
                    bool move = Brd.OtherNetwork
                        && (!Brd.CanStayOnNetwork
                        || AskYesNo(string.Format(Lang.lgMoveBoardNetwork, Core.UDPmodules.SubNet, Brd.Network)));
                    Core.SetUpNewBoard(Brd, Menu, move);
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMain/CheckNewBoardSetup: " + ex.Message);
            }
            finally
            {
                cSetupPromptOpen = false;
            }
        }

        private static bool AskYesNo(string Message)
        {
            using (var Hlp = new frmMsgBox(Message, "Boards", true))
            {
                Hlp.TopMost = true;
                Hlp.ShowDialog();
                return Hlp.Result;
            }
        }
    }
}
