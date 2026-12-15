using RateController.Classes;
using RateController.Classes.Isobus;
using RateController.Language;
using RateController.RateMap;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RateController.Forms
{
    public partial class frmImport : Form
    {
        private Dictionary<string, string> attributeMapping;
        private string selectedShapefilePath;
        private List<MapZone> _mapZones;
        private List<MapZone> _simplifiedZones;
        private int _importedZoneCount;
        private string[] _xmlLayerNames;
        private Dictionary<string, string> FileUnits = new Dictionary<string, string>();   // a map saved by RC: the unit of each rate column
        private bool[] FromFile;            // per product, its unit is the file's
        private MapUnits.Shown ImportUnits; // per product, the unit the file's rates are in
        private (byte Coverage, QuantityUnits Unit)?[] Chosen;      // per product, the unit picked here

        public frmImport()
        {
            InitializeComponent();
            dgvMapping.AutoGenerateColumns = false;
            dgvMapping.AllowUserToAddRows = false;
            rbShapefile.CheckedChanged += new EventHandler(rbMode_CheckedChanged);
            rbXML.CheckedChanged += new EventHandler(rbMode_CheckedChanged);
            dgvMapping.CurrentCellDirtyStateChanged += dgvMapping_CurrentCellDirtyStateChanged;
            dgvMapping.CellValueChanged += dgvMapping_CellValueChanged;
            cboProduct.SelectedIndexChanged += (s, e) => ShowStepUnit();
            ResetUnits();
        }

        private async void btnBuild_Click(object sender, EventArgs e)
        {
            try
            {
                if (rbXML.Checked)
                {
                    await SelectXmlFileAsync();
                }
                else if (!string.IsNullOrEmpty(selectedShapefilePath))
                {
                    BuildFromShapefile();
                }
                else
                {
                    SelectShapefile(dgvMapping);
                    if (!string.IsNullOrEmpty(selectedShapefilePath))
                        BuildFromShapefile();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmImport/btnBuild_Click: " + ex.Message);
            }
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            this.Close();
        }

        private async void btnAdjust_Click(object sender, EventArgs e)
        {
            try
            {
                if (_mapZones == null)
                {
                    Props.ShowMessage("Import data first (Step 1).");
                    return;
                }

                if (rbShapefile.Checked)
                    RebuildMapZones();

                int.TryParse(tbNumZones.Text, out int zoneCount);
                double.TryParse(tbMinZoneSize.Text, out double enteredArea);
                double minZoneHa = Props.UseMetric ? enteredArea : enteredArea * 0.404686;
                double.TryParse(tbStep.Text, out double minRateStep);
                Props.SetProp("ImportNumZones", tbNumZones.Text);
                Props.SetProp("ImportMinRateStep", Props.NumberText(minRateStep));
                Props.SetProp("ImportMinZoneSize", Props.NumberText(enteredArea));

                string primaryProduct = ZoneFields.Products[Math.Max(0, Math.Min(ZoneFields.Products.Length - 1, cboProduct.SelectedIndex))];
                var inputZones = _mapZones;

                btnBuild.Enabled = false;
                btnAdjust.Enabled = false;
                btnSave.Enabled = false;
                var busyMsg = Props.ShowMessageForm("Adjusting zones...", "Adjust", 60000);

                List<MapZone> simplified = null;
                try
                {
                    simplified = await Task.Run(() =>
                        new ShapefileHelper().SimplifyPrescriptionGrid(inputZones, zoneCount, minZoneHa, minRateStep, primaryProduct));
                }
                finally
                {
                    if (!busyMsg.IsDisposed) busyMsg.Close();
                    btnBuild.Enabled = true;
                    btnAdjust.Enabled = true;
                    btnSave.Enabled = true;
                }

                _simplifiedZones = simplified;

                int distinctZones = _simplifiedZones
                    .Select(z => string.Join("|", ZoneFields.Products.Select(p => z.Rates.TryGetValue(p, out double v) ? ((long)Math.Round(v * 10)).ToString() : "0")))
                    .Distinct().Count();
                Props.ShowMessage(string.Format("{0} zones created.", distinctZones));
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmImport/btnAdjust_Click: " + ex.Message);
            }
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            try
            {
                if (_mapZones == null)
                {
                    Props.ShowMessage("Import data first (Step 1).");
                }
                else
                {
                    if (rbShapefile.Checked && _simplifiedZones == null)
                        RebuildMapZones();

                    if (!UnitsOK(_simplifiedZones ?? _mapZones)) return;

                    Job JB = JobManager.CurrentJob;
                    if (JB != null && JB.FieldID >= 0)
                    {
                        string Fname = Path.GetFileName(tbName.Text);
                        if (FileNameValidator.IsValidFileName(Fname))
                        {
                            SetNewProductUnits(_simplifiedZones ?? _mapZones);
                            ParcelManager.EnsureFieldFolders(JB.FieldID);
                            JobManager.SetActivePrescription(JB.ID, Fname + ".shp");
                            string MP = Path.Combine(ParcelManager.MapsFolder(JB.FieldID), JB.ActivePrescription);

                            var helper = new ShapefileHelper();
                            var zonesToSave = _simplifiedZones ?? _mapZones;

                            if (helper.SaveMapZones(MP, MapUnits.Scaled(zonesToSave, ImportUnits.Factors), ImportUnits.Metric))
                            {
                                MapController.LoadMap();
                                JobManager.SetActivePrescription(JB.ID, Path.GetFileName(MP));
                                OfferProductNameUpdate(MP);
                                Props.ShowMessage("Prescription saved.");
                                this.Close();
                            }
                            else
                            {
                                Props.ShowMessage("Failed to save prescription.");
                            }
                        }
                        else
                        {
                            Props.ShowMessage("Invalid file name.", "Help", 10000);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmImport/btnSave_Click: " + ex.Message);
            }
        }

        private void frmImport_FormClosed(object sender, FormClosedEventArgs e)
        {
            Props.SaveFormLocation(this);
        }

        private void frmImport_Load(object sender, EventArgs e)
        {
            Props.LoadFormLocation(this);
            this.BackColor = Properties.Settings.Default.MainBackColour;
            lbArea.Text = Props.UseMetric ? "Ha" : "Ac";
            tbNumZones.Text = Props.GetProp("ImportNumZones").Length > 0 ? Props.GetProp("ImportNumZones") : "8";
            tbStep.Text = (Props.TryParseNumber(Props.GetProp("ImportMinRateStep"), out double st) ? st : 5).ToString();
            tbMinZoneSize.Text = (Props.TryParseNumber(Props.GetProp("ImportMinZoneSize"), out double mz) ? mz : 0).ToString();
            cboProduct.Items.AddRange(new object[] { "A", "B", "C", "D", "E" });
            cboProduct.SelectedIndex = 0;
            SetLanguage();
            UpdateModeUI();
            ShowStepUnit();
        }

        private void rbMode_CheckedChanged(object sender, EventArgs e)
        {
            selectedShapefilePath = string.Empty;
            _mapZones = null;
            _simplifiedZones = null;
            _xmlLayerNames = null;
            FileUnits.Clear();
            ResetUnits();
            UpdateModeUI();
        }

        private void UpdateModeUI()
        {
            bool xmlMode = rbXML.Checked;
            dgvMapping.Rows.Clear();
            dgvMapping.Columns[1].HeaderText = xmlMode ? "Product Name" : Lang.lgShapefileAttributes;
            dgvMapping.Columns["DefaultRate"].Visible = !xmlMode;
            if (xmlMode && _xmlLayerNames != null)
                ShowXmlLayerNames();
        }

        private void AutoSelectProduct()
        {
            if (_mapZones == null || _mapZones.Count == 0) return;
            string best = ShapefileHelper.DetectPrimaryProduct(_mapZones);
            int idx = Array.IndexOf(ZoneFields.Products, best);
            if (idx >= 0 && idx < cboProduct.Items.Count)
                cboProduct.SelectedIndex = idx;
        }

        private void ShowXmlLayerNames()
        {
            for (int i = 0; i < _xmlLayerNames.Length && i < ZoneFields.Products.Length; i++)
            {
                string name = _xmlLayerNames[i];
                if (string.IsNullOrEmpty(name))
                {
                    if (!HasRates(_mapZones, i)) continue;
                    name = " ";     // a layer without a name still needs a unit
                }
                int rowIdx = dgvMapping.Rows.Add(ZoneFields.Products[i]);
                var cell = (DataGridViewComboBoxCell)dgvMapping.Rows[rowIdx].Cells[1];
                cell.Items.Clear();
                cell.Items.Add(name);
                cell.Value = name;
                cell.ReadOnly = true;       // only the unit can be changed
            }
            ShowUnits();
        }

        #region units (Map_Units_Design.md)

        private static bool HasRates(List<MapZone> Zones, int ProductID)
        {
            return Zones != null && Zones.Any(z => z.Rates.TryGetValue(ZoneFields.Products[ProductID], out double Rate) && Rate != 0);
        }

        // a new file: each product's own unit until another is picked
        private void ResetUnits()
        {
            ImportUnits = MapUnits.OfProducts();
            FromFile = new bool[ZoneFields.Products.Length];
            Chosen = new (byte, QuantityUnits)?[ZoneFields.Products.Length];
        }

        // product of a grid row, -1 = the name or color row
        private int RowProduct(int RowIndex)
        {
            return RowIndex < 0 ? -1 : Array.IndexOf(ZoneFields.Products, dgvMapping.Rows[RowIndex].Cells["PredefinedAttribute"].Value?.ToString());
        }

        // each product row's unit: the file's for a column saved by RC, else the one picked, else the product's
        private void ShowUnits()
        {
            MapUnits.Shown Own = MapUnits.OfProducts();
            for (int Row = 0; Row < dgvMapping.Rows.Count; Row++)
            {
                int i = RowProduct(Row);
                if (i >= 0)
                {
                    string Column = dgvMapping.Rows[Row].Cells["ShapeFileAttribute"].Value?.ToString() ?? "";
                    bool RCmap = FileUnits.TryGetValue(Column, out string FileUnit);
                    FromFile[i] = RCmap && FileUnit != "" && FileUnit != MapUnits.Unknown;
                    if (FromFile[i]) ImportUnits.Set(i, FileUnit, 1, FileUnit);
                    else if (Chosen[i].HasValue) ImportUnits.Set(i, Chosen[i].Value.Unit, Chosen[i].Value.Coverage);
                    else if (RCmap) ImportUnits.Set(i, "", 1, "");      // saved without a known unit: it has to be picked
                    else ImportUnits.Set(i, Own.Metric[i], Own.Factors[i], Own.Text[i]);

                    DataGridViewCell Cell = dgvMapping.Rows[Row].Cells["RateUnit"];
                    Cell.Value = ImportUnits.Text[i] != "" ? ImportUnits.Text[i] : Lang.lgMapUnitPick;
                    Cell.Style.ForeColor = ImportUnits.Text[i] != "" && WrongType(i) ? Color.Red : SystemColors.ControlText;
                    Cell.Style.SelectionForeColor = Cell.Style.ForeColor;
                    Cell.Style.SelectionBackColor = SystemColors.Window;
                    Cell.Style.BackColor = FromFile[i] ? SystemColors.Control : SystemColors.Window;
                    if (FromFile[i]) Cell.Style.SelectionBackColor = SystemColors.Control;
                }
            }
            ShowStepUnit();
        }

        // the zone step is in the selected product's rates, as the file has them
        private void ShowStepUnit()
        {
            int i = cboProduct.SelectedIndex;
            lbAreaStep.Text = i >= 0 ? ImportUnits.Text[i] : "";
        }

        // the map won't be used for the product. A product that never had a unit takes the import's
        private bool WrongType(int ProductID)
        {
            return clsIsobusProducts.UnitPicked(ProductID) && ImportUnits.Metric[ProductID] != MapUnits.UnitOf(Core.Products.Item(ProductID));
        }

        private void PickUnit(int ProductID)
        {
            if (!FromFile[ProductID])
            {
                clsProduct Prd = Core.Products.Item(ProductID);
                QuantityUnits Unit = Chosen[ProductID]?.Unit ?? Prd.QuantityUnit;
                byte Coverage = Chosen[ProductID]?.Coverage ?? Prd.CoverageUnits;
                using (var Dlg = new frmMapUnit((char)('A' + ProductID) + ", " + Prd.ProductName, 0, Unit, Coverage))
                {
                    if (Dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        Chosen[ProductID] = (Dlg.Coverage, Dlg.Unit);
                        ShowUnits();
                    }
                }
            }
        }

        // every product with rates has a unit, and the operator knows which ones the map won't be used for
        private bool UnitsOK(List<MapZone> Zones)
        {
            bool Result = true;
            List<int> Used = Enumerable.Range(0, ZoneFields.Products.Length).Where(i => HasRates(Zones, i)).ToList();
            List<int> NoUnit = Used.Where(i => ImportUnits.Text[i] == "").ToList();
            List<int> Wrong = Used.Where(i => WrongType(i)).ToList();
            if (NoUnit.Count > 0)
            {
                Props.ShowMessage(string.Format(Lang.lgImportPickUnits, string.Join(", ", NoUnit.Select(i => (char)('A' + i)))), Lang.lgMapUnitsTitle, 10000);
                Result = false;
            }
            else if (Wrong.Count > 0)
            {
                string Lines = string.Join("\n", Wrong.Select(i => string.Format(Lang.lgMapUnitsLine, (char)('A' + i),
                    Core.Products.Item(i).ProductName, ImportUnits.Text[i], Core.Products.Item(i).RateUnitText())));
                using (var Dlg = new frmMsgBox(Lang.lgImportWrongType + "\n\n" + Lines, Lang.lgMapUnitsTitle))
                {
                    Dlg.ShowDialog();
                    Result = Dlg.Result;
                }
            }
            return Result;
        }

        // ISOBUS mode: a product that never had a unit takes the one picked for its rates, as on the map page
        private void SetNewProductUnits(List<MapZone> Zones)
        {
            for (int i = 0; i < ZoneFields.Products.Length; i++)
            {
                if (HasRates(Zones, i) && !FromFile[i] && Chosen[i].HasValue && !clsIsobusProducts.UnitPicked(i))
                {
                    clsIsobusProducts.PickUnit(i, Chosen[i].Value.Coverage, Chosen[i].Value.Unit);
                }
            }
        }

        // a column chosen in the list counts at once, not when the cell is left
        private void dgvMapping_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            if (dgvMapping.IsCurrentCellDirty && dgvMapping.CurrentCell is DataGridViewComboBoxCell) dgvMapping.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void dgvMapping_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (rbShapefile.Checked && e.RowIndex >= 0 && dgvMapping.Columns[e.ColumnIndex].Name == "ShapeFileAttribute")
            {
                _simplifiedZones = null;    // adjusted from another column, maybe in another unit
                ShowUnits();
            }
        }

        #endregion units (Map_Units_Design.md)

        private void RebuildMapZones()
        {
            attributeMapping = new Dictionary<string, string>();
            var defaultRates = new Dictionary<string, double>();
            foreach (DataGridViewRow row in dgvMapping.Rows)
            {
                var predefined = row.Cells["PredefinedAttribute"].Value?.ToString();
                var shapefileAttribute = row.Cells["ShapefileAttribute"].Value?.ToString();
                if (!string.IsNullOrEmpty(predefined) && !string.IsNullOrEmpty(shapefileAttribute))
                    attributeMapping[predefined] = shapefileAttribute;

                // fallback rate for zones missing the mapped attribute; 0 is the
                // built-in fallback, so only non-zero defaults need passing through
                var defVal = row.Cells["DefaultRate"].Value?.ToString();
                if (!string.IsNullOrEmpty(predefined) && double.TryParse(defVal, out double def) && def != 0)
                    defaultRates[predefined] = def;
            }
            var shapefileHelper = new ShapefileHelper();
            _mapZones = shapefileHelper.CreateZoneList(selectedShapefilePath, attributeMapping, defaultRates);
            _simplifiedZones = null;
            _importedZoneCount = _mapZones.Count;
        }

        private void BuildFromShapefile()
        {
            RebuildMapZones();
            AutoSelectProduct();
        }

        private async Task SelectXmlFileAsync()
        {
            string path;
            using (var ofd = new OpenFileDialog { Title = "Open prescription XML.", Filter = "XML files (*.xml)|*.xml" })
            {
                if (ofd.ShowDialog() != DialogResult.OK) return;
                path = ofd.FileName;
            }

            btnBuild.Enabled = false;
            btnAdjust.Enabled = false;
            btnSave.Enabled = false;
            var importMsg = Props.ShowMessageForm("Importing...", "Import", 20000);

            List<MapZone> zones = null;
            string[] layerNames = null;
            try
            {
                (zones, layerNames) = await Task.Run(() =>
                {
                    var z = AgGrowXmlParser.Parse(path, out string[] names);
                    return (z, names);
                });
            }
            finally
            {
                if (!importMsg.IsDisposed) importMsg.Close();
                btnBuild.Enabled = true;
                btnAdjust.Enabled = true;
                btnSave.Enabled = true;
            }

            _mapZones = zones;
            _xmlLayerNames = layerNames;
            _simplifiedZones = null;
            _importedZoneCount = _mapZones?.Count ?? 0;
            ResetUnits();
            tbName.Text = Path.GetFileNameWithoutExtension(path);
            dgvMapping.Rows.Clear();
            ShowXmlLayerNames();
            AutoSelectProduct();
        }

        private void LoadShapefileAttributes(DataGridView DGV)
        {
            var shapefileHelper = new ShapefileHelper();
            var shapefileAttributes = shapefileHelper.GetShapefileAttributes(selectedShapefilePath);
            var numericVarying = shapefileHelper.GetNumericVaryingAttributes(selectedShapefilePath);
            FileUnits = shapefileHelper.GetRateUnits(selectedShapefilePath);
            ResetUnits();

            if (DGV.Columns["ShapefileAttribute"] is DataGridViewComboBoxColumn bx)
            {
                bx.Items.Clear();
                bx.Items.AddRange(shapefileAttributes.ToArray());
            }

            var predefinedAttributes = new[] { ZoneFields.Name, ZoneFields.ProductA, ZoneFields.ProductB, ZoneFields.ProductC, ZoneFields.ProductD, ZoneFields.ProductE, ZoneFields.Color };
            var productFields = new HashSet<string>(ZoneFields.Products);
            var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            DGV.Rows.Clear();

            foreach (var predefined in predefinedAttributes)
            {
                string matched = shapefileAttributes
                    .FirstOrDefault(attr => string.Equals(attr, predefined, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

                // a map saved by RC: its rate column for the product, with its unit
                int Product = Array.IndexOf(ZoneFields.Products, predefined);
                if (Product >= 0 && FileUnits.ContainsKey(ZoneFields.RateColumns[Product])) matched = ZoneFields.RateColumns[Product];

                if (string.IsNullOrEmpty(matched) && FileUnits.Count == 0 && Product >= 0 && predefined != ZoneFields.ProductE)
                    matched = numericVarying.FirstOrDefault(attr => !claimed.Contains(attr)) ?? string.Empty;

                if (!string.IsNullOrEmpty(matched))
                    claimed.Add(matched);

                if (productFields.Contains(predefined))
                {
                    DGV.Rows.Add(predefined, matched, 0d);
                }
                else
                {
                    DGV.Rows.Add(predefined, matched);
                }
            }
            ShowUnits();
        }

        private void SelectShapefile(DataGridView DGV)
        {
            using (var ofd = new OpenFileDialog { Title = "Open shape file.", Filter = "Shapefiles (*.shp)|*.shp" })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    selectedShapefilePath = ofd.FileName;
                    tbName.Text = Path.GetFileNameWithoutExtension(selectedShapefilePath);
                    tbName.SelectionStart = tbName.Text.Length;
                    tbName.SelectionLength = 0;
                    tbName.ScrollToCaret();
                    LoadShapefileAttributes(DGV);
                }
            }
        }

        private void OfferProductNameUpdate(string prescriptionPath)
        {
            int rateProducts = Props.MaxProducts - 2;
            var newNames = new string[rateProducts];
            bool hasNames = false;

            if (rbXML.Checked && _xmlLayerNames != null)
            {
                for (int i = 0; i < rateProducts; i++)
                    newNames[i] = i < _xmlLayerNames.Length ? _xmlLayerNames[i] : null;
                hasNames = newNames.Any(n => !string.IsNullOrEmpty(n));
            }
            else if (rbShapefile.Checked && attributeMapping != null)
            {
                for (int i = 0; i < rateProducts; i++)
                {
                    string key = ZoneFields.Products[i];
                    newNames[i] = attributeMapping.TryGetValue(key, out string attr) && !ZoneFields.RateColumns.Contains(attr) ? attr : null;     // RateA isn't a name
                }
                hasNames = newNames.Any(n => !string.IsNullOrEmpty(n));
            }

            if (hasNames)
            {
                var summary = string.Join("\r\n", newNames
                    .Select((n, i) => string.Format("{0}: {1}", (char)('A' + i),
                        string.IsNullOrEmpty(n) ? "(default)" : n)));

                bool confirmed;
                using (var dlg = new frmMsgBox(
                    string.Format("Update product names from this prescription?\r\n\r\n{0}", summary),
                    "Product Names"))
                {
                    dlg.ShowDialog();
                    confirmed = dlg.Result;
                }

                if (confirmed)
                {
                    for (int i = 0; i < rateProducts && i < Core.Products.Items.Count; i++)
                    {
                        Core.Products.Items[i].ProductName = newNames[i] ?? string.Empty;
                        Core.Products.Items[i].Save();
                    }
                    Application.OpenForms.OfType<frmMap>().FirstOrDefault()?.LoadProductNames();
                }
            }
        }

        private void dgvMapping_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            try
            {
                if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && dgvMapping.Columns[e.ColumnIndex].Name == "RateUnit" && RowProduct(e.RowIndex) >= 0)
                {
                    PickUnit(RowProduct(e.RowIndex));
                }

                // default-rate keypad, product rows only - Name/Color have no fallback rate
                if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && dgvMapping.Columns[e.ColumnIndex].Name == "DefaultRate")
                {
                    var productFields = new HashSet<string>(ZoneFields.Products);
                    string predefined = dgvMapping.Rows[e.RowIndex].Cells["PredefinedAttribute"].Value?.ToString();
                    if (!string.IsNullOrEmpty(predefined) && productFields.Contains(predefined))
                    {
                        string val = dgvMapping.Rows[e.RowIndex].Cells[e.ColumnIndex].EditedFormattedValue.ToString();
                        double.TryParse(val, out double current);
                        using (var form = new AgOpenGPS.FormNumeric(0, 9999, current))
                        {
                            form.Text = "Default rate";
                            if (form.ShowDialog() == DialogResult.OK)
                                dgvMapping.Rows[e.RowIndex].Cells[e.ColumnIndex].Value = form.ReturnValue;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmImport/dgvMapping_CellClick: " + ex.Message);
            }
        }

        private void SetLanguage()
        {
            dgvMapping.Columns[0].HeaderText = Lang.lgZoneAttributes;
            dgvMapping.Columns[1].HeaderText = Lang.lgShapefileAttributes;
            dgvMapping.Columns["RateUnit"].HeaderText = Lang.lgImportUnit;
        }

        private void tbMinZoneSize_Enter(object sender, EventArgs e)
        {
            double.TryParse(tbMinZoneSize.Text, out double current);
            using (var form = new AgOpenGPS.FormNumeric(0, 50, current))
            {
                form.Text = string.Format("Min zone size ({0})", lbArea.Text);
                if (form.ShowDialog() == DialogResult.OK)
                    tbMinZoneSize.Text = form.ReturnValue.ToString("N1");
            }
        }

        private void tbNumZones_Enter(object sender, EventArgs e)
        {
            double.TryParse(tbNumZones.Text, out double current);
            using (var form = new AgOpenGPS.FormNumeric(2, 20, current))
            {
                form.Text = "Number of zones (2-20)";
                if (form.ShowDialog() == DialogResult.OK)
                    tbNumZones.Text = ((int)form.ReturnValue).ToString();
            }
        }

        private void tbStep_Enter(object sender, EventArgs e)
        {
            double.TryParse(tbStep.Text, out double current);
            using (var form = new AgOpenGPS.FormNumeric(0, 9999, current))
            {
                form.Text = "Min rate step between zones";
                if (form.ShowDialog() == DialogResult.OK)
                    tbStep.Text = form.ReturnValue.ToString("N0");
            }
        }
    }
}
