using GMap.NET.WindowsForms;
using Newtonsoft.Json;
using RateController.Classes;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RateController.RateMap
{
    public static class FixedRateBands
    {
        // Ratios relative to target
        // 5 bands total
        public static readonly double[] Thresholds =
        {
            0.70,   // very low
            0.90,   // low
            1.10,   // on target
            1.30,   // high
                // >1.30 remainder 5th band
        };
    }

    public class Band
    {
        public string ColorHtml { get; set; }   // e.g. "#FF0000"
        public double Max { get; set; }
        public double Min { get; set; }
        public int ProductIndex { get; set; }   // 0 = ProductA, 1 = ProductB, ...
        public string ProductName { get; set; } // Store the product name used when the legend was saved
        public double TargetRate { get; set; }  // target rate used to determine band
    }

    /// <summary>
    /// Manages the legend rendering and layout for the map view.
    /// Renders a fixed-position legend using a PictureBox hosted on the GMap control.
    /// </summary>
    public class LegendManager : IDisposable
    {
        private readonly GMapControl gmap;
        private LegendObject cCurrentLegend;
        private bool cIsVisible;
        private bool cIsYieldData = false;
        private bool cLegendChanged = false;
        private int CurrentProduct = 0;
        private double LegendBaseValue = 0;
        private double _yieldMin = 0;
        private double _yieldMax = 1;
        private string _yieldCrop = "";
        private double _kgPerBushel = 0;    // 0 = not known, bushels not offered
        private Bitmap legendBitmap;
        private Font legendFont;
        private PictureBox legendHost;
        private List<Band> LoadedBands;

        public LegendManager(GMapControl gmap, bool IsYield = false)
        {
            cIsYieldData = IsYield;
            this.gmap = gmap ?? throw new ArgumentNullException(nameof(gmap));
            legendFont = new Font("Microsoft Sans Serif", 14);

            legendHost = new PictureBox
            {
                BackColor = Color.Transparent,
                SizeMode = PictureBoxSizeMode.AutoSize,
                Visible = false
            };
            this.gmap.Controls.Add(legendHost);
            legendHost.BringToFront();

            // Reposition on size changes
            this.gmap.SizeChanged += Gmap_SizeChanged;

            JobManager.JobChanged += JobManager_JobChanged;
            if (cIsYieldData)
            {
                legendHost.Click += YieldLegend_Click;
                Props.UnitsChanged += Props_UnitsChanged;
            }

            Reset();

            //string Name = "";
            //if (cIsYieldData)
            //{
            //    if (Props.UseMetric)
            //    {
            //        Name = "T/Ha";
            //    }
            //    else
            //    {
            //        Name = "Bus/ac";
            //    }
            //}
            //else
            //{
            //    Name = Core.Products.Item(MapController.ProductFilter).ProductName;
            //}

            //cCurrentLegend = new LegendObject
            //{
            //    Legend = new Dictionary<string, Color>(),
            //    Title = Name
            //};
            //UpdateTargetRates();
        }

        public event EventHandler LegendUpdated;

        public bool IsVisible
        { get { return cIsVisible; } }

        public bool LegendChanged
        { get { return cLegendChanged; } }

        /// <summary>The band for a trail segment, held at the previous segment's band (PrevBand, -1 = none) while the
        /// rate is within BandHold (of the base rate) beyond that band's edges, so a rate wobbling on an edge doesn't
        /// stripe the trail. Yield data: the plain band.</summary>
        public int BandIndexHeld(double value, int PrevBand)
        {
            const double BandHold = 0.03;
            int Result = BandIndex(value);
            if (!cIsYieldData && PrevBand >= 0 && PrevBand != Result && LegendBaseValue > 0)
            {
                var t = FixedRateBands.Thresholds;
                double ratio = value / LegendBaseValue;
                double Lower = PrevBand == 0 ? double.MinValue : t[PrevBand - 1] - BandHold;
                double Upper = PrevBand >= t.Length ? double.MaxValue : t[PrevBand] + BandHold;
                if (ratio >= Lower && ratio < Upper) Result = PrevBand;
            }
            return Result;
        }

        public int BandIndex(double value)
        {
            if (cIsYieldData)
            {
                double range = _yieldMax - _yieldMin;
                if (range <= 0) return 0;
                int band = (int)((value - _yieldMin) / range * 5);
                return Math.Max(0, Math.Min(4, band));
            }

            int Result = 0;
            if (LegendBaseValue > 0)
            {
                Result = 4;
                double ratio = value / LegendBaseValue;
                var t = FixedRateBands.Thresholds;

                for (int i = 0; i < t.Length; i++)
                {
                    if (ratio < t[i])
                    {
                        Result = i;
                        break;
                    }
                }
            }
            return Result;
        }

        // Called by YieldOverlayCreator after computing min/max yield from the data.
        // Sets up the yield colour bands and shows the legend.
        // Yields are kg/ha. kgPerBushel 0 = not known.
        public void SetYieldScale(double min, double max, string crop = "", double kgPerBushel = 0)
        {
            if (!cIsYieldData) return;
            _yieldCrop = crop ?? "";
            _kgPerBushel = kgPerBushel;
            _yieldMin = min;
            _yieldMax = max;
            CreateYieldLegend(min, max);
            Show();
        }

        public void Dispose()
        {
            try
            {
                if (gmap != null)
                {
                    gmap.SizeChanged -= Gmap_SizeChanged;
                }
                if (legendHost != null)
                {
                    if (gmap != null && gmap.Controls.Contains(legendHost))
                    {
                        gmap.Controls.Remove(legendHost);
                    }
                    legendHost.Image = null;
                    legendHost.Dispose();
                    legendHost = null;
                }
                legendBitmap?.Dispose();
                legendBitmap = null;
                legendFont?.Dispose();
                legendFont = null;

                JobManager.JobChanged -= JobManager_JobChanged;
                Props.UnitsChanged -= Props_UnitsChanged;
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("LegendManager/Dispose: " + ex.Message);
            }
        }

        public void EnsureLegendTop()
        {
            // PictureBox is a control; ensure it stays on top
            legendHost?.BringToFront();
        }

        public void Hide()
        {
            try
            {
                if (legendHost != null)
                {
                    if (legendHost.Image != null) legendHost.Image = null;
                    legendHost.Visible = false;
                }
                if (legendBitmap != null)
                {
                    legendBitmap.Dispose();
                    legendBitmap = null;
                }
                cIsVisible = false;
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("LegendManager/Clear: " + ex.Message);
            }
        }

        public void OnMapZoomChanged()
        {
            PositionLegendHost();
        }

        public void Reset()
        {
            Load();
            UpdateLBV();
        }

        public void ResetLegendChanged()
        {
            cLegendChanged = false;
        }

        public void Show()
        {
            if (cCurrentLegend == null || cCurrentLegend.Bands == null || cCurrentLegend.Bands.Count == 0
                || MapController.CurrentMapState == MapState.Preview)
            {
                Hide();
                return;
            }

            const int itemHeight = 25;
            const int leftMargin = 10;
            const int swatch = 20;
            const int gap = 10;
            const int rightMargin = 10;
            const int dashGap = 6;

            // Create underline font for title
            Font underlineFont = null;

            try
            {
                underlineFont = new Font(legendFont, legendFont.Style | FontStyle.Underline);

                // Measure max widths of left and right values and title
                float maxLeftWidth = 0;
                float maxRightWidth = 0;
                float dashWidth;
                float titleWidth = 0;
                float titleHeight = 0;

                using (var bmp = new Bitmap(1, 1))
                using (var g = Graphics.FromImage(bmp))
                {
                    dashWidth = g.MeasureString("-", legendFont).Width;

                    int count = 0;
                    foreach (var kv in cCurrentLegend.Bands)
                    {
                        var parts = kv.Key.Split('-');
                        if (parts.Length != 2)
                        {
                            continue;
                        }

                        var left = parts[0].Trim();
                        var right = parts[1].Trim();
                        if (count == 0) left = "0";
                        if (count == (cCurrentLegend.Bands.Count - 1)) right = "";
                        count++;

                        maxLeftWidth = Math.Max(maxLeftWidth, g.MeasureString(left, legendFont).Width);
                        maxRightWidth = Math.Max(maxRightWidth, g.MeasureString(right, legendFont).Width);
                    }

                    if (cCurrentLegend.Title != null)
                    {
                        var titleSize = g.MeasureString(cCurrentLegend.Title, underlineFont);
                        titleWidth = titleSize.Width;
                        titleHeight = titleSize.Height;
                    }
                }

                int textBlockWidth = (int)Math.Ceiling(maxLeftWidth + dashGap + dashWidth + dashGap + maxRightWidth);

                int contentWidth = swatch + gap + textBlockWidth;
                int legendItemsHeight = cCurrentLegend.Bands.Count * itemHeight;
                int titlePadding = 8; // vertical space between top and title / title and first item
                int legendHeight = (int)Math.Ceiling(titleHeight) + (titlePadding * 2) + legendItemsHeight + (leftMargin * 2);
                int legendWidth = Math.Max(120, (int)Math.Ceiling(Math.Max(titleWidth, leftMargin + contentWidth + rightMargin)));

                legendBitmap?.Dispose();
                legendBitmap = new Bitmap(legendWidth, legendHeight);

                using (var g2 = Graphics.FromImage(legendBitmap))
                using (var backBrush = new SolidBrush(Color.Black))
                {
                    g2.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                    g2.FillRectangle(backBrush, 0, 0, legendWidth, legendHeight);

                    // Center the swatch + text block inside the legend
                    int anchorStartX = Math.Max(leftMargin, (legendWidth - contentWidth) / 2);

                    float titleY = leftMargin;
                    int y;

                    if (cCurrentLegend.Title != null)
                    {
                        var titleSize = g2.MeasureString(cCurrentLegend.Title, underlineFont);
                        float titleX = (legendWidth - titleSize.Width) / 2f;
                        g2.DrawString(cCurrentLegend.Title, underlineFont, Brushes.White, new PointF(titleX, titleY));

                        y = (int)(titleY + titleSize.Height + titlePadding);
                    }
                    else
                    {
                        // No title => start items just below margin
                        y = leftMargin;
                    }

                    int count = 0;
                    foreach (var kv in cCurrentLegend.Bands)
                    {
                        Color color = kv.Value;
                        int swatchTop = y + (itemHeight - swatch) / 2;

                        using (var brush = new SolidBrush(color))
                        {
                            g2.FillRectangle(brush, anchorStartX, swatchTop, swatch, swatch);
                            g2.DrawRectangle(Pens.White, anchorStartX, swatchTop, swatch, swatch);
                        }

                        var parts = kv.Key.Split('-');
                        string left = parts.Length > 0 ? parts[0].Trim() : string.Empty;
                        string right = parts.Length > 1 ? parts[1].Trim() : string.Empty;
                        if (count == 0) left = "0";
                        if (count == (cCurrentLegend.Bands.Count - 1)) right = "";
                        count++;

                        var leftSize = g2.MeasureString(left, legendFont);
                        var rightSize = g2.MeasureString(right, legendFont);
                        var dashSize = g2.MeasureString("-", legendFont);

                        float textY = y + (itemHeight - leftSize.Height) / 2f;

                        float textStartX = anchorStartX + swatch + gap;

                        // Left value (left-aligned)
                        g2.DrawString(left, legendFont, Brushes.White,
                            new PointF(textStartX, textY));

                        // Dash (centered)
                        float dashX = textStartX + maxLeftWidth + dashGap;
                        g2.DrawString("-", legendFont, Brushes.White,
                            new PointF(dashX, textY));

                        // Right value (right-aligned)
                        float rightX = textStartX + maxLeftWidth + dashGap + dashSize.Width + dashGap
                                       + maxRightWidth - rightSize.Width;

                        g2.DrawString(right, legendFont, Brushes.White,
                            new PointF(rightX, textY));

                        y += itemHeight;
                    }
                }

                legendHost.Image = legendBitmap;
                legendHost.Visible = true;
                PositionLegendHost();
                cIsVisible = true;
                EnsureLegendTop();
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("LegendManager/UpdateLegend: " + ex.Message);
            }
            finally
            {
                if (underlineFont != null)
                {
                    underlineFont.Dispose();
                }
            }
        }

        public void UpdateLBV()
        {
            if (!cIsYieldData)
            {
                double CurrentTarget = LegendBaseValue;

                clsProduct Prd = Core.Products.Item(MapController.ProductFilter);
                if (Prd.ProductOn(false))
                {
                    if (Props.IsobusMode)
                    {
                        // RC's base rate drives nothing in ISOBUS mode: centre on the implement's base rate (its VT base
                        // rate), fixed through the map's zones as RC's base rate is without ISOBUS
                        if (Prd.ImplementBaseRate(out double BaseRate))
                        {
                            CurrentTarget = BaseRate;
                        }
                        else
                        {
                            // VT base rate not known (an older AOG-TaskController): centre on the reported rate; move the
                            // centre only on a change over 20 % so the legend doesn't follow every wobble, rounded to 2
                            // significant figures
                            double Actual = Prd.CurrentRate();
                            if (Actual > 0 && (LegendBaseValue <= 0 || Math.Abs(Actual - LegendBaseValue) > 0.2 * LegendBaseValue))
                            {
                                CurrentTarget = RoundSignificant(Actual, 2);
                            }
                        }
                    }
                    else
                    {
                        // product is being applied update legend target based on current rate
                        CurrentTarget = Prd.TargetRate(true);
                    }
                }

                bool Changed = ((LegendBaseValue != CurrentTarget) || (MapController.ProductFilter != CurrentProduct));

                if (Changed)
                {
                    CurrentProduct = MapController.ProductFilter;
                    LegendBaseValue = CurrentTarget;
                    string title = Prd.ProductName;
                    CreateLegend(LegendBaseValue, title);
                    LegendUpdated?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        private const double HaToAc = 2.47105;
        private const double LbToKg = 0.45359237;

        // The unit choice, kept separately for metric and imperial. "weight" = kg/ha or lb/ac,
        // anything else = t/ha or bu/ac.
        private static string YieldUnitKey
        { get { return Props.UseMetric ? "MapYieldUnitMetric" : "MapYieldUnitImperial"; } }

        private bool YieldUnitChoice
        { get { return Props.UseMetric || _kgPerBushel > 0; } }

        private void YieldLegend_Click(object sender, EventArgs e)
        {
            if (!cIsVisible || !YieldUnitChoice) return;
            Props.SetAppProp(YieldUnitKey, Props.GetAppProp(YieldUnitKey) == "weight" ? "standard" : "weight");
            RefreshYieldUnits();
        }

        private void Props_UnitsChanged(object sender, EventArgs e)
        {
            if (gmap.IsHandleCreated && gmap.InvokeRequired) gmap.BeginInvoke(new Action(RefreshYieldUnits));
            else RefreshYieldUnits();
        }

        private void RefreshYieldUnits()
        {
            if (legendHost == null || cCurrentLegend == null) return;
            CreateYieldLegend(_yieldMin, _yieldMax);    // also while hidden, for when it is shown again
            if (cIsVisible) Show();
        }

        private void CreateYieldLegend(double min, double max)
        {
            try
            {
                // from kg/ha
                bool byWeight = Props.GetAppProp(YieldUnitKey) == "weight";
                double scale;
                string unit;
                if (Props.UseMetric)
                {
                    scale = byWeight ? 1.0 : 0.001;
                    unit = byWeight ? "kg/ha" : "t/ha";
                }
                else
                {
                    if (_kgPerBushel <= 0) byWeight = true;
                    scale = 1.0 / HaToAc / (byWeight ? LbToKg : _kgPerBushel);
                    unit = byWeight ? "lb/ac" : "bu/ac";
                }
                string title = string.Format("{0} ({1})", _yieldCrop == "" ? "Yield" : _yieldCrop, unit);
                if (YieldUnitChoice) title += " \u25B8";    // tap for the other unit

                double step = (max - min) / 5.0;

                // enough decimals that no two bands read the same; t/ha always has one
                double shown = step * scale;
                string format = shown >= 1 && unit != "t/ha" ? "F0" : shown >= 0.1 ? "F1" : "F2";
                var bands = new Dictionary<string, Color>();
                for (int i = 0; i < 5; i++)
                {
                    double lo  = (min + i * step) * scale;
                    double hi  = (min + (i + 1) * step) * scale;
                    string lbl = lo.ToString(format) + " - " + hi.ToString(format);
                    bands[lbl] = Palette.GetColor(i, true, 255);
                }

                cCurrentLegend = new LegendObject { Bands = bands, Title = title };
                cLegendChanged = true;
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("LegendManager/CreateYieldLegend: " + ex.Message);
            }
        }

        private static double RoundSignificant(double Value, int Digits)
        {
            double Result = Value;
            if (Value > 0)
            {
                double Scale = Math.Pow(10, Math.Floor(Math.Log10(Value)) + 1 - Digits);
                Result = Math.Round(Value / Scale) * Scale;
            }
            return Result;
        }

        private void CreateLegend(double BaseValue, string NewTitle)
        {
            try
            {
                var LegendBands = new Dictionary<string, Color>();

                // create bands
                if (BaseValue < 0.1) BaseValue = 10;  // placeholder for 0 target rate
                bool LargeNumbers = (BaseValue >= 1000);

                double[] Band = new double[4];
                for (int i = 0; i < 4; i++)
                {
                    Band[i] = FixedRateBands.Thresholds[i] * BaseValue;
                }

                // Determine formatting and increment rules based on magnitude
                string format = LargeNumbers ? "N0" : "N1";
                double increment = LargeNumbers ? 1.0 : 0.1;

                double min = 0;
                double max = 0;
                string mn = "0";
                string mx;
                for (int i = 0; i < 5; i++)
                {
                    if (i == 4)
                    {
                        mx = " ";
                    }
                    else
                    {
                        max = Math.Round((Band[i] - increment), 3);
                        mx = max.ToString(format, CultureInfo.CurrentCulture);
                    }

                    var color = Palette.GetColor(i, cIsYieldData, 255);
                    LegendBands.Add(string.Format(CultureInfo.CurrentCulture, "{0} - {1}", mn, mx), color);

                    if (i < 4)
                    {
                        min = Math.Round(Band[i], 3);
                        mn = min.ToString(format, CultureInfo.CurrentCulture);
                    }
                }

                cCurrentLegend = new LegendObject
                {
                    Bands = LegendBands,
                    Title = NewTitle
                };

                Save();
                if (cIsVisible) Show();  // update legend display
                cLegendChanged = true;
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("LegendManager/CreateLegend: " + ex.Message);
            }
        }

        private void Gmap_SizeChanged(object sender, EventArgs e)
        {
            PositionLegendHost();
        }

        private void JobManager_JobChanged(object sender, EventArgs e)
        {
            Load();
        }

        private string LegendPath()
        {
            string Result = "";
            Job job = JobManager.CurrentJob;
            if (job != null)
            {
                if (cIsYieldData)
                {
                    Result = Path.Combine(job.JobFolder, "YieldLegend.json");
                }
                else
                {
                    Result = Path.Combine(job.JobFolder, "AppliedLegend.json");
                }
            }
            return Result;
        }

        private void Load()
        {
            try
            {
                bool Loaded = false;
                var CurrentBands = new Dictionary<string, Color>();
                string path = LegendPath();

                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    LoadedBands = JsonConvert.DeserializeObject<List<Band>>(json);
                    if (LoadedBands != null && LoadedBands.Count > 0)
                    {
                        // Filter to current product
                        var filtered = LoadedBands
                                    .Where(b => b.ProductIndex == MapController.ProductFilter)
                                    .OrderBy(b => b.Min)
                                    .ToList();
                        if (filtered.Count > 0 && filtered.Count < 6)
                        {
                            // Determine formatting rules based on magnitude
                            double Max = filtered.Max(b => b.Max);
                            bool LargeNumbers = Max >= 1000;
                            string format = LargeNumbers ? "N0" : "N1";
                            string LegendTitle = filtered.FirstOrDefault().ProductName;
                            LegendBaseValue = filtered.FirstOrDefault().TargetRate;

                            for (int i = 0; i < filtered.Count; i++)
                            {
                                var Bnd = filtered[i];

                                // the top band is open-ended (saved with Max 0): "9.8 - " as CreateLegend shows it
                                string maxText = (i == filtered.Count - 1 && Bnd.Max <= Bnd.Min) ? " " : Bnd.Max.ToString(format, CultureInfo.CurrentCulture);
                                string label = string.Format(CultureInfo.CurrentCulture, "{0} - {1}",
                                    Bnd.Min.ToString(format, CultureInfo.CurrentCulture), maxText);

                                CurrentBands[label] = ColorTranslator.FromHtml(Bnd.ColorHtml);
                            }

                            cCurrentLegend = new LegendObject
                            {
                                Bands = CurrentBands,
                                Title = LegendTitle
                            };
                            Loaded = true;
                        }
                    }
                }

                if (!Loaded)
                {
                    if (cIsYieldData)
                    {
                        // todo create legend from yield data
                        cCurrentLegend = null;
                    }
                    else
                    {
                        LegendBaseValue = GetBaseValue();
                        string Title = Core.Products.Item(MapController.ProductFilter).ProductName;
                        CreateLegend(LegendBaseValue, Title);
                    }
                }
                LegendUpdated?.Invoke(this, EventArgs.Empty);
                if (cIsVisible) Show(); // update legend display
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("LegendManager/Load: " + ex.Message);
            }
        }

        private void PositionLegendHost()
        {
            if (legendHost == null || legendBitmap == null || !legendHost.Visible || gmap == null) return;

            int marginTop = 10;
            int marginRight = 10;

            // Default: applied data legend at top-right
            int rightOffset = 0;

            // If this instance is configured for yield, shift it left by its own width + a small gap
            if (cIsYieldData)
            {
                // 10px gap between yield (left) and applied (right)
                rightOffset = legendHost.Width + 10;
            }

            legendHost.Left = gmap.Width - legendHost.Width - marginRight - rightOffset;
            legendHost.Top = marginTop;
            legendHost.BringToFront();
        }

        private void Save()
        {
            try
            {
                if (LoadedBands == null) LoadedBands = new List<Band>();

                // one legend per product: replace this product's bands. Adding a new set beside the old
                // ones kept the first legend saved (Load only takes up to 5 bands per product), or none.
                LoadedBands.RemoveAll(b => b.ProductIndex == MapController.ProductFilter);

                foreach (var kvp in cCurrentLegend.Bands)
                {
                    var parts = kvp.Key.Split('-');
                    if (parts.Length != 2) continue;

                    string leftText = parts[0].Trim();
                    string rightText = parts[1].Trim();

                    // the top band is open-ended ("9.8 - "): its Max is stored as 0
                    double min = double.TryParse(leftText, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out double mn) ? mn : 0;
                    double max = double.TryParse(rightText, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out double mx) ? mx : 0;

                    LoadedBands.Add(new Band
                    {
                        Min = min,
                        Max = max,
                        ColorHtml = ColorTranslator.ToHtml(kvp.Value),
                        ProductIndex = MapController.ProductFilter,
                        ProductName = cCurrentLegend.Title,
                        TargetRate = LegendBaseValue
                    });
                }

                if (LoadedBands.Count > 0)
                {
                    var json = JsonConvert.SerializeObject(LoadedBands, Formatting.Indented);
                    File.WriteAllText(LegendPath(), json);
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("LegendManager/Save: " + ex.Message);
            }
        }

        private double GetBaseValue()
        {
            // Try to get base value from actual applied rate data
            var readings = MapController.RateCollector.GetReadings();
            double detectedBase = 0;
            if (readings != null && readings.Count > 0)
            {
                int pf = MapController.ProductFilter;
                var nonZero = readings
                    .Where(r => r.AppliedRates != null && r.AppliedRates.Length > pf && r.AppliedRates[pf] > 0)
                    .Select(r => r.AppliedRates[pf])
                    .ToList();
                if (nonZero.Count > 0)
                    detectedBase = nonZero.Average();
            }
            return detectedBase > 0 ? detectedBase : Core.Products.Item(MapController.ProductFilter).TargetRate(true);
        }
    }

    public class LegendObject
    {
        public Dictionary<string, Color> Bands { get; set; }
        public string Title { get; set; }
    }
}