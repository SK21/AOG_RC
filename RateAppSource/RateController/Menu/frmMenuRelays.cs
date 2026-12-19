using AgOpenGPS;
using RateController.Classes;
using RateController.Language;
using System;
using System.Data;
using System.Drawing;
using System.Windows.Forms;

namespace RateController.Menu
{
    public partial class frmMenuRelays : Form
    {
        // the inverted types are a base type with Invert ticked (Relay_Types_Simplification_Plan.md § 2)
        private const int InvertColumn = 3;

        private static readonly string[] RelayTypeDisplayOrder = new string[]
        {
            Lang.lgSection,
            Lang.lgFlowMaster,
            Lang.lgMaster,
            Lang.lgSlave,
            Lang.lgPower,
            Lang.lgSwitch,
            Lang.lgHydUp,
            Lang.lgHydDown,
            Lang.lgTramRight,
            Lang.lgTramLeft,
            Lang.lgGeoStop,
            Lang.lgNone
        };

        private bool cEdited;
        private bool Initializing = false;
        private frmMenu MainMenu;

        public frmMenuRelays(frmMenu menu)
        {
            Initializing = true;
            InitializeComponent();
            MainMenu = menu;
            this.Tag = false;
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            UpdateForm(true);
            SetButtons(false);
        }

        private void btnOK_Click(object sender, EventArgs e)
        {
            try
            {
                SaveData();
                Core.SendRelays();
                SetButtons(false);
                UpdateForm();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuRelays/btnOk_Click: " + ex.Message);
            }
        }

        private void btnRenumber_Click(object sender, EventArgs e)
        {
            try
            {
                string val = DGV.Rows[DGV.CurrentRow.Index].Cells[2].EditedFormattedValue.ToString();
                int.TryParse(val, out int tmp);

                RelayTypes Tp = Core.RelayObjects.Item(DGV.CurrentRow.Index, cbModules.SelectedIndex).Type;

                if (Tp == RelayTypes.Section || Tp == RelayTypes.Invert_Section
                    || ((Tp == RelayTypes.TramRight || Tp == RelayTypes.TramLeft) && tmp > 0))
                {
                    Core.RelayObjects.Renumber(DGV.CurrentRow.Index, cbModules.SelectedIndex, tmp - 1);
                    SetButtons(true);
                    UpdateForm();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmRelays/btnRenumber_Click: " + ex.Message);
            }
        }

        private void btnReset_Click(object sender, EventArgs e)
        {
            Core.RelayObjects.Reset();
            UpdateForm();
            Core.RelayObjects.Load();   // restore live objects so relays don't change until Save is pressed
            SetButtons(true);
        }

        private void cbModules_SelectedIndexChanged(object sender, EventArgs e)
        {
            UpdateForm();
        }

        private void DGV_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            try
            {
                double Temp;
                string val = DGV.Rows[e.RowIndex].Cells[e.ColumnIndex].EditedFormattedValue.ToString();
                switch (e.ColumnIndex)
                {
                    case 1:
                        // type, make combobox drop down
                        break;

                    case 2:
                        // either a section # (128) or a switch # (16)
                        int max = 128;
                        if (Core.RelayObjects.RelayTypeID(DGV.Rows[e.RowIndex].Cells[1].EditedFormattedValue.ToString()) == RelayTypes.Switch) max = 16;
                        double.TryParse(val, out Temp);
                        using (var form = new FormNumeric(0, max, Temp))
                        {
                            var result = form.ShowDialog();
                            if (result == DialogResult.OK)
                            {
                                DGV.Rows[e.RowIndex].Cells[e.ColumnIndex].Value = form.ReturnValue;
                            }
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmRelays/CellClick: " + ex.Message);
            }
        }

        private void DGV_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (!Initializing)
            {
                if (e.RowIndex >= 0 && e.ColumnIndex == 1) SetInvertCell(DGV.Rows[e.RowIndex]);
                RefreshFlowMasterValveOptions();
                SetButtons(true);
            }
            ShowTypeHint();
        }

        private void DGV_SelectionChanged(object sender, EventArgs e)
        {
            ShowTypeHint();
        }

        // what the selected row's type does, with an example (Slave + Invert gives a bypass valve as its example)
        private void ShowTypeHint()
        {
            string Hint = "";
            DataGridViewRow Row = DGV.CurrentRow;
            if (Row != null && Row.Index >= 0 && Row.Cells.Count > InvertColumn)
            {
                RelayTypes Base = Core.RelayObjects.RelayTypeID(Row.Cells[1].Value?.ToString());
                bool Inv = clsRelays.CanInvert(Base) && InvertChecked(Row);
                switch (Base)
                {
                    case RelayTypes.Section:
                        Hint = Inv ? Lang.lgHintInvertSection : Lang.lgHintSection;
                        break;

                    case RelayTypes.FlowMaster:
                        Hint = Inv ? Lang.lgHintInvertMainValve : Lang.lgHintMainValve;
                        break;

                    case RelayTypes.Master:
                        Hint = Inv ? Lang.lgHintInvertMaster : Lang.lgHintMaster;
                        break;

                    case RelayTypes.Slave:
                        Hint = Inv ? Lang.lgHintBypass : Lang.lgHintSlave;
                        break;

                    case RelayTypes.Power:
                        Hint = Lang.lgHintPower;
                        break;

                    case RelayTypes.Switch:
                        Hint = Lang.lgHintSwitch;
                        break;

                    case RelayTypes.HydUp:
                        Hint = Lang.lgHintHydUp;
                        break;

                    case RelayTypes.HydDown:
                        Hint = Lang.lgHintHydDown;
                        break;

                    case RelayTypes.TramRight:
                        Hint = Lang.lgHintTramRight;
                        break;

                    case RelayTypes.TramLeft:
                        Hint = Lang.lgHintTramLeft;
                        break;

                    case RelayTypes.GeoStop:
                        Hint = Lang.lgHintGeoStop;
                        break;

                    case RelayTypes.None:
                        Hint = Lang.lgHintNone;
                        break;
                }
            }
            lbTypeHint.Text = Hint;
        }

        private void DGV_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            if (DGV.IsCurrentCellDirty)
            {
                DGV.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        }

        private void DGV_DataError(object sender, DataGridViewDataErrorEventArgs e)
        {
            Props.WriteErrorLog("frmRelays/DGV_DataError: Row,Column: " + e.RowIndex.ToString() + ", " + e.ColumnIndex.ToString()
                + " Exception: " + e.Exception.ToString());
        }

        private void frmMenuRelays_FormClosed(object sender, FormClosedEventArgs e)
        {
            Props.SaveFormLocation(this);
        }

        private void frmMenuRelays_Load(object sender, EventArgs e)
        {
            SubMenuLayout.SetFormLayout(this, MainMenu, null);
            btnOK.Left = this.Width - 84;
            btnOK.Top = this.Height - 84;
            btnCancel.Left = btnOK.Left - 78;
            btnCancel.Top = btnOK.Top;
            btnRenumber.Left = btnCancel.Left - 78;
            btnRenumber.Top = btnOK.Top;
            btnReset.Left = btnRenumber.Left - 78;
            btnReset.Top = btnOK.Top + 5;
            MainMenu.StyleControls(this);
            // StyleControls sets every label to MenuFontSmall; the hint keeps its family at a smaller size
            lbTypeHint.Font = new Font(Properties.Settings.Default.MenuFontSmall.FontFamily, 11.25F, FontStyle.Regular);
            SetLanguage();
            MainMenu.MenuMoved += MainMenu_MenuMoved;
            this.BackColor = Properties.Settings.Default.MainBackColour;
            PositionForm();

            cbModules.SelectedIndex = 0;

            DGV.BackgroundColor = DGV.DefaultCellStyle.BackColor;
            DGV.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            DGV.CurrentCellDirtyStateChanged += DGV_CurrentCellDirtyStateChanged;

            DataGridViewComboBoxColumn col = (DataGridViewComboBoxColumn)DGV.Columns[1];
            col.Name = "Type";
            col.DataSource = RelayTypeDisplayOrder;

            UpdateForm();
        }

        private void FlowMasterValveMode_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing && ((RadioButton)sender).Checked)
            {
                SetButtons(true);
            }
        }

        private void LoadData(bool UpdateObject = false)
        {
            try
            {
                if (UpdateObject) Core.RelayObjects.Load();

                dataSet1.Clear();
                foreach (clsRelay Rly in Core.RelayObjects.Items)
                {
                    if (Rly.ModuleID == cbModules.SelectedIndex)
                    {
                        RelayTypes Base = clsRelays.BaseType(Rly.Type);
                        DataRow Rw = dataSet1.Tables[0].NewRow();
                        Rw[0] = Rly.ID + 1;
                        Rw[1] = Props.TypeDescriptions[(int)Base];
                        Rw[InvertColumn] = clsRelays.IsInverted(Rly.Type);

                        switch (Base)
                        {
                            case RelayTypes.Section:
                            case RelayTypes.TramRight:
                            case RelayTypes.TramLeft:
                                if (Rly.SectionID < 0)
                                {
                                    Rw[2] = "";
                                }
                                else
                                {
                                    Rw[2] = Rly.SectionID + 1;
                                }
                                break;

                            case RelayTypes.Switch:
                                if (Rly.SwitchID < 1)
                                {
                                    Rw[2] = "";
                                }
                                else
                                {
                                    Rw[2] = Rly.SwitchID + 1;
                                }
                                break;

                            default:
                                Rw[2] = "";
                                break;
                        }

                        dataSet1.Tables[0].Rows.Add(Rw);
                    }
                }

                foreach (DataGridViewRow Row in DGV.Rows)
                {
                    SetInvertCell(Row);
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmRelays/LoadData: " + ex.Message);
            }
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

        private void SaveData()
        {
            try
            {
                DGV.EndEdit();  // a checkbox click not yet committed
                for (int i = 0; i < DGV.Rows.Count; i++)
                {
                    for (int j = 1; j < 3; j++)
                    {
                        string val = DGV.Rows[i].Cells[j].EditedFormattedValue.ToString();
                        if (val == "") val = "0";
                        switch (j)
                        {
                            case 1:
                                // Type: the base type shown, plus Invert
                                clsRelay Rly = Core.RelayObjects.Item(i, cbModules.SelectedIndex);
                                Rly.TypeDescription = val;
                                Rly.Type = clsRelays.CombinedType(Rly.Type, InvertChecked(DGV.Rows[i]));
                                break;

                            case 2:
                                if (Core.RelayObjects.Item(i, cbModules.SelectedIndex).Type == RelayTypes.Switch)
                                {
                                    // switch number
                                    Core.RelayObjects.Item(i, cbModules.SelectedIndex).SwitchID = Convert.ToInt32(val) - 1;
                                }
                                else
                                {
                                    // section number
                                    Core.RelayObjects.Item(i, cbModules.SelectedIndex).SectionID = Convert.ToInt32(val) - 1;
                                }
                                break;
                        }
                    }
                }

                FlowMasterValveMode mode = gbFlowMasterValve.Enabled
                    ? SelectedFlowMasterValveMode()
                    : FlowMasterValveMode.ThreeWire;

                Props.SetProp(Props.FlowMasterValveModePropName(cbModules.SelectedIndex), mode.ToString());
                Props.SetProp(Props.FlowMaster2WirePropName(cbModules.SelectedIndex), (mode == FlowMasterValveMode.TwoWire).ToString());
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmRelays/SaveData: " + ex.Message);
            }
            Core.RelayObjects.Save();
        }

        private void SetButtons(bool Edited)
        {
            if (!Initializing)
            {
                if (Edited)
                {
                    btnCancel.Enabled = true;
                    btnOK.Enabled = true;
                    cbModules.Enabled = false;
                    btnRenumber.Enabled = false;
                    btnReset.Enabled = false;
                }
                else
                {
                    btnCancel.Enabled = false;
                    btnOK.Enabled = false;
                    cbModules.Enabled = true;
                    btnRenumber.Enabled = true;
                    btnReset.Enabled = true;
                }

                cEdited = Edited;
                this.Tag = cEdited;
            }
        }

        private void SetLanguage()
        {
            DGV.Columns[0].HeaderText = Lang.lgRelay;
            DGV.Columns[1].HeaderText = Lang.lgType;
            DGV.Columns[2].HeaderText = Lang.lgRelayControlNumber;
            DGV.Columns[InvertColumn].HeaderText = Lang.lgInvert;
            gbFlowMasterValve.Text = Lang.lgFlowMasterValveMode;
            rbFlowMaster2Wire.Text = Lang.lgFlowMaster2Wire;
            rbFlowMaster3Wire.Text = Lang.lgFlowMaster3Wire;
        }

        private bool InvertChecked(DataGridViewRow Row)
        {
            bool Result = false;
            object Value = Row.Cells[InvertColumn].Value;
            if (Value is bool) Result = (bool)Value;
            return Result;
        }

        // Invert only for a type with an inverted form: otherwise unticked and greyed (not hidden)
        private void SetInvertCell(DataGridViewRow Row)
        {
            RelayTypes Base = Core.RelayObjects.RelayTypeID(Row.Cells[1].Value?.ToString());
            bool Can = clsRelays.CanInvert(Base);
            DataGridViewCell Cell = Row.Cells[InvertColumn];
            if (!Can && InvertChecked(Row)) Cell.Value = false;
            Cell.ReadOnly = !Can;
            Cell.Style.BackColor = Can ? DGV.DefaultCellStyle.BackColor : Color.LightGray;
        }

        private void SetModuleIndicator()
        {
            if (Core.ModulesStatus.Connected(cbModules.SelectedIndex))
            {
                ModuleIndicator.Image = Properties.Resources.On;
            }
            else
            {
                ModuleIndicator.Image = Properties.Resources.Off;
            }
        }

        private void UpdateForm(bool UpdateObject = false)
        {
            Initializing = true;
            try
            {
                LoadData(UpdateObject);
                SetModuleIndicator();
                RefreshFlowMasterValveOptions(true);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuRelays/UpdateForm: " + ex.Message);
            }
            Initializing = false;
            ShowTypeHint();
        }

        private FlowMasterValveMode SavedFlowMasterValveMode(int moduleID)
        {
            if (Enum.TryParse(Props.GetProp(Props.FlowMasterValveModePropName(moduleID)), out FlowMasterValveMode mode))
            {
                return mode;
            }

            return FlowMaster2WireEnabled(moduleID)
                ? FlowMasterValveMode.TwoWire
                : FlowMasterValveMode.ThreeWire;
        }

        private FlowMasterValveMode SelectedFlowMasterValveMode()
        {
            return rbFlowMaster2Wire.Checked ? FlowMasterValveMode.TwoWire : FlowMasterValveMode.ThreeWire;
        }

        private bool FlowMaster2WireEnabled(int moduleID)
        {
            return bool.TryParse(Props.GetProp(Props.FlowMaster2WirePropName(moduleID)), out bool val) && val;
        }

        private int RelayTypeCountFromGrid(RelayTypes relayType)
        {
            int count = 0;

            foreach (DataGridViewRow row in DGV.Rows)
            {
                string typeDescription = row.Cells[1].Value?.ToString();
                RelayTypes rowType = clsRelays.CombinedType(Core.RelayObjects.RelayTypeID(typeDescription), InvertChecked(row));
                if (rowType == relayType)
                {
                    count++;
                }
            }

            return count;
        }

        private void RefreshFlowMasterValveOptions(bool loadSavedState = false)
        {
            gbFlowMasterValve.Enabled = (RelayTypeCountFromGrid(RelayTypes.FlowMaster) == 1);

            if (gbFlowMasterValve.Enabled)
            {
                if (loadSavedState)
                {
                    switch (SavedFlowMasterValveMode(cbModules.SelectedIndex))
                    {
                        case FlowMasterValveMode.TwoWire:
                            rbFlowMaster2Wire.Checked = true;
                            break;

                        default:
                            rbFlowMaster3Wire.Checked = true;
                            break;
                    }
                }
            }
            else
            {
                rbFlowMaster3Wire.Checked = true;
            }
        }

        private void gbFlowMasterValve_Paint(object sender, PaintEventArgs e)
        {
            Props.DrawGroupBox((GroupBox)sender, e.Graphics, this.BackColor, Color.Black, Color.Blue);

        }
    }
}

