
// Uncomment to enable verbose CAN receive logging on Serial (development only)
// #define CANBUS_DEBUG

// CANBus.ino - ISOBUS CAN communication for Teensy 4.1
// Uses FlexCAN_T4 library (built-in for Teensy 4.x)
// CAN1 pins: TX=22, RX=23 (connected to MCP2562-E/P transceiver)

#if ISOBUS_ENABLED
// ISOBUS build: AgIsoStack owns CAN1 (plugin channel 0 = CAN1 on Teensy 4.1) and claims the
// address. Received frames reach CANBus_Handle through a frame listener; proprietary frames
// are sent raw through the plugin (CANBus_Write), from the address the stack claimed.
std::shared_ptr<isobus::FlexCANT4Plugin> CANplugin;
std::shared_ptr<isobus::InternalControlFunction> ISOBUSicf;
uint32_t RC_LastRateCommand = 0;	// millis() of RC's last rate command for this module (0xFF03 / UDP 32500), also
									// while the TC commands and it is ignored; for step 2's rate source (Group3_Step1 design § 9)
#if ISOBUS_VT
std::shared_ptr<isobus::PartneredControlFunction> ISOBUSvtPartner;	// the VT (ISOBUS_VT.ino); declared here, ISOBUS_TC.ino compiles before it
// ISOBUS_TC.ino, used here and in Receive.ino (Visual Micro makes no prototypes for one-line functions)
void TC_RCUnitsIgnored();
void TC_RCPidIgnored();
void TC_RCCalIgnored();
#endif
std::shared_ptr<isobus::DiagnosticProtocol> ISOBUSdiag;
const std::size_t CANqueueSize = 64;	// receive/transmit queue depth; a firmware update block is 34 frames

// AgIsoStack's own log messages (e.g. "[TC]: ...") to the serial port; warnings and errors
// only, so the main loop isn't slowed by Info/Debug traffic
class SerialCANLogger : public isobus::CANStackLogger
{
public:
	void sink_CAN_stack_log(isobus::CANStackLogger::LoggingLevel level, const std::string& text) override
	{
		Serial.print(F("ISOBUS "));
		Serial.print(level == isobus::CANStackLogger::LoggingLevel::Warning ? F("warning: ") : F("error: "));
		Serial.println(text.c_str());
	}
};
SerialCANLogger CANlogger;
#else
// CAN bus instance - using CAN1 at 250kbps (ISOBUS standard)
FlexCAN_T4<CAN1, RX_SIZE_256, TX_SIZE_16> ISOBUS;
#endif
uint8_t StandbyPin = 6;

// ISOBUS address claiming
struct IsobusIdentity {
	uint8_t address = 0x80;          // Preferred address (128)
	bool addressClaimed = false;
	uint32_t lastClaimTime = 0;

	// ISO 11783 NAME fields (64-bit)
	uint32_t identityNumber = 1;      // Unique serial number (21 bits)
	uint16_t manufacturerCode = 1407; // Assigned by SAE J1939 (11 bits); 1407 = Open-Agriculture, free for open-source projects (RC is free open source)
	uint8_t deviceClass = 6;          // 6 = Sprayer (industry group 2; 4 planter/seeder, 5 fertilizer)
	uint8_t deviceClassInstance = 0;
	uint8_t functionCode = 128;       // 128 = Rate Control (130 is Task Controller: TC clients that find their TC by function code would pick this board)
	uint8_t functionInstance = 0;
	uint8_t industryGroup = 2;        // 2 = Agricultural
	bool selfConfigurable = true;
};

IsobusIdentity ISOBUSid;

// Accumulation buffer for PGN 32700 module config received over CAN (4 × 8-byte frames)
// cfgBuf[0..29] maps to PGN32700 bytes [2..31]: ModID, SensorCount, commands, relay types,
//   sensor pins, relay pins [0-15], WorkPin, PressurePin, CommMode
// Applied only when cfgBuf[0] matches MDL.ID — mirrors the UDP handler.
uint8_t cfgBuf[30];
uint8_t cfgFrames = 0;  // bitmask: bit0=0xFF0C, bit1=0xFF0D, bit2=0xFF0E, bit3=0xFF0F

// Board label set over CAN — 3-frame accumulation of PGN 32506 (16 chars).
// Each frame: buf[0]=ModID (low nibble), buf[1..7]=7 chars.
//   0xFF11 → boardBuf[0..6], 0xFF12 → boardBuf[7..13], 0xFF13 → boardBuf[14..15] (commit)
uint8_t boardBuf[16];
uint8_t boardFrames = 0;  // bitmask: bit0=0xFF11, bit1=0xFF12, bit2=0xFF13

//-----------------------------------------------------------------------------
// Build 64-bit NAME from identity fields
//-----------------------------------------------------------------------------
uint64_t buildIsobusNAME() {
	uint64_t name = 0;

	// Bits 0-20: Identity number (21 bits)
	name |= (uint64_t)(ISOBUSid.identityNumber & 0x1FFFFF);

	// Bits 21-31: Manufacturer code (11 bits)
	name |= (uint64_t)(ISOBUSid.manufacturerCode & 0x7FF) << 21;

	// Bits 32-34: ECU instance (3 bits) - use 0
	// Bits 35-39: Function instance (5 bits)
	name |= (uint64_t)(ISOBUSid.functionInstance & 0x1F) << 35;

	// Bits 40-47: Function code (8 bits)
	name |= (uint64_t)(ISOBUSid.functionCode) << 40;

	// Bit 48: Reserved

	// Bits 49-55: Device class (7 bits)
	name |= (uint64_t)(ISOBUSid.deviceClass & 0x7F) << 49;

	// Bits 56-59: Device class instance (4 bits)
	name |= (uint64_t)(ISOBUSid.deviceClassInstance & 0x0F) << 56;

	// Bits 60-62: Industry group (3 bits)
	name |= (uint64_t)(ISOBUSid.industryGroup & 0x07) << 60;

	// Bit 63: Self-configurable address
	if (ISOBUSid.selfConfigurable) {
		name |= (uint64_t)1 << 63;
	}

	return name;
}

//-----------------------------------------------------------------------------
// Initialize CAN hardware
//-----------------------------------------------------------------------------
bool CANBus_Begin() {
	// Enable CAN transceiver (STBY pin LOW = active)
	pinMode(StandbyPin, OUTPUT);
	digitalWrite(StandbyPin, LOW);

#if !ISOBUS_ENABLED
	// Initialize FlexCAN at 250kbps (ISOBUS standard)
	ISOBUS.begin();
	ISOBUS.setBaudRate(250000);

	// Set up mailboxes for reception
	ISOBUS.setMaxMB(16);
	ISOBUS.setMBFilter(ACCEPT_ALL);
#endif

	// Identity number from the board's factory MAC (low 21 bits), so every board has its
	// own NAME and two boards at the same module ID (e.g. new boards at 25) don't both
	// win an address claim and share one CAN source address
	uint8_t mac[6];
	TeensyMAC(mac);
	ISOBUSid.identityNumber = ((uint32_t)(mac[3] & 0x1F) << 16) | ((uint32_t)mac[4] << 8) | mac[5];

#if ISOBUS_ENABLED
	// AgIsoStack on CAN1 at 250 kbit/s (set by the plugin). The NAME needs identityNumber above.
	isobus::CANStackLogger::set_can_stack_logger_sink(&CANlogger);
	isobus::CANStackLogger::set_log_level(isobus::CANStackLogger::LoggingLevel::Warning);
	CANplugin = std::make_shared<isobus::FlexCANT4Plugin>(0);
	isobus::CANHardwareInterface::set_number_of_can_channels(1, CANqueueSize);
	isobus::CANHardwareInterface::assign_can_channel_frame_handler(0, CANplugin);
	isobus::CANHardwareInterface::get_can_frame_received_event_dispatcher().add_listener(CANBus_HandleFrame);
	isobus::CANHardwareInterface::start();

	isobus::NAME myNAME(buildIsobusNAME());
	ISOBUSicf = isobus::CANNetworkManager::CANNetwork.create_internal_control_function(myNAME, 0, ISOBUSid.address);

	ISOBUSdiag = std::make_shared<isobus::DiagnosticProtocol>(ISOBUSicf);
	ISOBUSdiag->initialize();
	ISOBUSdiag->set_product_identification_brand("AgOpenGPS");
	ISOBUSdiag->set_product_identification_code(InoDescription);
	ISOBUSdiag->set_product_identification_model("Teensy Rate");
	ISOBUSdiag->set_software_id_field(0, String(InoID).c_str());
	ISOBUSdiag->set_ecu_id_field(isobus::DiagnosticProtocol::ECUIdentificationFields::HardwareID, "Teensy 4.1");
	ISOBUSdiag->set_ecu_id_field(isobus::DiagnosticProtocol::ECUIdentificationFields::Location, "Implement");
	ISOBUSdiag->set_ecu_id_field(isobus::DiagnosticProtocol::ECUIdentificationFields::ManufacturerName, "AgOpenGPS");
	ISOBUSdiag->set_ecu_id_field(isobus::DiagnosticProtocol::ECUIdentificationFields::PartNumber, InoDescription);
	ISOBUSdiag->set_ecu_id_field(isobus::DiagnosticProtocol::ECUIdentificationFields::Type, "RateControl");

	SPEED_Begin();		// ISOBUS_Speed.ino
#if ISOBUS_VT
	VT_Begin();			// ISOBUS_VT.ino
#endif
	TC_Begin();			// ISOBUS_TC.ino
#endif

	return true;
}

#if ISOBUS_ENABLED
// One received frame from AgIsoStack, as a CAN_message_t so the proprietary handlers are
// shared with the normal build
void CANBus_HandleFrame(const isobus::CANMessageFrame& frame) {
	CAN_message_t msg;
	msg.id = frame.identifier;
	msg.flags.extended = frame.isExtendedFrame;
	msg.len = (frame.dataLength > 8) ? 8 : frame.dataLength;
	memcpy(msg.buf, frame.data, msg.len);
	CANBus_Handle(msg);
}

// Runs the stack: receive (frames go to CANBus_HandleFrame), address claim, transmit queue.
// The proprietary frames use the address the stack claimed.
void CANBus_Service() {
	isobus::CANHardwareInterface::update();
	ISOBUSdiag->update();
	ISOBUSid.addressClaimed = ISOBUSicf->get_address_valid();
	if (ISOBUSid.addressClaimed) ISOBUSid.address = ISOBUSicf->get_address();
}
#endif

#if ISOBUS_ENABLED
// Sends one frame; true if it was accepted for sending. Normal build: ISOBUS.write() (kept
// at the call sites so that build stays byte-identical).
bool CANBus_Write(const CAN_message_t& msg) {
	// Straight to the plugin's interrupt-driven transmit queue, as ISOBUS.write() does in the
	// normal build, so a frame goes out even if CANBus_Service doesn't run again (a status
	// just before a reboot, FirmwareUpdate.ino)
	isobus::CANMessageFrame frame;
	frame.timestamp_us = 0;
	frame.identifier = msg.id;
	frame.channel = 0;
	frame.dataLength = msg.len;
	frame.isExtendedFrame = msg.flags.extended;
	memcpy(frame.data, msg.buf, 8);
	return CANplugin->write_frame(frame);
}
#endif

#if !ISOBUS_ENABLED
// (ISOBUS build: AgIsoStack claims the address and answers address requests)
//-----------------------------------------------------------------------------
// Send address claim message (PGN 60928 / 0xEE00)
//-----------------------------------------------------------------------------
void CANBus_SendAddressClaim() {
	CAN_message_t msg;

	// Build 29-bit CAN ID for Address Claimed
	// Priority=6, PF=0xEE, DA=0xFF (global broadcast), SA=claimed address
	msg.id = (6UL << 26) | (0xEEUL << 16) | (0xFFUL << 8) | ISOBUSid.address;
	msg.flags.extended = 1;
	msg.len = 8;

	// Pack 64-bit NAME into 8 bytes (little-endian)
	uint64_t name = buildIsobusNAME();
	for (int i = 0; i < 8; i++) {
		msg.buf[i] = (name >> (i * 8)) & 0xFF;
	}

	if (ISOBUS.write(msg))
	{
		ISOBUSid.lastClaimTime = millis();
		ISOBUSid.addressClaimed = true;
#ifdef CANBUS_DEBUG
		Serial.print("Address claim sent: 0x");
		Serial.println(ISOBUSid.address, HEX);
#endif
	}
#ifdef CANBUS_DEBUG
	else
	{
		Serial.println("Address claim FAILED");
	}
#endif
}
#endif

//-----------------------------------------------------------------------------
// Send proprietary message (PGN 0xFF00-0xFFFF range)
//-----------------------------------------------------------------------------
bool CANBus_SendProprietaryB(uint8_t pgnLow, const uint8_t* data, uint8_t len) {
	if (!ISOBUSid.addressClaimed) return false;

	CAN_message_t msg;

	// Build 29-bit CAN ID for Proprietary B
	// Priority=6, DP=0, PF=0xFF, PS=pgnLow, SA=our address
	msg.id = (6UL << 26) | (0xFFUL << 16) | ((uint32_t)pgnLow << 8) | ISOBUSid.address;
	msg.flags.extended = 1;
	msg.len = (len > 8) ? 8 : len;

	memcpy(msg.buf, data, msg.len);

#if ISOBUS_ENABLED
	if (CANBus_Write(msg)) {
#else
	if (ISOBUS.write(msg)) {
#endif
		return true;
	}

	return false;
}

//-----------------------------------------------------------------------------
// Process received CAN messages
//-----------------------------------------------------------------------------
void CANBus_Receive() {
#if ISOBUS_ENABLED
	CANBus_Service();
#else
	CAN_message_t msg;

	while (ISOBUS.read(msg)) {
		CANBus_Handle(msg);
	}
#endif
}

// One received frame. Called from CANBus_Receive (polled mailboxes) and, during a firmware
// update, from ISOBUS.events() (interrupt queue, FirmwareUpdate.ino). ISOBUS build: called
// from CANBus_HandleFrame for every frame AgIsoStack receives.
void CANBus_Handle(const CAN_message_t& msg) {
	if (msg.flags.extended) {  // Only process extended frames
		// Extract PGN from 29-bit ID
		// ID format: Priority(3) | R(1) | DP(1) | PF(8) | PS(8) | SA(8)
		uint8_t pf = (msg.id >> 16) & 0xFF;  // PDU Format
		uint8_t ps = (msg.id >> 8) & 0xFF;   // PDU Specific
		uint8_t sa = msg.id & 0xFF;          // Source Address

		uint32_t pgn;
		if (pf >= 240) {
			// PDU2 format: PGN = PF * 256 + PS
			pgn = ((uint32_t)pf << 8) | ps;
		}
		else {
			// PDU1 format: PGN = PF * 256, PS is destination
			pgn = (uint32_t)pf << 8;
		}

#ifdef CANBUS_DEBUG
		Serial.print("RX PGN 0x");
		Serial.print(pgn, HEX);
		Serial.print(" from 0x");
		Serial.print(sa, HEX);
		Serial.print(" to 0x");
		Serial.println(ps, HEX);
#endif

		// a frame only RateController sends (boards send 0xFF00-02, 08, 09, 14-16, 18, 1C):
		// the app is on CAN, so the board sends its data here (RunModule)
		if ((pgn >= 0xFF03 && pgn <= 0xFF07) || (pgn >= 0xFF0A && pgn <= 0xFF13) || pgn == 0xFF17
			|| (pgn >= 0xFF19 && pgn <= 0xFF1B)) AppHeardCAN = millis() | 1;

		// in update mode only the update frames and address claiming count: control has
		// stopped (FirmwareUpdate.ino)
		if (UpdActive && pgn != 0xFF1A && pgn != 0xFF1B && pgn != 0xEE00 && pgn != 0xEA00) pgn = 0;

		// Handle specific PGNs
		switch (pgn) {
		case 0xFF1A:  // Firmware update control (from PGN 32810, and block header of 32811)
			UpdCanControl(msg);
			break;

		case 0xFF1B:  // Firmware update block data (from PGN 32811)
			UpdCanData(msg);
			break;

#if !ISOBUS_ENABLED
		case 0xEE00:  // Address Claimed
			CANBus_HandleAddressClaim(msg, sa);
			break;

		case 0xEA00:  // Request PGN (ISO 11783-3)
		{
			// Respond to requests for Address Claim (PGN 0xEE00)
			uint32_t requestedPgn = msg.buf[0] | ((uint32_t)msg.buf[1] << 8) | ((uint32_t)msg.buf[2] << 16);
			if (requestedPgn == 0xEE00 && ISOBUSid.addressClaimed) {
#ifdef CANBUS_DEBUG
				Serial.println("RX Request for Address Claim - responding");
#endif
				CANBus_SendAddressClaim();
			}
		}
		break;
#endif

		case 0xFF03:  // Rate Command (from Gateway)
			CANBus_HandleRateCommand(msg);
			break;

		case 0xFF04:  // Relay Command (from Gateway)
			CANBus_HandleRelayCommand(msg);
			break;

		case 0xFF05:  // PID Settings 1 (from Gateway)
			CANBus_HandlePidSettings1(msg);
			break;

		case 0xFF06:  // PID Settings 2 (from Gateway)
			CANBus_HandlePidSettings2(msg);
			break;

		case 0xFF07:  // Wheel Speed Config (from Gateway)
			CANBus_HandleWheelConfig(msg);
			break;

		case 0xFF0A:  // Flow Calibration (from Gateway)
			CANBus_HandleFlowCal(msg);
			break;

		case 0xFF0B:  // PID Settings 3 (from Gateway)
			CANBus_HandlePidSettings3(msg);
			break;

		case 0xFF0C:  // Module config part 1 (from PGN 32700)
			CANBus_HandleModuleConfig1(msg);
			break;

		case 0xFF0D:  // Module config part 2 (from PGN 32700)
			CANBus_HandleModuleConfig2(msg);
			break;

		case 0xFF0E:  // Module config part 3 (from PGN 32700)
			CANBus_HandleModuleConfig3(msg);
			break;

		case 0xFF0F:  // Module config part 4 / commit (from PGN 32700)
			CANBus_HandleModuleConfig4(msg);
			break;

		case 0xFF10:  // Max pressure gate threshold (from PGN 32505)
			CANBus_HandleMaxPressure(msg);
			break;

		case 0xFF11:  // Board label set part 1 (from PGN 32506)
			CANBus_HandleBoardLabel1(msg);
			break;

		case 0xFF12:  // Board label set part 2 (from PGN 32506)
			CANBus_HandleBoardLabel2(msg);
			break;

		case 0xFF13:  // Board label set part 3 / commit (from PGN 32506)
			CANBus_HandleBoardLabel3(msg);
			break;

		case 0xFF17:  // Sensor pins (from PGN 32507, one frame per sensor)
			CANBus_HandleSensorPins(msg);
			break;

		case 0xFF19:  // Assign module ID by MAC (from PGN 32508)
			CANBus_HandleAssignID(msg);
			break;

#if ISOBUS_ENABLED
		case 0xFF1D:  // A product's units for a task controller (from PGN 32509, ISOBUS_TC.ino)
			// buf[0] ModSenId (CAN: low = module, high = sensor), buf[1-2] DDI, buf[3-6] float, buf[7] control type
			if ((msg.buf[0] & 0x0F) == MDL.ID)
			{
#if ISOBUS_VT
				TC_RCUnitsIgnored();	// set on the VT (Group3_Step2 design § 21 P1)
#else
				float Factor;
				memcpy(&Factor, msg.buf + 3, 4);
				TC_SetUnits(msg.buf[0] >> 4, msg.buf[1] | msg.buf[2] << 8, Factor);
				TC_SetControlType(msg.buf[0] >> 4, msg.buf[7]);
#endif
			}
			break;

		case 0xFF1E:  // A product's meter cal for a task controller (from PGN 32509 bytes 9-12, ISOBUS_TC.ino)
			// buf[0] ModSenId (CAN: low = module, high = sensor), buf[1-4] float pulses per metered unit
			if ((msg.buf[0] & 0x0F) == MDL.ID)
			{
#if ISOBUS_VT
				TC_RCUnitsIgnored();	// set on the VT (§ 21 P1)
#else
				float Cal;
				memcpy(&Cal, msg.buf + 1, 4);
				TC_SetMeterCal(msg.buf[0] >> 4, Cal);
#endif
			}
			break;
#endif

		}
	}
}

#if !ISOBUS_ENABLED
//-----------------------------------------------------------------------------
// Handle address claim from another device
//-----------------------------------------------------------------------------
void CANBus_HandleAddressClaim(const CAN_message_t& msg, uint8_t sourceAddr) {
	if (sourceAddr == ISOBUSid.address) {
		// Address conflict! Compare NAMEs
		uint64_t theirName = 0;
		for (int i = 0; i < 8; i++) {
			theirName |= (uint64_t)msg.buf[i] << (i * 8);
		}

		uint64_t ourName = buildIsobusNAME();

		if (theirName < ourName) {
			// They win, we must find new address
			ISOBUSid.address++;
			if (ISOBUSid.address > 247) ISOBUSid.address = 128;
			ISOBUSid.addressClaimed = false;
			CANBus_SendAddressClaim();
		}
		else {
			// We win, re-claim
			CANBus_SendAddressClaim();
		}
	}
}
#endif

//-----------------------------------------------------------------------------
// Message handlers - to be implemented
// These will parse CAN messages and update the same variables as UDP
//-----------------------------------------------------------------------------

void CANBus_HandleRateCommand(const CAN_message_t& msg) {
	// PGN 0xFF03 - Rate Command from Gateway
	// Byte 0: ModuleId(0-3) | SensorId(4-7)
	// Bytes 1-2: Rate setpoint (0.001 UPM per bit)
	// Bytes 3-4: Manual adjust (signed)
	// Byte 5: Command byte
	// Byte 7: Flags, bit 0 no flow path (PGN 32500 byte 12)

	uint8_t modId = msg.buf[0] & 0x0F;
	uint8_t senId = (msg.buf[0] >> 4) & 0x0F;

#if ISOBUS_ENABLED
	// while the TC commands or in Terminal mode only the PID-log bit is taken (as Receive.ino 32500), so the board can still be logged
	if (modId == MDL.ID) RC_LastRateCommand = millis();
	if (modId == MDL.ID && RC_RateCommandsIgnored()) PidLogEnabled = ((msg.buf[6] & 0x20) == 0x20);
	if (modId != MDL.ID || RC_RateCommandsIgnored()) return;  // Not for us, or the TC commands / Terminal mode (ISOBUS_TC.ino)
#else
	if (modId != MDL.ID) return;  // Not for us
#endif
	if (senId >= MaxProductCount) return;

	// Parse rate setpoint (matches UDP PGN 32500 format: 1000 X actual)
	uint32_t rateRaw = msg.buf[1] | ((uint32_t)msg.buf[2] << 8) | ((uint32_t)msg.buf[3] << 16);
	Sensor[senId].TargetUPM = rateRaw * 0.001;

	// Parse manual adjust
	int16_t manualAdj = msg.buf[4] | (msg.buf[5] << 8);
	Sensor[senId].ManualAdjust = manualAdj;

	// Parse command byte
	uint8_t cmd = msg.buf[6];
	if (cmd & 0x01) Sensor[senId].TotalPulses = 0;  // Reset quantity
	Sensor[senId].ControlType = (cmd >> 1) & 0x07;
	MasterOn = ((cmd & 0x10) == 0x10);
	AutoOn[senId] = ((cmd & 0x40) == 0x40);	// per-sensor (matches UDP decode in Receive.ino)
	FlowExpected[senId] = (msg.len <= 7) || ((msg.buf[7] & 0x01) == 0);
	CalibrationOn[senId] = ((cmd & 0x80) == 0x80);

	// Update timeout
	Sensor[senId].CommTime = millis();
}

void CANBus_HandleRelayCommand(const CAN_message_t& msg) {
	// PGN 0xFF04 - Relay Command from Gateway
	// Matches UDP PGN 32501 format
	uint8_t modId = msg.buf[0] & 0x0F;
#if ISOBUS_ENABLED
	if (modId != MDL.ID || RC_RateCommandsIgnored()) return;  // or the TC commands / Terminal mode (ISOBUS_TC.ino)
#else
	if (modId != MDL.ID) return;
#endif

	RelayLo = msg.buf[1];
	RelayHi = msg.buf[2];
	PowerRelayLo = msg.buf[3];
	PowerRelayHi = msg.buf[4];
	InvertedLo = msg.buf[5];
	InvertedHi = msg.buf[6];
	FlowMasterValveIndex = (msg.len > 7) ? msg.buf[7] : 255;
}

void CANBus_HandleSensorPins(const CAN_message_t& msg) {
	// PGN 0xFF17 - Sensor pins from PGN 32507, one frame per sensor
	// Byte 0: ModuleId(0-3) | SensorId(4-7)
	// Byte 1: Flow pin, Byte 2: Dir pin, Byte 3: PWM pin, Byte 4: Bin pin
	// Byte 5: flags (bit 0 = invert bin), Bytes 6-7: spare
	// Applies + saves, then defers the restart (more sensor frames may follow) -
	// same behaviour as the UDP 32507 handler in Receive.ino.

	uint8_t modId = msg.buf[0] & 0x0F;
	uint8_t senId = (msg.buf[0] >> 4) & 0x0F;

	if (modId == MDL.ID && senId < MaxProductCount)
	{
		if (PinAllowed(msg.buf[1]) && PinAllowed(msg.buf[2])
			&& PinAllowed(msg.buf[3]) && PinAllowed(msg.buf[4]))
		{
			bool BinInv = ((msg.buf[5] & 1) == 1);
			bool Changed = (Sensor[senId].FlowPin != msg.buf[1])
				|| (Sensor[senId].DirPin != msg.buf[2])
				|| (Sensor[senId].PWMPin != msg.buf[3])
				|| (Sensor[senId].BinPin != msg.buf[4])
				|| (Sensor[senId].BinInvert != BinInv);

			if (Changed)
			{
				Sensor[senId].FlowPin = msg.buf[1];
				Sensor[senId].DirPin = msg.buf[2];
				Sensor[senId].PWMPin = msg.buf[3];
				Sensor[senId].BinPin = msg.buf[4];
				Sensor[senId].BinInvert = BinInv;

				SaveData();
				RestartPending = true;
			}
			RestartLastConfig = millis();
		}
		else
		{
			// pins not usable on this board - discard the frame,
			// reported via module status (0xFF02 byte 0 bit 7)
			ConfigRejected = true;
			ConfigRejectedTime = millis();
		}
	}
}

void CANBus_HandlePidSettings1(const CAN_message_t& msg) {
	// PGN 0xFF05 - PID Settings Part 1
	// Matches UDP PGN 32502 format (bytes 3-9)
	uint8_t modId = msg.buf[0] & 0x0F;
	uint8_t senId = (msg.buf[0] >> 4) & 0x0F;

	if (modId != MDL.ID) return;
	if (senId >= MaxProductCount) return;

#if ISOBUS_ENABLED && ISOBUS_VT
	TC_RCPidIgnored();	// the VT build sets PID on the VT (Group3_Step2 design § 21 P1)
#else
	// MaxPWM/MinPWM sent as percentage, convert to 0-255 range
	Sensor[senId].MaxPWM = (255.0 * msg.buf[1] / 100.0);
	Sensor[senId].MinPWM = (255.0 * msg.buf[2] / 100.0);

	// Normalized PID: Kp/Ki dimensionless; uniform /100 decode, slider 0-100 -> 0.00-1.00.
	// Per-actuator scaling (valve vs motor) is applied in PID.ino (must match UDP decode in Receive.ino).
	if (msg.buf[3] > 0) {
		Sensor[senId].Kp = msg.buf[3] / 100.0;
	}
	else {
		Sensor[senId].Kp = 0;
	}
	if (msg.buf[4] > 0) {
		Sensor[senId].Ki = msg.buf[4] / 100.0;
	}
	else {
		Sensor[senId].Ki = 0;
	}

	Sensor[senId].Deadband = msg.buf[5] / 1000.0;  // Actual X 10, convert to fraction
	Sensor[senId].BrakePoint = msg.buf[6];
	Sensor[senId].PIDslowAdjust = msg.buf[7];
#endif
}

void CANBus_HandlePidSettings2(const CAN_message_t& msg) {
	// PGN 0xFF06 - PID Settings Part 2
	// Matches UDP PGN 32502 format (bytes 10-18)
	uint8_t modId = msg.buf[0] & 0x0F;
	uint8_t senId = (msg.buf[0] >> 4) & 0x0F;

	if (modId != MDL.ID) return;
	if (senId >= MaxProductCount) return;

#if ISOBUS_ENABLED && ISOBUS_VT
	TC_RCPidIgnored();	// § 21 P1
#else
	Sensor[senId].SlewRate = msg.buf[1];
	Sensor[senId].MaxIntegral = msg.buf[2] / 10.0;  // Actual X 10
	Sensor[senId].TimedAdjust = msg.buf[3] | (msg.buf[4] << 8);
	Sensor[senId].TimedPause = msg.buf[5] | (msg.buf[6] << 8);
	Sensor[senId].PIDtime = msg.buf[7];
#endif
}

void CANBus_HandlePidSettings3(const CAN_message_t& msg) {
	// PGN 0xFF0B - PID Settings Part 3
	// Matches UDP PGN 32502 format (bytes 13, 19-22)
	uint8_t modId = msg.buf[0] & 0x0F;
	uint8_t senId = (msg.buf[0] >> 4) & 0x0F;

	if (modId != MDL.ID) return;
	if (senId >= MaxProductCount) return;

#if ISOBUS_ENABLED && ISOBUS_VT
	TC_RCPidIgnored();	// § 21 P1
#else
	Sensor[senId].TimedMinStart = msg.buf[1] / 100.0;
	// PulseMinHz sent as Hz*10, convert to microseconds (max pulse time)
	if (msg.buf[2] > 0) {
		Sensor[senId].PulseMax = 10000000 / msg.buf[2];  // Hz*10 to micros
	}
	// PulseMaxHz sent as Hz, convert to microseconds (min pulse time)
	uint16_t pulseMaxHz = msg.buf[3] | (msg.buf[4] << 8);
	if (pulseMaxHz > 0) {
		Sensor[senId].PulseMin = 1000000 / pulseMaxHz;  // Hz to micros
	}
	Sensor[senId].SampleWindow = constrain(msg.buf[5], 5, 200);	// flow window centiseconds (x10 ms), 50-2000 ms
#endif
}

void CANBus_HandleWheelConfig(const CAN_message_t& msg) {
	// PGN 0xFF07 - Wheel Speed Config
	// Matches UDP PGN 32504 format
	uint8_t modId = msg.buf[0] & 0x0F;
	if (modId != MDL.ID) return;

	MDL.WheelSpeedPin = msg.buf[1];
	uint32_t cal = msg.buf[2] | ((uint32_t)msg.buf[3] << 8) | ((uint32_t)msg.buf[4] << 16);
	MDL.WheelCal = (float)cal;

	if (msg.buf[5] & 0x01) {
		WheelCounts = 0;  // Erase counts
	}
}

void CANBus_HandleFlowCal(const CAN_message_t& msg) {
	// PGN 0xFF0A - Flow Calibration
	uint8_t modId = msg.buf[0] & 0x0F;
	uint8_t senId = (msg.buf[0] >> 4) & 0x0F;

	if (modId != MDL.ID) return;
	if (senId >= MaxProductCount) return;

#if ISOBUS_ENABLED && ISOBUS_VT
	TC_RCCalIgnored();	// the meter cal is set on the VT (calibration, § 20); 32500 itself is ignored (§ 21 P1)
#else
	uint32_t calRaw = msg.buf[1] | (msg.buf[2] << 8) | ((uint32_t)msg.buf[3] << 16);
	Sensor[senId].MeterCal = calRaw / 1000.0;
#endif
}

void CANBus_HandleMaxPressure(const CAN_message_t& msg) {
	// PGN 0xFF10 - Max pressure gate threshold (raw ADC)
	// Matches UDP PGN 32505: buf[0]=ModID, buf[1]=MaxLo, buf[2]=MaxHi (0xFFFF=disabled)
	uint8_t modId = msg.buf[0] & 0x0F;
	if (modId == MDL.ID) {
#if ISOBUS_ENABLED && ISOBUS_VT
		// VT_Pressure_Design.md § 3.3: the board's own max (set on the VT) owns the gate
		Serial.println(F("0xFF10 ignored: the pressure max is set on the VT"));
#else
		MDL.MaxPressureReading = msg.buf[1] | (msg.buf[2] << 8);
		SaveData();
#endif
	}
}

//-----------------------------------------------------------------------------
// Board label set over CAN — 3-frame accumulation of PGN 32506 (16 chars).
// Each frame carries ModID in buf[0] low nibble; only our frames are buffered.
//-----------------------------------------------------------------------------
void CANBus_HandleBoardLabel1(const CAN_message_t& msg) {
	if ((msg.buf[0] & 0x0F) != MDL.ID) return;
	boardFrames = 0;  // restart sequence
	memcpy(boardBuf, msg.buf + 1, 7);   // chars 0-6
	boardFrames = 0x01;
}

void CANBus_HandleBoardLabel2(const CAN_message_t& msg) {
	if ((msg.buf[0] & 0x0F) != MDL.ID) return;
	memcpy(boardBuf + 7, msg.buf + 1, 7);  // chars 7-13
	boardFrames |= 0x02;
}

void CANBus_HandleBoardLabel3(const CAN_message_t& msg) {
	if ((msg.buf[0] & 0x0F) != MDL.ID) return;
	boardBuf[14] = msg.buf[1];  // char 14
	boardBuf[15] = msg.buf[2];  // char 15
	boardFrames |= 0x04;

	if (boardFrames != 0x07) { boardFrames = 0; return; }  // need all 3 frames
	boardFrames = 0;

	memcpy(MDLboard.Text, boardBuf, 16);
	SaveBoardID();  // persist; no restart needed (label is informational)
}

//-----------------------------------------------------------------------------
// Assign module ID by MAC (PGN 0xFF19, from PGN 32508).
// buf[0] = new ID 0-7 (MaxModuleID), buf[1..6] = MAC, buf[7] = 0. Only the board with this MAC acts.
//-----------------------------------------------------------------------------
void CANBus_HandleAssignID(const CAN_message_t& msg) {
	if (msg.len < 7 || msg.buf[0] > MaxModuleID) return;
	uint8_t mac[6];
	TeensyMAC(mac);
	if (memcmp(msg.buf + 1, mac, 6) == 0) AssignModuleID(msg.buf[0]);
}

//-----------------------------------------------------------------------------
// Module config over CAN — 4-frame accumulation of PGN 32700
// Frame layout (cfgBuf offset = PGN32700 byte - 2):
//   0xFF0C → cfgBuf[0..7]  = pgnData[2..9]  (ModID, SensorCount, commands, relay types, Sensor0 pins)
//   0xFF0D → cfgBuf[8..15] = pgnData[10..17] (Sensor1 pins, RelayPins[0-4])
//   0xFF0E → cfgBuf[16..23]= pgnData[18..25] (RelayPins[5-12])
//   0xFF0F → cfgBuf[24..29]= pgnData[26..31] (RelayPins[13-15], WorkPin, PressurePin, CommMode)
//            buf[6] = ModID (unused copy), buf[7] = 0
// cfgBuf[0] is a filter: the config applies only when it matches MDL.ID. The ID
// itself changes only by 0xFF19 (by MAC).
//-----------------------------------------------------------------------------

void CANBus_HandleModuleConfig1(const CAN_message_t& msg) {
	cfgFrames = 0;  // restart sequence — discard any partial previous collection
	memcpy(cfgBuf, msg.buf, 8);
	cfgFrames = 0x01;
}

void CANBus_HandleModuleConfig2(const CAN_message_t& msg) {
	memcpy(cfgBuf + 8, msg.buf, 8);
	cfgFrames |= 0x02;
}

void CANBus_HandleModuleConfig3(const CAN_message_t& msg) {
	memcpy(cfgBuf + 16, msg.buf, 8);
	cfgFrames |= 0x04;
}

void CANBus_HandleModuleConfig4(const CAN_message_t& msg) {
	memcpy(cfgBuf + 24, msg.buf, 6);  // only 6 config bytes; buf[6]=ModID, buf[7]=0
	cfgFrames |= 0x08;

	// All 4 frames must have arrived
	if (cfgFrames != 0x0F) { cfgFrames = 0; return; }
	cfgFrames = 0;

	// config for this module only (mirrors the UDP handler in Receive.ino)
	if (cfgBuf[0] != MDL.ID) return;

	// Validate pins before applying (mirrors the UDP 32700 handler) - a config
	// that boot-time ValidData() would reject must not be saved at all
	bool PinsOK = PinAllowed(cfgBuf[5]) && PinAllowed(cfgBuf[6]) && PinAllowed(cfgBuf[7])
		&& PinAllowed(cfgBuf[8]) && PinAllowed(cfgBuf[9]) && PinAllowed(cfgBuf[10])
		&& PinAllowed(cfgBuf[27]) && PinAllowed(cfgBuf[28]);

	if (PinsOK && cfgBuf[3] == 1)
	{
		// onboard relay control by GPIOs
		for (int i = 0; i < 16; i++)
		{
			if (!PinAllowed(cfgBuf[11 + i]))
			{
				PinsOK = false;
				break;
			}
		}
	}

	if (!PinsOK)
	{
		// pins not usable on this board - discard the config,
		// reported via module status (0xFF02 byte 0 bit 7)
		ConfigRejected = true;
		ConfigRejectedTime = millis();
		return;
	}

	// Apply config (mirrors UDP PGN 32700 handler in Receive.ino case 32700)
	MDL.SensorCount = cfgBuf[1];

	uint8_t tmp = cfgBuf[2];
	MDL.InvertRelay = ((tmp & 1) == 1);
	MDL.InvertFlow = ((tmp & 2) == 2);
	MDL.WorkPinIsMomentary = ((tmp & 8) == 8);
	MDL.Is3Wire = ((tmp & 16) == 16);
	MDL.ADS1115Enabled = ((tmp & 32) == 32);
	MDL.InvertWork = ((tmp & 128) == 128);

	MDL.OnboardRelayControl = cfgBuf[3];
	MDL.RemoteRelayControl = cfgBuf[4];

	Sensor[0].FlowPin = cfgBuf[5];
	Sensor[0].DirPin = cfgBuf[6];
	Sensor[0].PWMPin = cfgBuf[7];
	Sensor[1].FlowPin = cfgBuf[8];
	Sensor[1].DirPin = cfgBuf[9];
	Sensor[1].PWMPin = cfgBuf[10];

	for (int i = 0; i < 16; i++) MDL.RelayControlPins[i] = cfgBuf[11 + i];

	MDL.WorkPin = cfgBuf[27];
	MDL.PressurePin = cfgBuf[28];
	// cfgBuf[29] (comm mode) not used: the board follows the app's link

	SaveData();
	SCB_AIRCR = 0x05FA0004;  // restart Teensy to apply new config
}

//-----------------------------------------------------------------------------
// Send sensor data to Gateway (PGN 0xFF00 - Rate/Quantity)
//-----------------------------------------------------------------------------
void CANBus_SendSensorRateQty(uint8_t sensorId) {
	if (sensorId >= MaxProductCount) return;

	uint8_t data[8];

	// Byte 0: ModuleId | SensorId
	data[0] = (MDL.ID & 0x0F) | ((sensorId & 0x0F) << 4);

	// Bytes 1-3: Rate applied (0.001 UPM per bit, matches UDP format)
	uint32_t rateRaw = (uint32_t)(Sensor[sensorId].UPM * 1000.0);
	data[1] = rateRaw & 0xFF;
	data[2] = (rateRaw >> 8) & 0xFF;
	data[3] = (rateRaw >> 16) & 0xFF;

	// Bytes 4-6: Accumulated quantity (calculated from TotalPulses/MeterCal)
	// MeterCal = pulses per unit, so quantity = TotalPulses / MeterCal
	float quantity = 0;
	if (Sensor[sensorId].MeterCal > 0) {
		quantity = Sensor[sensorId].TotalPulses / Sensor[sensorId].MeterCal;
	}
	uint32_t qtyRaw = (uint32_t)(quantity * 10.0);  // 0.1 units per bit
	data[4] = qtyRaw & 0xFF;
	data[5] = (qtyRaw >> 8) & 0xFF;
	data[6] = (qtyRaw >> 16) & 0xFF;

	// Byte 7: Status (bit 0 = sensor connected, bit 1 = bin empty)
	data[7] = (SensorConnected[sensorId]) ? 0x01 : 0x00;
	if (BinEmpty[sensorId]) data[7] |= 0x02;

	CANBus_SendProprietaryB(0x00, data, 8);
}

//-----------------------------------------------------------------------------
// Send sensor PWM/Hz data to Gateway (PGN 0xFF01)
//-----------------------------------------------------------------------------
void CANBus_SendSensorPwmHz(uint8_t sensorId) {
	if (sensorId >= MaxProductCount) return;

	uint8_t data[8];

	// Byte 0: ModuleId | SensorId
	data[0] = (MDL.ID & 0x0F) | ((sensorId & 0x0F) << 4);

	// Bytes 1-2: PWM setting (float stored, send as signed int)
	int16_t pwm = (int16_t)Sensor[sensorId].PWM;
	data[1] = pwm & 0xFF;
	data[2] = (pwm >> 8) & 0xFF;

	// Bytes 3-4: Pulse Hz (0.1 Hz per bit)
	uint16_t hzRaw = (uint16_t)(Sensor[sensorId].Hz * 10.0);
	data[3] = hzRaw & 0xFF;
	data[4] = (hzRaw >> 8) & 0xFF;

	// Bytes 5-7: Reserved
	data[5] = 0;
	data[6] = 0;
	data[7] = 0;

	CANBus_SendProprietaryB(0x01, data, 8);
}

//-----------------------------------------------------------------------------
// Send module status to Gateway (PGN 0xFF02)
//-----------------------------------------------------------------------------
void CANBus_SendModuleStatus() {
	uint8_t data[8];

	// Byte 0: ModuleId | Status bits
	data[0] = (MDL.ID & 0x0F);
	if (WorkPinOn()) data[0] |= 0x10;  // Work switch
	if (Ethernet.linkStatus() == LinkON) data[0] |= 0x20;  // Ethernet connected
	if (GoodPins) data[0] |= 0x40;  // Good pin config

	// Config rejected (2 s window, then self-clears) - app maps to 32401 byte 10 bit 7
	if (ConfigRejected)
	{
		if (millis() - ConfigRejectedTime < ConfigRejectedReport)
		{
			data[0] |= 0x80;
		}
		else
		{
			ConfigRejected = false;
		}
	}

	// Byte 1: WiFi strength (N/A for Teensy - use 0)
	data[1] = 0;

	// Bytes 2-3: Pressure reading
	data[2] = PressureReading & 0xFF;
	data[3] = (PressureReading >> 8) & 0xFF;

	// Bytes 4-5: Wheel speed (0.1 km/h per bit)
	uint16_t wsRaw = (uint16_t)(WheelSpeed * 10.0);
	data[4] = wsRaw & 0xFF;
	data[5] = (wsRaw >> 8) & 0xFF;

	// Bytes 6-7: Wheel counts
	data[6] = WheelCounts & 0xFF;
	data[7] = (WheelCounts >> 8) & 0xFF;

	CANBus_SendProprietaryB(0x02, data, 8);
}

//-----------------------------------------------------------------------------
// Send module identification (PGN 0xFF08)
//-----------------------------------------------------------------------------
void CANBus_SendModuleIdent() {
	uint8_t data[8];

	// Byte 0: ModuleId | SensorCount. An unassigned board (ID above 15) reports module 15,
	// which apps before ID 25 ignore (they handle modules 0-7); byte 4 carries the full ID.
	uint8_t mod = (MDL.ID <= 15) ? MDL.ID : 0x0F;
	data[0] = mod | ((MDL.SensorCount & 0x0F) << 4);

	// Byte 1: Module type
	data[1] = InoType;

	// Bytes 2-3: Firmware version
	data[2] = InoID & 0xFF;
	data[3] = (InoID >> 8) & 0xFF;

	// Byte 4: full module ID (25 = unassigned). Byte 5: build flags, bit 0 = ISOBUS build
	// (as PGN 32403 [28]; firmware before InoID 20116 sends 0). Bytes 6-7: reserved
	data[4] = MDL.ID;
	data[5] = ISOBUS_ENABLED;
	data[6] = 0;
	data[7] = 0;

	CANBus_SendProprietaryB(0x08, data, 8);
}

//-----------------------------------------------------------------------------
// Send the identity report to RC: label frames 0xFF14/0xFF15/0xFF16, then 0xFF18,
// assembled as the 29-byte PGN 32403 when 0xFF18 arrives (type and firmware come
// from 0xFF08).
// 0xFF14-16: data[0] = ModID (low nibble; 15 while unassigned, as in 0xFF08), data[1..7] = 7 chars.
// 0xFF18:    data[0] = full module ID (25 = unassigned), data[1..6] = MAC, data[7] = 0.
// Returns true when 0xFF18 went out: the translator builds the 32403 only on that frame.
//-----------------------------------------------------------------------------
bool CANBus_SendBoardLabel() {
	uint8_t data[8];
	uint8_t label[16];
	uint8_t mod = (MDL.ID <= 15) ? MDL.ID : 0x0F;

	// stored label, 0-padded (empty when none stored)
	for (byte i = 0; i < 16; i++)
	{
		uint8_t c = (uint8_t)MDLboard.Text[i];
		label[i] = (c >= 32 && c < 127) ? c : 0;
	}

	data[0] = mod;
	memcpy(data + 1, label, 7);                  // chars 0-6
	CANBus_SendProprietaryB(0x14, data, 8);

	data[0] = mod;
	memcpy(data + 1, label + 7, 7);              // chars 7-13
	CANBus_SendProprietaryB(0x15, data, 8);

	data[0] = mod;
	data[1] = label[14];                         // char 14
	data[2] = label[15];                         // char 15
	data[3] = data[4] = data[5] = data[6] = data[7] = 0;
	CANBus_SendProprietaryB(0x16, data, 8);

	data[0] = MDL.ID;                            // full ID
	TeensyMAC(data + 1);                         // MAC, bytes 1-6
	data[7] = 0;
	return CANBus_SendProprietaryB(0x18, data, 8);
}

//-----------------------------------------------------------------------------
// Periodic CAN communication (call from main loop)
//-----------------------------------------------------------------------------
// Send: false while the app is heard only on UDP. Receiving and the address claim go on
// regardless, so the app is noticed the moment it starts using CAN.
void CANBus_Update(bool Send) {
	static uint32_t lastSensorSend = 0;
	static uint32_t lastStatusSend = 0;
#if !ISOBUS_ENABLED
	static uint32_t lastClaimCheck = 0;
#endif
	static uint32_t lastIdentSend = 0;
	static uint32_t lastBoardIdSend = 0;

	// Receive any pending messages (ISOBUS build: also runs the stack)
	CANBus_Receive();

#if ISOBUS_ENABLED
	SPEED_Update();
	TC_Update();
#if ISOBUS_VT
	VT_Update();
#endif
#endif

#if !ISOBUS_ENABLED
	// Address claiming - check every 5 seconds
	if (!ISOBUSid.addressClaimed || (millis() - lastClaimCheck > 5000))
	{
		lastClaimCheck = millis();
		if (!ISOBUSid.addressClaimed)
		{
			CANBus_SendAddressClaim();
		}
	}
#endif

	// An unassigned board (NewModuleID) can't be identified in the data frames: each packs
	// the module ID into 4 bits, so 25 would arrive as module 9. It sends only the
	// identification frame (0xFF08) and the identity report (0xFF14-16, 0xFF18), both of
	// which carry the full ID.
	bool Assigned = (MDL.ID <= 15);

	// Send sensor data at same rate as UDP (SendTime = 200ms)
	if (Send && Assigned && millis() - lastSensorSend >= SendTime) {
		lastSensorSend = millis();
		for (int i = 0; i < MDL.SensorCount; i++) {
			CANBus_SendSensorRateQty(i);
			CANBus_SendSensorPwmHz(i);
		}
	}

	// Send status at same rate as sensor data (SendTime = 200ms)
	if (Send && Assigned && millis() - lastStatusSend >= SendTime) {
		lastStatusSend = millis();
		CANBus_SendModuleStatus();
	}

	// Send module identification every 500ms
	if (Send && millis() - lastIdentSend >= 500) {
		lastIdentSend = millis();
		CANBus_SendModuleIdent();
	}

	// Send the identity report every 2 s, from the first update after boot that can send
	// (the address must be claimed); retried every SendTime until it goes out. Mirrors the
	// UDP PGN 32403 report. Unassigned boards send it too: 0xFF18 carries the full ID.
	static bool boardIdSent = false;
	if (Send && ((!boardIdSent && millis() - lastBoardIdSend >= SendTime) || millis() - lastBoardIdSend >= 2000)) {
		lastBoardIdSend = millis();
		boardIdSent = CANBus_SendBoardLabel() || boardIdSent;
	}
}


