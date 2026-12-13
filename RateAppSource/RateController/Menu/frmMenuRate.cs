using AgOpenGPS;
using RateController.Classes;
using RateController.Language;
using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace RateController.Menu
{
    public partial class frmMenuRate : Form
    {
        private bool cEdited;
        private bool Initializing = false;
        private frmMenu MainMenu;
        private ushort OtherDDI;            // the Other unit being edited, saved with the product
        private double OtherFactor;
        private string OtherName = "";
        private double DensityStored;       // the density as stored (quantity units per metered unit); kg is shown x 1000
        private int QuantityIndex = -1;     // the unit chosen before Other, put back if its dialog is cancelled
        private int AreaIndex = -1;         // the coverage before minute/hour was picked on an ISOBUS product, put back
        private bool AreaReverting;         // AreaIndex is being put back: not an edit
        private const int ListClosedMs = 500;
        private Control LastList;           // the drop-down list that closed last, and when
        private DateTime LastListClosed = DateTime.MinValue;

        public frmMenuRate(frmMenu menu)
        {
            InitializeComponent();
            MainMenu = menu;
            this.Tag = false;
        }

        private void AreaUnits_SelectedIndexChanged(object sender, EventArgs e)
        {
            // an ISOBUS product's rate goes to the implement per area: minute and hour can't be picked (D2).
            // A saved per-time coverage from before still shows, with the "can't be sent" line.
            // Putting the previous choice back isn't an edit, so Cancel / OK stay as they were.
            if (!Initializing && Props.IsobusMode && AreaUnits.SelectedIndex > 1)
            {
                AreaReverting = true;
                AreaUnits.SelectedIndex = AreaIndex;
                AreaReverting = false;
            }
            else
            {
                AreaIndex = AreaUnits.SelectedIndex;
                if (!AreaReverting) SetButtons(true);
            }
            SetCantSend();
        }

        // minute and hour drawn grey while the product is ISOBUS
        private void AreaUnits_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index >= 0)
            {
                bool Off = Props.IsobusMode && e.Index > 1;
                e.DrawBackground();
                Color Fore = Off ? SystemColors.GrayText : e.ForeColor;
                TextRenderer.DrawText(e.Graphics, AreaUnits.Items[e.Index].ToString(), e.Font, e.Bounds, Fore,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                e.DrawFocusRectangle();
            }
        }

        private void List_DropDownClosed(object sender, EventArgs e)
        {
            LastList = sender as Control;
            LastListClosed = DateTime.Now;
        }

        // true when a number box got focus just after a drop-down list closed: the click that chose the item
        // reached the box under the list. Focus goes back to the list and the number pad stays closed.
        private bool FromClosedList()
        {
            bool Result = LastList != null && (DateTime.Now - LastListClosed).TotalMilliseconds < ListClosedMs;
            if (Result)
            {
                Control List = LastList;
                BeginInvoke((Action)(() => List.Focus()));
            }
            return Result;
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            UpdateForm();
            SetButtons(false);
        }

        private void btnLeft_Click(object sender, EventArgs e)
        {
            MainMenu.ChangeProduct(MainMenu.CurrentProduct.ID - 1);
            UpdateForm();
        }

        private void btnOK_Click(object sender, EventArgs e)
        {
            try
            {
                // save changes
                MainMenu.CurrentProduct.ProductName = tbProduct.Text;
                MainMenu.CurrentProduct.ControlType = ConvertValveIndex(ValveType.SelectedIndex);
                if (MainMenu.CurrentProduct.ControlType == ControlTypeEnum.Fan)
                {
                    // set rate by fan
                    if (double.TryParse(tbTargetRPM.Text, out var rpm)) MainMenu.CurrentProduct.RateSet = rpm;
                    if (double.TryParse(tbCountsRPM.Text, out double cnts)) MainMenu.CurrentProduct.MeterCal = cnts;
                    MainMenu.CurrentProduct.CoverageUnits = 2;   // minutes
                }
                else
                {
                    // set rate by product
                    MainMenu.CurrentProduct.EnableProdDensity = CbUseProdDensity.Checked;
                    if (double.TryParse(lbBaseRate.Text, out double bs)) MainMenu.CurrentProduct.RateSet = bs;
                    MainMenu.CurrentProduct.ProdDensity = DensityStored;     // kg/m³ shown, stored per litre
                    if (double.TryParse(FlowCal.Text, out double fc)) MainMenu.CurrentProduct.MeterCal = fc;
                    MainMenu.CurrentProduct.CoverageUnits = Convert.ToByte(AreaUnits.SelectedIndex);

                    // quantity unit: Other keeps the user's name, type and factor
                    if (tbVolumeUnits.SelectedIndex >= 0)
                    {
                        QuantityUnits Unit = (QuantityUnits)tbVolumeUnits.SelectedIndex;
                        if (Unit == QuantityUnits.Other)
                        {
                            MainMenu.CurrentProduct.QuantityDescription = OtherName;
                            MainMenu.CurrentProduct.QuantityDDI = OtherDDI;
                            MainMenu.CurrentProduct.QuantityFactor = OtherFactor;
                        }
                        MainMenu.CurrentProduct.QuantityUnit = Unit;
                    }
                }
                if (double.TryParse(tbAltRate.Text, out double ar)) MainMenu.CurrentProduct.RateAlt = ar;

                MainMenu.CurrentProduct.Save();
                SetButtons(false);
                UpdateForm();

                // saved, but an ISOBUS product with this unit gets no rate: say so (the save isn't blocked,
                // the unit may be part-way through a change)
                if (Props.IsobusMode && !MainMenu.CurrentProduct.TCcanSend())
                {
                    Props.ShowMessage(Lang.lgTCcantSendMsg, "ISOBUS", 15000, false, false, true);
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuRates/btnOK_Click: " + ex.Message);
            }
        }

        private void btnRight_Click(object sender, EventArgs e)
        {
            MainMenu.ChangeProduct(MainMenu.CurrentProduct.ID + 1);
            UpdateForm();
        }

        private void CbUseProdDensity_CheckedChanged(object sender, EventArgs e)
        {
            ProdDensity.Enabled = CbUseProdDensity.Checked && DensityAllowed();
            SetButtons(true);
        }

        private int ConvertControlType(ControlTypeEnum Type)
        {
            // convert control type to valve type index
            int Result;
            switch (Type)
            {
                case ControlTypeEnum.ComboClose:
                    Result = 1;
                    break;

                case ControlTypeEnum.Motor:
                    Result = 2;
                    break;

                case ControlTypeEnum.ComboCloseTimed:
                    Result = 3;
                    break;

                default:
                    Result = 0;
                    break;
            }
            return Result;
        }

        private ControlTypeEnum ConvertValveIndex(int ID)
        {
            // convert valve type index to ControlTypeEnum
            // valve types: Standard Valve, Fast Close Valve, Motor, Combo Timed
            ControlTypeEnum Result;
            switch (ID)
            {
                case 1:
                    Result = ControlTypeEnum.ComboClose;
                    break;

                case 2:
                    Result = ControlTypeEnum.Motor;
                    break;

                case 3:
                    Result = ControlTypeEnum.ComboCloseTimed;
                    break;

                default:
                    Result = ControlTypeEnum.Valve;
                    break;
            }
            return Result;
        }

        private void FlowCal_Enter(object sender, EventArgs e)
        {
            if (!FromClosedList())
            {
                double tempD;
                double.TryParse(FlowCal.Text, out tempD);
                using (var form = new FormNumeric(0.01, 16700, tempD))
                {
                    var result = form.ShowDialog();
                    if (result == DialogResult.OK)
                    {
                        FlowCal.Text = form.ReturnValue.ToString("N3");
                    }
                }
            }
        }

        private void FlowCal_Validating(object sender, CancelEventArgs e)
        {
            double tempD;
            double.TryParse(FlowCal.Text, out tempD);
            if (tempD < 0.01 || tempD > 16700)
            {
                System.Media.SystemSounds.Exclamation.Play();
                e.Cancel = true;
            }
        }

        private void frmMenuRate_FormClosed(object sender, FormClosedEventArgs e)
        {
            MainMenu.MenuMoved -= MyMenu_MenuMoved;
            MainMenu.ProductChanged -= MainMenu_ProductChanged;
            MainMenu.ProductEnabled -= MainMenu_ProductEnabled;

            Props.SaveFormLocation(this);
            timer1.Enabled = false;
        }

        private void frmMenuRate_Load(object sender, EventArgs e)
        {
            SubMenuLayout.SetFormLayout(this, MainMenu, btnOK);

            MainMenu.MenuMoved += MyMenu_MenuMoved;
            MainMenu.ProductChanged += MainMenu_ProductChanged;
            MainMenu.ProductEnabled += MainMenu_ProductEnabled;

            btnCancel.Left = btnOK.Left - SubMenuLayout.ButtonSpacing;
            btnCancel.Top = btnOK.Top;
            btnRight.Left = btnCancel.Left - SubMenuLayout.ButtonSpacing;
            btnRight.Top = btnOK.Top;
            btnLeft.Left = btnRight.Left - SubMenuLayout.ButtonSpacing;
            btnLeft.Top = btnOK.Top;
            PositionForm();
            MainMenu.StyleControls(this);
            // StyleControls gives every label the theme font and colour: this one matches Settings' lbUPMhint,
            // in red as a warning
            lbCantSend.Font = new Font("Tahoma", 12F, FontStyle.Regular);
            lbCantSend.ForeColor = Color.Red;
            SetLanguage();
            lbProduct.Font = new Font(lbProduct.Font.FontFamily, 18, FontStyle.Underline);
            timer1.Enabled = true;
            pnlFan.Left = 71;
            pnlFan.Top = 75;
            pnlMain.Left = 71;
            pnlMain.Top = 75;
            UpdateForm();
        }

        private void lbBaseRate_Enter(object sender, EventArgs e)
        {
            if (!FromClosedList())
            {
                double tempD;
                double.TryParse(lbBaseRate.Text, out tempD);
                using (var form = new FormNumeric(0, 50000, tempD))
                {
                    var result = form.ShowDialog();
                    if (result == DialogResult.OK)
                    {
                        lbBaseRate.Text = form.ReturnValue.ToString();
                    }
                }
            }
        }

        private void lbBaseRate_Validating(object sender, CancelEventArgs e)
        {
            double tempD;
            double.TryParse(lbBaseRate.Text, out tempD);
            if (tempD < 0 || tempD > 50000)
            {
                System.Media.SystemSounds.Exclamation.Play();
                e.Cancel = true;
            }
        }

        private void MainMenu_ProductChanged(object sender, EventArgs e)
        {
            UpdateForm();
        }

        private void MainMenu_ProductEnabled(object sender, EventArgs e)
        {
            UpdateForm();
        }

        private void MyMenu_MenuMoved(object sender, EventArgs e)
        {
            PositionForm();
        }

        private void PositionForm()
        {
            this.Top = MainMenu.Top + SubMenuLayout.TopOffset;
            this.Left = MainMenu.Left + SubMenuLayout.LeftOffset;
        }

        private void ProdDensity_Enter(object sender, EventArgs e)
        {
            if (!FromClosedList())
            {
                double Factor = DensityShownFactor();
                using (var form = new FormNumeric(0, 10000 * Factor, DensityStored * Factor))
                {
                    var result = form.ShowDialog();
                    if (result == DialogResult.OK)
                    {
                        DensityStored = form.ReturnValue / Factor;
                        ProdDensity.Text = (DensityStored * Factor).ToString(DensityFormat());
                    }
                }
            }
        }

        // density applies to mass units only (clsProduct.DensityActive, the firmware's TC_QtyIsMass); an Other unit
        // of mass type or with no type too
        private bool DensityAllowed()
        {
            QuantityUnits Unit = (QuantityUnits)tbVolumeUnits.SelectedIndex;
            bool Result = Unit == QuantityUnits.Lbs || Unit == QuantityUnits.Kg || Unit == QuantityUnits.Tonnes;
            if (Unit == QuantityUnits.Other) Result = OtherDDI == 6 || OtherDDI == 0;
            return Result;
        }

        // as the firmware's density inputs: lb/ft³, kg/m³ (stored per litre, shown x 1000), t/m³
        private double DensityShownFactor()
        {
            return (QuantityUnits)tbVolumeUnits.SelectedIndex == QuantityUnits.Kg ? 1000.0 : 1.0;
        }

        private string DensityUnitText()
        {
            switch ((QuantityUnits)tbVolumeUnits.SelectedIndex)
            {
                case QuantityUnits.Lbs: return "lb/ft³";
                case QuantityUnits.Kg: return "kg/m³";
                case QuantityUnits.Tonnes: return "t/m³";
                default: return "";      // Other: no fixed meter unit
            }
        }

        private string DensityFormat()
        {
            switch ((QuantityUnits)tbVolumeUnits.SelectedIndex)
            {
                case QuantityUnits.Kg: return "N0";
                case QuantityUnits.Tonnes: return "N3";
                default: return "N1";
            }
        }

        // greyed and cleared for a non-mass unit (Save stores it off; the density value is kept); the value
        // shown in the unit's density unit
        private void SetDensityRow()
        {
            bool Allowed = DensityAllowed();
            if (!Allowed) CbUseProdDensity.Checked = false;
            LabProdDensity.Enabled = Allowed;
            CbUseProdDensity.Enabled = Allowed;
            ProdDensity.Enabled = Allowed && CbUseProdDensity.Checked;
            lbDensityUnit.Enabled = Allowed;
            lbDensityUnit.Text = DensityUnitText();
            ProdDensity.Text = (DensityStored * DensityShownFactor()).ToString(DensityFormat());
        }

        private void SetButtons(bool Edited)
        {
            if (!Initializing)
            {
                if (Edited)
                {
                    btnCancel.Enabled = true;
                    btnLeft.Enabled = false;
                    btnRight.Enabled = false;
                    btnOK.Enabled = true;
                }
                else
                {
                    btnCancel.Enabled = false;
                    btnLeft.Enabled = true;
                    btnRight.Enabled = true;
                    btnOK.Enabled = false;
                }

                cEdited = Edited;
                this.Tag = cEdited;
            }
        }

        private void SetCalDescription()
        {
            if (ConvertValveIndex(ValveType.SelectedIndex) == ControlTypeEnum.MotorWeights)
            {
                lbSensorCounts.Text = Lang.lgUPMPWM;
            }
            else
            {
                lbSensorCounts.Text = Lang.lgSensorCounts;
            }
        }

        private void SetEnabled()
        {
            bool Enabled = MainMenu.CurrentProduct.Enabled;

            pnlFan.Enabled = Enabled;
            pnlMain.Enabled = Enabled;

            // an ISOBUS product's rate is applied by the implement: RC's control type and meter cal don't apply
            // (greyed, values kept for switching back)
            bool Isobus = Props.IsobusMode;
            ValveType.Enabled = !Isobus;
            FlowCal.Enabled = !Isobus;

            // ISOBUS mode: off the map the implement runs its own base rate (set on its VT), RC's isn't used (§ 12a)
            lbBaseRate.Enabled = !Isobus;
        }

        private void SetLanguage()
        {
            lb0.Text = Lang.lgProductName;
            lb5.Text = Lang.lgControlType;
            lb1.Text = Lang.lgQuantity;
            lb2.Text = Lang.lgCoverage;
            lbSensorCounts.Text = Lang.lgSensorCounts;
            LabProdDensity.Text = Lang.lgDensity;
            lbBaseRateDes.Text = Lang.lgBaseRate;
            lbAltRate.Text = Lang.lgAltRate;
            lbCantSend.Text = Lang.lgTCcantSend;

            ValveType.Items[0] = Lang.lgStandard;
            ValveType.Items[1] = Lang.lgComboClose;
            ValveType.Items[2] = Lang.lgMotor;
            ValveType.Items[3] = Lang.lgComboTimed;

            AreaUnits.Items[0] = Lang.lgAcres;
            AreaUnits.Items[1] = Lang.lgHectares;
            AreaUnits.Items[2] = Lang.lgMinute;
            AreaUnits.Items[3] = Lang.lgHour;

            tbVolumeUnits.Items[(int)QuantityUnits.GallonsImp] = Lang.lgTCImpGallons;
            tbVolumeUnits.Items[(int)QuantityUnits.GallonsUS] = Lang.lgTCUSGallons;
            tbVolumeUnits.Items[(int)QuantityUnits.Litres] = Lang.lgTCLitres;
            tbVolumeUnits.Items[(int)QuantityUnits.Tonnes] = Lang.lgTCTonnes;
            tbVolumeUnits.Items[(int)QuantityUnits.Seeds] = Lang.lgTCSeeds;
            tbVolumeUnits.Items[(int)QuantityUnits.Seeds1000] = Lang.lgTC1000Seeds;
            SetOtherText();
        }

        // the Other entry shows the user's name once there is one
        private void SetOtherText()
        {
            string Text = OtherName.Length > 0 ? OtherName + "..." : Lang.lgTCOther;
            if (!Equals(tbVolumeUnits.Items[(int)QuantityUnits.Other], Text)) tbVolumeUnits.Items[(int)QuantityUnits.Other] = Text;
        }

        // "Unit can't be sent to the implement" while the product is ISOBUS and the unit on the page (as edited) can't
        // go to the task controller: only a unit with an ISO type and a per-area rate (acres or hectares) can
        private void SetCantSend()
        {
            bool PerArea = AreaUnits.SelectedIndex >= 0 && AreaUnits.SelectedIndex <= 1;
            bool HasType;
            if (tbVolumeUnits.SelectedIndex == (int)QuantityUnits.Other)
            {
                HasType = OtherDDI != 0 && OtherFactor > 0;
            }
            else
            {
                HasType = tbVolumeUnits.SelectedIndex >= 0;
            }
            lbCantSend.Visible = Props.IsobusMode && !(PerArea && HasType);
        }

        private void tbVolumeUnits_SelectedIndexChanged(object sender, EventArgs e)
        {
            SetDensityRow();
            SetCantSend();
            SetButtons(true);
        }

        // also raised when Other is chosen again, so its dialog can edit it
        private void tbVolumeUnits_SelectionChangeCommitted(object sender, EventArgs e)
        {
            if (tbVolumeUnits.SelectedIndex == (int)QuantityUnits.Other)
            {
                using (var frm = new Forms.frmQuantityUnit(OtherName, OtherDDI, OtherFactor))
                {
                    frm.ShowDialog(this);
                    if (frm.Result)
                    {
                        OtherName = frm.UnitName;
                        OtherDDI = frm.UnitDDI;
                        OtherFactor = frm.UnitFactor;
                        QuantityIndex = (int)QuantityUnits.Other;
                        SetOtherText();
                        SetDensityRow();
                        SetCantSend();
                        SetButtons(true);
                    }
                    else if (QuantityIndex >= 0 && QuantityIndex != (int)QuantityUnits.Other)
                    {
                        tbVolumeUnits.SelectedIndex = QuantityIndex;     // cancelled: back to the unit before
                    }
                }
            }
            else
            {
                QuantityIndex = tbVolumeUnits.SelectedIndex;
            }
        }

        private void tbAltRate_Enter(object sender, EventArgs e)
        {
            if (!FromClosedList())
            {
                double tempD;
                double.TryParse(tbAltRate.Text, out tempD);
                using (var form = new FormNumeric(1, 200, tempD))
                {
                    var result = form.ShowDialog();
                    if (result == DialogResult.OK)
                    {
                        tbAltRate.Text = form.ReturnValue.ToString();
                    }
                }
            }
        }

        private void tbAltRate_Validating(object sender, CancelEventArgs e)
        {
            double tempD;
            double.TryParse(tbAltRate.Text, out tempD);
            if (tempD < 1 || tempD > 200)
            {
                System.Media.SystemSounds.Exclamation.Play();
                e.Cancel = true;
            }
        }

        private void tbCountsRPM_Enter(object sender, EventArgs e)
        {
            double tempD;
            double.TryParse(tbCountsRPM.Text, out tempD);
            using (var form = new FormNumeric(0, 50000, tempD))
            {
                var result = form.ShowDialog();
                if (result == DialogResult.OK)
                {
                    tbCountsRPM.Text = form.ReturnValue.ToString();
                }
            }
        }

        private void tbCountsRPM_Validating(object sender, CancelEventArgs e)
        {
            double tempD;
            double.TryParse(tbCountsRPM.Text, out tempD);
            if (tempD < 0 || tempD > 50000)
            {
                System.Media.SystemSounds.Exclamation.Play();
                e.Cancel = true;
            }
        }

        private void tbProduct_TextChanged(object sender, EventArgs e)
        {
            SetButtons(true);
        }

        private void tbTargetRPM_Enter(object sender, EventArgs e)
        {
            double tempD;
            double.TryParse(tbTargetRPM.Text, out tempD);
            using (var form = new FormNumeric(0, 50000, tempD))
            {
                var result = form.ShowDialog();
                if (result == DialogResult.OK)
                {
                    tbTargetRPM.Text = form.ReturnValue.ToString();
                }
            }
        }

        private void tbTargetRPM_Validating(object sender, CancelEventArgs e)
        {
            double tempD;
            double.TryParse(tbTargetRPM.Text, out tempD);
            if (tempD < 0 || tempD > 50000)
            {
                System.Media.SystemSounds.Exclamation.Play();
                e.Cancel = true;
            }
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            UpdateFans();
        }

        private void UpdateFans()
        {
            double Target = MainMenu.CurrentProduct.TargetUPM();
            double Applied = MainMenu.CurrentProduct.UPMapplied();
            double RateError = 0;

            lbFanRPMvalue.Text = Applied.ToString("N0");

            if (Target > 0)
            {
                RateError = ((Applied - Target) / Target) * 100;
                bool IsNegative = RateError < 0;
                RateError = Math.Abs(RateError);
                if (RateError > 100) RateError = 100;
                if (IsNegative) RateError *= -1;
            }

            lbFanErrorValue.Text = RateError.ToString("N1");
            lbFanPWMvalue.Text = MainMenu.CurrentProduct.PWM().ToString("N0");
        }

        private void UpdateForm()
        {
            Initializing = true;
            try
            {
                SetCalDescription();

                if (MainMenu.CurrentProduct.ControlType == ControlTypeEnum.Fan)
                {
                    tbTargetRPM.Text = MainMenu.CurrentProduct.RateSet.ToString("N1");
                    tbCountsRPM.Text = MainMenu.CurrentProduct.MeterCal.ToString("N3");
                    UpdateFans();
                }
                else
                {
                    lbBaseRate.Text = MainMenu.CurrentProduct.RateSet.ToString("N1");
                    FlowCal.Text = MainMenu.CurrentProduct.MeterCal.ToString("N3");
                }

                tbProduct.Text = MainMenu.CurrentProduct.ProductName;
                clsProduct Prd = MainMenu.CurrentProduct;
                if (Prd.QuantityUnit == QuantityUnits.Other)
                {
                    OtherName = Prd.QuantityDescription;
                    OtherDDI = Prd.QuantityDDI;
                    OtherFactor = Prd.QuantityFactor;
                }
                else
                {
                    OtherName = "";
                    OtherDDI = 0;
                    OtherFactor = 0;
                }
                SetOtherText();
                tbVolumeUnits.SelectedIndex = (int)Prd.QuantityUnit;
                QuantityIndex = tbVolumeUnits.SelectedIndex;
                AreaUnits.SelectedIndex = MainMenu.CurrentProduct.CoverageUnits;
                AreaIndex = AreaUnits.SelectedIndex;
                AreaUnits.Invalidate();     // minute / hour grey or not, for this product
                CbUseProdDensity.Checked = MainMenu.CurrentProduct.EnableProdDensity;
                DensityStored = MainMenu.CurrentProduct.ProdDensity;
                SetDensityRow();
                tbAltRate.Text = MainMenu.CurrentProduct.RateAlt.ToString("N0");
                ValveType.SelectedIndex = ConvertControlType(MainMenu.CurrentProduct.ControlType);
                SetCantSend();

                if (MainMenu.CurrentProduct.ID > Props.MaxProducts - 3)
                {
                    // fans
                    pnlFan.Visible = true;
                    pnlMain.Visible = false;
                    lbProduct.Text = MainMenu.CurrentProduct.ProductName;
                }
                else
                {
                    pnlFan.Visible = false;
                    pnlMain.Visible = true;
                    lbProduct.Text = (MainMenu.CurrentProduct.ID + 1).ToString() + ". " + MainMenu.CurrentProduct.ProductName;
                }

                SetEnabled();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMenuRate/UpdateForm: " + ex.Message);
            }
            Initializing = false;
        }

        private void ValveType_SelectedIndexChanged(object sender, EventArgs e)
        {
            SetButtons(true);
            SetCalDescription();
        }
    }
}