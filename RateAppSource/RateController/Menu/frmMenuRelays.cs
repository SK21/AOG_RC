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
            Lang.lgOutput,      // the Section type, shown as Output (decision 8)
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
        private int LastEditedColumn = 0;
        private int LastEditedRow = -1;     // reselected after Save
        private bool ValveChoiceHint;       // a main valve choice was just picked: its example shows until the row changes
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
                DGV.EndEdit();
                if (rbFlowMaster2Wire.Checked && RelayTypeCountFromGrid(RelayTypes.FlowMaster) > 1)
                {
                    // 32501 byte 9 names one relay: with 2+ main valves a 2-wire valve would open but never
                    // close, so no "save anyway" (Relay_Types_Simplification_Plan.md § 3.4)
                    Props.ShowMessage(Lang.lgMainValve2WireRefused, Lang.lgFlowMasterValveMode);
                }
                else
                {
                    // keep the last edited row (else the selected one) selected through the reload
                    int Row = LastEditedRow;
                    int Col = LastEditedColumn;
                    if (Row < 0 && DGV.CurrentCell != null)
                    {
                        Row = DGV.CurrentCell.RowIndex;
                        Col = DGV.CurrentCell.ColumnIndex;
                    }

                    SaveData();
                    Core.SendRelays();
                    SetButtons(false);
                    UpdateForm();
                    SelectCell(Row, Col);
                }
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

                // the tapped row's hint, before the number pad opens
                if (e.RowIndex >= 0) ShowTypeHint(DGV.Rows[e.RowIndex]);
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
                if (e.RowIndex >= 0)
                {
                    LastEditedRow = e.RowIndex;
                    LastEditedColumn = Math.Max(e.ColumnIndex, 0);
                }
                RefreshFlowMasterValveOptions();
                SetButtons(true);
            }
            // the changed row (not while loading: every row changes then)
            bool OneRow = !Initializing && e.RowIndex >= 0 && e.RowIndex < DGV.Rows.Count;
            ShowTypeHint(OneRow ? DGV.Rows[e.RowIndex] : null);
        }

        // back in front (pages stay open behind each other): the hint again, the Outputs or Sections page may have
        // changed what an output drives
        private void frmMenuRelays_Activated(object sender, EventArgs e)
        {
            ShowTypeHint();
        }

        // what an Output row's Number drives: "Output 5: Tank 2, Section 1-3.", "Output 9: NH3 (whole product)." or
        // "No output 6: the relay stays off."; blank Number: nothing
        private string OutputHint(DataGridViewRow Row)
        {
            string Result = "";
            if (int.TryParse(Row.Cells[2].Value?.ToString(), out int Number) && Number >= 1)
            {
                string Drives = Core.Outputs.OutputText(Number);
                Result = Drives == "" ? string.Format(Lang.lgHintNoOutput, Number) : string.Format(Lang.lgHintOutput, Number, Drives);
            }
            return Result;
        }

        // not SelectionChanged: set from code (the reselect after Save) it fires before CurrentRow moves
        private void DGV_CurrentCellChanged(object sender, EventArgs e)
        {
            ValveChoiceHint = false;
            ShowTypeHint();
        }

        // what a row's type does, with an example (Slave + Invert gives a bypass valve as its example). Row: the row
        // tapped or changed (the grid's current row can still be the old one then); null = the selected row.
        private void ShowTypeHint(DataGridViewRow Row = null)
        {
            string Hint = "";
            bool ShowValve = ValveChoiceHint;
            if (Row == null) Row = DGV.CurrentRow;
            if (Row != null && Row.Index >= 0 && Row.Cells.Count > InvertColumn)
            {
                RelayTypes Base = Core.RelayObjects.RelayTypeID(Row.Cells[1].Value?.ToString());
                bool Inv = clsRelays.CanInvert(Base) && InvertChecked(Row);
                switch (Base)
                {
                    case RelayTypes.Section:
                        // what the number drives first, so a long type hint never cuts it off
                        Hint = OutputHint(Row) + Environment.NewLine + (Inv ? Lang.lgHintInvertSection : Lang.lgHintSection);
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
                if (Base == RelayTypes.FlowMaster && !Inv && gbFlowMasterValve.Enabled) ShowValve = true;
            }
            if (ShowValve)
            {
                // the main valve choice's example, under a Main Valve row or right after a choice is picked
                string Example = rbFlowMaster2Wire.Checked ? Lang.lgHintMainValve2Wire : Lang.lgHintMainValve3Wire;
                Hint = (Hint == "") ? Example : Hint + Environment.NewLine + Example;
            }
            int MainValves = RelayTypeCountFromGrid(RelayTypes.FlowMaster);
            if (MainValves > 1)
            {
                string Note = string.Format(Lang.lgMainValve2WireNote, MainValves);
                Hint = (Hint == "") ? Note : Hint + Environment.NewLine + Note;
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
                RefreshFlowMasterValveOptions();
                SetButtons(true);
                ValveChoiceHint = true;
                ShowTypeHint();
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
                                if (Rly.SwitchID < 0)     // 0 = switch 1 (was < 1: switch 1 showed blank and was lost on Save)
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

                // greyed (no Main Valve): the stored mode stays as it is
                if (gbFlowMasterValve.Enabled)
                {
                    FlowMasterValveMode mode = SelectedFlowMasterValveMode();
                    Props.SetProp(Props.FlowMasterValveModePropName(cbModules.SelectedIndex), mode.ToString());
                    Props.SetProp(Props.FlowMaster2WirePropName(cbModules.SelectedIndex), (mode == FlowMasterValveMode.TwoWire).ToString());
                }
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

        private void SelectCell(int Row, int Col)
        {
            if (Row >= 0 && Row < DGV.Rows.Count && Col >= 0 && Col < DGV.Columns.Count)
            {
                try
                {
                    DGV.CurrentCell = DGV.Rows[Row].Cells[Col];   // also scrolls it into view
                }
                catch (Exception ex)
                {
                    Props.WriteErrorLog("frmMenuRelays/SelectCell: " + ex.Message);
                }
            }
        }

        private void UpdateForm(bool UpdateObject = false)
        {
            Initializing = true;
            LastEditedRow = -1;
            ValveChoiceHint = false;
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
            // nothing switches by itself: 0 Main Valves = greyed, 1 = both choices,
            // 2+ = 2-wire greyed unless it is the selected one (so the user can move to 3-wire)
            int count = RelayTypeCountFromGrid(RelayTypes.FlowMaster);

            if (loadSavedState)
            {
                if (SavedFlowMasterValveMode(cbModules.SelectedIndex) == FlowMasterValveMode.TwoWire)
                {
                    rbFlowMaster2Wire.Checked = true;
                }
                else
                {
                    rbFlowMaster3Wire.Checked = true;
                }
            }

            gbFlowMasterValve.Enabled = (count > 0);
            rbFlowMaster2Wire.Enabled = (count == 1 || rbFlowMaster2Wire.Checked);
        }

        private void gbFlowMasterValve_Paint(object sender, PaintEventArgs e)
        {
            Props.DrawGroupBox((GroupBox)sender, e.Graphics, this.BackColor, Color.Black, Color.Blue);

        }
    }
}

