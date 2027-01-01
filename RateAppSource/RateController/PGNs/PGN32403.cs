using RateController.Classes;
using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace RateController.PGNs
{
    // one physical board, identified by its MAC
    public class BoardInfo
    {
        public ulong MAC;
        public byte ID;             // 0-15, or Props.NewModuleID when unassigned
        public string Label = "";
        public byte InoType;
        public ushort InoID;        // ddmmy, no leading 0
        public byte BuildFlags;     // bit 0 = ISOBUS build (Teensy, from InoID 20116); 0 when not reported
        public DateTime LastHeard;
        public IPAddress IP;        // where its last report came from; null over CAN

        public bool Live => (DateTime.Now - LastHeard).TotalSeconds < PGN32403.LiveSec;

        // the a.b.c of the address it was heard from, "" over CAN
        public string Network
        {
            get
            {
                string Result = "";
                if (IP != null)
                {
                    byte[] B = IP.GetAddressBytes();
                    if (B.Length == 4) Result = B[0] + "." + B[1] + "." + B[2];
                }
                return Result;
            }
        }

        // heard at its Ethernet address (a.b.c.ID+50 on all three firmwares) on a network
        // other than the app's module network: only then can its network be moved (32508)
        public bool OtherNetwork
        {
            get
            {
                bool Result = false;
                if (IP != null)
                {
                    byte[] B = IP.GetAddressBytes();
                    Result = B.Length == 4 && B[3] == ID + 50 && Network != Core.UDPmodules.SubNet;
                }
                return Result;
            }
        }

        // on another network that this PC also has an adapter on: only then is keeping the
        // board there a real choice (the app can be set to that network on Comm). Otherwise
        // the board is always moved to the app's network, without asking.
        public bool CanStayOnNetwork => OtherNetwork && UDPComm.HasAdapterOn(Network);

        // an ESP32 heard on its own hotspot (192.168.(ID+200).1); the hotspot name follows its ID
        public bool OnOwnHotspot => IP != null && IP.ToString() == "192.168." + (ID + 200) + ".1";

        // last 3 bytes, e.g. "…0B:B0:12": enough to tell boards apart on screen
        public string ShortMAC => "…" + ((MAC >> 16) & 0xFF).ToString("X2") + ":"
            + ((MAC >> 8) & 0xFF).ToString("X2") + ":" + (MAC & 0xFF).ToString("X2");

        public bool IsIsobus => (BuildFlags & 1) != 0;

        // the board's firmware and the app's mode don't go together: ISOBUS firmware ignores the app's own rate and
        // relay commands, and in ISOBUS mode the app doesn't send them. An ISOBUS Teensy build from before the build
        // flags can't be told from a normal one, so an older Teensy is never a mismatch.
        public bool ModeMismatch => IsIsobus != Props.IsobusMode
            && (IsIsobus || InoType != (byte)ModuleTypes.Teensy_Rate || PGN32403.InoDate(InoID) >= FirmwareUpdater.TagFlagsDate);

        public string TypeName => (Enum.GetName(typeof(ModuleTypes), InoType) ?? "").Replace('_', ' ')
            + (IsIsobus ? " ISOBUS" : "");

        // the board as the user sees it: type, end of the MAC, and its label when it has one
        public string Text => TypeName + " " + ShortMAC + (Label.Length > 0 ? " " + Label : "");
    }

    // a board change saved on the Boards page, sent with the next Send (Core.SetPending)
    public class PendingBoard
    {
        public ulong MAC;
        public int NewID = -1;              // -1 = keep the board's ID
        public string Description = null;   // null = keep the board's description
    }

    public class PGN32403
    {
        //PGN32403, identity from module to RC
        //0     HeaderLo    147
        //1     HeaderHi    126
        //2     module ID   0-15, or 25 unassigned
        //3-18  label       16 chars, ASCII, 0-padded
        //19-24 MAC         the board's base MAC
        //25    InoType
        //26    InoID lo
        //27    InoID hi
        //28    CRC, or build flags (bit 0 = ISOBUS build) in a 30-byte report
        //29    CRC (30-byte report: Teensy from InoID 20116)
        // The CRC is always the last byte. A 29-byte report has no build flags (0).
        // A shorter report (20 bytes, no MAC/type/firmware) is old firmware: rejected.

        private const byte cByteCount = 29;
        private const byte cFlagsByteCount = 30;
        private const byte cOldByteCount = 20;
        private const byte HeaderHi = 126;
        private const byte HeaderLo = 147;

        public const double LiveSec = 5;    // 2 s report cycle, one missed report allowed

        // lowest firmware date accepted, yyyymmdd. 0 = any firmware that sends the
        // 29-byte report. Raise it to retire firmware in a later release.
        private const int MinInoDate = 0;

        // every board heard, keyed by MAC. Counted by MAC, not by packet: a PC on the
        // same LAN through two adapters receives each broadcast twice.
        private readonly Dictionary<ulong, BoardInfo> cBoards = new Dictionary<ulong, BoardInfo>();

        // last time old firmware reported at each ID (0-15 and 25)
        private readonly DateTime[] cRejectedTime = new DateTime[Props.NewModuleID + 1];

        // where old firmware at each ID last reported from (UDP), null over CAN
        private readonly IPAddress[] cRejectedFrom = new IPAddress[Props.NewModuleID + 1];

        // From: the sender's address (UDP), null over CAN
        public bool ParseByteData(byte[] Data, IPAddress From = null)
        {
            bool Result = false;
            try
            {
                if (Data.Length >= cOldByteCount && Data[1] == HeaderHi && Data[0] == HeaderLo
                    && Core.Tls.GoodCRC(Data))
                {
                    byte ID = Data[2];
                    if (ID < Props.MaxModules || ID == Props.NewModuleID)
                    {
                        ushort inoID = 0;
                        if (Data.Length >= cByteCount) inoID = (ushort)(Data[26] | Data[27] << 8);

                        if (Data.Length < cByteCount || InoDate(inoID) < MinInoDate)
                        {
                            // old firmware
                            cRejectedTime[ID] = DateTime.Now;
                            cRejectedFrom[ID] = From;
                        }
                        else
                        {
                            ulong mac = 0;
                            for (int i = 0; i < 6; i++) mac = (mac << 8) | Data[19 + i];

                            if (!cBoards.TryGetValue(mac, out BoardInfo Brd))
                            {
                                Brd = new BoardInfo { MAC = mac };
                                cBoards[mac] = Brd;
                            }
                            Brd.ID = ID;            // a board that changes ID leaves its old ID at once
                            Brd.Label = ReadLabel(Data);
                            Brd.InoType = Data[25];
                            Brd.InoID = inoID;
                            Brd.BuildFlags = Data.Length >= cFlagsByteCount ? Data[28] : (byte)0;
                            Brd.LastHeard = DateTime.Now;
                            Brd.IP = From;
                        }
                        Result = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("PGN32403/ParseByteData: " + ex.Message);
            }
            return Result;
        }

        // live boards at this ID, most recently heard first
        public List<BoardInfo> BoardsAt(int ID)
        {
            List<BoardInfo> Result = new List<BoardInfo>();
            foreach (BoardInfo Brd in cBoards.Values)
            {
                if (Brd.ID == ID && Brd.Live) Result.Add(Brd);
            }
            Result.Sort((a, b) => b.LastHeard.CompareTo(a.LastHeard));
            return Result;
        }

        // true when any live board reports this ID: Accepted() and the other yes/no checks,
        // which run many times a second, so no list is built or sorted
        public bool AnyLiveAt(int ID)
        {
            bool Result = false;
            foreach (BoardInfo Brd in cBoards.Values)
            {
                if (Brd.ID == ID && Brd.Live)
                {
                    Result = true;
                    break;
                }
            }
            return Result;
        }

        public List<BoardInfo> NewBoards() => BoardsAt(Props.NewModuleID);

        // the live board with this MAC, or null
        public BoardInfo LiveBoard(ulong MAC)
        {
            BoardInfo Result = null;
            if (cBoards.TryGetValue(MAC, out BoardInfo Brd) && Brd.Live) Result = Brd;
            return Result;
        }

        // old firmware reported at this ID in the last 5 s
        public bool Rejected(int ID)
        {
            return ID >= 0 && ID < cRejectedTime.Length
                && (DateTime.Now - cRejectedTime[ID]).TotalSeconds < LiveSec;
        }

        // old firmware reported at this ID by another PGN (PGN32401's old 15-byte report)
        public void MarkOldFirmware(int ID, IPAddress From)
        {
            if (ID >= 0 && ID < cRejectedTime.Length)
            {
                cRejectedTime[ID] = DateTime.Now;
                if (From != null) cRejectedFrom[ID] = From;
            }
        }

        // old firmware at this ID reports from an ESP32's own hotspot (192.168.(ID+200).1, as
        // BoardInfo.OnOwnHotspot), so this PC is joined to it
        public bool RejectedOnOwnHotspot(int ID)
        {
            return ID >= 0 && ID < cRejectedFrom.Length && cRejectedFrom[ID] != null
                && cRejectedFrom[ID].ToString() == "192.168." + (ID + 200) + ".1";
        }

        // the network (a.b.c) old firmware at this ID reports from, "" when not known (CAN)
        public string RejectedNetwork(int ID)
        {
            string Result = "";
            if (ID >= 0 && ID < cRejectedFrom.Length && cRejectedFrom[ID] != null)
            {
                byte[] B = cRejectedFrom[ID].GetAddressBytes();
                if (B.Length == 4) Result = B[0] + "." + B[1] + "." + B[2];
            }
            return Result;
        }

        // a good board is live at this ID and no old firmware shares it (rejected wins)
        public bool Accepted(int ID) => !Rejected(ID) && AnyLiveAt(ID);

        // more than one board at this ID
        public bool DuplicateID(int Module)
        {
            return Module >= 0 && Module < Props.MaxModules && BoardsAt(Module).Count > 1;
        }

        // kept for current callers: a good board is reporting at this ID
        public bool Received(int Module)
        {
            return Module >= 0 && Module < Props.MaxModules && Accepted(Module);
        }

        public string BoardLabel(int Module) => Board(Module)?.Label ?? "";
        public ushort InoID(int Module) => Board(Module)?.InoID ?? 0;
        public ushort ModuleType(int Module) => Board(Module)?.InoType ?? 0;

        // "Teensy Rate", "Teensy Rate ISOBUS", ...; "" when no board reports at that ID
        public string TypeName(int Module) => Board(Module)?.TypeName ?? "";

        public string ModuleVersion(int Module)
        {
            BoardInfo Brd = Board(Module);
            return Brd == null ? "" : Props.ParseDate(Brd.InoID.ToString());
        }

        // the board serving this ID: the most recently heard, if accepted
        private BoardInfo Board(int Module)
        {
            BoardInfo Result = null;
            if (Module >= 0 && Module < Props.MaxModules && Accepted(Module)) Result = BoardsAt(Module)[0];
            return Result;
        }

        // ddmmy (no leading 0) -> yyyymmdd, so firmware dates compare in order
        public static int InoDate(ushort InoID)
        {
            int Result = 0;
            string s = InoID.ToString();
            if (s.Length > 3)
            {
                int YR = int.Parse(s.Substring(s.Length - 1)) + 2020;
                int MN = int.Parse(s.Substring(s.Length - 3, 2));
                int DY = int.Parse(s.Substring(0, s.Length - 3));
                Result = YR * 10000 + MN * 100 + DY;
            }
            return Result;
        }

        // bytes 3-18: 0-padded, printable ASCII only
        private static string ReadLabel(byte[] Data)
        {
            StringBuilder sb = new StringBuilder(16);
            for (int i = 0; i < 16; i++)
            {
                byte b = Data[3 + i];
                if (b == 0) break;
                if (b >= 32 && b < 127) sb.Append((char)b);
            }
            return sb.ToString().Trim();
        }
    }
}
