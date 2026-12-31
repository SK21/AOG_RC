using RateController.PGNs;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace RateController.Classes
{
    /// <summary>
    /// Logs the antenna's height (PGN 214) while a product is applying, RTK fixed only, to
    /// 'Elevation [job].csv' in the field's Elevation folder. Antenna height isn't taken off: only differences are used,
    /// and one file is one machine.
    /// </summary>
    public class clsElevationLog
    {
        private const string Header = "Lat,Lon,Elevation";
        private const double MetersPerDegree = 111320;
        private const double MinDistance = 3;       // meters between rows
        private const int SaveCount = 10;           // rows kept before they are written

        private readonly PGN214 cGps = new PGN214();
        private readonly List<string> cRows = new List<string>();
        private bool cEnabled;
        private bool cHaveLast = false;
        private double cLastLat;
        private double cLastLon;
        private string cPath = "";                  // where cRows go, the job they were logged in

        public clsElevationLog()
        {
            cEnabled = bool.TryParse(Props.GetAppProp("LogElevation"), out bool en) ? en : true;
            JobManager.JobChanged += JobManager_JobChanged;
            Core.AppExit += Core_AppExit;
        }

        public bool Enabled
        {
            get { return cEnabled; }
            set
            {
                cEnabled = value;
                Props.SetAppProp("LogElevation", cEnabled.ToString());
                if (!cEnabled) Save();
            }
        }

        public void ParseByteData(byte[] Data)
        {
            try
            {
                if (cEnabled && cGps.ParseByteData(Data) && cGps.Rtk && FarEnough() && Core.Products.ProductsAreOn())
                {
                    if (cPath == "") cPath = JobPath();
                    if (cPath != "")
                    {
                        cRows.Add(string.Format(CultureInfo.InvariantCulture, "{0:F7},{1:F7},{2:F3}",
                            cGps.Latitude, cGps.Longitude, cGps.Altitude));
                        cLastLat = cGps.Latitude;
                        cLastLon = cGps.Longitude;
                        cHaveLast = true;
                        if (cRows.Count >= SaveCount) Save();
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsElevationLog/ParseByteData: " + ex.Message);
            }
        }

        private static string JobPath()
        {
            string Result = "";
            Job Current = JobManager.CurrentJob;
            if (Current != null && Current.FieldID >= 0 && ParcelManager.SearchParcel(Current.FieldID) != null)
            {
                string Name = string.Concat((Current.Name ?? "").Split(Path.GetInvalidFileNameChars())).Trim();
                if (Name == "") Name = "Job " + Current.ID.ToString();
                ParcelManager.EnsureFieldFolders(Current.FieldID);
                Result = Path.Combine(ParcelManager.ElevationFolder(Current.FieldID), "Elevation " + Name + ".csv");
            }
            return Result;
        }

        private void Core_AppExit(object sender, EventArgs e)
        {
            Save();
        }

        private bool FarEnough()
        {
            bool Result = true;
            if (cHaveLast)
            {
                double North = (cGps.Latitude - cLastLat) * MetersPerDegree;
                double East = (cGps.Longitude - cLastLon) * MetersPerDegree * Math.Cos(cGps.Latitude * Math.PI / 180);
                Result = North * North + East * East >= MinDistance * MinDistance;
            }
            return Result;
        }

        private void JobManager_JobChanged(object sender, EventArgs e)
        {
            Save();
            cRows.Clear();      // not written: they don't belong to the new job
            cPath = "";
            cHaveLast = false;
        }

        private void Save()
        {
            try
            {
                if (cRows.Count > 0 && Props.IsPathSafe(cPath))
                {
                    if (!File.Exists(cPath)) File.WriteAllText(cPath, Header + Environment.NewLine);
                    File.AppendAllLines(cPath, cRows);
                    cRows.Clear();
                }
            }
            catch (Exception ex)
            {
                // kept for the next try
                Props.WriteErrorLog("clsElevationLog/Save: " + ex.Message);
            }
        }
    }
}
