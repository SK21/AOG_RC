using RateController.Classes;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace RateController.RateMap
{
    /// <summary>One yield CSV of a field, as listed on the Create Zones page.</summary>
    public class YieldFile
    {
        private const double PlaceStep = 0.0005;    // about 55 m north to south, 33 m east to west here
        private const double SamePlaceShare = 0.25; // files that share less of their ground are taken as different places

        private readonly HashSet<(int, int)> Ground = new HashSet<(int, int)>();
        private double KgPerBushel = 0;     // 0 = not in the file

        public YieldFile(string path)
        {
            FullPath = path;
            Read();
        }

        public string Crop { get; private set; } = "";
        public string FullPath { get; }
        public double MeanYield { get; private set; }       // kg/ha
        public int Year { get; private set; }               // 0 = nothing usable in the file

        /// <summary>True when the files cover the same ground, each at least partly the same as another.</summary>
        public static bool SamePlace(List<YieldFile> files)
        {
            var left = files.Where(f => f.Ground.Count > 0).ToList();
            if (left.Count > 0)
            {
                var queue = new Queue<YieldFile>();
                queue.Enqueue(left[0]);
                left.RemoveAt(0);
                while (queue.Count > 0)
                {
                    YieldFile file = queue.Dequeue();
                    foreach (YieldFile other in left.Where(o => file.Shares(o)).ToList())
                    {
                        left.Remove(other);
                        queue.Enqueue(other);
                    }
                }
            }
            return left.Count == 0;
        }

        // the text in the list
        public override string ToString()
        {
            string Name = Path.GetFileNameWithoutExtension(FullPath);
            return Year == 0 ? Name : string.Join("   ", new[] { Year.ToString(), Crop, YieldText(), Name }.Where(s => s != ""));
        }

        private void Read()
        {
            try
            {
                // the same points as the zones are made from
                List<FieldSample> samples = ProductivityZoneCreator.ReadYield(FullPath, false);
                if (samples.Count > 0)
                {
                    Year = samples[samples.Count / 2].Timestamp.Year;
                    MeanYield = samples.Average(s => s.YieldKg);
                    foreach (FieldSample s in samples)
                        Ground.Add(((int)Math.Floor(s.Latitude / PlaceStep), (int)Math.Floor(s.Longitude / PlaceStep)));
                }

                string[] lines = File.ReadLines(FullPath).Take(2).ToArray();
                if (lines.Length == 2)
                {
                    string[] header = lines[0].Split(',');
                    string[] parts = lines[1].Split(',');
                    int crop = Array.IndexOf(header, "Crop");
                    int bushel = Array.IndexOf(header, "BushelWeight_kg");
                    if (crop >= 0 && crop < parts.Length) Crop = parts[crop].Trim();
                    if (bushel >= 0 && bushel < parts.Length
                        && double.TryParse(parts[bushel], NumberStyles.Float, CultureInfo.InvariantCulture, out double bw)) KgPerBushel = bw;
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("YieldFile/Read: " + ex.Message);
            }
        }

        private bool Shares(YieldFile other)
        {
            int Both = Ground.Count(g => other.Ground.Contains(g));
            return Both >= SamePlaceShare * Math.Min(Ground.Count, other.Ground.Count);
        }

        private string YieldText()
        {
            const double HaPerAcre = 0.404686;
            const double LbPerKg = 2.20462;
            string Result;
            if (Props.UseMetric) Result = (MeanYield / 1000.0).ToString("N2") + " t/ha";
            else if (KgPerBushel > 0) Result = (MeanYield * HaPerAcre / KgPerBushel).ToString("N1") + " bu/ac";
            else Result = (MeanYield * HaPerAcre * LbPerKg).ToString("N0") + " lb/ac";
            return Result;
        }
    }
}
