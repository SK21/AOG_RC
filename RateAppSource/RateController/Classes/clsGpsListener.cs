using System;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;

namespace RateController.Classes
{
    /// <summary>
    /// Receives what AgIO and AgOpenWeb send to 127.255.255.255:15555. Bound to its own loopback address, as GPS_Out is,
    /// so it runs beside AgOpenGPS, which holds 127.0.0.1:15555.
    /// </summary>
    public class clsGpsListener
    {
        private const string ListenAddress = "127.106.107.108";
        private const int ListenPort = 15555;
        private const int SIO_UDP_CONNRESET = -1744830452;

        private readonly Form cForm;
        private readonly Action<byte[]> cReceived;
        private UdpClient cClient;

        /// <summary>Received is called on the form's thread.</summary>
        public clsGpsListener(Form CallingForm, Action<byte[]> Received)
        {
            cForm = CallingForm;
            cReceived = Received;
        }

        public bool IsRunning => cClient != null;

        public void Start()
        {
            try
            {
                if (cClient == null)
                {
                    UdpClient Client = new UdpClient(new IPEndPoint(IPAddress.Parse(ListenAddress), ListenPort));
                    Client.Client.IOControl(SIO_UDP_CONNRESET, new byte[] { 0 }, null);
                    cClient = Client;
                    Client.BeginReceive(Receive, Client);
                }
            }
            catch (Exception ex)
            {
                cClient = null;
                Props.WriteErrorLog("clsGpsListener/Start: elevation is not logged. " + ex.Message);
            }
        }

        public void Stop()
        {
            UdpClient Client = cClient;
            cClient = null;
            Client?.Close();
        }

        private void Receive(IAsyncResult ar)
        {
            UdpClient Client = (UdpClient)ar.AsyncState;
            try
            {
                IPEndPoint From = new IPEndPoint(IPAddress.Any, 0);
                byte[] Data = Client.EndReceive(ar, ref From);
                if (Client == cClient)
                {
                    if (cForm.IsHandleCreated && !cForm.IsDisposed) cForm.BeginInvoke(cReceived, Data);
                    Client.BeginReceive(Receive, Client);
                }
            }
            catch (ObjectDisposedException)
            {
                // stopped
            }
            catch (Exception ex)
            {
                if (Client == cClient)
                {
                    cClient = null;
                    Client.Close();
                    Props.WriteErrorLog("clsGpsListener/Receive: elevation is no longer logged. " + ex.Message);
                }
            }
        }
    }
}
