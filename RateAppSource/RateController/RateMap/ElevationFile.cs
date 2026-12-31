using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RateController.RateMap
{
    /// <summary>
    /// Reads the elevation log of AgOpenGPS (Elevation.txt) or AgOpenWeb (elevation.csv) and saves its
    /// heights as an elevation csv for a field.
    /// Rows: Latitude,Longitude,Elevation,Quality,... after ten header lines (AgOpenGPS) or one (AgOpenWeb).
    /// </summary>
    public class ElevationFile
    {
        private const int RtkFixed = 4;
        private readonly List<string> Rows = new List<string>();

        public ElevationFile(string path)
        {
            FullPath = path;
            Read();
        }

        public int Count => Rows.Count;

        /// <summary>The csv's name, from the field's folder as every log has the same name, else the file's own.</summary>
        public string CsvName
        {
            get
            {
                string name = Path.GetFileNameWithoutExtension(FullPath);
                string field = Path.GetFileName(Path.GetDirectoryName(FullPath));
                if (string.Equals(name, "Elevation", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(field))
                {
                    name = "Elevation " + field;
                }
                return name + ".csv";
            }
        }

        public string FullPath { get; private set; }

        /// <summary>Only RTK fixed rows are used.</summary>
        public bool Rtk { get; private set; }

        /// <summary>An elevation log, with a GPS quality column. Other csv files have only heights.</summary>
        public static bool IsLog(string path)
        {
            bool Result = string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase);
            if (!Result)
            {
                string[] parts = (File.ReadLines(path).FirstOrDefault() ?? "").Split(',');
                Result = parts.Length >= 4
                    && parts[0].Trim().Equals("latitude", StringComparison.OrdinalIgnoreCase)
                    && parts[1].Trim().Equals("longitude", StringComparison.OrdinalIgnoreCase)
                    && parts[2].Trim().Equals("elevation", StringComparison.OrdinalIgnoreCase)
                    && parts[3].Trim().EndsWith("quality", StringComparison.OrdinalIgnoreCase);
            }
            return Result;
        }

        public void Save(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Lat,Lon,Elevation");
            foreach (string row in Rows) sb.AppendLine(row);
            File.WriteAllText(path, sb.ToString());
        }

        private static bool Number(string text, out double value)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private void Read()
        {
            var fixedRows = new List<string>();
            foreach (string line in File.ReadLines(FullPath))
            {
                string[] parts = line.Split(',');
                if (parts.Length >= 4
                    && Number(parts[0], out double lat) && Number(parts[1], out double lon)
                    && Number(parts[2], out double height) && Number(parts[3], out double quality)
                    && height != 0 && (lat != 0 || lon != 0))
                {
                    string row = string.Format(CultureInfo.InvariantCulture, "{0:F7},{1:F7},{2:F3}", lat, lon, height);
                    Rows.Add(row);
                    if ((int)quality == RtkFixed) fixedRows.Add(row);
                }
            }

            // a few RTK rows in one corner don't replace a whole field of others
            Rtk = Rows.Count > 0 && fixedRows.Count * 2 >= Rows.Count;
            if (Rtk)
            {
                Rows.Clear();
                Rows.AddRange(fixedRows);
            }
        }
    }
}
