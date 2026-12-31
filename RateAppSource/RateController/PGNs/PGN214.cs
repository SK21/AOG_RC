using RateController.Classes;
using System;

namespace RateController.PGNs
{
    public class PGN214
    {
        // GPS data as received, from AgIO, or AgOpenWeb with Send corrected position on
        // 0        header Hi       128 0x80
        // 1        header Lo       129 0x81
        // 2        source          124 0x7C
        // 3        AGIO PGN        214 0xD6
        // 4        length          51
        // 5-12     longitude       double
        // 13-20    latitude        double
        // 21-36    headings, speed, roll
        // 37-40    altitude, m     float, antenna above sea level
        // 41-42    satellites
        // 43       fix quality     4 = RTK fixed
        // 44-55    hdop, age, imu
        // 56       CRC
        // a value the receiver doesn't give is its type's MaxValue

        private const byte ByteCount = 57;
        private const byte RtkFixed = 4;

        public double Altitude { get; private set; }

        public double Latitude { get; private set; }

        public double Longitude { get; private set; }

        /// <summary>RTK fixed.</summary>
        public bool Rtk { get; private set; }

        /// <summary>True: a new position with an altitude.</summary>
        public bool ParseByteData(byte[] Data)
        {
            bool Result = false;
            if (Data.Length == ByteCount && Data[0] == 0x80 && Data[1] == 0x81 && Data[3] == 214 && Core.Tls.GoodCRC(Data, 2))
            {
                double Lon = BitConverter.ToDouble(Data, 5);
                double Lat = BitConverter.ToDouble(Data, 13);
                float Alt = BitConverter.ToSingle(Data, 37);
                // written so NaN is refused too; 0 is how elevation files say no value
                if (Math.Abs(Lat) <= 90 && Math.Abs(Lon) <= 180 && (Lat != 0 || Lon != 0) && Math.Abs(Alt) < 10000 && Alt != 0)
                {
                    Latitude = Lat;
                    Longitude = Lon;
                    Altitude = Alt;
                    Rtk = Data[43] == RtkFixed;
                    Result = true;
                }
            }
            return Result;
        }
    }
}
