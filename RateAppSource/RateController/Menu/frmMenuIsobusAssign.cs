using RateController.Classes;
using RateController.Classes.Isobus;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RateController.Menu
{
    // ISOBUS mode, Products > Assign (RC_Isobus_Mode_Design.md § 12a 4d): every module output with its product and
    // state. Assign / Unassign / Checked stage the operator's choice; Save confirms it (0xF7 to AOG-TC, which holds
    // the assignments), Cancel drops it. A product whose module came back changed (§ 10 e) is cleared by Checked.
    public partial class frmMenuIsobusAssign : Form
    {
        private const int RateProducts = 5;
        private bool cEdited;
        private frmMenu MainMenu;
        private readonly Dictionary<string, int> Pending = new Dictionary<string, int>();     // output key → product, -1 = unassign
        private readonly HashSet<int> PendingChecked = new HashSet<int>();
        private List<clsIsobusProducts.AssignRow> Rows = new List<clsIsobusProducts.AssignRow>();

        public frmMenuIsobusAssign(frmMenu menu)
        {
            InitializeComponent();
            MainMenu = menu;
            this.Tag = false;
        }

        private clsIsobusProducts Products
        { get { return Core.TCrate?.IsobusProducts; } }

        private void btnAssign_Click(object sender, EventArgs e)
        {
            var Row = SelectedRow();
            if (Row != null && Products != null && cbProduct.SelectedIndex >= 0)
            {
                string Why = Products.CanAssign(Row.Key, cbProduct.SelectedIndex);
                if (Why != "")
                {
                    lbMessage.Text = Why;
                }
                else
                {
                    Pending[Row.Key] = cbProduct.SelectedIndex;
                    lbMessage.Text = Row.Label + " to product " + (cbProduct.SelectedIndex + 1).ToString() + ": press Save to confirm.";
                    SetEdited(true);
                }
            }
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            Pending.Clear();
            PendingChecked.Clear();
            SetEdited(false);
            lbMessage.Text = "";
            RefreshList();
        }

        private void btnChecked_Click(object sender, EventArgs e)
        {
            var Row = SelectedRow();
            if (Row != null && Row.Product >= 0)
            {
                PendingChecked.Add(Row.Product);
                lbMessage.Text = "Product " + (Row.Product + 1).ToString() + " checked: press Save to confirm. VR stays off until turned on.";
                SetEdited(true);
            }
        }

        private void btnOK_Click(object sender, EventArgs e)
        {
            try
            {
                List<string> Refused = new List<string>();
                if (Products != null)
                {
                    foreach (var P in Pending)
                    {
                        var Row = Rows.FirstOrDefault(R => R.Key == P.Key);
                        string Label = Row != null ? Row.Label : P.Key;
                        string Why = "";
                        if (P.Value >= 0)
                        {
                            Why = Products.Assign(P.Key, P.Value);
                        }
                        else if (Row != null && !Row.Connected)
                        {
                            // forgetting an output whose module is away frees its product: confirm
                            var Hlp = new frmMsgBox("Forget " + Label + "? Product " + (Row.Product + 1).ToString()
                                + " is then free for another module, with its settings and job data.", "Unassign", true);
                            Hlp.TopMost = true;
                            Hlp.ShowDialog();
                            bool Go = Hlp.Result;
                            Hlp.Close();
                            if (Go) Why = Products.Unassign(P.Key);
                            else Why = "kept";
                        }
                        else
                        {
                            Why = Products.Unassign(P.Key);
                        }
                        if (Why != "") Refused.Add(Label + ": " + Why);
                    }

                    foreach (int Product in PendingChecked) Products.Checked(Product);
                }

                Pending.Clear();
                PendingChecked.Clear();
                SetEdited(false);
                lbMessage.Text = Refused.Count > 0 ? string.Join("\n", Refused) : "Saved.";
                RefreshList();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuIsobusAssign/btnOK_Click: " + ex.Message);
            }
        }

        private void btnUnassign_Click(object sender, EventArgs e)
        {
            var Row = SelectedRow();
            if (Row != null)
            {
                Pending[Row.Key] = -1;
                lbMessage.Text = Row.Label + " unassigned: press Save to confirm.";
                SetEdited(true);
            }
        }

        private void frmMenuIsobusAssign_FormClosed(object sender, FormClosedEventArgs e)
        {
            timer1.Enabled = false;
            MainMenu.MenuMoved -= MainMenu_MenuMoved;
        }

        private void frmMenuIsobusAssign_FormClosing(object sender, FormClosingEventArgs e)
        {
            timer1.Enabled = false;
        }

        private void frmMenuIsobusAssign_Load(object sender, EventArgs e)
        {
            MainMenu.MenuMoved += MainMenu_MenuMoved;
            SubMenuLayout.SetFormLayout(this, MainMenu, btnOK);
            btnCancel.Left = btnOK.Left - SubMenuLayout.ButtonSpacing;
            btnCancel.Top = btnOK.Top;
            MainMenu.StyleControls(this);
            lvOutputs.BackColor = Properties.Settings.Default.MainBackColour;
            lvOutputs.ForeColor = Properties.Settings.Default.MainForeColour;
            lbMessage.Font = new Font(lbMessage.Font.FontFamily, 11.25F);
            PositionForm();
            RefreshList();
            timer1.Enabled = true;
        }

        private void lvOutputs_SelectedIndexChanged(object sender, EventArgs e)
        {
            var Row = SelectedRow();
            if (Row != null)
            {
                int Product = Pending.TryGetValue(Row.Key, out int P) ? P : Row.Product;
                if (Product >= 0) cbProduct.SelectedIndex = Product;
            }
            SetActionButtons();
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

        // the list, with staged choices shown as pending; Rows are re-read only when nothing is staged
        private void RefreshList()
        {
            string Selected = SelectedRow()?.Key;
            int Product = cbProduct.SelectedIndex;

            cbProduct.Items.Clear();
            for (int i = 0; i < RateProducts; i++) cbProduct.Items.Add((i + 1).ToString() + ". " + Core.Products.Item(i).ProductName);
            cbProduct.SelectedIndex = Product >= 0 && Product < RateProducts ? Product : 0;

            if (!cEdited) Rows = Products != null ? Products.Rows() : new List<clsIsobusProducts.AssignRow>();

            lvOutputs.BeginUpdate();
            lvOutputs.Items.Clear();
            foreach (var R in Rows)
            {
                var Item = new ListViewItem(R.Label);
                string ShownProduct = ProductText(R.Product);
                string State = R.State;
                if (Pending.TryGetValue(R.Key, out int P))
                {
                    ShownProduct = "→ " + ProductText(P);
                    State = "Pending";
                }
                else if (R.Product >= 0 && PendingChecked.Contains(R.Product))
                {
                    State = "Pending: checked";
                }
                Item.SubItems.Add(ShownProduct);
                Item.SubItems.Add(State);
                if (!R.Connected) Item.ForeColor = Color.Gray;
                if (State.StartsWith("Changed")) Item.ForeColor = Color.OrangeRed;
                if (State.StartsWith("Pending")) Item.ForeColor = Color.DodgerBlue;
                Item.Tag = R;
                lvOutputs.Items.Add(Item);
                if (R.Key == Selected) Item.Selected = true;
            }
            lvOutputs.EndUpdate();

            if (Rows.Count == 0) lbMessage.Text = Products == null ? "Task controller not running." : "No module connected.";
            SetActionButtons();
        }

        private static string ProductText(int Product)
        {
            return Product >= 0 ? (Product + 1).ToString() + ". " + Core.Products.Item(Product).ProductName : "None";
        }

        private clsIsobusProducts.AssignRow SelectedRow()
        {
            return lvOutputs.SelectedItems.Count > 0 ? lvOutputs.SelectedItems[0].Tag as clsIsobusProducts.AssignRow : null;
        }

        private void SetActionButtons()
        {
            var Row = SelectedRow();
            int Product = Row == null ? -1 : (Pending.TryGetValue(Row.Key, out int P) ? P : Row.Product);
            btnAssign.Enabled = Row != null && Row.Connected && !Row.Locked;
            btnUnassign.Enabled = Row != null && !Row.Locked && (Product >= 0 || !Row.Connected);
            btnChecked.Enabled = Row != null && Row.Product >= 0 && Products != null && Products.Reconfigured(Row.Product)
                && !PendingChecked.Contains(Row.Product);
            cbProduct.Enabled = btnAssign.Enabled;
        }

        private void SetEdited(bool Edited)
        {
            cEdited = Edited;
            this.Tag = Edited;
            btnOK.Enabled = Edited;
            btnCancel.Enabled = Edited;
            RefreshList();
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            // keep the list current (0xF6 every 2 s) while nothing is staged, without losing the selection
            if (!cEdited && !cbProduct.DroppedDown)
            {
                List<clsIsobusProducts.AssignRow> Now = Products != null ? Products.Rows() : new List<clsIsobusProducts.AssignRow>();
                bool Changed = Now.Count != Rows.Count || Now.Where((R, i) => R.Key != Rows[i].Key || R.Product != Rows[i].Product
                    || R.State != Rows[i].State || R.Connected != Rows[i].Connected || R.Label != Rows[i].Label).Any();
                if (Changed) RefreshList();
            }
        }
    }
}
