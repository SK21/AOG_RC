using System;
using System.Drawing;

namespace RateController.RateMap
{
    public static class Palette
    {
        public const byte TargetZoneTransparency = 150;
        public const byte ZoneTransparency = 150;

        // Rate zones: Blue=low rate, Red=high rate
        private static readonly Color[] Colors = new Color[]
        {
            Color.FromArgb(  0,   0, 180),  // Dark blue   - lowest rate
            Color.FromArgb(  0,  80, 255),  // Blue
            Color.FromArgb(  0, 200, 220),  // Cyan
            Color.FromArgb(  0, 180, 160),  // Teal
            Color.FromArgb(  0, 170,   0),  // Green
            Color.FromArgb(150, 210,   0),  // Yellow-green
            Color.FromArgb(255, 230,   0),  // Yellow
            Color.FromArgb(255, 165,   0),  // Amber
            Color.FromArgb(255,  80,   0),  // Orange
            Color.FromArgb(200,   0,   0),  // Red         - highest rate
        };

        // Yield map and productivity zones, red to blue so that red-green color-blind users can tell them apart. YieldFlo uses the same (frmYieldMap.BandColors)
        private static readonly Color[] YieldColors = new Color[]
        {
            Color.FromArgb(215,  25,  28),  // Red          - lowest yield
            Color.FromArgb(253, 174,  97),  // Light orange
            Color.FromArgb(255, 255, 191),  // Pale yellow
            Color.FromArgb(171, 217, 233),  // Light blue
            Color.FromArgb( 44, 123, 182),  // Blue         - highest yield
        };

        // bands in the yield legend (LegendManager.CreateYieldLegend)
        private const int YieldBands = 5;

        /// <summary>
        /// Color for a productivity zone, z=0 is lowest potential: the yield legend's colors, so zones read as the yield map does.
        /// </summary>
        public static Color GetProductivityColor(int z, int zoneCount, byte trns = TargetZoneTransparency)
        {
            int    last = YieldBands - 1;
            double t    = zoneCount <= 1 ? last : Math.Max(0, Math.Min(last, (double)z / (zoneCount - 1) * last));
            if (zoneCount <= YieldBands) t = Math.Round(t);     // a legend color, blends only when there are more zones than colors

            int    lo = Math.Min(last - 1, (int)t);
            double f  = t - lo;
            Color  a  = YieldColors[lo];
            Color  b  = YieldColors[lo + 1];
            return Color.FromArgb(trns,
                (int)(a.R + (b.R - a.R) * f),
                (int)(a.G + (b.G - a.G) * f),
                (int)(a.B + (b.B - a.B) * f));
        }

        public static Color GetColor(int index, bool IsYieldData = false, byte trns = ZoneTransparency)
        {
            Color Result;

            if (IsYieldData)
            {
                int safeIndex = index % YieldColors.Length;
                if (safeIndex < 0) safeIndex += YieldColors.Length;  // in case of a negative index
                Result = YieldColors[safeIndex];
            }
            else
            {
                int safeIndex = index % Colors.Length;
                if (safeIndex < 0) safeIndex += Colors.Length;  // in case of a negative index
                Result = Colors[safeIndex];
            }

            return Color.FromArgb(trns, Result);
        }
    }
}