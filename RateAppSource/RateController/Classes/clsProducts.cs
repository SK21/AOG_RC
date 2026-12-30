using RateController.Language;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace RateController.Classes
{
    public class clsProducts
    {
        public IList<clsProduct> Items; // access records by index
        private List<clsProduct> cProducts = new List<clsProduct>();
        private ProductState[] cProductsState = new ProductState[Props.MaxProducts];
        private DateTime LastSave;

        public clsProducts()
        {
            Items = cProducts.AsReadOnly();
            Core.UpdateStatus += Core_UpdateStatus;
            Core.AppExit += Core_AppExit;

            for (int i = 0; i < Props.MaxProducts; i++)
            {
                cProductsState[i] = ProductState.Off;
            }
        }

        public double[] BaseRates()
        {
            int ProductCount = Props.MaxProducts - 2;   // last 2 are fans
            double[] Result = new double[ProductCount];

            if (cProducts.Count >= ProductCount)
            {
                for (int i = 0; i < ProductCount; i++)
                {
                    Result[i] = cProducts[i].Enabled ? cProducts[i].RateSet : 0;
                }
            }
            return Result;
        }

        public bool Connected()
        {
            bool Result = false;
            try
            {
                if (cProducts.Count > 0)
                {
                    // returns true if at least one module is connected
                    for (int i = 0; i < Props.MaxProducts; i++)
                    {
                        if (cProducts[i].RateSensorData.Connected())
                        {
                            Result = true;
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsProducts/Connected: " + ex.Message);
            }
            return Result;
        }

        // True when a product on the given module is actively calibrating (calibrate object
        // powered on). Scopes calibration behaviour (PGN32500 command bits, forced relays) to
        // the modules actually involved, so uninvolved modules run normally during calibration.
        public bool CalibrationOnModule(int moduleID)
        {
            bool Result = false;
            try
            {
                foreach (clsProduct P in cProducts)
                {
                    if (P.ModuleID == moduleID && P.CalibrateOjbect?.PowerOn == true)
                    {
                        Result = true;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsProducts/CalibrationOnModule: " + ex.Message);
            }
            return Result;
        }

        public clsProduct Item(int ProdID)  // access records by Product ID
        {
            int IDX = ListID(ProdID);
            if (IDX == -1) throw new ArgumentOutOfRangeException();
            return cProducts[IDX];
        }

        public void Load()
        {
            cProducts.Clear();

            for (int i = 0; i < Props.MaxProducts; i++)
            {
                clsProduct Prd = new clsProduct(i);
                cProducts.Add(Prd);
                Prd.Load();

                if (Prd.IsNew())
                {
                    AssignNextUnusedModSen(Prd);

                    Prd.ProductName = "Prod  " + (char)(65 + i);
                    Prd.ControlType = ControlTypeEnum.Valve;
                    Prd.QuantityUnit = QuantityUnits.GallonsImp;    // shown as "Gallons"
                    Prd.CoverageUnits = 0;
                    Prd.MeterCal = 1;
                    Prd.EnableProdDensity = false;
                    Prd.ProdDensity = 0;
                    Prd.RateSet = 0;
                    Prd.RateAlt = 100;
                    Prd.TankSize = 1000;
                    Prd.CurrentTankAmount = 1000;
                    Prd.LoadSensorSettings();
                    // a new fan is Monitor Only (Document Applied); Control Speed is chosen on Settings
                    Prd.AppMode = Prd.ControlType == ControlTypeEnum.Fan ? ApplicationMode.DocumentApplied : ApplicationMode.ControlledUPM;
                    Prd.OffRateSetting = 0;
                    Prd.MinUPM = 0;
                    Prd.UseMinUPMbySpeed = true;   // by-speed is the default minimum mode for new profiles
                    Prd.CountsRev = 1;
                    Prd.Enabled = false;
                    Prd.Save();
                }
            }
            RecoverCalibration();
            SetEnabledDefault();
        }

        public double[] ProductAppliedRates()
        {
            double[] Result = new double[Props.MaxProducts - 2];
            for (int i = 0; i < Props.MaxProducts - 2; i++)
            {
                // map rows: on / off from the live section state (clsProduct.MapRate)
                if (cProducts[i].RateSensorData.Connected())
                {
                    Result[i] = cProducts[i].MapRate();
                }
            }
            return Result;
        }

        /// <summary>Section_Mapping_Edit_List.md S2: each product's sections on now (clsOutputs.ProductSectionMask), as
        /// ProductAppliedRates: null for a product not recorded (no sensor data), and in ISOBUS mode. AtTool: at the tool
        /// point, before each product's offset delay (Section_Edge_Rows_Edit_List.md E1).</summary>
        public bool[][] ProductSectionMasks(bool AtTool = false)
        {
            bool[][] Result = new bool[Props.MaxProducts - 2][];
            for (int i = 0; i < Props.MaxProducts - 2; i++)
            {
                if (cProducts[i].RateSensorData.Connected() && Core.Outputs != null) Result[i] = Core.Outputs.ProductSectionMask(i, AtTool);
            }
            return Result;
        }

        /// <summary>The job CSV's RxMode1-5 (D4): DDI 288 as an announced ISOBUS product's implement reports it
        /// (0 unknown, 1 TC rate, 2 manual, 3 peer, 4/5 max/min override); null for any other product.</summary>
        public byte?[] ProductRxModes()
        {
            byte?[] Result = new byte?[Props.MaxProducts - 2];
            for (int i = 0; i < Props.MaxProducts - 2; i++)
            {
                if (Props.IsobusMode && Core.TCrate != null && Core.TCrate.Announced(i))
                {
                    Result[i] = cProducts[i].ImplementRxMode();
                }
            }
            return Result;
        }

        /// <summary>The job CSV's Unit1-5 (Units_Plan.md § 11): each recorded product's rate unit with the gallons told
        /// apart ("US Gal/ac"), "" for a product not recorded (no sensor data), as ProductAppliedRates.</summary>
        public string[] ProductRateUnits()
        {
            string[] Result = new string[Props.MaxProducts - 2];
            for (int i = 0; i < Props.MaxProducts - 2; i++)
            {
                Result[i] = cProducts[i].RateSensorData.Connected() ? cProducts[i].RateUnitText().Replace(",", " ") : "";
            }
            return Result;
        }

        /// <summary>The job CSV's Width1-5 (RC_Isobus_Mode_Design.md § 12b): in ISOBUS mode each product's implement
        /// working width, m (0 when not known); null outside ISOBUS mode (RC's own section width is used).</summary>
        public double[] ProductWidths()
        {
            double[] Result = null;
            if (Props.IsobusMode)
            {
                Result = new double[Props.MaxProducts - 2];
                for (int i = 0; i < Props.MaxProducts - 2; i++)
                {
                    Result[i] = cProducts[i].ImplementWidthM();
                }
            }
            return Result;
        }

        public bool ProductsAreOn()
        {
            bool Result = false;
            for (int i = 0; i < Props.MaxProducts; i++)
            {
                if (cProducts[i].ProductOn())
                {
                    Result = true;
                    break;
                }
            }
            return Result;
        }

        public ProductState ProductsState(int ID)
        {
            ProductState Result = ProductState.Off;
            if (ID >= 0 && ID < Props.MaxProducts)
            {
                Result = cProductsState[ID];
            }
            return Result;
        }

        public void SetEnabledDefault()
        {
            // check for at least one product enabled and for default product
            bool DefaultFound = false;
            int EnabledID = -1;

            for (int i = 0; i < Props.MaxProducts - 2; i++)
            {
                clsProduct Prod = cProducts[i];
                if (Prod.Enabled)
                {
                    EnabledID = i;
                    if (Props.DefaultProduct == i) DefaultFound = true;
                }
            }
            if (EnabledID == -1)
            {
                // no enabled products found, enable product 0
                cProducts[0].Enabled = true;
                cProducts[0].Save();
                EnabledID = 0;
            }
            if (!DefaultFound)
            {
                Props.DefaultProduct = EnabledID;
            }
        }

        public bool UniqueModSen(int ModID, int SenID, int ProdID)
        {
            // checks if product module ID/sensor ID pair are unique. An ISOBUS product doesn't use its module/sensor
            // (kept for switching back), so it doesn't hold them: another product may use the same pair.
            bool Result = true;
            for (int i = 0; i < Props.MaxProducts; i++)
            {
                if (cProducts[i].Enabled && !Props.IsobusMode && cProducts[i].ID != ProdID && cProducts[i].ModuleID == ModID && cProducts[i].SensorID == SenID)
                {
                    Result = false;
                    break;
                }
            }
            return Result;
        }

        public void UpdateSensorSettings()
        {
            for (int i = 0; i < cProducts.Count; i++)
            {
                if (cProducts[i].RateSensorData.Connected()) cProducts[i].SendSensorSettings();
            }
        }

        private void AssignNextUnusedModSen(clsProduct product)
        {
            try
            {
                // Map used pairs
                bool[,] used = new bool[Props.MaxModules, Props.MaxSensorsPerModule];
                for (int i = 0; i < cProducts.Count; i++)
                {
                    int mod = cProducts[i].ModuleID;
                    int sen = cProducts[i].SensorID;
                    if (mod >= 0 && mod < Props.MaxModules && sen >= 0 && sen < Props.MaxSensorsPerModule)
                    {
                        used[mod, sen] = true;
                    }
                }

                // Find the first available pair in Module-major, Sensor-minor order
                for (int mod = 0; mod < Props.MaxModules; mod++)
                {
                    for (int sen = 0; sen < Props.MaxSensorsPerModule; sen++)
                    {
                        if (!used[mod, sen])
                        {
                            product.ModuleID = mod;
                            product.SensorID = (byte)sen;
                            return;
                        }
                    }
                }

                // No free pair found; leave as-is
                Props.WriteErrorLog("AssignNextUnusedModSen: No available ModuleID/SensorID pair found.");
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("AssignNextUnusedModSen: " + ex.Message);
            }
        }

        public void SaveSidecar(string prescriptionPath)
        {
            try
            {
                int rateProducts = Props.MaxProducts - 2;
                var data = new Dictionary<string, string>();
                for (int i = 0; i < rateProducts && i < cProducts.Count; i++)
                {
                    var p = cProducts[i];
                    string pfx = "Product_" + i + "_";
                    data[pfx + "ProductName"]         = p.ProductName;
                    data[pfx + "QuantityDescription"] = p.QuantityDescription;
                    data[pfx + "QuantityUnit"]        = p.QuantityUnit.ToString();
                    data[pfx + "QuantityDDI"]         = p.QuantityDDI.ToString();
                    data[pfx + "QuantityFactor"]      = p.QuantityFactor.ToString(CultureInfo.InvariantCulture);
                    data[pfx + "CoverageUnits"]       = p.CoverageUnits.ToString();
                    data[pfx + "CountsRev"]           = p.CountsRev.ToString();
                    data[pfx + "MeterCal"]            = p.MeterCal.ToString(CultureInfo.InvariantCulture);
                    data[pfx + "ProdDensity"]         = p.ProdDensity.ToString(CultureInfo.InvariantCulture);
                    data[pfx + "MinUPM"]              = p.MinUPM.ToString(CultureInfo.InvariantCulture);
                    data[pfx + "RateSet"]             = p.RateSet.ToString(CultureInfo.InvariantCulture);
                    data[pfx + "RateAlt"]             = p.RateAlt.ToString(CultureInfo.InvariantCulture);
                }
                WriteSidecar(SidecarPath(prescriptionPath), data);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsProducts/SaveSidecar: " + ex.Message);
            }
        }

        public bool HasSidecar(string prescriptionPath)
        {
            return File.Exists(SidecarPath(prescriptionPath));
        }

        public void LoadSidecar(string prescriptionPath)
        {
            try
            {
                string sp = SidecarPath(prescriptionPath);
                var data = ReadSidecar(sp);

                int rateProducts = Props.MaxProducts - 2;

                if (data.Count == 0)
                {
                    SaveSidecar(prescriptionPath);
                    return;
                }

                for (int i = 0; i < rateProducts && i < cProducts.Count; i++)
                {
                    var p = cProducts[i];
                    string pfx = "Product_" + i + "_";

                    if (data.TryGetValue(pfx + "ProductName", out string name))
                        p.ProductName = name;
                    if (data.TryGetValue(pfx + "QuantityUnit", out string qu)
                        && Enum.TryParse(qu, true, out QuantityUnits quVal) && Enum.IsDefined(typeof(QuantityUnits), quVal))
                    {
                        if (data.TryGetValue(pfx + "QuantityDescription", out string qn)) p.QuantityDescription = qn;
                        if (data.TryGetValue(pfx + "QuantityDDI", out string qdi)
                            && ushort.TryParse(qdi, out ushort qdiVal))
                            p.QuantityDDI = qdiVal;
                        if (data.TryGetValue(pfx + "QuantityFactor", out string qf)
                            && double.TryParse(qf, NumberStyles.Any, CultureInfo.InvariantCulture, out double qfVal))
                            p.QuantityFactor = qfVal;
                        p.QuantityUnit = quVal;
                    }
                    else if (data.TryGetValue(pfx + "QuantityDescription", out string qd)
                        && qd != p.QuantityDescription)
                    {
                        // an older sidecar has only the name: match it, or keep it as Other
                        p.QuantityDescription = qd;
                        p.QuantityUnit = clsProduct.UnitFromText(qd);
                    }
                    if (data.TryGetValue(pfx + "CoverageUnits", out string cu)
                        && byte.TryParse(cu, out byte cuVal))
                        p.CoverageUnits = cuVal;
                    if (data.TryGetValue(pfx + "CountsRev", out string cr)
                        && int.TryParse(cr, out int crVal))
                        p.CountsRev = crVal;
                    if (data.TryGetValue(pfx + "MeterCal", out string mc)
                        && double.TryParse(mc, NumberStyles.Any, CultureInfo.InvariantCulture, out double mcVal))
                        p.MeterCal = mcVal;
                    if (data.TryGetValue(pfx + "ProdDensity", out string pd)
                        && double.TryParse(pd, NumberStyles.Any, CultureInfo.InvariantCulture, out double pdVal))
                        p.ProdDensity = pdVal;
                    if (data.TryGetValue(pfx + "MinUPM", out string mu)
                        && double.TryParse(mu, NumberStyles.Any, CultureInfo.InvariantCulture, out double muVal))
                        p.MinUPM = muVal;
                    if (data.TryGetValue(pfx + "RateSet", out string rs)
                        && double.TryParse(rs, NumberStyles.Any, CultureInfo.InvariantCulture, out double rsVal))
                        p.RateSet = rsVal;
                    if (data.TryGetValue(pfx + "RateAlt", out string ra)
                        && double.TryParse(ra, NumberStyles.Any, CultureInfo.InvariantCulture, out double raVal))
                        p.RateAlt = raVal;

                    p.Save();
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsProducts/LoadSidecar: " + ex.Message);
            }
        }

        /// <summary>The metric unit for a product's rates in an old map, and the factor to it, from the units in the map's
        /// sidecar (Map_Units_Design.md § 6). False = no sidecar, or none for this product.</summary>
        public static bool SidecarUnit(string prescriptionPath, int ProductID, out string Unit, out double Factor)
        {
            bool Result = false;
            Unit = "";
            Factor = 1;
            var data = ReadSidecar(SidecarPath(prescriptionPath));
            string pfx = "Product_" + ProductID + "_";
            data.TryGetValue(pfx + "QuantityDescription", out string Description);
            QuantityUnits Quantity = QuantityUnits.Other;
            bool HasUnit = data.TryGetValue(pfx + "QuantityUnit", out string qu) && Enum.TryParse(qu, true, out Quantity)
                && Enum.IsDefined(typeof(QuantityUnits), Quantity);
            if (!HasUnit) Quantity = clsProduct.UnitFromText(Description);     // an older sidecar has only the name (LoadSidecar)
            if ((HasUnit || Description != null) && data.TryGetValue(pfx + "CoverageUnits", out string cu) && byte.TryParse(cu, out byte Coverage))
            {
                ushort DDI = clsProduct.UnitDDI(Quantity);
                double OtherFactor = 0;
                if (Quantity == QuantityUnits.Other)
                {
                    if (data.TryGetValue(pfx + "QuantityDDI", out string qd)) ushort.TryParse(qd, out DDI);
                    if (data.TryGetValue(pfx + "QuantityFactor", out string qf)) double.TryParse(qf, NumberStyles.Any, CultureInfo.InvariantCulture, out OtherFactor);
                }
                double One = clsProduct.UnitFactor(Quantity, OtherFactor);
                Unit = RateMap.MapUnits.UnitOf(DDI, One, Coverage, Description);
                Factor = RateMap.MapUnits.FactorOf(DDI, One, Coverage);
                Result = true;
            }
            return Result;
        }

        public static string SidecarPath(string prescriptionPath)
            => Path.ChangeExtension(prescriptionPath, ".products");

        private static Dictionary<string, string> ReadSidecar(string path)
        {
            var d = new Dictionary<string, string>();
            if (!File.Exists(path)) return d;
            foreach (var line in File.ReadAllLines(path))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) d[line.Substring(0, eq)] = line.Substring(eq + 1);
            }
            return d;
        }

        private static void WriteSidecar(string path, Dictionary<string, string> data)
        {
            File.WriteAllLines(path, data.Select(kv => kv.Key + "=" + kv.Value));
        }

        private void Core_AppExit(object sender, EventArgs e)
        {
            Core.UpdateStatus -= Core_UpdateStatus;
            Core.AppExit -= Core_AppExit;
            Update(true);
        }

        private void Core_UpdateStatus(object sender, EventArgs e)
        {
            Update();
            UpdateStatus();
        }

        private int ListID(int ProdID)
        {
            int Result = -1;
            for (int i = 0; i < cProducts.Count; i++)
            {
                if (cProducts[i].ID == ProdID)
                {
                    Result = i;
                    break;
                }
            }
            return Result;
        }

        private void Update(bool SaveNow = false)
        {
            int Count = cProducts.Count;
            for (int i = 0; i < Count; i++)
            {
                cProducts[i].Update();
            }

            if (((DateTime.Now - LastSave).TotalSeconds > 60) || SaveNow)
            {
                for (int i = 0; i < Count; i++)
                {
                    cProducts[i].Save();
                }
                LastSave = DateTime.Now;
            }
        }

        private void RecoverCalibration()
        {
            // a recovery record still present means calibration was interrupted (power loss, crash) with
            // the product saved in calibration settings; put back its originals as RestoreState would have
            string Restored = "";
            for (int i = 0; i < cProducts.Count; i++)
            {
                string Key = clsCalibrate.RestoreKeyFor(i);
                string[] Parts = Props.GetProp(Key).Split('|');
                if (Parts.Length == 3 && Enum.TryParse(Parts[0], out ApplicationMode am)
                    && bool.TryParse(Parts[1], out bool en) && bool.TryParse(Parts[2], out bool al))
                {
                    clsProduct Prd = cProducts[i];
                    Prd.AppMode = am;
                    Prd.Enabled = en;
                    Prd.UseOffRateAlarm = al;
                    Prd.ManualPWM = 0;
                    Prd.Save();
                    Props.SetProp(Key, "");
                    Restored += (Restored == "" ? "" : ", ") + (i + 1).ToString();
                    Props.WriteErrorLog("clsProducts/RecoverCalibration: product " + (i + 1).ToString() + " restored after an interrupted calibration");
                }
            }
            if (Restored != "") Props.ShowMessage(string.Format(Lang.lgCalRestored, Restored), Lang.lgCalibrate, 10000);
        }

        private void UpdateStatus()
        {
            for (int i = 0; i < cProducts.Count; i++)
            {
                clsProduct pd = Item(i);
                ProductState NewState;

                // disabled and not calibrating (calibration itself disables the product while
                // it runs); no calibration object counts as not calibrating
                if (!pd.Enabled && !(pd.CalibrateOjbect?.PowerOn ?? false))
                {
                    NewState = ProductState.Off;
                }
                else if (Core.RCalarm.Alarms[i] || Core.RCalarm.BinAlarms[i] || Core.RCalarm.RxAlarms[i])
                {
                    NewState = ProductState.Error;
                }
                else if (pd.RateSensorData.ModuleSending())
                {
                    if (pd.RateSensorData.ModuleReceiving())
                    {
                        NewState = ProductState.On;
                    }
                    else
                    {
                        NewState = ProductState.Sending;
                    }
                }
                else
                {
                    // also an ISOBUS product without fresh, matched 0xF5 (its 32400 is built from that): no TC or
                    // nothing matched shows Off, as a board that is off
                    NewState = ProductState.Off;
                }
                cProductsState[i] = NewState;
            }
        }
    }

    public class RateSetChangedEventArgs : EventArgs
    {
        public RateSetChangedEventArgs(int index)
        {
            ProductIndex = index;
        }

        public int ProductIndex { get; }
    }
}