using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;

namespace RateController.Classes.Can
{
    /// <summary>
    /// CAN interface over the network: a CAN hub such as can-tcp-hub (github.com/gunicsba/can-tcp-hub), which lets RC,
    /// AgIsoVirtualTerminal and AOG-TaskController share one CAN adapter, or a Proemion CANlink device. The hub can run
    /// on this PC or on another device. No DLL ships with the application.
    ///
    /// Proemion byte command protocol over TCP. One message:
    ///   0x43, length of command + data, command, data, XOR of all bytes before it, 0x0D
    /// CAN frames carry the ID high byte first, then the data, then a timestamp for the two timestamp commands.
    ///
    /// Open() only checks the address and starts connecting: the hub may be started after RC, and a lost connection is
    /// made again, tried once a second. IsOpen is true once the hub has answered that its bus runs at 250 kbit/s.
    ///
    /// Threads: one connects and receives, one sends, so nothing here waits on the network in the UI thread.
    /// </summary>
    public class CanHubInterface : ICanInterface
    {
        public const string DefaultAddress = "127.0.0.1:30000";
        private const int DefaultPort = 30000;

        private const byte StartByte = 0x43;
        private const byte EndByte = 0x0D;
        private const byte CommandStandard = 0x00;
        private const byte CommandStandardTimestamp = 0x01;
        private const byte CommandExtended = 0x02;
        private const byte CommandExtendedTimestamp = 0x03;
        private const byte CommandGetBitrate = 0x56;
        private const byte CommandSetBitrate = 0x57;
        private const byte Bitrate250 = 4;

        private const int MaxContent = 32;          // command + data; a CAN frame with timestamp has 17
        private const int ConnectTimeoutMs = 3000;
        private const int ReconnectMs = 1000;
        private const int SilenceMs = 1000;         // a quiet bus is normal: then the hub is asked if it's there
        private const int AnswerTimeoutMs = 1500;
        private const int SendTimeoutMs = 1000;
        private const int MaxQueued = 1000;

        private readonly object _socketLock = new object();     // a message is sent whole, and not on a closed socket
        private readonly Queue<CanFrame> _sendQueue = new Queue<CanFrame>();
        private readonly AutoResetEvent _sendReady = new AutoResetEvent(false);
        private readonly List<byte> _received = new List<byte>();

        private Socket _socket;
        private string _host = "";
        private int _port = DefaultPort;
        private Thread _receiveThread;
        private Thread _sendThread;
        private volatile bool _running = false;
        private volatile bool _connected = false;
        private bool _failureLogged = false;

        public event EventHandler<CanFrameEventArgs> FrameReceived;

        public bool IsOpen => _running && _connected;

        /// <summary>Host name or IPv4 address, with an optional :port (30000 when left out).</summary>
        public static bool TryParseAddress(string Address, out string Host, out int Port)
        {
            string[] Parts = (Address ?? "").Trim().Split(':');
            Host = Parts[0].Trim();
            Port = DefaultPort;
            bool Result = Parts.Length < 3 && Uri.CheckHostName(Host) != UriHostNameType.Unknown;
            if (Result && Parts.Length == 2)
            {
                Result = int.TryParse(Parts[1].Trim(), out Port) && Port > 0 && Port < 65536;
            }
            return Result;
        }

        /// <summary>Port is the hub's address. The bitrate is always 250 kbit/s, the only one a hub has.</summary>
        public bool Open(string port, int bitrate)
        {
            bool Result = _running;

            if (!Result)
            {
                if (TryParseAddress(port, out _host, out _port))
                {
                    _failureLogged = false;
                    _running = true;
                    _receiveThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "CanHubRx" };
                    _receiveThread.Start();
                    _sendThread = new Thread(SendLoop) { IsBackground = true, Name = "CanHubTx" };
                    _sendThread.Start();
                    Result = true;
                }
                else
                {
                    Props.WriteErrorLog("CanHubInterface/Open: not a valid address - " + port);
                }
            }

            return Result;
        }

        public void Close()
        {
            if (_running)
            {
                // let queued frames go out first (as the other drivers do)
                if (_connected) Thread.Sleep(50);

                _running = false;
                _sendReady.Set();
                _sendThread?.Join(SendTimeoutMs + 500);
                Disconnect(true);
                _receiveThread?.Join(1000);
            }
            _receiveThread = null;
            _sendThread = null;
            ClearQueue();
        }

        /// <summary>Queues the frame. False if the hub is not connected or the queue is full.</summary>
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
                    if (!SendMessage(FrameMessage(Frame)))
                    {
                        // the receive thread sees the closed socket and connects again
                        Disconnect(false);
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

        private void ClearQueue()
        {
            lock (_sendQueue) { _sendQueue.Clear(); }
        }

        private static byte[] FrameMessage(CanFrame Frame)
        {
            int Count = Math.Min(Math.Min((int)Frame.Dlc, 8), Frame.Data == null ? 0 : Frame.Data.Length);
            int IdLength = Frame.IsExtended ? 4 : 2;
            uint ID = Frame.IsExtended ? Frame.Id & 0x1FFFFFFF : Frame.Id & 0x7FF;

            byte[] Data = new byte[IdLength + Count];
            for (int i = 0; i < IdLength; i++) Data[i] = (byte)(ID >> (8 * (IdLength - 1 - i)));
            if (Count > 0) Array.Copy(Frame.Data, 0, Data, IdLength, Count);
            return Message(Frame.IsExtended ? CommandExtended : CommandStandard, Data);
        }

        private static byte[] Message(byte Command, params byte[] Data)
        {
            byte[] Result = new byte[Data.Length + 5];
            Result[0] = StartByte;
            Result[1] = (byte)(Data.Length + 1);
            Result[2] = Command;
            Array.Copy(Data, 0, Result, 3, Data.Length);
            Result[Result.Length - 2] = Checksum(Result, Result.Length - 2);
            Result[Result.Length - 1] = EndByte;
            return Result;
        }

        private static byte Checksum(IList<byte> Data, int Count)
        {
            byte Result = 0;
            for (int i = 0; i < Count; i++) Result ^= Data[i];
            return Result;
        }

        private bool SendMessage(byte[] Data)
        {
            bool Result = false;
            lock (_socketLock)
            {
                if (_socket != null)
                {
                    try
                    {
                        // a blocking socket sends all of it or throws
                        Result = _socket.Send(Data) == Data.Length;
                    }
                    catch (SocketException) { }
                    catch (ObjectDisposedException) { }
                }
            }
            return Result;
        }

        private void ReceiveLoop()
        {
            while (_running)
            {
                string Error = "";
                try
                {
                    if (Connect(out Error)) Error = Receive();
                }
                catch (Exception ex)
                {
                    Error = ex.Message;
                }

                bool WasConnected = _connected;
                Disconnect(false);

                if (_running)
                {
                    if (WasConnected)
                    {
                        Props.WriteErrorLog("CanHubInterface: connection to " + _host + ":" + _port + " lost, trying again - " + Error);
                        _failureLogged = true;
                    }
                    else if (!_failureLogged)
                    {
                        // once, not every second while the hub isn't running
                        Props.WriteErrorLog("CanHubInterface: waiting for the hub at " + _host + ":" + _port + " - " + Error);
                        _failureLogged = true;
                    }

                    // short sleeps so Close() doesn't wait
                    for (int i = 0; i < ReconnectMs / 50 && _running; i++) Thread.Sleep(50);
                }
            }
        }

        private bool Connect(out string Error)
        {
            bool Result = false;
            Error = "no answer";
            var Candidate = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                IAsyncResult Attempt = Candidate.BeginConnect(_host, _port, null, null);
                for (int i = 0; i < ConnectTimeoutMs / 100 && _running && !Attempt.IsCompleted; i++)
                {
                    Attempt.AsyncWaitHandle.WaitOne(100);
                }

                if (Attempt.IsCompleted)
                {
                    Candidate.EndConnect(Attempt);
                    Candidate.NoDelay = true;
                    Candidate.SendTimeout = SendTimeoutMs;
                    _received.Clear();
                    ClearQueue();
                    lock (_socketLock)
                    {
                        if (_running)
                        {
                            _socket = Candidate;
                            Result = true;
                        }
                    }
                }
            }
            catch (SocketException ex)
            {
                Error = ex.Message;
            }
            finally
            {
                if (!Result) Candidate.Close();
            }
            return Result;
        }

        /// <summary>Receives until the connection ends. Returns why it ended.</summary>
        private string Receive()
        {
            string Error = "";
            Socket Current = _socket;
            byte[] Buffer = new byte[4096];
            DateTime LastData = DateTime.UtcNow;
            DateTime Asked = DateTime.UtcNow;
            bool Waiting = true;

            // the bitrate also tells whether this is a hub at all
            if (!SendMessage(Message(CommandGetBitrate))) Error = "send failed";

            while (_running && Error == "")
            {
                try
                {
                    if (Current.Poll(100000, SelectMode.SelectRead))
                    {
                        int Count = Current.Receive(Buffer);
                        if (Count > 0)
                        {
                            LastData = DateTime.UtcNow;
                            for (int i = 0; i < Count; i++) _received.Add(Buffer[i]);
                            Error = ParseReceived();
                            if (_connected) Waiting = false;
                        }
                        else
                        {
                            Error = "closed by the hub";
                        }
                    }

                    if (Error == "")
                    {
                        DateTime Now = DateTime.UtcNow;
                        if (_connected && !Waiting && (Now - LastData).TotalMilliseconds > SilenceMs)
                        {
                            Asked = Now;
                            Waiting = true;
                            if (!SendMessage(Message(CommandGetBitrate))) Error = "send failed";
                        }
                        else if (Waiting && (Now - Asked).TotalMilliseconds > AnswerTimeoutMs)
                        {
                            if (_connected)
                            {
                                Error = "no answer";
                            }
                            else
                            {
                                Error = "connected, but no CAN hub answers there";
                            }
                        }
                    }
                }
                catch (SocketException ex)
                {
                    Error = ex.Message;
                }
                catch (ObjectDisposedException)
                {
                    Error = "send failed";
                }
            }
            return Error;
        }

        /// <summary>Takes the complete messages out of the received bytes. Returns an error, or "".</summary>
        private string ParseReceived()
        {
            string Error = "";
            int Start = 0;
            bool More = true;
            while (More && Error == "" && Start < _received.Count)
            {
                if (_received[Start] != StartByte)
                {
                    Start++;
                }
                else if (_received.Count - Start < 2)
                {
                    More = false;
                }
                else
                {
                    int Length = _received[Start + 1];
                    if (Length < 1 || Length > MaxContent)
                    {
                        Start++;    // 0x43 inside other data, not a start
                    }
                    else if (_received.Count - Start < Length + 4)
                    {
                        More = false;
                    }
                    else
                    {
                        byte[] Item = _received.GetRange(Start, Length + 4).ToArray();
                        if (Item[Length + 3] == EndByte && Item[Length + 2] == Checksum(Item, Length + 2))
                        {
                            Start += Length + 4;
                            Error = HandleMessage(Item, Length);
                        }
                        else
                        {
                            Start++;
                        }
                    }
                }
            }
            _received.RemoveRange(0, Start);
            return Error;
        }

        private string HandleMessage(byte[] Item, int Length)
        {
            string Error = "";
            switch (Item[2])
            {
                case CommandStandard:
                    HandleFrame(Item, Length, 2, 0);
                    break;

                case CommandStandardTimestamp:
                    HandleFrame(Item, Length, 2, 4);
                    break;

                case CommandExtended:
                    HandleFrame(Item, Length, 4, 0);
                    break;

                case CommandExtendedTimestamp:
                    HandleFrame(Item, Length, 4, 4);
                    break;

                case CommandGetBitrate:
                    if (Length > 1 && Item[3] == Bitrate250)
                    {
                        SetConnected();
                    }
                    else if (!SendMessage(Message(CommandSetBitrate, Bitrate250)))
                    {
                        Error = "send failed";
                    }
                    break;

                case CommandSetBitrate:
                    if (Length > 1 && Item[3] == Bitrate250)
                    {
                        SetConnected();
                    }
                    else
                    {
                        Error = "the device can't be set to 250 kbit/s";
                    }
                    break;
            }
            return Error;
        }

        private void SetConnected()
        {
            if (!_connected && _running)
            {
                _connected = true;
                _failureLogged = false;
                Props.WriteActivityLog("CAN hub connected: " + _host + ":" + _port, true, true);
            }
        }

        private void HandleFrame(byte[] Item, int Length, int IdLength, int TimestampLength)
        {
            int Count = Length - 1 - IdLength - TimestampLength;
            if (Count >= 0 && Count <= 8 && _running)
            {
                uint ID = 0;
                for (int i = 0; i < IdLength; i++) ID = (ID << 8) | Item[3 + i];
                byte[] Data = new byte[Count];
                Array.Copy(Item, 3 + IdLength, Data, 0, Count);
                var Frame = new CanFrame { Id = ID, Dlc = (byte)Count, Data = Data, IsExtended = IdLength == 4 };
                FrameReceived?.Invoke(this, new CanFrameEventArgs(Frame));
            }
        }

        // Finish: what was sent still goes out. Otherwise it's dropped, so old commands don't reach the bus late.
        private void Disconnect(bool Finish)
        {
            _connected = false;
            lock (_socketLock)
            {
                if (_socket != null)
                {
                    try
                    {
                        if (Finish)
                        {
                            _socket.Shutdown(SocketShutdown.Send);
                        }
                        else
                        {
                            _socket.LingerState = new LingerOption(true, 0);
                        }
                    }
                    catch (SocketException) { }
                    catch (ObjectDisposedException) { }
                    _socket.Close();
                    _socket = null;
                }
            }
            ClearQueue();
        }

        public void Dispose()
        {
            Close();
        }
    }
}
