using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace RateController.Classes.Can
{
    /// <summary>
    /// CAN interface for adapters with candleLight (gs_usb) firmware, such as the DSD TECH SH-C30A as shipped.
    /// The adapter is not a COM port: Windows loads its own WinUSB driver for it, so nothing is installed and no DLL
    /// ships with the application.
    ///
    /// The first adapter found is used. Only one program can have it open at a time. An unplugged adapter is
    /// reopened, tried once a second.
    ///
    /// Threads: one receives (and reopens), one sends. A write can wait 100 ms when nothing on the bus answers, so
    /// Send() only queues the frame.
    ///
    /// The steps and the bit timing follow AgIsoStack++'s candlelight_windows_plugin.cpp and
    /// candlelight_bittiming.hpp, Copyright 2026 Mauricio, distributed under the MIT license:
    ///
    /// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
    /// documentation files (the "Software"), to deal in the Software without restriction, including without limitation
    /// the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and
    /// to permit persons to whom the Software is furnished to do so, subject to the following conditions: The above
    /// copyright notice and this permission notice shall be included in all copies or substantial portions of the
    /// Software. THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT
    /// LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT
    /// SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
    /// OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
    /// DEALINGS IN THE SOFTWARE.
    /// </summary>
    public class CandleLightInterface : ICanInterface
    {
        // vendor control requests
        private const byte RequestOut = 0x41;       // OUT, vendor, interface
        private const byte RequestIn = 0xC1;        // IN, vendor, interface
        private const byte RequestHostFormat = 0;
        private const byte RequestBitTiming = 1;
        private const byte RequestMode = 2;
        private const byte RequestTimingLimits = 4;

        private const uint HostFormatLittleEndian = 0x0000BEEF;
        private const uint ModeReset = 0;
        private const uint ModeStart = 1;
        private const uint TimestampFlag = 1 << 4;  // the same bit in the features and in the mode flags

        // host frame: echo ID (4), CAN ID (4), DLC, channel, flags, reserved, data (8), timestamp (4, received only)
        private const int FrameSize = 20;
        private const uint ReceivedEchoID = 0xFFFFFFFF;     // any other: the adapter confirming a frame we sent
        private const uint IdExtended = 0x80000000;
        private const uint IdRemote = 0x40000000;
        private const uint IdError = 0x20000000;
        private const byte FrameFlagFD = 1 << 1;

        private const byte Channel = 0;
        private const int WriteTimeoutMs = 100;
        private const int ControlTimeoutMs = 1000;
        private const int ReopenMs = 1000;
        private const int MaxQueued = 1000;
        private const int LogIntervalSeconds = 10;

        private readonly object _deviceLock = new object();     // the handles, against release while in use
        private readonly Queue<CanFrame> _sendQueue = new Queue<CanFrame>();
        private readonly AutoResetEvent _sendReady = new AutoResetEvent(false);

        private IntPtr _file = InvalidHandle;
        private IntPtr _winUsb = IntPtr.Zero;
        private byte _pipeIn;
        private byte _pipeOut;
        private int _bitrate = 250000;
        private byte _echoID;

        private Thread _receiveThread;
        private Thread _sendThread;
        private volatile bool _running = false;
        private volatile bool _connected = false;
        private DateTime _lastBusErrorLog = DateTime.MinValue;
        private DateTime _lastSendErrorLog = DateTime.MinValue;

        public event EventHandler<CanFrameEventArgs> FrameReceived;

        public bool IsOpen => _running && _connected;

        public bool Open(string port, int bitrate)
        {
            bool Result = _running;

            if (!Result)
            {
                try
                {
                    _bitrate = bitrate;
                    string Error;
                    if (OpenDevice(out Error))
                    {
                        _running = true;
                        _receiveThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "CandleLightRx" };
                        _receiveThread.Start();
                        _sendThread = new Thread(SendLoop) { IsBackground = true, Name = "CandleLightTx" };
                        _sendThread.Start();
                        Result = true;
                    }
                    else
                    {
                        Props.WriteErrorLog("CandleLightInterface/Open: " + Error);
                    }
                }
                catch (Exception ex)
                {
                    Props.WriteErrorLog("CandleLightInterface/Open: " + ex.Message);
                }
            }

            return Result;
        }

        public void Close()
        {
            if (_running)
            {
                // let queued frames and the adapter's own buffer go out first (as SLCAN, InnoMaker and PCAN do)
                Thread.Sleep(50);

                _running = false;
                _sendReady.Set();
                _sendThread?.Join(1000);

                // The receive thread waits in a read with no timeout. Aborted again until it ends: an abort just
                // before the read starts does nothing.
                for (int i = 0; i < 60 && _receiveThread != null && !_receiveThread.Join(50); i++) AbortRead();
            }
            _receiveThread = null;
            _sendThread = null;
            lock (_sendQueue) { _sendQueue.Clear(); }
        }

        /// <summary>Queues the frame. False if the adapter is not connected or the queue is full.</summary>
        public bool Send(CanFrame frame)
        {
            bool Result = false;

            if (IsOpen)
            {
                lock (_sendQueue)
                {
                    if (_sendQueue.Count < MaxQueued)
                    {
                        _sendQueue.Enqueue(frame);
                        Result = true;
                    }
                }
                _sendReady.Set();
            }

            return Result;
        }

        private void SendLoop()
        {
            while (_running)
            {
                _sendReady.WaitOne(500);
                CanFrame Frame;
                while (_running && NextToSend(out Frame))
                {
                    try
                    {
                        string Error;
                        if (!WriteFrame(Frame, out Error))
                        {
                            // what is waiting would be old by the time the bus is back
                            lock (_sendQueue) { _sendQueue.Clear(); }
                            LogLimited(ref _lastSendErrorLog, "SendLoop: " + Error);
                        }
                    }
                    catch (Exception ex)
                    {
                        LogLimited(ref _lastSendErrorLog, "SendLoop: " + ex.Message);
                    }
                }
            }
        }

        private bool NextToSend(out CanFrame Frame)
        {
            bool Result = false;
            Frame = new CanFrame();
            lock (_sendQueue)
            {
                if (_sendQueue.Count > 0)
                {
                    Frame = _sendQueue.Dequeue();
                    Result = true;
                }
            }
            return Result;
        }

        private bool WriteFrame(CanFrame Frame, out string Error)
        {
            bool Result = false;
            Error = "";

            byte Dlc = Frame.Dlc > 8 ? (byte)8 : Frame.Dlc;
            uint ID = Frame.IsExtended ? (Frame.Id & 0x1FFFFFFF) | IdExtended : Frame.Id & 0x7FF;
            _echoID = _echoID == 255 ? (byte)1 : (byte)(_echoID + 1);

            byte[] Buffer = new byte[FrameSize];
            PutUInt32(Buffer, 0, _echoID);
            PutUInt32(Buffer, 4, ID);
            Buffer[8] = Dlc;
            Buffer[9] = Channel;
            if (Frame.Data != null) Array.Copy(Frame.Data, 0, Buffer, 12, Math.Min(Dlc, Frame.Data.Length));

            lock (_deviceLock)
            {
                if (_winUsb == IntPtr.Zero)
                {
                    Error = "adapter not connected";
                }
                else
                {
                    uint Written;
                    Result = WinUsb_WritePipe(_winUsb, _pipeOut, Buffer, FrameSize, out Written, IntPtr.Zero)
                        && Written == FrameSize;
                    if (!Result)
                    {
                        int Code = Marshal.GetLastWin32Error();
                        Error = Code == ERROR_SEM_TIMEOUT
                            ? "the adapter can't send, nothing on the bus answers"
                            : "write failed - " + ErrorText(Code);
                    }
                }
            }

            return Result;
        }

        private void ReceiveLoop()
        {
            byte[] Buffer = new byte[64];
            while (_running)
            {
                try
                {
                    if (_connected)
                    {
                        uint Received;
                        if (WinUsb_ReadPipe(_winUsb, _pipeIn, Buffer, (uint)Buffer.Length, out Received, IntPtr.Zero))
                        {
                            ParseFrame(Buffer, (int)Received);
                        }
                        else if (_running)
                        {
                            int Code = Marshal.GetLastWin32Error();
                            Props.WriteErrorLog("CandleLightInterface: adapter lost, trying to reopen - " + ErrorText(Code));
                            ReleaseDevice(false);
                        }
                    }
                    else
                    {
                        // short sleeps so Close() doesn't wait
                        for (int i = 0; i < ReopenMs / 50 && _running; i++) Thread.Sleep(50);

                        string Error;
                        if (_running && OpenDevice(out Error))
                        {
                            Props.WriteActivityLog("CandleLightInterface: adapter reopened", true, true);
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (_running) LogLimited(ref _lastBusErrorLog, "ReceiveLoop: " + ex.Message);
                    Thread.Sleep(10);
                }
            }
            ReleaseDevice(true);
        }

        private void ParseFrame(byte[] Buffer, int Length)
        {
            if (Length >= FrameSize && BitConverter.ToUInt32(Buffer, 0) == ReceivedEchoID)
            {
                uint ID = BitConverter.ToUInt32(Buffer, 4);
                byte Dlc = Buffer[8];
                if ((ID & IdError) != 0)
                {
                    LogLimited(ref _lastBusErrorLog, "bus error 0x" + (ID & 0x1FFFFFFF).ToString("X")
                        + " data " + BitConverter.ToString(Buffer, 12, 8));
                }
                else if ((ID & IdRemote) == 0 && Buffer[9] == Channel && (Buffer[10] & FrameFlagFD) == 0 && Dlc <= 8 && _running)
                {
                    byte[] Data = new byte[Dlc];
                    Array.Copy(Buffer, 12, Data, 0, Dlc);
                    var Frame = new CanFrame
                    {
                        Id = ID & 0x1FFFFFFF,
                        Dlc = Dlc,
                        Data = Data,
                        IsExtended = (ID & IdExtended) != 0
                    };
                    FrameReceived?.Invoke(this, new CanFrameEventArgs(Frame));
                }
            }
        }

        private void AbortRead()
        {
            lock (_deviceLock)
            {
                if (_winUsb != IntPtr.Zero) WinUsb_AbortPipe(_winUsb, _pipeIn);
            }
        }

        /// <summary>Finds the first adapter, opens it, sets the bitrate and starts the channel.</summary>
        private bool OpenDevice(out string Error)
        {
            bool Result = false;
            string DevicePath = FindDevicePath(out Error);
            if (DevicePath != "")
            {
                lock (_deviceLock)
                {
                    _file = CreateFile(DevicePath, GENERIC_READ | GENERIC_WRITE, 0, IntPtr.Zero, OPEN_EXISTING,
                        FILE_FLAG_OVERLAPPED, IntPtr.Zero);
                    if (_file == InvalidHandle)
                    {
                        int Code = Marshal.GetLastWin32Error();
                        Error = Code == ERROR_ACCESS_DENIED || Code == ERROR_SHARING_VIOLATION
                            ? "the adapter is in use by another program"
                            : "can't open the adapter - " + ErrorText(Code);
                    }
                    else if (!WinUsb_Initialize(_file, out _winUsb))
                    {
                        _winUsb = IntPtr.Zero;
                        Error = "WinUsb_Initialize - " + ErrorText(Marshal.GetLastWin32Error());
                    }
                    else
                    {
                        Result = FindPipes(out Error) && StartChannel(out Error);
                    }

                    if (Result)
                    {
                        _connected = true;
                    }
                    else
                    {
                        ReleaseDevice(false);
                    }
                }
            }
            return Result;
        }

        private void ReleaseDevice(bool StopChannel)
        {
            lock (_deviceLock)
            {
                _connected = false;
                if (_winUsb != IntPtr.Zero)
                {
                    string Error;
                    if (StopChannel) ControlOut(RequestMode, Channel, out Error, ModeReset, 0);
                    WinUsb_Free(_winUsb);
                    _winUsb = IntPtr.Zero;
                }
                if (_file != InvalidHandle)
                {
                    CloseHandle(_file);
                    _file = InvalidHandle;
                }
            }
            lock (_sendQueue) { _sendQueue.Clear(); }
        }

        private static string FindDevicePath(out string Error)
        {
            string Result = "";
            Error = "";
            Guid DeviceGuid = CandleLightGuid;
            IntPtr DeviceList = SetupDiGetClassDevs(ref DeviceGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (DeviceList == InvalidHandle)
            {
                Error = "SetupDiGetClassDevs - " + ErrorText(Marshal.GetLastWin32Error());
            }
            else
            {
                var Item = new SP_DEVICE_INTERFACE_DATA();
                Item.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                if (SetupDiEnumDeviceInterfaces(DeviceList, IntPtr.Zero, ref DeviceGuid, 0, ref Item))
                {
                    int Needed;
                    SetupDiGetDeviceInterfaceDetail(DeviceList, ref Item, IntPtr.Zero, 0, out Needed, IntPtr.Zero);
                    IntPtr Detail = Marshal.AllocHGlobal(Math.Max(Needed, 8));
                    try
                    {
                        // cbSize is the fixed part of the structure: 8 in a 64-bit process, 6 in a 32-bit one
                        Marshal.WriteInt32(Detail, IntPtr.Size == 8 ? 8 : 6);
                        if (Needed > 0 && SetupDiGetDeviceInterfaceDetail(DeviceList, ref Item, Detail, Needed, out Needed, IntPtr.Zero))
                        {
                            Result = Marshal.PtrToStringUni(IntPtr.Add(Detail, 4));
                        }
                        else
                        {
                            Error = "SetupDiGetDeviceInterfaceDetail - " + ErrorText(Marshal.GetLastWin32Error());
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(Detail);
                    }
                }
                else
                {
                    int Code = Marshal.GetLastWin32Error();
                    Error = Code == ERROR_NO_MORE_ITEMS ? "no candleLight adapter found" : "SetupDiEnumDeviceInterfaces - " + ErrorText(Code);
                }
                SetupDiDestroyDeviceInfoList(DeviceList);
            }
            return Result;
        }

        private bool FindPipes(out string Error)
        {
            bool Result = false;
            Error = "";
            _pipeIn = 0;
            _pipeOut = 0;
            byte[] Descriptor = new byte[9];        // USB_INTERFACE_DESCRIPTOR, the endpoint count is byte 4
            if (WinUsb_QueryInterfaceSettings(_winUsb, 0, Descriptor))
            {
                for (byte i = 0; i < Descriptor[4]; i++)
                {
                    WINUSB_PIPE_INFORMATION Pipe;
                    if (WinUsb_QueryPipe(_winUsb, 0, i, out Pipe) && Pipe.PipeType == UsbdPipeTypeBulk)
                    {
                        if ((Pipe.PipeId & 0x80) != 0) _pipeIn = Pipe.PipeId; else _pipeOut = Pipe.PipeId;
                    }
                }

                if (_pipeIn != 0 && _pipeOut != 0)
                {
                    uint WriteMs = WriteTimeoutMs;
                    uint ControlMs = ControlTimeoutMs;
                    WinUsb_SetPipePolicy(_winUsb, _pipeOut, PIPE_TRANSFER_TIMEOUT, 4, ref WriteMs);
                    WinUsb_SetPipePolicy(_winUsb, 0, PIPE_TRANSFER_TIMEOUT, 4, ref ControlMs);
                    Result = true;
                }
                else
                {
                    Error = "the adapter has no bulk in and out pipes";
                }
            }
            else
            {
                Error = "WinUsb_QueryInterfaceSettings - " + ErrorText(Marshal.GetLastWin32Error());
            }
            return Result;
        }

        private bool StartChannel(out string Error)
        {
            bool Result = false;
            byte[] Limits = new byte[40];

            // reset first: a program that ended without closing leaves the channel running
            if (ControlOut(RequestMode, Channel, out Error, ModeReset, 0)
                && ControlOut(RequestHostFormat, 1, out Error, HostFormatLittleEndian)
                && Control(RequestIn, RequestTimingLimits, Channel, Limits, out Error))
            {
                uint[] Timing;
                if (BitTiming(Limits, (uint)_bitrate, out Timing))
                {
                    uint Timestamp = BitConverter.ToUInt32(Limits, 0) & TimestampFlag;
                    Result = ControlOut(RequestBitTiming, Channel, out Error, Timing)
                        && ControlOut(RequestMode, Channel, out Error, ModeStart, Timestamp);
                }
                else
                {
                    Error = "the adapter can't do " + _bitrate + " bit/s";
                }
            }
            return Result;
        }

        /// <summary>
        /// The exact bitrate within the adapter's limits, sample point nearest 87.5 %, most time quanta on a tie.
        /// Timing: propagation segment, phase segment 1, phase segment 2, jump width, prescaler.
        /// </summary>
        private static bool BitTiming(byte[] Limits, uint Bitrate, out uint[] Timing)
        {
            bool Result = false;
            Timing = null;

            long Clock = BitConverter.ToUInt32(Limits, 4);
            long Seg1Min = BitConverter.ToUInt32(Limits, 8);
            long Seg1Max = BitConverter.ToUInt32(Limits, 12);
            long Seg2Min = BitConverter.ToUInt32(Limits, 16);
            long Seg2Max = BitConverter.ToUInt32(Limits, 20);
            long PrescalerMin = BitConverter.ToUInt32(Limits, 28);
            long PrescalerMax = BitConverter.ToUInt32(Limits, 32);
            long PrescalerStep = BitConverter.ToUInt32(Limits, 36);

            if (Bitrate > 0 && Clock > 0 && Clock % Bitrate == 0 && PrescalerMin > 0 && PrescalerStep > 0
                && Seg1Min > 0 && Seg2Min > 0 && Seg1Min <= Seg1Max && Seg2Min <= Seg2Max)
            {
                long Ticks = Clock / Bitrate;
                double BestError = double.MaxValue;
                for (long Prescaler = PrescalerMin; Prescaler <= Math.Min(PrescalerMax, Ticks / 3); Prescaler += PrescalerStep)
                {
                    long Total = Ticks / Prescaler;
                    if (Ticks % Prescaler == 0 && Total >= 1 + Seg1Min + Seg2Min && Total <= 1 + Seg1Max + Seg2Max)
                    {
                        long Low = Math.Max(Seg2Min, Total - 1 - Seg1Max);
                        long High = Math.Min(Seg2Max, Total - 1 - Seg1Min);
                        long Seg2 = Math.Max(Low, Math.Min((Total + 4) / 8, High));
                        double SampleError = Math.Abs((double)Seg2 / Total - 0.125);
                        if (SampleError < BestError)        // the prescaler rises, so the first of a tie has the most quanta
                        {
                            BestError = SampleError;
                            long Seg1 = Total - 1 - Seg2;
                            Timing = new uint[] { 1, (uint)(Seg1 - 1), (uint)Seg2, 1, (uint)Prescaler };
                            Result = true;
                        }
                    }
                }
            }
            return Result;
        }

        private bool ControlOut(byte Request, ushort Value, out string Error, params uint[] Values)
        {
            byte[] Buffer = new byte[Values.Length * 4];
            for (int i = 0; i < Values.Length; i++) PutUInt32(Buffer, i * 4, Values[i]);
            return Control(RequestOut, Request, Value, Buffer, out Error);
        }

        private bool Control(byte RequestType, byte Request, ushort Value, byte[] Buffer, out string Error)
        {
            Error = "";
            var Setup = new WINUSB_SETUP_PACKET
            {
                RequestType = RequestType,
                Request = Request,
                Value = Value,
                Index = 0,
                Length = (ushort)Buffer.Length
            };
            uint Transferred;
            bool Result = WinUsb_ControlTransfer(_winUsb, Setup, Buffer, (uint)Buffer.Length, out Transferred, IntPtr.Zero);
            if (!Result)
            {
                Error = "adapter setup, request " + Request + " - " + ErrorText(Marshal.GetLastWin32Error());
            }
            else if (Transferred != Buffer.Length)
            {
                Result = false;
                Error = "adapter setup, request " + Request + " - " + Transferred + " of " + Buffer.Length + " bytes";
            }
            return Result;
        }

        private static void PutUInt32(byte[] Buffer, int Start, uint Value)
        {
            Array.Copy(BitConverter.GetBytes(Value), 0, Buffer, Start, 4);
        }

        private static string ErrorText(int Code)
        {
            return new Win32Exception(Code).Message + " (" + Code + ")";
        }

        private static void LogLimited(ref DateTime Last, string Message)
        {
            if ((DateTime.Now - Last).TotalSeconds > LogIntervalSeconds)
            {
                Last = DateTime.Now;
                Props.WriteErrorLog("CandleLightInterface/" + Message);
            }
        }

        public void Dispose()
        {
            Close();
        }

        // ---- Windows: setupapi, kernel32 and winusb are part of Windows ----

        private static readonly IntPtr InvalidHandle = new IntPtr(-1);
        private static readonly Guid CandleLightGuid = new Guid("c15b4308-04d3-11e6-b3ea-6057189e6443");

        private const uint DIGCF_PRESENT = 0x02;
        private const uint DIGCF_DEVICEINTERFACE = 0x10;
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_OVERLAPPED = 0x40000000;   // WinUSB needs it, also for calls that wait
        private const uint PIPE_TRANSFER_TIMEOUT = 3;
        private const int UsbdPipeTypeBulk = 2;
        private const int ERROR_ACCESS_DENIED = 5;
        private const int ERROR_SHARING_VIOLATION = 32;
        private const int ERROR_SEM_TIMEOUT = 121;
        private const int ERROR_NO_MORE_ITEMS = 259;

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct WINUSB_SETUP_PACKET
        {
            public byte RequestType;
            public byte Request;
            public ushort Value;
            public ushort Index;
            public ushort Length;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINUSB_PIPE_INFORMATION
        {
            public int PipeType;
            public byte PipeId;
            public ushort MaximumPacketSize;
            public byte Interval;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr parent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceList, IntPtr deviceInfo, ref Guid classGuid,
            uint index, ref SP_DEVICE_INTERFACE_DATA item);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceList, ref SP_DEVICE_INTERFACE_DATA item,
            IntPtr detail, int detailSize, out int needed, IntPtr deviceInfo);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceList);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint creation,
            uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_Initialize(IntPtr file, out IntPtr winUsb);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_Free(IntPtr winUsb);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_QueryInterfaceSettings(IntPtr winUsb, byte alternate, [Out] byte[] descriptor);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_QueryPipe(IntPtr winUsb, byte alternate, byte index, out WINUSB_PIPE_INFORMATION pipe);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_SetPipePolicy(IntPtr winUsb, byte pipe, uint policy, uint length, ref uint value);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_ControlTransfer(IntPtr winUsb, WINUSB_SETUP_PACKET setup, [In, Out] byte[] buffer,
            uint length, out uint transferred, IntPtr overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_ReadPipe(IntPtr winUsb, byte pipe, [Out] byte[] buffer, uint length,
            out uint transferred, IntPtr overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_WritePipe(IntPtr winUsb, byte pipe, byte[] buffer, uint length,
            out uint transferred, IntPtr overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        private static extern bool WinUsb_AbortPipe(IntPtr winUsb, byte pipe);
    }
}
