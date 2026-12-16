using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RateController.Classes
{
    public static class ParcelManager
    {
        public static event EventHandler ElevationSelectionChanged;

        public static event EventHandler YieldSelectionChanged;

        public static void AddParcel(Parcel NewParcel)
        {
            var mappings = GetParcels();
            NewParcel.ID = mappings.Any() ? mappings.Max(m => m.ID) + 1 : 0;
            mappings.Add(NewParcel);
            SaveParcels(mappings);
            EnsureFieldFolders(NewParcel.ID);
        }

        public static bool DeleteParcel(int FieldID, out bool InUse)
        {
            bool Result = false;
            InUse = false;
            try
            {
                if (JobManager.IsFieldIDUsed(FieldID))
                {
                    InUse = true;
                }
                else
                {
                    var mappings = GetParcels();
                    var mappingToRemove = mappings.FirstOrDefault(m => m.ID == FieldID);
                    if (mappingToRemove != null)
                    {
                        mappings.Remove(mappingToRemove);
                        SaveParcels(mappings);
                        Result = true;
                        GetDefaultParcel();
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("ParcelManager/DeleteParcel: " + ex.Message);
            }
            return Result;
        }

        public static string EcFolder(int id) => Path.Combine(FieldFolder(id), "EC");

        public static bool EditParcel(Parcel UpdatedParcel)
        {
            var mappings = GetParcels();
            var mapping = mappings.FirstOrDefault(m => m.ID == UpdatedParcel.ID);
            if (mapping != null)
            {
                mapping.Name = UpdatedParcel.Name;
                SaveParcels(mappings);
                return true;
            }
            return false;
        }

        public static string ElevationFolder(int id) => Path.Combine(FieldFolder(id), "Elevation");

        // Backward-compat shim — returns the currently selected elevation path.
        public static string ElevationPath(int id) => SelectedElevationPath(id);

        // the maps of a field from before rates were saved in metric (Map_Units_Design.md § 6): all converted once, when the
        // new folder doesn't exist yet. The old folder isn't changed. Done in a temporary folder first, so a conversion
        // that was cut short starts over.
        private static void ConvertOldMaps(int id)
        {
            string OldFolder = Path.Combine(FieldFolder(id), "Maps");
            string NewFolder = MapsFolder(id);
            if (Directory.Exists(OldFolder) && !Directory.Exists(NewFolder))
            {
                string Temp = NewFolder + ".tmp";
                if (Directory.Exists(Temp)) Directory.Delete(Temp, true);
                Directory.CreateDirectory(Temp);

                var Helper = new RateMap.ShapefileHelper();
                List<string> Failed = new List<string>();
                foreach (string OldFile in Directory.GetFiles(OldFolder, "*.shp"))
                {
                    if (!Helper.ConvertOldMap(OldFile, Path.Combine(Temp, Path.GetFileName(OldFile)))) Failed.Add(Path.GetFileName(OldFile));
                }
                Directory.Move(Temp, NewFolder);

                if (Failed.Count > 0)
                {
                    Props.ShowMessage(string.Format(Language.Lang.lgMapsNotConverted, string.Join(", ", Failed), OldFolder), "", 20000, true, true);
                }
            }
        }

        public static void EnsureFieldFolders(int id)
        {
            ConvertOldMaps(id);
            foreach (string dir in new[]
            {
                FieldFolder(id), MapsFolder(id), YieldFolder(id),
                ElevationFolder(id), KmlFolder(id), EcFolder(id)
            })
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
        }

        public static string FieldFolder(int id) => Path.Combine(Props.DataFolder, "Fields", $"Field_{id}");

        public static List<string> GetEcFiles(int id) => GetFilenames(EcFolder(id), "*.csv");

        public static List<string> GetElevationFiles(int id) => GetFilenames(ElevationFolder(id), "*.csv");

        public static List<string> GetKmlFiles(int id) => GetFilenames(KmlFolder(id), "*.kml");

        public static List<Parcel> GetParcels()
        {
            if (File.Exists(Props.FieldNamesPath))
            {
                try
                {
                    string json = File.ReadAllText(Props.FieldNamesPath);
                    var mappings = JsonConvert.DeserializeObject<List<Parcel>>(json) ?? new List<Parcel>();
                    return mappings.Where(p => !string.IsNullOrWhiteSpace(p.Name)).OrderBy(p => p.Name).ToList();
                }
                catch (Exception ex)
                {
                    Props.WriteErrorLog("Error reading file: " + ex.Message);
                    return new List<Parcel>();
                }
            }
            else
            {
                return new List<Parcel>();
            }
        }

        public static List<string> GetPrescriptionFiles(int id) => GetFilenames(MapsFolder(id), "*.shp");

        public static List<string> GetYieldFiles(int id) => GetFilenames(YieldFolder(id), "*.csv");

        public static void Initialize()
        {
            GetDefaultParcel();
        }

        public static string KmlFolder(int id) => Path.Combine(FieldFolder(id), "Kml");

        public static string MapsFolder(int id) => Path.Combine(FieldFolder(id), "MapsM");     // metric maps; "Maps" holds older RC versions' maps

        public static void SaveParcels(List<Parcel> mappings)
        {
            try
            {
                var cleaned = mappings.Where(p => !string.IsNullOrWhiteSpace(p.Name)).ToList();
                string json = JsonConvert.SerializeObject(cleaned, Formatting.Indented);
                File.WriteAllText(Props.FieldNamesPath, json);
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("Error saving file: " + ex.Message);
            }
        }

        public static Parcel SearchParcel(int ID)
        {
            return GetParcels().FirstOrDefault(p => p.ID == ID);
        }

        public static string SelectedEcPath(int fieldID)
        {
            Parcel p = SearchParcel(fieldID);
            string file = p?.SelectedEcFile;
            if (file == null) return null;
            string full = Path.Combine(EcFolder(fieldID), file);
            return File.Exists(full) ? full : null;
        }

        public static string SelectedElevationPath(int fieldID)
        {
            Parcel p = SearchParcel(fieldID);
            string file = p?.SelectedElevationFile;
            if (file == null) return null;
            string full = Path.Combine(ElevationFolder(fieldID), file);
            return File.Exists(full) ? full : null;
        }

        public static string SelectedYieldPath(int fieldID)
        {
            Parcel p = SearchParcel(fieldID);
            string file = p?.SelectedYieldFile;
            if (file == null) return null;
            string full = Path.Combine(YieldFolder(fieldID), file);
            return File.Exists(full) ? full : null;
        }

        public static void SetSelectedEcPath(int fieldID, string path)
        {
            string file = path != null ? Path.GetFileName(path) : null;
            var parcels = GetParcels();
            var p = parcels.FirstOrDefault(m => m.ID == fieldID);
            if (p != null) { p.SelectedEcFile = file; SaveParcels(parcels); }
        }

        public static void SetSelectedElevationPath(int fieldID, string path)
        {
            string file = path != null ? Path.GetFileName(path) : null;
            var parcels = GetParcels();
            var p = parcels.FirstOrDefault(m => m.ID == fieldID);
            if (p != null)
            {
                p.SelectedElevationFile = file;
                SaveParcels(parcels);
            }
            ElevationSelectionChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void SetSelectedYieldPath(int fieldID, string path)
        {
            string file = path != null ? Path.GetFileName(path) : null;
            var parcels = GetParcels();
            var p = parcels.FirstOrDefault(m => m.ID == fieldID);
            if (p != null)
            {
                p.SelectedYieldFile = file;
                SaveParcels(parcels);
            }
            YieldSelectionChanged?.Invoke(null, EventArgs.Empty);
        }

        public static string YieldFolder(int id) => Path.Combine(FieldFolder(id), "Yield");

        private static bool GetDefaultParcel()
        {
            bool Result = false;
            var Flds = GetParcels();
            if (Flds.FirstOrDefault(m => m.ID == 0) == null)
            {
                Parcel DefaultParcel = new Parcel();
                DefaultParcel.ID = 0;
                DefaultParcel.Name = "Default";
                Flds.Add(DefaultParcel);
                SaveParcels(Flds);
                EnsureFieldFolders(DefaultParcel.ID);
                Result = true;
            }

            return Result;
        }

        private static List<string> GetFilenames(string folder, string pattern)
        {
            if (!Directory.Exists(folder)) return new List<string>();
            return Directory.GetFiles(folder, pattern)
                .Select(Path.GetFileName)
                .OrderByDescending(f => f)
                .ToList();
        }
    }

    public class Parcel
    {
        public int ID { get; set; }
        public string Name { get; set; }
        public string SelectedEcFile { get; set; }
        public string SelectedElevationFile { get; set; }
        public string SelectedYieldFile { get; set; }
    }
}