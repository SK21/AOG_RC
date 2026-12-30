using GMap.NET;
using GMap.NET.WindowsForms;
using GMap.NET.WindowsForms.Markers;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using RateController.Classes;
using RateController.Classes.Isobus;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace RateController.RateMap
{
    public static class CurrentZone
    {
        public static double Hectares { get; set; } = 0.0;
        public static bool IsDefined { get; set; } = false;
        public static MapZone Zone { get; set; } = new MapZone("Base Rate", null, new Dictionary<string, double>(), Color.Blue, ZoneType.Target);
    }

    public class ZoneManager
    {
        private const double NearZero = 0.01;
        private readonly CoverageTrail Trail = new CoverageTrail();
        private GMapOverlay cAppliedOverlay;
        private List<MapZone> cAppliedZonesList = new List<MapZone>();
        private double[] cLookAheadSeconds = new double[Props.MaxProducts - 2];
        private readonly bool[] cInZone = new bool[Props.MaxProducts - 2];   // last target came from a zone, not the base rate
        private readonly string[] cRateSource = new string[Props.MaxProducts - 2];  // where the last target came from (diagnostic)
        private GMapOverlay cNewZoneMarkerOverlay;
        private bool cShowApplied;
        private bool cShowTarget;
        private GMapOverlay cSelectedOverlay;       // outline of the zone clicked in the zone list
        private GMapOverlay cTargetOverlay;
        private List<MapZone> cTargetZonesList = new List<MapZone>();
        private string[] cMapUnits = ZoneFields.Products.Select(p => "").ToArray();     // per product, the metric unit of the zones' rates; "" = none yet
        private int LastHistoryCount;
        private DateTime LastHistoryLastTimestamp;
        private string LastLoadedMapPath;
        private int LastProductRates = -1;
        private List<PointLatLng> NewZoneVertices;
        private STRtree<MapZone> STRtreeZoneIndex;

        #region auto tune

        private bool cAutoTune = false;
        private DateTime TuningLoopTime = new DateTime();
        private int[] TuningState = new int[Props.MaxProducts - 2];
        private DateTime[] TuningTimeMatchApplied = new DateTime[Props.MaxProducts - 2];
        private DateTime[] TuningTimeMatchTarget = new DateTime[Props.MaxProducts - 2];
        private DateTime[] TuningTimeStart = new DateTime[Props.MaxProducts - 2];

        #endregion auto tune

        public ZoneManager()
        {
            cNewZoneMarkerOverlay = new GMapOverlay("tempMarkers");
            cAppliedOverlay = new GMapOverlay("AppliedRates");
            cTargetOverlay = new GMapOverlay("TargetRates");
            cSelectedOverlay = new GMapOverlay("SelectedZone");
            NewZoneVertices = new List<PointLatLng>();

            LoadData();
            Core.ProfileChanged += Core_ProfileChanged;
            MapController.legendManager.LegendUpdated += LegendManager_LegendUpdated;
        }

        private void LegendManager_LegendUpdated(object sender, EventArgs e)
        {
            BuildAppliedFromHistory(cAppliedOverlay);
        }

        public event EventHandler ZonesChanged;

        public GMapOverlay AppliedOverlay
        { get { return cAppliedOverlay; } }

        public bool AppliedOverlayVisible
        {
            get { return cShowApplied; }
            set
            {
                cShowApplied = value;
                Props.SetProp("MapShowAppliedOverlay", cShowApplied.ToString());
                ShowAppliedOverlay();
            }
        }

        public List<MapZone> AppliedZonesList
        { get { return cAppliedZonesList; } }

        public bool AutoTune
        {
            get { return cAutoTune; }
            set
            {
                cAutoTune = value;
                Props.SetProp("MapAutoTune", cAutoTune.ToString());
            }
        }

        public double[] LookAheadSeconds
        {
            get { return cLookAheadSeconds; }
            set
            {
                if (value.Count() == cLookAheadSeconds.Count())
                {
                    cLookAheadSeconds = value;
                    for (int i = 0; i < cLookAheadSeconds.Count(); i++)
                    {
                        Props.SetProp("LookAhead" + i.ToString(), Props.NumberText(cLookAheadSeconds[i]));
                    }
                }
            }
        }

        public GMapOverlay NewZoneMarkerOverlay
        { get { return cNewZoneMarkerOverlay; } }

        public STRtree<MapZone> Rtree
        { get { return STRtreeZoneIndex; } }

        public GMapOverlay TargetOverlay
        { get { return cTargetOverlay; } }

        public bool TargetOverlayVisible
        {
            get { return cShowTarget; }
            set
            {
                cShowTarget = value;
                Props.SetProp("MapShowTargetOverlay", cShowTarget.ToString());
                ShowTargetOverlay();
            }
        }

        public List<MapZone> TargetZoneslist
        { get { return cTargetZonesList; } }

        #region map units (Map_Units_Design.md)

        /// <summary>The map's rates for the product are in its type of unit: they can be used. Also when it has none.</summary>
        public bool UnitMatches(int ProductID)
        {
            return cMapUnits[ProductID] == "" || cMapUnits[ProductID] == MapUnits.UnitOf(Core.Products.Item(ProductID));
        }

        /// <summary>One rate unit of the product in the map's unit: shown = stored / factor. 1 for a map of another type: its
        /// rates show as they are.</summary>
        public double UnitFactor(int ProductID)
        {
            return UnitMatches(ProductID) ? MapUnits.FactorOf(Core.Products.Item(ProductID)) : 1;
        }

        /// <summary>How a form shows and enters the rates now (MapUnits.Shown).</summary>
        public MapUnits.Shown ShownUnits()
        {
            int Count = cMapUnits.Length;
            MapUnits.Shown Result = new MapUnits.Shown
            {
                Factors = new double[Count],
                Metric = new string[Count],
                Picked = new bool[Count],
                Text = new string[Count],
                Wrong = new bool[Count]
            };
            for (int i = 0; i < Count; i++)
            {
                clsProduct Prd = Core.Products.Item(i);
                bool Picked = clsIsobusProducts.UnitPicked(i);
                // no unit picked yet: the product's is only a default, so a map with rates shows its own
                bool MapsOwn = !UnitMatches(i) || (!Picked && cMapUnits[i] != "");
                Result.Picked[i] = Picked;
                Result.Factors[i] = MapsOwn ? 1 : MapUnits.FactorOf(Prd);
                Result.Metric[i] = MapsOwn ? cMapUnits[i] : MapUnits.UnitOf(Prd);
                Result.Text[i] = MapsOwn ? cMapUnits[i] : (Picked ? Prd.RateUnitText() : "");
                Result.Wrong[i] = Picked && !UnitMatches(i);
            }
            return Result;
        }

        /// <summary>The metric rate to store in a zone for one on a form. The stored rate is kept when the number is still the
        /// one shown, or when the map's unit isn't the one the form was filled with.</summary>
        public double ToStore(double Value, MapZone Zone, int ProductID, MapUnits.Shown Units, bool WholeThousands = false)
        {
            double Stored = Zone != null && Zone.Rates.TryGetValue(ZoneFields.Products[ProductID], out double Rate) ? Rate : 0;
            bool SameUnit = cMapUnits[ProductID] == "" || cMapUnits[ProductID] == Units.Metric[ProductID];
            return SameUnit ? MapUnits.Entered(Value, Stored, Units.Factors[ProductID], WholeThousands) : Stored;
        }

        /// <summary>The type of unit (ISO rate DDI) the map has rates in for the product; 0 = any can be picked.</summary>
        public ushort MapDDI(int ProductID)
        {
            string Quantity = cMapUnits[ProductID].Split('/')[0];
            return (ushort)(Quantity == "L" ? 1 : (Quantity == "kg" ? 6 : (Quantity == "seeds" ? 11 : 0)));
        }

        /// <summary>The units to save with the map: a product with no rates gets its own unit.</summary>
        public string[] UnitsToSave()
        {
            SettleUnits();
            string[] Own = MapUnits.ProductUnits();
            return cMapUnits.Select((U, i) => U == "" ? Own[i] : U).ToArray();
        }

        public List<int> ProductsWithUnknownUnit()
        {
            return Enumerable.Range(0, cMapUnits.Length).Where(i => cMapUnits[i] == MapUnits.Unknown).ToList();
        }

        /// <summary>The operator says these products' rates are in the products' units: made metric.</summary>
        public void SetUnknownUnits(List<int> Products)
        {
            double[] Factors = MapUnits.ProductFactors().Select((F, i) => Products.Contains(i) ? F : 1).ToArray();
            cTargetZonesList = MapUnits.Scaled(cTargetZonesList, Factors);
            cAppliedZonesList = MapUnits.Scaled(cAppliedZonesList, Factors);
            foreach (int i in Products) cMapUnits[i] = MapUnits.UnitOf(Core.Products.Item(i));
            BuildTargetZonesIndex();
        }

        /// <summary>A product with no rates on the map has no unit, so any type can be entered. The first rate sets it: to the
        /// unit it was entered in, or the product's.</summary>
        public void SettleUnits(MapUnits.Shown Entered = null)
        {
            for (int i = 0; i < cMapUnits.Length; i++)
            {
                bool HasRates = cTargetZonesList.Any(z => z.Rates.TryGetValue(ZoneFields.Products[i], out double Rate) && Rate != 0);
                if (!HasRates) cMapUnits[i] = "";
                else if (cMapUnits[i] == "") cMapUnits[i] = Entered?.Metric[i] ?? MapUnits.UnitOf(Core.Products.Item(i));
            }
        }

        /// <summary>Removes the product's rates from every zone, so rates in another type of unit can be entered.</summary>
        public void ClearRates(int ProductID)
        {
            string Key = ZoneFields.Products[ProductID];
            foreach (MapZone Zone in cTargetZonesList.Concat(cAppliedZonesList)) Zone.Rates[Key] = 0;
            cMapUnits[ProductID] = "";
        }

        // a product's target, in its own unit: the zone's rate, or the base rate off the map and for a map of another type.
        // ISOBUS mode: a product with no rates on the map is off the map too, so the implement uses its own rate, not 0.
        private double ZoneTarget(int ProductID, MapZone Zone, bool OnMap, out bool InZone)
        {
            double Result = 0;
            InZone = false;
            bool NotOnMap = Props.IsobusMode && cMapUnits[ProductID] == "";
            if (OnMap && UnitMatches(ProductID) && !NotOnMap)
            {
                if (Zone?.Rates != null && Zone.Rates.TryGetValue(ZoneFields.Products[ProductID], out double Rate))
                {
                    Result = Rate / UnitFactor(ProductID);
                    InZone = true;
                }
            }
            else
            {
                Result = Core.Products.BaseRates()[ProductID];
            }
            return Result;
        }

        #endregion map units (Map_Units_Design.md)

        /// <summary>
        /// Creates a deep copy of the given zone for use as the CurrentZone.
        /// All public data is copied, including geometry and rates, so that
        /// mutations to CurrentZone.Zone do not affect the original MapZone.
        /// </summary>
        public static MapZone CloneZoneForCurrent(MapZone source)
        {
            if (source == null)
            {
                return null;
            }

            // Deep-copy geometry as a Polygon using NTS API if present
            Polygon clonedGeometry = null;
            if (source.Geometry != null)
            {
                // Geometry.Copy() preserves the concrete type when possible
                clonedGeometry = source.Geometry.Copy() as Polygon;
            }

            // Deep-copy rates dictionary
            var clonedRates = new Dictionary<string, double>(source.Rates.Count);
            foreach (var kvp in source.Rates)
            {
                clonedRates[kvp.Key] = kvp.Value;
            }

            // Construct new MapZone with copied data
            var clone = new MapZone(
                source.Name,
                clonedGeometry,
                clonedRates,
                source.ZoneColor,
                source.ZoneType);

            return clone;
        }

        public void AddVertex(PointLatLng point)
        {
            NewZoneVertices.Add(point);
            cNewZoneMarkerOverlay.Markers.Add(new GMarkerGoogle(point, GMarkerGoogleType.red_small));
        }

        public bool BuildAppliedFromHistory(GMapOverlay overlay)
        {
            try
            {
                MapController.RateCollector.LoadData(); // ensure fresh data
                var readings = MapController.RateCollector.GetReadings();
                if (overlay == null || readings == null || readings.Count < 2) return false;

                int maxLen = readings.Max(r => (r.AppliedRates?.Length ?? 0));
                if (maxLen == 0) return false;

                int ProductFilter = MapController.ProductFilter;
                if (ProductFilter >= maxLen) ProductFilter = 0;

                Trail.Reset();
                PointLatLng prevPoint = new PointLatLng(readings[0].Latitude, readings[0].Longitude);
                DateTime prevTime = readings[0].Timestamp;

                // Relocation / gap guards (mirrors live logic + time gap)
                const double maxSnapMeters = 5.0;          // break if spatial gap exceeds this
                const double MaxGapSeconds = 3.0;          // break if temporal gap (record interval ~1s) too large

                for (int i = 0; i < readings.Count; i++)
                {
                    var r = readings[i];
                    var currPoint = new PointLatLng(r.Latitude, r.Longitude);
                    double heading = i == 0 ? 0.0 : BearingDegrees(prevPoint, currPoint);

                    double rateValue = (r.AppliedRates.Length > ProductFilter ? r.AppliedRates[ProductFilter] : 0.0);

                    bool canBridge = rateValue > NearZero;
                    if (i > 0)
                    {
                        double distToPrev = DistanceMeters(currPoint, prevPoint.Lat, prevPoint.Lng);
                        if (distToPrev > maxSnapMeters) canBridge = false;

                        TimeSpan gap = r.Timestamp - prevTime;
                        if (gap.TotalSeconds > MaxGapSeconds) canBridge = false;
                    }

                    if (canBridge)
                    {
                        // S9: the product's sections on at the point; no mask (older file, ISOBUS): the whole width,
                        // ISOBUS the product's own
                        Trail.AddPoint(currPoint, heading, rateValue, r.SpansFor(ProductFilter));
                    }
                    else
                    {
                        Trail.Break();
                    }

                    prevPoint = currPoint;
                    prevTime = r.Timestamp;
                }

                List<double> AveRates = new List<double>();
                Trail.DrawTrail(overlay, out AveRates, true);

                // After drawing the trail, assign applied rates to each polygon for shapefile export
                if (overlay.Polygons.Count > 0)
                {
                    int polygonCount = overlay.Polygons.Count;
                    int AveRatesCount = AveRates.Count;

                    for (int i = 0; i < polygonCount; i++)
                    {
                        double rate = 0;
                        if (i < AveRatesCount) rate = AveRates[i];

                        var rates = new Dictionary<string, double>();
                        int productCount = Math.Min(ZoneFields.Products.Length, Props.MaxProducts - 2);
                        for (int p = 0; p < productCount; p++)
                        {
                            rates[ZoneFields.Products[p]] = 0.0;
                        }
                        // recorded in the product's unit; one column per product, so not on a map of another type
                        rates[ZoneFields.Products[ProductFilter]] = UnitMatches(ProductFilter) ? rate * UnitFactor(ProductFilter) : 0;

                        overlay.Polygons[i].Tag = rates;
                    }
                }

                return overlay.Polygons.Count > 0;
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog($"ZoneManager/BuildFromHistory: {ex.Message}");
                return false;
            }
        }

        public bool BuildNewAppliedZones(out List<MapZone> NewAppliedZones)
        {
            bool Result = false;
            NewAppliedZones = new List<MapZone>();

            try
            {
                // check for recorded data
                bool RecordedData = false;
                for (int i = 0; i < Props.MaxProducts - 2; i++)
                {
                    if (MapController.RateCollector.DataPoints(i) > 0)
                    {
                        RecordedData = true;
                        break;
                    }
                }

                if (RecordedData)
                {
                    GMapOverlay AppliedOverlay = new GMapOverlay();

                    bool histOk = BuildAppliedFromHistory(AppliedOverlay);
                    if (histOk && AppliedOverlay.Polygons.Count > 0)
                    {
                        int count = 0;
                        foreach (var polygon in AppliedOverlay.Polygons)
                        {
                            Color zoneColor = Color.AliceBlue;
                            if (polygon.Fill is SolidBrush sb)
                            {
                                zoneColor = Color.FromArgb(255, sb.Color);
                            }

                            NewAppliedZones.Add(new MapZone(
                                name: $"Applied Zone {count++}",
                                geometry: ConvertToNtsPolygon(polygon),
                                rates: (Dictionary<string, double>)polygon.Tag,
                                zoneColor: zoneColor,
                                zoneType: ZoneType.Applied));
                        }
                        Result = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/BuildNewAppliedZones: " + ex.Message);
            }

            return Result;
        }

        public void Close()
        {
            LookAheadSeconds = cLookAheadSeconds;   // save any changes from auto tuning
            cAppliedOverlay = null;
            cTargetOverlay = null;
            cSelectedOverlay = null;
            cNewZoneMarkerOverlay = null;
            cAppliedZonesList = null;
            cTargetZonesList = null;
            ResetTrail();
            STRtreeZoneIndex = null;
            Core.ProfileChanged -= Core_ProfileChanged;
            MapController.legendManager.LegendUpdated -= LegendManager_LegendUpdated;
        }

        public bool CreateZone(string name, double Rt0, double Rt1, double Rt2, double Rt3, double Rt4, MapUnits.Shown Units, Color zoneColor, out int ErrorCode)
        {
            bool Result = false;
            ErrorCode = 0;
            try
            {
                if (ZoneNameFound(name))
                {
                    ErrorCode = 1;
                }
                else if (NewZoneVertices.Count < 3)
                {
                    ErrorCode = 2;
                }
                else
                {
                    var geometryFactory = new GeometryFactory();
                    var coordinates = NewZoneVertices.ConvertAll(p => new Coordinate(p.Lng, p.Lat)).ToArray();

                    if (!coordinates[0].Equals(coordinates[coordinates.Length - 1]))
                    {
                        Array.Resize(ref coordinates, coordinates.Length + 1);
                        coordinates[coordinates.Length - 1] = coordinates[0];
                    }
                    var polygon = geometryFactory.CreatePolygon(coordinates);

                    var rates = new Dictionary<string, double>();
                    double[] rtArray = new double[] { Rt0, Rt1, Rt2, Rt3, Rt4 }; // size must match productCount
                    int productCount = Math.Min(ZoneFields.Products.Length, Props.MaxProducts - 2);
                    for (int p = 0; p < productCount; p++)
                    {
                        rates[ZoneFields.Products[p]] = ToStore(rtArray[p], null, p, Units);
                    }

                    MapZone NewZone = new MapZone(name, polygon, rates, zoneColor, ZoneType.Target);

                    cTargetZonesList.Add(NewZone);
                    SettleUnits(Units);
                    AddPolygons(cTargetOverlay, NewZone.ToGMapPolygons(Palette.TargetZoneTransparency));

                    NewZoneVertices.Clear();
                    cNewZoneMarkerOverlay.Markers.Clear();

                    BuildTargetZonesIndex();

                    ZonesChanged?.Invoke(null, EventArgs.Empty);
                    Result = true;
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("MapController/CreateZone: " + ex.Message);
            }
            return Result;
        }

        public void DeleteLastVertex()
        {
            try
            {
                if (NewZoneVertices.Count > 0)
                {
                    NewZoneVertices.RemoveAt(NewZoneVertices.Count - 1);
                    if (cNewZoneMarkerOverlay.Markers.Count > 0)
                    {
                        cNewZoneMarkerOverlay.Markers.RemoveAt(cNewZoneMarkerOverlay.Markers.Count - 1);
                    }
                    MapController.Refresh();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/DeleteLastVertex: " + ex.Message);
            }
        }

        public bool DeleteZone(string name)
        {
            bool Result = false;
            try
            {
                if (string.IsNullOrEmpty(name) || cTargetZonesList == null || cTargetOverlay == null) return false;

                // collect all zones with the given name (multi-polygons often share the same name)
                var zonesToRemove = cTargetZonesList.Where(z => string.Equals(z.Name, name, StringComparison.Ordinal)).ToList();
                if (zonesToRemove.Count == 0) return false;

                foreach (var zone in zonesToRemove)
                {
                    // remove polygons from overlay that match the ones created for this zone
                    List<GMapPolygon> polygonsToRemove = zone.ToGMapPolygons(Palette.ZoneTransparency);
                    foreach (var polygonToRemove in polygonsToRemove)
                    {
                        if (polygonToRemove == null) continue;

                        var polygonInOverlay = cTargetOverlay.Polygons.FirstOrDefault(polygon => polygon.Points.SequenceEqual(polygonToRemove.Points));

                        if (polygonInOverlay != null)
                        {
                            cTargetOverlay.Polygons.Remove(polygonInOverlay);
                            Result = true;
                        }
                    }
                }

                // also remove any remaining polygons in the overlay that carry this name (safety)
                var leftovers = cTargetOverlay.Polygons.Where(p => string.Equals(p.Name, name, StringComparison.Ordinal) || (p.Name != null && p.Name.StartsWith(name + "_hole", StringComparison.Ordinal))).ToList();
                foreach (var p in leftovers) cTargetOverlay.Polygons.Remove(p);

                // remove zones from the internal list
                cTargetZonesList.RemoveAll(z => string.Equals(z.Name, name, StringComparison.Ordinal));

                if (Result)
                {
                    //RemoveOverlay(zoneOverlay);   todo: check if this is necessary
                    //AddOverlay(zoneOverlay);

                    BuildTargetZonesIndex();
                    HighlightZone(null);

                    MapController.Refresh();
                    MapController.SaveMap();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/DeleteZone: " + ex.Message);
            }
            return Result;
        }

        public bool EditZone(string name, double Rt0, double Rt1, double Rt2, double Rt3, double Rt4, MapUnits.Shown Units, Color zoneColor, out int ErrorCode)
        {
            // rates, color
            bool Result = false;
            ErrorCode = 0;
            try
            {
                MapZone ZoneToEdit = FindZoneAtPoint(MapController.TractorPosition);
                if (ZoneToEdit == null)
                {
                    ErrorCode = 3;
                }
                else
                {
                    if (ZoneNameFound(name, ZoneToEdit))
                    {
                        // check for duplicate name
                        ErrorCode = 1;
                    }
                    else
                    {
                        ZoneToEdit.Name = name;

                        var NewRates = new Dictionary<string, double>();
                        double[] rtArray = new double[] { Rt0, Rt1, Rt2, Rt3, Rt4 };
                        int productCount = Math.Min(ZoneFields.Products.Length, Props.MaxProducts - 2);
                        for (int p = 0; p < productCount; p++)
                        {
                            NewRates[ZoneFields.Products[p]] = ToStore(rtArray[p], ZoneToEdit, p, Units);
                        }

                        ZoneToEdit.Rates = NewRates;
                        SettleUnits(Units);
                        ZoneToEdit.ZoneColor = zoneColor;

                        // Refresh polygons in overlay to reflect new color
                        var polygonsForZone = ZoneToEdit.ToGMapPolygons(Palette.TargetZoneTransparency);
                        foreach (var polygonToReplace in polygonsForZone)
                        {
                            if (polygonToReplace == null) continue;
                            var existing = cTargetOverlay.Polygons.FirstOrDefault(p => p.Points.SequenceEqual(polygonToReplace.Points));
                            if (existing != null)
                            {
                                cTargetOverlay.Polygons.Remove(existing);
                            }
                        }
                        AddPolygons(cTargetOverlay, polygonsForZone);

                        ZonesChanged?.Invoke(null, EventArgs.Empty);
                        Result = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManger/EditZone: " + ex.Message);
            }
            return Result;
        }

        /// <summary>True when the last target for the product came from a map zone with a rate for it, false when
        /// it was the base rate (off the map, or no map). ISOBUS mode hands back to the implement off the map.</summary>
        /// <summary>Where the product's last target came from (look-ahead or current position, the zone, the rate); a
        /// diagnostic for the PGN log.</summary>
        public string RateSource(int productIndex)
        {
            return productIndex >= 0 && productIndex < cRateSource.Length ? (cRateSource[productIndex] ?? "") : "";
        }

        public bool InZone(int productIndex)
        {
            return productIndex >= 0 && productIndex < cInZone.Length && cInZone[productIndex];
        }

        public double GetTargetRateWithLookAhead(int productIndex, PointLatLng tractorPos, double headingDegrees, double speedMetersPerSecond)
        {
            double targetRate = 0.0;
            bool inZone = false;

            try
            {
                if (productIndex >= 0 && productIndex < ZoneFields.Products.Length)
                {
                    MapZone zoneToUse = null;
                    if (productIndex < cLookAheadSeconds.Length && cLookAheadSeconds[productIndex] > 0 && speedMetersPerSecond > 0.0)
                    {
                        // use look-ahead rate

                        // look-ahead point
                        double delaySeconds = cLookAheadSeconds[productIndex];
                        double lookAheadDistanceMeters = speedMetersPerSecond * delaySeconds;
                        PointLatLng lookAheadPoint = ProjectPoint(tractorPos, headingDegrees, lookAheadDistanceMeters);

                        MapZone lookAheadZone = FindZoneAtPoint(lookAheadPoint);
                        if (lookAheadZone == null)
                        {
                            // use base rate at projected point
                            targetRate = ZoneTarget(productIndex, null, false, out inZone);
                        }
                        else
                        {
                            // use zone rate at project point
                            zoneToUse = lookAheadZone;
                            targetRate = ZoneTarget(productIndex, zoneToUse, true, out inZone);
                        }
                    }
                    else
                    {
                        // the zone at the product's point (the base rate when it is in no zone)
                        zoneToUse = FindZoneAtPoint(tractorPos);
                        targetRate = ZoneTarget(productIndex, zoneToUse, zoneToUse != null, out inZone);
                    }
                    if (productIndex < cInZone.Length) cInZone[productIndex] = inZone;
                    if (productIndex < cRateSource.Length)
                    {
                        string Path = (productIndex < cLookAheadSeconds.Length && cLookAheadSeconds[productIndex] > 0 && speedMetersPerSecond > 0.0)
                            ? "look-ahead " + cLookAheadSeconds[productIndex].ToString("N1") + " s" : "current position";
                        cRateSource[productIndex] = Path + ", " + (zoneToUse != null ? "zone \"" + zoneToUse.Name + "\"" : "no zone (base rate)")
                            + (UnitMatches(productIndex) ? "" : ", map in " + cMapUnits[productIndex] + " not used")
                            + (inZone ? "" : ", not in a zone") + ", rate " + targetRate.ToString("G6");
                    }

                    // auto-tune user-provided look-ahead time (persisted)
                    AutoTuneLookAhead(productIndex, targetRate);
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/GetTargetRateWithLookAhead: " + ex.Message);
            }

            return targetRate;
        }

        public void LoadZones()
        {
            var shapefileHelper = new ShapefileHelper();
            List<MapZone> mapZones = shapefileHelper.LoadMapZones(JobManager.CurrentMapPath, out cMapUnits);

            // split zones by type
            cTargetZonesList = mapZones.Where(z => z.ZoneType == ZoneType.Target).ToList();
            cAppliedZonesList = mapZones.Where(z => z.ZoneType == ZoneType.Applied).ToList();
            SettleUnits();

            BuildTargetZonesIndex();
            HighlightZone(null);
            ShowTargetOverlay();
            ShowAppliedOverlay();
        }

        public void ClearTargetZones()
        {
            cTargetZonesList.Clear();
            cTargetOverlay.Polygons.Clear();
            BuildTargetZonesIndex();
        }

        public void ResetAppliedOverlay()
        {
            ResetTrail();
            MapController.legendManager.Hide();
            AppliedOverlay.Clear();
            LastHistoryCount = 0;
            LastHistoryLastTimestamp = DateTime.MinValue;
        }

        public void ResetMarkers()
        {
            NewZoneVertices.Clear();
            cNewZoneMarkerOverlay.Markers.Clear();
        }

        public void ResetTrail() => Trail.Reset();

        // the job's data deleted: its applied zones go too and the map is saved with the target zones only, or the
        // overlay would fall back to them (ShowAppliedOverlay) and show the deleted coverage again
        public void ClearAppliedZones()
        {
            try
            {
                cAppliedZonesList.Clear();
                MapController.SaveMap();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/ClearAppliedZones: " + ex.Message);
            }
        }

        // nothing applied: the live trail's next point starts a new run, it doesn't bridge the gap
        public void BreakTrail() => Trail.Break();

        public void ShowAppliedOverlay()
        {
            try
            {
                if (cShowApplied)
                {
                    // Decide whether to rebuild coverage from history
                    var readings = MapController.RateCollector.GetReadings();
                    bool OverlayIsCurrent = AppliedOverlayIsCurrent(JobManager.CurrentMapPath, readings);

                    if (!OverlayIsCurrent)
                    {
                        // rebuild applied overlay

                        cAppliedOverlay.Polygons.Clear();
                        if (BuildAppliedFromHistory(cAppliedOverlay))
                        {
                            OverlayIsCurrent = true;
                        }
                        else
                        {
                            // use historical applied zones from shapefile
                            if (cAppliedZonesList.Count > 0)
                            {
                                int productIndex = MapController.ProductFilter;
                                string productKey = ZoneFields.Products[productIndex];

                                // Filter zones that actually have a rate for the selected product
                                List<MapZone> zonesForProduct = cAppliedZonesList
                                    .Where(z => z != null &&
                                                z.Rates != null &&
                                                z.Rates.ContainsKey(productKey) &&
                                                z.Rates[productKey] > NearZero)
                                    .ToList();

                                if (zonesForProduct.Count > 0)
                                {
                                    foreach (MapZone mapZone in zonesForProduct)
                                    {
                                        AddPolygons(cAppliedOverlay, mapZone.ToGMapPolygons(Palette.ZoneTransparency));
                                    }

                                    OverlayIsCurrent = true;
                                }
                            }
                        }

                        if (OverlayIsCurrent)
                        {
                            // update signature after a successful build
                            LastLoadedMapPath = JobManager.CurrentMapPath;
                            if (readings != null && readings.Count > 0)
                            {
                                LastHistoryCount = readings.Count;
                                LastHistoryLastTimestamp = readings[readings.Count - 1].Timestamp;
                            }
                            else
                            {
                                LastHistoryCount = 0;
                                LastHistoryLastTimestamp = DateTime.MinValue;
                            }
                            LastProductRates = MapController.ProductFilter;
                        }
                    }

                    if (OverlayIsCurrent)
                    {
                        MapController.AddOverlay(cAppliedOverlay);
                        MapController.legendManager.Show();
                    }
                    else
                    {
                        ResetAppliedOverlay();
                    }
                }
                else
                {
                    MapController.RemoveOverlay(cAppliedOverlay);
                    MapController.legendManager.Hide();
                }
                MapController.Refresh();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/ShowAppliedOverlay: " + ex.Message);
            }
        }

        public void ShowTargetOverlay()
        {
            if (cShowTarget)
            {
                // Rebuild polygons to ensure correct rendering after map resize
                cTargetOverlay.Polygons.Clear();
                foreach (var mapZone in cTargetZonesList)
                {
                    AddPolygons(cTargetOverlay, mapZone.ToGMapPolygons(Palette.TargetZoneTransparency));
                }

                MapController.AddOverlay(cTargetOverlay);
            }
            else
            {
                MapController.RemoveOverlay(cTargetOverlay);
            }
            MapController.Refresh();
        }

        /// <summary>
        /// Outlines a target zone on the map, also with the target layer off, and moves the map to it when it is out of view.
        /// Null: no outline. Only drawn, never saved.
        /// </summary>
        public void HighlightZone(string name)
        {
            try
            {
                if (cSelectedOverlay != null)
                {
                    cSelectedOverlay.Polygons.Clear();
                    MapController.RemoveOverlay(cSelectedOverlay);

                    MapZone zone = name == null ? null : cTargetZonesList.FirstOrDefault(z => z.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (zone != null)
                    {
                        // a light line on a wider dark one shows on every zone color
                        AddOutline(zone, Color.Black, 7);
                        AddOutline(zone, Color.Cyan, 3);

                        var env = zone.Geometry.EnvelopeInternal;
                        var view = MapController.Map.ViewArea;
                        bool InView = env.MaxX >= view.Left && env.MinX <= view.Right && env.MaxY >= view.Bottom && env.MinY <= view.Top;
                        if (!InView && MapController.State != MapState.Preview)     // the preview follows the tractor
                        {
                            var pt = zone.Geometry.InteriorPoint;
                            MapController.Map.Position = new PointLatLng(pt.Y, pt.X);
                        }

                        MapController.AddOverlay(cSelectedOverlay);     // last = on top
                    }
                    MapController.Refresh();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/HighlightZone: " + ex.Message);
            }
        }

        // Adds auto-generated zones (e.g. from ProductivityZoneCreator) to the target layer,
        // rebuilds the spatial index, enables the target overlay, and saves the map.
        public void AddAutoZones(List<MapZone> zones)
        {
            try
            {
                cTargetZonesList.Clear();
                foreach (var z in zones) cTargetZonesList.Add(z);
                BuildTargetZonesIndex();
                HighlightZone(null);
                cShowTarget = true;
                Props.SetProp("MapShowTargetOverlay", "True");
                ShowTargetOverlay();
                ZonesChanged?.Invoke(null, EventArgs.Empty);
                MapController.SaveMap();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/AddAutoZones: " + ex.Message);
            }
        }

        public int TargetZoneCount()
        {
            return cTargetZonesList.Count;
        }

        public void UpdateAppliedOverlay(double[] AppliedRates)
        {
            UpdateAppliedOverlay(AppliedRates, Core.Outputs.ProductSectionMask(MapController.ProductFilter), MapController.TrailPosition);
        }

        // Mask: the shown product's sections to draw this point with (S9); TrailPos: the shown product's point
        public void UpdateAppliedOverlay(double[] AppliedRates, bool[] Mask, PointLatLng TrailPos)
        {
            Dictionary<string, Color> newLegend = new Dictionary<string, Color>();
            try
            {
                if (cShowApplied && MapController.MapIsDisplayed && (MapController.State == MapState.Tracking || MapController.State == MapState.Preview))
                {
                    var readings = MapController.RateCollector.GetReadings();
                    if (readings == null || readings.Count == 0)
                    {
                        ResetAppliedOverlay();
                    }
                    else
                    {
                        double Rates = AppliedRates[MapController.ProductFilter];  // product rates to display

                        // ISOBUS: the shown product's implement width (RC's sections mean nothing there, § 12b)
                        double Width = Props.IsobusMode ? Core.Products.Item(MapController.ProductFilter).ImplementWidthM() : Core.Sections.TotalWidth();
                        // S9: the shown product's sections on now (delayed by its offset, as its point); null = the whole width
                        List<TrailSpan> Spans = TrailSpan.FromMask(Mask, Core.Outputs.SectionWidths_cm(), Width);
                        // M1: drawn at the shown product's point; the last saved row can lag by up to the largest offset (M2)
                        Trail.UpdateTrail(cAppliedOverlay, readings, TrailPos, MapController.TravelHeading,
                            Width, Rates, MapController.ProductFilter, Core.Outputs.MaxOffset() + Math.Abs(clsOffsets.ToolBehindM), Spans);

                        if (cAppliedOverlay.Polygons.Count > 0 && !MapController.legendManager.IsVisible)
                        {
                            MapController.legendManager.Show();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/UpdateAppliedOverlay: " + ex.Message);
            }
        }

        private void AddOutline(MapZone zone, Color color, float width)
        {
            foreach (var polygon in zone.ToGMapPolygons(0))
            {
                polygon.Fill = Brushes.Transparent;
                polygon.Stroke = new Pen(color, width) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
                cSelectedOverlay.Polygons.Add(polygon);
            }
        }

        private void AddPolygons(GMapOverlay overlay, List<GMapPolygon> polygons)
        {
            foreach (var polygon in polygons)
            {
                // remove stroke(border) to match AOG polygon look overlap-free
                polygon.Stroke = Pens.Transparent;
                overlay.Polygons.Add(polygon);
            }
        }

        private bool AppliedOverlayIsCurrent(string mapPath, IReadOnlyList<RateReading> readings)
        {
            if (string.IsNullOrEmpty(mapPath) || readings == null || readings.Count == 0) return false;

            var lastTs = readings[readings.Count - 1].Timestamp;
            return string.Equals(LastLoadedMapPath, mapPath, StringComparison.Ordinal) &&
                   LastHistoryCount == readings.Count &&
                   LastHistoryLastTimestamp == lastTs &&
                   LastProductRates == MapController.ProductFilter &&                 // ensure product selection matches
                   cAppliedOverlay.Polygons != null &&
                   cAppliedOverlay.Polygons.Count > 0;
        }

        private void AutoTuneLookAhead(int ProductID, double LookAheadTargetRate)
        {
            try
            {
                if ((DateTime.Now - TuningLoopTime).TotalMilliseconds > 500)
                {
                    TuningLoopTime = DateTime.Now;
                    if (cAutoTune && Props.Speed_KMH > 3)
                    {
                        double CZR = ZoneTarget(ProductID, CurrentZone.Zone, CurrentZone.IsDefined, out _);    // current zone target rate
                        double LZR = LookAheadTargetRate;      // look-ahead zone target rate

                        switch (TuningState[ProductID])
                        {
                            case 0:
                                // find zone boundary
                                if (CZR != LZR)
                                {
                                    TuningState[ProductID] = 1;
                                    TuningTimeStart[ProductID] = DateTime.Now;
                                }
                                break;

                            case 1:
                                // check for timed out
                                if ((DateTime.Now - TuningTimeStart[ProductID]).TotalSeconds < 20)
                                {
                                    // find when rate applied rate matches target rate, 10% leeway
                                    double diff = Math.Abs(LZR - Core.Products.Item(ProductID).CurrentRate());
                                    if ((diff < (LZR * 0.1)) && TuningTimeMatchApplied[ProductID] == DateTime.MinValue)
                                    {
                                        TuningTimeMatchApplied[ProductID] = DateTime.Now;
                                    }

                                    // find when tractor is in new zone, either before or after rate matches
                                    if (CZR == LZR && TuningTimeMatchTarget[ProductID] == DateTime.MinValue)
                                    {
                                        TuningTimeMatchTarget[ProductID] = DateTime.Now;
                                    }

                                    // find when both times have occured
                                    if (TuningTimeMatchApplied[ProductID] != DateTime.MinValue && TuningTimeMatchTarget[ProductID] != DateTime.MinValue)
                                    {
                                        // adjust look-ahead time
                                        double AdjustSeconds = (TuningTimeMatchApplied[ProductID] - TuningTimeMatchTarget[ProductID]).TotalSeconds;
                                        AdjustSeconds = Math.Max(-3.0, Math.Min(3.0, AdjustSeconds));
                                        double newLookAhead = cLookAheadSeconds[ProductID] + AdjustSeconds * 0.25;
                                        if (newLookAhead >= 0 && newLookAhead < 10) cLookAheadSeconds[ProductID] = newLookAhead;

                                        TuningState[ProductID] = 0;
                                        TuningTimeMatchTarget[ProductID] = DateTime.MinValue;
                                        TuningTimeMatchApplied[ProductID] = DateTime.MinValue;
                                    }
                                }
                                else
                                {
                                    // cancel tuning
                                    TuningState[ProductID] = 0;
                                    TuningTimeMatchTarget[ProductID] = DateTime.MinValue;
                                    TuningTimeMatchApplied[ProductID] = DateTime.MinValue;
                                }
                                break;
                        }
                    }
                    else
                    {
                        TuningState[ProductID] = 0;
                        TuningTimeMatchTarget[ProductID] = DateTime.MinValue;
                        TuningTimeMatchApplied[ProductID] = DateTime.MinValue;
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/AutoTuneLookAhead: " + ex.Message);
            }
        }

        private double BearingDegrees(PointLatLng a, PointLatLng b)
        {
            double lat1 = a.Lat * Math.PI / 180.0;
            double lat2 = b.Lat * Math.PI / 180.0;
            double dLon = (b.Lng - a.Lng) * Math.PI / 180.0;

            double y = Math.Sin(dLon) * Math.Cos(lat2);
            double x = Math.Cos(lat1) * Math.Sin(lat2) - Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(dLon);
            double brng = Math.Atan2(y, x) * 180.0 / Math.PI;
            return (brng + 360.0) % 360.0;
        }

        private void BuildTargetZonesIndex()
        {
            // build a STRtree object for efficiently working with spatial objects (zones)
            try
            {
                STRtreeZoneIndex = new STRtree<MapZone>();
                foreach (var z in cTargetZonesList)
                {
                    if (z?.Geometry == null) continue;
                    var env = z.Geometry.EnvelopeInternal;
                    if (env == null) continue;
                    STRtreeZoneIndex.Insert(env, z);
                }
                STRtreeZoneIndex.Build();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/BuildZoneIndex: " + ex.Message);
                STRtreeZoneIndex = null; // fallback gracefully
            }
        }

        private Polygon ConvertToNtsPolygon(GMapPolygon gmapPolygon)
        {
            var coords = new List<Coordinate>();
            foreach (var point in gmapPolygon.Points)
            {
                coords.Add(new Coordinate(point.Lng, point.Lat));
            }
            // Ensure closed
            if (coords.Count > 0 && !coords[0].Equals(coords[coords.Count - 1]))
            {
                coords.Add(coords[0]);
            }
            return new Polygon(new LinearRing(coords.ToArray()));
        }

        private void Core_ProfileChanged(object sender, EventArgs e)
        {
            LoadData();
        }

        private double DistanceMeters(PointLatLng a, double bLat, double bLng)
        {
            const double metersPerDegLat = 111320.0;
            double latRad = a.Lat * Math.PI / 180.0;
            double metersPerDegLng = metersPerDegLat * Math.Cos(latRad);

            double dx = (bLng - a.Lng) * metersPerDegLng;
            double dy = (bLat - a.Lat) * metersPerDegLat;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>
        /// Uses the STRtree index to find the first target zone whose geometry
        /// contains the given point. Returns null if none is found.
        /// </summary>
        private MapZone FindZoneAtPoint(PointLatLng point)
        {
            if (STRtreeZoneIndex == null)
            {
                return null;
            }

            try
            {
                const double epsilon = 1e-6;
                var env = new Envelope(point.Lng - epsilon, point.Lng + epsilon, point.Lat - epsilon, point.Lat + epsilon);

                IList<MapZone> candidates = STRtreeZoneIndex.Query(env);
                if (candidates == null || candidates.Count == 0)
                {
                    return null;
                }

                var gf = new GeometryFactory();
                var pt = gf.CreatePoint(new Coordinate(point.Lng, point.Lat));

                foreach (MapZone zone in candidates)
                {
                    if (zone != null && zone.Geometry != null && zone.Geometry.Contains(pt))
                    {
                        return zone;
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ZoneManager/FindZoneAtPoint: " + ex.Message);
            }

            return null;
        }

        private void LoadData()
        {
            cShowApplied = bool.TryParse(Props.GetProp("MapShowAppliedOverlay"), out bool sr) ? sr : false;
            cShowTarget = bool.TryParse(Props.GetProp("MapShowTargetOverlay"), out bool sz) ? sz : true;
            cAutoTune = bool.TryParse(Props.GetProp("MapAutoTune"), out bool au) ? au : false;

            double tme = 0;
            for (int i = 0; i < cLookAheadSeconds.Count(); i++)
            {
                cLookAheadSeconds[i] = Props.TryParseNumber(Props.GetProp("LookAhead" + i.ToString()), out tme) ? tme : 1;
            }
        }

        /// <summary>
        /// Projects a point forward by distanceMeters along headingDegrees using
        /// a simple local-plane approximation consistent with DistanceMeters().
        /// </summary>
        private PointLatLng ProjectPoint(PointLatLng origin, double headingDegrees, double distanceMeters)
        {
            const double metersPerDegLat = 111320.0;
            double latRad = origin.Lat * Math.PI / 180.0;
            double metersPerDegLng = metersPerDegLat * Math.Cos(latRad);

            double headingRad = headingDegrees * Math.PI / 180.0;

            double dx = Math.Sin(headingRad) * distanceMeters; // east-west
            double dy = Math.Cos(headingRad) * distanceMeters; // north-south

            double dLat = dy / metersPerDegLat;
            double dLng = dx / metersPerDegLng;

            return new PointLatLng(origin.Lat + dLat, origin.Lng + dLng);
        }

        public bool ZoneNameFound(string Name, MapZone ExcludeZone = null)
        {
            bool Result = false;
            foreach (MapZone zn in cTargetZonesList)
            {
                if (string.Equals(zn.Name, Name, StringComparison.OrdinalIgnoreCase) && zn != ExcludeZone)
                {
                    Result = true;
                    break;
                }
            }
            return Result;
        }
    }
}