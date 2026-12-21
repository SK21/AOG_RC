using RateController.Classes;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RateController.RateMap
{
    public class DataCollector : IDisposable
    {
        // Update CSVheader constant
        public const string CSVheader = "Timestamp,Latitude,Longitude," +
            "AppliedRate1,AppliedRate2,AppliedRate3,AppliedRate4,AppliedRate5," +
            "WidthMeters,Elevation," +
            "RxMode1,RxMode2,RxMode3,RxMode4,RxMode5," +    // ISOBUS: DDI 288 per product, blank otherwise (written only)
            "Width1,Width2,Width3,Width4,Width5," +          // ISOBUS: each product's implement width, m, blank otherwise (§ 12b)
            "Unit1,Unit2,Unit3,Unit4,Unit5," +              // each product's rate unit ("US Gal/ac"), blank when not recorded
            "Sections1,Sections2,Sections3,Sections4,Sections5," +  // each product's sections on, hex, bit 0 = section 1, blank when not recorded
            "SectionWidths";                                // the sections' widths, cm, ';' between (Section_Mapping_Edit_List.md S6)
        private const int CSVwidthColumn = 15;              // Width1
        private const int CSVunitColumn = 20;               // Unit1 (Units_Plan.md § 11)
        private const int CSVsectionsColumn = 25;           // Sections1
        private const int CSVsectionWidthsColumn = 30;      // SectionWidths

        private readonly object _lock = new object();
        private readonly List<RateReading> Readings = new List<RateReading>();
        private readonly List<PendingRow> Pending = new List<PendingRow>();     // rows waiting for products behind (M2)
        private bool cEnabled = true;
        private double LastLatitude = 0;
        private double LastLongitude = 0;
        private int lastSavedIndex = 0;
        private string LastSavePath;
        private DateTime LastSaveTime = DateTime.Now;
        private int SaveIntervalSeconds = 30;

        public DataCollector(int SaveToDiscSeconds = 30)
        {
            SaveIntervalSeconds = SaveToDiscSeconds;
            LoadData();

            cEnabled = bool.TryParse(Props.GetProp("RecordRates"), out bool rec) ? rec : true;

            JobManager.JobChanged += Props_JobChanged;
            Core.ProfileChanged += Core_ProfileChanged;
        }

        public bool Enabled
        {
            get { return cEnabled; }
            set
            {
                if (!value) FlushPending();
                cEnabled = value;
                Props.SetProp("RecordRates", cEnabled.ToString());
            }
        }

        public void ClearReadings()
        {
            lock (_lock)
            {
                Pending.Clear();
                Readings.Clear();
                lastSavedIndex = 0;
                if (Props.IsPathSafe(JobManager.CurrentRateDataPath)) File.Delete(JobManager.CurrentRateDataPath);
            }
        }

        public bool CSVheaderValid(string DataFilePath = null)
        {
            bool Result = false;
            try
            {
                if (DataFilePath == null) DataFilePath = LastSavePath;

                if (DataFilePath != null)
                {
                    if (!File.Exists(DataFilePath))
                    {
                        using (var writer = new StreamWriter(DataFilePath, false))
                        {
                            writer.WriteLine(CSVheader);
                        }
                    }

                    string firstLine = null;
                    foreach (string line in File.ReadLines(DataFilePath))
                    {
                        firstLine = line;
                        break;
                    }

                    bool headerIsMissing = false;
                    if (string.IsNullOrWhiteSpace(firstLine))
                    {
                        headerIsMissing = true;
                    }
                    else if (!firstLine.StartsWith("Timestamp", StringComparison.OrdinalIgnoreCase))
                    {
                        headerIsMissing = true;
                    }

                    // an older header (fewer columns, the start of this one): the new header, the rows kept as they are,
                    // so a job started before keeps its column names when new rows are added (S6)
                    if (!headerIsMissing && firstLine.Length < CSVheader.Length
                        && CSVheader.StartsWith(firstLine.TrimEnd(), StringComparison.OrdinalIgnoreCase))
                    {
                        string[] existingLines = File.ReadAllLines(DataFilePath);
                        existingLines[0] = CSVheader;
                        File.WriteAllLines(DataFilePath, existingLines);
                    }

                    // prepend header to any existing data
                    if (headerIsMissing)
                    {
                        string[] existingLines = File.ReadAllLines(DataFilePath);
                        using (var headerWriter = new StreamWriter(DataFilePath, false))
                        {
                            headerWriter.WriteLine(CSVheader);
                            for (int i = 0; i < existingLines.Length; i++)
                            {
                                headerWriter.WriteLine(existingLines[i]);
                            }
                        }
                    }
                    Result = true;
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("DataCollector/CheckCSVheader: " + ex.Message);
            }
            return Result;
        }

        public int DataPoints(int ProductID)
        {
            lock (_lock)
            {
                return Readings.Count(r => r.AppliedRates.Length > ProductID && r.AppliedRates[ProductID] > 0);
            }
        }

        public void Dispose()
        {
            JobManager.JobChanged -= Props_JobChanged;
            Core.ProfileChanged -= Core_ProfileChanged;
        }

        public IReadOnlyList<RateReading> GetReadings()
        {
            lock (_lock)
            {
                return Readings.ToList();
            }
        }

        public void LoadData()
        {
            try
            {
                if (File.Exists(JobManager.CurrentRateDataPath))
                {
                    // Ensure file is in the new format before loading
                    ConvertOldCsvToNewFormat(JobManager.CurrentRateDataPath);

                    SaveData(); // save any unrecorded data (rows still waiting for a product behind stay waiting, M2)

                    // Clear the existing readings before loading.
                    lock (_lock)
                    {
                        Readings.Clear();
                    }

                    if (CSVheaderValid(JobManager.CurrentRateDataPath))
                    {
                        string[] allLines = File.ReadAllLines(JobManager.CurrentRateDataPath);

                        // parse the lines (skip header)
                        for (int i = 1; i < allLines.Length; i++)
                        {
                            string line = allLines[i];
                            if (string.IsNullOrWhiteSpace(line))
                                continue;

                            string[] parts = line.Split(',');

                            // Now expecting 10 parts: Timestamp, Lat, Lon + 5 applied + width + elevation
                            // default elevation to 0 if missing.
                            if (parts.Length < 8)
                                continue;

                            // Parse basic values.
                            DateTime timestamp;
                            double latitude, longitude;

                            if (!DateTime.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out timestamp) ||
                            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out latitude) ||
                            !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out longitude))
                            {
                                continue;
                            }

                            // Parse applied rates.
                            List<double> appliedRates = new List<double>();
                            for (int j = 3; j < 8; j++)
                            {
                                double rate;
                                if (double.TryParse(parts[j], NumberStyles.Number, CultureInfo.InvariantCulture, out rate))
                                {
                                    appliedRates.Add(rate);
                                }
                            }

                            // Parse implement width
                            double width = double.TryParse(parts[8], NumberStyles.Number, CultureInfo.InvariantCulture, out double wd) ? wd : 0;
                            if (width < 0.1) width = Core.Sections.TotalWidth();  // fall back to current implement width

                            // Parse elevation
                            double elevation = 0;
                            if (parts.Length > 9)
                            {
                                elevation = double.TryParse(parts[9], NumberStyles.Number, CultureInfo.InvariantCulture, out double el) ? el : 0;
                            }

                            // per-product widths (ISOBUS, Width1-5), when the file has them
                            double[] productWidths = null;
                            if (parts.Length >= CSVwidthColumn + 5)
                            {
                                for (int j = 0; j < 5; j++)
                                {
                                    if (double.TryParse(parts[CSVwidthColumn + j], NumberStyles.Number, CultureInfo.InvariantCulture, out double pw))
                                    {
                                        if (productWidths == null) productWidths = new double[5];
                                        productWidths[j] = pw;
                                    }
                                }
                            }

                            // the unit each rate was recorded in (Unit1-5), when the file has them: a row in another unit than
                            // the product's now is converted to it, so a job whose units changed draws on one scale
                            string[] rateUnits = null;
                            if (parts.Length >= CSVunitColumn + 5)
                            {
                                rateUnits = new string[5];
                                for (int j = 0; j < 5; j++)
                                {
                                    rateUnits[j] = parts[CSVunitColumn + j].Trim();
                                    if (Core.Products != null && j < appliedRates.Count && appliedRates[j] != 0 && j < Props.MaxProducts - 2
                                        && clsProduct.RateUnitPerHa(rateUnits[j], out double RowPerHa, out ushort RowDDI)
                                        && clsProduct.RateUnitPerHa(Core.Products.Item(j).RateUnitText(), out double NowPerHa, out ushort NowDDI)
                                        && RowDDI == NowDDI && Math.Abs(RowPerHa / NowPerHa - 1) > 1e-9)     // same type only
                                    {
                                        appliedRates[j] *= RowPerHa / NowPerHa;
                                        rateUnits[j] = Core.Products.Item(j).RateUnitText();
                                    }
                                }
                            }

                            // each product's sections on (Sections1-5) and the widths they were recorded with, when the
                            // file has them (S6); a mask that doesn't fit the widths is left out (drawn full width)
                            bool[][] sectionMasks = null;
                            int[] sectionWidths = null;
                            if (parts.Length > CSVsectionWidthsColumn)
                            {
                                sectionWidths = ParseWidths(parts[CSVsectionWidthsColumn]);
                                if (sectionWidths != null)
                                {
                                    for (int j = 0; j < 5; j++)
                                    {
                                        bool[] Mask = ParseMask(parts[CSVsectionsColumn + j], sectionWidths.Length);
                                        if (Mask != null)
                                        {
                                            if (sectionMasks == null) sectionMasks = new bool[5][];
                                            sectionMasks[j] = Mask;
                                        }
                                    }
                                }
                            }

                            if (appliedRates.Count > 0)
                            {
                                var reading = new RateReading(timestamp, latitude, longitude, appliedRates.ToArray(), width, elevation, null, productWidths, rateUnits,
                                    sectionMasks, sectionWidths);
                                lock (_lock)
                                {
                                    Readings.Add(reading);
                                }
                            }
                        }
                    }

                    // After fully loading the CSV, set lastSavedIndex to the current count of readings.
                    lock (_lock)
                    {
                        lastSavedIndex = Readings.Count;
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("DataCollector/LoadData: " + ex.Message);
            }
        }

        // Update RecordReading method signature
        public void RecordReading(double latitude, double longitude, double[] appliedRates, double elevation = 0.0, byte?[] rxModes = null, double[] productWidths = null, string[] rateUnits = null)
        {
            QueueReading(latitude, longitude, 0, null, appliedRates, elevation, rxModes, productWidths, rateUnits);
        }

        /// <summary>A row at the tool point (Product_Offsets_Edit_List.md M2, Q3 a). A product OffsetsM[p] metres behind
        /// gets its rate in the row when it reaches the point (FillPending, at distance At + its offset); the row is kept
        /// until every product has filled in, then added. No offsets: added at once, as before.</summary>
        public void QueueReading(double latitude, double longitude, double At, double[] OffsetsM, double[] appliedRates, double elevation = 0.0,
            byte?[] rxModes = null, double[] productWidths = null, string[] rateUnits = null, bool[][] sectionMasks = null, int[] sectionWidths_cm = null,
            bool Edge = false, bool Closing = false)
        {
            // Edge (Section_Edge_Rows_Edit_List.md E2): a row at a section change, recorded however little the tool moved.
            // Closing: it carries the state just before the change; a product behind fills it in from the previous tick (E3)
            if (cEnabled)
            {
                // ISOBUS: RC's sections mean nothing, each product has its implement's width (§ 12b); WidthMeters = the widest
                double ImplementWidthMeters = (productWidths != null) ? productWidths.DefaultIfEmpty(0).Max() : Core.Sections.TotalWidth();

                bool IsValid = true;
                if (appliedRates == null || appliedRates.Length == 0 || appliedRates.Length > 5)
                {
                    IsValid = false;
                }
                else if (ImplementWidthMeters < 0.01)
                {
                    IsValid = false;
                }

                bool Moved = HasMoved(latitude, longitude);
                if (IsValid && (Moved || Edge))
                {
                    double[] Rates = (double[])appliedRates.Clone();
                    // S4: the masks as the rates; a product behind fills its own in with its rate (FillPending)
                    bool[][] Masks = (sectionMasks != null && sectionWidths_cm != null) ? new bool[Rates.Length][] : null;
                    if (Masks != null)
                    {
                        for (int p = 0; p < Masks.Length && p < sectionMasks.Length; p++) Masks[p] = sectionMasks[p];
                    }
                    var reading = new RateReading(DateTime.Now, latitude, longitude, Rates, ImplementWidthMeters, elevation, rxModes, productWidths, rateUnits,
                        Masks, Masks != null ? sectionWidths_cm : null);
                    PendingRow Row = new PendingRow { Reading = reading, At = At, Due = new double[Rates.Length], Filled = new bool[Rates.Length], Closing = Closing };
                    bool AllFilled = true;
                    for (int p = 0; p < Rates.Length; p++)
                    {
                        double Off = (OffsetsM != null && p < OffsetsM.Length) ? OffsetsM[p] : 0;
                        Row.Due[p] = At + Off;
                        Row.Filled[p] = Off <= 0;
                        if (!Row.Filled[p])
                        {
                            Rates[p] = 0;
                            if (Masks != null) Masks[p] = null;
                            AllFilled = false;
                        }
                    }

                    lock (_lock)
                    {
                        if (AllFilled && Pending.Count == 0)
                        {
                            Readings.Add(reading);
                        }
                        else
                        {
                            Pending.Add(Row);
                        }
                    }

                    if ((DateTime.Now - LastSaveTime).TotalSeconds > SaveIntervalSeconds)
                    {
                        SaveData(JobManager.CurrentRateDataPath);
                        LastSaveTime = DateTime.Now;
                    }
                }
            }
        }

        /// <summary>M2: each product whose offset has been passed (distance at or past the row's due point) fills in its
        /// rate now, and its sections on now (S4: delayed by its offset, so the product's own at that point); finished
        /// rows are added in order.</summary>
        public void FillPending(double Distance, double[] RatesNow, bool[][] MasksNow = null, double[] RatesPrev = null, bool[][] MasksPrev = null)
        {
            lock (_lock)
            {
                double[] RatesNowKept = RatesNow;
                bool[][] MasksNowKept = MasksNow;
                foreach (PendingRow Row in Pending)
                {
                    // E3: a closing row takes the previous tick's state: the product reaches the point in the same tick its
                    // delayed state changes, so the previous tick is the state before the change
                    bool UsePrev = Row.Closing && RatesPrev != null;
                    RatesNow = UsePrev ? RatesPrev : RatesNowKept;
                    MasksNow = UsePrev ? MasksPrev : MasksNowKept;
                    for (int p = 0; p < Row.Filled.Length; p++)
                    {
                        if (!Row.Filled[p] && Distance >= Row.Due[p])
                        {
                            Row.Reading.AppliedRates[p] = (RatesNow != null && p < RatesNow.Length) ? RatesNow[p] : 0;
                            bool[][] Masks = Row.Reading.SectionMasks;
                            if (Masks != null && p < Masks.Length)
                            {
                                bool[] Now = (MasksNow != null && p < MasksNow.Length) ? MasksNow[p] : null;
                                // only a mask over the same sections as the row's widths
                                Masks[p] = (Now != null && Now.Length == Row.Reading.SectionWidths_cm.Length) ? Now : null;
                            }
                            Row.Filled[p] = true;
                        }
                    }
                }
                while (Pending.Count > 0 && Pending[0].Filled.All(F => F))
                {
                    Readings.Add(Pending[0].Reading);
                    Pending.RemoveAt(0);
                }
            }
        }

        /// <summary>Rows still waiting are added as they are (a product that never reached them: 0), when the job, the
        /// profile or recording changes.</summary>
        public void FlushPending()
        {
            lock (_lock)
            {
                foreach (PendingRow Row in Pending) Readings.Add(Row.Reading);
                Pending.Clear();
            }
        }

        /// <summary>A product's units changed (Units_Plan.md § 11): its rates in the readings held now are multiplied by
        /// Factor and marked with the new unit, so the coverage map stays on one scale. Rows already saved keep the unit
        /// they were written in; LoadData converts them.</summary>
        public void ScaleProduct(int ProductID, double Factor, string NewUnit)
        {
            if (ProductID >= 0 && Factor > 0 && !double.IsInfinity(Factor))
            {
                lock (_lock)
                {
                    foreach (RateReading R in Readings)
                    {
                        if (ProductID < R.AppliedRates.Length && R.AppliedRates[ProductID] != 0)
                        {
                            R.AppliedRates[ProductID] *= Factor;
                            if (R.RateUnits != null && ProductID < R.RateUnits.Length) R.RateUnits[ProductID] = NewUnit;
                        }
                    }
                }
            }
        }

        // Update SaveData to include elevation
        public void SaveData(string DataFilePath = null)
        {
            try
            {
                if (DataFilePath == null) DataFilePath = LastSavePath;

                if (DataFilePath != null)
                {
                    LastSavePath = DataFilePath;
                    List<RateReading> snapshot;
                    lock (_lock)
                    {
                        snapshot = Readings.Skip(lastSavedIndex).ToList();
                        lastSavedIndex = Readings.Count;
                    }

                    if (snapshot.Count > 0 && CSVheaderValid())
                    {
                        using (var writer = new StreamWriter(DataFilePath, true))
                        {
                            foreach (var reading in snapshot)
                            {
                                string timestamp = reading.Timestamp.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
                                string lat = reading.Latitude.ToString(CultureInfo.InvariantCulture);
                                string lon = reading.Longitude.ToString(CultureInfo.InvariantCulture);
                                string basicValues = string.Format(CultureInfo.InvariantCulture, "{0},{1},{2}", timestamp, lat, lon);

                                string[] appliedColumns = new string[5];
                                for (int i = 0; i < 5; i++)
                                {
                                    if (i < reading.AppliedRates.Length)
                                    {
                                        appliedColumns[i] = reading.AppliedRates[i].ToString(CultureInfo.InvariantCulture);
                                    }
                                    else
                                    {
                                        appliedColumns[i] = string.Empty;
                                    }
                                }
                                string appliedData = string.Join(",", appliedColumns);

                                string implementWidthMeters = reading.ImplementWidthMeters.ToString(CultureInfo.InvariantCulture);
                                string elevation = reading.Elevation.ToString(CultureInfo.InvariantCulture);

                                string[] rxColumns = new string[5];
                                for (int i = 0; i < 5; i++)
                                {
                                    byte? Mode = (reading.RxModes != null && i < reading.RxModes.Length) ? reading.RxModes[i] : null;
                                    rxColumns[i] = Mode.HasValue ? Mode.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
                                }
                                string rxData = string.Join(",", rxColumns);

                                string[] widthColumns = new string[5];
                                for (int i = 0; i < 5; i++)
                                {
                                    bool Has = reading.ProductWidths != null && i < reading.ProductWidths.Length;
                                    widthColumns[i] = Has ? reading.ProductWidths[i].ToString(CultureInfo.InvariantCulture) : string.Empty;
                                }
                                string widthData = string.Join(",", widthColumns);

                                string[] unitColumns = new string[5];
                                for (int i = 0; i < 5; i++)
                                {
                                    bool Has = reading.RateUnits != null && i < reading.RateUnits.Length && reading.RateUnits[i] != null;
                                    unitColumns[i] = Has ? reading.RateUnits[i].Replace(",", " ") : string.Empty;
                                }
                                string unitData = string.Join(",", unitColumns);

                                // S6: Sections1-5 (hex mask) and SectionWidths (cm, ';' between)
                                string[] maskColumns = new string[5];
                                for (int i = 0; i < 5; i++)
                                {
                                    bool[] Mask = (reading.SectionMasks != null && i < reading.SectionMasks.Length) ? reading.SectionMasks[i] : null;
                                    maskColumns[i] = MaskText(Mask);
                                }
                                string maskData = string.Join(",", maskColumns);
                                string sectionWidths = reading.SectionWidths_cm != null
                                    ? string.Join(";", reading.SectionWidths_cm.Select(w => w.ToString(CultureInfo.InvariantCulture))) : string.Empty;

                                string csvLine = string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5},{6},{7},{8}", basicValues, appliedData, implementWidthMeters, elevation, rxData, widthData, unitData,
                                    maskData, sectionWidths);
                                writer.WriteLine(csvLine);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("DataCollector/SaveData: " + ex.Message);
            }
        }

        /// <summary>
        /// Converts a legacy CSV file (with TargetRate1-5 columns) to the new format
        /// that stores WidthMeters as the last column. In the converted file,
        /// TargetRate columns are removed and WidthMeters is populated from the
        /// current implement width.
        /// </summary>
        private void ConvertOldCsvToNewFormat(string dataFilePath)
        {
            string OldCSVheader = "Timestamp,Latitude,Longitude," + "AppliedRate1,AppliedRate2,AppliedRate3,AppliedRate4,AppliedRate5," + "TargetRate1,TargetRate2,TargetRate3,TargetRate4,TargetRate5";
            try
            {
                if (string.IsNullOrWhiteSpace(dataFilePath) || !File.Exists(dataFilePath))
                {
                    return;
                }

                string[] lines = File.ReadAllLines(dataFilePath);
                if (lines.Length == 0)
                {
                    return;
                }

                string header = lines[0];

                // Only convert if the file is clearly in the old format
                if (!string.Equals(header, OldCSVheader, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                double implementWidth = Core.Sections.TotalWidth();

                var newLines = new List<string>(lines.Length)
                {
                    CSVheader
                };

                for (int i = 1; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    string[] parts = line.Split(',');

                    // Old format: 3 (Timestamp, Lat, Lon) + 5 applied + 5 target = 13
                    if (parts.Length < 13)
                    {
                        continue;
                    }

                    // Copy first 8 columns (timestamp, lat, lon, applied1-5)
                    string[] newParts = new string[9];
                    for (int j = 0; j < 8; j++)
                    {
                        newParts[j] = parts[j];
                    }

                    // WidthMeters from current implement width
                    newParts[8] = implementWidth.ToString(CultureInfo.InvariantCulture);

                    newLines.Add(string.Join(",", newParts));
                }

                // Overwrite the file with the new format
                File.WriteAllLines(dataFilePath, newLines.ToArray());
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("DataCollector/ConvertOldCsvToNewFormat: " + ex.Message);
            }
        }

        // S6: a mask as hex, bit 0 = section 1 (up to 64 sections); "" = not recorded
        private static string MaskText(bool[] Mask)
        {
            string Result = string.Empty;
            if (Mask != null && Mask.Length <= clsOutputs.MaxMaskSections)
            {
                ulong Bits = 0;
                for (int s = 0; s < Mask.Length; s++)
                {
                    if (Mask[s]) Bits |= 1UL << s;
                }
                Result = Bits.ToString("X", CultureInfo.InvariantCulture);
            }
            return Result;
        }

        // a hex mask over Count sections; null when blank or not a mask
        private static bool[] ParseMask(string Text, int Count)
        {
            bool[] Result = null;
            string T = (Text ?? "").Trim();
            if (T != "" && Count > 0 && Count <= clsOutputs.MaxMaskSections
                && ulong.TryParse(T, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong Bits))
            {
                Result = new bool[Count];
                for (int s = 0; s < Count; s++) Result[s] = (Bits & (1UL << s)) != 0;
            }
            return Result;
        }

        // section widths "305;305;305", cm; null when blank or not widths
        private static int[] ParseWidths(string Text)
        {
            int[] Result = null;
            string T = (Text ?? "").Trim();
            if (T != "")
            {
                string[] Parts = T.Split(';');
                int[] W = new int[Parts.Length];
                bool Ok = Parts.Length <= clsOutputs.MaxMaskSections;
                for (int i = 0; i < Parts.Length && Ok; i++)
                {
                    Ok = int.TryParse(Parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out W[i]) && W[i] >= 0;
                }
                if (Ok) Result = W;
            }
            return Result;
        }

        private void Core_ProfileChanged(object sender, EventArgs e)
        {
            FlushPending();     // rows still waiting for a product behind belong to the profile being left (M2)
            LoadData();
        }

        private bool HasMoved(double latitude, double longitude)
        {
            // check for a movement of about 3.6 ft, 0.00001 degrees (5 decimal places)
            bool Result = false;
            double NewLat = Math.Round(latitude, 5);
            double NewLng = Math.Round(longitude, 5);
            if (NewLat != LastLatitude || NewLng != LastLongitude)
            {
                Result = true;
                LastLatitude = NewLat;
                LastLongitude = NewLng;
            }
            return Result;
        }

        private void Props_JobChanged(object sender, EventArgs e)
        {
            FlushPending();     // rows still waiting for a product behind belong to the job being left (M2)
            LoadData();
        }

        private class PendingRow
        {
            public RateReading Reading;
            public double At;           // distance (clsOffsets) when the row was made
            public double[] Due;        // per product: the distance at which it reaches the row
            public bool[] Filled;
            public bool Closing;        // a closing row (Section_Edge_Rows_Edit_List.md E3)
        }
    }
}
