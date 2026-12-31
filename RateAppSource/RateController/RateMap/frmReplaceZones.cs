using RateController.Classes;
using System;
using System.IO;
using System.Windows.Forms;

namespace RateController.RateMap
{
    /// <summary>Asked before new zones replace those in the active prescription.</summary>
    public partial class frmReplaceZones : Form
    {
        private readonly string MapsFolder;

        public frmReplaceZones(string mapsFolder, string suggestedName)
        {
            InitializeComponent();
            MapsFolder = mapsFolder;
            tbName.Text = suggestedName;
        }

        /// <summary>The new prescription's name, without extension. Empty = replace the zones.</summary>
        public string NewName { get; private set; } = "";

        private void btnNew_Click(object sender, EventArgs e)
        {
            string Name = tbName.Text.Trim();
            if (!FileNameValidator.IsValidFileName(Name))
            {
                Props.ShowMessage("Invalid file name.", "Create Zones", 10000);
            }
            else if (File.Exists(Path.Combine(MapsFolder, Name + ".shp")))
            {
                Props.ShowMessage("There is already a prescription with this name.", "Create Zones", 10000);
            }
            else
            {
                NewName = Name;
                DialogResult = DialogResult.OK;
            }
        }

        private void btnReplace_Click(object sender, EventArgs e)
        {
            NewName = "";
            DialogResult = DialogResult.OK;
        }

        private void frmReplaceZones_Load(object sender, EventArgs e)
        {
            this.BackColor = Properties.Settings.Default.MainBackColour;
        }
    }
}
