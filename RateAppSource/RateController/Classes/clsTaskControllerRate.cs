using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using RateController.Classes.Isobus;

namespace RateController.Classes
{
    // Sends each product's target rate to AOG-TaskController, which passes it to the implement's
    // settable rate DDI over ISOBUS (ISOBUS_Path_Forward.md, Phase D).
    // Frame: 80 81 70 F2 07 [DDI lo, hi] [value int32 LE] [channel] [checksum], channel = product + 1.
    // Sent every second (AOG-TaskController sends 0 after 4 s without a setpoint) and at once on a change.
    // Source 0x70 (RcSource): RC's own, so AOG-TaskController can tell RC's 0xF4 from AOG's Guidance Track
    // Context 0xF4, which AgIO forwards to 8888 from source 0x7F.
    // Sent to AOG-TaskController on this PC at 127.0.0.1:8888 only. Since AOG-TaskController #138 (upstream
    // develop 2026-12-02) it reads 8888 on one socket bound to 0.0.0.0 and takes packets from loopback or its
    // AOG subnet, with a checked checksum (source through last data byte). A copy to each of the PC's own
    // addresses, needed when it was bound to one address, would now arrive twice. An AOG-TaskController
    // from before #138 bound to the LAN address doesn't receive these. Another PC would need the subnet broadcast.
    //
    // Channel info (Group2_Step1_Channels_Design.md): 80 81 70 F4 <len> [channel] [DDI lo, hi]
    // [product name, UTF-8, 0-24 bytes] [checksum], len = 3 + name bytes. DDI 0 = the channel is not
    // in use. AOG-TaskController matches the implement's rate elements to channels by DDI. While any
    // product sends, every channel's info goes out on a change and every 2 s; when the last one stops,
    // every channel gets DDI 0 once and nothing more is sent.
    //
    // Step 3 (Group2_Step3_Prescription_State_Design.md): a channel is announced while its product is ISOBUS, enabled
    // and its unit can be sent, whatever VR is. VR on: setpoints as above. VR off: 0xF2 [DDI 158][0][channel] every
    // second instead, so the implement uses its own rate. "Ask again": [DDI 158][1][channel] once. 0xF5 of 16 bytes
    // adds 158 / has 158 / no reply (flags bits 2-5) and DDI 288 (byte 15); clsProduct.RxCase() reads them.
    public class clsTaskControllerRate : IDisposable
    {
        private const int CheckMs = 200;
        private const int InfoResendMs = 2000;
        private const int MaxNameBytes = 24;
        private const int ResendMs = 1000;
        private const byte RcSource = 0x70;             // AgIO framing source byte for everything RC sends to AOG-TaskController
        private const int TCport = 8888;
        private readonly int RateProducts = Props.MaxProducts - 2;     // the last two are fans
        private readonly ushort[] LastDDI;
        private readonly ushort[] LastInfoDDI;
        private readonly string[] LastInfoName;
        private readonly DateTime[] LastInfoSent;
        private readonly DateTime[] LastSent;
        private readonly int[] LastValue;
        private readonly DateTime[] LastRxOffSent;      // VR off: DDI 158 = 0 per channel every ResendMs
        private readonly bool[] Sending;                // the channel is announced: ISOBUS, enabled, its unit can be sent
        private readonly bool[] LastRcRate;             // RC's rate (setpoints) on the last tick, else DDI 158 = 0
        private bool?[] LastVR;                         // each product's VR as on the last tick (null = not seen yet)
        private readonly DateTime StartTime = DateTime.Now;
        private const ushort DDIrxState = 158;          // Prescription Control State (Group2_Step3_Prescription_State_Design.md)
        private const int RxOffMap = 2;                 // [DDI 158][2] = OffMap, an RC command value (never ISO 158 = 2): AOG-TC keeps 158 = 1, sends 287 = 2 + the default rate
        private const int StartupHoldSeconds = 5;       // no "no TC" case right after RC starts
        private const int AskGiveUpSeconds = 10;        // Ask again: stop waiting for a result (AOG-TC's no reply takes 6 s + one 0xF5)
        private const int AskFrameMarginMs = 300;       // a 0xF5 this soon after the ask may have been built before AOG-TC had it
        private readonly DateTime?[] AskedTime;         // per product: when Ask again was sent, until its result is read
        private readonly System.Windows.Forms.Timer SendTimer;
        private bool AnySending;
        private DateTime LastKeepAlive = DateTime.MinValue;
        private bool cDisposed;
        private UdpClient Udp;
        private bool Receiving;
        private const int FailNoteSeconds = 60;
        private DateTime LastFailNote = DateTime.MinValue;    // send failures go to the PGN log at most once a minute

        // ISOBUS mode without an implement list: an AOG-TaskController older than the list (0xF6; upstream part 1 only)
        // sends none, so the products would get no channel and nothing would be sent. After NoListFallbackMs from RC's
        // first 0xF4 with no list at all, each enabled product announces its own type on channel product + 1, and
        // AOG-TC matches implement elements by type. The first list ends it for the session. Temporary: remove once
        // RC no longer supports an AOG-TaskController without the list (Outstanding_Items.md).
        private const int NoListFallbackMs = 10000;
        private DateTime? FirstInfoSent;
        private bool NoListNoted;

        // PGN 0xF5 from AOG-TaskController, back on the socket the setpoints go out from: per channel, what the
        // implement reports (Group2_Step2_Recording_Design.md). [channel][actual DDI lo, hi][rate int32]
        // [total DDI lo, hi][total int32][elements][flags: bit 0 rate valid, bit 1 total valid]
        private const int ActualsFreshMs = 3000;
        private DateTime cListReceived = DateTime.MinValue;    // the last implement list (0xF6), under ActualsLock

        // PGN 0xF6 from AOG-TaskController on the same socket: its implement list (RC_Isobus_Mode_Design.md § 10)
        public readonly clsImplementList ImplementList = new clsImplementList();
        public readonly clsIsobusProducts IsobusProducts;      // ISOBUS mode only, else null
        private readonly object ActualsLock = new object();
        private readonly TCActuals[] Actuals;

        private class TCActuals
        {
            public ushort ActualDDI;
            public byte Elements;
            public bool Extended;       // 16-byte frame (step 3): the prescription fields below are valid
            public byte Flags;
            public bool Has158;         // flags bit 4: the channel's elements have DDI 158
            public bool NoReply;        // flags bit 5: no reply to 158 after AOG-TC's resends
            public int Rate;
            public DateTime Received = DateTime.MinValue;
            public byte RxMode;         // byte 15: DDI 288 Actual Prescription Mode, 0 = unknown / not present
            public byte RxState;        // flags bits 2-3: DDI 158 as reported (0 off, 1 on, 2 error, 3 not installed)
            public int Total;
            public ushort TotalDDI;
            public int AreaM2;          // data bytes 20-23 of a 24-byte frame: the channel's implements' area, m2 (drop = reset)
            public bool AreaValid;      // flags bit 7
            public int WidthMm;         // data bytes 16-19: working width of the channel's implements, mm
            public bool WidthValid;     // flags bit 6
            public int DefaultRaw = -1; // data bytes 24-27 of a 28-byte frame: the implement's default rate (VT base rate), -1 = not known
            public float DvpScale;      // data bytes 29-32 of a 34+ byte frame: the rate DVP's scale (shown = raw x scale), 0 = none
            public string DvpText = ""; // data byte 33 = length, then the DVP's unit text ("US Gal/ac"); "" = none
            public bool HasStates;      // a 35 + n byte frame: States below is valid (an older AOG-TC sends 34 + n)
            public byte States;         // data byte 34 + n: StateBits, each set while at least one element is in that case
        }

        /// <summary>Bits of the 0xF5 states byte (data byte 34 + n, after the DVP text; AOG-TC docs/PROTOCOL.md
        /// "Prescription states").</summary>
        public static class StateBits
        {
            public const byte Shared = 0x01;        // wants its own rate, but shares the implement's switch with an element on RC's rate
            public const byte NotReleased = 0x02;   // the implement answered 1 or 2 to 158 = 0: it keeps RC control
            public const byte HeldRate = 0x04;      // a shared / not released element has no default rate: it keeps the last rate
            public const byte LastRate = 0x08;      // an element without 158 and without a default rate keeps the last rate
            public const byte Confirming = 0x20;    // a 158 command waits for its answer: the 158 bits may predate it
        }

        public clsTaskControllerRate()
        {
            LastDDI = new ushort[RateProducts];
            LastInfoDDI = new ushort[RateProducts];
            LastInfoName = new string[RateProducts];
            LastInfoSent = new DateTime[RateProducts];
            LastSent = new DateTime[RateProducts];
            LastValue = new int[RateProducts];
            LastRxOffSent = new DateTime[RateProducts];
            AskedTime = new DateTime?[RateProducts];
            Sending = new bool[RateProducts];
            LastRcRate = new bool[RateProducts];
            LastVR = new bool?[RateProducts];
            Actuals = new TCActuals[RateProducts];
            for (int i = 0; i < RateProducts; i++) Actuals[i] = new TCActuals();

            // ISOBUS mode: products and their channels from the implement list (RC_Isobus_Mode_Design.md § 10.3)
            if (Props.IsobusMode)
            {
                IsobusProducts = new clsIsobusProducts(ImplementList,
                    (E, Mode, Source) => SetSource(E.Name, E.Element, E.DDI, Mode, Source));
            }

            // UI thread timer, like Core's MainTimer: products are read on the thread that edits them
            SendTimer = new System.Windows.Forms.Timer();
            SendTimer.Interval = CheckMs;
            SendTimer.Tick += SendTimer_Tick;
        }

        public void Dispose()
        {
            if (!cDisposed)
            {
                Stop();
                SendTimer.Dispose();
                cDisposed = true;
            }
        }

        public void Start()
        {
            SendTimer.Enabled = true;
        }

        public void Stop()
        {
            SendTimer.Enabled = false;
            CloseSocket();
        }

        /// <summary>What the implement applied for a product (PGN 0xF5), when it is fresh (under 3 s) and the
        /// channel has elements. Rate: ISO raw in ActualDDI's unit (2, 7 or 12). Total: mL (351), g (352) or count (82).</summary>
        public bool ImplementActuals(int ProductID, out ushort ActualDDI, out int Rate, out bool RateValid, out ushort TotalDDI, out int Total, out bool TotalValid)
        {
            bool Result = false;
            ActualDDI = 0;
            Rate = 0;
            RateValid = false;
            TotalDDI = 0;
            Total = 0;
            TotalValid = false;
            if (ProductID >= 0 && ProductID < RateProducts)
            {
                lock (ActualsLock)
                {
                    TCActuals A = Actuals[ProductID];
                    if (A.Elements > 0 && (DateTime.Now - A.Received).TotalMilliseconds < ActualsFreshMs)
                    {
                        ActualDDI = A.ActualDDI;
                        Rate = A.Rate;
                        RateValid = (A.Flags & 1) != 0;
                        TotalDDI = A.TotalDDI;
                        Total = A.Total;
                        TotalValid = (A.Flags & 2) != 0;
                        Result = true;
                    }
                }
            }
            return Result;
        }

        /// <summary>The working width (m) and area (m2) of the implements on the product's channel (0xF5, 24 bytes;
        /// RC_Isobus_Mode_Design.md § 12b), when fresh as ImplementActuals. The area is absolute: a drop is a reset.</summary>
        public bool ImplementWidthArea(int ProductID, out double WidthM, out bool WidthValid, out int AreaM2, out bool AreaValid)
        {
            bool Result = false;
            WidthM = 0;
            WidthValid = false;
            AreaM2 = 0;
            AreaValid = false;
            if (ProductID >= 0 && ProductID < RateProducts)
            {
                lock (ActualsLock)
                {
                    TCActuals A = Actuals[ProductID];
                    if (A.Elements > 0 && (DateTime.Now - A.Received).TotalMilliseconds < ActualsFreshMs)
                    {
                        WidthValid = A.WidthValid && A.WidthMm >= 0;
                        if (WidthValid) WidthM = A.WidthMm / 1000.0;
                        AreaValid = A.AreaValid && A.AreaM2 >= 0;
                        if (AreaValid) AreaM2 = A.AreaM2;
                        Result = true;
                    }
                }
            }
            return Result;
        }

        private volatile int cVtUnits = -1;

        /// <summary>The VT's units from its Language Command (0xF5 byte 28, via AOG-TaskController), each field 0-2 or 3
        /// = no action: area 0 ha, 1 ac; volume 0 L, 1 imperial gal, 2 US gal; mass 0 kg, 1-2 lb. False until known.</summary>
        public bool VtUnits(out int Area, out int Volume, out int Mass)
        {
            int U = cVtUnits;
            Area = (U >> 4) & 3;
            Volume = (U >> 2) & 3;
            Mass = U & 3;
            return U >= 0;
        }

        /// <summary>The implement's default rate on the product's channel (0xF5, 28 bytes): what it applies when RC's rate
        /// isn't used (on our board the VT base rate), raw in the setpoint DDI's unit. False when not known or not fresh.</summary>
        public bool ImplementDefaultRate(int ProductID, out int Raw)
        {
            bool Result = false;
            Raw = 0;
            if (ProductID >= 0 && ProductID < RateProducts)
            {
                lock (ActualsLock)
                {
                    TCActuals A = Actuals[ProductID];
                    if (A.Elements > 0 && A.DefaultRaw >= 0 && (DateTime.Now - A.Received).TotalMilliseconds < ActualsFreshMs)
                    {
                        Raw = A.DefaultRaw;
                        Result = true;
                    }
                }
            }
            return Result;
        }

        /// <summary>The rate DVP on the product's channel (0xF5, 34 + n bytes): how the implement presents its rate, shown =
        /// raw x Scale, in Text ("US Gal/ac"). False when the implement declares none or the actuals aren't fresh.</summary>
        public bool ImplementDvp(int ProductID, out float Scale, out string Text)
        {
            bool Result = false;
            Scale = 0;
            Text = "";
            if (ProductID >= 0 && ProductID < RateProducts)
            {
                lock (ActualsLock)
                {
                    TCActuals A = Actuals[ProductID];
                    if (A.Elements > 0 && A.DvpScale > 0 && (DateTime.Now - A.Received).TotalMilliseconds < ActualsFreshMs)
                    {
                        Scale = A.DvpScale;
                        Text = A.DvpText;
                        Result = true;
                    }
                }
            }
            return Result;
        }

        /// <summary>True while the product's channel is announced (0xF4): ISOBUS, enabled, its unit can be sent.</summary>
        public bool Announced(int ProductID)
        {
            return ProductID >= 0 && ProductID < RateProducts && Sending[ProductID];
        }

        /// <summary>True while a product with VR on is in case 1-6: the Rx button shows red.</summary>
        public bool AnyRxCase()
        {
            bool Result = false;
            for (int i = 0; i < RateProducts && !Result; i++)
            {
                Result = RxCaseOn(i);
            }
            return Result;
        }

        /// <summary>True while the product has VR on and is in case 1-6, or is in case 7-9 (the implement isn't on its own
        /// rate although this product's VR asks for it) whatever VR is.</summary>
        public bool RxCaseOn(int ProductID)
        {
            bool Result = false;
            if (ProductID >= 0 && ProductID < RateProducts && Sending[ProductID])
            {
                clsProduct Prd = Core.Products.Item(ProductID);
                RxCases Case = Prd.RxCase();
                Result = (Prd.VariableRate() && Case != RxCases.None) || Case >= RxCases.Shared;
            }
            return Result;
        }

        /// <summary>True while AOG-TaskController answers: a 0xF5 frame for any channel or an implement list (0xF6, every
        /// 2 s, also with no implement) within 3 s. The main screen's TC indicator: it stays on while the implement is
        /// away (e.g. the board restarting after a firmware load, 2026-12-06). An AOG-TC without 0xF6 lights it by 0xF5.</summary>
        public bool TCLinked()
        {
            bool Result = false;
            lock (ActualsLock)
            {
                Result = (DateTime.Now - cListReceived).TotalMilliseconds < ActualsFreshMs;
                for (int i = 0; i < RateProducts && !Result; i++)
                {
                    Result = (DateTime.Now - Actuals[i].Received).TotalMilliseconds < ActualsFreshMs;
                }
            }
            return Result;
        }

        /// <summary>The red Rx dialog's entries, one per product in case 1-6: [0] "1. Seed: the implement refused.",
        /// [1] the advice ("It is using its own rate setting, not RC's map."). CanAskAgain: any of them in cases 1-4.</summary>
        public List<string[]> RxLines(out bool CanAskAgain)
        {
            List<string[]> Result = new List<string[]>();
            CanAskAgain = false;
            for (int i = 0; i < RateProducts; i++)
            {
                if (RxCaseOn(i))
                {
                    clsProduct Prd = Core.Products.Item(i);
                    RxCases Case = Prd.RxCase();
                    if (Case != RxCases.None)
                    {
                        Result.Add(new string[] { (i + 1).ToString() + ". " + Prd.ProductName + ": " + clsProduct.RxCaseText(Case, Prd.RxHeldRate()),
                            clsProduct.RxCaseAdvice(Case) });
                        if (Case <= RxCases.NoReply) CanAskAgain = true;   // not 7-9: Ask again only sends 158 = 1
                    }
                }
            }
            return Result;
        }

        /// <summary>"Ask again" for every product in case 1-4 (red Rx dialog).</summary>
        public void AskAgainAll()
        {
            for (int i = 0; i < RateProducts; i++)
            {
                RxCases Case = RxCaseOn(i) ? Core.Products.Item(i).RxCase() : RxCases.None;
                if (Case >= RxCases.TurnedOff && Case <= RxCases.NoReply) AskAgain(i);
            }
        }

        /// <summary>"Ask again" (red Rx dialog): DDI 158 = 1 once for the product's channel, and a new request
        /// for telling "turned off" from "refused". Nothing for a channel that isn't announced. Refused, error or
        /// no reply gets one popup as soon as it shows (CheckAskResults).</summary>
        public void AskAgain(int ProductID)
        {
            try
            {
                if (Announced(ProductID))
                {
                    Send(DDIrxState, 1, (byte)(ProductID + 1));
                    Core.Products.Item(ProductID).RxRequest();
                    AskedTime[ProductID] = DateTime.Now;
                }
            }
            catch (Exception ex)
            {
                Core.PgnLog.Note(PgnLink.TC, "ask again failed: " + ex.Message);
                CloseSocket();
            }
        }

        /// <summary>The prescription state AOG-TaskController reports for a product (0xF5, step 3). Fresh: a frame
        /// within 3 s. Matched: it has elements. Extended: a 16-byte frame, so RxState, Has158, NoReply and RxMode
        /// are valid. Returns Fresh.</summary>
        public bool ImplementStatus(int ProductID, out bool Matched, out bool Extended, out byte RxState, out bool Has158, out bool NoReply, out byte RxMode)
        {
            bool Fresh = false;
            Matched = false;
            Extended = false;
            RxState = 0;
            Has158 = false;
            NoReply = false;
            RxMode = 0;
            if (ProductID >= 0 && ProductID < RateProducts)
            {
                lock (ActualsLock)
                {
                    TCActuals A = Actuals[ProductID];
                    Fresh = (DateTime.Now - A.Received).TotalMilliseconds < ActualsFreshMs;
                    if (Fresh)
                    {
                        Matched = A.Elements > 0;
                        Extended = A.Extended;
                        RxState = A.RxState;
                        Has158 = A.Has158;
                        NoReply = A.NoReply;
                        RxMode = A.RxMode;
                    }
                }
            }
            return Fresh;
        }

        /// <summary>The 0xF5 states byte for a product (StateBits). False, with 0, when the frame isn't fresh, has no
        /// elements, or comes from an AOG-TaskController without the byte.</summary>
        public bool ImplementStates(int ProductID, out byte States)
        {
            bool Result = false;
            States = 0;
            if (ProductID >= 0 && ProductID < RateProducts)
            {
                lock (ActualsLock)
                {
                    TCActuals A = Actuals[ProductID];
                    if (A.HasStates && A.Elements > 0 && (DateTime.Now - A.Received).TotalMilliseconds < ActualsFreshMs)
                    {
                        States = A.States;
                        Result = true;
                    }
                }
            }
            return Result;
        }

        /// <summary>True in the first seconds after RC starts: no 0xF5 yet is normal, not "no TC".</summary>
        public bool StartupHold
        {
            get { return (DateTime.Now - StartTime).TotalSeconds < StartupHoldSeconds; }
        }

        private void CloseSocket()
        {
            try { Udp?.Close(); } catch { }
            Udp = null;
            Receiving = false;
        }

        private void ReceiveCallback(IAsyncResult ar)
        {
            UdpClient Client = (UdpClient)ar.AsyncState;
            bool Again = true;
            try
            {
                IPEndPoint From = new IPEndPoint(IPAddress.Any, 0);
                byte[] Data = Client.EndReceive(ar, ref From);
                Core.PgnLog.Add(PgnLink.TC, false, Data);
                if (Data.Length > 3 && Data[3] == 0xF6)
                {
                    lock (ActualsLock) cListReceived = DateTime.Now;     // TCLinked: AOG-TC answers, implement or not
                    if (ImplementList.Parse(Data, out string Summary)) Core.PgnLog.Note(PgnLink.TC, Summary);
                }
                else
                {
                    ParseActuals(Data);
                }
            }
            catch (ObjectDisposedException)
            {
                Again = false;      // socket closed (Stop, or reopened after an error)
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("clsTaskControllerRate/ReceiveCallback: " + ex.Message);
            }

            if (Again)
            {
                try
                {
                    Client.BeginReceive(ReceiveCallback, Client);
                }
                catch (Exception ex)
                {
                    if (!(ex is ObjectDisposedException)) Props.WriteErrorLog("clsTaskControllerRate/BeginReceive: " + ex.Message);
                }
            }
        }

        private void ParseActuals(byte[] Data)
        {
            // 80 81 80 F5 0F [15 bytes] [checksum]; step 3: 80 81 80 F5 10 [16 bytes] [checksum], byte 15 = DDI 288,
            // flags bits 2-3 = DDI 158, bit 4 = has 158, bit 5 = no reply; § 12b: 80 81 80 F5 18 [24 bytes] [checksum],
            // + width mm (data 16-19), area m2 (data 20-23), flags bit 6 / 7 valid. A frame with elements = 0 is stored too:
            // the TC is there but nothing is matched to the channel (case 6); ImplementActuals still needs elements.
            if (Data != null && Data.Length >= 21 && Data[0] == 0x80 && Data[1] == 0x81 && Data[3] == 0xF5 && Data[4] >= 15)
            {
                int Channel = Data[5];
                if (Channel >= 1 && Channel <= RateProducts)
                {
                    bool Extended = Data[4] >= 16 && Data.Length >= 22;
                    lock (ActualsLock)
                    {
                        TCActuals A = Actuals[Channel - 1];
                        A.ActualDDI = (ushort)(Data[6] | Data[7] << 8);
                        A.Rate = BitConverter.ToInt32(Data, 8);
                        A.TotalDDI = (ushort)(Data[12] | Data[13] << 8);
                        A.Total = BitConverter.ToInt32(Data, 14);
                        A.Elements = Data[18];
                        A.Flags = Data[19];
                        A.Extended = Extended;
                        A.RxState = (byte)((Data[19] >> 2) & 3);
                        A.Has158 = Extended && (Data[19] & 0x10) != 0;
                        A.NoReply = Extended && (Data[19] & 0x20) != 0;
                        A.RxMode = Extended ? Data[20] : (byte)0;

                        // 24-byte frame (RC_Isobus_Mode_Design.md § 12b): working width mm, area m2, flags bits 6-7
                        bool WidthArea = Data[4] >= 24 && Data.Length >= 30;
                        A.WidthValid = WidthArea && (Data[19] & 0x40) != 0;
                        A.AreaValid = WidthArea && (Data[19] & 0x80) != 0;
                        A.WidthMm = WidthArea ? BitConverter.ToInt32(Data, 21) : 0;
                        A.AreaM2 = WidthArea ? BitConverter.ToInt32(Data, 25) : 0;
                        // 28-byte frame: the implement's default rate (the VT base rate), raw in the setpoint DDI's unit
                        A.DefaultRaw = (Data[4] >= 28 && Data.Length >= 34) ? BitConverter.ToInt32(Data, 29) : -1;
                        // 29-byte frame: the VT's units (Language Command byte 4), 0xFF = not known; kept once known
                        if (Data[4] >= 29 && Data.Length >= 35 && Data[33] != 0xFF) cVtUnits = Data[33];
                        // 34 + n byte frame: the rate DVP (Units_Plan.md § 11), scale then the text
                        A.DvpScale = 0;
                        A.DvpText = "";
                        A.HasStates = false;
                        A.States = 0;
                        if (Data[4] >= 34 && Data.Length >= 40)
                        {
                            int TextLength = Math.Min(Data[38], (byte)32);
                            if (Data[4] >= 34 + TextLength && Data.Length >= 40 + TextLength)
                            {
                                A.DvpScale = BitConverter.ToSingle(Data, 34);
                                A.DvpText = System.Text.Encoding.ASCII.GetString(Data, 39, TextLength).Trim();
                            }
                            // 35 + n byte frame: the states byte right after the DVP text (data byte 34 + n)
                            if (Data[4] >= 35 + TextLength && Data.Length >= 41 + TextLength)
                            {
                                A.HasStates = true;
                                A.States = Data[39 + TextLength];
                            }
                        }
                        A.Received = DateTime.Now;
                    }
                }
            }
        }

        private static byte[] BuildFrame(ushort DDI, int Value, byte Channel)
        {
            byte[] Data = new byte[13];
            Data[0] = 0x80;
            Data[1] = 0x81;
            Data[2] = RcSource;
            Data[3] = 0xF2;     // process data
            Data[4] = 7;        // DDI, value, channel
            Data[5] = (byte)DDI;
            Data[6] = (byte)(DDI >> 8);
            Data[7] = (byte)Value;
            Data[8] = (byte)(Value >> 8);
            Data[9] = (byte)(Value >> 16);
            Data[10] = (byte)(Value >> 24);
            Data[11] = Channel;

            int Sum = 0;
            for (int i = 2; i < 12; i++) Sum += Data[i];
            Data[12] = (byte)Sum;
            return Data;
        }

        // channel info frame (PGN 0xF4): channel, DDI (0 = not in use), name cut to MaxNameBytes on a UTF-8 character boundary
        private static byte[] BuildInfoFrame(byte Channel, ushort DDI, string Name)
        {
            byte[] NameBytes = System.Text.Encoding.UTF8.GetBytes(Name ?? "");
            int NameLength = Math.Min(NameBytes.Length, MaxNameBytes);
            while (NameLength > 0 && NameLength < NameBytes.Length && (NameBytes[NameLength] & 0xC0) == 0x80) NameLength--;

            byte[] Data = new byte[9 + NameLength];
            Data[0] = 0x80;
            Data[1] = 0x81;
            Data[2] = RcSource;
            Data[3] = 0xF4;     // channel info
            Data[4] = (byte)(3 + NameLength);
            Data[5] = Channel;
            Data[6] = (byte)DDI;
            Data[7] = (byte)(DDI >> 8);
            Array.Copy(NameBytes, 0, Data, 8, NameLength);

            int Sum = 0;
            for (int i = 2; i < Data.Length - 1; i++) Sum += Data[i];
            Data[Data.Length - 1] = (byte)Sum;
            return Data;
        }

        // the channel's rate DDI: ISOBUS mode from the elements on it (implement list), else from the product's ISOBUS
        // flag and unit; 0 = not in use. The ISOBUS main screen's tabs: a product with a DDI holds implement elements.
        public ushort ChannelDDI(int ProductID)
        {
            ushort Result;
            if (IsobusProducts != null && !NoImplementList)
            {
                Result = IsobusProducts.ChannelDDI(ProductID);
            }
            else
            {
                clsProduct Prd = Core.Products.Item(ProductID);
                Result = Prd.Enabled ? Prd.TCddi() : (ushort)0;
            }
            return Result;
        }

        // the DDI announced on the channel (0xF4): the channel's own while it's in use; else, in ISOBUS mode once an
        // implement list has come, a type the connected outputs have (clsIsobusProducts.OfferedDDI), so the TC's VT rate
        // sources page offers products with nothing on them too, whatever unit they had last (No_Layout_No_Assign_Design.md
        // § 7 Q6). Not before the list: an older AOG-TaskController without it matches elements by type. Only the channel
        // info: an empty product isn't "announced" for anything else.
        private ushort InfoDDI(int ProductID)
        {
            ushort Result = 0;
            if (Sending[ProductID])
            {
                Result = ChannelDDI(ProductID);
            }
            else if (IsobusProducts != null && ImplementList.Generation >= 0)
            {
                Result = IsobusProducts.ChannelDDI(ProductID);      // an output on it, the product not enabled yet
                if (Result == 0) Result = IsobusProducts.OfferedDDI(ProductID);
            }
            return Result;
        }

        /// <summary>ISOBUS mode, and AOG-TaskController has sent no implement list (0xF6) within NoListFallbackMs of RC's
        /// first 0xF4: products are announced by their own type (see NoListFallbackMs).</summary>
        public bool NoImplementList
        {
            get
            {
                return Props.IsobusMode && ImplementList.Generation < 0 && FirstInfoSent.HasValue
                    && (DateTime.Now - FirstInfoSent.Value).TotalMilliseconds >= NoListFallbackMs;
            }
        }

        private void Send(ushort DDI, int Value, byte Channel)
        {
            SendFrame(BuildFrame(DDI, Value, Channel));
        }

        /// <summary>PGN 0xF7: puts an implement's rate element on a channel (Source), on none (None) or back to Auto
        /// (RC_Isobus_Mode_Design.md § 10.2). No reply: the result shows in the next implement list (0xF6).
        /// The last payload byte was a share of the rate (shares removed 2026-12-14): always 0xFF, AOG-TC ignores it.</summary>
        public void SetSource(ulong ImplementName, ushort Element, ushort DDI, clsImplementList.AssignMode Mode, byte Source)
        {
            byte[] Data = new byte[21];
            Data[0] = 0x80;
            Data[1] = 0x81;
            Data[2] = RcSource;
            Data[3] = 0xF7;     // set an element's rate source
            Data[4] = 15;
            byte[] NameBytes = BitConverter.GetBytes(ImplementName);    // little-endian
            Array.Copy(NameBytes, 0, Data, 5, 8);
            Data[13] = (byte)Element;
            Data[14] = (byte)(Element >> 8);
            Data[15] = (byte)DDI;
            Data[16] = (byte)(DDI >> 8);
            Data[17] = (byte)Mode;
            Data[18] = Mode == clsImplementList.AssignMode.Source ? Source : (byte)0;
            Data[19] = 0xFF;

            int Sum = 0;
            for (int i = 2; i < Data.Length - 1; i++) Sum += Data[i];
            Data[Data.Length - 1] = (byte)Sum;
            SendFrame(Data);
        }

        // every channel's type and name while any is announced (InfoDDI): on a change and every InfoResendMs;
        // when the last one stops, DDI 0 for every channel once
        private void SendChannelInfo(DateTime Now)
        {
            bool Any = false;
            for (int i = 0; i < RateProducts; i++) Any |= InfoDDI(i) != 0;

            if (Any || AnySending)
            {
                for (int i = 0; i < RateProducts; i++)
                {
                    clsProduct Prd = Core.Products.Item(i);
                    ushort DDI = InfoDDI(i);
                    string Name = DDI != 0 ? Prd.ProductName : "";
                    if (!Any || DDI != LastInfoDDI[i] || Name != LastInfoName[i] || (Now - LastInfoSent[i]).TotalMilliseconds >= InfoResendMs)
                    {
                        SendFrame(BuildInfoFrame((byte)(i + 1), DDI, Name));
                        if (!FirstInfoSent.HasValue) FirstInfoSent = Now;
                        LastInfoDDI[i] = DDI;
                        LastInfoName[i] = Name;
                        LastInfoSent[i] = Now;
                    }
                }
            }
            else if (Props.IsobusMode && (Now - LastKeepAlive).TotalMilliseconds >= InfoResendMs)
            {
                // ISOBUS mode with no channel in use: AOG-TC drops RC after 5 s without a 0xF4, and the implement
                // list (0xF6) goes only to a linked RC, so channel 1 "not in use" keeps the link (RC_Isobus_Mode_Design.md § 10.5)
                SendFrame(BuildInfoFrame(1, 0, ""));
                if (!FirstInfoSent.HasValue) FirstInfoSent = Now;
                LastKeepAlive = Now;
            }
            AnySending = Any;
        }

        // Ask again's one popup: refused, error or no reply as soon as it shows (checked every tick, from the first
        // 0xF5 after the ask, so an old frame's no reply isn't taken as the answer). Refused shows from 5 s
        // (clsProduct.RxPendingSeconds), no reply when AOG-TC gives up (6 s) and reports it. Nothing when the implement
        // took it (158 = 1) or after AskGiveUpSeconds; lasting conditions are shown by the red Rx button and the alarm.
        private void CheckAskResults(DateTime Now)
        {
            for (int i = 0; i < RateProducts; i++)
            {
                if (AskedTime[i].HasValue)
                {
                    DateTime Asked = AskedTime[i].Value;
                    DateTime Received;
                    lock (ActualsLock)
                    {
                        Received = Actuals[i].Received;
                    }

                    if (Received > Asked.AddMilliseconds(AskFrameMarginMs))
                    {
                        clsProduct Prd = Core.Products.Item(i);
                        RxCases Case = Prd.RxCase();
                        if (Case == RxCases.Refused || Case == RxCases.Error || Case == RxCases.NoReply)
                        {
                            AskedTime[i] = null;
                            Props.ShowMessage((i + 1).ToString() + ". " + Prd.ProductName + ": " + clsProduct.RxCaseText(Case)
                                + " " + clsProduct.RxCaseAdvice(Case), Language.Lang.lgRxPopupTitle, 10000);
                        }
                        else if (ImplementStatus(i, out _, out _, out byte State, out _, out _, out _) && State == 1)
                        {
                            AskedTime[i] = null;    // the implement took it
                        }
                    }

                    if (AskedTime[i].HasValue && (Now - Asked).TotalSeconds >= AskGiveUpSeconds) AskedTime[i] = null;
                }
            }
        }

        private void SendFrame(byte[] Frame)
        {
            if (Udp == null)
            {
                Udp = new UdpClient();
                // without this an ICMP "port unreachable" (a destination address with nothing on 8888) makes the
                // next receive fail with WSAECONNRESET
                const int SIO_UDP_CONNRESET = -1744830452;
                Udp.Client.IOControl(SIO_UDP_CONNRESET, new byte[] { 0 }, null);
            }
            Core.PgnLog.Add(PgnLink.TC, true, Frame);
            Udp.Send(Frame, Frame.Length, new IPEndPoint(IPAddress.Loopback, TCport));

            // the socket has a port once it has sent: AOG-TaskController's actuals (0xF5) come back to it
            if (!Receiving)
            {
                Receiving = true;
                Udp.BeginReceive(ReceiveCallback, Udp);
            }
        }

        private void SendTimer_Tick(object sender, EventArgs e)
        {
            try
            {
                // Step 3 (Group2_Step3_Prescription_State_Design.md): a channel is announced (0xF4) while its product
                // is ISOBUS, enabled and its unit can be sent, whatever VR is. VR on: RC's rate as setpoints. VR off:
                // DDI 158 = 0 every second, so the implement uses its own rate. A channel that stops gets no 0 setpoint:
                // its 0xF4 with DDI 0 hands control back. ISOBUS mode: a product with nothing on it is announced too, VR off.
                DateTime Now = DateTime.Now;
                IsobusProducts?.Update();

                // the no-list fallback (NoListFallbackMs): noted once when it starts and once when a list ends it
                bool NoList = NoImplementList;
                if (NoList && !NoListNoted)
                {
                    NoListNoted = true;
                    Core.PgnLog.Note(PgnLink.TC, "ISOBUS: no implement list from AOG-TaskController (older version): products by type");
                    Props.WriteActivityLog("Task controller rate: no implement list from AOG-TaskController, products by type");
                }
                else if (!NoList && NoListNoted && ImplementList.Generation >= 0)
                {
                    NoListNoted = false;
                    Core.PgnLog.Note(PgnLink.TC, "ISOBUS: implement list arrived: products from it");
                    Props.WriteActivityLog("Task controller rate: implement list arrived, products from it");
                }

                for (int i = 0; i < RateProducts; i++)
                {
                    clsProduct Prd = Core.Products.Item(i);
                    ushort DDI = ChannelDDI(i);
                    bool On = Prd.Enabled && DDI != 0;
                    byte Channel = (byte)(i + 1);

                    // the global VR (one button, § 7.1); off for a product whose module changed until checked
                    bool VR = Prd.VariableRate();
                    bool VRchanged = LastVR[i].HasValue && VR != LastVR[i].Value;
                    LastVR[i] = VR;
                    if (VRchanged && Sending[i])
                    {
                        Props.WriteActivityLog("Task controller rate, product " + Channel.ToString() + ": "
                            + (VR ? "VR on, RC's rate" : "VR off, implement's own rate (DDI 158 = 0)"));
                    }

                    // the target first: it also updates the map's zone state that RcRate reads. RC's rate = VR on and,
                    // in ISOBUS mode, inside a map zone; off the map OffMap ([158][2]), the implement's default rate with Rx
                    // kept on (Rx_HandBack_vs_OffMap_Design.md; was 158 = 0, a hand-back, design § 12a)
                    int Value = (VR && On) ? Prd.TCvalue() : 0;
                    bool RcRate = Prd.RcRate();

                    if (On != Sending[i])
                    {
                        Sending[i] = On;
                        Props.WriteActivityLog("Task controller rate, product " + Channel.ToString()
                            + (On ? ": on channel " + Channel.ToString() + ", DDI " + DDI.ToString() : ": stopped"));
                        LastDDI[i] = 0;
                        LastRxOffSent[i] = DateTime.MinValue;
                        if (On && RcRate) Prd.RxRequest();  // a new request: case 1 vs 2 counts from here
                    }
                    else if (On && RcRate != LastRcRate[i])
                    {
                        LastDDI[i] = 0;                     // the first message of the new mode goes at once
                        LastRxOffSent[i] = DateTime.MinValue;
                        if (RcRate) Prd.RxRequest();
                        if (VR && !VRchanged)
                        {
                            // VR stayed on: the tractor crossed a zone edge
                            Core.PgnLog.Note(PgnLink.TC, "product " + Channel.ToString()
                                + (RcRate ? ": in a map zone, RC's rate" : ": off the map, implement's default rate (OffMap)"));
                        }
                    }
                    LastRcRate[i] = RcRate;

                    if (On)
                    {
                        if (RcRate)
                        {
                            if (Value != LastValue[i] || DDI != LastDDI[i] || (Now - LastSent[i]).TotalMilliseconds >= ResendMs)
                            {
                                if (Value != LastValue[i])
                                {
                                    // diagnostic (Units_Plan.md § 11): where a new setpoint came from
                                    Core.PgnLog.Note(PgnLink.TC, "product " + Channel.ToString() + " setpoint " + Value.ToString()
                                        + " (" + Prd.RateUnitText() + "): " + RateMap.MapController.RateSource(i)
                                        + "; base rate " + Prd.RateSet.ToString("G6"));
                                }
                                Send(DDI, Value, Channel);
                                LastValue[i] = Value;
                                LastDDI[i] = DDI;
                                LastSent[i] = Now;
                            }
                        }
                        else if (VRchanged || (Now - LastRxOffSent[i]).TotalMilliseconds >= ResendMs)
                        {
                            // VR off: 0, a real hand-back (normal under ISO, a short note on the VT). VR on off the map: OffMap, the implement
                            // keeps Rx on its live default rate (Rx_HandBack_vs_OffMap_Design.md § 7)
                            Send(DDIrxState, VR ? RxOffMap : 0, Channel);
                            LastRxOffSent[i] = Now;
                        }
                    }
                    else if (InfoDDI(i) != 0 && (Now - LastRxOffSent[i]).TotalMilliseconds >= ResendMs)
                    {
                        // announced with nothing on it: VR off, or AOG-TC would keep the channel's last setpoint and give it
                        // to an output put on it, and report RC lost when the setpoints stop
                        Send(DDIrxState, 0, Channel);
                        LastRxOffSent[i] = Now;
                    }
                }

                SendChannelInfo(Now);
                CheckAskResults(Now);
            }
            catch (Exception ex)
            {
                if (ex is SocketException)
                {
                    // e.g. an adapter unplugged: every 200 ms tick fails, so a note once a minute, not an error each time
                    if ((DateTime.Now - LastFailNote).TotalSeconds >= FailNoteSeconds)
                    {
                        Core.PgnLog.Note(PgnLink.TC, "send failed: " + ex.Message);
                        LastFailNote = DateTime.Now;
                    }
                }
                else
                {
                    Props.WriteErrorLog("clsTaskControllerRate/SendTimer_Tick: " + ex.Message);
                }
                CloseSocket();     // opened again on the next send
            }
        }
    }
}
