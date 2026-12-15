using RateController.Classes;
using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace RateController.RateMap
{
    // A per area unit for a product's map rates (Map_Units_Design.md § 2). Map page (ISOBUS mode, no implement on the product):
    // it becomes the product's own unit. Import: the unit the file's rates are in.
    public partial class frmMapUnit : Form
    {
        private readonly byte cCoverage;
        private readonly QuantityUnits cUnit;
        private readonly List<(QuantityUnits Unit, byte Coverage)> Units = new List<(QuantityUnits, byte)>();

        /// <summary>DDI: only units of this type (the map has rates in it), 0 = all.</summary>
        public frmMapUnit(string ProductName, ushort DDI, QuantityUnits Unit, byte Coverage)
        {
            InitializeComponent();
            this.Text = ProductName;
            cUnit = Unit;
            cCoverage = Coverage;
            byte First = (byte)(Props.UseMetric ? 1 : 0);
            foreach (byte C in new byte[] { First, (byte)(1 - First) })
            {
                foreach (QuantityUnits U in Enum.GetValues(typeof(QuantityUnits)))
                {
                    if (U != QuantityUnits.Other && (DDI == 0 || clsProduct.UnitDDI(U) == DDI))
                    {
                        Units.Add((U, C));
                        lstUnits.Items.Add(clsProduct.RateUnitText(U, C));
                    }
                }
            }
            btnOK.Enabled = false;
        }

        public byte Coverage { get { return Units[lstUnits.SelectedIndex].Coverage; } }
        public QuantityUnits Unit { get { return Units[lstUnits.SelectedIndex].Unit; } }

        private void frmMapUnit_FormClosing(object sender, FormClosingEventArgs e)
        {
            Props.SaveFormLocation(this);
        }

        private void frmMapUnit_Load(object sender, EventArgs e)
        {
            Props.LoadFormLocation(this);
            this.BackColor = Properties.Settings.Default.MainBackColour;
            lstUnits.SelectedIndex = Units.IndexOf((cUnit, cCoverage));
        }

        private void lstUnits_SelectedIndexChanged(object sender, EventArgs e)
        {
            btnOK.Enabled = lstUnits.SelectedIndex >= 0;
        }
    }
}
