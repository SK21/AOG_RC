using System;
using System.Globalization;
using System.IO;

namespace RateController.Classes
{
    public struct PidLogSample
    {
        public DateTime PCTime;
        public uint ModuleMillis;
        public int ModuleID;
        public int SensorID;
        public double Target;
        public double Applied;
        public double Error;
        public double Integral;
        public double Change;
        public double PWM;
        public int Samples;
        public int InoID;
    }

    // Records PID diagnostics (PGN 32402) to a CSV file for offline analysis.
    // One global instance writes a single file; UDP receive runs on a background
    // thread, so all file access is locked.
    //
    // Example file contents:
    //   PCTime,ModuleMillis,ModuleID,SensorID,Target,Applied,Error,Integral,Change,PWM,Samples,InoID
    //   14:32:07.812,1048576,0,0,120,114.3,5.7,12.4,38.2,162,12,25066
    //   14:32:07.912,1048676,0,0,120,118.9,1.1,12.4,7.3,170,12,25066
    //   14:32:08.013,1048776,0,0,120,121.4,-1.4,0,-9.6,160,9,25066
    //
    //   PCTime       - tablet clock when the sample was received (HH:mm:ss.fff)
    //   ModuleMillis - Teensy millis() at the PID loop; use this to see true sub-200 ms cadence
    //   Target       - target rate (UPM)
    //   Applied      - measured rate (UPM)
    //   Error        - Target - Applied, raw before deadband/constrain
    //   Integral     - accumulated integral term (cleared on error sign-flip)
    //   Change       - PID change amount this loop
    //   PWM          - resulting valve PWM (signed)
    //   Samples      - pulse samples used in the median this loop (time-window filter; low = low flow / fewer samples)
    //   InoID        - firmware build id that produced the row (e.g. 25066); identifies the exact firmware
    //
    // Always on: PGN 32500 bit 5 asks every module for PGN 32402. A file is opened when the first sample
    // arrives, so a run without PID data leaves no file. Core's timer calls FlushIfDue, Close runs on exit.
    // A new file starts at MaxFileBytes, and the oldest files are deleted to stay under MaxFolderBytes.
    public class PidLogger
    {
        private const int FlushSeconds = 5;
        private const long MaxFileBytes = 20000000;     // about 300,000 rows, opens whole in Excel
        private const long MaxFolderBytes = 200000000;
        private const int RetrySeconds = 60;
        private readonly object cLock = new object();
        private DateTime cLastFlush = DateTime.Now;
        private DateTime cNextOpen = DateTime.MinValue;
        private StreamWriter cWriter;

        public static string Folder
        { get { return Path.Combine(Props.DataFolder, "PIDLogs"); } }

        /// <summary>Closes the file. The next sample opens a new one.</summary>
        public void Close()
        {
            lock (cLock)
            {
                try
                {
                    cWriter?.Dispose();
                }
                catch (Exception ex)
                {
                    Props.WriteErrorLog("PidLogger/Close " + ex.Message);
                }
                cWriter = null;
            }
        }

        public void Flush()
        {
            lock (cLock)
            {
                try
                {
                    cLastFlush = DateTime.Now;
                    cWriter?.Flush();
                }
                catch (Exception ex)
                {
                    Fail("Flush", ex);
                }
            }
        }

        /// <summary>Core's 1 s timer: writes to the file every FlushSeconds.</summary>
        public void FlushIfDue()
        {
            if (Math.Abs((DateTime.Now - cLastFlush).TotalSeconds) >= FlushSeconds) Flush();
        }

        public void Log(PidLogSample s)
        {
            lock (cLock)
            {
                try
                {
                    if (cWriter != null && cWriter.BaseStream.Length >= MaxFileBytes) Close();
                    if (cWriter == null && DateTime.Now >= cNextOpen) Open();

                    cWriter?.WriteLine(string.Join(",",
                        s.PCTime.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
                        s.ModuleMillis.ToString(CultureInfo.InvariantCulture),
                        s.ModuleID.ToString(CultureInfo.InvariantCulture),
                        s.SensorID.ToString(CultureInfo.InvariantCulture),
                        s.Target.ToString("0.###", CultureInfo.InvariantCulture),
                        s.Applied.ToString("0.###", CultureInfo.InvariantCulture),
                        s.Error.ToString("0.###", CultureInfo.InvariantCulture),
                        s.Integral.ToString("0.#", CultureInfo.InvariantCulture),
                        s.Change.ToString("0.###", CultureInfo.InvariantCulture),
                        s.PWM.ToString("0.###", CultureInfo.InvariantCulture),
                        s.Samples.ToString(CultureInfo.InvariantCulture),
                        s.InoID.ToString(CultureInfo.InvariantCulture)));
                }
                catch (Exception ex)
                {
                    Fail("Log", ex);
                }
            }
        }

        // samples arrive several times a second: one error, then wait before trying a new file
        private void Fail(string Where, Exception ex)
        {
            Props.WriteErrorLog("PidLogger/" + Where + " " + ex.Message);
            cNextOpen = DateTime.Now.AddSeconds(RetrySeconds);
            Close();
        }

        private void Open()
        {
            Directory.CreateDirectory(Folder);
            DeleteOldest();
            string Name = "PIDlog_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".csv";
            cWriter = new StreamWriter(Path.Combine(Folder, Name), false);
            cWriter.WriteLine("PCTime,ModuleMillis,ModuleID,SensorID,Target,Applied,Error,Integral,Change,PWM,Samples,InoID");
        }

        // makes room for a full new file; names sort by date
        private void DeleteOldest()
        {
            try
            {
                FileInfo[] Files = new DirectoryInfo(Folder).GetFiles("PIDlog_*.csv");
                Array.Sort(Files, (a, b) => string.CompareOrdinal(b.Name, a.Name));
                long Total = MaxFileBytes;
                foreach (FileInfo F in Files)
                {
                    Total += F.Length;
                    if (Total > MaxFolderBytes) F.Delete();
                }
            }
            catch (Exception ex)
            {
                // a file open in another program: try again at the next new file
                Props.WriteErrorLog("PidLogger/DeleteOldest " + ex.Message);
            }
        }
    }
}
