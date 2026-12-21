using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RateController.RateMap
{
    public class RateReading
    {
        public RateReading(DateTime timestamp, double latitude, double longitude, double[] appliedRates, double widthMeters, double elevation = 0.0, byte?[] rxModes = null, double[] productWidths = null, string[] rateUnits = null,
            bool[][] sectionMasks = null, int[] sectionWidths_cm = null)
        {
            SectionMasks = sectionMasks;
            SectionWidths_cm = sectionWidths_cm;
            RateUnits = rateUnits;
            Timestamp = timestamp;
            Latitude = latitude;
            Longitude = longitude;
            AppliedRates = appliedRates;
            ImplementWidthMeters = widthMeters;
            Elevation = elevation;
            RxModes = rxModes;
            ProductWidths = productWidths;
            if (ImplementWidthMeters < 0.1) ImplementWidthMeters = 0.1;
        }

        public double[] AppliedRates { get; }

        /// <summary>Per product, DDI 288 as an ISOBUS implement reports it (CSV RxMode1-5); null = not an ISOBUS
        /// product, or a reading loaded from a file (only written, not read back).</summary>
        public byte?[] RxModes { get; }

        /// <summary>Per product, the implement's working width in m (CSV Width1-5, ISOBUS mode, RC_Isobus_Mode_Design.md
        /// § 12b); null outside ISOBUS mode or in an older file: ImplementWidthMeters applies to every product.</summary>
        public double[] ProductWidths { get; }

        /// <summary>Per product, the unit its applied rate was recorded in (CSV Unit1-5, e.g. "US Gal/ac", Units_Plan.md
        /// § 11); "" when the product wasn't on, null for an older reading. Loaded rows are already converted to the
        /// product's unit at load.</summary>
        public string[] RateUnits { get; }

        /// <summary>Per product, its sections on at this ground point (Section_Mapping_Edit_List.md S3, CSV Sections1-5),
        /// left to right; a null array or entry = not recorded (drawn full width). A product behind fills its entry in
        /// when it reaches the point (DataCollector.FillPending).</summary>
        public bool[][] SectionMasks { get; }

        /// <summary>The enabled sections' widths, cm, left to right, when the row was made (CSV SectionWidths); null = not
        /// recorded.</summary>
        public int[] SectionWidths_cm { get; }

        public double Latitude { get; }
        public double Longitude { get; }
        public double ImplementWidthMeters { get; }
        public DateTime Timestamp { get; }
        public double Elevation { get; }

        /// <summary>The width to draw the product with: its own when recorded (over 0.1 m), else ImplementWidthMeters.</summary>
        public double WidthFor(int Product)
        {
            double Result = ImplementWidthMeters;
            if (ProductWidths != null && Product >= 0 && Product < ProductWidths.Length && ProductWidths[Product] >= 0.1) Result = ProductWidths[Product];
            return Result;
        }

        /// <summary>S9: the strips to draw the product with, its sections on; the whole width when no mask was recorded.</summary>
        public List<TrailSpan> SpansFor(int Product)
        {
            bool[] Mask = (SectionMasks != null && Product >= 0 && Product < SectionMasks.Length) ? SectionMasks[Product] : null;
            return TrailSpan.FromMask(Mask, SectionWidths_cm, WidthFor(Product));
        }
    }
}
