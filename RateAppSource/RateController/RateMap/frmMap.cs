using AgOpenGPS;
using GMap.NET;
using RateController.Classes;
using RateController.Classes.Isobus;
using RateController.Language;
using RateController.RateMap;
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;

namespace RateController.Forms
{
    public partial class frmMap : Form
    {

        private const double BASE_PAN_DISTANCE_MILES = 2;
        private bool EditInProgress = false;
        private MapUnits.Shown cShown;      // the units the rate boxes were filled in
        private Label[] UnitLabels;
        private TextBox[] RateBoxes;
        private bool Initializing = true;
        private bool IsShutDown = false;
        private int MainLeft = 0;
        private int MainTop = 0;
        private int MaxZoom = 10;
        private int MinViewLeft = 0;
        private int MinViewTop = 0;
        private int MinZoom = 10;
        private System.Drawing.Point MouseDownLocation;
        private bool UseMaxView = false;

        public frmMap()
        {
            InitializeComponent();
        }

        public void SetSelectedColor(Color color)
        {
            colorComboBox.SelectedIndex = 1;
            for (int i = 0; i < colorComboBox.Items.Count; i++)
            {
                if (colorComboBox.Items[i] is Color itemColor && itemColor == color)
                {
                    colorComboBox.SelectedIndex = i;
                    break;
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            // Draw a 1px border inside the client area so it's not hidden by the non-client frame
            var rect = this.ClientRectangle;
            if (rect.Width <= 0 || rect.Height <= 0) return;

            Color borderColor = Properties.Settings.Default.DisplayForeColour;
            int borderWidth = 1;

            ControlPaint.DrawBorder(
                e.Graphics,
                rect,
                borderColor, borderWidth, ButtonBorderStyle.Solid,
                borderColor, borderWidth, ButtonBorderStyle.Solid,
                borderColor, borderWidth, ButtonBorderStyle.Solid,
                borderColor, borderWidth, ButtonBorderStyle.Solid
            );
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Ensure border repaints correctly after layout or size changes
            this.Invalidate();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            SetEditMode(false, true);
            MapController.ZnOverlays.ResetMarkers();
            UpdateForm();
        }

        private void btnCentre_Click(object sender, EventArgs e)
        {
            MapController.CenterMap();
        }

        private void btnClose_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void btnCopy_Click(object sender, EventArgs e)
        {
            try
            {
                Job JB = JobManager.CurrentJob;
                if (JB != null && JB.FieldID >= 0)
                {
                    var GetInput = new frmInput("File Name?", "Copy Prescription", true);
                    GetInput.ShowDialog();
                    bool Result = GetInput.Result;
                    string Fname = GetInput.InputValue;
                    GetInput.Close();

                    if (Result)
                    {
                        ParcelManager.EnsureFieldFolders(JB.FieldID);
                        string Folder = ParcelManager.MapsFolder(JB.FieldID);
                        string OldName = Path.GetFileNameWithoutExtension(lbRx.SelectedItem?.ToString());
                        string NewName = Path.GetFileName(Fname);

                        foreach (string file in Directory.GetFiles(Folder, OldName + ".*"))
                        {
                            string ext = Path.GetExtension(file); // keeps .txt, .pdf, etc.
                            string dest = Path.Combine(Folder, NewName + ext);

                            File.Copy(file, dest, overwrite: true);
                        }

                        Fname = Path.Combine(ParcelManager.MapsFolder(JB.FieldID), Fname + ".shp");
                        JobManager.SetActivePrescription(JB.ID, Path.GetFileName(Fname));
                        UpdateForm();
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/btnCopy_Click: " + ex.Message);
                Props.ShowMessage("Error saving prescription: " + ex.Message, "Save Prescription", 8000, true);
            }
        }

        private void btnDelete_Click(object sender, EventArgs e)
        {
            switch (MapController.State)
            {
                case MapState.EditZones:
                    MapController.ZnOverlays.DeleteLastVertex();
                    break;

                case MapState.Positioning:
                    if (MapController.ZnOverlays.DeleteZone(tbName.Text))
                    {
                        SetEditMode(false, true);
                        UpdateForm();
                    }
                    else
                    {
                        Props.ShowMessage("Zone could not be deleted.");
                    }
                    break;
            }
        }

        private void btnDeleteData_Click(object sender, EventArgs e)
        {
            var Hlp = new frmMsgBox("Confirm Delete all job data?", "Delete File", true);
            Hlp.TopMost = true;

            Hlp.ShowDialog();
            bool Result = Hlp.Result;
            Hlp.Close();
            if (Result)
            {
                MapController.RateCollector.ClearReadings();
                MapController.ZnOverlays.ClearAppliedZones();     // saved coverage in the job's map, or it is drawn again

                // Immediately clear coverage overlay and legend from the map
                MapController.ClearAppliedRatesOverlay();
            }
        }

        private void DeleteKml()
        {
            try
            {
                Job JB = JobManager.CurrentJob;
                if (JB == null || JB.FieldID < 0) return;
                string sel = cbKML.SelectedItem as string;
                if (sel == null || sel == "(none)") return;
                using (var mb = new frmMsgBox("Confirm Delete?", "Delete KML", true))
                {
                    mb.ShowDialog();
                    if (!mb.Result) return;
                }
                if (sel == JB.ActiveKMLfile)
                {
                    JobManager.SetActiveKMLfile(JB.ID, null);
                    MapController.ShowActiveKMLlayer(null);
                }
                string path = Path.Combine(ParcelManager.KmlFolder(JB.FieldID), sel);
                if (Props.IsPathSafe(path)) File.Delete(path);
                UpdateFilesPanel();
            }
            catch (Exception ex) { Props.WriteErrorLog("frmMap/DeleteKml: " + ex.Message); }
        }

        private void ImportElevation()
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job == null || job.FieldID < 0) return;
                using (var dlg = new OpenFileDialog { Title = "Import Elevation File", Filter = "Elevation files (*.csv, Elevation.txt)|*.csv;Elevation*.txt", CheckFileExists = true })
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    ElevationFile log = ElevationFile.IsLog(dlg.FileName) ? new ElevationFile(dlg.FileName) : null;
                    if (log != null && log.Count == 0)
                    {
                        Props.ShowMessage("This file has no elevations. Turn on Elevation Log in AgOpenGPS or AgOpenWeb and drive the field with sections on.", "Import Elevation", 15000);
                        return;
                    }
                    ParcelManager.EnsureFieldFolders(job.FieldID);
                    string destFolder = ParcelManager.ElevationFolder(job.FieldID);
                    string destPath = Path.Combine(destFolder, log != null ? log.CsvName : Path.GetFileName(dlg.FileName));
                    if (File.Exists(destPath))
                    {
                        using (var confirm = new frmMsgBox($"'{Path.GetFileName(destPath)}' already exists. Overwrite?", "Import Elevation", true))
                        {
                            confirm.ShowDialog();
                            if (!confirm.Result) return;
                        }
                    }
                    if (log != null) log.Save(destPath);
                    else File.Copy(dlg.FileName, destPath, true);
                    ParcelManager.SetSelectedElevationPath(job.FieldID, destPath);
                    MapController.ElevationCreator.LoadElevationFile(destPath);
                    if (MapController.ElevationCreator.Enabled) MapController.ElevationCreator.Build();
                    UpdateFilesPanel();
                    if (log != null && !log.Rtk)
                    {
                        Props.ShowMessage("Less than half of this file was logged with RTK. The elevations may not be accurate.", "Import Elevation", 15000);
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/ImportElevation: " + ex.Message);
                Props.ShowMessage("Error importing elevation: " + ex.Message, "Import Elevation", 8000, true);
            }
        }

        private void DeleteElevation()
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job == null || job.FieldID < 0) return;
                string sel = cbElevation.SelectedItem as string;
                if (sel == null || sel == "(none)") return;
                using (var mb = new frmMsgBox("Confirm Delete?", "Delete Elevation", true))
                {
                    mb.ShowDialog();
                    if (!mb.Result) return;
                }
                string path = Path.Combine(ParcelManager.ElevationFolder(job.FieldID), sel);
                if (!Props.IsPathSafe(path)) return;
                string selected = ParcelManager.SelectedElevationPath(job.FieldID);
                if (selected != null && string.Equals(Path.GetFileName(selected), sel, StringComparison.OrdinalIgnoreCase))
                    ParcelManager.SetSelectedElevationPath(job.FieldID, null);
                File.Delete(path);
                MapController.ElevationCreator.LoadElevationFile(ParcelManager.ElevationPath(job.FieldID));
                if (MapController.ElevationCreator.Enabled) MapController.ElevationCreator.Build();
                UpdateFilesPanel();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/DeleteElevation: " + ex.Message);
                Props.ShowMessage("Error deleting elevation: " + ex.Message, "Delete Elevation", 8000, true);
            }
        }

        private void ImportEC()
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job == null || job.FieldID < 0) return;
                using (var dlg = new OpenFileDialog { Title = "Import EC File", Filter = "CSV files (*.csv)|*.csv", CheckFileExists = true })
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    ParcelManager.EnsureFieldFolders(job.FieldID);
                    string destPath = Path.Combine(ParcelManager.EcFolder(job.FieldID), Path.GetFileName(dlg.FileName));
                    if (File.Exists(destPath))
                    {
                        using (var confirm = new frmMsgBox($"'{Path.GetFileName(destPath)}' already exists. Overwrite?", "Import EC", true))
                        { confirm.ShowDialog(); if (!confirm.Result) return; }
                    }
                    File.Copy(dlg.FileName, destPath, true);
                    ParcelManager.SetSelectedEcPath(job.FieldID, destPath);
                    UpdateFilesPanel();
                }
            }
            catch (Exception ex) { Props.WriteErrorLog("frmMap/ImportEC: " + ex.Message); }
        }

        private void DeleteEC()
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job == null || job.FieldID < 0) return;
                string sel = cbEC.SelectedItem as string;
                if (sel == null || sel == "(none)") return;
                using (var mb = new frmMsgBox("Confirm Delete?", "Delete EC", true)) { mb.ShowDialog(); if (!mb.Result) return; }
                string path = Path.Combine(ParcelManager.EcFolder(job.FieldID), sel);
                if (Props.IsPathSafe(path)) File.Delete(path);
                ParcelManager.SetSelectedEcPath(job.FieldID, null);
                UpdateFilesPanel();
            }
            catch (Exception ex) { Props.WriteErrorLog("frmMap/DeleteEC: " + ex.Message); }
        }

        private void btnDeleteRx_Click(object sender, EventArgs e)
        {
            try
            {
                if (lbRx.SelectedItem.ToString() == "Zones.shp")
                {
                    Props.ShowMessage("Can not delete.", "Help", 10000);
                }
                else
                {
                    var MB = new frmMsgBox("Confirm Delete?", "Help", true);
                    MB.ShowDialog();
                    bool Result = MB.Result;
                    MB.Close();
                    if (Result)
                    {
                        Job JB = JobManager.CurrentJob;
                        if (JB != null && JB.FieldID >= 0)
                        {
                            ParcelManager.EnsureFieldFolders(JB.FieldID);
                            string Folder = ParcelManager.MapsFolder(JB.FieldID);
                            string OldName = Path.GetFileNameWithoutExtension(lbRx.SelectedItem?.ToString());
                            if (Props.IsPathSafe(Folder))
                            {
                                foreach (var file in Directory.GetFiles(Folder))
                                {
                                    if (Path.GetFileNameWithoutExtension(file).Equals(OldName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        File.Delete(file);
                                    }
                                }
                            }
                        }
                        lbRx.SelectedItem = "Zones.shp";
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/btnDeleteRx_Click: " + ex.Message);
                Props.ShowMessage("Error deleting prescription: " + ex.Message, "Delete Prescription", 8000, true);
            }
        }

        private void btnFiles_Click(object sender, EventArgs e)
        {
            Form fs = Props.IsFormOpen("frmZoneList");

            if (fs == null)
            {
                fs = new frmZoneList();
                fs.ShowDialog();
            }
            fs.Focus();

            UpdateForm();
        }

        private void DeleteYield()
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job == null || job.FieldID < 0) return;
                string sel = cbYield.SelectedItem as string;
                if (sel == null || sel == "(none)") return;
                using (var mb = new frmMsgBox("Confirm Delete?", "Delete Yield", true))
                {
                    mb.ShowDialog();
                    if (!mb.Result) return;
                }
                string currentPath = ParcelManager.SelectedYieldPath(job.FieldID);
                if (currentPath != null && string.Equals(Path.GetFileName(currentPath), sel, StringComparison.OrdinalIgnoreCase))
                    ParcelManager.SetSelectedYieldPath(job.FieldID, null);
                string path = Path.Combine(ParcelManager.YieldFolder(job.FieldID), sel);
                if (Props.IsPathSafe(path)) File.Delete(path);
                UpdateFilesPanel();
                MapController.YieldCreator.LoadData();
                if (MapController.YieldCreator.Enabled) MapController.YieldCreator.Build();
            }
            catch (Exception ex) { Props.WriteErrorLog("frmMap/DeleteYield: " + ex.Message); }
        }

        private void btnExportRx_Click(object sender, EventArgs e)
        {
            try
            {
                Job JB = JobManager.CurrentJob;
                if (JB != null && JB.FieldID >= 0 && lbRx.SelectedIndex >= 0)
                {
                    string Folder = ParcelManager.MapsFolder(JB.FieldID);
                    string OldName = Path.GetFileNameWithoutExtension(lbRx.SelectedItem?.ToString());
                    using (var saveFileDialog = new SaveFileDialog())
                    {
                        saveFileDialog.Title = "Save Shapefile As";
                        saveFileDialog.Filter = "Shapefile (*.shp)|*.shp|All Files (*.*)|*.*";
                        saveFileDialog.DefaultExt = "shp";
                        saveFileDialog.FileName = OldName + ".shp";

                        if (saveFileDialog.ShowDialog() == DialogResult.OK)
                        {
                            string NewFolder = Path.GetDirectoryName(saveFileDialog.FileName);
                            string NewName = Path.GetFileNameWithoutExtension(saveFileDialog.FileName);

                            foreach (string file in Directory.GetFiles(Folder, OldName + ".*"))
                            {
                                string ext = Path.GetExtension(file); // keeps .txt, .pdf, etc.
                                string dest = Path.Combine(NewFolder, NewName + ext);

                                File.Copy(file, dest, overwrite: true);
                            }

                            string ImageName = Path.Combine(NewFolder, NewName + ".png");
                            MapController.SaveMapImage(ImageName);
                            Props.ShowMessage("File saved successfully", "Save", 5000);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/btnExportRx_Click: " + ex.Message);
                Props.ShowMessage("Error saving shapefile: " + ex.Message, "Save", 10000, true);
            }
        }

        private void btnHelp_Click(object sender, EventArgs e)
        {
            string exeDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string FileName = exeDirectory + "Help\\frmMap.pdf";

            try
            {
                if (File.Exists(FileName))
                {
                    Process.Start(new ProcessStartInfo { FileName = FileName, UseShellExecute = true });
                }
                else
                {
                    Props.ShowMessage("No help available.");
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/bthHelp_Click: " + ex.Message);
            }
        }

        // ── Import / Delete buttons, one pair per file type ───────────────────────

        private void btnImportKML_Click(object sender, EventArgs e) => ImportKml();
        private void btnImportYield_Click(object sender, EventArgs e) => ImportYield();
        private void btnImportElevation_Click(object sender, EventArgs e) => ImportElevation();
        private void btnImportEC_Click(object sender, EventArgs e) => ImportEC();

        private void btnDeleteKML_Click(object sender, EventArgs e) => DeleteKml();
        private void btnDeleteYield_Click(object sender, EventArgs e) => DeleteYield();
        private void btnDeleteElevation_Click(object sender, EventArgs e) => DeleteElevation();
        private void btnDeleteEC_Click(object sender, EventArgs e) => DeleteEC();

        // ── Import helpers ────────────────────────────────────────────────────

        private void ImportKml()
        {
            Job JB = JobManager.CurrentJob;
            if (JB == null || JB.FieldID < 0)
            {
                Props.ShowMessage("No field selected.", "Import Boundary", 4000, false);
                return;
            }

            using (var ofd = new OpenFileDialog
            {
                Title = @"Import Field Boundary  —  AOG field folder: AgOpenGPS\Fields\[FieldName]",
                Filter = "AOG Field KML (Field.kml)|Field.kml" +
                         "|AOG Boundary (Boundary.txt)|Boundary.txt" +
                         "|Any KML (*.kml)|*.kml"
            })
            {
                if (ofd.ShowDialog() != DialogResult.OK) return;

                bool success;
                string destFileName;

                switch (ofd.FilterIndex)  // 1-based
                {
                    case 1:  // AOG Field.kml — extract Boundaries polygon, strip all other content
                        destFileName = "Field.kml";
                        success = ImportProcessedKml(BoundaryKmlExtractor.ExtractAogBoundaryPolygon(ofd.FileName), destFileName);
                        break;

                    case 2:  // AOG Boundary.txt — convert easting/northing to lat/lon via Field.txt origin
                        destFileName = "boundary.kml";
                        success = ImportProcessedKml(BoundaryKmlExtractor.ConvertAogBoundaryTxt(ofd.FileName), destFileName);
                        break;

                    default:  // Generic KML — existing path unchanged
                        destFileName = Path.GetFileName(ofd.FileName);
                        success = MapController.AddKmlLayer(ofd.FileName);
                        break;
                }

                if (success)
                {
                    JobManager.SetActiveKMLfile(JB.ID, destFileName);
                    UpdateFilesPanel();
                    ckKML.Checked = true;
                }
            }
        }

        // Writes kmlContent to a temp file, lets AddKmlLayer copy it into the field's KmlFolder,
        // then deletes the temp file. Returns false if kmlContent is null (extraction failed).
        private static bool ImportProcessedKml(string kmlContent, string destFileName)
        {
            if (string.IsNullOrEmpty(kmlContent)) return false;
            string tempPath = Path.Combine(Path.GetTempPath(), destFileName);
            try
            {
                File.WriteAllText(tempPath, kmlContent, Encoding.UTF8);
                return MapController.AddKmlLayer(tempPath);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/ImportProcessedKml: " + ex.Message);
                return false;
            }
            finally
            {
                try { File.Delete(tempPath); } catch { }
            }
        }

        private void btnImportRx_Click(object sender, EventArgs e)
        {
            Form fs = Props.IsFormOpen("frmImport");
            if (fs == null)
            {
                fs = new frmImport();
                fs.ShowDialog();
            }
            else
            {
                fs.Focus();
            }
            UpdateForm();
        }

        private void ImportYield()
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job == null || job.FieldID < 0) return;

                using (var dlg = new OpenFileDialog
                {
                    Title = "Import Yield File",
                    Filter = "CSV files (*.csv)|*.csv",
                    CheckFileExists = true
                })
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return;

                    string destFolder = ParcelManager.YieldFolder(job.FieldID);
                    ParcelManager.EnsureFieldFolders(job.FieldID);
                    string destPath = Path.Combine(destFolder, Path.GetFileName(dlg.FileName));

                    if (File.Exists(destPath))
                    {
                        using (var confirm = new frmMsgBox($"'{Path.GetFileName(destPath)}' already exists. Overwrite?", "Import Yield", true))
                        {
                            confirm.TopMost = true;
                            confirm.ShowDialog();
                            if (!confirm.Result) return;
                        }
                    }

                    File.Copy(dlg.FileName, destPath, true);

                    // Check for non-zero elevation data in the yield file
                    bool hasElevation = false;
                    string[] lines = File.ReadAllLines(dlg.FileName);
                    for (int i = 1; i < lines.Length && !hasElevation; i++)
                    {
                        string[] parts = lines[i].Split(',');
                        if (parts.Length >= 6 &&
                            double.TryParse(parts[5], System.Globalization.NumberStyles.Number,
                                System.Globalization.CultureInfo.InvariantCulture, out double el) &&
                            Math.Abs(el) > 0.01)
                        {
                            hasElevation = true;
                        }
                    }

                    if (hasElevation)
                    {
                        using (var ask = new frmMsgBox("Yield file contains elevation data. Extract to Elevation.csv?", "Import Yield", true))
                        {
                            ask.TopMost = true;
                            ask.ShowDialog();
                            if (ask.Result)
                            {
                                string elevFolder = ParcelManager.ElevationFolder(job.FieldID);
                                string elevPath = Path.Combine(elevFolder, "Elevation.csv");
                                string bakPath = Path.Combine(elevFolder, "Elevation.bak");

                                if (File.Exists(elevPath))
                                    File.Copy(elevPath, bakPath, true);

                                var sb = new System.Text.StringBuilder();
                                sb.AppendLine("Lat,Lon,Elevation");
                                for (int i = 1; i < lines.Length; i++)
                                {
                                    string[] parts = lines[i].Split(',');
                                    if (parts.Length < 6) continue;
                                    if (!double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                                            System.Globalization.CultureInfo.InvariantCulture, out double lat)) continue;
                                    if (!double.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                                            System.Globalization.CultureInfo.InvariantCulture, out double lon)) continue;
                                    if (!double.TryParse(parts[5], System.Globalization.NumberStyles.Number,
                                            System.Globalization.CultureInfo.InvariantCulture, out double el)) continue;
                                    sb.AppendLine($"{lat.ToString(System.Globalization.CultureInfo.InvariantCulture)},{lon.ToString(System.Globalization.CultureInfo.InvariantCulture)},{el.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                                }
                                File.WriteAllText(elevPath, sb.ToString());
                            }
                        }
                    }

                    ParcelManager.SetSelectedYieldPath(job.FieldID, destPath);
                    MapController.YieldCreator.LoadData();
                    if (MapController.YieldCreator.Enabled) MapController.YieldCreator.Build();
                    UpdateFilesPanel();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/ImportYield: " + ex.Message);
                Props.ShowMessage("Error importing yield: " + ex.Message, "Import Yield", 8000, true);
            }
        }


        private void btnMinimize_Click(object sender, EventArgs e)
        {
            SetMaxView(false);
        }

        private void btnNew_Click(object sender, EventArgs e)
        {
            try
            {
                Job JB = JobManager.CurrentJob;
                if (JB != null && JB.FieldID >= 0)
                {
                    var GetInput = new frmInput("File Name?", "New Prescription", true);
                    GetInput.ShowDialog();
                    bool Result = GetInput.Result;
                    string Fname = GetInput.InputValue;
                    GetInput.Close();

                    if (Result)
                    {
                        MapController.NewPrescription(Fname);
                        UpdateForm();
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/btnNew_Click: " + ex.Message);
                Props.ShowMessage("Error creating prescription: " + ex.Message, "New Prescription", 8000, true);
            }
        }

        private void btnOK_Click(object sender, EventArgs e)
        {
            double RateA = double.TryParse(tbP1.Text, out double p1) ? p1 : 0;
            double RateB = double.TryParse(tbP2.Text, out double p2) ? p2 : 0;
            double RateC = double.TryParse(tbP3.Text, out double p3) ? p3 : 0;
            double RateD = double.TryParse(tbP4.Text, out double p4) ? p4 : 0;
            double RateE = double.TryParse(tbP5.Text, out double p5) ? p5 : 0;

            Color SelectedColor = (Color)(colorComboBox.SelectedItem ?? Color.Blue);

            int Error = 0;
            bool EditSaved = false;
            if (ckNew.Checked)
            {
                EditSaved = MapController.ZnOverlays.CreateZone(tbName.Text, RateA, RateB, RateC, RateD, RateE, cShown, SelectedColor, out Error);
            }
            else
            {
                EditSaved = MapController.ZnOverlays.EditZone(tbName.Text, RateA, RateB, RateC, RateD, RateE, cShown, SelectedColor, out Error);
            }

            if (EditSaved)
            {
                SetEditMode(false, true);
                MapController.SaveMap();
                UpdateForm();
            }
            else
            {
                string Message = "Could not save the changes.";
                switch (Error)
                {
                    case 1:
                        Message += "\n\nDuplicate name.";
                        break;

                    case 2:
                        Message += "\n\nNot enough points.";
                        break;

                    case 3:
                        Message += "\n\nZone not found.";
                        break;

                    default:
                        break;
                }
                Props.ShowMessage(Message);
            }
        }

        private void btnGenerateTestYield_Click(object sender, EventArgs e)
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job == null || job.FieldID < 0) return;

                var kmlFiles = ParcelManager.GetKmlFiles(job.FieldID);
                if (kmlFiles.Count == 0)
                {
                    Props.ShowMessage("No KML file found for this field.", "Generate Test Yield", 5000, true);
                    return;
                }

                string kmlFullPath = Path.Combine(ParcelManager.KmlFolder(job.FieldID), kmlFiles[0]);
                if (!TryGetKmlBounds(kmlFullPath, out double minLat, out double maxLat, out double minLng, out double maxLng))
                {
                    Props.ShowMessage("Could not read KML polygon bounds.", "Generate Test Yield", 5000, true);
                    return;
                }

                string yieldPath = Path.Combine(ParcelManager.YieldFolder(job.FieldID), "TestYield.csv");
                YieldOverlayCreator.GenerateTestData(yieldPath, minLat, maxLat, minLng, maxLng);

                ParcelManager.SetSelectedYieldPath(job.FieldID, yieldPath);
                UpdateFilesPanel();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/btnGenerateTestYield_Click: " + ex.Message);
                Props.ShowMessage("Error generating test yield: " + ex.Message, "Generate Test", 8000, true);
            }
        }

        private bool TryGetKmlBounds(string kmlPath, out double minLat, out double maxLat, out double minLng, out double maxLng)
        {
            minLat = maxLat = minLng = maxLng = 0;
            try
            {
                var xdoc = XDocument.Load(kmlPath);
                var ns = XNamespace.Get("http://www.opengis.net/kml/2.2");
                var coordEl = xdoc.Descendants(ns + "coordinates").FirstOrDefault();
                if (coordEl == null) return false;

                string[] tokens = coordEl.Value.Trim().Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                minLat = double.MaxValue; maxLat = double.MinValue;
                minLng = double.MaxValue; maxLng = double.MinValue;

                foreach (string token in tokens)
                {
                    string[] parts = token.Split(',');
                    if (parts.Length < 2) continue;
                    if (!double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double lat)) continue;
                    if (!double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double lng)) continue;
                    minLat = Math.Min(minLat, lat);
                    maxLat = Math.Max(maxLat, lat);
                    minLng = Math.Min(minLng, lng);
                    maxLng = Math.Max(maxLng, lng);
                }

                return minLat < maxLat && minLng < maxLng;
            }
            catch { return false; }
        }

        private void btnGenerateTestElevation_Click(object sender, EventArgs e)
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job == null || job.FieldID < 0) return;

                string elevFolder = ParcelManager.ElevationFolder(job.FieldID);
                string elevPath = Path.Combine(elevFolder, "Elevation.csv");
                string bakPath = Path.Combine(elevFolder, "Elevation.bak");

                // Back up existing file before overwriting
                if (File.Exists(elevPath) && !File.Exists(bakPath))
                    File.Copy(elevPath, bakPath);

                // Use current map view as the geographic bounds
                var view = MapController.Map.ViewArea;
                ElevationOverlayCreator.GenerateTestData(
                    elevPath,
                    view.Bottom, view.Top,
                    view.Left, view.Right);

                string ep = ParcelManager.ElevationPath(job.FieldID);
                MapController.ElevationCreator.LoadElevationFile(ep);
                if (MapController.ElevationCreator.Enabled) MapController.ElevationCreator.Build();
                UpdateFilesPanel();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/btnGenerateTestElevation_Click: " + ex.Message);
                Props.ShowMessage("Error generating test elevation: " + ex.Message, "Generate Test", 8000, true);
            }
        }

        private void btnGenerateTestEC_Click(object sender, EventArgs e)
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job == null || job.FieldID < 0) return;

                ParcelManager.EnsureFieldFolders(job.FieldID);
                string ecFolder = ParcelManager.EcFolder(job.FieldID);
                string ecPath = Path.Combine(ecFolder, "EC_Test.csv");

                var view = MapController.Map.ViewArea;
                EcOverlayCreator.GenerateTestData(
                    ecPath,
                    view.Bottom, view.Top,
                    view.Left, view.Right);

                ParcelManager.SetSelectedEcPath(job.FieldID, ecPath);
                MapController.EcCreator.LoadEcFile(ecPath);
                if (MapController.EcCreator.Enabled) MapController.EcCreator.Build();
                UpdateFilesPanel();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/btnGenerateTestEC_Click: " + ex.Message);
                Props.ShowMessage("Error generating test EC: " + ex.Message, "Generate Test", 8000, true);
            }
        }

        private void btnTimeCancel_Click(object sender, EventArgs e)
        {
            Initializing = true;
            LoadTimes();
            Initializing = false;
            SetButtons(false);
        }

        private void btnTimeOK_Click(object sender, EventArgs e)
        {
            double[] times = new double[Props.MaxProducts - 2];
            double tme = 0;
            times[0] = double.TryParse(tbTime1.Text, out tme) ? tme : 0;
            times[1] = double.TryParse(tbTime2.Text, out tme) ? tme : 0;
            times[2] = double.TryParse(tbTime3.Text, out tme) ? tme : 0;
            times[3] = double.TryParse(tbTime4.Text, out tme) ? tme : 0;
            times[4] = double.TryParse(tbTime5.Text, out tme) ? tme : 0;

            MapController.ZnOverlays.LookAheadSeconds = times;

            Initializing = true;
            LoadTimes();
            Initializing = false;
            SetButtons(false);
        }

        private void btnTitleClose_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void btnZoomIn_Click(object sender, EventArgs e)
        {
            MapController.Map.Zoom += 1;
        }

        private void btnZoomOut_Click(object sender, EventArgs e)
        {
            MapController.Map.Zoom -= 1;
        }

        private void cbYield_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (Initializing) return;
            Job job = JobManager.CurrentJob;
            if (job == null || job.FieldID < 0) return;
            string sel = cbYield.SelectedItem as string;
            ParcelManager.SetSelectedYieldPath(job.FieldID, (sel == null || sel == "(none)") ? null : sel);
            MapController.YieldCreator.LoadData();
            if (MapController.YieldCreator.Enabled) MapController.YieldCreator.Build();
            UpdateFilesPanel();
        }

        private void cbElevation_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (Initializing) return;
            Job job = JobManager.CurrentJob;
            if (job == null || job.FieldID < 0) return;
            string sel = cbElevation.SelectedItem as string;
            string path = (sel == null || sel == "(none)")
                ? null
                : Path.Combine(ParcelManager.ElevationFolder(job.FieldID), sel);
            ParcelManager.SetSelectedElevationPath(job.FieldID, path);
            MapController.ElevationCreator.LoadElevationFile(path);
            if (MapController.ElevationCreator.Enabled) MapController.ElevationCreator.Build();
        }

        private void cbEC_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (Initializing) return;
            Job job = JobManager.CurrentJob;
            if (job == null || job.FieldID < 0) return;
            string sel = cbEC.SelectedItem as string;
            string path = (sel == null || sel == "(none)")
                ? null
                : Path.Combine(ParcelManager.EcFolder(job.FieldID), sel);
            ParcelManager.SetSelectedEcPath(job.FieldID, path);
            MapController.EcCreator.LoadEcFile(path);
            if (MapController.EcCreator.Enabled) MapController.EcCreator.Build();
        }

        private void ckEC_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing) MapController.EcCreator.Enabled = ckEC.Checked;
        }

        private void cbKML_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (Initializing) return;
            Job JB = JobManager.CurrentJob;
            if (JB != null && JB.FieldID >= 0)
            {
                string sel = cbKML.SelectedItem as string;
                JobManager.SetActiveKMLfile(JB.ID, sel == "(none)" ? null : sel);
                MapController.ShowActiveKMLlayer(sel == "(none)" ? null : sel);
            }
        }

        private void ChangeMapSize()
        {
            try
            {
                tlpTitle.Visible = !UseMaxView;

                if (pnlMain.Width < 250 && pnlMain.Height < 250)
                {
                    pnlMain.Width = 250;
                    pnlMain.Height = 250;
                }

                if (UseMaxView)
                {
                    // full screen
                    TopMost = false;
                    MapController.Map.Zoom = MaxZoom;

                    this.FormBorderStyle = FormBorderStyle.FixedDialog;

                    pnlTabs.Visible = true;
                    pnlControls.Visible = true;
                    pnlControls2.Visible = true;

                    this.Bounds = Screen.GetWorkingArea(this);
                    pnlMain.Size = new Size(this.ClientSize.Width - 565, this.ClientSize.Height - 28);
                    pnlMain.Location = new System.Drawing.Point(550, 14);

                    pnlMap.Width = pnlMain.Width - VSB.Width;
                    pnlMap.Height = pnlMain.Height - HSB.Height;

                    VSB.Left = pnlMap.Width;
                    VSB.Top = 0;
                    VSB.Height = pnlMain.Height - btnZoomIn.Height;

                    HSB.Left = 0;
                    HSB.Top = pnlMap.Height;
                    HSB.Width = pnlMain.Width - btnZoomIn.Width - btnZoomOut.Width;

                    btnZoomOut.Top = HSB.Top;
                    btnZoomOut.Left = HSB.Width;

                    btnZoomIn.Top = VSB.Height;
                    btnZoomIn.Left = VSB.Left;

                    Core.SetMainDisplay(false);
                    Core.MainForm.MainMini.Left = this.Left + 12;
                    Core.MainForm.MainMini.Top = this.Top + pnlTabs.Top + pnlTabs.Height + 40;
                }
                else
                {
                    // small window
                    TopMost = true;
                    this.Left = MinViewLeft;
                    this.Top = MinViewTop;
                    MapController.Map.Zoom = MinZoom;

                    this.FormBorderStyle = FormBorderStyle.None;

                    pnlTabs.Visible = false;
                    pnlControls.Visible = false;
                    pnlControls2.Visible = false;

                    this.Width = 300;
                    this.Height = 300;

                    // Respect padding so the custom border remains visible
                    tlpTitle.Left = this.Padding.Left;
                    tlpTitle.Top = this.Padding.Top;
                    tlpTitle.Width = this.ClientSize.Width - this.Padding.Horizontal;

                    pnlMain.Location = new System.Drawing.Point(this.Padding.Left, tlpTitle.Bottom);
                    pnlMain.Size = new Size(this.ClientSize.Width - this.Padding.Horizontal, this.ClientSize.Height - tlpTitle.Height - this.Padding.Vertical);
                    pnlMap.Size = pnlMain.Size;

                    Core.SetMainDisplay(true);
                    Core.MainForm.MainMini.Left = MainLeft;
                    Core.MainForm.MainMini.Top = MainTop;
                }

                if (UseMaxView && MapController.ZnOverlays.AppliedOverlayVisible
                    && MapController.ZnOverlays.AppliedOverlay.Polygons.Count > 0)
                {
                    MapController.legendManager.Show();
                }
                else
                {
                    MapController.legendManager.Hide();
                }
                MapController.DisplaySizeUpdate(!UseMaxView);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMaps/ChangeMapSize: " + ex.Message);
            }
        }

        private void ckAutoTune_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing) MapController.ZnOverlays.AutoTune = ckAutoTune.Checked;
        }

        private void ckEdit_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing)
            {
                ckNew.Enabled = !ckEdit.Checked;
                MapController.Positioning = ckEdit.Checked;
                ckEdit.FlatAppearance.BorderSize = ckEdit.Checked ? 1 : 0;
                SetEditMode(ckEdit.Checked);
            }
        }

        private void ckElevation_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing) MapController.ElevationCreator.Enabled = ckElevation.Checked;
        }

        private void btnCreateZones_Click(object sender, EventArgs e)
        {
            Form fs = Props.IsFormOpen("frmCreateZones");
            if (fs == null)
            {
                fs = new frmCreateZones();
                fs.ShowDialog();
            }
            fs.Focus();

            UpdateForm();
        }

        private void ckKML_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing) MapController.SetKmlVisibility(ckKML.Checked);
        }

        private void ckNew_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing)
            {
                ckEdit.Enabled = !ckNew.Checked;
                MapController.EditingZones = ckNew.Checked;
                ckNew.FlatAppearance.BorderSize = ckNew.Checked ? 1 : 0;
                SetEditMode(ckNew.Checked);
                if (ckNew.Checked)
                {
                    EnterDefaultZoneValues();
                    EditInProgress = true;      // a map refresh (a unit change) doesn't put the current zone in the boxes
                }
            }
        }

        private void ckRateData_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing) MapController.ZnOverlays.AppliedOverlayVisible = ckRateData.Checked;
        }

        private void ckLogElevation_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing) Core.ElevationLog.Enabled = ckLogElevation.Checked;
        }

        private void ckRecord_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing)
            {
                MapController.RateCollector.Enabled = ckRecord.Checked;
            }
        }

        // ---- tool distance from the GPS position (Product_Offsets_Edit_List.md M3): behind or ahead, applied at once ----

        private const double FeetPerMetre = 3.28084;

        private void ShowToolDistance()
        {
            bool Was = Initializing;
            Initializing = true;
            double M = clsOffsets.ToolBehindM;
            double Factor = Props.UseMetric ? 1.0 : FeetPerMetre;
            lbToolDistance.Text = Lang.lgToolDistance;
            tbToolDistance.Text = (Math.Abs(M) * Factor).ToString("N1") + (Props.UseMetric ? " m" : " ft");
            ckToolAhead.Checked = M < 0;
            ckToolAhead.Text = M < 0 ? Lang.lgToolAhead : Lang.lgToolBehind;
            Initializing = Was;
        }

        private void tbToolDistance_Enter(object sender, EventArgs e)
        {
            double Factor = Props.UseMetric ? 1.0 : FeetPerMetre;
            bool Ahead = ckToolAhead.Checked;
            double Max = Math.Floor((Ahead ? clsOffsets.MaxToolAheadM : clsOffsets.MaxToolBehindM) * Factor);
            using (var form = new FormNumeric(0, Max, Math.Round(Math.Abs(clsOffsets.ToolBehindM) * Factor, 1)))
            {
                if (form.ShowDialog() == DialogResult.OK)
                {
                    double Metres = Math.Round(form.ReturnValue, 1) / Factor;
                    clsOffsets.ToolBehindM = Ahead ? -Metres : Metres;
                }
            }
            ShowToolDistance();
        }

        private void ckToolAhead_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing)
            {
                double M = Math.Abs(clsOffsets.ToolBehindM);
                if (ckToolAhead.Checked) M = Math.Min(M, clsOffsets.MaxToolAheadM);
                clsOffsets.ToolBehindM = ckToolAhead.Checked ? -M : M;
                ShowToolDistance();
            }
        }

        private void lbToolDistance_Click(object sender, EventArgs e)
        {
            Props.ShowMessage(Lang.lgHintToolDistance, Lang.lgToolDistance, 15000);
        }

        private void ckSatView_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing) MapController.ShowTiles = ckSatView.Checked;
        }


        private void ckYield_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing) MapController.YieldCreator.Enabled = ckYield.Checked;
        }

        private void ckZones_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing) MapController.ZnOverlays.TargetOverlayVisible = ckZones.Checked;
        }

        private void colorComboBox_Click(object sender, EventArgs e)
        {
            if (!Initializing) EditInProgress = true;
        }

        private void colorComboBox_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;

            Color color = (Color)colorComboBox.Items[e.Index];

            e.DrawBackground();

            using (Brush brush = new SolidBrush(color))
            {
                int rectSize = e.Bounds.Height - 2;
                Rectangle rect = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 1, rectSize, rectSize);
                e.Graphics.FillRectangle(brush, rect);
                e.Graphics.DrawRectangle(Pens.Black, rect);
            }

            e.Graphics.DrawString(color.Name, e.Font, Brushes.Black, e.Bounds.X + e.Bounds.Height + 2, e.Bounds.Y);
            e.DrawFocusRectangle();
        }

        private void colorComboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!Initializing) EditInProgress = true;
        }

        private void Core_AppExit(object sender, EventArgs e)
        {
            ShutDown();
        }

        private void Core_ProfileChanged(object sender, EventArgs e)
        {
            UpdateForm();
            LoadProductNames();
        }

        private void EnterDefaultZoneValues()
        {
            int zoneIndex = MapController.ZnOverlays.TargetZoneCount() + 1;
            tbName.Text = "Zone " + zoneIndex.ToString("N0");
            if (zoneIndex < colorComboBox.Items.Count)
                colorComboBox.SelectedIndex = zoneIndex;
            else
                colorComboBox.SelectedIndex = 1;

            // Populate rates from each product's base rate, not the previously selected zone
            double[] baseRates = Core.Products?.BaseRates() ?? new double[ZoneFields.Products.Length];
            cShown = MapController.ZnOverlays.ShownUnits();
            for (int i = 0; i < RateBoxes.Length; i++)
            {
                // no base rate when it isn't in the unit shown: no unit picked, or a map of another type
                bool UseBase = i < baseRates.Length && cShown.Picked[i] && !cShown.Wrong[i];
                RateBoxes[i].Text = (UseBase ? baseRates[i] : 0).ToString("N1");
            }
            ShowUnits(true);
        }

        private void FillPrescriptionsList()
        {
            try
            {
                Job job = JobManager.CurrentJob;
                Parcel parcel = job != null && job.FieldID >= 0 ? ParcelManager.SearchParcel(job.FieldID) : null;

                lbFieldName.Text = "Field: " + (parcel?.Name ?? "(no field)");

                lbRx.Items.Clear();
                lbRx.Items.Add("Zones.shp");
                if (parcel == null)
                {
                    lbRx.SelectedIndex = 0;
                }
                else
                {
                    foreach (string rx in ParcelManager.GetPrescriptionFiles(job.FieldID))
                    {
                        if (rx != "Zones.shp") lbRx.Items.Add(rx);
                    }
                    string active = Path.GetFileName(job.ActivePrescription);
                    // include active prescription even if no file exists yet (e.g. newly created empty prescription)
                    if (!string.IsNullOrEmpty(active) && active != "Zones.shp" && !lbRx.Items.Contains(active))
                        lbRx.Items.Add(active);
                    lbRx.SelectedItem = !string.IsNullOrEmpty(active) ? active : "Zones.shp";
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMaps/FillPrescriptionsList: " + ex.Message);
            }
        }

        private void frmMap_FormClosing(object sender, FormClosingEventArgs e)
        {
            ShutDown();
        }

        private void frmMap_Load(object sender, EventArgs e)
        {
            try
            {
                InitializeColorComboBox();
                RateBoxes = new TextBox[] { tbP1, tbP2, tbP3, tbP4, tbP5 };
                UnitLabels = new Label[] { lbU1, lbU2, lbU3, lbU4, lbU5 };

                MainLeft = Core.MainForm.MainMini.Left;
                MainTop = Core.MainForm.MainMini.Top;

                MapController.MapChanged += MapController_MapChanged;
                JobManager.JobChanged += JobManager_JobChanged;
                Core.AppExit += Core_AppExit;
                Core.ProfileChanged += Core_ProfileChanged;

                this.BackColor = Properties.Settings.Default.MainBackColour;
                tlpTitle.BackColor = Properties.Settings.Default.MainBackColour;
                lbTitle.BackColor = Properties.Settings.Default.MainBackColour;
                btnTitleClose.BackColor = Properties.Settings.Default.MainBackColour;
                btnTitleZoomIn.BackColor = Properties.Settings.Default.MainBackColour;
                btnTitleZoomOut.BackColor = Properties.Settings.Default.MainBackColour;

                tlpTitle.Top = 0;
                tlpTitle.Left = 0;

                tabControl1.ItemSize = new Size((tabControl1.Width - 14) / tabControl1.TabCount, tabControl1.ItemSize.Height);

                foreach (TabPage tb in tabControl1.TabPages)
                {
                    tb.BackColor = Properties.Settings.Default.MainBackColour;
                }

                pnlMap.Controls.Add(MapController.Map);

                MapController.MapZoomed += MapController_MapZoomed;
                MapController.MapLeftClicked += MapController_MapLeftClicked;
                MapController.LoadMap(false);   // just opening the screen - don't re-apply/re-prompt for the active prescription
                MapController.Enabled = true;

                // Reserve 1px around the edges so the painted border remains visible
                this.Padding = new Padding(1);

                LoadFormLocation();

                UpdateScrollbars();
                UpdateForm();

                MapController.MapIsDisplayed = true;

                lbDataPoints.Text = MapController.RateCollector.DataPoints(MapController.ProductFilter).ToString("N0");

                // Sync checkbox with saved preference
                bool kmlVisible = bool.TryParse(Props.GetProp("KmlVisible"), out var v) ? v : true;
                ckKML.Checked = kmlVisible;
                MapController.SetKmlVisibility(kmlVisible);

                SetTitle();
                timer1.Enabled = true;
                SetEditMode(false, true);
                LoadProductNames();
                UpdateFilesPanel();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/Load: " + ex.Message);
            }
        }

        private void HSB_Scroll(object sender, ScrollEventArgs e)
        {
            double newLng = e.NewValue / 1000.0;
            MapController.Map.Position = new PointLatLng(MapController.Map.Position.Lat, newLng);
        }

        private void InitializeColorComboBox()
        {
            colorComboBox.Items.Clear();

            foreach (KnownColor knownColor in Enum.GetValues(typeof(KnownColor)))
            {
                colorComboBox.Items.Add(Color.FromKnownColor(knownColor));
            }

            colorComboBox.SelectedIndex = 0;
            colorComboBox.DrawMode = DrawMode.OwnerDrawFixed;
            colorComboBox.DrawItem += new DrawItemEventHandler(colorComboBox_DrawItem);
        }

        private void JobManager_JobChanged(object sender, EventArgs e)
        {
            SetTitle();
            LoadProductNames();
            UpdateFilesPanel();
        }

        private void lbRx_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!Initializing)
            {
                Job JB = JobManager.CurrentJob;
                if (JB != null && JB.FieldID >= 0)
                {
                    if (MapController.ConfirmSwitch())
                    {
                        string sel = lbRx.SelectedItem as string;
                        JobManager.SetActivePrescription(JB.ID, sel);
                        MapController.LoadMap(true, false);
                    }
                    else
                    {
                        // still the old prescription: show it selected again
                        Initializing = true;
                        FillPrescriptionsList();
                        Initializing = false;
                    }
                }
            }
        }

        private void LoadFormLocation()
        {
            try
            {
                MinViewLeft = int.TryParse(Props.GetAppProp("MapMinLeft"), out int lf) ? lf : 0;
                MinViewTop = int.TryParse(Props.GetAppProp("MapMinTop"), out int tp) ? tp : 0;

                MinZoom = int.TryParse(Props.GetAppProp("MapMinZoom"), out int zm) ? zm : 16;
                MaxZoom = int.TryParse(Props.GetAppProp("MapMaxZoom"), out int mz) ? mz : 16;

                SetMaxView(!Props.UseMapPreview, true);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/LoadFormLocation: " + ex.Message);
            }
        }

        public void LoadProductNames()
        {
            lbP1.Text = Core.Products.Item(0).ProductName;
            lbP2.Text = Core.Products.Item(1).ProductName;
            lbP3.Text = Core.Products.Item(2).ProductName;
            lbP4.Text = Core.Products.Item(3).ProductName;
            lbP5.Text = Core.Products.Item(4).ProductName;
        }

        private void LoadTimes()
        {
            double[] times = MapController.ZnOverlays.LookAheadSeconds;
            int count = times.Count();
            if (count > 0) tbTime1.Text = times[0].ToString("N1");
            if (count > 1) tbTime2.Text = times[1].ToString("N1");
            if (count > 2) tbTime3.Text = times[2].ToString("N1");
            if (count > 3) tbTime4.Text = times[3].ToString("N1");
            if (count > 4) tbTime5.Text = times[4].ToString("N1");
        }

        private void MapController_MapChanged(object sender, EventArgs e)
        {
            UpdateForm();
        }

        private void MapController_MapLeftClicked(object sender, EventArgs e)
        {
            if (!UseMaxView) SetMaxView(true);
        }

        private void MapController_MapZoomed(object sender, EventArgs e)
        {
            UpdateScrollbars();
        }

        private double MilesToLatDegrees(double miles)
        {
            return miles / 69.0;
        }

        private double MilesToLngDegrees(double miles, double latitude)
        {
            return miles / (69.0 * Math.Cos(latitude * Math.PI / 180.0));
        }

        private void rbProductA_CheckedChanged(object sender, EventArgs e)
        {
            if (!Initializing && ((RadioButton)sender).Checked)
            {
                UpdateProductToDisplay();
            }
        }

        private void SaveFormLocation()
        {
            Props.SetAppProp("MapMinLeft", MinViewLeft.ToString());
            Props.SetAppProp("MapMinTop", MinViewTop.ToString());

            Props.SetAppProp("MapMinZoom", MinZoom.ToString());
            Props.SetAppProp("MapMaxZoom", MaxZoom.ToString());

            Props.UseMapPreview = !UseMaxView;
        }

        private void SetButtons(bool Edited)
        {
            if (!Initializing)
            {
                if (Edited)
                {
                    btnTimeCancel.Enabled = true;
                    btnTimeOK.Enabled = true;
                    btnClose.Enabled = false;
                    btnMinimize.Enabled = false;
                }
                else
                {
                    btnTimeCancel.Enabled = false;
                    btnTimeOK.Enabled = false;
                    btnClose.Enabled = true;
                    btnMinimize.Enabled = true;
                }
            }
        }

        private void SetEditMode(bool Editing, bool ResetButtons = false)
        {
            tbName.Enabled = Editing;
            tbP1.Enabled = Editing;
            tbP2.Enabled = Editing;
            tbP3.Enabled = Editing;
            tbP4.Enabled = Editing;
            tbP5.Enabled = Editing;
            colorComboBox.Enabled = Editing;
            btnCancel.Enabled = Editing;
            btnOK.Enabled = Editing;
            btnDelete.Enabled = Editing;

            if (ResetButtons)
            {
                ckEdit.Checked = false;
                ckNew.Checked = false;
            }

            if (!Editing)
            {
                EditInProgress = false;
                UpdateForm();
            }
        }

        /// <summary>The full map page, not the mini map, with the zones tab selected.</summary>
        public void ShowZones()
        {
            if (!UseMaxView) SetMaxView(true);
            tabControl1.SelectedTab = tabZones;
            Focus();
        }

        private void SetMaxView(bool UseMax = true, bool Initialize = false)
        {
            if (UseMaxView)
            {
                MaxZoom = (int)MapController.Map.Zoom;
            }
            else
            {
                if (Initialize)
                {
                    this.Left = MinViewLeft;
                    this.Top = MinViewTop;
                    MapController.Map.Zoom = MinZoom;
                }
                else
                {
                    MinViewLeft = this.Left;
                    MinViewTop = this.Top;
                    MinZoom = (int)MapController.Map.Zoom;
                }

                MainLeft = Core.MainForm.MainMini.Left;
                MainTop = Core.MainForm.MainMini.Top;
            }

            UseMaxView = UseMax;

            ChangeMapSize();
        }

        private void SetTitle()
        {
            string job = JobManager.CurrentJob.Name;
            lbTitle.Text = job.Length <= 15 ? job : job.Substring(0, 15);
        }

        private void ShutDown()
        {
            if (!IsShutDown)
            {
                try
                {
                    IsShutDown = true;
                    if (UseMaxView)
                    {
                        Core.SetMainDisplay(true);
                        Core.MainForm.MainMini.Left = MainLeft;
                        Core.MainForm.MainMini.Top = MainTop;
                    }
                    else
                    {
                        MinViewTop = this.Top;
                        MinViewLeft = this.Left;
                    }

                    MapController.MapIsDisplayed = false;
                    timer1.Enabled = false;

                    // Remove the control from the panel first
                    pnlMap.Controls.Remove(MapController.Map);

                    // Unsubscribe UI-level events
                    MapController.MapZoomed -= MapController_MapZoomed;
                    MapController.MapLeftClicked -= MapController_MapLeftClicked;
                    Core.ProfileChanged -= Core_ProfileChanged;
                    Core.AppExit -= Core_AppExit;

                    SaveFormLocation();
                }
                catch (Exception ex)
                {
                    Props.WriteErrorLog("frmMaps/CloseCleanup: " + ex.Message);
                }
            }
        }





        private void tbName_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (!Initializing) EditInProgress = true;
        }

        private void tbP1_Enter(object sender, EventArgs e)
        {
            EditInProgress = true;
            if (!UnitPicked(0)) return;

            double tempD;
            double.TryParse(tbP1.Text, out tempD);

            using (var form = new FormNumeric(0, 10000, tempD))
            {
                if (form.ShowDialog() == DialogResult.OK)
                {
                    tbP1.Text = form.ReturnValue.ToString("N1");
                }
            }
        }

        private void tbP1_Validating(object sender, System.ComponentModel.CancelEventArgs e)
        {
            double tempD;
            double.TryParse(tbP1.Text, out tempD);

            if (tempD < 0 || tempD > 10000)
            {
                System.Media.SystemSounds.Exclamation.Play();
                e.Cancel = true;
            }
        }

        private void tbP2_Enter(object sender, EventArgs e)
        {
            EditInProgress = true;
            if (!UnitPicked(1)) return;

            double tempD;
            double.TryParse(tbP2.Text, out tempD);

            using (var form = new FormNumeric(0, 10000, tempD))
            {
                if (form.ShowDialog() == DialogResult.OK)
                {
                    tbP2.Text = form.ReturnValue.ToString("N1");
                }
            }
        }

        private void tbP2_Validating(object sender, System.ComponentModel.CancelEventArgs e)
        {
            double tempD;
            double.TryParse(tbP2.Text, out tempD);

            if (tempD < 0 || tempD > 10000)
            {
                System.Media.SystemSounds.Exclamation.Play();
                e.Cancel = true;
            }
        }

        private void tbP3_Enter(object sender, EventArgs e)
        {
            EditInProgress = true;
            if (!UnitPicked(2)) return;

            double tempD;
            double.TryParse(tbP3.Text, out tempD);

            using (var form = new FormNumeric(0, 10000, tempD))
            {
                if (form.ShowDialog() == DialogResult.OK)
                {
                    tbP3.Text = form.ReturnValue.ToString("N1");
                }
            }
        }

        private void tbP3_Validating(object sender, System.ComponentModel.CancelEventArgs e)
        {
            double tempD;
            double.TryParse(tbP3.Text, out tempD);

            if (tempD < 0 || tempD > 10000)
            {
                System.Media.SystemSounds.Exclamation.Play();
                e.Cancel = true;
            }
        }

        private void tbP4_Enter(object sender, EventArgs e)
        {
            EditInProgress = true;
            if (!UnitPicked(3)) return;

            double tempD;
            double.TryParse(tbP4.Text, out tempD);

            using (var form = new FormNumeric(0, 10000, tempD))
            {
                if (form.ShowDialog() == DialogResult.OK)
                {
                    tbP4.Text = form.ReturnValue.ToString("N1");
                }
            }
        }

        private void tbP4_Validating(object sender, System.ComponentModel.CancelEventArgs e)
        {
            double tempD;
            double.TryParse(tbP4.Text, out tempD);

            if (tempD < 0 || tempD > 10000)
            {
                System.Media.SystemSounds.Exclamation.Play();
                e.Cancel = true;
            }
        }

        private void tbP5_Enter(object sender, EventArgs e)
        {
            EditInProgress = true;
            if (!UnitPicked(4)) return;

            double tempD;
            double.TryParse(tbP5.Text, out tempD);

            using (var form = new FormNumeric(0, 10000, tempD))
            {
                if (form.ShowDialog() == DialogResult.OK)
                {
                    tbP5.Text = form.ReturnValue.ToString("N1");
                }
            }
        }

        private void tbP5_Validating(object sender, System.ComponentModel.CancelEventArgs e)
        {
            double tempD;
            double.TryParse(tbP5.Text, out tempD);

            if (tempD < 0 || tempD > 10000)
            {
                System.Media.SystemSounds.Exclamation.Play();
                e.Cancel = true;
            }
        }

        private void tbTime1_Enter(object sender, EventArgs e)
        {
            double temp;
            double.TryParse(tbTime1.Text, out temp);
            using (var form = new FormNumeric(0, 30, temp))
            {
                var result = form.ShowDialog();
                if (result == DialogResult.OK)
                {
                    tbTime1.Text = form.ReturnValue.ToString("N1");
                }
            }
        }

        private void tbTime1_TextChanged(object sender, EventArgs e)
        {
            SetButtons(true);
        }

        private void tbTime2_Enter(object sender, EventArgs e)
        {
            double temp;
            double.TryParse(tbTime2.Text, out temp);
            using (var form = new FormNumeric(0, 30, temp))
            {
                var result = form.ShowDialog();
                if (result == DialogResult.OK)
                {
                    tbTime2.Text = form.ReturnValue.ToString("N1");
                }
            }
        }

        private void tbTime3_Enter(object sender, EventArgs e)
        {
            double temp;
            double.TryParse(tbTime3.Text, out temp);
            using (var form = new FormNumeric(0, 30, temp))
            {
                var result = form.ShowDialog();
                if (result == DialogResult.OK)
                {
                    tbTime3.Text = form.ReturnValue.ToString("N1");
                }
            }
        }

        private void tbTime4_Enter(object sender, EventArgs e)
        {
            double temp;
            double.TryParse(tbTime4.Text, out temp);
            using (var form = new FormNumeric(0, 30, temp))
            {
                var result = form.ShowDialog();
                if (result == DialogResult.OK)
                {
                    tbTime4.Text = form.ReturnValue.ToString("N1");
                }
            }
        }

        private void tbTime5_Enter(object sender, EventArgs e)
        {
            double temp;
            double.TryParse(tbTime5.Text, out temp);
            using (var form = new FormNumeric(0, 30, temp))
            {
                var result = form.ShowDialog();
                if (result == DialogResult.OK)
                {
                    tbTime5.Text = form.ReturnValue.ToString("N1");
                }
            }
        }

        private void tabControl1_SelectedIndexChanged(object sender, EventArgs e)
        {
            // leaving the Zones tab ends any zone edit/new-zone mode still active
            if (tabControl1.SelectedTab != tabZones)
            {
                if (ckEdit.Checked) ckEdit.Checked = false;
                if (ckNew.Checked) ckNew.Checked = false;
            }

            // Create Zones, on another tab, can have made and selected a prescription
            if (tabControl1.SelectedTab == tabPrescriptions)
            {
                bool Was = Initializing;
                Initializing = true;
                FillPrescriptionsList();
                Initializing = Was;
            }

            // the elevation log makes files while the map is open
            if (tabControl1.SelectedTab == tabFiles) UpdateFilesPanel();
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            if (UseMaxView)
            {
                switch (tabControl1.SelectedTab.Name)
                {
                    case "tabData":
                        UpdateFileCount();
                        break;

                    case "tabVR":
                        if (!btnTimeOK.Enabled) // don't update when user is editing
                        {
                            Initializing = true;
                            LoadTimes();
                            Initializing = false;
                        }
                        break;

                    case "tabZones":
                        if (!btnOK.Enabled) // don't update when user is editing
                        {
                            Initializing = true;
                            UpdateZoneDetails();
                            Initializing = false;
                        }
                        break;
                }
            }
        }

        private void tlpTitle_MouseDown(object sender, MouseEventArgs e)
        {
            MouseDownLocation = e.Location;
        }

        private void tlpTitle_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Left) this.Location = new System.Drawing.Point(this.Left + e.X - MouseDownLocation.X, this.Top + e.Y - MouseDownLocation.Y);
        }


        private void UpdateFileCount()
        {
            lbDataPoints.Text = MapController.RateCollector.DataPoints(MapController.ProductFilter).ToString("N0");
        }

        private void UpdateFilesPanel()
        {
            Initializing = true;
            try
            {
                Job job = JobManager.CurrentJob;
                Parcel parcel = job != null && job.FieldID >= 0 ? ParcelManager.SearchParcel(job.FieldID) : null;

                lbFieldName.Text = parcel?.Name ?? "(no field)";

                // Yield dropdown
                cbYield.Items.Clear();
                cbYield.Items.Add("(none)");
                if (parcel != null)
                {
                    foreach (string f in ParcelManager.GetYieldFiles(job.FieldID))
                    {
                        cbYield.Items.Add(f);
                    }
                    string tmp = ParcelManager.SelectedYieldPath(job.FieldID);
                    cbYield.SelectedItem = (tmp != null ? Path.GetFileName(tmp) : null) ?? "(none)";
                }
                else
                {
                    cbYield.SelectedIndex = 0;
                }

                // Elevation dropdown
                cbElevation.Items.Clear();
                cbElevation.Items.Add("(none)");
                if (parcel != null)
                {
                    foreach (string f in ParcelManager.GetElevationFiles(job.FieldID))
                        cbElevation.Items.Add(f);
                    string ep = ParcelManager.SelectedElevationPath(job.FieldID);
                    cbElevation.SelectedItem = (ep != null ? Path.GetFileName(ep) : null) ?? "(none)";
                }
                else { cbElevation.SelectedIndex = 0; }

                // EC dropdown
                cbEC.Items.Clear();
                cbEC.Items.Add("(none)");
                if (parcel != null)
                {
                    foreach (string f in ParcelManager.GetEcFiles(job.FieldID))
                        cbEC.Items.Add(f);
                    string ep = ParcelManager.SelectedEcPath(job.FieldID);
                    cbEC.SelectedItem = (ep != null ? Path.GetFileName(ep) : null) ?? "(none)";
                }
                else { cbEC.SelectedIndex = 0; }

                // KML dropdown
                cbKML.Items.Clear();
                cbKML.Items.Add("(none)");
                if (parcel != null)
                {
                    foreach (string k in ParcelManager.GetKmlFiles(job.FieldID))
                        cbKML.Items.Add(k);
                    cbKML.SelectedItem = job.ActiveKMLfile ?? "(none)";
                }
            }
            finally
            {
                Initializing = false;
            }
        }

        private void UpdateForm()
        {
            try
            {
                Initializing = true;
                ckSatView.Checked = MapController.ShowTiles;
                ckRateData.Checked = MapController.ZnOverlays.AppliedOverlayVisible;
                ckZones.Checked = MapController.ZnOverlays.TargetOverlayVisible;
                ckElevation.Checked = MapController.ElevationCreator.Enabled;
                ckEC.Checked = MapController.EcCreator.Enabled;
                ckYield.Checked = MapController.YieldCreator.Enabled;

                UpdateZoneDetails();

                ckRecord.Checked = MapController.RateCollector.Enabled;
                ckLogElevation.Checked = Core.ElevationLog?.Enabled ?? true;
                ShowToolDistance();

                switch (MapController.ProductFilter)
                {
                    case 1:
                        rbProductB.Checked = true;
                        break;

                    case 2:
                        rbProductC.Checked = true;
                        break;

                    case 3:
                        rbProductD.Checked = true;
                        break;

                    case 4:
                        rbProductE.Checked = true;
                        break;

                    default:
                        rbProductA.Checked = true;
                        break;
                }

                LoadTimes();
                ckAutoTune.Checked = MapController.ZnOverlays.AutoTune;

                //UpdateFieldDataPanel();

                if (tabControl1.SelectedIndex == 0) FillPrescriptionsList();

                Initializing = false;
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMaps/UpdateForm: " + ex.Message);
                throw;
            }
        }


        private void UpdateProductToDisplay()
        {
            if (rbProductA.Checked) MapController.ProductFilter = 0;
            else if (rbProductB.Checked) MapController.ProductFilter = 1;
            else if (rbProductC.Checked) MapController.ProductFilter = 2;
            else if (rbProductD.Checked) MapController.ProductFilter = 3;
            else MapController.ProductFilter = 4;

            lbDataPoints.Text = MapController.RateCollector.DataPoints(MapController.ProductFilter).ToString("N0");
        }

        private void UpdateScrollbars()
        {
            try
            {
                double lat = MapController.Map.Position.Lat;
                double lng = MapController.Map.Position.Lng;

                // Scale pan distance based on zoom
                double a = 0.25; // tuning constant
                if (MapController.Map.Zoom < 10) a = 0.6;
                double effectiveMiles = BASE_PAN_DISTANCE_MILES * Math.Exp(a * (MapController.Map.MaxZoom - MapController.Map.Zoom));

                double latOffset = MilesToLatDegrees(effectiveMiles);
                double lngOffset = MilesToLngDegrees(effectiveMiles, lat);

                VSB.Minimum = (int)((lat - latOffset) * 1000);
                VSB.Maximum = (int)((lat + latOffset) * 1000);
                VSB.Value = (int)(lat * 1000);

                HSB.Minimum = (int)((lng - lngOffset) * 1000);
                HSB.Maximum = (int)((lng + lngOffset) * 1000);
                HSB.Value = (int)(lng * 1000);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("frmMap/UpdateScrollbars: " + ex.Message);
            }
        }

        // the unit beside each rate box: the one the box is in. Red = the map is in another type of unit and isn't used; the
        // line above the boxes says so. With a border = it can be tapped, ISOBUS mode: to pick it (no output on the product), or
        // when red to clear the map's rates for the product.
        private void ShowUnits(bool ZoneRates)
        {
            for (int i = 0; i < UnitLabels.Length; i++)
            {
                bool CanClear = Props.IsobusMode && cShown.Wrong[i];
                bool CanPick = CanClear || clsIsobusProducts.CanPickUnit(i);
                string Unit = ZoneRates || !cShown.Picked[i] ? cShown.Text[i] : Core.Products.Item(i).RateUnitText();
                UnitLabels[i].Text = Unit != "" ? Unit : Lang.lgMapUnitPick;
                UnitLabels[i].ForeColor = CanClear || (ZoneRates && cShown.Wrong[i]) ? Color.Red : SystemColors.ControlText;
                UnitLabels[i].BorderStyle = CanPick ? BorderStyle.FixedSingle : BorderStyle.None;
            }

            string Wrong = string.Join(", ", Enumerable.Range(0, cShown.Wrong.Length).Where(i => cShown.Wrong[i]).Select(i => (char)('A' + i)));
            lbUnitWarning.Text = Wrong == "" ? "" : string.Format(Lang.lgMapUnitsWrongShort, Wrong)
                + (Props.IsobusMode ? " " + Lang.lgMapClearHint : "");
        }

        private void lbU_Click(object sender, EventArgs e)
        {
            int ProductID = Array.IndexOf(UnitLabels, sender);
            if (ProductID >= 0 && Props.IsobusMode && MapController.ZnOverlays.ShownUnits().Wrong[ProductID])
            {
                ClearRates(ProductID);
            }
            else
            {
                PickUnit(ProductID);
            }
        }

        // the map has rates for the product in another type of unit: asks, then removes them, so rates in the product's unit
        // can be entered. Not with the Zone List open: saving it would put the old rates back.
        private void ClearRates(int ProductID)
        {
            if (Props.IsFormOpen("frmZoneList", false) != null)
            {
                Props.ShowMessage(Lang.lgMapClearCloseList, Lang.lgMapUnitsTitle, 10000);
            }
            else
            {
                string Letter = ((char)('A' + ProductID)).ToString();
                clsProduct Prd = Core.Products.Item(ProductID);
                string Message = string.Format(Lang.lgMapClearAsk, Letter, Prd.ProductName,
                    MapController.ZnOverlays.ShownUnits().Text[ProductID], Prd.RateUnitText());
                using (var MB = new frmMsgBox(Message, Lang.lgMapUnitsTitle))
                {
                    MB.ShowDialog(this);
                    if (MB.Result)
                    {
                        MapController.ZnOverlays.ClearRates(ProductID);
                        MapController.SaveMap();
                        MapController.UnitsChanged();
                        UnitChanged(ProductID);
                    }
                }
            }
        }

        // a rate is entered only in a unit that was picked; false = the operator didn't pick one
        private bool UnitPicked(int ProductID)
        {
            if (!clsIsobusProducts.UnitPicked(ProductID)) PickUnit(ProductID);
            bool Result = clsIsobusProducts.UnitPicked(ProductID);
            if (!Result) tbName.Focus();
            return Result;
        }

        // ISOBUS mode with no output on the product: its unit can be picked here (Map_Units_Design.md § 2). While the map has
        // rates for it, only a unit of the same type.
        private void PickUnit(int ProductID)
        {
            if (ProductID >= 0 && clsIsobusProducts.CanPickUnit(ProductID))
            {
                clsProduct Prd = Core.Products.Item(ProductID);
                using (var Dlg = new frmMapUnit(Prd.ProductName, MapController.ZnOverlays.MapDDI(ProductID), Prd.QuantityUnit, Prd.CoverageUnits))
                {
                    if (Dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        clsIsobusProducts.PickUnit(ProductID, Dlg.Coverage, Dlg.Unit);
                        UnitChanged(ProductID);
                    }
                }
            }
        }

        // the page after a product's unit was picked or its rates cleared
        private void UnitChanged(int ProductID)
        {
            if (EditInProgress)
            {
                // the box being edited: the same rate in the new unit, the others as they are
                MapUnits.Shown Old = cShown;
                MapUnits.Shown New = MapController.ZnOverlays.ShownUnits();
                double.TryParse(RateBoxes[ProductID].Text, out double Value);
                if (Old.Metric[ProductID] == New.Metric[ProductID] && Old.Text[ProductID] != "")
                {
                    RateBoxes[ProductID].Text = (Value * Old.Factors[ProductID] / New.Factors[ProductID]).ToString("N1");
                }
                else
                {
                    RateBoxes[ProductID].Text = 0.ToString("N1");
                }
                Old.Factors[ProductID] = New.Factors[ProductID];
                Old.Metric[ProductID] = New.Metric[ProductID];
                Old.Picked[ProductID] = New.Picked[ProductID];
                Old.Text[ProductID] = New.Text[ProductID];
                Old.Wrong[ProductID] = New.Wrong[ProductID];
                ShowUnits(true);
            }
            else
            {
                UpdateForm();
            }
        }

        private void UpdateZoneDetails()
        {
            if (!EditInProgress)
            {
                tbName.Text = CurrentZone.Zone.Name;
                cShown = MapController.ZnOverlays.ShownUnits();
                for (int i = 0; i < RateBoxes.Length; i++) RateBoxes[i].Text = MapController.GetRate(i, cShown).ToString("N1");
                ShowUnits(CurrentZone.IsDefined);
                SetSelectedColor(CurrentZone.Zone.ZoneColor);
            }

            if (Props.UseMetric)
            {
                lbArea.Text = CurrentZone.Hectares.ToString("N1");
                lbAreaName.Text = "Hectares";
            }
            else
            {
                lbArea.Text = (CurrentZone.Hectares * 2.47).ToString("N1");
                lbAreaName.Text = "Acres";
            }
        }

        private void VSB_Scroll(object sender, ScrollEventArgs e)
        {
            // Reverse the vertical scroll direction
            double invertedValue = VSB.Maximum + VSB.Minimum - e.NewValue;

            double newLat = invertedValue / 1000.0;
            MapController.Map.Position = new PointLatLng(newLat, MapController.Map.Position.Lng);
        }
    }
}