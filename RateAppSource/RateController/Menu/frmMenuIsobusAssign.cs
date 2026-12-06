using AgOpenGPS;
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
        private bool cRefreshing;       // the list is being rebuilt: its selection events aren't the operator's
        private frmMenu MainMenu;
        private readonly Dictionary<string, int> Pending = new Dictionary<string, int>();     // output key → product, -1 = unassign
        private readonly Dictionary<string, int> PendingShare = new Dictionary<string, int>();    // output key → share %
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
                    lbMessage.Text = Row.Label + " to " + GroupText(cbProduct.SelectedIndex) + ".\nPress Save to confirm.";
                    SetEdited(true);
                }
            }
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            Pending.Clear();
            PendingShare.Clear();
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
                lbMessage.Text = GroupText(Row.Product) + " checked.\nPress Save to confirm.\nVR stays off until turned on.";
                SetEdited(true);
            }
        }

        // Switch tank (Products_Sections_Modules_Design.md § 3): staged like any share change, 100% to the group's next
        // output and 0% to the others; Save sends them, decreases first, so a moment can be short but never double
        private void btnSwitchTank_Click(object sender, EventArgs e)
        {
            var Row = SelectedRow();
            if (Row != null && Products != null && Row.Product >= 0)
            {
                var Shares = Products.SwitchTankShares(Row.Product, out string Next);
                if (Shares.Count > 0)
                {
                    foreach (var S in Shares)
                    {
                        int Now = Rows.FirstOrDefault(R => R.Key == S.Key)?.Share ?? -1;
                        if (S.Value == Now) PendingShare.Remove(S.Key);
                        else PendingShare[S.Key] = S.Value;
                    }
                    string Label(string Key) => Rows.FirstOrDefault(R => R.Key == Key)?.Label ?? Key;
                    lbMessage.Text = "Switch tank: " + Label(Next) + " 100%, "
                        + string.Join(", ", Shares.Where(S => S.Key != Next).Select(S => Label(S.Key))) + " 0%.\nPress Save to confirm.";
                    SetEdited(true);
                }
            }
        }

        private void btnOK_Click(object sender, EventArgs e)
        {
            try
            {
                List<string> Refused = new List<string>();

                // shares (Products_Sections_Modules_Design.md § 6): every product this Save touches, as it will be after
                // it, before anything is sent; one wrong product sends nothing and keeps the staged changes
                List<string> ShareErrors = new List<string>();
                List<string> Arrangements = new List<string>();     // side by side / same strip, confirmed after Save
                var Separate = new List<(int Product, List<string> Keys)>();   // said to be on separate booms, kept after Save
                if (Products != null)
                {
                    HashSet<int> Touched = new HashSet<int>();
                    foreach (var P in Pending)
                    {
                        if (P.Value >= 0) Touched.Add(P.Value);
                        var Row = Rows.FirstOrDefault(R => R.Key == P.Key);
                        if (Row != null && Row.Product >= 0) Touched.Add(Row.Product);
                    }
                    foreach (var S in PendingShare)
                    {
                        int Product = ProductAfterSave(S.Key);
                        if (Product >= 0) Touched.Add(Product);
                    }
                    foreach (int Product in Touched.OrderBy(T => T))
                    {
                        string Why = Products.CheckShares(Product, Pending, PendingShare, out string Arrangement, out string Question,
                            out List<string> SeparateKeys);
                        if (Why == "" && Question != "")
                        {
                            // the operator's call (separate booms, or an odd total): Cancel keeps the staged changes
                            var Ask = new frmMsgBox(Question, "Shares");     // full size: the question is 6-7 lines
                            Ask.TopMost = true;
                            Ask.ShowDialog();
                            bool Go = Ask.Result;
                            Ask.Close();
                            if (!Go) Why = GroupText(Product) + ": shares not confirmed.";
                            else if (SeparateKeys.Count > 0) Separate.Add((Product, SeparateKeys));
                        }
                        if (Why != "") ShareErrors.Add(Why);
                        if (Arrangement != "") Arrangements.Add(Arrangement);
                    }
                }

                if (ShareErrors.Count > 0)
                {
                    lbMessage.Text = string.Join("\n", ShareErrors) + "\nNothing saved.";
                }
                else if (Products != null)
                {
                    foreach (var P in Pending)
                    {
                        var Row = Rows.FirstOrDefault(R => R.Key == P.Key);
                        string Label = Row != null ? Row.Label : P.Key;
                        string Why = "";
                        if (P.Value >= 0)
                        {
                            Why = Products.Assign(P.Key, P.Value, PendingShare.TryGetValue(P.Key, out int AssignShare) ? AssignShare : -1);
                        }
                        else if (Row != null && !Row.Connected)
                        {
                            // forgetting an output whose module is away frees its product: confirm
                            var Hlp = new frmMsgBox("Forget " + Label + "? " + GroupText(Row.Product)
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

                    // share changes of outputs that stay on their product: decreases first, so a moment can be short
                    // but never double
                    foreach (var S in PendingShare.Where(S => !Pending.ContainsKey(S.Key))
                        .OrderBy(S => S.Value - (Rows.FirstOrDefault(R => R.Key == S.Key)?.Share ?? 100)))
                    {
                        Products.SetShare(S.Key, S.Value);
                    }

                    foreach (int Product in PendingChecked) Products.Checked(Product);

                    // last: Assign and SetShare forget an answer for outputs they change
                    foreach (var S in Separate) Products.KeepSeparate(S.Product, S.Keys);
                }

                if (ShareErrors.Count == 0)
                {
                    Pending.Clear();
                    PendingShare.Clear();
                    PendingChecked.Clear();
                    SetEdited(false);
                    lbMessage.Text = Refused.Count > 0 ? string.Join("\n", Refused) : "Saved.\n" + string.Join("\n", Arrangements);
                    RefreshList();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuIsobusAssign/btnOK_Click: " + ex.Message);
            }
        }

        // Share: the output's % of its product's rate (Products_Sections_Modules_Design.md § 3), entered on the keypad and
        // staged on OK; allowed while its module is working. Save checks the product's shares (§ 6). Opened on a click,
        // not on focus: with the buttons disabled, focus falls through to the box and would open the keypad by itself.
        private void tbShare_Click(object sender, EventArgs e)
        {
            var Row = SelectedRow();
            if (Row != null && Row.Connected && ProductAfterSave(Row.Key) >= 0)
            {
                int.TryParse(tbShare.Text, out int Current);
                using (var form = new FormNumeric(0, 100, Current))
                {
                    if (form.ShowDialog() == DialogResult.OK)
                    {
                        int Share = (int)Math.Round(Math.Max(0, Math.Min(100, form.ReturnValue)));
                        tbShare.Text = Share.ToString();
                        PendingShare[Row.Key] = Share;
                        lbMessage.Text = Row.Label + ": " + Share.ToString() + "%. Press Save to confirm.\n" + ShareRules;
                        SetEdited(true);
                    }
                }
            }
            lvOutputs.Focus();      // so the next touch opens the keypad again
        }

        // the share rules, one per line (§ 6, § 7.2)
        private const string ShareRules = "Side by side: every share 100%.\nSame strip: shares add up to 100%.\n"
            + "Below 100%: motor or close-type valve only.";

        // the product an output will be on after Save, -1 = none
        private int ProductAfterSave(string Key)
        {
            var Row = Rows.FirstOrDefault(R => R.Key == Key);
            return Pending.TryGetValue(Key, out int P) ? P : (Row != null ? Row.Product : -1);
        }

        // the share an output will have after Save, -1 = not known
        private int ShareAfterSave(clsIsobusProducts.AssignRow Row)
        {
            int Result = Row.Share;
            if (PendingShare.TryGetValue(Row.Key, out int S)) Result = S;
            else if (Pending.TryGetValue(Row.Key, out int P) && P != Row.Product) Result = P >= 0 ? 100 : -1;
            return Result;
        }

        private void btnUnassign_Click(object sender, EventArgs e)
        {
            var Row = SelectedRow();
            if (Row != null)
            {
                Pending[Row.Key] = -1;
                lbMessage.Text = Row.Label + " unassigned.\nPress Save to confirm.";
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
                int Share = ShareAfterSave(Row);
                tbShare.Text = (Share >= 0 && Share <= 100 ? Share : 100).ToString();

                // only on the operator's own selection, not the list's refresh (it would replace "Saved.")
                if (!cRefreshing)
                {
                    if (Row.Note != "")
                    {
                        lbMessage.Text = Row.Note + ".\n" + (Row.State == "Disabled on VT" ? "Disabled on its VT." : "Refused or not replying.")
                            + "\nThe other modules don't take its share.";
                    }
                    else if (Row.State == "Check shares" && Products != null && Row.Product >= 0)
                    {
                        var None = new Dictionary<string, int>();
                        Products.CheckShares(Row.Product, None, None, out _, out string Question, out _);
                        int Choices = Question.IndexOf("\n\nOK:");      // the question's OK / Cancel lines don't apply here
                        lbMessage.Text = (Choices >= 0 ? Question.Substring(0, Choices) : Question) + "\nSet the shares and press Save.";
                    }
                    else if (Row.State == "Disabled on VT")
                    {
                        lbMessage.Text = Row.Label + ": disabled on its VT.\nIt applies nothing until enabled there.";
                    }
                    else if (Row.Connected && Product >= 0 && !ShareOpen(Row, Product))
                    {
                        lbMessage.Text = "Only output on " + GroupText(Product) + ": 100%.\n"
                            + "A share needs two outputs of one rate type in a group.";
                    }
                }
            }
            lbOutput.Text = Row != null ? Row.Label : "Select a module output";
            SetActionButtons();
        }

        // a share can be entered: the output's product will have two or more outputs, or the output's share isn't 100
        // (left over after the other output was taken off, so it can be put back to 100)
        private bool ShareOpen(clsIsobusProducts.AssignRow Row, int Product)
        {
            return Rows.Count(R => ProductAfterSave(R.Key) == Product) >= 2 || ShareAfterSave(Row) != 100;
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
            for (int i = 0; i < RateProducts; i++) cbProduct.Items.Add(GroupText(i));     // fixed names: the module outputs' names are in the list
            cbProduct.SelectedIndex = Product >= 0 && Product < RateProducts ? Product : 0;

            if (!cEdited) Rows = Products != null ? Products.Rows() : new List<clsIsobusProducts.AssignRow>();

            cRefreshing = true;
            lvOutputs.BeginUpdate();
            lvOutputs.Items.Clear();
            foreach (var R in Rows)
            {
                var Item = new ListViewItem(R.Label);
                string ShownProduct = ProductText(R.Product);
                string State = R.State;
                int Share = ShareAfterSave(R);
                string ShownShare = Share >= 0 && ProductAfterSave(R.Key) >= 0 ? Share.ToString() + "%" : "";
                if (Pending.TryGetValue(R.Key, out int P))
                {
                    ShownProduct = "→ " + ProductText(P);
                    State = "Pending";
                }
                if (PendingShare.ContainsKey(R.Key))
                {
                    ShownShare = "→ " + ShownShare;
                    State = "Pending";
                }
                else if (R.Product >= 0 && PendingChecked.Contains(R.Product))
                {
                    State = "Pending: checked";
                }
                Item.SubItems.Add(ShownProduct);
                Item.SubItems.Add(ShownShare);
                Item.SubItems.Add(State);
                if (!R.Connected) Item.ForeColor = Color.Gray;
                if (State.StartsWith("Changed") || State == "Not in use" || State == "Disabled on VT" || State == "Check shares") Item.ForeColor = Color.OrangeRed;
                if (State.StartsWith("Pending")) Item.ForeColor = Color.DodgerBlue;
                Item.Tag = R;
                lvOutputs.Items.Add(Item);
                if (R.Key == Selected) Item.Selected = true;
            }
            lvOutputs.EndUpdate();
            cRefreshing = false;

            if (Rows.Count == 0)
            {
                if (Products == null)
                {
                    lbMessage.Text = "Task controller not running.";
                }
                else if (Core.TCrate != null && Core.TCrate.NoImplementList)
                {
                    lbMessage.Text = "AOG-TaskController sends no module list (older version).\nProducts are matched to module outputs by type.";
                }
                else
                {
                    lbMessage.Text = "No module connected.";
                }
            }
            SetActionButtons();
        }

        private static string ProductText(int Product)
        {
            return Product >= 0 ? GroupText(Product) : "None";
        }

        // RC's rate slots on this page: "Product Group n" (the board's VT has products; design § 1)
        private static string GroupText(int Product)
        {
            return "Product Group " + (Product + 1).ToString();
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
            tbShare.Enabled = Row != null && Row.Connected && Product >= 0 && ShareOpen(Row, Product);     // also while working (§ 3)

            // Switch tank: the group as saved can switch (same strip, all connected) and no output is moving on or off it
            btnSwitchTank.Enabled = Row != null && Row.Product >= 0 && Product == Row.Product && Products != null
                && Products.CanSwitchTank(Row.Product)
                && !Pending.Any(Mv => Mv.Value == Row.Product || Rows.Any(R => R.Key == Mv.Key && R.Product == Row.Product));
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
                    || R.State != Rows[i].State || R.Connected != Rows[i].Connected || R.Label != Rows[i].Label
                    || R.Share != Rows[i].Share || R.Note != Rows[i].Note).Any();
                if (Changed) RefreshList();
            }
        }
    }
}
