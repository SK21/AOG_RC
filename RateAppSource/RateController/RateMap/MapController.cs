using GMap.NET;
using GMap.NET.MapProviders;
using GMap.NET.WindowsForms;
using GMap.NET.WindowsForms.Markers;
using NetTopologySuite.Geometries;
using RateController.Classes;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RateController.RateMap
{
    public enum MapState
    { Preview, EditZones, Tracking, Positioning }

    public enum ZoneType
    {
        Target,
        Applied
    }

    // Preview - small preview window and tracking tractor position
    // EditZones - creating zones, no tracking
    // Tracking - following tractor position
    // Positioning - clicking on the map to check zones
    public static class MapController
    {
        #region GMap

        private static GMapControl gmap = new GMapControl();
        private static GMarkerGoogle tractorMarker;

        #endregion GMap

        #region Overlays

        private static GMapOverlay gpsMarkerOverlay;

        #endregion Overlays

        #region Saved Properties

        private static int cProductFilter;
        private static bool cShowTiles;

        #endregion Saved Properties

        public static ZoneManager ZnOverlays;
        public static LegendManager legendManager;
        private static readonly KmlLayerManager kmlLayerManager = new KmlLayerManager();
        private static bool cMapIsDisplayed = false;
        private static DataCollector cRateCollector;
        private static MapState cState;
        private static PointLatLng cTractorPosition;
        private static double cTravelHeading;
        private static PointLatLng cToolPosition;       // M3: the front-most product's point of application
        private static PointLatLng cTrailPosition;      // M1: the shown product's point (tool point less its offset)
        private static System.Windows.Forms.Timer UpdateTimer;
        public static ElevationOverlayCreator ElevationCreator;
        public static EcOverlayCreator EcCreator;
        public static YieldOverlayCreator YieldCreator;

        public static event EventHandler MapChanged;

        public static event EventHandler MapLeftClicked;

        public static event EventHandler MapZoomed;

        public static bool EditingZones
        {
            get { return cState == MapState.EditZones; }
            set
            {
                if (value)
                {
                    cState = MapState.EditZones;
                }
                else
                {
                    cState = MapState.Tracking;
                }
            }
        }
        public static MapState CurrentMapState { get { return cState; } }

        public static bool Enabled
        {
            get { return UpdateTimer.Enabled; }
            set { UpdateTimer.Enabled = value; }
        }

        public static GMapControl Map
        { get { return gmap; } }

        public static bool MapIsDisplayed
        { get { return cMapIsDisplayed; } set { cMapIsDisplayed = value; } }

        public static bool Positioning
        {
            get { return cState == MapState.Positioning; }
            set
            {
                if (value)
                {
                    cState = MapState.Positioning;
                }
                else
                {
                    cState = MapState.Tracking;
                }
            }
        }

        public static int ProductFilter
        {
            get { return cProductFilter; }
            set
            {
                if (value >= 0 && (value < Props.MaxProducts - 2))
                {
                    cProductFilter = value;
                    Props.SetProp("MapProductFilter", cProductFilter.ToString());
                    ZnOverlays.ResetAppliedOverlay();
                    ZnOverlays.ShowAppliedOverlay();
                    legendManager.Reset();
                }
            }
        }

        public static DataCollector RateCollector
        { get { return cRateCollector; } }

        public static bool ShowTiles
        {
            get { return cShowTiles; }
            set
            {
                cShowTiles = value;
                Props.SetProp("MapShowTiles", cShowTiles.ToString());

                gmap.MapProvider = value
                    ? (GMapProvider)GetPreferredProvider()
                    : (GMapProvider)GMapProviders.EmptyProvider;

                gmap.Refresh();
            }
        }

        public static MapState State
        { get { return cState; } }

        public static PointLatLng TractorPosition
        { get { return cTractorPosition; } }

        public static double TravelHeading
        { get { return cTravelHeading; } }

        public static PointLatLng TrailPosition
        { get { return cTrailPosition; } }

        // Add a KML layer to the map from a file path.
        public static bool AddKmlLayer(string filePath)
        {
            try
            {
                kmlLayerManager.ClearKmlOverlaysFromMap(gmap);
                var jobCopyPath = PersistKmlToJob(filePath) ?? filePath;
                var overlay = kmlLayerManager.LoadKml(jobCopyPath);
                if (overlay == null) return false;

                AddOverlay(overlay);

                // ensure KML overlays are visible immediately
                SetKmlVisibility(true);
                Props.SetProp("KmlVisible", "True");

                CenterMap();
                gmap.Refresh();
                MapChanged?.Invoke(null, EventArgs.Empty);
                return true;
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/AddKmlLayer: " + ex.Message);
                return false;
            }
        }

        public static void AddOverlay(GMapOverlay NewOverlay)
        {
            if (NewOverlay != null)
            {
                bool overlayExists = gmap.Overlays.Any(o => o.Id == NewOverlay.Id);
                if (!overlayExists) gmap.Overlays.Add(NewOverlay);
                legendManager.EnsureLegendTop();

                // force redraw
                gmap.Zoom += 0.000001;
                gmap.Zoom -= 0.000001;
            }
        }

        /// <summary>Fits the first layer that is turned on and has something to show, in the order of the map's
        /// checkboxes. None: the tractor, with GPS.</summary>
        public static void CenterMap()
        {
            try
            {
                foreach (IEnumerable<PointLatLng> Layer in ShownLayers())
                {
                    if (BoundsOf(Layer, out RectLatLng Bounds))
                    {
                        gmap.SetZoomToFitRect(Bounds);
                        MapChanged?.Invoke(null, EventArgs.Empty);
                        return;
                    }
                }

                if (Core.GPS != null && Core.GPS.Connected() && !cTractorPosition.IsEmpty) gmap.Position = cTractorPosition;
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/CenterMap: " + ex.Message);
            }
        }

        // the points of each layer that is turned on, in the order of the map's checkboxes
        private static IEnumerable<IEnumerable<PointLatLng>> ShownLayers()
        {
            if (ZnOverlays != null && ZnOverlays.TargetOverlayVisible && ZnOverlays.TargetOverlay != null)
            {
                yield return ZnOverlays.TargetOverlay.Polygons.SelectMany(p => p.Points);
            }

            if (ZnOverlays != null && ZnOverlays.AppliedOverlayVisible && cRateCollector != null)
            {
                var Readings = cRateCollector.GetReadings();
                if (Readings != null)
                {
                    const double eps = 0.1; // consider >0.1 as applied
                    yield return Readings.Where(r => r.AppliedRates != null && r.AppliedRates.Any(a => a > eps))
                        .Select(r => new PointLatLng(r.Latitude, r.Longitude));
                }
            }

            bool KmlOn = bool.TryParse(Props.GetProp("KmlVisible"), out bool kv) ? kv : true;
            if (KmlOn)
            {
                yield return kmlLayerManager.GetAllOverlays().Where(o => o != null)
                    .SelectMany(o => o.Polygons.SelectMany(p => p.Points)
                        .Concat(o.Routes.SelectMany(r => r.Points))
                        .Concat(o.Markers.Select(k => k.Position)));
            }

            if (YieldCreator != null && YieldCreator.Enabled) yield return YieldCreator.Points;
            if (EcCreator != null && EcCreator.Enabled) yield return EcCreator.Points;
            if (ElevationCreator != null && ElevationCreator.Enabled) yield return ElevationCreator.Points;
        }

        // the area of the points, with a margin; false = no points. 0, 0 is a missing position, not a place.
        private static bool BoundsOf(IEnumerable<PointLatLng> Points, out RectLatLng Bounds)
        {
            double minLat = double.MaxValue;
            double maxLat = double.MinValue;
            double minLng = double.MaxValue;
            double maxLng = double.MinValue;
            Bounds = RectLatLng.Empty;

            foreach (PointLatLng p in Points)
            {
                if (Math.Abs(p.Lat) < 0.001 && Math.Abs(p.Lng) < 0.001) continue;
                if (p.Lat < minLat) minLat = p.Lat;
                if (p.Lat > maxLat) maxLat = p.Lat;
                if (p.Lng < minLng) minLng = p.Lng;
                if (p.Lng > maxLng) maxLng = p.Lng;
            }
            if (minLat == double.MaxValue) return false;

            double width = Math.Max(maxLng - minLng, 0.0008);   // ensure reasonable width
            double height = Math.Max(maxLat - minLat, 0.0006);  // ensure reasonable height
            double midLat = (minLat + maxLat) / 2;
            double midLng = (minLng + maxLng) / 2;
            width *= 1.1;                                       // margin
            height *= 1.1;
            Bounds = new RectLatLng(midLat + height / 2, midLng - width / 2, width, height);
            return true;
        }

        /// <summary>Makes an empty prescription for the current job's field and selects it. Name without extension.</summary>
        public static void NewPrescription(string name)
        {
            Job JB = JobManager.CurrentJob;
            if (JB != null && JB.FieldID >= 0)
            {
                ParcelManager.EnsureFieldFolders(JB.FieldID);
                ClearZones();
                string Fname = Path.Combine(ParcelManager.MapsFolder(JB.FieldID), name + ".shp");
                if (!File.Exists(Fname)) File.WriteAllText(Fname, string.Empty);
                JobManager.SetActivePrescription(JB.ID, Path.GetFileName(Fname));
                LoadMap();
            }
        }

        public static void ClearZones()
        {
            ZnOverlays.ClearTargetZones();
            ClearAppliedRatesOverlay();
        }

        public static void ClearAppliedRatesOverlay()
        {
            try
            {
                ZnOverlays.ResetTrail();
                ZnOverlays.AppliedOverlay.Polygons.Clear();
                legendManager?.Hide();
                gmap.Refresh();
                MapChanged?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/ClearAppliedRatesOverlay: " + ex.Message);
            }
        }

        public static void Close()
        {
            try
            {
                Core.AppExit -= Core_AppExit;
                Props.SetProp("LastMapLat", Props.NumberText(gmap.Position.Lat));
                Props.SetProp("LastMapLng", Props.NumberText(gmap.Position.Lng));

                UpdateTimer?.Stop();
                UpdateTimer.Tick -= UpdateTimer_Tick;

                cRateCollector.SaveData();
                cRateCollector = null;

                JobManager.JobChanged -= JobManager_JobChanged;

                if (gmap != null)
                {
                    gmap.OnMapZoomChanged -= Gmap_OnMapZoomChanged;
                    gmap.MouseClick -= Gmap_MouseClick;
                }

                GMaps.Instance.CancelTileCaching();

                ZnOverlays.Close();
                legendManager?.Dispose();
                legendManager = null;

                YieldCreator.Dispose();
                ElevationCreator.Dispose();
                EcCreator.Dispose();

                if (gmap != null)
                {
                    gmap.Overlays.Clear();
                }

                gpsMarkerOverlay = null;

                gmap?.Dispose();
                gmap = null;

                MapChanged = null;
                MapLeftClicked = null;
                MapZoomed = null;
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/Close: " + ex.Message);
            }
        }

        public static void DeleteKmlLayer(string filePath)
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job == null || job.FieldID < 0) return;

                string kmlFolder = ParcelManager.KmlFolder(job.FieldID);
                string fileNameOnly = System.IO.Path.GetFileName(filePath);
                string fieldFull = System.IO.Path.Combine(kmlFolder, fileNameOnly);

                var overlay = kmlLayerManager.GetOverlay(fieldFull);
                if (overlay == null) return;

                RemoveOverlay(overlay);
                kmlLayerManager.Remove(fieldFull);

                // Delete the physical KML in the field folder (safe delete)
                if (System.IO.File.Exists(fieldFull) && Props.IsPathSafe(fieldFull))
                {
                    try
                    {
                        System.IO.File.Delete(fieldFull);
                    }
                    catch (Exception delEx)
                    {
                        Props.WriteErrorLog("MapController/DeleteKmlLayer delete: " + delEx.Message);
                    }
                }

                gmap.Refresh();
                MapChanged?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/DeleteKmlLayer: " + ex.Message);
            }
        }

        public static void DisplaySizeUpdate(bool Preview)
        {
            if (Preview)
            {
                cState = MapState.Preview;
                legendManager.Hide();
                YieldCreator?.ShowLegend(false);
                ElevationCreator?.Reset();
                EcCreator?.Reset();
            }
            else
            {
                cState = MapState.Tracking;
                if (ZnOverlays?.AppliedOverlay?.Polygons?.Count > 0)
                    legendManager.Show();
                YieldCreator?.ShowLegend(true);
                if (ElevationCreator?.Enabled == true) ElevationCreator.Build();
                if (EcCreator?.Enabled == true) EcCreator.Build();
            }
        }

        /// <summary>The current zone's rate as the map page shows it, the base rate off the map.</summary>
        public static double GetRate(int RateID, MapUnits.Shown Units)
        {
            double Result = 0.0;

            if (RateID >= 0 && RateID < ZoneFields.Products.Length)
            {
                string productKey = ZoneFields.Products[RateID];
                if (CurrentZone.Zone.Rates.TryGetValue(productKey, out double value))
                {
                    // a zone's rate is metric, the base-rate zone's is in the product's unit
                    Result = CurrentZone.IsDefined ? value / Units.Factors[RateID] : value;
                }
            }

            return Result;
        }

        /// <summary>True when the product's last target (GetRateWithLookAhead) came from a map zone, not the base rate.</summary>
        /// <summary>Where the product's last map target came from (diagnostic).</summary>
        public static string RateSource(int RateID)
        {
            return ZnOverlays != null ? ZnOverlays.RateSource(RateID) : "no map";
        }

        public static bool InZone(int RateID)
        {
            return ZnOverlays != null && ZnOverlays.InZone(RateID);
        }

        public static double GetRateWithLookAhead(int RateID)
        {
            double Result = 0.0;

            try
            {
                if (RateID >= 0 && RateID < ZoneFields.Products.Length)
                {
                    double speedMps = Props.Speed_KMH / 3.6;

                    // Delegate to ZoneManager helper, which:
                    // - uses cLookAheadSeconds[RateID] to compute look-ahead distance
                    // - finds the look-ahead zone, if any
                    // - falls back to CurrentZone.Zone when look-ahead is 0 or no zone

                    // the product's own point: the tool distance plus its offset behind the antenna
                    double Behind = clsOffsets.ToolBehindM + (Core.Outputs != null ? Core.Outputs.OffsetOf(RateID) : 0);
                    PointLatLng ProductPos = cTractorPosition;
                    if (!cTractorPosition.IsEmpty && Behind != 0) ProductPos = clsOffsets.Shift(cTractorPosition, clsOffsets.Heading(), -Behind);

                    Result = ZnOverlays.GetTargetRateWithLookAhead(RateID, ProductPos, cTravelHeading, speedMps);
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/GetRateWithLookAhead: " + ex.Message);
            }

            return Result;
        }

        public static void Initialize()
        {
            Core.AppExit += Core_AppExit;
            cProductFilter = int.TryParse(Props.GetProp("MapProductFilter"), out int pr) ? pr : 0;
            cShowTiles = bool.TryParse(Props.GetProp("MapShowTiles"), out bool st) ? st : true;

            cRateCollector = new DataCollector();
            JobManager.JobChanged += JobManager_JobChanged;
            cState = MapState.Tracking;

            legendManager = new LegendManager(gmap);
            ZnOverlays = new ZoneManager();

            InitializeMap();

            gmap.OnMapZoomChanged += Gmap_OnMapZoomChanged;
            gmap.MouseClick += Gmap_MouseClick;

            UpdateTimer = new System.Windows.Forms.Timer();
            UpdateTimer.Interval = 1000; // ms
            UpdateTimer.Tick += UpdateTimer_Tick;
            UpdateTimer.Enabled = true;

            ElevationCreator = new ElevationOverlayCreator(gmap);
            EcCreator = new EcOverlayCreator(gmap);
            YieldCreator = new YieldOverlayCreator(gmap);

            LoadMap();

            bool kmlVisible = bool.TryParse(Props.GetProp("KmlVisible"), out var v) ? v : true;
            SetKmlVisibility(kmlVisible);

            ZnOverlays.ZonesChanged += ZnOverlays_ZonesChanged;
        }


        private static void Core_AppExit(object sender, EventArgs e)
        {
            Close();
        }

        // ApplySidecar: only true when the active prescription itself just changed
        // (picked from the list, created, imported) - that's the moment its saved
        // product settings should take effect, and the only moment worth confirming
        // first if something is currently applying. Simply opening/refreshing the
        // map screen must not re-apply or re-prompt for a prescription that hasn't
        // changed. Also skipped whenever variable rate isn't enabled, since the
        // sidecar only matters to a VRA-driven rate.
        // Ask: false when the operator has already said yes (ConfirmSwitch). The map itself always loads, so the zones shown,
        // applied and saved are the active prescription's: "No" only keeps the current product settings.
        public static bool LoadMap(bool ApplySidecar = true, bool Ask = true)
        {
            bool Result = false;
            try
            {
                string rxPath = JobManager.MapPath(JobManager.CurrentJob?.ID ?? -1);
                bool applySidecar = ApplySidecar && !string.IsNullOrEmpty(rxPath) && SidecarUsed();

                if (applySidecar && Ask && Core.Products.ProductsAreOn() && Core.Products.HasSidecar(rxPath))
                {
                    using (var dlg = new frmMsgBox(
                        "Use the product settings saved with this prescription?\nNo keeps the current settings.",
                        "Load Prescription", true))
                    {
                        dlg.ShowDialog();
                        applySidecar = dlg.Result;
                    }
                }

                ZnOverlays.ResetAppliedOverlay();
                ZnOverlays.LoadZones();

                if (applySidecar)
                    Core.Products.LoadSidecar(rxPath);
                AskMapUnits();

                // kml
                ReloadJobKML();

                // elevation
                string elevPath = ParcelManager.ElevationPath(JobManager.CurrentJob?.FieldID ?? -1);
                ElevationCreator.LoadElevationFile(elevPath);
                ElevationCreator.Build();

                // EC
                string ecPath = ParcelManager.SelectedEcPath(JobManager.CurrentJob?.FieldID ?? -1);
                EcCreator.LoadEcFile(ecPath);
                EcCreator.Build();

                gmap.Refresh();
                CenterMap();
                MapChanged?.Invoke(null, EventArgs.Empty);
                Result = true;
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/LoadMap: " + ex.Message);
            }
            return Result;
        }

        // the prescription's saved product settings are used: VR on (one VR in both modes, Rx_HandBack_vs_OffMap_Design.md
        // § 7.1), and not in ISOBUS mode, where product units follow the VT
        private static bool SidecarUsed()
        {
            return Props.VariableRateEnabled && !Props.IsobusMode;
        }

        /// <summary>Asked before another prescription is made active from the list. False: leave everything as it is.</summary>
        public static bool ConfirmSwitch()
        {
            bool Result = true;
            if (SidecarUsed() && Core.Products.ProductsAreOn())
            {
                using (var dlg = new frmMsgBox(
                    "Product settings will change for this prescription.\n Continue?",
                    "Load Prescription", true))
                {
                    dlg.ShowDialog();
                    Result = dlg.Result;
                }
            }
            return Result;
        }

        // a map from before units were saved, with no sidecar: its rates aren't used until the operator says they are in the
        // products' units (asked again on each load)
        private static void AskMapUnits()
        {
            List<int> Ask = ZnOverlays.ProductsWithUnknownUnit();
            if (Ask.Count > 0)
            {
                string Lines = string.Join("\n", Ask.Select(i => (char)('A' + i) + ": " + Core.Products.Item(i).RateUnitText()));
                using (var dlg = new frmMsgBox(string.Format(Language.Lang.lgMapUnitsAsk, Lines).Replace("\r\n", "\n"), Language.Lang.lgMapUnitsTitle))
                {
                    dlg.TopMost = true;
                    dlg.ShowDialog();
                    if (dlg.Result)
                    {
                        ZnOverlays.SetUnknownUnits(Ask);
                        SaveMap();
                    }
                }
            }
        }

        public static void Refresh()
        {
            gmap.Refresh();
            MapChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void RemoveOverlay(GMapOverlay overlay)
        {
            // create a list of overlays matching the ID.(there could be multiple)
            // Remove the overlays in the list from the overlays collection.
            try
            {
                if (overlay != null)
                {
                    var overlaysToRemove = gmap.Overlays.Where(o => o.Id == overlay.Id).ToList();
                    foreach (var o in overlaysToRemove) gmap.Overlays.Remove(o);
                    // keep legend host on top after any removal
                    legendManager?.EnsureLegendTop();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/RemoveLayer: " + ex.Message);
            }
        }

        public static void SavePrescription(string filePath)
        {
            try
            {
                SaveMap(filePath);
                Job job = JobManager.CurrentJob;
                if (job != null && job.FieldID >= 0)
                {
                    string filename = System.IO.Path.GetFileName(filePath);
                    JobManager.SetActivePrescription(job.ID, filename);
                }
                MapChanged?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/SavePrescription: " + ex.Message);
            }
        }

        public static void SaveMap(string filePath = null)
        {
            try
            {
                if (filePath == null) filePath = JobManager.CurrentMapPath;

                List<MapZone> zones = new List<MapZone>();
                zones.AddRange(ZnOverlays.TargetZoneslist);
                zones.AddRange(ZnOverlays.AppliedZonesList);

                var shapefileHelper = new ShapefileHelper();
                bool Result = shapefileHelper.SaveMapZones(filePath, zones, ZnOverlays.UnitsToSave());

            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/SaveMap: " + ex.Message);
            }
        }

        public static bool SaveMapImage(string FilePath)
        {
            bool Result = false;
            bool CurrentIsVisible = legendManager.IsVisible;
            try
            {
                if (MapController.ZnOverlays.AppliedOverlayVisible)
                {
                    legendManager.Show();
                }
                else
                {
                    legendManager.Hide();
                }
                gmap.Refresh();
                gmap.Update();

                using (var bmp = new Bitmap(gmap.Width, gmap.Height))
                {
                    gmap.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                    bmp.Save(FilePath, ImageFormat.Png);
                    Result = true;
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/SaveMapImage: " + ex.Message);
            }
            if (!CurrentIsVisible) legendManager.Hide();
            return Result;
        }

        public static void SetKmlVisibility(bool visible)
        {
            try
            {
                foreach (var overlay in kmlLayerManager.GetAllOverlays())
                {
                    if (overlay == null) continue;
                    if (visible)
                        AddOverlay(overlay);
                    else
                        RemoveOverlay(overlay);
                }

                gmap.Refresh();
                MapChanged?.Invoke(null, EventArgs.Empty);
                Props.SetProp("KmlVisible", visible.ToString());
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/SetKmlVisibility: " + ex.Message);
            }
        }

        public static void SetTractorPosition(PointLatLng NewLocation, bool CenterMap = false)
        {
            if (cState == MapState.Tracking || cState == MapState.Preview)
            {
                if (!cTractorPosition.IsEmpty)
                {
                    double dist = GetDistanceMeters(cTractorPosition, NewLocation);

                    if (dist > 0.1 && Props.Speed_KMH > 0.5)
                    {
                        double deltaLng = NewLocation.Lng - cTractorPosition.Lng;
                        double deltaLat = NewLocation.Lat - cTractorPosition.Lat;
                        cTravelHeading = (Math.Atan2(deltaLng, deltaLat) * 180.0 / Math.PI + 360.0) % 360.0;
                    }
                }
                cTractorPosition = NewLocation;
                tractorMarker.Position = NewLocation;

                if (cState == MapState.Preview || CenterMap) gmap.Position = NewLocation;
            }
        }

        public static bool TryComputeScale(IEnumerable<double> values, out double minRate, out double maxRate)
        {
            var vals = values
                .Where(v => v > 0.01 && !double.IsNaN(v) && !double.IsInfinity(v))
                .OrderBy(v => v)
                .ToArray();

            minRate = 0; maxRate = 0;
            if (vals.Length == 0) return false;

            if (vals.Length < 10)
            {
                minRate = vals.First();
                maxRate = vals.Last();
            }
            else
            {
                int loIdx = (int)Math.Floor(0.02 * (vals.Length - 1));
                int hiIdx = (int)Math.Ceiling(0.98 * (vals.Length - 1));
                minRate = vals[loIdx];
                maxRate = vals[hiIdx];

                if (maxRate <= minRate)
                {
                    minRate = vals.First();
                    maxRate = vals.Last();
                }
            }

            if (Math.Abs(maxRate - minRate) < 0.01)
            {
                double pad = Math.Max(0.05 * maxRate, 1.0);
                minRate = Math.Max(0, maxRate - pad);
                maxRate = maxRate + pad;
            }
            return true;
        }

        private static double GetDistanceMeters(PointLatLng a, PointLatLng b)
        {
            const double earthRadiusMeters = 6371000.0;

            // Convert degrees to radians
            double lat1 = a.Lat * Math.PI / 180.0;
            double lat2 = b.Lat * Math.PI / 180.0;
            double dLat = (b.Lat - a.Lat) * Math.PI / 180.0;
            double dLng = (b.Lng - a.Lng) * Math.PI / 180.0;

            double x = dLng * Math.Cos((lat1 + lat2) * 0.5);
            double y = dLat;

            double distance = Math.Sqrt(x * x + y * y) * earthRadiusMeters;
            return distance;
        }

        private static GMapProvider GetPreferredProvider()
        {
            // chooses the main provider and falls back to a secondary one when needed
            GMapProvider Result = null;
            if (ArcGIS_World_Imagery_Provider.IsTemporarilyUnavailable && ((DateTime.Now - ArcGIS_World_Imagery_Provider.LastFailure).TotalMinutes < 5))
            {
                Result = (GMapProvider)BingSatelliteMapProvider.Instance;
            }
            else
            {
                Result = (GMapProvider)ArcGIS_World_Imagery_Provider.Instance;
            }
            return Result;
        }

        private static void Gmap_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                switch (cState)
                {
                    case MapState.Preview:
                        MapLeftClicked?.Invoke(null, EventArgs.Empty);
                        break;

                    case MapState.EditZones:
                        var point = gmap.FromLocalToLatLng(e.X, e.Y);
                        ZnOverlays.AddVertex(point);
                        break;

                    case MapState.Tracking:
                        MapLeftClicked?.Invoke(null, EventArgs.Empty);
                        break;

                    case MapState.Positioning:
                        PointLatLng Location = gmap.FromLocalToLatLng(e.X, e.Y);
                        cTractorPosition = Location;
                        tractorMarker.Position = Location;
                        UpdateVariableRates();
                        gmap.Refresh();
                        MapChanged?.Invoke(null, EventArgs.Empty);
                        break;

                    default:
                        break;
                }
            }
        }

        private static void Gmap_OnMapZoomChanged()
        {
            legendManager?.OnMapZoomChanged();
            MapZoomed?.Invoke(null, EventArgs.Empty);
        }

        private static void InitializeMap()
        {
            GMapProviders.List.Add(ArcGIS_World_Imagery_Provider.Instance);
            GMaps.Instance.Mode = AccessMode.ServerAndCache;
            GMaps.Instance.PrimaryCache = new GMap.NET.CacheProviders.SQLitePureImageCache
            {
                CacheLocation = Props.ApplicationFolder + "\\MapCache"
            };

            double Lat = 0;
            double Lng = TimeZoneInfo.Local.BaseUtcOffset.TotalHours * 15.0;    // estimated longitude
            if (Props.TryParseNumber(Props.GetProp("LastMapLat"), out double latpos)) Lat = latpos;
            if (Props.TryParseNumber(Props.GetProp("LastMapLng"), out double lngpos)) Lng = lngpos;

            if (cShowTiles)
            {
                gmap.MapProvider = (GMapProvider)GetPreferredProvider();
            }
            else
            {
                gmap.MapProvider = (GMapProvider)GMapProviders.EmptyProvider;
            }

            gmap.Position = new PointLatLng(Lat, Lng);
            gmap.ShowCenter = false;
            gmap.MinZoom = 1;
            gmap.MaxZoom = 19;
            gmap.Zoom = 15;
            gmap.Dock = DockStyle.Fill;

            // overlays
            gpsMarkerOverlay = new GMapOverlay("gpsMarkers");

            tractorMarker = new GMarkerGoogle(new PointLatLng(Lat, Lng), GMarkerGoogleType.green);
            tractorMarker.IsHitTestVisible = false;
            gpsMarkerOverlay.Markers.Add(tractorMarker);

            PointLatLng Location = new PointLatLng(Lat, Lng);
            cTractorPosition = Location;
            tractorMarker.Position = Location;
            UpdateVariableRates();

            AddOverlay(gpsMarkerOverlay);
            AddOverlay(ZnOverlays.NewZoneMarkerOverlay);
            AddOverlay(ZnOverlays.TargetOverlay);
            AddOverlay(ZnOverlays.AppliedOverlay);
            gmap.Refresh();
        }

        private static void JobManager_JobChanged(object sender, EventArgs e)
        {
            LoadMap();
        }

        private static string PersistKmlToJob(string sourcePath)
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job == null || job.FieldID < 0) return null;

                string kmlFolder = ParcelManager.KmlFolder(job.FieldID);
                if (!System.IO.Directory.Exists(kmlFolder)) return null;

                string fileName = System.IO.Path.GetFileName(sourcePath);
                string destPath = System.IO.Path.Combine(kmlFolder, fileName);

                System.IO.File.Copy(sourcePath, destPath, true);
                return destPath;
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/PersistKmlToJob: " + ex.Message);
                return null;
            }
        }
        public static void ShowActiveKMLlayer(string filename)
        {
            try
            {
                kmlLayerManager.ClearKmlOverlaysFromMap(gmap);
                if (filename != null)
                {
                    Job JB = JobManager.CurrentJob;
                    if (JB != null && JB.FieldID >= 0)
                    {
                        string kmlFolder = ParcelManager.KmlFolder(JB.FieldID);
                        if (Directory.Exists(kmlFolder))
                        {
                            string Full = Path.Combine(kmlFolder, filename);
                            if (File.Exists(Full))
                            {
                                var overlay = kmlLayerManager.LoadKml(Full);
                                if (overlay != null) AddOverlay(overlay);
                                MapChanged?.Invoke(null, EventArgs.Empty);
                            }
                        }
                    }
                }
                gmap.Refresh();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/ShowActiveKMLlayer: " + ex.Message);
            }
        }
        private static void ReloadJobKML()
        {
            try
            {
                Job job = JobManager.CurrentJob;
                if (job != null) ShowActiveKMLlayer(job.ActiveKMLfile);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/ReloadJobKmls: " + ex.Message);
            }
        }

        private static void UpdateTimer_Tick(object sender, EventArgs e)
        {
            if (Core.GPS.Connected())
            {
                PointLatLng Position = new PointLatLng(Core.GPS.Latitude, Core.GPS.Longitude);
                SetTractorPosition(Position);

                // M3: rows at the tool point; M1: the shown product's trail its offset further back
                cToolPosition = clsOffsets.ToolPoint(Position);
                cTrailPosition = clsOffsets.Shift(cToolPosition, clsOffsets.Heading(), -Core.Outputs.OffsetOf(ProductFilter));
                // a row while a product is on: the last product update (up to 1 s old) or the live section state,
                // so the first row after the sections come on isn't a tick late
                double[] Rates = Core.Products.ProductAppliedRates();
                bool AnyOn = Core.Products.ProductsAreOn();
                for (int p = 0; p < Rates.Length && !AnyOn; p++) AnyOn = Rates[p] > 0;
                if (AnyOn && (cState == MapState.Tracking || cState == MapState.Preview))
                {
                    double[] Offsets = new double[Props.MaxProducts - 2];
                    for (int p = 0; p < Offsets.Length; p++) Offsets[p] = Core.Outputs.OffsetOf(p);
                    cRateCollector.QueueReading(cToolPosition.Lat, cToolPosition.Lng, Core.Offsets.Distance, Offsets, Rates, 0.0,
                        Core.Products.ProductRxModes(), Core.Products.ProductWidths(), Core.Products.ProductRateUnits(),
                        Core.Products.ProductSectionMasks(), Core.Outputs.SectionWidths_cm());     // S5
                    ZnOverlays.UpdateAppliedOverlay(Rates);
                }
                else if (cState == MapState.Tracking || cState == MapState.Preview)
                {
                    // nothing on (e.g. master off): no row, and the live trail must not bridge to the next point
                    ZnOverlays.BreakTrail();
                }

                legendManager.UpdateLBV();
            }
            UpdateVariableRates();
        }

        /// <summary>Section_Edge_Rows_Edit_List.md E2 / E4: a row at the tool point now, at a section change (clsOffsets).
        /// Closing: Rates / Masks are the state just before the change, recorded even when nothing is on now.</summary>
        public static void RecordEdge(double[] Rates, bool[][] Masks, bool Closing)
        {
            try
            {
                if (cRateCollector != null && Rates != null && Core.GPS.Connected() && (cState == MapState.Tracking || cState == MapState.Preview))
                {
                    PointLatLng Tool = clsOffsets.ToolPoint(new PointLatLng(Core.GPS.Latitude, Core.GPS.Longitude));
                    double[] Offsets = new double[Props.MaxProducts - 2];
                    for (int p = 0; p < Offsets.Length; p++) Offsets[p] = Core.Outputs.OffsetOf(p);
                    cRateCollector.QueueReading(Tool.Lat, Tool.Lng, Core.Offsets.Distance, Offsets, Rates, 0.0,
                        Core.Products.ProductRxModes(), Core.Products.ProductWidths(), Core.Products.ProductRateUnits(),
                        Masks, Core.Outputs.SectionWidths_cm(), true, Closing);
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/RecordEdge: " + ex.Message);
            }
        }

        /// <summary>E5: the live trail gets a point now at the shown product's point, when its own (delayed) sections
        /// change: Rates / Mask the state before the change (closing), or the new state coming on from all off.</summary>
        public static void LiveEdge(double[] Rates, bool[] Mask)
        {
            try
            {
                if (ZnOverlays != null && Rates != null && Core.GPS.Connected() && (cState == MapState.Tracking || cState == MapState.Preview))
                {
                    PointLatLng Tool = clsOffsets.ToolPoint(new PointLatLng(Core.GPS.Latitude, Core.GPS.Longitude));
                    PointLatLng TrailPos = clsOffsets.Shift(Tool, clsOffsets.Heading(), -Core.Outputs.OffsetOf(ProductFilter));
                    ZnOverlays.UpdateAppliedOverlay(Rates, Mask, TrailPos);
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/LiveEdge: " + ex.Message);
            }
        }

        private static void UpdateVariableRates()
        {
            try
            {
                CurrentZone.IsDefined = false;
                if (ZnOverlays.Rtree != null)
                {
                    // Query spatial index for candidate zones near the tractor
                    var ptEnv = new Envelope(cTractorPosition.Lng, cTractorPosition.Lng, cTractorPosition.Lat, cTractorPosition.Lat);
                    var candidates = ZnOverlays.Rtree.Query(ptEnv);
                    if (candidates != null && candidates.Count > 0)
                    {
                        // emulate previous last-wins behavior: zones added later have priority
                        foreach (var zone in candidates.OrderByDescending(z => ZnOverlays.TargetZoneslist.IndexOf(z)))
                        {
                            if (zone.Contains(cTractorPosition))
                            {
                                // Use a deep copy so CurrentZone.Zone is detached from the original
                                CurrentZone.Zone = ZoneManager.CloneZoneForCurrent(zone);
                                CurrentZone.Hectares = zone.Hectares();
                                CurrentZone.IsDefined = true;
                                break;
                            }
                        }
                    }
                }
                if (!CurrentZone.IsDefined && Core.Products != null)
                {
                    // create a fresh base-rate zone instead of mutating an existing one
                    var baseZone = new MapZone(
                        "Base Rate",
                        null,
                        new Dictionary<string, double>(),
                        Color.Blue,
                        ZoneType.Target);

                    int count = 0;
                    foreach (double rate in Core.Products.BaseRates())
                    {
                        if (count >= ZoneFields.Products.Length)
                        {
                            break;
                        }
                        baseZone.Rates[ZoneFields.Products[count++]] = rate;
                    }

                    CurrentZone.Zone = baseZone;
                    CurrentZone.Hectares = 0;
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/UpdateVariableRates: " + ex.Message);
            }
        }

        /// <summary>VR turned on: says once which products the map isn't used for, its rates being in another type of unit.</summary>
        public static void WarnMapUnits()
        {
            if (ZnOverlays != null && Props.VariableRateEnabled)
            {
                MapUnits.Shown Units = ZnOverlays.ShownUnits();
                string Lines = string.Join("\n", Enumerable.Range(0, Units.Wrong.Length)
                    .Where(i => Units.Wrong[i] && Core.Products.Item(i).Enabled)
                    .Select(i => string.Format(Language.Lang.lgMapUnitsLine, (char)('A' + i), Core.Products.Item(i).ProductName,
                        Units.Text[i], Core.Products.Item(i).RateUnitText())));
                if (Lines != "") Props.ShowMessage(Language.Lang.lgMapUnitsWrong + "\n\n" + Lines, Language.Lang.lgMapUnitsTitle, 30000);
            }
        }

        /// <summary>A product's units changed: the map is metric and stays as it is, only what is shown changes.</summary>
        public static void UnitsChanged()
        {
            if (ZnOverlays != null && gmap != null)
            {
                UpdateVariableRates();
                Refresh();
            }
        }

        private static void ZnOverlays_ZonesChanged(object sender, EventArgs e)
        {
            UpdateVariableRates();
            gmap.Refresh();
            MapChanged?.Invoke(null, EventArgs.Empty);
        }
    }
}