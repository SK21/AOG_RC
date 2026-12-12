using System;
using System.Collections.Generic;
using System.Text;

namespace RateController.Classes.Isobus
{
    // AOG-TaskController's implement list (PGN 0xF6, one message per rate element; RC_Isobus_Mode_Design.md § 10.2):
    // 80 81 80 F6 <len> [generation u16][row][rows] then [NAME u64][element u16][DDI u16][mode][source][resolved]
    // [Rx state][flags: bit 0 applying, bit 1 disabled (158 = 3)][implement no.][share %][designator length n][designator, n bytes][implement name]
    // [checksum]. rows = 0: no rate elements (the frame ends after rows). Rows are collected by generation: any
    // different generation starts over (AOG-TC restarts at 1), a complete one replaces the list. Parse runs on the
    // socket's receive thread, readers on the UI thread: the list is swapped under a lock and read as a copy.
    public class clsImplementList
    {
        public const int StaleMs = 6000;            // three missed 2 s resends

        private readonly object ListLock = new object();
        private List<ImplementElement> cElements = new List<ImplementElement>();
        private int cGeneration = -1;               // of the current list, -1 = none yet
        private DateTime cLastComplete = DateTime.MinValue;
        private int cVersion;                       // changes whenever the list's content changes

        private int AssemblingGeneration = -1;
        private int AssemblingRows;
        private ImplementElement[] Assembling;

        public enum AssignMode : byte { Auto = 0, Source = 1, None = 2 }

        public class ImplementElement
        {
            public ulong Name;              // the implement's ISO NAME
            public ushort Element;          // DDOP element number
            public ushort DDI;              // rate setpoint DDI: 1 volume, 6 mass, 11 count per area
            public AssignMode Mode;
            public byte Source;             // chosen channel when Mode is Source
            public byte Resolved;           // channel driving it now, 0 = none
            public byte RxState;            // AOG-TC RxState: 0 off, 1 starting, 2 active, 3 refused, 4 fallback
            public bool Applying;           // the implement is applying: assignments locked
            public bool Disabled;           // flags bit 1: reported 158 = 3 (on our board: disabled on its VT)
            public byte ImplementNumber;    // 1-based, for labels
            public byte Share = 100;        // % of its product's rate (Products_Sections_Modules_Design.md § 3)
            public string Designator = "";
            public string ImplementName = "";

            public string Key
            { get { return Name.ToString("X16") + "/" + Element + "/" + DDI; } }

            public bool SameContent(ImplementElement Other)
            {
                return Other != null && Name == Other.Name && Element == Other.Element && DDI == Other.DDI && Mode == Other.Mode
                    && Source == Other.Source && Resolved == Other.Resolved && RxState == Other.RxState && Applying == Other.Applying
                    && Disabled == Other.Disabled
                    && ImplementNumber == Other.ImplementNumber && Share == Other.Share && Designator == Other.Designator
                    && ImplementName == Other.ImplementName;
            }

            public override string ToString()
            {
                string Assign = Mode == AssignMode.Source ? "Source " + Source : Mode.ToString();
                string Implement = ImplementName != "" ? ImplementName : "Implement " + ImplementNumber;
                string[] RxText = { "off", "starting", "active", "refused", "fallback", "default", "blocked", "not released" };   // AOG-TC RxState 0-7
                string Rx = RxState < RxText.Length ? RxText[RxState] : RxState.ToString();
                return Implement + " / " + Designator + " (DDI " + DDI + ") " + Assign + (Share < 100 ? " " + Share + "%" : "")
                    + " -> " + (Resolved > 0 ? "ch" + Resolved : "none") + ", Rx " + Rx + (Applying ? ", applying" : "")
                    + (Disabled ? ", disabled on VT" : "");
            }
        }

        /// <summary>True while a complete list arrived within StaleMs.</summary>
        public bool Fresh
        {
            get { lock (ListLock) { return cGeneration >= 0 && (DateTime.Now - cLastComplete).TotalMilliseconds < StaleMs; } }
        }

        public int Generation
        { get { lock (ListLock) { return cGeneration; } } }

        /// <summary>Changes whenever the list's content changes (not on a repeat of the same list).</summary>
        public int Version
        { get { lock (ListLock) { return cVersion; } } }

        /// <summary>A copy of the current list (empty before the first complete one).</summary>
        public List<ImplementElement> Elements()
        {
            lock (ListLock) { return new List<ImplementElement>(cElements); }
        }

        /// <summary>Takes one 0xF6 frame. Returns true when it completed a list whose content differs from the current
        /// one (Summary then describes it, for the PGN log).</summary>
        public bool Parse(byte[] Data, out string Summary)
        {
            bool Result = false;
            Summary = "";
            if (Data != null && Data.Length >= 10 && Data[0] == 0x80 && Data[1] == 0x81 && Data[3] == 0xF6
                && Data.Length == Data[4] + 6 && Core.Tls.GoodCRC(Data, 2))
            {
                int Len = Data[4];
                int Generation = Data[5] | Data[6] << 8;
                int Row = Data[7];
                int Rows = Data[8];

                if (Generation != AssemblingGeneration || Rows != AssemblingRows)
                {
                    AssemblingGeneration = Generation;
                    AssemblingRows = Rows;
                    Assembling = new ImplementElement[Rows];
                }

                if (Rows > 0 && Row < Rows && Len >= 24)
                {
                    ImplementElement E = ReadRow(Data, Len);
                    if (E != null) Assembling[Row] = E;
                }

                bool Complete = true;
                for (int i = 0; i < Assembling.Length; i++) if (Assembling[i] == null) Complete = false;
                if (Complete) Result = TakeList(Generation, out Summary);
            }
            return Result;
        }

        private ImplementElement ReadRow(byte[] Data, int Len)
        {
            // payload starts at 5; row fields at payload 4
            ImplementElement Result = null;
            int P = 9;
            int DesignatorLength = Data[P + 19];
            int NameStart = P + 20 + DesignatorLength;
            int End = 5 + Len;      // one past the last payload byte
            if (NameStart <= End)
            {
                Result = new ImplementElement
                {
                    Name = BitConverter.ToUInt64(Data, P),
                    Element = (ushort)(Data[P + 8] | Data[P + 9] << 8),
                    DDI = (ushort)(Data[P + 10] | Data[P + 11] << 8),
                    Mode = Data[P + 12] <= 2 ? (AssignMode)Data[P + 12] : AssignMode.Auto,
                    Source = Data[P + 13],
                    Resolved = Data[P + 14],
                    RxState = Data[P + 15],
                    Applying = (Data[P + 16] & 1) != 0,
                    Disabled = (Data[P + 16] & 2) != 0,
                    ImplementNumber = Data[P + 17],
                    Share = Math.Min(Data[P + 18], (byte)100),
                    Designator = Encoding.UTF8.GetString(Data, P + 20, DesignatorLength),
                    ImplementName = Encoding.UTF8.GetString(Data, NameStart, End - NameStart)
                };
            }
            return Result;
        }

        private bool TakeList(int Generation, out string Summary)
        {
            bool Changed;
            Summary = "";
            List<ImplementElement> NewList = new List<ImplementElement>(Assembling);
            lock (ListLock)
            {
                Changed = cGeneration < 0 || NewList.Count != cElements.Count;
                for (int i = 0; !Changed && i < NewList.Count; i++) Changed = !NewList[i].SameContent(cElements[i]);
                cElements = NewList;
                cGeneration = Generation;
                cLastComplete = DateTime.Now;
                if (Changed) cVersion++;
            }

            if (Changed)
            {
                StringBuilder SB = new StringBuilder("Implement list gen " + Generation + ": ");
                if (NewList.Count == 0) SB.Append("no rate elements");
                for (int i = 0; i < NewList.Count; i++) SB.Append((i > 0 ? "; " : "") + NewList[i].ToString());
                Summary = SB.ToString();
            }
            return Changed;
        }
    }
}
