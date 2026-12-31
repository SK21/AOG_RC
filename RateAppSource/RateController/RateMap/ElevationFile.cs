using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RateController.RateMap
{
    /// <summary>
    /// Reads AgOpenGPS's Elevation.txt and saves its heights as an elevation csv for a field.
    /// Rows: Latitude,Longitude,Elevation,Quality,... after ten header lines.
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

        /// <summary>The csv's name, from the AgOpenGPS field's folder, as every file has the same name.</summary>
        public string CsvName
        {
            get
            {
                string field = Path.GetFileName(Path.GetDirectoryName(FullPath));
                return string.IsNullOrEmpty(field) ? "Elevation.csv" : "Elevation " + field + ".csv";
            }
        }

        public string FullPath { get; private set; }

        /// <summary>Only RTK fixed rows are used.</summary>
        public bool Rtk { get; private set; }

        public static bool IsAogFile(string path)
        {
            return string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase);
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
