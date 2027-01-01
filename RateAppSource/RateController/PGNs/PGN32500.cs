using RateController.Classes;
using System;

namespace RateController.PGNs
{
    internal enum CommandPGN32500 : byte
    {
        ResetQuantity = 1,              // 0000 0001, bit 0
        ControlStandard = 0,            // 0000 0000, bits 1,2,3 cleared
        ControlComboClose = 2,          // 0000 0010, bit 1
        ControlMotor = 4,               // 0000 0100, bit 2
        ControlMotorWeights = 6,        // 0000 0110, bit 1, bit 2
        ControlFan = 8,                 // 0000 1000, bit 3
        ControlComboCloseTimed = 10,    // 0000 1010, bit 1, bit 3
        MasterOnMode = 16,              // 0001 0000, bit 4
        PidLoggingOn = 32,              // 0010 0000, bit 5
        AutoOn = 64,                    // 0100 0000, bit 6
        CalibrationOn = 128             // 1000 0000, bit 7
    }

    public class PGN32500
    {
        //PGN32500, Rate settings from RC to module
        //0	    HeaderLo		    244
        //1	    HeaderHi		    126
        //2     Mod/Sen ID          0-15/0-15
        //3	    rate set Lo		    1000 X actual
        //4     rate set Mid
        //5	    rate set Hi
        //6	    Flow Cal Lo	        1000 X actual
        //7     Flow Cal Mid
        //8     Flow Cal Hi
        //9	    Command
        //	        - bit 0		    reset acc.Quantity
        //	        - bit 1,2,3		control type 0-4
        //	        - bit 4		    MasterOn mode
        //          - bit 5         PidLogging
        //          - bit 6         AutoOn
        //          - bit 7         Calibration On
        //10    manual pwm Lo
        //11    manual pwm Hi
        //12    Flags
        //          - bit 0         no flow path: no section on the machine is on (a calibrating
        //                          module or a fan is open). Must stay 1 = closed: an older app sends 0
        //13    CRC

        private const byte cByteCount = 14;
        private byte[] cData = new byte[cByteCount];
        private DateTime cSendTime;
        private clsProduct Prod;

        public PGN32500(clsProduct CalledFrom)
        {
            Prod = CalledFrom;
        }

        public DateTime SendTime
        { get { return cSendTime; } }

        public void Send()
        {
            // old firmware at this module ID: send nothing, the board stops its PID (§5)
            if (Core.ModulesBoardID.Rejected(Prod.ModuleID)) return;

            // ISOBUS mode: no rate settings to the board, fans too; rates go to the implement (RC_Isobus_Mode_Design.md § 13)
            if (Prod.ModuleID >= 0 && Prod.SensorID >= 0 && !Props.IsobusMode)
            {
                double Tmp = 0;
                double RateSet = 0;
                Array.Clear(cData, 0, cByteCount);
                cData[0] = 244;
                cData[1] = 126;

                cData[2] = Core.Tls.BuildModSenID((byte)Prod.ModuleID, Prod.SensorID);

                // flow cal
                Tmp = Prod.MeterCal * 1000.0;
                cData[6] = (byte)Tmp;
                cData[7] = (byte)((int)Tmp >> 8);
                cData[8] = (byte)((int)Tmp >> 16);

                // command byte
                cData[9] = 0;

                switch (Prod.ControlType)
                {
                    case ControlTypeEnum.ComboClose:
                        cData[9] = (byte)CommandPGN32500.ControlComboClose;
                        break;

                    case ControlTypeEnum.Motor:
                        cData[9] = (byte)CommandPGN32500.ControlMotor;
                        break;

                    case ControlTypeEnum.MotorWeights:
                        cData[9] = (byte)CommandPGN32500.ControlMotorWeights;
                        break;

                    case ControlTypeEnum.Fan:
                        cData[9] = (byte)CommandPGN32500.ControlFan;
                        break;

                    case ControlTypeEnum.ComboCloseTimed:
                        cData[9] = (byte)CommandPGN32500.ControlComboCloseTimed;
                        break;

                    default:
                        // standard valve, leave bits 1, 2 and 3 unset
                        break;
                }

                if (Prod.EraseAccumulatedUnits) cData[9] |= (byte)CommandPGN32500.ResetQuantity;
                Prod.EraseAccumulatedUnits = false;

                cData[9] |= (byte)CommandPGN32500.PidLoggingOn;     // always on, PidLogger

                if (Props.RateCalibrationOn && Core.Products.CalibrationOnModule(Prod.ModuleID))
                {
                    // calibrating on this module - only its products get calibration
                    // behaviour; other modules stay on the normal path below
                    cData[9] |= (byte)(CommandPGN32500.MasterOnMode); // keep the module - global MasterOn asserted (any cleared bit would clobber it)

                    if (Prod.CalibrateOjbect?.PowerOn == true)
                    {
                        RateSet = Prod.TargetUPM() * 1000.0;

                        cData[9] |= (byte)(CommandPGN32500.CalibrationOn);

                        if (Prod.CalibrateOjbect?.Locked == true)
                        {
                            // Testing Rate, run in manual at CalPWM
                            cData[10] = (byte)Prod.ManualPWM;
                            cData[11] = (byte)(Prod.ManualPWM >> 8);
                        }
                        else
                        {
                            // Setting PWM, auto on, find CalPWM
                            cData[9] |= (byte)CommandPGN32500.AutoOn;
                        }
                    }
                    else
                    {
                        // idle product on a calibrating module: park
                        // this sensor in auto - with rate 0 its PID is gated off and a
                        // combo-close valve is driven closed. AutoOn is per-sensor in the
                        // firmware, so this cannot disturb the calibrating sensor's phase.
                        cData[9] |= (byte)(CommandPGN32500.AutoOn);

                        // a started fan keeps its speed while another product on the module calibrates
                        if (Prod.FanRunning) RateSet = Prod.TargetUPM() * 1000.0;
                    }
                }
                else
                {
                    // normal run
                    // rate
                    if (Prod.ControlType == ControlTypeEnum.Fan)
                    {
                        // a fan runs at its Target RPM while started, whatever the master, sections,
                        // speed or auto/manual; stopped or Monitor Only it gets no target. No min-UPM floor.
                        RateSet = Prod.FanRunning ? Prod.TargetUPM() * 1000.0 : 0;
                    }
                    else if (Prod.AppMode == ApplicationMode.DocumentTarget || Prod.AppMode == ApplicationMode.DocumentApplied)
                    {
                        RateSet = 0;
                    }
                    else
                    {
                        RateSet = Prod.TargetUPM() * 1000.0;

                        // only apply the minimum-UPM floor when product is actually applying
                        // (at least one section on with width); otherwise sections-off would
                        // command a non-zero target and wind the valve open
                        if (Prod.ProductOn(false))
                        {
                            double MinUPM = Prod.MinUPMinUse() * 1000.0;
                            if (RateSet < MinUPM) RateSet = MinUPM;
                        }
                    }

                    // master on. The module has one master for all its products: it stays on until the last product behind
                    // has run on to where master went off. Its other products are parked meanwhile: auto with no target
                    // stops them (in manual the module would run them at the manual PWM)
                    bool RunsOn = Core.Outputs.RunsOn(Prod.ID);
                    bool ModuleRunsOn = Core.Outputs.AnyRunsOn(Prod.ModuleID);
                    bool Parked = false;
                    if (Core.SwitchBox.Connected())
                    {
                        bool MasterNow = Core.SectionControl.MasterOn || Props.MasterSwitchMode == MasterSwitchMode.Override;
                        if (MasterNow || ModuleRunsOn) cData[9] |= (byte)CommandPGN32500.MasterOnMode;
                        Parked = !MasterNow && ModuleRunsOn && !RunsOn && Prod.ControlType != ControlTypeEnum.Fan;
                        if (Parked) RateSet = 0;
                    }
                    else
                    {
                        // switchbox missing, always master on
                        cData[9] |= (byte)CommandPGN32500.MasterOnMode;
                    }

                    // a fan is always in auto, so the firmware drives it only to its target
                    // (0 = stopped) and never by the manual PWM
                    if (Core.SwitchBox.AutoRateOn || Parked || Prod.ControlType == ControlTypeEnum.Fan)
                    {
                        // auto on
                        cData[9] |= (byte)CommandPGN32500.AutoOn;

                        if (Prod.ControlType != ControlTypeEnum.Valve && Prod.ControlType != ControlTypeEnum.ComboClose
                            && (Core.SectionControl.MasterOn || RunsOn) && !Parked)
                        {
                            // keep manual motor setting the same as auto when not in use
                            // for smooth transition from auto to manual control
                            Prod.ManualPWM = (int)Prod.PWM();
                        }
                    }

                    // manual
                    if (Prod.Enabled && Prod.ControlType != ControlTypeEnum.Fan)
                    {
                        cData[10] = (byte)Prod.ManualPWM;
                        cData[11] = (byte)(Prod.ManualPWM >> 8);
                    }
                }

                if (Prod.Enabled)
                {
                    cData[3] = (byte)RateSet;
                    cData[4] = (byte)((int)RateSet >> 8);
                    cData[5] = (byte)((int)RateSet >> 16);
                }

                // a fan doesn't depend on the sections: its speed is still measured with them off. Otherwise a cell of
                // this product on (decision 18), calibration, or a bypass prime priming it
                bool FlowExpected = Prod.ControlType == ControlTypeEnum.Fan || Core.Outputs.FlowExpected(Prod.ID);
                if (!FlowExpected) cData[12] |= 1;

                // CRC
                cData[cByteCount - 1] = Core.Tls.CRC(cData, cByteCount - 1);

                // send - route through CAN bridge or Ethernet
                if (Props.CanEnabled && Core.CanBridgeComm != null)
                {
                    Core.CanBridgeComm.SendModuleCommand(cData);
                }
                else
                {
                    Core.UDPmodules.Send(cData);
                }

                cSendTime = DateTime.Now;
            }
        }
    }
}