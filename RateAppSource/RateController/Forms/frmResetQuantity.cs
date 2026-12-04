using AgOpenGPS;
using RateController.Classes;
using RateController.Language;
using System;
using System.Windows.Forms;

namespace RateController
{
    public partial class frmResetQuantity : Form
    {
        private bool FormEdited = false;
        private bool Initializing = false;
        private clsProduct Prd;

        public frmResetQuantity()
        {
            InitializeComponent();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            tbTankSize.Text = Prd.TankSize.ToString("N0");
            tbQuantity.Text = Prd.CurrentTankAmount.ToString("N1");
            ckFillTank.Checked = false;
            ckReset.Checked = false;
            SetButtons(false);
        }

        // the size in the box, as typed (Fill tank uses it before Save)
        private double ShownTankSize()
        {
            return double.TryParse(tbTankSize.Text, out double Size) ? Size : Prd.TankSize;
        }

        private void btnOK_Click(object sender, EventArgs e)
        {
            try
            {
                if (ckReset.Checked) Prd.ResetApplied();

                // tank size moved here from the Rate page (both modes)
                if (tbTankSize.Enabled && double.TryParse(tbTankSize.Text, out double Size) && Size >= 0 && Size <= 100000)
                {
                    Prd.TankSize = Size;
                    Prd.Save();
                }

                Prd.CurrentTankAmount = double.TryParse(tbQuantity.Text, out double nv) ? nv : Prd.TankSize;

                SetButtons(false);
                this.Close();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmResetQuantity/btnOK: " + ex.Message);
            }
        }

        private void ckFillTank_CheckedChanged(object sender, EventArgs e)
        {
            if (ckFillTank.Checked) tbQuantity.Text = ShownTankSize().ToString("N1");
            SetButtons(true);
        }

        private void ckReset_CheckedChanged(object sender, EventArgs e)
        {
            SetButtons(true);
        }

        private void frmResetQuantity_FormClosed(object sender, FormClosedEventArgs e)
        {
            Props.SaveFormLocation(this);
        }

        private void frmResetQuantity_Load(object sender, EventArgs e)
        {
            Props.LoadFormLocation(this);
            this.BackColor = Properties.Settings.Default.MainBackColour;
            SetLanguage();

            Prd = Core.Products.Item(Props.CurrentProduct);
            Initializing = true;
            tbTankSize.Text = Prd.TankSize.ToString("N0");
            tbTankSize.Enabled = Prd.ControlType != ControlTypeEnum.MotorWeights;      // as the Rate page had it
            tbQuantity.Text = Prd.CurrentTankAmount.ToString("N1");
            Initializing = false;
            SetButtons(false);
        }

        private void SetButtons(bool Edited = false)
        {
            if (!Initializing)
            {
                if (Edited)
                {
                    btnCancel.Enabled = true;
                    btnOK.Image = Properties.Resources.Save;
                }
                else
                {
                    btnCancel.Enabled = false;
                    btnOK.Image = Properties.Resources.OK;
                }
                FormEdited = Edited;
            }
        }

        private void SetLanguage()
        {
            ckReset.Text = Lang.lgResetApplied;
            lbTankSize.Text = Lang.lgTankSize;
        }

        private void tbTankSize_Enter(object sender, EventArgs e)
        {
            double.TryParse(tbTankSize.Text, out double tempD);
            using (var form = new FormNumeric(0, 100000, tempD))
            {
                if (form.ShowDialog() == DialogResult.OK) tbTankSize.Text = form.ReturnValue.ToString("N0");
            }
        }

        private void tbQuantity_Enter(object sender, EventArgs e)
        {
            double tempD;
            double.TryParse(tbQuantity.Text, out tempD);
            using (var form = new FormNumeric(0, 100000, tempD))
            {
                var result = form.ShowDialog();
                if (result == DialogResult.OK)
                {
                    tbQuantity.Text = form.ReturnValue.ToString("N1");
                }
            }
        }

        private void tbQuantity_TextChanged(object sender, EventArgs e)
        {
            SetButtons(true);
        }
    }
}