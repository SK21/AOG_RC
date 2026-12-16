using RateController.Classes;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RateController.RateMap
{
    // Map_Units_Design.md: zone rates are metric on disk and in memory (L/ha, kg/ha, seeds/ha; per minute or hour for a
    // product with such a rate), with the unit saved per product. They are converted only where a rate is shown, entered or
    // used as a target, so a change of a product's unit never touches the map.
    public static class MapUnits
    {
        // per product, how a form shows and enters the map's rates. Taken when the form fills its boxes and used again to save
        // them, so a unit change while the form is open can't change a rate.
        public class Shown
        {
            public double[] Factors;    // shown = stored / factor
            public string[] Metric;     // the stored unit
            public bool[] Picked;       // false = ISOBUS mode, the product never had a unit: pick one before entering a rate
            public string[] Text;       // the shown unit, "" = none to show yet
            public bool[] Wrong;        // the map is in another type of unit: shown in the map's unit, not used

            /// <summary>The product's rates are in this unit (import).</summary>
            public void Set(int ProductID, QuantityUnits Unit, byte Coverage)
            {
                ushort DDI = clsProduct.UnitDDI(Unit);
                double Factor = clsProduct.UnitFactor(Unit, 0);
                Set(ProductID, UnitOf(DDI, Factor, Coverage, ""), FactorOf(DDI, Factor, Coverage), clsProduct.RateUnitText(Unit, Coverage));
            }

            public void Set(int ProductID, string MetricUnit, double Factor, string ShownText)
            {
                Metric[ProductID] = MetricUnit;
                Factors[ProductID] = Factor;
                Text[ProductID] = ShownText;
            }
        }

        /// <summary>Every product in its own unit, "" for an ISOBUS product that never had one.</summary>
        public static Shown OfProducts()
        {
            bool[] Picked = Enumerable.Range(0, ZoneFields.Products.Length).Select(i => Classes.Isobus.clsIsobusProducts.UnitPicked(i)).ToArray();
            return new Shown
            {
                Factors = ProductFactors(),
                Metric = ProductUnits(),
                Picked = Picked,
                Text = Picked.Select((P, i) => P ? Core.Products.Item(i).RateUnitText() : "").ToArray(),
                Wrong = new bool[Picked.Length]
            };
        }

        public const string Unknown = "?";      // a map from before units were saved, without a sidecar: not used until asked
        private const double AcresPerHa = 2.47105;

        /// <summary>The metric unit a rate in these product units is saved in. An Other unit without a type or factor can't
        /// be converted: its own name, rates as typed.</summary>
        public static string UnitOf(ushort DDI, double Factor, byte Coverage, string Description)
        {
            bool Known = DDI != 0 && Factor > 0;
            string Quantity = Description ?? "";
            if (Known) Quantity = DDI == 1 ? "L" : (DDI == 6 ? "kg" : "seeds");
            return Quantity + "/" + (Known && Coverage == 0 ? "ha" : Props.CoverageAbbr[Math.Min(Coverage, (byte)3)]);
        }

        /// <summary>One rate unit of the product (e.g. 1 lb/ac) in UnitOf; 1 = not converted.</summary>
        public static double FactorOf(ushort DDI, double Factor, byte Coverage)
        {
            return DDI != 0 && Factor > 0 ? Factor * (Coverage == 0 ? AcresPerHa : 1) : 1;
        }

        public static string UnitOf(clsProduct Prd)
        {
            return UnitOf(Prd.QuantityDDI, Prd.QuantityFactor, Prd.CoverageUnits, Prd.QuantityDescription);
        }

        public static double FactorOf(clsProduct Prd)
        {
            return FactorOf(Prd.QuantityDDI, Prd.QuantityFactor, Prd.CoverageUnits);
        }

        public static string[] ProductUnits()
        {
            return Enumerable.Range(0, ZoneFields.Products.Length).Select(i => UnitOf(Core.Products.Item(i))).ToArray();
        }

        public static double[] ProductFactors()
        {
            return Enumerable.Range(0, ZoneFields.Products.Length).Select(i => FactorOf(Core.Products.Item(i))).ToArray();
        }

        /// <summary>Copies of the zones with each product's rates multiplied by its factor.</summary>
        public static List<MapZone> Scaled(IEnumerable<MapZone> Zones, double[] Factors)
        {
            List<MapZone> Result = new List<MapZone>();
            foreach (MapZone Zone in Zones)
            {
                var Rates = new Dictionary<string, double>();
                for (int i = 0; i < ZoneFields.Products.Length; i++)
                {
                    string Key = ZoneFields.Products[i];
                    Rates[Key] = (Zone.Rates.TryGetValue(Key, out double Rate) ? Rate : 0) * Factors[i];
                }
                Result.Add(new MapZone(Zone.Name, Zone.Geometry, Rates, Zone.ZoneColor, Zone.ZoneType));
            }
            return Result;
        }

        /// <summary>The rate to save for one entered on a form: the stored one when the form still shows it rounded (N1, or
        /// N0 from 1000 in the zone list), so saving a form doesn't round the rates nobody changed.</summary>
        public static double Entered(double Value, double Stored, double Factor, bool WholeThousands = false)
        {
            double Shown = Stored / Factor;
            double Half = WholeThousands && Shown >= 1000 ? 0.5 : 0.05;
            return Math.Abs(Value - Shown) <= Half + 1e-6 ? Stored : Value * Factor;
        }
    }
}
