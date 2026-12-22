// ISOBUS_TC.ino - Task Controller client (ISOBUS build only)
// From jaworeA's RC11-isobus. The module uploads a DDOP (one boom with its sections, a bin per
// rate sensor, rate and speed process data) to a TC: a tractor terminal or AOG-TaskController.
// While the TC commands, it switches the sections (setpoint condensed work state, DDI 290; the
// module reports the actual state, DDI 161) and sets each bin's rate, which becomes that
// sensor's TargetUPM from speed and active width.
//
// Bins: one per sensor the module has, up to MaxProductCount (TCmaxRates), each a bin element
// under the boom ("Rate 1" ... "Rate 6") with its own target and actual rate DDIs, so a TC can
// give each its own product (Group2_Step1_Channels_Design.md D3). All share the boom's sections.
//
// Control mode (Group3_Step2_Rate_Source_Design.md § 2, § 18): always Terminal, with the VT pages in
// ISOBUS_VT.ino (the TC-only ISOBUS build with RC app mode was dropped 2026-12-06). RC's rate and relay
// commands are always ignored (config, telemetry and firmware update still accepted; RC's calibration
// too, so calibration waits for the VT). The board drives its products itself, with or without a TC:
// master, auto / manual, Rx and the section switches from the VT, sections from the TC, each product's
// rate from the rate rule below. TC lost: sections cleared, master and the operator's choices kept.
//
// Rate rule (§ 3): TC rate while prescription control is on (DDI 158 = 1), else the
// operator's rate for the product (TCset.OperatorRate, per ha). 158 is reported 1 only when the TC
// asked for 1 and the operator hasn't turned VR off (TCset.VrOff, D2). The operator rate is also
// the bin's DDOP default rate.
//
// Rate units: the TC sends the rate in the ISO unit of its DDI (1 litres, 6 kg, 11 seeds per
// ha). Each product's type, unit, density, meter cal and control type are set on the VT (§ 21) and
// stored in TCsettings; the board works out how many metered units are one litre, kg or seed
// (TC_UnitsPerISO). Each bin declares its type's rate DDIs.
//
// Command authority (ISOBUS_Path_Forward.md "Command authority"):
// - RC's rate and relay commands (0xFF03/0xFF04, UDP 32500/32501) are always ignored; only 32500's
//   PID-log bit is taken, so the board can still be logged (Receive.ino, CANBus.ino).
// - The TC commands (TC_InCommand) from its first section or rate value command. Entering clears the
//   TC's state (targets, Rx, sections) but keeps the operator's master (TC_ClearTCState).
// - TC lost: the same clear, master kept; the board stays under the VT's control.
//   A TC that stops sending is noticed after the TC client's 6 s status timeout (AgIsoStack).
// Value commands are accepted as soon as the client is connected (AOG-TaskController sends
// its first section state about 2 s after the DDOP is activated, and only resends on change);
// the module's own reports wait 3 s (TC_ProcessDataReady).
// Config, telemetry and firmware update are never blocked.
//
// Changed from RC11-isobus:
// - no output is touched while the TC isn't commanding (RC11-isobus cleared them every loop,
//   which would stop RC's own control on a board with no terminal)
// - the TC's target rates are kept in RAM only (the TC sends them again); section geometry is
//   stored in EEPROM at TCsettingsAddr (RC11-isobus used 640, inside mainline's sensors 3-6)
// - run screen on the VT in ISOBUS_VT.ino (display only, Group3_Step1_VT_Run_Screen_Design.md);
//   no manual mode from the terminal yet

#if ISOBUS_ENABLED

const uint16_t TC_ELEMENT_BOOM = 1;
const uint16_t TC_ELEMENT_BIN_BASE = 20;	// after the sections (2-17): bin of sensor r = 20 + r
const uint16_t TC_OBJ_BOOM = 100;
const uint16_t TC_OBJ_BIN_BASE = 110;
const uint16_t TC_OBJ_SECTION_BASE = 200;
const uint16_t TC_OBJ_DPD_SETPOINT_WORK_STATE = 1000;
const uint16_t TC_OBJ_DPD_ACTUAL_WORK_STATE = 1001;
const uint16_t TC_OBJ_DPD_WORK_STATE = 1002;		// DDI 141 on the boom = master (Group3_Step2 design § 16 B2)
const uint16_t TC_OBJ_DPD_SECTION_CONTROL = 1003;	// DDI 160 on the boom = auto / manual sections (Board_Auto_Manual_Sections_Design.md B1)
const uint16_t TC_OBJ_DPD_ACTUAL_SPEED = 1004;
const uint16_t TC_OBJ_DPD_ACTUAL_WIDTH = 1005;		// DDI 67 on the boom: width of the sections on (RC_Isobus_Mode_Design.md § 12b)
const uint16_t TC_OBJ_DPD_SETPOINT_RATE_BASE = 1010;
const uint16_t TC_OBJ_DPD_ACTUAL_RATE_BASE = 1020;
const uint16_t TC_OBJ_DPD_TOTAL_BASE = 1030;
const uint16_t TC_OBJ_DPD_AREA_BASE = 1070;			// DDI 116 per bin, VT build (§ 12b)
const uint16_t TC_OBJ_DPD_BIN_WIDTH_BASE = 1080;		// DDI 67 per bin: the product's own width on (Board_Booms_P6_Design.md part B)
const uint16_t TC_OBJ_DVP_WIDTH = 3000;
const uint16_t TC_OBJ_DPT_MAX_WIDTH = 3010;			// DDI 70 on the boom: every section's width
const uint16_t TC_OBJ_DVP_RATE_BASE = 3020;			// per bin, VT build: the rate as the VT shows it (§ 12c), for RC
const uint16_t TC_OBJ_DPT_WIDTH_BASE = 3100;
const uint16_t TC_DDI_ACTUAL_WIDTH = 67;			// Actual Working Width, mm
const uint16_t TC_DDI_MAX_WIDTH = 70;				// Maximum Working Width, mm
const uint16_t TC_DDI_TOTAL_AREA = 116;				// Total Area, m2

const uint8_t TCmaxSections = 16;
const uint8_t TCmaxRates = MaxProductCount;	// bins: one per sensor, up to 6
const int TCsettingsAddr = 1024;		// after the sensors (253 + 6 x 124 = 997); nothing after it
const uint16_t TCsettingsID = 0x5454;	// change when TCsettings changes shape (0x5453: no bypass prime, loaded, Sections
										// (Prime_Isobus_Design.md § 12); 0x5452: no prime, loaded, prime fields as
										// defaults (Prime_Isobus_Design.md); 0x5451: no relay types, loaded, relays as
										// defaults (ISOBUS_Relay_Types_Design.md); 0x5450: no pressure, loaded, pressure
										// fields as defaults (VT_Pressure_Design.md); 0x544F: no fan limits, loaded, limits off
										// (Fan_Monitor_Design.md); 0x544E: no product enable / note tone,
										// loaded, those fields as defaults); (0x5444: one rate; 0x5445: no meter cal;
										// 0x5446: no control type; 0x5447: 2 bins, no operator rate / VR / mode;
										// 0x5448: with the control mode byte, removed in § 18; 0x5449: no calibration;
										// 0x544A: no name / units / density / minimum, § 21; 0x544B: meter unit + rate type,
										// replaced by RC's quantity unit + density on / off; 0x544C: section widths in cm,
										// same shape, loaded with the widths x 10 (§ 27 M2); 0x544D: no rate alarm, loads as
										// defaults, no migration (§ 28))
const uint16_t TCsettingsID_CM = 0x544C;
const uint16_t TCsettingsID_NoEnable = 0x544E;
const uint16_t TCsettingsID_NoFan = 0x544F;
const uint16_t TCsettingsID_NoPress = 0x5450;
const uint16_t TCsettingsID_NoRelay = 0x5451;
const uint16_t TCsettingsID_NoPrime = 0x5452;	// Prime_Isobus_Design.md T1: loaded, the prime fields as defaults
const uint16_t TCsettingsID_NoBypass = 0x5453;	// Prime_Isobus_Design.md § 12 B1: loaded, prime through Sections
const float TC_PrimeBypassMaxEndKmh = 2.0f;		// § 12: a bypass prime ends at the lower of the end speed and this
// prime settings' limits (Prime_Isobus_Design.md § 3; RC's Props limits, the speed as the calibration speed)
const uint8_t TC_PrimeMinPct = 1;		// 0 % would prime nothing (user 2026-12-13: refused at entry)
const uint8_t TC_PrimeMaxPct = 100;
const uint16_t TC_PrimeMaxTimeS = 300;
const float TC_PrimeMinEndKmh = 0.3f;
const float TC_PrimeMaxEndKmh = 5.0f;
// relay types (ISOBUS_Relay_Types_Design.md § 3): RC's RelayTypes values (Props.cs), the ones the board offers
// P5 F1 (relay plan R4): the app's form, RC's RelayTypes codes. "Section" is now Output n (RelaySection = n - 1)
const uint8_t TC_RLY_SECTION = 0;		// Output: its output on
const uint8_t TC_RLY_SLAVE = 1;			// Slave: any output on
const uint8_t TC_RLY_MASTER = 2;		// master on
const uint8_t TC_RLY_POWER = 3;			// always
const uint8_t TC_RLY_INV_SECTION = 4;	// Output + Invert: its output off
const uint8_t TC_RLY_NONE = 11;			// never
const uint8_t TC_RLY_INV_MASTER = 12;	// Master + Invert: master off
const uint8_t TC_RLY_BYPASS = 13;		// Slave + Invert: no output on
const uint8_t TC_RLY_MAIN = 14;			// Main Valve (RC's FlowMaster): master on, and in auto moving or priming
const uint8_t TC_RLY_INV_MAIN = 15;		// Main Valve + Invert
const uint8_t TC_RELAYS = 16;
// pressure (VT_Pressure_Design.md § 3.1): the unit setting, the internal unit is kPa
const uint8_t TC_PRESS_AUTO = 0;
const uint8_t TC_PRESS_PSI = 1;
const uint8_t TC_PRESS_KPA = 2;
const uint8_t TC_PRESS_BAR = 3;
const uint8_t TC_PRESS_UNITS = 4;
const float TC_MaxPressKpa = 100000.0f;	// any calibration point or the max (1000 bar)
const float TC_MaxPressRaw = 65535.0f;
const uint8_t TC_PRESS_ALARM_NONE = 0;
const uint8_t TC_PRESS_ALARM_HIGH = 1;		// the gate is relieving
const uint8_t TC_PRESS_ALARM_LATCHED = 2;	// latched until master off
bool TC_PressSilenced = false;				// the bar pressed: silent until the next trip or the latch
uint8_t TC_PressAlarmLast = TC_PRESS_ALARM_NONE;
const uint16_t TC_MaxFanRPM = 20000;
const uint16_t TC_MaxSectionWidthMm = 20000;
const uint16_t TC_DefaultSectionWidthMm = 500;
const uint8_t TCnoControlType = 255;	// TCsettings.ControlType not set by RC yet
const float TC_MaxOperatorRate = 1.0e7f;	// per ha (seeds per ha reach millions)

// product settings on the VT (§ 21): RC's quantity units (clsProduct.UnitTable order, no Other) with their
// ISO rate DDI (1 volume, 6 mass, 11 count per area) and litres, kg or seeds in one unit; the minimum flow mode
const uint8_t TC_NameLength = 12;
const uint8_t TC_QTY_IMP_GAL = 0;
const uint8_t TC_QTY_US_GAL = 1;
const uint8_t TC_QTY_LITRE = 2;
const uint8_t TC_QTY_LB = 3;
const uint8_t TC_QTY_KG = 4;
const uint8_t TC_QTY_TONNE = 5;
const uint8_t TC_QTY_SEED = 6;
const uint8_t TC_QTY_KSEED = 7;				// 1000 seeds
const uint8_t TC_QTY_COUNT = 8;
const uint16_t TC_QtyDDI[TC_QTY_COUNT] = { 1, 1, 1, 6, 6, 6, 11, 11 };
const float TC_QtyFactor[TC_QTY_COUNT] = { 4.54609f, 3.785411784f, 1.0f, 0.45359237f, 1.0f, 1000.0f, 1.0f, 1000.0f };
// the product's unit setting (TCset.QuantityUnit, VT build, Units_Plan.md § 9): a unit above, or Auto of a type, which
// follows the Units setting (TC_ShownUnit). Amounts are stored in litres, kg or seeds whatever is shown.
const uint8_t TC_QTY_AUTO_VOLUME = 8;
const uint8_t TC_QTY_AUTO_MASS = 9;
const uint8_t TC_QTY_AUTO_COUNT = 10;
const uint8_t TC_QTY_SETTINGS = 11;
const float TC_MaxMeterCal = 1000000.0f;	// pulses per litre, kg or seed (stored metric: per kg can pass RC's 16700)
const uint8_t TC_MIN_OFF = 0;
const uint8_t TC_MIN_FIXED = 1;				// MinValue = per minute in litres, kg or seeds (VT build), scaled by active / full width
const uint8_t TC_MIN_SPEED = 2;				// MinValue = km/h: the flow at that speed and the active width
const uint8_t TC_MIN_MODES = 3;
const float TC_MaxMinValue = 100000.0f;
const float TC_MaxDensity = 10000.0f;		// quantity units per meter unit

// Prescription control (DDI 158 / 287 / 288) and the default rate per bin (Group2_Step3_Prescription_State_Design.md,
// Group3_Step2_Rate_Source_Design.md § 3). 0: build without them (Group 2 step 3 test 10, legacy implement: the TC's rate
// always applies while it commands).
#define TC_RX_DDIS 1

// Task totals (ISO 11783-10 § 6.8.3.1, AOG-TC #192): 1 = a resetting implement, the default. Each bin's Total is
// settable and starts at 0 when the TC's task totals active bit turns on; a value the TC sets (the field's stored total
// on a resume) is continued from. 0 = the Total is the count since start-up, not settable, never reset by the TC.
#define TC_TASK_TOTALS 1
const uint16_t DDI_RX_STATE = 158;			// Prescription Control State: 0 off, 1 on, 2 error, 3 not installed
const uint16_t DDI_RX_SOURCE = 287;			// Setpoint Prescription Mode: 1 TC rate, 2 default rate ...
const uint16_t DDI_RX_MODE = 288;			// Actual Prescription Mode: 1 TC rate, 2 manual entry ...
const uint16_t TC_OBJ_DPD_RX_STATE_BASE = 1040;
const uint16_t TC_OBJ_DPD_RX_SOURCE_BASE = 1050;
const uint16_t TC_OBJ_DPD_RX_MODE_BASE = 1060;
const uint16_t TC_OBJ_DPT_DEFAULT_BASE = 3200;
uint8_t TC_Rx[TCmaxRates];					// 158 as reported per bin: TC asked for 1 and VR not off; 0 at boot and when the TC is lost
bool TC_RxRequest[TCmaxRates];				// the TC's last 158 command was 1
bool TC_RxHandBack[TCmaxRates];			// the TC's last 158 command was 0: it hands the rate back (Rx off at the rate source);
											// normal under ISO, a short note on the VT (Rx_HandBack_vs_OffMap_Design.md § 7.4)
int32_t TC_RxSource[TCmaxRates];			// 287 as the TC set it (only labels the setpoint: it is applied whatever 287 says, § 6)
const int32_t TC_RX_SOURCE_DEFAULT = 2;		// 287 = 2: Prescription Default, the TC's setpoint is our default rate (the VT says so)
bool TC_RateIgnoredLogged[TCmaxRates];
bool TC_DefaultOn = true;					// serial d (bench tool): the default rate (process data, § 7.3) in the DDOP
bool TC_NameChanged = false;				// product name changed (the bin's designator): DDOP re-upload once master is off
bool TC_UnitsChanged = false;				// a product's shown rate unit changed (its DVP, § 12c): DDOP re-upload once master is off

// ---- bench tools (Group 2 step 3 tests), serial r / x / n / d ----
bool TC_RefuseNext[TCmaxRates];				// serial r<bin>: answer the next 158 = 1 with 0
bool TC_NotInstalled[TCmaxRates];			// serial n<bin>: 158 = 3 (not installed), reported and answered, until n<bin>
											// again. Not cleared when the TC is lost, so it holds across a TC restart
uint8_t TC_IgnoreCount[TCmaxRates];			// serial x<bin> [n]: ignore the next n 158 commands completely
uint32_t TC_IgnoreRequestUntil[TCmaxRates];	// ...and no answer to 158 requests until then (millis), so the TC's
											// confirm request 1 s after an ignored command gets none. A window, not a one-shot:
											// the stack also polls this callback every loop for an on-change subscription
const uint32_t TC_IgnoreRequestMs = 1500;
// ---- end bench tools ----

struct TCsettings
{
	uint16_t Identifier = TCsettingsID;
	uint8_t SectionCount = 8;
	uint16_t SectionWidthMm[TCmaxSections] = { 500,500,500,500,500,500,500,500,500,500,500,500,500,500,500,500 };	// § 27 M1 (was cm)
	uint16_t RateDDI[TCmaxRates] = { 1, 1, 1, 1, 1, 1 };	// per sensor, setpoint rate DDI: 1 volume, 6 mass, 11 count per area (from the VT's unit)
	float UnitsPerISO[TCmaxRates] = { 0.0f };		// per sensor, metered units per litre, kg or seed (TC_UnitsPerISO); 0 = not set
	float MeterCal[TCmaxRates] = { 0.0f };			// per sensor, pulses per metered unit (set on the VT); 0 = not set
	uint8_t ControlType[TCmaxRates] = { TCnoControlType, TCnoControlType, TCnoControlType,
		TCnoControlType, TCnoControlType, TCnoControlType };	// per sensor, control type (set on the VT): 0 valve ... 5 timed combo
	float OperatorRate[TCmaxRates] = { 0.0f };		// per sensor, the operator's rate per ha; 0 = nothing applies until set
	uint8_t VrOff[TCmaxRates] = { 0 };				// per sensor, 1 = the operator turned VR off (158 stays 0)
	uint8_t CalPWM[TCmaxRates] = { 0 };				// per sensor, calibration step 1's PWM (motor), 0 for a valve (§ 20)
	uint8_t CalLocked[TCmaxRates] = { 0 };			// per sensor, 1 = step 1 done: a run is the catch test (step 2)
	float CalSpeedKmh = 8.0f;						// calibration test speed (step 1's target), km/h
	// product settings set on the VT (Group3_Step2 design § 21; RC's 32502 is ignored)
	char Name[TCmaxRates][TC_NameLength + 1] = {};	// empty = "Product N"
	uint8_t QuantityUnit[TCmaxRates] = { TC_QTY_AUTO_VOLUME, TC_QTY_AUTO_VOLUME, TC_QTY_AUTO_VOLUME,
		TC_QTY_AUTO_VOLUME, TC_QTY_AUTO_VOLUME, TC_QTY_AUTO_VOLUME };	// the unit setting: a unit (0-7) or Auto of a type (8-10), Units_Plan.md § 9
	uint8_t DensityOn[TCmaxRates] = { 0 };			// RC's density: the meter counts another unit, Density kg per litre (VT build, stored metric)
	float Density[TCmaxRates] = { 0.0f };			// quantity units per meter unit; 0 = not set
	uint8_t MinMode[TCmaxRates] = { TC_MIN_SPEED, TC_MIN_SPEED, TC_MIN_SPEED,
		TC_MIN_SPEED, TC_MIN_SPEED, TC_MIN_SPEED };	// minimum flow: off, fixed UPM or by speed (RC's default for a new product)
	float MinValue[TCmaxRates] = { 0.0f };			// UPM (fixed) or km/h (by speed); 0 = no minimum
	// rate alarm (Group3_Step2 design § 28): on by default, the only rate alarm in RC ISOBUS mode
	uint8_t AlarmOn[TCmaxRates] = { 1, 1, 1, 1, 1, 1 };
	uint8_t AlarmBand[TCmaxRates] = { 20, 20, 20, 20, 20, 20 };	// ± % of the target, 0-60
	// Rx_HandBack_vs_OffMap_Design.md § 7.3 / 7.4 (0x544F): a product disabled on the VT (stays in the DDOP, refuses 158,
	// ignores TC setpoints, applies nothing); the short notes' tone, one setting for all products
	uint8_t ProductOff[TCmaxRates] = { 0 };			// 0 = enabled (the default, also from 0x544E)
	uint8_t NoteTone = 1;							// 1 = one short tone with a note, two with a refusal (VT_Refused); 0 = none
	// Fan_Monitor_Design.md (0x5450): a fan's alarm limits, rpm; 0 = that limit off
	uint16_t FanLowRPM[TCmaxRates] = { 0 };
	uint16_t FanHighRPM[TCmaxRates] = { 0 };
	// VT_Pressure_Design.md (0x5451): calibration as RC's (two points raw -> kPa, a zero reading), the gate's max, the unit
	float PressRaw1 = 0.0f;
	float PressKpa1 = 0.0f;
	float PressRaw2 = 0.0f;
	float PressKpa2 = 0.0f;
	float PressZero = 0.0f;			// raw reading below which the pressure is 0
	float PressMaxKpa = 0.0f;		// gate threshold, 0 = gate off
	uint8_t PressUnit = TC_PRESS_AUTO;
	// ISOBUS_Relay_Types_Design.md (0x5452): each relay's type (TC_RLY_*) and its section (0-based, Section and
	// Invert_Section only; as RC's clsRelay.SectionID). Defaults: all Section, relay n = section n (the board before)
	uint8_t RelayType[TC_RELAYS] = { 0 };
	uint8_t RelaySection[TC_RELAYS] = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };
	// Prime_Isobus_Design.md (0x5453): set on the VT's Prime page only (D1), one set for every bin (D2)
	uint8_t PrimeRatePct = 100;			// % of the rate at the prime speed (RC's PrimeRatePct)
	uint8_t PrimeEndOnMove = 0;			// 1 = prime ends once moving (RC's PrimeEndOnMovement)
	uint8_t PrimeShowButton = 1;		// 1 = the Prime button shows on the run and product pages (§ 4a)
	uint16_t PrimeTimeS = 20;			// on time, s (RC's PrimeTime); with end on movement, counted while below the end speed
	float PrimeSpeedKmh = 8.0f;			// stand-in speed while stopped (RC: the sim speed)
	float PrimeEndSpeedKmh = 0.8f;		// moving from this speed (RC's PrimeEndSpeed)
	// § 12 (0x5454): 1 = prime through the Bypass relay, sections shut, the flow back to the tank; needs end on movement
	uint8_t PrimeBypass = 0;
};

TCsettings TCset;

// the sections actually driven (ISOBUS_Relay_Types_Design.md § 4.2): set by CheckRelays (Relays.ino), 0 on comm loss.
// The relay outputs (NewLo / NewHi) also carry master, bypass ... relays, so section reports and checks use these.
uint8_t TC_DrivenLo = 0;
uint8_t TC_DrivenHi = 0;

bool TC_RelayTypeValid(uint8_t Type)
{
	bool Result = (Type == TC_RLY_SECTION || Type == TC_RLY_SLAVE || Type == TC_RLY_MASTER || Type == TC_RLY_POWER
		|| Type == TC_RLY_INV_SECTION || Type == TC_RLY_NONE || Type == TC_RLY_INV_MASTER || Type == TC_RLY_BYPASS
		|| Type == TC_RLY_MAIN || Type == TC_RLY_INV_MAIN);
	return Result;
}

// as RC's Renumber (clsRelays.Renumber): from relay Start, every Output relay (with or without Invert) gets the next
// output in relay order, starting at relay Start's own; one past output 16 becomes None. Works on the page's staged
// copies.
void TC_RenumberRelays(uint8_t* Types, uint8_t* Sections, uint8_t Start)
{
	if (Start < TC_RELAYS)
	{
		uint8_t Current = (Sections[Start] < TCmaxSections) ? Sections[Start] : 0;
		for (uint8_t i = Start; i < TC_RELAYS; i++)
		{
			if (Types[i] == TC_RLY_SECTION || Types[i] == TC_RLY_INV_SECTION)
			{
				if (Current < TCmaxSections) Sections[i] = Current++;
				else Types[i] = TC_RLY_NONE;
			}
		}
	}
}

// the product is enabled on the VT (Rx_HandBack_vs_OffMap_Design.md § 7.3): disabled reports 158 = 3 (not installed), ignores TC setpoints and
// applies nothing. Written out (not one line) so Visual Micro makes its prototype.
bool TC_ProductOn(uint8_t r)
{
	bool Result = false;
	if (r < TCmaxRates) Result = (TCset.ProductOff[r] == 0);
	return Result;
}

float TC_TargetRate[TCmaxRates];		// from the TC, litres, kg or seeds per ha; RAM only
bool TC_UnitsWarned[TCmaxRates];		// "units not set" printed once
byte TC_SectionLo = 0;					// Terminal mode: the TC's sections, driven while master is on
byte TC_SectionHi = 0;
// Terminal mode, the operator's section switches (Group3_Step2 design § 17, batch 15b), RAM only: back to
// all on + auto at power-up and on a mode change, kept through a TC loss or join (Q2)
uint16_t TC_KeyOff = 0;				// bit k - 1 = run screen key k switched off (P5 C1; was one per section). RAM only
bool TC_AutoSections = true;			// true = auto: the TC's sections; false = manual: every section switched on
										// (DDI 160, Board_Auto_Manual_Sections_Design.md); the last change wins, VT key or TC
uint8_t TC_AutoSecByTC = 0;				// the TC changed it: 1 to auto, 2 to manual, until the VT shows it (V2); 0 = none
bool TC_LinkChanged = false;			// a switch or Auto Sec changed: the master message goes at once
int16_t TC_ManualPWM[TCmaxRates];		// Terminal mode, manual: the operator's PWM (-255 to 255), driven only
										// while master and a section are on (Group3_Step2 design § 14 G7)
// rate alarm (Group3_Step2 design § 28), RAM only
const uint8_t TC_ALARM_NONE = 0;
const uint8_t TC_ALARM_LOW = 1;
const uint8_t TC_ALARM_HIGH = 2;
const uint8_t TC_MaxAlarmBand = 60;		// %
const float TC_AlarmMinKmh = 1.0f;		// Q1
const uint32_t TC_AlarmDelayMs = 5000;	// out of band this long in a row (RC's 5 s)
uint8_t TC_AlarmOut[TCmaxRates];		// out of band now (kind), timing toward the alarm
uint32_t TC_AlarmSince[TCmaxRates];		// millis() it went out of band (as TC_AlarmOut)
uint8_t TC_AlarmKind[TCmaxRates];		// the alarm raised: none, low or high
bool TC_AlarmSilenced[TCmaxRates];		// the bar pressed: silent until back in band
uint32_t TC_AlarmLast = 0;


std::shared_ptr<isobus::TaskControllerClient> ISOBUStc;
std::shared_ptr<isobus::PartneredControlFunction> ISOBUStcPartner;	// the TC (also addressed by the master message)
bool TC_InCommand = false;			// command authority: true = TC, false = RC
bool TC_DDOPNeedsReupload = false;
uint32_t TC_ReuploadAt = 0;		// when the board last started a DDOP re-upload: the VT's No TC warning counts from it (§ 21.15 F7)
std::vector<std::uint8_t> TC_DDOPBinary;	// the re-uploaded DDOP (F8): AgIsoStack keeps a pointer to it
uint32_t TC_LastReport = 0;
uint32_t TC_ProcessDataReadyAt = 0;
bool TC_WasConnected = false;
uint8_t TC_LastState = 255;
uint8_t TC_LastReportedActualLo = 0xFF;
uint8_t TC_LastReportedActualHi = 0xFF;
uint32_t TC_LastActualSectionReport = 0;

// ---- master to AOG-TaskController (Group3_Step2_Rate_Source_Design.md § 16, batch 15a) ----
// In Terminal mode the board sends its master to AOG-TC in a Proprietary A message; AOG-TC turns
// AOG's auto button on / off with PGN 234, as RC does. Sent only while AOG-TC's hello has come from
// the board's TC within 5 s: Proprietary A content is each maker's own, and code 1407 (Open-Agriculture)
// is shared by other open-source TCs, so an OEM or other TC gets nothing.
// Bytes: 0-1 'R' 'C', 2 version (high nibble) + type (low nibble).
//   type 1, board -> TC: 3 flags (bit 0 master on, bit 1 section control auto, bit 2 Terminal mode),
//     4-7 section switches, 2 bits each (0 auto, 1 off, 2 on), section s at byte 4 + s / 4, bits 2 (s % 4)
//   type 2, AOG-TC -> board (hello): 3 AOG-TC major version, 4 minor
const uint32_t TC_PGN_PROPRIETARY_A = 0xEF00;
const uint16_t TC_OPEN_AG_CODE = 1407;
const uint8_t TC_PA_VERSION = 1;
const uint8_t TC_PA_MASTER = 1;
const uint8_t TC_PA_HELLO = 2;
const uint32_t TC_HelloValidMs = 5000;
const uint32_t TC_MasterSendMs = 1000;
uint32_t TC_HelloAt = 0;			// millis() of the last hello from the board's TC, 0 = never
uint16_t TC_HelloVersion = 0;
uint32_t TC_MasterSentAt = 0;		// millis() of the last master message sent, 0 = never
bool TC_MasterSentOn = false;
bool TC_LastMasterOn = false;

// ---- calibration on the board (Group3_Step2_Rate_Source_Design.md § 20), Terminal mode ----
// RC's two steps (clsCalibrate.cs). Step 1 (not locked): auto at the test target (base rate x full width x
// test speed), locks when within 10 % for 4 one-second checks: CalPWM = the motor's PWM, 0 for a valve (it
// holds). Step 2 (locked, the catch test): manual at CalPWM, pulses counted; new meter cal = pulses /
// (measured amount x UnitsPerISO), so the cal stays in RC's metered units. Several products at once (§ 20.6):
// Start runs every selected product in its own step; one finishing step 1 stops alone. During a run all
// sections are forced on, master is on inside the board only (the TC and AOG see work state 0), the products
// not running are held at 0. A run stops on stop, the overview left, the VT lost, or after 5 minutes.
const float TC_CalMinSpeed = 0.5f;			// km/h
const float TC_CalMaxSpeed = 40.0f;
const float TC_CalMaxMeasured = 100000.0f;	// L, kg or seeds
const uint32_t TC_CalMaxRunMs = 300000;		// 5 minutes (Q3)
const uint8_t TC_CAL_EVENT_NONE = 0;
const uint8_t TC_CAL_EVENT_LOCKED = 1;		// step 1 found the PWM, run stopped
const uint8_t TC_CAL_EVENT_TIMEOUT = 2;		// 5 minutes, run stopped
bool TC_CalActive = false;					// the calibration overview is open (master refused)
int8_t TC_CalBin = -1;						// the product on the product calibration page, -1 = none
bool TC_CalRunning = false;					// a run: any product running
uint32_t TC_CalStartMs = 0;
uint32_t TC_CalLastCheck = 0;
uint8_t TC_CalEvent = TC_CAL_EVENT_NONE;	// for the VT's footer message, cleared when read
uint8_t TC_CalEventBin = 0;					// the product a LOCKED event is for
// per product (§ 20.6)
bool TC_CalSelected[TCmaxRates];			// selected for the run (RC's power button)
bool TC_CalRunP[TCmaxRates];				// running
bool TC_CalStep2P[TCmaxRates];				// its run is the catch test
uint32_t TC_CalStartPulsesP[TCmaxRates];
uint32_t TC_CalPulsesP[TCmaxRates];			// since its Start (kept after it stops, for the new cal)
uint8_t TC_CalSetCountP[TCmaxRates];		// step 1: one-second checks within 10 %
float TC_CalMeasuredP[TCmaxRates];			// its catch, L, kg or seeds
bool TC_CalAutoWasP[TCmaxRates];			// its auto before the run

void TC_LoadSettings()
{
	TCsettings Stored;
	EEPROM.get(TCsettingsAddr, Stored);
	bool fromCm = (Stored.Identifier == TCsettingsID_CM);	// § 27 M2: the cm record, same shape: kept, widths x 10
	bool fromNoEnable = (Stored.Identifier == TCsettingsID_NoEnable);	// the same record without the fields at its end
	bool fromNoFan = (Stored.Identifier == TCsettingsID_NoFan) || fromNoEnable;	// ...without the fan limits
	bool fromNoPress = (Stored.Identifier == TCsettingsID_NoPress) || fromNoFan || fromCm;	// ...without the pressure fields
	bool fromNoRelay = (Stored.Identifier == TCsettingsID_NoRelay) || fromNoPress;	// ...without the relay types
	bool fromNoPrime = (Stored.Identifier == TCsettingsID_NoPrime) || fromNoRelay;	// ...without the prime fields
	bool fromNoBypass = (Stored.Identifier == TCsettingsID_NoBypass) || fromNoPrime;	// ...without the bypass prime
	if ((Stored.Identifier == TCsettingsID || fromCm || fromNoEnable || fromNoFan || fromNoPress || fromNoRelay || fromNoPrime || fromNoBypass) && Stored.SectionCount >= 1 && Stored.SectionCount <= TCmaxSections)
	{
		TCset = Stored;
		if (fromNoBypass)
		{
			// Prime_Isobus_Design.md § 12 B1: the settings are kept, prime through the sections as before
			TCsettings Defaults;
			TCset.PrimeBypass = Defaults.PrimeBypass;
		}
		if (fromNoPrime)
		{
			// Prime_Isobus_Design.md T1: the settings are kept, prime starts with the defaults
			TCsettings Defaults;
			TCset.PrimeRatePct = Defaults.PrimeRatePct;
			TCset.PrimeEndOnMove = Defaults.PrimeEndOnMove;
			TCset.PrimeShowButton = Defaults.PrimeShowButton;
			TCset.PrimeTimeS = Defaults.PrimeTimeS;
			TCset.PrimeSpeedKmh = Defaults.PrimeSpeedKmh;
			TCset.PrimeEndSpeedKmh = Defaults.PrimeEndSpeedKmh;
		}
		if (fromNoRelay)
		{
			// ISOBUS_Relay_Types_Design.md § 4.1: the settings are kept, the relays start as before (relay n = section n)
			TCsettings Defaults;
			memcpy(TCset.RelayType, Defaults.RelayType, sizeof(TCset.RelayType));
			memcpy(TCset.RelaySection, Defaults.RelaySection, sizeof(TCset.RelaySection));
		}
		if (fromNoPress)
		{
			// VT_Pressure_Design.md D2: the settings are kept, the pressure fields start as defaults (gate off)
			TCsettings Defaults;
			TCset.PressRaw1 = Defaults.PressRaw1;
			TCset.PressKpa1 = Defaults.PressKpa1;
			TCset.PressRaw2 = Defaults.PressRaw2;
			TCset.PressKpa2 = Defaults.PressKpa2;
			TCset.PressZero = Defaults.PressZero;
			TCset.PressMaxKpa = Defaults.PressMaxKpa;
			TCset.PressUnit = Defaults.PressUnit;
		}
		if (fromNoEnable)
		{
			// Rx_HandBack_vs_OffMap_Design.md § 7.3 / 7.8: every product enabled, notes as the default
			TCsettings Defaults;
			memcpy(TCset.ProductOff, Defaults.ProductOff, sizeof(TCset.ProductOff));
			TCset.NoteTone = Defaults.NoteTone;
		}
		if (fromNoFan || fromCm)
		{
			// Fan_Monitor_Design.md: limits off
			TCsettings Defaults;
			memcpy(TCset.FanLowRPM, Defaults.FanLowRPM, sizeof(TCset.FanLowRPM));
			memcpy(TCset.FanHighRPM, Defaults.FanHighRPM, sizeof(TCset.FanHighRPM));
		}
		if (fromCm)
		{
			for (uint8_t s = 0; s < TCmaxSections; s++)
			{
				uint32_t mm = static_cast<uint32_t>(TCset.SectionWidthMm[s]) * 10;
				TCset.SectionWidthMm[s] = (mm > TC_MaxSectionWidthMm) ? TC_DefaultSectionWidthMm : static_cast<uint16_t>(mm);
			}
		}
	}
	else
	{
		fromCm = false;
		TCset = TCsettings();	// defaults, not written until settings are saved
	}
	if (TCset.NoteTone > 1) TCset.NoteTone = 1;
	for (uint8_t s = 0; s < TCmaxSections; s++)
	{
		if (TCset.SectionWidthMm[s] < 1 || TCset.SectionWidthMm[s] > TC_MaxSectionWidthMm) TCset.SectionWidthMm[s] = TC_DefaultSectionWidthMm;
	}
	for (uint8_t r = 0; r < TCmaxRates; r++)
	{
		if (!TC_IsRateDDI(TCset.RateDDI[r])) TCset.RateDDI[r] = 1;
		if (!(TCset.UnitsPerISO[r] > 0.0f && TCset.UnitsPerISO[r] < 1.0e7f)) TCset.UnitsPerISO[r] = 0.0f;	// also catches NaN
		if (!(TCset.MeterCal[r] > 0.0f && TCset.MeterCal[r] < TC_MaxMeterCal)) TCset.MeterCal[r] = 0.0f;
		if (TCset.MeterCal[r] > 0.0f) Sensor[r].MeterCal = TCset.MeterCal[r];	// no 32500 comes for an ISOBUS product
		if (TCset.ControlType[r] > TimedCombo_ct) TCset.ControlType[r] = TCnoControlType;
		if (TCset.ControlType[r] != TCnoControlType) Sensor[r].ControlType = TCset.ControlType[r];
		if (!(TCset.OperatorRate[r] >= 0.0f && TCset.OperatorRate[r] <= TC_MaxOperatorRate)) TCset.OperatorRate[r] = 0.0f;
		if (TCset.VrOff[r] > 1) TCset.VrOff[r] = 0;
		if (TCset.ProductOff[r] > 1) TCset.ProductOff[r] = 0;
		if (TCset.FanLowRPM[r] > TC_MaxFanRPM) TCset.FanLowRPM[r] = 0;
		if (TCset.FanHighRPM[r] > TC_MaxFanRPM) TCset.FanHighRPM[r] = 0;
		if (TCset.CalLocked[r] > 1) TCset.CalLocked[r] = 0;
		TCset.Name[r][TC_NameLength] = 0;
		if (TCset.QuantityUnit[r] >= TC_QTY_SETTINGS) TCset.QuantityUnit[r] = TC_QTY_LITRE;
		if (TCset.DensityOn[r] > 1) TCset.DensityOn[r] = 0;
		if (!(TCset.Density[r] > 0.0f && TCset.Density[r] <= TC_MaxDensity)) TCset.Density[r] = 0.0f;	// also NaN
		if (TCset.MinMode[r] >= TC_MIN_MODES) TCset.MinMode[r] = TC_MIN_SPEED;
		if (!(TCset.MinValue[r] >= 0.0f && TCset.MinValue[r] <= TC_MaxMinValue)) TCset.MinValue[r] = 0.0f;
		TCset.RateDDI[r] = TC_SettingDDI(TCset.QuantityUnit[r]);	// the VT build works them out from the VT's settings (§ 21 P3)
		if (TCset.RateDDI[r] != 6) TCset.DensityOn[r] = 0;	// density: mass units only (§ 21.10)
		TCset.UnitsPerISO[r] = TC_UnitsPerISO(r);
		// a fan stays a fan: monitor only, not a bin (Fan_Monitor_Design.md)
		TC_TargetRate[r] = 0.0f;
		TC_UnitsWarned[r] = false;
		TC_Rx[r] = 0;
		TC_RxRequest[r] = false;
		TC_RxHandBack[r] = false;
		TC_RxSource[r] = 0;
		TC_RateIgnoredLogged[r] = false;
		TC_RefuseNext[r] = false;
		TC_IgnoreCount[r] = 0;
		TC_IgnoreRequestUntil[r] = 0;
	}
	if (!(TCset.CalSpeedKmh >= TC_CalMinSpeed && TCset.CalSpeedKmh <= TC_CalMaxSpeed)) TCset.CalSpeedKmh = 8.0f;	// also NaN
	// Prime_Isobus_Design.md T1: out of range (also NaN) -> the default
	if (TCset.PrimeRatePct < TC_PrimeMinPct || TCset.PrimeRatePct > TC_PrimeMaxPct) TCset.PrimeRatePct = 100;
	if (TCset.PrimeEndOnMove > 1) TCset.PrimeEndOnMove = 0;
	if (TCset.PrimeShowButton > 1) TCset.PrimeShowButton = 1;
	if (TCset.PrimeTimeS > TC_PrimeMaxTimeS) TCset.PrimeTimeS = 20;
	if (!(TCset.PrimeSpeedKmh >= TC_CalMinSpeed && TCset.PrimeSpeedKmh <= TC_CalMaxSpeed)) TCset.PrimeSpeedKmh = 8.0f;
	if (!(TCset.PrimeEndSpeedKmh >= TC_PrimeMinEndKmh && TCset.PrimeEndSpeedKmh <= TC_PrimeMaxEndKmh)) TCset.PrimeEndSpeedKmh = 0.8f;
	if (TCset.PrimeBypass > 1) TCset.PrimeBypass = 0;
	if (TCset.PrimeBypass == 1) TCset.PrimeEndOnMove = 1;	// § 12: a bypass prime always ends on movement
	// VT_Pressure_Design.md: out of range (also NaN) -> 0
	if (!(TCset.PressRaw1 >= 0.0f && TCset.PressRaw1 <= TC_MaxPressRaw)) TCset.PressRaw1 = 0.0f;
	if (!(TCset.PressRaw2 >= 0.0f && TCset.PressRaw2 <= TC_MaxPressRaw)) TCset.PressRaw2 = 0.0f;
	if (!(TCset.PressZero >= 0.0f && TCset.PressZero <= TC_MaxPressRaw)) TCset.PressZero = 0.0f;
	if (!(TCset.PressKpa1 >= 0.0f && TCset.PressKpa1 <= TC_MaxPressKpa)) TCset.PressKpa1 = 0.0f;
	if (!(TCset.PressKpa2 >= 0.0f && TCset.PressKpa2 <= TC_MaxPressKpa)) TCset.PressKpa2 = 0.0f;
	if (!(TCset.PressMaxKpa >= 0.0f && TCset.PressMaxKpa <= TC_MaxPressKpa)) TCset.PressMaxKpa = 0.0f;
	if (TCset.PressUnit >= TC_PRESS_UNITS) TCset.PressUnit = TC_PRESS_AUTO;
	for (uint8_t i = 0; i < TC_RELAYS; i++)
	{
		if (!TC_RelayTypeValid(TCset.RelayType[i])) TCset.RelayType[i] = TC_RLY_SECTION;
		if (TCset.RelaySection[i] >= TCmaxSections) TCset.RelaySection[i] = i;
	}
	TC_ApplyPressureMax();	// § 3.3: the board's own threshold (LoadData ran first)
	if (fromCm)
	{
		TC_SaveSettings();		// written once as the mm record
		Serial.println(F("TC: settings record moved to section widths in mm"));
	}
}

// the implement's work state for the TC (DDI 141) and AOG (master message): master, but not a calibration run,
// which turns master on inside the board only (§ 20 C10), and not priming (Prime_Isobus_Design.md § 10: AOG-TC
// warned "turn on section Auto" when sections worked with AOG asking none)
extern bool TC_PrimeOn;
bool TC_WorkStateOn()
{
	return MasterOn && !TC_CalRunning && !TC_PrimeOn;
}

// the sections reported to the TC as actually on (DDI 161, and the width, DDI 67): the driven ones, none while
// priming (§ 10). The relays, the rates and the VT keep the driven ones.
uint8_t TC_ReportedLo()
{
	return TC_PrimeOn ? 0 : TC_DrivenLo;
}

uint8_t TC_ReportedHi()
{
	return TC_PrimeOn ? 0 : TC_DrivenHi;
}

// Prime_Isobus_Design.md § 12 B3: a bypass prime is running (sections shut, the flow back to the tank through the
// Bypass relay). The setting can't change while priming (TC_SetPrime refuses).
bool TC_PrimeBypassing()
{
	return TC_PrimeOn && TCset.PrimeBypass == 1;
}

// § 12 B2: a relay is Slave + Invert (the machine's bypass, "Bypass")
bool TC_MachineBypass()
{
	bool Result = false;
	for (uint8_t i = 0; i < TC_RELAYS; i++)
	{
		if (TCset.RelayType[i] == TC_RLY_BYPASS)
		{
			Result = true;
			break;
		}
	}
	return Result;
}

// the bins: the module's sensors, at most TCmaxRates
uint8_t TC_RateCount()
{
	return (MDL.SensorCount < TCmaxRates) ? MDL.SensorCount : TCmaxRates;
}

// a sensor is a fan: monitor only, not a bin in the DDOP (Fan_Monitor_Design.md)
bool TC_IsFan(uint8_t r)
{
	bool Result = false;
	if (r < TCmaxRates) Result = (Sensor[r].ControlType == Fan_ct);
	return Result;
}

// a sensor has a bin in the DDOP: every sensor but a fan; a fan leaves a gap, the other bins keep their numbers
bool TC_IsBin(uint8_t r)
{
	return r < TC_RateCount() && !TC_IsFan(r);
}

// the bin (sensor) of an element number, -1 when it isn't a bin
int8_t TC_RateIndex(std::uint16_t elementNumber)
{
	int8_t Result = -1;
	if (elementNumber >= TC_ELEMENT_BIN_BASE && elementNumber < TC_ELEMENT_BIN_BASE + TC_RateCount()
		&& TC_IsBin(static_cast<uint8_t>(elementNumber - TC_ELEMENT_BIN_BASE)))
	{
		Result = static_cast<int8_t>(elementNumber - TC_ELEMENT_BIN_BASE);
	}
	return Result;
}

// the setpoint rate DDIs a product can use: 1 volume, 6 mass, 11 count per area
bool TC_IsRateDDI(uint16_t DDI)
{
	return DDI == 1 || DDI == 6 || DDI == 11;
}

// the matching actual rate DDI: 2, 7 or 12
uint16_t TC_ActualRateDDI(uint8_t r)
{
	return TCset.RateDDI[r] + 1;
}

// the rate DDI's raw value <-> litres, kg or seeds per ha
// DDI 1: 0.01 mm3/m2 per bit (1 L/ha = 10000), DDI 6: 1 mg/m2 (1 kg/ha = 100), DDI 11: 0.001 /m2 (1 seed/ha = 0.1)
float TC_ValueToPerHa(uint8_t r, std::int32_t value)
{
	float Result = 0.0f;
	if (value > 0)
	{
		if (TCset.RateDDI[r] == 6) Result = value * 0.01f;
		else if (TCset.RateDDI[r] == 11) Result = value * 10.0f;
		else Result = value * 0.0001f;
	}
	return Result;
}

std::int32_t TC_PerHaToValue(uint8_t r, float perHa)
{
	float Raw;
	if (TCset.RateDDI[r] == 6) Raw = perHa * 100.0f;
	else if (TCset.RateDDI[r] == 11) Raw = perHa * 0.1f;
	else Raw = perHa * 10000.0f;
	if (Raw < 0.0f) Raw = 0.0f;
	if (Raw > 2.0e9f) Raw = 2.0e9f;
	return static_cast<std::int32_t>(Raw + 0.5f);
}

// the bin's application total DDI (bench stand-in, Group2_Step2_Recording_Design.md E5):
// 351 mL for volume, 352 g for mass, 82 count
uint16_t TC_TotalDDI(uint8_t r)
{
	uint16_t Result = static_cast<uint16_t>(isobus::DataDescriptionIndex::ApplicationTotalVolume_ml);
	if (TCset.RateDDI[r] == 6) Result = static_cast<uint16_t>(isobus::DataDescriptionIndex::ApplicationTotalMassGram_g);
	else if (TCset.RateDDI[r] == 11) Result = static_cast<uint16_t>(isobus::DataDescriptionIndex::ApplicationTotalCount);
	return Result;
}

// the pulses metered that weren't applied and went back to the tank, kept out of the total and the tank: bypass
// primes (Prime_Isobus_Design.md § 12.5) and calibration runs (Outstanding_Items A5 5a, user 2026-12-13: the catch
// goes back in the tank). RAM only: starts at 0 with TotalPulses; counted by TC_TankUpdate
uint32_t TC_NotAppliedPulses[TCmaxRates];
extern uint32_t TC_TankLastPulses[TCmaxRates];
extern bool TC_TankSeeded[TCmaxRates];

// bin r's flow isn't applied now: a bypass prime, or its calibration run
bool TC_NotApplying(uint8_t r)
{
	return TC_PrimeBypassing() || (r < TCmaxRates && TC_CalRunP[r]);
}

// what the sensor has metered since the module started (as PGN 32400's quantity) in the total's unit:
// RC units / units per litre, kg or seed, x 1000 for mL and g; 0 until RC has sent the units. Bypass primes and
// calibration runs are left out (RC and AOG-TC count this total); during one, the total stays as at its start (the
// pulses up to the last tank update, all of the left-out ones counted by then)
std::int32_t TC_TotalValue(uint8_t r)
{
	float Result = 0.0f;
	if (r < TC_RateCount() && Sensor[r].MeterCal > 0 && TCset.UnitsPerISO[r] > 0.0f)
	{
		uint32_t pulses = (TC_NotApplying(r) && TC_TankSeeded[r]) ? TC_TankLastPulses[r] : Sensor[r].TotalPulses;
		pulses = (pulses > TC_NotAppliedPulses[r]) ? pulses - TC_NotAppliedPulses[r] : 0;
		Result = (pulses / Sensor[r].MeterCal) / TCset.UnitsPerISO[r];
		if (TCset.RateDDI[r] != 11) Result *= 1000.0f;
	}
	if (Result > 2.0e9f) Result = 2.0e9f;
	return static_cast<std::int32_t>(Result + 0.5f);
}

#if TC_TASK_TOTALS
// the task's total = the value it started from (0, or what the TC set) + what was counted since (TC_TotalValue at the
// start = the base)
std::int32_t TC_TaskTotalBase[TCmaxRates];
std::int32_t TC_TaskTotalStart[TCmaxRates];
bool TC_TaskWasActive = false;

// start bin r's task total from Value now
void TC_StartTaskTotal(uint8_t r, std::int32_t Value)
{
	TC_TaskTotalBase[r] = TC_TotalValue(r);
	TC_TaskTotalStart[r] = Value;
}

// the task totals active bit turned on (a task started or resumed, or the TC connected with one running): every total
// starts at 0; the TC sets the stored ones back if it has any
void TC_UpdateTaskTotals()
{
	bool Active = ISOBUStc->get_is_task_active();
	if (Active && !TC_TaskWasActive)
	{
		for (uint8_t r = 0; r < TC_RateCount(); r++)
		{
			if (TC_IsBin(r))
			{
				TC_StartTaskTotal(r, 0);
				ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BIN_BASE + r, TC_TotalDDI(r));
			}
		}
		Serial.println(F("TC: task started, totals 0"));
	}
	TC_TaskWasActive = Active;
}
#endif

// bin r's Total as reported to the TC
std::int32_t TC_ReportedTotal(uint8_t r)
{
	std::int32_t Result = TC_TotalValue(r);
#if TC_TASK_TOTALS
	if (r < TCmaxRates)
	{
		if (Result < TC_TaskTotalBase[r]) TC_TaskTotalBase[r] = Result;		// the count was reset: carry on from the task's value
		Result = TC_TaskTotalStart[r] + (Result - TC_TaskTotalBase[r]);
	}
#endif
	return Result;
}

const __FlashStringHelper* TC_RateUnit(uint8_t r)
{
	if (TCset.RateDDI[r] == 6) return F(" kg/ha");
	if (TCset.RateDDI[r] == 11) return F(" seeds/ha");
	return F(" L/ha");
}

// the sensor's meter cal (pulses per metered unit), set on the VT (product settings, calibration). RC's 32500 is
// ignored, so this is the only place the measured rate and total get it from.
void TC_SetMeterCal(uint8_t SensorID, float Cal)
{
	if (SensorID < TCmaxRates && Cal > 0.0f && Cal < TC_MaxMeterCal)
	{
		uint8_t r = SensorID;
		Sensor[r].MeterCal = Cal;
		if (Cal != TCset.MeterCal[r])
		{
			TCset.MeterCal[r] = Cal;
			Serial.print(F("TC: meter cal sensor "));
			Serial.print(r);
			Serial.print(F(", "));
			Serial.println(Cal, 3);
			TC_SaveSettings();
		}
	}
}

// the sensor's control type, set on the VT (product settings). RC's 32500 is ignored, so without this the
// sensor runs whatever PID type it booted with (0, valve).
void TC_SetControlType(uint8_t SensorID, uint8_t Type)
{
	if (SensorID < TCmaxRates && Type <= TimedCombo_ct)
	{
		uint8_t r = SensorID;
		Sensor[r].ControlType = Type;
		if (Type == Fan_ct) AutoOn[r] = true;	// a fan is always auto (no manual PWM; monitor only)
		if (Type != TCset.ControlType[r])
		{
			TCset.ControlType[r] = Type;
			Serial.print(F("TC: control type sensor "));
			Serial.print(r);
			Serial.print(F(", "));
			Serial.println(Type);
			TC_SaveSettings();
		}
	}
}

void TC_SaveSettings()
{
	TCset.Identifier = TCsettingsID;
	EEPROM.put(TCsettingsAddr, TCset);
}

// ---- tank (Group3_Step2 design § 23, batch 2b) ----
// A record of its own after TCsettings (1024, ~315 bytes), so TCsettings keeps its shape and nothing is erased.
// Amounts in litres, kg or seeds (stored metric from the units record 0x5456, Units_Plan.md § 9), area in ha.
const int TC_TankAddr = 1536;
const uint16_t TC_TankID = 0x5441;
const float TC_MaxTank = 1.0e9f;			// litres, kg or seeds (a seed tank holds tens of millions)
const uint32_t TC_TankSaveMs = 60000;		// at most once a minute while counting (EEPROM wear)
struct TCtank
{
	uint16_t Identifier = TC_TankID;
	float Size[TCmaxRates] = { 0.0f };		// 0 = not set
	float Left[TCmaxRates] = { 0.0f };
	float Applied[TCmaxRates] = { 0.0f };	// since the last reset; calibration runs don't count (Q5 a)
	float AreaHa[TCmaxRates] = { 0.0f };
	uint8_t ShowLeft = 1;					// product page Tank button: 1 tank left, 0 applied (global, as RC)
	uint8_t ShowAreaLeft = 1;				// Area button: 1 area left, 0 area applied
};
TCtank TCtk;
static_assert(TCsettingsAddr + sizeof(TCsettings) <= TC_TankAddr, "TCsettings would overlap the tank record");
static_assert(TC_TankAddr + sizeof(TCtank) <= 4284, "tank record past the Teensy 4.1 EEPROM");
uint32_t TC_TankLastPulses[TCmaxRates];
bool TC_TankSeeded[TCmaxRates];
uint32_t TC_TankLastUpdate = 0;
uint32_t TC_TankLastSave = 0;
bool TC_TankDirty = false;					// counted since the last save
bool TC_TankMasterWas = false;

bool TC_TankValid(float v)
{
	return (v >= 0.0f && v <= TC_MaxTank);	// also false for NaN
}

void TC_LoadTank()
{
	TCtank Stored;
	EEPROM.get(TC_TankAddr, Stored);
	if (Stored.Identifier == TC_TankID) TCtk = Stored;
	else TCtk = TCtank();		// zeros: tank empty, size not set
	for (uint8_t r = 0; r < TCmaxRates; r++)
	{
		if (!TC_TankValid(TCtk.Size[r])) TCtk.Size[r] = 0.0f;
		if (!TC_TankValid(TCtk.Left[r])) TCtk.Left[r] = 0.0f;
		if (!(TCtk.Applied[r] >= 0.0f && TCtk.Applied[r] < 1.0e9f)) TCtk.Applied[r] = 0.0f;
		if (!(TCtk.AreaHa[r] >= 0.0f && TCtk.AreaHa[r] < 1.0e7f)) TCtk.AreaHa[r] = 0.0f;
		TC_TankSeeded[r] = false;
	}
	if (TCtk.ShowLeft > 1) TCtk.ShowLeft = 1;
	if (TCtk.ShowAreaLeft > 1) TCtk.ShowAreaLeft = 1;
}

void TC_SaveTank()
{
	TCtk.Identifier = TC_TankID;
	EEPROM.put(TC_TankAddr, TCtk);
	TC_TankLastSave = millis();
	TC_TankDirty = false;
}

// ---- display units on the VT (Group3_Step2 design § 26 N1) ----
// Terminal = the VT's Language Command (area, distance units); Metric / Imperial = the operator's override on the
// Setup page, for a terminal that can't set units. Display only: everything stored and sent to the TC stays metric /
// ISO. A record of its own after the tank record, so TCsettings and the tank keep their shape.
const int TC_UnitsAddr = 1664;
const uint16_t TC_UnitsID = 0x5456;			// 0x5456: amounts stored metric (Units_Plan.md § 9); 0x5455 before
const uint8_t TC_UNITS_TERMINAL = 0;
const uint8_t TC_UNITS_METRIC = 1;
const uint8_t TC_UNITS_IMPERIAL = 2;
const uint8_t TC_UNITS_MODES = 3;
struct TCunits
{
	uint16_t Identifier = TC_UnitsID;
	uint8_t Mode = TC_UNITS_TERMINAL;
};
TCunits TCun;
static_assert(TC_TankAddr + sizeof(TCtank) <= TC_UnitsAddr, "tank record would overlap the units record");
static_assert(TC_UnitsAddr + sizeof(TCunits) <= 4284, "units record past the Teensy 4.1 EEPROM");

void TC_LoadUnits()
{
	TCunits Stored;
	EEPROM.get(TC_UnitsAddr, Stored);
	bool Migrate = (Stored.Identifier != TC_UnitsID);
	if ((Stored.Identifier == TC_UnitsID || Stored.Identifier == 0x5455) && Stored.Mode < TC_UNITS_MODES) TCun = Stored;
	else TCun = TCunits();		// Terminal
	if (Migrate)
	{
		// first boot with metric storage (or a blank record): settings and tank to litres, kg or seeds, once
		TC_MigrateToMetric();
		TCun.Identifier = TC_UnitsID;
		EEPROM.put(TC_UnitsAddr, TCun);
	}
}

// ---- product rows (IsoBus\Board_Product_Rows_Design.md § 3, edit list A) ----
// Each product a row over the board's sections, as RC's Outputs page: a cell per section with an output (1-16) and a
// key (0 = none, 1-16); cells with one output are a group, on or off together. Per product a product key, a product
// output (its own main valve, 0 = none) and Sections hold. A record of its own after the units record: no record (every
// board before) = the default, cell s = output s + 1 and key s + 1, which is the board as it was.
const int TC_RowsAddr = 1792;
const uint16_t TC_RowsID = 0x5257;
const uint8_t TC_MaxOutput = 16;			// the board's relays: an output no relay uses does nothing
const uint8_t TC_MaxKey = 16;				// the run screen's keys
struct TCrow
{
	uint8_t Output[TCmaxSections];			// 1-16
	uint8_t Key[TCmaxSections];				// 0 = none, 1-16
	uint8_t ProductKey;						// 0 = none, 1-16
	uint8_t ProductOutput;					// 0 = none, 1-16
	uint8_t Hold;							// 1 = Sections hold
};
struct TCrows
{
	uint16_t Identifier = TC_RowsID;
	TCrow Row[TCmaxRates];
};
TCrows TCrw;
TCrow TC_RowsEdit[TCmaxRates];				// the Output page's staged rows: loaded when it opens, Save keeps them
static_assert(TC_RowsAddr >= TC_UnitsAddr + static_cast<int>(sizeof(TCunits)), "rows record would overlap the units record");
static_assert(TC_RowsAddr + sizeof(TCrows) <= 4284, "rows record past the Teensy 4.1 EEPROM");
bool TC_OutputHeld[TC_MaxOutput + 1];		// Sections hold: each output's cell state just before its products stopped

// No function takes or returns a TCrow: the Arduino builder puts its function prototypes above the struct. They work
// on the stored rows (TCrw) or the page's staged ones (TC_RowsEdit), by product.

// staged row p back to the default (design 3.1): cell s = output s + 1, key s + 1; no product key or product output;
// no hold
void TC_DefaultEditRow(uint8_t p)
{
	if (p < TCmaxRates)
	{
		for (uint8_t s = 0; s < TCmaxSections; s++)
		{
			TC_RowsEdit[p].Output[s] = s + 1;
			TC_RowsEdit[p].Key[s] = s + 1;
		}
		TC_RowsEdit[p].ProductKey = 0;
		TC_RowsEdit[p].ProductOutput = 0;
		TC_RowsEdit[p].Hold = 0;
	}
}

// stored row p checked value by value against staged row p's source: out of range = that value's default. Used on
// loading (the source = the EEPROM record) and on Save (the source = the staged row)
void TC_StoreCheckedRow(uint8_t p, const uint8_t* Output, const uint8_t* Key, uint8_t ProductKey, uint8_t ProductOutput, uint8_t Hold)
{
	if (p < TCmaxRates)
	{
		for (uint8_t s = 0; s < TCmaxSections; s++)
		{
			TCrw.Row[p].Output[s] = (Output[s] >= 1 && Output[s] <= TC_MaxOutput) ? Output[s] : s + 1;
			TCrw.Row[p].Key[s] = (Key[s] <= TC_MaxKey) ? Key[s] : s + 1;
		}
		TCrw.Row[p].ProductKey = (ProductKey <= TC_MaxKey) ? ProductKey : 0;
		TCrw.Row[p].ProductOutput = (ProductOutput <= TC_MaxOutput) ? ProductOutput : 0;
		TCrw.Row[p].Hold = (Hold <= 1) ? Hold : 0;
	}
}

void TC_LoadRows()
{
	TCrows Stored;
	EEPROM.get(TC_RowsAddr, Stored);
	bool Valid = (Stored.Identifier == TC_RowsID);
	for (uint8_t p = 0; p < TCmaxRates; p++)
	{
		if (!Valid)
		{
			TC_DefaultEditRow(p);		// no record (every board before): the default
			Stored.Row[p] = TC_RowsEdit[p];
		}
		TC_StoreCheckedRow(p, Stored.Row[p].Output, Stored.Row[p].Key, Stored.Row[p].ProductKey, Stored.Row[p].ProductOutput, Stored.Row[p].Hold);
		TC_RowsEdit[p] = TCrw.Row[p];
	}
	TCrw.Identifier = TC_RowsID;
}

// the Output page opens: the staged rows from the stored ones
void TC_LoadRowsEdit()
{
	for (uint8_t p = 0; p < TCmaxRates; p++) TC_RowsEdit[p] = TCrw.Row[p];
}

void TC_SaveRows()
{
	TCrw.Identifier = TC_RowsID;
	EEPROM.put(TC_RowsAddr, TCrw);
}

// key k on: 0 (none) always on, else not switched off on the VT (key k = bit k - 1)
bool TC_KeyOn(uint8_t k)
{
	bool Result = true;
	if (k >= 1 && k <= TC_MaxKey) Result = !bitRead(TC_KeyOff, k - 1);
	return Result;
}

// ---- product offsets (IsoBus\Board_Booms_P6_Design.md part D) ----
// How far each product is behind the front-most one, mm; 0 = follows the TC's sections directly (the default, every
// board before). The board records the sections and switches against the distance travelled forward; a product with an
// offset uses them as they were that far back, so every product starts and stops at the same ground (RC's clsOffsets).
const int TC_OffsetsAddr = 2048;
const uint16_t TC_OffsetsID = 0x4F46;
const uint16_t TC_MaxOffsetMm = 30000;
struct TCoffsets
{
	uint16_t Identifier = TC_OffsetsID;
	uint16_t OffsetMm[TCmaxRates] = { 0 };
};
TCoffsets TCof;
static_assert(TC_OffsetsAddr >= TC_RowsAddr + static_cast<int>(sizeof(TCrows)), "offsets record would overlap the rows record");
static_assert(TC_OffsetsAddr + sizeof(TCoffsets) <= 4284, "offsets record past the Teensy 4.1 EEPROM");

struct TCdelayEntry
{
	double At;				// distance, m, where this state began
	uint16_t Sections;		// the sections on (master, TC or manual, switches)
	uint16_t KeyOff;		// the switches off, as TC_KeyOff
};
const uint8_t TC_DelayMax = 64;					// changes kept; full = the oldest is dropped
const double TC_DelayBeforeM = 1000.0;			// a restarted record's first state counts this far back
TCdelayEntry TC_DelayRecord[TC_DelayMax];		// a ring: TC_DelayFirst = the oldest
uint8_t TC_DelayFirst = 0;
uint8_t TC_DelayCount = 0;
double TC_DelayDistance = 0.0;					// m forward since power-up
uint32_t TC_DelayLast = 0;
bool TC_DelayHalted = true;						// master went off, or was off, while stopped: every product off until master on
bool TC_DelayLive = true;						// no delay now: halted, or no speed to measure the distance with
uint16_t TC_DelaySections[TCmaxRates];			// each product's state now, from the record
uint16_t TC_DelayKeyOff[TCmaxRates];

void TC_LoadOffsets()
{
	TCoffsets Stored;
	EEPROM.get(TC_OffsetsAddr, Stored);
	bool Valid = (Stored.Identifier == TC_OffsetsID);
	for (uint8_t p = 0; p < TCmaxRates; p++)
	{
		TCof.OffsetMm[p] = (Valid && Stored.OffsetMm[p] <= TC_MaxOffsetMm) ? Stored.OffsetMm[p] : 0;
	}
	TCof.Identifier = TC_OffsetsID;
}

// the record starts again with this state, as if it had always been so
void TC_RestartDelay(uint16_t Sections)
{
	TC_DelayFirst = 0;
	TC_DelayCount = 1;
	TC_DelayRecord[0].At = TC_DelayDistance - TC_DelayBeforeM;
	TC_DelayRecord[0].Sections = Sections;
	TC_DelayRecord[0].KeyOff = TC_KeyOff;
	for (uint8_t p = 0; p < TCmaxRates; p++)
	{
		TC_DelaySections[p] = Sections;
		TC_DelayKeyOff[p] = TC_KeyOff;
	}
}

// product p follows the record now. At once instead (as RC): prime, a calibration run, master off while stopped, no speed
bool TC_Delayed(uint8_t p)
{
	return p < TCmaxRates && TCof.OffsetMm[p] > 0 && !TC_DelayLive && !TC_PrimeOn && !TC_CalRunning;
}

// the sections on as product p sees them
uint16_t TC_SectionsFor(uint8_t p)
{
	uint16_t Result = static_cast<uint16_t>(RelayLo | (static_cast<uint16_t>(RelayHi) << 8));
	if (TC_Delayed(p)) Result = TC_DelaySections[p];
	return Result;
}

// key k as product p sees it: 0 (none) always on
bool TC_KeyOnFor(uint8_t p, uint8_t k)
{
	bool Result = TC_KeyOn(k);
	if (TC_Delayed(p) && k >= 1 && k <= TC_MaxKey) Result = !bitRead(TC_DelayKeyOff[p], k - 1);
	return Result;
}

// product p follows sections: a bin of the module, not a fan, enabled on the VT
bool TC_RowUsed(uint8_t p)
{
	return p < TC_RateCount() && !TC_IsFan(p) && TC_ProductOn(p);
}

// product p's cell on section s is on: the section on (master, TC or manual, the section bits), its key and the
// product key on (design 3.2)
bool TC_CellOn(uint8_t p, uint8_t s)
{
	bool Result = false;
	if (TC_RowUsed(p) && s < TCset.SectionCount && s < TCmaxSections)
	{
		bool SectionOn = bitRead(TC_SectionsFor(p), s);		// as it was its offset ago (P6 D)
		Result = SectionOn && TC_KeyOnFor(p, TCrw.Row[p].Key[s]) && TC_KeyOnFor(p, TCrw.Row[p].ProductKey);
	}
	return Result;
}

// any of product p's cells on
bool TC_ProductCellsOn(uint8_t p)
{
	bool Result = false;
	for (uint8_t s = 0; s < TCset.SectionCount && s < TCmaxSections && !Result; s++) Result = TC_CellOn(p, s);
	return Result;
}

// master as product p sees it: on, or off while p still runs its offset out to where master went off
bool TC_ProductMaster(uint8_t p)
{
	return MasterOn || (TC_Delayed(p) && TC_ProductCellsOn(p));
}

// master on, or a product still running its offset out
bool TC_AnyMaster()
{
	bool Result = MasterOn;
	for (uint8_t p = 0; p < TCmaxRates && !Result; p++) Result = TC_ProductMaster(p);
	return Result;
}

// product p's group with output Out is on: one of its cells is on (a group is on or off as a whole)
bool TC_GroupOn(uint8_t p, uint8_t Out)
{
	bool Result = false;
	for (uint8_t s = 0; s < TCset.SectionCount && s < TCmaxSections && !Result; s++)
	{
		if (TCrw.Row[p].Output[s] == Out) Result = TC_CellOn(p, s);
	}
	return Result;
}

// product p's width, m: its groups on, each group whole (design 3.3). AllCells: every cell (calibration)
float TC_ProductWidthM(uint8_t p, bool AllCells)
{
	float Result = 0.0f;
	if (TC_RowUsed(p))
	{
		for (uint8_t s = 0; s < TCset.SectionCount && s < TCmaxSections; s++)
		{
			if (AllCells || TC_GroupOn(p, TCrw.Row[p].Output[s])) Result += TCset.SectionWidthMm[s] * 0.001f;
		}
	}
	return Result;
}

// section s may come on: an enabled product's cell there has its key and product key on (as RC's SectionAllowed;
// design 3.4). No product: none
bool TC_SectionAllowed(uint8_t s)
{
	bool Result = false;
	for (uint8_t p = 0; p < TCmaxRates && !Result && s < TCmaxSections; p++)
	{
		if (TC_RowUsed(p)) Result = TC_KeyOn(TCrw.Row[p].Key[s]) && TC_KeyOn(TCrw.Row[p].ProductKey);
	}
	return Result;
}

// the sections that may come on, as bits (TC_SectionAllowed over the section count)
uint16_t TC_AllowedSections()
{
	uint16_t Result = 0;
	for (uint8_t s = 0; s < TCset.SectionCount && s < TCmaxSections; s++)
	{
		if (TC_SectionAllowed(s)) Result |= static_cast<uint16_t>(1U << s);
	}
	return Result;
}

// the run screen's keys (design 5.2): 1 to the highest key a product that follows sections uses (cells or product
// key); the default rows give the section count
uint8_t TC_KeyCount()
{
	uint8_t Result = 0;
	for (uint8_t p = 0; p < TCmaxRates; p++)
	{
		if (TC_RowUsed(p))
		{
			if (TCrw.Row[p].ProductKey > Result) Result = TCrw.Row[p].ProductKey;
			for (uint8_t s = 0; s < TCset.SectionCount && s < TCmaxSections; s++)
			{
				if (TCrw.Row[p].Key[s] > Result) Result = TCrw.Row[p].Key[s];
			}
		}
	}
	return Result;
}

// key index i (0-based) switched on
bool TC_KeySwitchOn(uint8_t i)
{
	return (i < TC_MaxKey) && !bitRead(TC_KeyOff, i);
}

// something key k (1-16) switches is on (design 5.3, green): a cell with key k on, or a product with product key k
// applying
bool TC_KeyAnyOn(uint8_t k)
{
	bool Result = false;
	for (uint8_t p = 0; p < TCmaxRates && !Result; p++)
	{
		if (TC_RowUsed(p))
		{
			if (TCrw.Row[p].ProductKey == k) Result = TC_ProductApplying(p);
			for (uint8_t s = 0; s < TCset.SectionCount && s < TCmaxSections && !Result; s++)
			{
				if (TCrw.Row[p].Key[s] == k) Result = TC_CellOn(p, s);
			}
		}
	}
	return Result;
}

// keys past the key count are cleared (a key that comes back starts on)
void TC_TrimKeys()
{
	uint8_t Count = TC_KeyCount();
	if (Count < 16) TC_KeyOff &= static_cast<uint16_t>((1U << Count) - 1);
}

// Sections hold can act for product p with product output ProductOutput: a product output, or a control type the
// module stops by itself (not a standard valve), as RC's clsOutputs.HoldAllowed
bool TC_HoldAllowed(uint8_t p, uint8_t ProductOutput)
{
	return ProductOutput > 0 || (p < TCmaxRates && Sensor[p].ControlType != StandardValve_ct);
}

// product p is applying (RC's Applying): master on, a cell on, a rate (or manual), and with auto sections moving or
// priming
float TC_EffectiveRate(uint8_t r);
bool TC_ProductApplying(uint8_t p)
{
	bool Result = false;
	if (TC_RowUsed(p) && TC_ProductMaster(p))
	{
		bool Moving = !TC_AutoSections || SPEED_GetKmh() > 0.1f || TC_PrimeOn;
		bool RateOn = TC_EffectiveRate(p) > 0.0f || !AutoOn[p];
		Result = Moving && RateOn && TC_ProductCellsOn(p);
	}
	return Result;
}

// output Out (1-16) is on (RC's clsOutputs.OutputOn): a product output while its product applies; a cell output
// while one of its cells is on; Sections hold keeps the cell state from before the products stopped while every
// product on it holds. Off during a bypass prime (sections shut).
bool TC_OutputOn(uint8_t Out)
{
	bool Result = false;
	if (Out >= 1 && Out <= TC_MaxOutput && !TC_PrimeBypassing())
	{
		bool ProductPart = false;
		bool CellPart = false;
		bool AnyCells = false;
		bool AllHold = true;
		for (uint8_t p = 0; p < TCmaxRates; p++)
		{
			if (TC_RowUsed(p))
			{
				const TCrow& Row = TCrw.Row[p];
				bool Uses = false;
				for (uint8_t s = 0; s < TCset.SectionCount && s < TCmaxSections && !Uses; s++) Uses = (Row.Output[s] == Out);
				bool Applying = (Uses || Row.ProductOutput == Out) && TC_ProductApplying(p);
				if (Row.ProductOutput == Out && Applying) ProductPart = true;
				if (Uses)
				{
					AnyCells = true;
					if (!(Row.Hold == 1 && TC_HoldAllowed(p, Row.ProductOutput) && !Applying)) AllHold = false;
					if (!CellPart && (TC_EffectiveRate(p) > 0.0f || !AutoOn[p])) CellPart = TC_GroupOn(p, Out);
				}
			}
		}
		if (AnyCells)
		{
			if (AllHold) CellPart = TC_OutputHeld[Out];
			else TC_OutputHeld[Out] = CellPart;
		}
		Result = ProductPart || CellPart;
	}
	return Result;
}

// output Out (1-16) during a calibration run: used by a calibrating product (a cell within the count, or its product
// output), whatever the switches say (as every section was on)
bool TC_CalOutputOn(uint8_t Out)
{
	bool Result = false;
	for (uint8_t p = 0; p < TCmaxRates && !Result; p++)
	{
		if (TC_CalRunP[p] && TC_RowUsed(p))
		{
			const TCrow& Row = TCrw.Row[p];
			Result = (Row.ProductOutput == Out);
			for (uint8_t s = 0; s < TCset.SectionCount && s < TCmaxSections && !Result; s++) Result = (Row.Output[s] == Out);
		}
	}
	return Result;
}

// P5 G1: product p has a bypass (RC's clsOutputs.HasBypass): the machine's (Slave + Invert), or an Output + Invert relay
// on its product output
bool TC_HasBypass(uint8_t p)
{
	bool Result = TC_MachineBypass();
	if (!Result && p < TCmaxRates)
	{
		uint8_t Out = TCrw.Row[p].ProductOutput;
		for (uint8_t i = 0; i < TC_RELAYS && !Result && Out >= 1 && Out <= TC_MaxOutput; i++)
		{
			Result = (TCset.RelayType[i] == TC_RLY_INV_SECTION && TCset.RelaySection[i] == Out - 1);
		}
	}
	return Result;
}

// § 12 B4, P5 G2: a bypass prime can run: an enabled product that follows sections has a bypass (RC's AnyBypass)
bool TC_HasBypassRelay()
{
	bool Result = false;
	for (uint8_t p = 0; p < TCmaxRates && !Result; p++)
	{
		if (TC_RowUsed(p)) Result = TC_HasBypass(p);
	}
	return Result;
}

// P5 G2: product p primes through a bypass now (a bypass prime runs and p has a bypass); the others wait at 0
bool TC_BypassPriming(uint8_t p)
{
	return TC_PrimeBypassing() && TC_HasBypass(p);
}

// P5 F2 (relay plan R4, design 3.5): each relay from its type and the outputs (TC_OutputOn: the Output page's rows, the
// app's rules). Live false = comm loss: master off, no output on (the inverted relays on, as RC's set). Called from
// CheckRelays (Relays.ino).
void TC_RelayOutputs(bool Live, uint8_t& Lo, uint8_t& Hi)
{
	uint32_t Outs = 0;			// bit n = output n on
	bool Master = Live && TC_AnyMaster();		// a product still running its offset out needs its valves (P6 D)
	if (Live)
	{
		for (uint8_t n = 1; n <= TC_MaxOutput; n++)
		{
			bool On = TC_CalRunning ? TC_CalOutputOn(n) : TC_OutputOn(n);
			if (On) Outs |= (1UL << n);
		}
	}
	bool AnyOn = (Outs != 0);
	// the app's FlowMaster: master on, and in auto moving or priming (a calibration run counts as priming)
	bool Main = Master && (!TC_AutoSections || SPEED_GetKmh() > 0.1f || TC_PrimeOn || TC_CalRunning);
	uint16_t Out = 0;
	for (uint8_t i = 0; i < TC_RELAYS; i++)
	{
		bool OutputOn = (TCset.RelaySection[i] < TC_MaxOutput) && (Outs & (1UL << (TCset.RelaySection[i] + 1))) != 0;
		bool On = false;
		switch (TCset.RelayType[i])
		{
		case TC_RLY_SECTION: On = OutputOn; break;
		case TC_RLY_INV_SECTION: On = !OutputOn; break;
		case TC_RLY_SLAVE: On = AnyOn; break;
		case TC_RLY_BYPASS: On = !AnyOn; break;
		case TC_RLY_MASTER: On = Master; break;
		case TC_RLY_INV_MASTER: On = !Master; break;
		case TC_RLY_MAIN: On = Main; break;
		case TC_RLY_INV_MAIN: On = !Main; break;
		case TC_RLY_POWER: On = true; break;
		default: On = false; break;		// None
		}
		if (On) Out |= static_cast<uint16_t>(1U << i);
	}
	Lo = Out & 0xFF;
	Hi = (Out >> 8) & 0xFF;
}

// the Output page's Save (design 3.6): every product's staged row, refused with master on or a calibration run
const char* TC_SectionEditRefused();
const char* TC_SaveRowsEdit()
{
	const char* Result = TC_SectionEditRefused();
	if (Result == nullptr)
	{
		for (uint8_t p = 0; p < TCmaxRates; p++)
		{
			TC_StoreCheckedRow(p, TC_RowsEdit[p].Output, TC_RowsEdit[p].Key, TC_RowsEdit[p].ProductKey, TC_RowsEdit[p].ProductOutput, TC_RowsEdit[p].Hold);
		}
		TC_SaveRows();
		TC_TrimKeys();
		TC_LinkChanged = true;		// the sections allowed may have changed
		Serial.println(F("TC: output rows saved"));
	}
	return Result;
}

// serial (bench): product p's staged row, "*" when it differs from the stored one
void TC_PrintRow(uint8_t p)
{
	if (p < TCmaxRates)
	{
		Serial.print(F("TC: row "));
		Serial.print(p);
		if (memcmp(&TC_RowsEdit[p], &TCrw.Row[p], sizeof(TC_RowsEdit[p])) != 0) Serial.print(F(" *"));
		Serial.print(F(", switch "));
		Serial.print(TC_RowsEdit[p].ProductKey);
		Serial.print(F(", output "));
		Serial.print(TC_RowsEdit[p].ProductOutput);
		Serial.print(F(", hold "));
		Serial.print(TC_RowsEdit[p].Hold);
		Serial.print(F(", width "));
		Serial.print(TC_ProductWidthM(p, true), 2);
		Serial.print(F(" m; section output/key:"));
		for (uint8_t s = 0; s < TCset.SectionCount && s < TCmaxSections; s++)
		{
			Serial.print(F(" "));
			Serial.print(TC_RowsEdit[p].Output[s]);
			Serial.print(F("/"));
			Serial.print(TC_RowsEdit[p].Key[s]);
		}
		Serial.println();
	}
}

// serial (bench, P5 E9), staged as the Output page: w<p> prints product p's row; w<p> <s> <out> <key> sets a cell
// (s 1-16, out 1-16, key 0-16); wk<p> <key>, wo<p> <out>, wh<p> the product key, product output, hold; ws saves
void TC_RowsCommand(const char* Line)
{
	char Sub = Line[1];
	if (Sub == 's')
	{
		const char* error = TC_SaveRowsEdit();
		if (error != nullptr)
		{
			Serial.print(F("TC: refused: "));
			Serial.println(error);
		}
	}
	else if (Sub == 'k' || Sub == 'o' || Sub == 'h')
	{
		int p = (Line[2] >= '0' && Line[2] <= '9') ? Line[2] - '0' : -1;
		int v = atoi(Line + 3);
		if (p < 0 || p >= TCmaxRates) Serial.println(F("TC: no such product"));
		else
		{
			if (Sub == 'k' && v >= 0 && v <= TC_MaxKey) TC_RowsEdit[p].ProductKey = v;
			else if (Sub == 'o' && v >= 0 && v <= TC_MaxOutput) TC_RowsEdit[p].ProductOutput = v;
			else if (Sub == 'h') TC_RowsEdit[p].Hold = (TC_RowsEdit[p].Hold == 1) ? 0 : 1;
			else Serial.println(F("TC: out of range"));
			TC_PrintRow(p);
		}
	}
	else
	{
		int p = (Sub >= '0' && Sub <= '9') ? Sub - '0' : -1;
		if (p < 0 || p >= TCmaxRates) Serial.println(F("TC: no such product"));
		else
		{
			int s = 0, out = 0, key = 0;
			int got = sscanf(Line + 2, "%d %d %d", &s, &out, &key);
			if (got == 3)
			{
				if (s >= 1 && s <= TCmaxSections && out >= 1 && out <= TC_MaxOutput && key >= 0 && key <= TC_MaxKey)
				{
					TC_RowsEdit[p].Output[s - 1] = out;
					TC_RowsEdit[p].Key[s - 1] = key;
				}
				else Serial.println(F("TC: out of range"));
			}
			TC_PrintRow(p);
		}
	}
}

// Setup's Units. Locked while master is on or a calibration runs: the shown rate unit (the DVP) reaches the TC only
// in a DDOP re-upload, held until master is off, so RC would show the old unit meanwhile (Outstanding_Items A4,
// 2026-12-12). A terminal-driven change (Terminal mode) can't be refused and still waits for master off.
const char* TC_SettingsLockError();
const char* TC_SetUnitsMode(uint8_t Mode)
{
	const char* Result = nullptr;
	if (Mode < TC_UNITS_MODES && Mode != TCun.Mode)
	{
		Result = TC_SettingsLockError();
		if (Result == nullptr)
		{
			TCun.Mode = Mode;
			TCun.Identifier = TC_UnitsID;
			EEPROM.put(TC_UnitsAddr, TCun);
			Serial.print(F("TC: units "));
			Serial.println((Mode == TC_UNITS_METRIC) ? F("metric") : ((Mode == TC_UNITS_IMPERIAL) ? F("imperial") : F("from the terminal")));
		}
	}
	return Result;
}

// the product's metered amount for a pulse count, in litres, kg or seeds (density on: litres x kg per litre)
float TC_PulsesToQuantity(uint8_t r, uint32_t pulses)
{
	float Result = 0.0f;
	if (Sensor[r].MeterCal > 0.0f)
	{
		Result = pulses / Sensor[r].MeterCal;
		if (TCset.DensityOn[r] == 1 && TCset.Density[r] > 0.0f) Result *= TCset.Density[r];
	}
	return Result;
}

// every second (T2): the tank goes down by what was metered and applied counts it, except during a bypass prime or
// a calibration run (the product goes back in the tank: user 2026-12-13, was Q5 a "calibration leaves the tank");
// area counts only while applying outside a calibration run. Force: at once, when a bypass prime or a calibration run
// starts or ends, so its pulses fall on the right side (Prime_Isobus_Design.md § 12.5)
void TC_TankUpdate(bool force)
{
	uint32_t now = millis();
	if (force || now - TC_TankLastUpdate >= 1000)
	{
		float seconds = (now - TC_TankLastUpdate) / 1000.0f;
		if (TC_TankLastUpdate == 0 || seconds > 5.0f) seconds = 0.0f;	// first pass or a long gap: no area
		TC_TankLastUpdate = now;
		float haPerM = SPEED_GetKmh() / 3.6f * seconds / 10000.0f;	// x a product's own width (P5 B3)
		for (uint8_t r = 0; r < TC_RateCount(); r++)
		{
			float areaHa = TC_ProductWidthM(r, false) * haPerM;
			uint32_t pulses = Sensor[r].TotalPulses;
			bool reset = TC_TankSeeded[r] && pulses < TC_TankLastPulses[r];
			if (!TC_TankSeeded[r] || reset)
			{
				TC_TankSeeded[r] = true;		// first pass, or the count was reset: count from here
				TC_TankLastPulses[r] = pulses;
				// the count was reset: always clear, also when flow since the reset has passed the old left-out count (8m)
				if (reset || pulses < TC_NotAppliedPulses[r]) TC_NotAppliedPulses[r] = 0;
			}
			else if (pulses != TC_TankLastPulses[r])
			{
				float quantity = TC_PulsesToQuantity(r, pulses - TC_TankLastPulses[r]);
				// a bypass prime (§ 12 B8) or a calibration run (A5 5a): back to the tank, neither Left nor Applied changes,
				// and the pulses stay out of the reported total
				bool notApplying = TC_NotApplying(r);
				if (notApplying) TC_NotAppliedPulses[r] += pulses - TC_TankLastPulses[r];
				TC_TankLastPulses[r] = pulses;
				if (!notApplying)
				{
					TCtk.Left[r] = (TCtk.Left[r] > quantity) ? TCtk.Left[r] - quantity : 0.0f;
					if (Applying[r]) TCtk.Applied[r] += quantity;
					TC_TankDirty = true;
				}
			}
			if (Applying[r] && !TC_CalRunP[r] && areaHa > 0.0f)
			{
				TCtk.AreaHa[r] += areaHa;
				TC_TankDirty = true;
			}
		}

		// T3: saved when master goes off, and at most once a minute while counting
		bool master = TC_AnyMaster();
		bool masterOff = TC_TankMasterWas && !master;
		TC_TankMasterWas = master;
		if (TC_TankDirty && (masterOff || now - TC_TankLastSave >= TC_TankSaveMs)) TC_SaveTank();
	}
}

// T4: operator changes, saved at once; nullptr = done, else why not
const char* TC_SetTankSize(uint8_t r, float size)
{
	const char* Result = nullptr;
	if (r >= TCmaxRates || !TC_TankValid(size)) Result = "Tank size out of range";
	else
	{
		TCtk.Size[r] = size;
		if (size > 0.0f && TCtk.Left[r] > size) TCtk.Left[r] = size;
		TC_SaveTank();
	}
	return Result;
}

const char* TC_SetTankLeft(uint8_t r, float amount)
{
	const char* Result = nullptr;
	if (r >= TCmaxRates || !TC_TankValid(amount)) Result = "Amount out of range";
	else if (TCtk.Size[r] > 0.0f && amount > TCtk.Size[r]) Result = "More than the tank size";
	else
	{
		TCtk.Left[r] = amount;
		TC_SaveTank();
	}
	return Result;
}

const char* TC_FillTank(uint8_t r)
{
	const char* Result = nullptr;
	if (r >= TCmaxRates) Result = "No such product";
	else if (!(TCtk.Size[r] > 0.0f)) Result = "Set tank size first";
	else
	{
		TCtk.Left[r] = TCtk.Size[r];
		TC_SaveTank();
	}
	return Result;
}

// applied quantity and applied area reset separately, as RC (tank form / area reset button)
void TC_ResetAppliedQty(uint8_t r)
{
	if (r < TCmaxRates)
	{
		TCtk.Applied[r] = 0.0f;
		TC_SaveTank();
	}
}

void TC_ResetAppliedArea(uint8_t r)
{
	if (r < TCmaxRates)
	{
		TCtk.AreaHa[r] = 0.0f;
		TC_SaveTank();
	}
}

void TC_ToggleTankShow()
{
	TCtk.ShowLeft = TCtk.ShowLeft ? 0 : 1;
	TC_SaveTank();
}

void TC_ToggleAreaShow()
{
	TCtk.ShowAreaLeft = TCtk.ShowAreaLeft ? 0 : 1;
	TC_SaveTank();
}

// T5: tank left / the target rate per ha; 0 when there is no per-ha target
float TC_AreaLeftHa(uint8_t r)
{
	float Result = 0.0f;
	float rate = TC_EffectiveRate(r);		// litres, kg or seeds per ha
	if (r < TCmaxRates && rate > 0.0f) Result = TCtk.Left[r] / rate;
	return Result;
}

// level 0-100 % (RC: a size of 0 or below the amount counts as twice the amount)
uint8_t TC_TankPercent(uint8_t r)
{
	uint8_t Result = 0;
	if (r < TCmaxRates)
	{
		float size = TCtk.Size[r];
		float left = TCtk.Left[r];
		if (size < 0.01f || size < left) size = left * 2.0f;
		if (size >= 0.01f)
		{
			float level = left / size * 100.0f;
			Result = (level >= 100.0f) ? 100 : static_cast<uint8_t>(level);
		}
	}
	return Result;
}

// ---- product settings set on the VT (Group3_Step2 design § 21) ----
// RC isn't used to run a VT board: it is opened for board setup and firmware update only, so its product
// settings (32502 PID, CAN 0xFF0A meter cal) are ignored (P1) and the VT sets them. Type and units can't
// change while master is on or a calibration runs (P4).

// one serial line per kind the first time RC sends it (Receive.ino, CANBus.ino)
void TC_RCSettingsIgnored(uint8_t Kind)
{
	static bool Told[2] = { false, false };
	if (Kind < 2 && !Told[Kind])
	{
		Told[Kind] = true;
		Serial.print(F("TC: RC product settings ignored ("));
		Serial.print((Kind == 0) ? F("PID") : F("meter cal, CAN 0xFF0A"));
		Serial.println(F("): set them on the VT"));
	}
}

void TC_RCPidIgnored() { TC_RCSettingsIgnored(0); }		// 32502, CAN 0xFF05 / 0xFF06 / 0xFF0B
void TC_RCCalIgnored() { TC_RCSettingsIgnored(1); }		// CAN 0xFF0A

// metered units per litre, kg or seed of the quantity's ISO type, as RC's TCunitsPerISO(): 1 / (quantity factor
// x density when on). With density on the meter counts its own unit, Density quantity units each (RC divides the
// target by it, clsProduct.cs). 0 = density on but not set: the rate isn't applied.
float TC_UnitsPerISO(uint8_t r)
{
	float Result = 0.0f;
	// stored metric (Units_Plan.md § 9): the meter counts litres, kg or seeds; with density on, litres, Density kg each
	float perMetered = TCset.DensityOn[r] ? TCset.Density[r] : 1.0f;
	if (perMetered > 0.0f) Result = 1.0f / perMetered;
	return Result;
}

const char* TC_SettingsLockError()
{
	const char* Result = nullptr;
	if (TC_CalRunning) Result = "Stop calibration first";
	else if (MasterOn) Result = "Master off first";
	else if (TC_AnyMaster()) Result = "Still applying: wait";	// P6 D
	return Result;
}

void TC_ApplyUnits(uint8_t r, bool NewType)
{
	TCset.UnitsPerISO[r] = TC_UnitsPerISO(r);
	if (NewType) TC_TargetRate[r] = 0.0f;	// a rate in the old type's unit no longer applies
	TC_UnitsWarned[r] = false;

	Serial.print(F("TC: units product "));
	Serial.print(r + 1);
	Serial.print(F(", DDI "));
	Serial.print(TCset.RateDDI[r]);
	Serial.print(F(", quantity "));
	Serial.print(TCset.QuantityUnit[r]);
	Serial.print(TCset.DensityOn[r] ? F(", density ") : F(", density off "));
	Serial.print(TCset.Density[r], 3);
	Serial.print(F(", "));
	Serial.print(TCset.UnitsPerISO[r], 6);
	Serial.println(F(" per litre, kg or seed"));

	if (NewType)
	{
		TC_GeometryChanged();	// saves, and uploads the DDOP with the new rate DDIs
	}
	else
	{
		TC_SaveSettings();
	}
}

// Lbs, kg, Tonnes: the only units density is for (§ 21.10). With gallons or litres the meter is already
// volumetric, and seeds are counted by a seed sensor.
bool TC_QtyIsMass(uint8_t Unit)
{
	return Unit < TC_QTY_COUNT && TC_QtyDDI[Unit] == 6;
}

// ---- units (Units_Plan.md § 9, user 2026-12-03): stored metric, shown in the product's unit setting ----
// The setting is a unit (0-7) or Auto of a type (8-10). Auto follows the Units setting: Terminal = the terminal's
// volume / mass units (Language Command, held 2 s by VT_UnitsFollow; not known = metric), Metric = L / kg,
// Imperial = US gal / lb. Seeds are seeds. Changing the shown unit changes nothing stored.
uint8_t TC_TermVolume = 3;		// the terminal's volume units (0 L, 1 imp gal, 2 US gal), held 2 s; 3 = not known
uint8_t TC_TermMass = 3;		// mass units (0 kg, 1-2 lb); 3 = not known

// the ISO rate DDI of a unit setting: 1 volume, 6 mass, 11 count
uint16_t TC_SettingDDI(uint8_t Setting)
{
	uint16_t Result = 1;
	if (Setting < TC_QTY_COUNT) Result = TC_QtyDDI[Setting];
	else if (Setting == TC_QTY_AUTO_MASS) Result = 6;
	else if (Setting == TC_QTY_AUTO_COUNT) Result = 11;
	return Result;
}

// the unit an Auto setting gives now
uint8_t TC_AutoUnit(uint16_t DDI)
{
	uint8_t Result = TC_QTY_LITRE;
	bool Imperial = (TCun.Mode == TC_UNITS_IMPERIAL);
	if (DDI == 11)
	{
		Result = TC_QTY_SEED;
	}
	else if (DDI == 6)
	{
		if (TCun.Mode == TC_UNITS_TERMINAL) Imperial = (TC_TermMass == 1 || TC_TermMass == 2);
		Result = Imperial ? TC_QTY_LB : TC_QTY_KG;
	}
	else
	{
		Result = Imperial ? TC_QTY_US_GAL : TC_QTY_LITRE;
		if (TCun.Mode == TC_UNITS_TERMINAL)
		{
			if (TC_TermVolume == 1) Result = TC_QTY_IMP_GAL;
			else if (TC_TermVolume == 2) Result = TC_QTY_US_GAL;
			else Result = TC_QTY_LITRE;
		}
	}
	return Result;
}

// the unit the product is shown in (0-7)
uint8_t TC_ShownUnit(uint8_t r)
{
	uint8_t Result = TC_QTY_LITRE;
	if (r < TCmaxRates)
	{
		uint8_t Setting = TCset.QuantityUnit[r];
		if (Setting < TC_QTY_COUNT) Result = Setting;
		else Result = TC_AutoUnit(TC_SettingDDI(Setting));
	}
	return Result;
}

// litres in one of the meter's units with density on, by the unit shown: lb per ft³, t per m³, kg per litre
// (the density inputs, § 21.18 D1); 1 for any other unit
float TC_MeterLitres(uint8_t Unit)
{
	float Result = 1.0f;
	if (Unit == TC_QTY_LB) Result = 28.316846592f;
	else if (Unit == TC_QTY_TONNE) Result = 1000.0f;
	return Result;
}

// the product's unit setting (the product page list). Every change is locked while master is on or a calibration
// runs: a change of type (volume / mass / count) re-uploads the DDOP, and any unit changes the rate DVP, which the TC
// (RC) gets only in a re-upload held until master is off (Outstanding_Items A4, 2026-12-12). A type that isn't mass
// turns density off.
const char* TC_SetQuantityUnit(uint8_t r, uint8_t Setting)
{
	const char* Result = nullptr;
	if (r < TCmaxRates && Setting < TC_QTY_SETTINGS && Setting != TCset.QuantityUnit[r])
	{
		uint16_t DDI = TC_SettingDDI(Setting);
		bool NewType = (DDI != TCset.RateDDI[r]);
		Result = TC_SettingsLockError();
		if (Result == nullptr)
		{
			TCset.QuantityUnit[r] = Setting;
			if (DDI != 6) TCset.DensityOn[r] = 0;
			TCset.RateDDI[r] = DDI;
			TC_ApplyUnits(r, NewType);		// saves
			TC_UnitsChanged = true;
		}
	}
	return Result;
}

// once, the first boot with metric storage (units record 0x5455 or none -> 0x5456): each product's meter cal,
// density, fixed minimum and tank from its stored unit to litres, kg or seeds, exact factors. The setting becomes
// Auto of its type when Auto shows the same unit (always in Terminal mode: Auto then follows the terminal, as the
// 2026-12-03 build did); tonnes and kseeds stay fixed.
void TC_MigrateToMetric()
{
	for (uint8_t r = 0; r < TCmaxRates; r++)
	{
		uint8_t Unit = TCset.QuantityUnit[r];
		if (Unit < TC_QTY_COUNT)
		{
			float f = TC_QtyFactor[Unit];				// litres, kg or seeds in one old unit
			float m = TC_MeterLitres(Unit);				// litres in one old meter unit (density on)
			bool DensityOn = (TCset.DensityOn[r] == 1);
			float IsoPerMetered = f * (DensityOn ? TCset.Density[r] : 1.0f);	// litres, kg or seeds in one old metered unit
			if (TCset.MinMode[r] == TC_MIN_FIXED) TCset.MinValue[r] *= IsoPerMetered;	// metered UPM -> per minute
			if (TCset.MinValue[r] > TC_MaxMinValue) TCset.MinValue[r] = TC_MaxMinValue;

			if (DensityOn)
			{
				TCset.MeterCal[r] /= m;					// pulses per meter unit -> per litre
				TCset.Density[r] = TCset.Density[r] * f / m;	// units per meter unit -> kg per litre
			}
			else
			{
				TCset.MeterCal[r] /= f;					// pulses per unit -> per litre, kg or seed
			}
			if (!(TCset.MeterCal[r] > 0.0f && TCset.MeterCal[r] < TC_MaxMeterCal)) TCset.MeterCal[r] = 0.0f;
			TCtk.Size[r] *= f;
			TCtk.Left[r] *= f;
			TCtk.Applied[r] *= f;

			uint16_t DDI = TC_QtyDDI[Unit];
			bool Auto = (TCun.Mode == TC_UNITS_TERMINAL) ? (Unit != TC_QTY_TONNE && Unit != TC_QTY_KSEED) : (TC_AutoUnit(DDI) == Unit);
			if (Auto) TCset.QuantityUnit[r] = (DDI == 6) ? TC_QTY_AUTO_MASS : ((DDI == 11) ? TC_QTY_AUTO_COUNT : TC_QTY_AUTO_VOLUME);

			TCset.UnitsPerISO[r] = TC_UnitsPerISO(r);
			if (TCset.MeterCal[r] > 0.0f) Sensor[r].MeterCal = TCset.MeterCal[r];

			Serial.print(F("TC: product "));
			Serial.print(r + 1);
			Serial.print(F(" stored metric, unit "));
			Serial.print(Unit);
			Serial.print(F(" -> setting "));
			Serial.print(TCset.QuantityUnit[r]);
			Serial.print(F(", meter cal "));
			Serial.print(TCset.MeterCal[r], 3);
			Serial.print(F(", tank "));
			Serial.print(TCtk.Left[r], 1);
			Serial.print(F(" / "));
			Serial.println(TCtk.Size[r], 1);
		}
	}
	TC_SaveSettings();
	TC_SaveTank();
}

// the rate's Device Value Presentation (§ 12c): shown = raw x scale, raw as TC_PerHaToValue (litres, kg or seeds
// per ha x 10000 / 100 / 0.1), shown in the product's unit per ha or ac as the VT shows it
bool VT_AreaImperial();
const char* VT_PerAreaUnit(uint8_t r);
uint32_t TC_DvpHashBuilt = 0;		// TC_DvpHash() when the DDOP was last built

float TC_DvpScale(uint8_t r)
{
	float RawPerIso = (TCset.RateDDI[r] == 6) ? 100.0f : ((TCset.RateDDI[r] == 11) ? 0.1f : 10000.0f);
	float Result = 1.0f / (RawPerIso * TC_QtyFactor[TC_ShownUnit(r)]);
	if (VT_AreaImperial()) Result /= 2.47105f;
	return Result;
}

// FNV-1a of every bin's DVP text: a change (unit or ha / ac, or a sensor to or from Fan) re-uploads the DDOP once master is off
uint32_t TC_DvpHash()
{
	uint32_t Hash = 2166136261UL;
	for (uint8_t r = 0; r < TC_RateCount(); r++)
	{
		const char* Text = TC_IsFan(r) ? "<fan>" : VT_PerAreaUnit(r);	// a fan has no bin: a change to or from Fan re-uploads
		for (uint8_t i = 0; Text[i] != 0 && i < 16; i++)
		{
			Hash ^= static_cast<uint8_t>(Text[i]);
			Hash *= 16777619UL;
		}
		Hash ^= 0x7C;		// separator
		Hash *= 16777619UL;
	}
	return Hash;
}

const char* TC_SetDensityOn(uint8_t r, bool On)
{
	const char* Result = TC_SettingsLockError();
	if (Result == nullptr && On && r < TCmaxRates && TC_SettingDDI(TCset.QuantityUnit[r]) != 6) Result = "Density: mass units only";
	if (Result == nullptr && r < TCmaxRates && On != (TCset.DensityOn[r] == 1))
	{
		TCset.DensityOn[r] = On ? 1 : 0;
		TC_ApplyUnits(r, false);
	}
	return Result;
}

const char* TC_SetDensity(uint8_t r, float Density)
{
	const char* Result = TC_SettingsLockError();
	if (Result == nullptr && !(Density > 0.0f && Density <= TC_MaxDensity)) Result = "Density out of range";
	if (Result == nullptr && r < TCmaxRates && Density != TCset.Density[r])
	{
		TCset.Density[r] = Density;
		TC_ApplyUnits(r, false);
	}
	return Result;
}

// RC's control types 0-5; Fan = monitor only, no bin (Fan_Monitor_Design.md)
const char* TC_SetProductType(uint8_t r, uint8_t Type)
{
	const char* Result = TC_SettingsLockError();
	if (Result == nullptr && r < TC_RateCount() && Type <= TimedCombo_ct) TC_SetControlType(r, Type);
	return Result;
}

// meter cal from the VT (§ 21.14), pulses per unit, RC's range; any time except during a calibration
const char* TC_SetMeterCalVT(uint8_t r, float Cal)
{
	const char* Result = nullptr;
	if (TC_CalRunning) Result = "Stop calibration first";
	else if (!(Cal > 0.0f && Cal < TC_MaxMeterCal)) Result = "Out of range";
	else if (r < TC_RateCount()) TC_SetMeterCal(r, Cal);
	return Result;
}

// printable characters only, trailing spaces dropped (the VT pads to the input's length)
void TC_SetName(uint8_t r, const char* Text)
{
	if (r < TCmaxRates)
	{
		char name[TC_NameLength + 1];
		uint8_t n = 0;
		for (uint8_t i = 0; Text[i] != 0 && n < TC_NameLength; i++)
		{
			if (Text[i] >= 0x20 && Text[i] <= 0x7E) name[n++] = Text[i];
		}
		while (n > 0 && name[n - 1] == ' ') n--;
		name[n] = 0;
		if (strcmp(name, TCset.Name[r]) != 0)
		{
			strcpy(TCset.Name[r], name);
			TC_SaveSettings();
			TC_NameChanged = true;	// the bin's designator in the DDOP (the VT owns the name, Products_Sections_Modules_Design.md § 1)
			Serial.print(F("TC: name product "));
			Serial.print(r + 1);
			Serial.print(F(": "));
			Serial.println(name);
		}
	}
}

void TC_SetMinMode(uint8_t r, uint8_t Mode)
{
	if (r < TCmaxRates && Mode < TC_MIN_MODES && Mode != TCset.MinMode[r])
	{
		TCset.MinMode[r] = Mode;
		TC_SaveSettings();
	}
}

bool TC_SetMinValue(uint8_t r, float Value)
{
	bool Result = false;
	if (r < TCmaxRates && Value >= 0.0f && Value <= TC_MaxMinValue)
	{
		Result = true;
		if (Value != TCset.MinValue[r])
		{
			TCset.MinValue[r] = Value;
			TC_SaveSettings();
		}
	}
	return Result;
}

// ---- rate alarm (Group3_Step2_Rate_Source_Design.md § 28) ----
// RC's rule (clsAlarm.cs): actual outside target x (1 ± band) for 5 s. The settings can change any time (master on too).
void TC_SetAlarm(uint8_t r, bool On)
{
	if (r < TCmaxRates && On != (TCset.AlarmOn[r] == 1))
	{
		TCset.AlarmOn[r] = On ? 1 : 0;
		TC_SaveSettings();
		Serial.print(F("TC: rate alarm product "));
		Serial.print(r + 1);
		Serial.println(On ? F(" on") : F(" off"));
	}
}

// Rx_HandBack_vs_OffMap_Design.md § 7.3: product enable on the VT's setup page. Off: 158 goes to 3 (not installed) and stays
// there, TC setpoints are kept but not applied, nothing is applied (auto or manual), no rate alarm, no notes
void TC_SetProductOn(uint8_t r, bool On)
{
	if (r < TCmaxRates && On != TC_ProductOn(r))
	{
		TCset.ProductOff[r] = On ? 0 : 1;
		TC_SaveSettings();
		Serial.print(F("TC: product "));
		Serial.print(r + 1);
		Serial.println(On ? F(" enabled") : F(" disabled"));
#if TC_RX_DDIS
		TC_UpdateRx(r, false);
#endif
	}
}

// § 7.4: the short notes' tone, one setting for all products
void TC_SetNoteTone(bool On)
{
	if (On != (TCset.NoteTone == 1))
	{
		TCset.NoteTone = On ? 1 : 0;
		TC_SaveSettings();
		Serial.println(On ? F("TC: note tone on") : F("TC: note tone off"));
	}
}

const char* TC_SetAlarmBand(uint8_t r, uint32_t Percent)
{
	const char* Result = nullptr;
	if (Percent > TC_MaxAlarmBand) Result = "0 to 60 %";
	else if (r < TCmaxRates && Percent != TCset.AlarmBand[r])
	{
		TCset.AlarmBand[r] = static_cast<uint8_t>(Percent);
		TC_SaveSettings();
		Serial.print(F("TC: rate alarm band product "));
		Serial.print(r + 1);
		Serial.print(F(": "));
		Serial.print(Percent);
		Serial.println(F(" %"));
	}
	return Result;
}

// the VT's Reset key on the More page: minimum and rate alarm back to the defaults. Density (the product's) and the
// message tone (all products') are kept
void TC_MoreDefaults(uint8_t r)
{
	if (r < TCmaxRates)
	{
		TCsettings Defaults;
		TC_SetMinMode(r, Defaults.MinMode[r]);
		TC_SetMinValue(r, Defaults.MinValue[r]);
		TC_SetAlarm(r, Defaults.AlarmOn[r] == 1);
		TC_SetAlarmBand(r, Defaults.AlarmBand[r]);
	}
}

// checked only when the board applies the TC's rate in auto, with master and a section on, moving (Q1 1 km/h) and no
// calibration open; manual (Q2), a fan or units not set: not checked. Not checked resets the timer and the silence.
bool TC_AlarmChecked(uint8_t r)
{
	return TCset.AlarmOn[r] == 1 && MasterOn && (TC_DrivenLo | TC_DrivenHi) != 0
		&& SPEED_GetKmh() >= TC_AlarmMinKmh && !TC_CalActive && AutoOn[r]
		&& Sensor[r].ControlType != Fan_ct && TCset.UnitsPerISO[r] > 0.0f && TC_ProductOn(r);
}

// a fan's RPM: the sensor's UPM with the meter cal as pulses per rev (as RC's fan)
float TC_FanRPM(uint8_t r)
{
	float Result = 0.0f;
	if (r < TCmaxRates) Result = Sensor[r].UPM;
	return Result;
}

// a fan out of its limits now (Fan_Monitor_Design.md): enabled; Low only with master on (D1), High master on or off (D5);
// a limit of 0 is off. The 5 s delay is the rate alarm's (D6).
uint8_t TC_FanAlarmNow(uint8_t r)
{
	uint8_t Result = TC_ALARM_NONE;
	if (TC_ProductOn(r))
	{
		float Rpm = TC_FanRPM(r);
		if (TCset.FanHighRPM[r] > 0 && Rpm > TCset.FanHighRPM[r]) Result = TC_ALARM_HIGH;
		else if (MasterOn && TCset.FanLowRPM[r] > 0 && Rpm < TCset.FanLowRPM[r]) Result = TC_ALARM_LOW;
	}
	return Result;
}

// a fan's limits from the VT, rpm; 0 = off
const char* TC_SetFanLimit(uint8_t r, bool High, uint32_t Rpm)
{
	const char* Result = nullptr;
	if (Rpm > TC_MaxFanRPM) Result = "Out of range";
	else if (r < TCmaxRates)
	{
		uint16_t& Limit = High ? TCset.FanHighRPM[r] : TCset.FanLowRPM[r];
		if (Limit != Rpm)
		{
			Limit = static_cast<uint16_t>(Rpm);
			TC_SaveSettings();
		}
	}
	return Result;
}

// every 1 s (TC_Update)
void TC_UpdateRateAlarm()
{
	if (millis() - TC_AlarmLast >= 1000)
	{
		TC_AlarmLast = millis();
		for (uint8_t r = 0; r < TCmaxRates; r++)
		{
			uint8_t Kind = TC_ALARM_NONE;
			if (r < TC_RateCount() && TC_IsFan(r))
			{
				Kind = TC_FanAlarmNow(r);	// Fan_Monitor_Design.md, whatever the rate alarm setting
			}
			else if (r < TC_RateCount() && TC_AlarmChecked(r))
			{
				float Target = TC_TargetUPM(r);
				float Actual = Sensor[r].UPM;
				float Band = TCset.AlarmBand[r] / 100.0f;
				if (Target > 0.0f)
				{
					if (Actual < Target * (1.0f - Band)) Kind = TC_ALARM_LOW;
					else if (Actual > Target * (1.0f + Band)) Kind = TC_ALARM_HIGH;
				}
				else if (Actual > 0.0f)
				{
					Kind = TC_ALARM_HIGH;	// target 0: no band, any flow is high
				}
			}

			if (Kind == TC_ALARM_NONE)
			{
				TC_AlarmOut[r] = TC_ALARM_NONE;
				TC_AlarmKind[r] = TC_ALARM_NONE;
				TC_AlarmSilenced[r] = false;	// re-arms
			}
			else
			{
				if (Kind != TC_AlarmOut[r])
				{
					TC_AlarmOut[r] = Kind;		// a fresh 5 s (also low <-> high)
					TC_AlarmSince[r] = millis();
				}
				if (millis() - TC_AlarmSince[r] >= TC_AlarmDelayMs) TC_AlarmKind[r] = Kind;
			}
		}
	}
}

// products in alarm: All = silenced or not (the VT's bar, as RC's alarm button stays until cleared), else
// unsilenced only (the sound)
uint8_t TC_AlarmCount(bool All)
{
	uint8_t Result = 0;
	for (uint8_t r = 0; r < TCmaxRates; r++)
	{
		if (TC_AlarmKind[r] != TC_ALARM_NONE && (All || !TC_AlarmSilenced[r])) Result++;
	}
	return Result;
}

// the first product in alarm, silenced or not (TC_AlarmCount(true) > 0)
uint8_t TC_AlarmFirst()
{
	uint8_t Result = 0;
	for (uint8_t r = TCmaxRates; r > 0; r--)
	{
		if (TC_AlarmKind[r - 1] != TC_ALARM_NONE) Result = r - 1;
	}
	return Result;
}

// in alarm, silenced or not (the run page's red actual, Q5)
bool TC_AlarmShown(uint8_t r)
{
	return r < TCmaxRates && TC_AlarmKind[r] != TC_ALARM_NONE;
}

// the bar pressed (Q6): the sound stops for every product now in alarm, until it is back in band; the bar stays (RC)
void TC_SilenceAlarms()
{
	for (uint8_t r = 0; r < TCmaxRates; r++)
	{
		if (TC_AlarmKind[r] != TC_ALARM_NONE) TC_AlarmSilenced[r] = true;
	}
	if (TC_PressureAlarm() != TC_PRESS_ALARM_NONE) TC_PressSilenced = true;	// VT_Pressure_Design.md § 3.8: sound only
}

// ---- pressure (VT_Pressure_Design.md): the board owns the calibration, the gate's max and the unit ----

// the line through the two points (RC's Props.PressureReading): false = no calibration
bool TC_PressureLine(float& M, float& B)
{
	bool Result = false;
	float dRaw = TCset.PressRaw2 - TCset.PressRaw1;
	float dKpa = TCset.PressKpa2 - TCset.PressKpa1;
	if (dRaw != 0.0f && dKpa > 0.0f)
	{
		M = dKpa / dRaw;
		B = TCset.PressKpa2 - M * TCset.PressRaw2;
		Result = (M > 0.0f);
	}
	return Result;
}

// a pressure source: the ADS1115 (fresh) or the module's analog pin. Stale ADS = no reading (fails open, as the gate)
bool TC_PressureSensor()
{
	bool Result = false;
	if (ADSfound) Result = ADSFresh();
	else Result = (MDL.PressurePin != NC);
	return Result;
}

// the pressure in kPa, as RC shows it: raw 0 or below the zero reading = 0, never below 0. False = no reading
// (no sensor, stale) or no calibration
bool TC_PressureKpa(float& Kpa)
{
	bool Result = false;
	Kpa = 0.0f;
	float M = 0.0f;
	float B = 0.0f;
	if (TC_PressureSensor() && TC_PressureLine(M, B))
	{
		Result = true;
		float raw = static_cast<float>(PressureReading);
		if (PressureReading > 0 && raw >= TCset.PressZero)
		{
			Kpa = M * raw + B;
			if (Kpa < 0.0f) Kpa = 0.0f;
		}
	}
	return Result;
}

// § 3.3: the gate's raw threshold from the max and the calibration (RC's PGN32505.RawThreshold); 0xFFFF = off.
// RAM only: the board's own value replaces RC's at every boot, so RC's stored 32505 never comes back.
void TC_ApplyPressureMax()
{
	uint16_t Raw = 0xFFFF;
	float M = 0.0f;
	float B = 0.0f;
	if (TCset.PressMaxKpa > 0.0f && TC_PressureLine(M, B))
	{
		float reading = (TCset.PressMaxKpa - B) / M;
		if (reading > 0.0f)
		{
			if (reading >= 65535.0f) reading = 65534.0f;	// above any reading: never 0xFFFF (off)
			Raw = static_cast<uint16_t>(reading + 0.5f);
		}
	}
	if (Raw != MDL.MaxPressureReading)
	{
		MDL.MaxPressureReading = Raw;
		Serial.print(F("TC: pressure gate "));
		if (Raw == 0xFFFF) Serial.println(F("off"));
		else
		{
			Serial.print(F("raw "));
			Serial.println(Raw);
		}
	}
}

// the VT's Pressure page Save (§ 3.7): every value checked first, nothing changed when one is refused
const char* TC_SetPressure(float Raw1, float Kpa1, float Raw2, float Kpa2, float Zero, float MaxKpa)
{
	const char* Result = nullptr;
	if (Raw1 < 0.0f || Raw1 > TC_MaxPressRaw || Raw2 < 0.0f || Raw2 > TC_MaxPressRaw || Zero < 0.0f || Zero > TC_MaxPressRaw) Result = "Reading out of range";
	else if (Kpa1 < 0.0f || Kpa1 > TC_MaxPressKpa || Kpa2 < 0.0f || Kpa2 > TC_MaxPressKpa || MaxKpa < 0.0f || MaxKpa > TC_MaxPressKpa) Result = "Pressure out of range";
	else if ((Raw1 != Raw2 || Kpa1 != Kpa2) && (Raw2 <= Raw1 || Kpa2 <= Kpa1)) Result = "Point 2 must be above point 1";
	else if (MaxKpa > 0.0f && (Raw2 <= Raw1 || Kpa2 <= Kpa1)) Result = "Max needs a calibration";
	else
	{
		TCset.PressRaw1 = Raw1;
		TCset.PressKpa1 = Kpa1;
		TCset.PressRaw2 = Raw2;
		TCset.PressKpa2 = Kpa2;
		TCset.PressZero = Zero;
		TCset.PressMaxKpa = MaxKpa;
		TC_SaveSettings();
		TC_ApplyPressureMax();
		Serial.println(F("TC: pressure settings saved"));
	}
	return Result;
}

void TC_SetPressureUnit(uint8_t Unit)
{
	if (Unit < TC_PRESS_UNITS && Unit != TCset.PressUnit)
	{
		TCset.PressUnit = Unit;
		TC_SaveSettings();
	}
}

// § 3.8: the gate's alarm, only with the gate on (a max set)
uint8_t TC_PressureAlarm()
{
	uint8_t Result = TC_PRESS_ALARM_NONE;
	if (MDL.MaxPressureReading != 0xFFFF)
	{
		if (PressureGateLatched) Result = TC_PRESS_ALARM_LATCHED;
		else if (PressureGateActive) Result = TC_PRESS_ALARM_HIGH;
	}
	return Result;
}

// every scan: a new trip or the latch sounds again; cleared, it re-arms
void TC_UpdatePressureAlarm()
{
	uint8_t Now = TC_PressureAlarm();
	if (Now != TC_PressAlarmLast)
	{
		if (Now != TC_PRESS_ALARM_NONE) TC_PressSilenced = false;	// none -> high, or high -> latched
		if (Now == TC_PRESS_ALARM_HIGH) Serial.println(F("TC: pressure high"));
		else if (Now == TC_PRESS_ALARM_LATCHED) Serial.println(F("TC: pressure latched, master off to reset"));
		else Serial.println(F("TC: pressure alarm cleared"));
		TC_PressAlarmLast = Now;
	}
}

// serial L (bench)
void TC_PrintAlarms()
{
	for (uint8_t r = 0; r < TC_RateCount(); r++)
	{
		Serial.print(F("TC alarm "));
		Serial.print(r + 1);
		if (TC_IsFan(r))
		{
			Serial.print(F(": fan, low "));
			Serial.print(TCset.FanLowRPM[r]);
			Serial.print(F(" high "));
			Serial.print(TCset.FanHighRPM[r]);
			Serial.print(F(" rpm, actual "));
			Serial.print(TC_FanRPM(r), 0);
		}
		else
		{
			Serial.print(TCset.AlarmOn[r] ? F(": on ") : F(": off "));
			Serial.print(TCset.AlarmBand[r]);
			Serial.print(F("%, checked "));
			Serial.print(TC_AlarmChecked(r) ? F("yes") : F("no"));
			Serial.print(F(", target "));
			Serial.print(TC_TargetUPM(r), 3);
			Serial.print(F(", actual "));
			Serial.print(Sensor[r].UPM, 3);
		}
		Serial.print(F(", state "));
		if (TC_AlarmKind[r] == TC_ALARM_LOW) Serial.print(F("LOW"));
		else if (TC_AlarmKind[r] == TC_ALARM_HIGH) Serial.print(F("HIGH"));
		else if (TC_AlarmOut[r] != TC_ALARM_NONE) Serial.print(F("out of band"));
		else Serial.print(F("ok"));
		Serial.println(TC_AlarmSilenced[r] ? F(", silenced") : F(""));
	}
}

// the floor under the target, ported from RC (clsProduct.MinUPMinUse, PGN32500.cs): by speed = the flow at the
// minimum speed on the active width; fixed = the UPM scaled by active / full width. Not for a fan. Called only
// with master on, a section on (active width) and a rate.
float TC_MinUPM(uint8_t r, float Rate, float ActiveWidthM)
{
	float Result = 0.0f;
	if (Sensor[r].ControlType != Fan_ct && TCset.MinValue[r] > 0.0f)
	{
		if (TCset.MinMode[r] == TC_MIN_SPEED)
		{
			Result = (Rate * TCset.UnitsPerISO[r] * ActiveWidthM * TCset.MinValue[r]) / 600.0f;
		}
		else if (TCset.MinMode[r] == TC_MIN_FIXED)
		{
			float full = TC_ProductWidthM(r, true);	// the product's own cells (P5 B1)
			if (full > 0.01f) Result = TCset.MinValue[r] * TCset.UnitsPerISO[r] * ActiveWidthM / full;	// stored per minute in litres, kg or seeds
		}
	}
	return Result;
}

// PID settings on the VT (§ 21 P6), in RC's 32502 units, decoded as Receive.ino 32502 does
const uint8_t TC_PID_KP = 0;			// 0-100
const uint8_t TC_PID_KI = 1;			// 0-100
const uint8_t TC_PID_MINPWM = 2;		// %
const uint8_t TC_PID_MAXPWM = 3;		// %
const uint8_t TC_PID_DEADBAND = 4;		// % x 10
const uint8_t TC_PID_MAXINT = 5;		// x 10
const uint8_t TC_PID_TMINSTART = 6;		// % of target (ratio x 100), timed combo; whole % on the VT, as RC
const uint8_t TC_PID_TADJUST = 7;		// ms, timed combo
const uint8_t TC_PID_TPAUSE = 8;		// ms, timed combo
const uint8_t TC_PID_BRAKE = 9;			// %
const uint8_t TC_PID_SLOW = 10;			// %
const uint8_t TC_PID_SLEW = 11;
const uint8_t TC_PID_TIME = 12;			// ms
const uint8_t TC_PID_MINHZ = 13;		// Hz x 10
const uint8_t TC_PID_MAXHZ = 14;		// Hz
const uint8_t TC_PID_WINDOW = 15;		// ms (stored in centiseconds)
const uint8_t TC_PID_COUNT = 16;
const uint32_t TC_PidMin[TC_PID_COUNT] = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 50 };
// min start (6) 0-75 %, as RC (clsSensorSettings.TimedMinStart)
const uint32_t TC_PidMax[TC_PID_COUNT] = { 100, 100, 100, 100, 255, 255, 75, 65535, 65535, 100, 100, 255, 255, 255, 65535, 2000 };

uint32_t TC_PidGet(uint8_t r, uint8_t Field)
{
	uint32_t Result = 0;
	SensorConfig& s = Sensor[r];
	switch (Field)
	{
	case TC_PID_KP: Result = lroundf(s.Kp * 100.0f); break;
	case TC_PID_KI: Result = lroundf(s.Ki * 100.0f); break;
	case TC_PID_MINPWM: Result = (s.MinPWM * 100 + 127) / 255; break;
	case TC_PID_MAXPWM: Result = (s.MaxPWM * 100 + 127) / 255; break;
	case TC_PID_DEADBAND: Result = lroundf(s.Deadband * 1000.0f); break;
	case TC_PID_MAXINT: Result = lroundf(s.MaxIntegral * 10.0f); break;
	case TC_PID_TMINSTART: Result = lroundf(s.TimedMinStart * 100.0f); break;
	case TC_PID_TADJUST: Result = s.TimedAdjust; break;
	case TC_PID_TPAUSE: Result = s.TimedPause; break;
	case TC_PID_BRAKE: Result = s.BrakePoint; break;
	case TC_PID_SLOW: Result = s.PIDslowAdjust; break;
	case TC_PID_SLEW: Result = s.SlewRate; break;
	case TC_PID_TIME: Result = s.PIDtime; break;
	case TC_PID_MINHZ: Result = (s.PulseMax > 0) ? 10000000UL / s.PulseMax : 0; break;	// the board keeps periods, so
	case TC_PID_MAXHZ: Result = (s.PulseMin > 0) ? 1000000UL / s.PulseMin : 0; break;	// a Hz can read back slightly off
	case TC_PID_WINDOW: Result = s.SampleWindow * 10UL; break;
	}
	return Result;
}

// RC's defaults (Props.cs, the Control page's load defaults), in the units above
const uint32_t TC_PidDefault[TC_PID_COUNT] = { 40, 60, 5, 100, 15, 250, 50, 80, 400, 35, 60, 25, 150, 10, 1500, 400 };

// one field, in the units above, no checks
void TC_PidStore(SensorConfig& s, uint8_t Field, uint32_t Value)
{
	switch (Field)
	{
	case TC_PID_KP: s.Kp = Value / 100.0f; break;
	case TC_PID_KI: s.Ki = Value / 100.0f; break;
	case TC_PID_MINPWM: s.MinPWM = (255.0 * Value / 100.0); break;
	case TC_PID_MAXPWM: s.MaxPWM = (255.0 * Value / 100.0); break;
	case TC_PID_DEADBAND: s.Deadband = Value / 1000.0f; break;
	case TC_PID_MAXINT: s.MaxIntegral = Value / 10.0f; break;
	case TC_PID_TMINSTART: s.TimedMinStart = Value / 100.0f; break;
	case TC_PID_TADJUST: s.TimedAdjust = Value; break;
	case TC_PID_TPAUSE: s.TimedPause = Value; break;
	case TC_PID_BRAKE: s.BrakePoint = Value; break;
	case TC_PID_SLOW: s.PIDslowAdjust = Value; break;
	case TC_PID_SLEW: s.SlewRate = Value; break;
	case TC_PID_TIME: s.PIDtime = Value; break;
	case TC_PID_MINHZ: s.PulseMax = 10000000UL / Value; break;
	case TC_PID_MAXHZ: s.PulseMin = 1000000UL / Value; break;
	case TC_PID_WINDOW: s.SampleWindow = constrain(Value / 10, 5UL, 200UL); break;
	}
}

// the VT's Reset key on the PID (fields 0-8) or PID 2 page (9-15): those fields back to RC's defaults, saved
void TC_PidDefaults(uint8_t r, uint8_t First, uint8_t Last)
{
	if (r < TC_RateCount() && First <= Last && Last < TC_PID_COUNT)
	{
		for (uint8_t f = First; f <= Last; f++) TC_PidStore(Sensor[r], f, TC_PidDefault[f]);
		SaveData();
		Serial.print(F("TC: PID defaults product "));
		Serial.print(r + 1);
		Serial.print(F(", fields "));
		Serial.print(First);
		Serial.print(F("-"));
		Serial.println(Last);
	}
}

const char* TC_PidSet(uint8_t r, uint8_t Field, uint32_t Value)
{
	const char* Result = nullptr;
	if (r >= TC_RateCount() || Field >= TC_PID_COUNT || Value < TC_PidMin[Field] || Value > TC_PidMax[Field]) Result = "Out of range";
	else if (Field == TC_PID_MINPWM && Value > TC_PidGet(r, TC_PID_MAXPWM)) Result = "Min PWM above Max";
	else if (Field == TC_PID_MAXPWM && Value < TC_PidGet(r, TC_PID_MINPWM)) Result = "Max PWM below Min";
	else
	{
		TC_PidStore(Sensor[r], Field, Value);
		SaveData();
		Serial.print(F("TC: PID product "));
		Serial.print(r + 1);
		Serial.print(F(", field "));
		Serial.print(Field);
		Serial.print(F(" = "));
		Serial.println(Value);
	}
	return Result;
}

// DDOP active for 3 s before the module reports process data (gives the TC time after the
// upload); value commands from the TC don't wait for this
bool TC_ProcessDataReady()
{
	return ISOBUStc->get_is_connected() &&
		(TC_ProcessDataReadyAt != 0) &&
		(static_cast<int32_t>(millis() - TC_ProcessDataReadyAt) >= 0);
}

void TC_UpdateConnectionState()
{
	uint8_t state = static_cast<uint8_t>(ISOBUStc->get_state());
	if (state != TC_LastState)
	{
		TC_LastState = state;
		Serial.print(F("TC state: "));
		Serial.println(state);
	}

	bool connected = ISOBUStc->get_is_connected();
	if (connected && !TC_WasConnected)
	{
		TC_ProcessDataReadyAt = millis() + 3000;
		TC_LastReport = millis();
		Serial.println(F("TC: DDOP active, waiting before process data."));
	}
	else if (!connected && TC_WasConnected)
	{
		TC_ProcessDataReadyAt = 0;
		Serial.println(F("TC: disconnected."));
	}
	TC_WasConnected = connected;
}

// every target, master and the sections cleared (the products' outputs), the TC's process data kept
void TC_ClearOutputs()
{
	RelayLo = 0;
	RelayHi = 0;
	TC_SectionLo = 0;
	TC_SectionHi = 0;
	MasterOn = false;
	for (uint8_t i = 0; i < MDL.SensorCount; i++)
	{
		Sensor[i].TargetUPM = 0.0f;
		Sensor[i].ManualAdjust = 0;
		AutoOn[i] = true;		// auto at target 0 applies nothing
		CalibrationOn[i] = false;
		FlowExpected[i] = false;	// set by RC's 32500/0xFF03, which the TC state ignores; TC_Update sets the bins'
	}
	for (uint8_t r = 0; r < TCmaxRates; r++) TC_ManualPWM[r] = 0;
}

// every target, master and the sections cleared: no command from the old source survives
void TC_ClearCommands()
{
	TC_ClearOutputs();
	for (uint8_t r = 0; r < TCmaxRates; r++)
	{
		TC_TargetRate[r] = 0.0f;
		// prescription control back to off with the TC
		TC_Rx[r] = 0;
		TC_RxRequest[r] = false;
		TC_RxHandBack[r] = false;
		TC_RxSource[r] = 0;
		TC_RefuseNext[r] = false;
		TC_IgnoreCount[r] = 0;
		TC_IgnoreRequestUntil[r] = 0;
		TC_RateIgnoredLogged[r] = false;
	}
}

// TC joins or is lost: its sections and process data go; the operator's master, each product's auto / manual rate
// and manual PWM stay (user 2026-12-18: manual rate came back as auto after a TC restart)
void TC_ClearTCState()
{
	bool Master = MasterOn;
	bool Auto[TCmaxRates];
	int16_t PWM[TCmaxRates];
	for (uint8_t r = 0; r < TCmaxRates; r++)
	{
		Auto[r] = AutoOn[r];
		PWM[r] = TC_ManualPWM[r];
	}
	TC_ClearCommands();
	if (TC_AutoSections) TC_RestartDelay(0);	// auto: every product off at once, not its offset later (P6 D)
	MasterOn = Master;
	for (uint8_t r = 0; r < TCmaxRates; r++)
	{
		AutoOn[r] = Auto[r];
		TC_ManualPWM[r] = PWM[r];
	}
}

// the TC's first value command: the TC commands
void TC_EnterCommand()
{
	if (!TC_InCommand)
	{
		TC_ClearTCState();
		TC_InCommand = true;
		Serial.println(F("TC: commanding (Terminal mode)."));
	}
}

// TC lost: sections cleared, the board stays under the VT's control
void TC_LeaveCommand()
{
	if (TC_InCommand)
	{
		TC_InCommand = false;
		TC_ClearTCState();
		Serial.println(F("TC: stopped commanding, sections off (Terminal mode)."));
	}
}

// keeps the bins' sensors "connected" (RC's 4 s comm-loss rule) while the board drives them
void TC_RefreshCommandTime()
{
	for (uint8_t r = 0; r < TC_RateCount(); r++) Sensor[r].CommTime = millis();
}

// the operator's master
bool TC_SetMaster(bool On)
{
	bool Result = false;
	if (TC_CalActive)
	{
		Serial.println(F("TC: master not changed while calibrating"));
	}
	else
	{
		MasterOn = On;
		Serial.println(On ? F("TC: master on") : F("TC: master off"));
		Result = true;
	}
	return Result;
}

// AOG-TaskController's hello came from the board's TC within 5 s (§ 16 A7 / B4)
bool TC_AogTcSeen()
{
	return ISOBUStc->get_is_connected() && (TC_HelloAt != 0) && (millis() - TC_HelloAt < TC_HelloValidMs);
}

// Proprietary A received (to this board or global): AOG-TC's hello from the board's TC only
void TC_OnProprietaryA(const isobus::CANMessage& message, void*)
{
	auto source = message.get_source_control_function();
	if (message.get_data_length() >= 5 && source != nullptr && ISOBUStcPartner != nullptr &&
		ISOBUStcPartner->get_address_valid() && source->get_address() == ISOBUStcPartner->get_address() &&
		source->get_NAME().get_manufacturer_code() == TC_OPEN_AG_CODE &&
		message.get_uint8_at(0) == 'R' && message.get_uint8_at(1) == 'C' &&
		message.get_uint8_at(2) == ((TC_PA_VERSION << 4) | TC_PA_HELLO))
	{
		if (!TC_AogTcSeen()) Serial.println(F("TC: AOG-TaskController hello, master goes to AOG"));
		TC_HelloAt = millis() | 1;
		TC_HelloVersion = static_cast<uint16_t>((message.get_uint8_at(3) << 8) | message.get_uint8_at(4));	// major, minor
	}
}

// the master message to AOG-TC (§ 16 B4). Bit 2 (Terminal) is always set;
// AOG-TC still handles bit 2 = 0 (older firmware left Terminal mode that way, § 18 M4).
bool TC_SendMasterToTC()
{
	bool Result = false;
	if (TC_ProcessDataReady() && TC_AogTcSeen())
	{
		const bool On = TC_WorkStateOn();
		uint8_t data[8] = { 'R', 'C', static_cast<uint8_t>((TC_PA_VERSION << 4) | TC_PA_MASTER), 0, 0, 0, 0, 0 };
		if (On) data[3] |= 0x01;
		if (TC_AutoSections) data[3] |= 0x02;	// section control auto (Auto Sec)
		data[3] |= 0x04;						// Terminal mode
		// bytes 4-7: section switches, 2 bits each: 0 auto, 1 off, 2 on (manual sections)
		for (uint8_t s = 0; s < TCset.SectionCount && s < TCmaxSections; s++)
		{
			uint8_t state = !TC_SectionAllowed(s) ? 1 : (TC_AutoSections ? 0 : 2);	// off: no product can use it (P5 C4)
			data[4 + s / 4] |= static_cast<uint8_t>(state << (2 * (s % 4)));
		}
		Result = isobus::CANNetworkManager::CANNetwork.send_can_message(TC_PGN_PROPRIETARY_A, data, sizeof(data), ISOBUSicf, ISOBUStcPartner);
		if (Result)
		{
			TC_MasterSentAt = millis() | 1;
			TC_MasterSentOn = On;
		}
	}
	return Result;
}

// master changes: DDI 141 at once; the master message on a change and every 1 s in Terminal mode (§ 16 B5)
void TC_UpdateMasterLink()
{
	bool Changed = false;
	if (TC_WorkStateOn() != TC_LastMasterOn)
	{
		TC_LastMasterOn = TC_WorkStateOn();
		Changed = true;
		if (TC_ProcessDataReady()) ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BOOM, static_cast<std::uint16_t>(isobus::DataDescriptionIndex::ActualWorkState));
	}
	if (TC_LinkChanged)
	{
		TC_LinkChanged = false;
		Changed = true;		// a section switch or Auto Sec: at once (15b)
	}

	if (Changed || (millis() - TC_MasterSentAt >= TC_MasterSendMs))
	{
		TC_SendMasterToTC();
	}
}

// a valve type: manual + / - jumps to MinPWM and ramps; released = 0 (the valve holds)
bool TC_IsValveType(uint8_t r)
{
	return Sensor[r].ControlType == 0 || Sensor[r].ControlType == 1 || Sensor[r].ControlType == TimedCombo_ct;
}

// auto / manual for a product. Manual starts a motor
// at its current PWM (no jump), a valve at 0. A fan stays in auto (as RC).
bool TC_SetAuto(uint8_t r, bool On)
{
	bool Result = false;
	if (r >= TC_RateCount())
	{
		Serial.println(F("TC: no such product"));
	}
	else if (!On && Sensor[r].ControlType == Fan_ct)
	{
		Serial.println(F("TC: a fan is always in auto"));
	}
	else
	{
		if (On != AutoOn[r])
		{
			TC_ManualPWM[r] = 0;
			if (!On && !TC_IsValveType(r))
			{
				float pwm = constrain(Sensor[r].PWM, 0.0f, 255.0f);
				TC_ManualPWM[r] = static_cast<int16_t>(pwm);
			}
			AutoOn[r] = On;
		}
		Serial.print(F("TC: product "));
		Serial.print(r + 1);
		Serial.println(On ? F(" auto") : F(" manual"));
		Result = true;
	}
	return Result;
}

// the operator's manual PWM, clamped as RC's ManualPWM (valve -255 to 255, motor 0 to 255)
void TC_SetManualPWM(uint8_t r, int16_t PWM)
{
	if (r < TCmaxRates)
	{
		int16_t Low = TC_IsValveType(r) ? -255 : 0;
		if (PWM < Low) PWM = Low;
		if (PWM > 255) PWM = 255;
		TC_ManualPWM[r] = PWM;
	}
}

// ---- section switches, Auto Sec, auto / manual for all products (§ 17, batch 15b) ----

// the sections on before the master gate (Terminal mode): auto = the TC's sections the operator hasn't switched off;
// manual = every configured section not switched off, whatever the TC says (Board_Auto_Manual_Sections_Design.md B5)
void TC_SwitchedSections(byte& Lo, byte& Hi)
{
	uint16_t Wanted = static_cast<uint16_t>(TC_SectionLo | (static_cast<uint16_t>(TC_SectionHi) << 8));
	if (!TC_AutoSections) Wanted = (TCset.SectionCount >= 16) ? 0xFFFF : static_cast<uint16_t>((1U << TCset.SectionCount) - 1);
	Wanted &= TC_AllowedSections();		// a section some product's keys allow (P5 C2)
	Lo = Wanted & 0xFF;
	Hi = (Wanted >> 8) & 0xFF;
}

// ---- prime (Prime_Isobus_Design.md): the board primes on its own, under any TC ----
const uint8_t TC_PRIME_END_NONE = 0;
const uint8_t TC_PRIME_END_TIME = 1;
const uint8_t TC_PRIME_END_MOVING = 2;
const uint8_t TC_PRIME_END_MASTER = 3;
const uint8_t TC_PRIME_END_CAL = 4;
const uint8_t TC_PRIME_END_BUTTON = 5;
// arming (Prime_Isobus_Design.md § 9): Prime with master off arms it, master on starts it; one shot, 30 s
const uint8_t TC_PRIME_DISARM_TIME = 6;
const uint8_t TC_PRIME_DISARM_BUTTON = 7;
const uint8_t TC_PRIME_DISARM_CAL = 8;
const uint8_t TC_PRIME_NOT_STARTED = 9;		// master came on while armed, the start was refused (TC_PrimeRefusal says why)
const uint32_t TC_PrimeArmMs = 30000;
bool TC_PrimeArmed = false;
uint32_t TC_PrimeArmedAt = 0;
const char* TC_PrimeRefusal = "";
const float TC_PrimeStoppedKmh = 0.1f;		// below this the machine is stopped (RC's StartPrime / Props.Speed_KMH)
const uint32_t TC_PrimeMovingMs = 1000;		// moving this long ends prime (RC: 5 ticks of 200 ms)
bool TC_PrimeOn = false;
uint32_t TC_PrimeLastTick = 0;
uint32_t TC_PrimeCountedMs = 0;				// on time used; with end on movement, only while below the end speed (RC's TimerCount)
uint32_t TC_PrimeMovingFor = 0;				// at or above the end speed this long (RC's MovingTicks)
uint8_t TC_PrimeEndReason = TC_PRIME_END_NONE;	// why it ended last, until the VT takes it (TC_PrimeTakeEndReason)

// the sections prime turns on (P1): every one not switched off on the VT, whatever the TC says
uint16_t TC_PrimeSections()
{
	uint16_t all = (TCset.SectionCount >= 16) ? 0xFFFF : static_cast<uint16_t>((1U << TCset.SectionCount) - 1);
	return all & TC_AllowedSections();		// P5 C2
}

// § 12 B6, P5 G3: product p's width that prime turns on, m (a bypass prime's target: the flow its cells will need when
// they open): its cells on the sections prime turns on, with their switch and the product switch on. 0 without a bypass.
float TC_PrimeWidthM(uint8_t p)
{
	float Result = 0.0f;
	if (TC_RowUsed(p) && TC_HasBypass(p) && TC_KeyOn(TCrw.Row[p].ProductKey))
	{
		uint16_t on = TC_PrimeSections();
		for (uint8_t i = 0; i < TCset.SectionCount && i < TCmaxSections; i++)
		{
			if (bitRead(on, i) && TC_KeyOn(TCrw.Row[p].Key[i])) Result += TCset.SectionWidthMm[i] * 0.001f;
		}
	}
	return Result;
}

// P5 G2: a bypass prime started while an enabled product has no bypass, until the VT takes it (the app's
// "Not primed (no bypass)")
bool TC_PrimeSkipNote = false;
bool TC_PrimeTakeSkipNote()
{
	bool Result = TC_PrimeSkipNote;
	TC_PrimeSkipNote = false;
	return Result;
}

// § 12 B9: the speed that ends prime on movement; a bypass prime at most 2 km/h (its sections are shut)
float TC_PrimeEndKmh()
{
	float Result = TCset.PrimeEndSpeedKmh;
	if (TCset.PrimeBypass == 1 && Result > TC_PrimeBypassMaxEndKmh) Result = TC_PrimeBypassMaxEndKmh;
	return Result;
}

// the Prime button (§ 4): nullptr = started, else why not
const char* TC_StartPrime()
{
	const char* Result = nullptr;
	if (!MasterOn) Result = "Master off";
	else if (TC_CalRunning) Result = "Stop calibration first";
	else if (SPEED_GetKmh() >= TC_PrimeStoppedKmh) Result = "Moving";
	else if (TC_PrimeSections() == 0) Result = "No sections on";
	else if (TCset.PrimeRatePct == 0) Result = "Prime rate 0 %";	// backup: the page and Save take 1-100 %
	else if (TCset.PrimeBypass == 1 && !TC_HasBypassRelay()) Result = "No bypass relay";	// § 12 B4
	else
	{
		if (TCset.PrimeBypass == 1) TC_TankUpdate(true);	// § 12.5: the pulses so far count as before the bypass prime
		if (TCset.PrimeBypass == 1)
		{
			for (uint8_t p = 0; p < TCmaxRates; p++)
			{
				if (TC_RowUsed(p) && !TC_HasBypass(p)) TC_PrimeSkipNote = true;		// P5 G2
			}
		}
		TC_PrimeOn = true;
		TC_PrimeLastTick = millis();
		TC_PrimeCountedMs = 0;
		TC_PrimeMovingFor = 0;
		TC_PrimeEndReason = TC_PRIME_END_NONE;
		Serial.println(F("TC: prime on"));
	}
	return Result;
}

void TC_StopPrime(uint8_t reason)
{
	if (TC_PrimeOn)
	{
		if (TC_PrimeBypassing()) TC_TankUpdate(true);	// § 12.5: the pulses so far are the bypass prime's
		TC_PrimeOn = false;
		TC_PrimeEndReason = reason;
		Serial.print(F("TC: prime off, reason "));
		Serial.println(reason);
	}
}

// the Prime button (§ 4, § 9): priming -> stop; armed -> disarm; master off -> arm; master on -> start.
// nullptr = done, else why not
const char* TC_PressPrime()
{
	const char* Result = nullptr;
	if (TC_PrimeOn)
	{
		TC_StopPrime(TC_PRIME_END_BUTTON);
	}
	else if (TC_PrimeArmed)
	{
		TC_PrimeArmed = false;
		TC_PrimeEndReason = TC_PRIME_DISARM_BUTTON;
		Serial.println(F("TC: prime disarmed"));
	}
	else if (!MasterOn)
	{
		// checked when master comes on (stopped, no calibration, a section on), not now
		TC_PrimeArmed = true;
		TC_PrimeArmedAt = millis();
		TC_PrimeEndReason = TC_PRIME_END_NONE;
		Serial.println(F("TC: prime armed, waiting for master"));
	}
	else
	{
		Result = TC_StartPrime();
	}
	return Result;
}

// seconds the arming has left, rounded up (the VT's text)
uint16_t TC_PrimeArmSecondsLeft()
{
	uint32_t used = millis() - TC_PrimeArmedAt;
	uint32_t left = (used < TC_PrimeArmMs) ? TC_PrimeArmMs - used : 0;
	return static_cast<uint16_t>((left + 999) / 1000);
}

// from TC_Update, before the sections are gated: an armed prime starts on master on (§ 9); prime ends on master off,
// a calibration run, time or movement (§ 4)
void TC_PrimeUpdate()
{
	if (TC_PrimeArmed)
	{
		if (TC_CalRunning)
		{
			TC_PrimeArmed = false;
			TC_PrimeEndReason = TC_PRIME_DISARM_CAL;
		}
		else if (MasterOn)
		{
			// any master on (the VT key or the work switch); one shot either way
			TC_PrimeArmed = false;
			const char* error = TC_StartPrime();
			if (error != nullptr)
			{
				TC_PrimeRefusal = error;
				TC_PrimeEndReason = TC_PRIME_NOT_STARTED;
				Serial.print(F("TC: armed prime not started: "));
				Serial.println(error);
			}
		}
		else if (millis() - TC_PrimeArmedAt >= TC_PrimeArmMs)
		{
			TC_PrimeArmed = false;
			TC_PrimeEndReason = TC_PRIME_DISARM_TIME;
			Serial.println(F("TC: prime disarmed (30 s)"));
		}
	}
	if (TC_PrimeOn)
	{
		uint32_t now = millis();
		uint32_t elapsed = now - TC_PrimeLastTick;
		TC_PrimeLastTick = now;
		if (!MasterOn)
		{
			TC_StopPrime(TC_PRIME_END_MASTER);
		}
		else if (TC_CalRunning)
		{
			TC_StopPrime(TC_PRIME_END_CAL);
		}
		else
		{
			// a bypass prime always ends on movement (§ 12), at most at 2 km/h (TC_PrimeEndKmh)
			bool endOnMove = (TCset.PrimeEndOnMove == 1) || (TCset.PrimeBypass == 1);
			if (endOnMove)
			{
				if (SPEED_GetKmh() >= TC_PrimeEndKmh()) TC_PrimeMovingFor += elapsed;
				else TC_PrimeMovingFor = 0;
			}
			// ending on movement, the on time counts whenever the speed is below the end speed (crawling uses it up),
			// paused only during the moving check
			if (!endOnMove || TC_PrimeMovingFor == 0) TC_PrimeCountedMs += elapsed;

			if (endOnMove && TC_PrimeMovingFor >= TC_PrimeMovingMs)
			{
				TC_StopPrime(TC_PRIME_END_MOVING);	// TC control carries on with master on
			}
			else if (TC_PrimeCountedMs >= static_cast<uint32_t>(TCset.PrimeTimeS) * 1000UL)
			{
				TC_StopPrime(TC_PRIME_END_TIME);
			}
		}
	}
}

// seconds of on time left, rounded up (the VT's countdown)
uint16_t TC_PrimeSecondsLeft()
{
	uint32_t total = static_cast<uint32_t>(TCset.PrimeTimeS) * 1000UL;
	uint32_t left = (TC_PrimeCountedMs < total) ? total - TC_PrimeCountedMs : 0;
	return static_cast<uint16_t>((left + 999) / 1000);
}

// why prime ended last, once (the VT's message); TC_PRIME_END_NONE when there is nothing new
uint8_t TC_PrimeTakeEndReason()
{
	uint8_t Result = TC_PrimeEndReason;
	TC_PrimeEndReason = TC_PRIME_END_NONE;
	return Result;
}

// the speed a bin's target uses (T4): while priming and stopped the prime speed x prime % (RC's Props.Speed_KMH:
// the rate is proportional to speed), else the real speed. Area, the actual rate and DDI 116 keep the real speed (D3).
float TC_TargetSpeedKmh()
{
	float Result = SPEED_GetKmh();
	if (TC_PrimeOn && Result < TC_PrimeStoppedKmh) Result = TCset.PrimeSpeedKmh * TCset.PrimeRatePct / 100.0f;
	return Result;
}

// the Prime page's Save (Prime_Isobus_Design.md V4): all or nothing, not while priming
const char* TC_SetPrime(uint8_t Pct, float SpeedKmh, uint16_t TimeS, uint8_t EndOnMove, float EndKmh, uint8_t Show, uint8_t Bypass)
{
	const char* Result = nullptr;
	if (TC_PrimeOn) Result = "Stop prime first";
	else if (Pct < TC_PrimeMinPct || Pct > TC_PrimeMaxPct) Result = "Rate % out of range";	// 1-100
	else if (!(SpeedKmh >= TC_CalMinSpeed && SpeedKmh <= TC_CalMaxSpeed)) Result = "Speed out of range";
	else if (TimeS > TC_PrimeMaxTimeS) Result = "Time out of range";
	else if (!(EndKmh >= TC_PrimeMinEndKmh && EndKmh <= TC_PrimeMaxEndKmh)) Result = "End speed out of range";
	else
	{
		TCset.PrimeRatePct = Pct;
		TCset.PrimeSpeedKmh = SpeedKmh;
		TCset.PrimeTimeS = TimeS;
		TCset.PrimeBypass = Bypass ? 1 : 0;
		TCset.PrimeEndOnMove = (EndOnMove || Bypass) ? 1 : 0;	// § 12 B10: bypass needs end on movement, kept here too
		TCset.PrimeEndSpeedKmh = EndKmh;
		TCset.PrimeShowButton = Show ? 1 : 0;
		TC_SaveSettings();
		Serial.println(F("TC: prime settings saved"));
	}
	return Result;
}

// the master and section switches gate the TC's sections; while priming, every section not switched off (T3)
void TC_GateSections()
{
	byte SwLo, SwHi;
	TC_SwitchedSections(SwLo, SwHi);
	uint16_t on = TC_PrimeOn ? TC_PrimeSections() : static_cast<uint16_t>(SwLo | (static_cast<uint16_t>(SwHi) << 8));
	// § 12 B5: a bypass prime keeps the sections shut; the Bypass relay then opens by its own rule (no section on)
	if (!MasterOn || TC_PrimeBypassing()) on = 0;
	RelayLo = on & 0xFF;
	RelayHi = (on >> 8) & 0xFF;
}

// P6 D, from TC_Update after TC_GateSections: the distance, a changed state recorded where it happened, and each
// product's state its offset back
void TC_UpdateDelay()
{
	uint32_t now = millis();
	uint32_t elapsed = now - TC_DelayLast;
	TC_DelayLast = now;
	if (elapsed > 1000) elapsed = 1000;		// first pass, or a long stall
	float kmh = SPEED_GetKmh();
	bool stopped = (kmh < TC_PrimeStoppedKmh);
	uint16_t Sections = static_cast<uint16_t>(RelayLo | (static_cast<uint16_t>(RelayHi) << 8));

	// master off while stopped: every product off, and it stays off when the machine drives on with master off
	if (MasterOn) TC_DelayHalted = false;
	else if (stopped) TC_DelayHalted = true;
	bool source = SPEED_HasSource();
	TC_DelayLive = TC_DelayHalted || !source;

	if (!source)
	{
		TC_RestartDelay(Sections);		// no distance to go by: the record goes on from the state now
	}
	else if (!TC_CalRunning)
	{
		if (!stopped && !SPEED_Reversing()) TC_DelayDistance += static_cast<double>(kmh) / 3.6 * elapsed / 1000.0;
		if (TC_DelayCount == 0) TC_RestartDelay(0);
		uint8_t newest = (TC_DelayFirst + TC_DelayCount - 1) % TC_DelayMax;
		if (TC_DelayRecord[newest].Sections != Sections || TC_DelayRecord[newest].KeyOff != TC_KeyOff)
		{
			// at the same spot (stopped) the last state replaces the one before
			if (TC_DelayRecord[newest].At < TC_DelayDistance)
			{
				if (TC_DelayCount < TC_DelayMax) TC_DelayCount++;
				else TC_DelayFirst = (TC_DelayFirst + 1) % TC_DelayMax;
				newest = (newest + 1) % TC_DelayMax;
			}
			TC_DelayRecord[newest].At = TC_DelayDistance;
			TC_DelayRecord[newest].Sections = Sections;
			TC_DelayRecord[newest].KeyOff = TC_KeyOff;
		}
		for (uint8_t p = 0; p < TCmaxRates; p++)
		{
			double at = TC_DelayDistance - TCof.OffsetMm[p] * 0.001;
			uint8_t back = 0;		// from the newest to the entry in force there; the oldest when it is older than all
			while (back + 1 < TC_DelayCount && TC_DelayRecord[(TC_DelayFirst + TC_DelayCount - 1 - back) % TC_DelayMax].At > at) back++;
			uint8_t found = (TC_DelayFirst + TC_DelayCount - 1 - back) % TC_DelayMax;
			TC_DelaySections[p] = TC_DelayRecord[found].Sections;
			TC_DelayKeyOff[p] = TC_DelayRecord[found].KeyOff;
		}
	}
}

// key i (0-based) switched on / off on the VT (P5 C1): every cell and product key with key i + 1 follows it. Off: held
// off on the board at once, and a section no product can use then is off in AOG; on: back to AOG's auto, or turned on
// in AOG with manual sections (Q1: the board waits for AOG)
bool TC_SetKey(uint8_t i, bool On)
{
	bool Result = false;
	if (i >= TC_KeyCount())
	{
		Serial.println(F("TC: no such switch"));	// P5 R11
	}
	else
	{
		if (On) bitClear(TC_KeyOff, i); else bitSet(TC_KeyOff, i);
		TC_LinkChanged = true;
		Serial.print(F("TC: switch "));
		Serial.print(i + 1);
		Serial.println(On ? F(" switched on") : F(" switched off"));
		Result = true;
	}
	return Result;
}

// ---- section count and widths on the VT (Group3_Step2 design § 24, S1) ----
// The board is the authority: under any ISO TC its DDOP sections are what the TC uses for section control and
// coverage. A change is saved (TCsettings, same shape) and re-uploads the DDOP. Refused with master on or during a
// calibration run; returns why, nullptr = done.
// widths in mm (§ 27 M3): TC_MaxSectionWidthMm at the top

const char* TC_SectionEditRefused()
{
	const char* Result = nullptr;
	if (TC_CalRunning) Result = "Stop calibration first";
	else if (MasterOn) Result = "Master off first";
	else if (TC_AnyMaster()) Result = "Still applying: wait";	// P6 D
	return Result;
}

// every product's distance behind the front-most one, mm, at once (P6 D). Refused as a section edit.
const char* TC_SetOffsets(const uint16_t* OffsetMm)
{
	const char* Result = TC_SectionEditRefused();
	for (uint8_t p = 0; p < TCmaxRates && Result == nullptr; p++)
	{
		if (OffsetMm[p] > TC_MaxOffsetMm) Result = "Offset 0 to 30 m (98.4 ft)";
	}
	if (Result == nullptr)
	{
		memcpy(TCof.OffsetMm, OffsetMm, sizeof(TCof.OffsetMm));
		EEPROM.put(TC_OffsetsAddr, TCof);
		Serial.print(F("TC: offsets, m behind:"));
		for (uint8_t p = 0; p < TC_RateCount(); p++)
		{
			Serial.print(F(" "));
			Serial.print(TCof.OffsetMm[p] * 0.001f, 2);
		}
		Serial.println();
	}
	return Result;
}

const char* TC_SetSectionCount(uint8_t Count)
{
	const char* Result = TC_SectionEditRefused();
	if (Result == nullptr)
	{
		if (Count < 1 || Count > TCmaxSections) Result = "1 to 16 sections";
		else if (Count != TCset.SectionCount)
		{
			TCset.SectionCount = Count;
			// keys past the new key count are cleared (a later larger count starts them on)
			TC_TrimKeys();
			TC_LinkChanged = true;
			TC_GeometryChanged();
			Serial.print(F("TC: section count "));
			Serial.println(Count);
		}
	}
	return Result;
}

const char* TC_SetSectionWidth(uint8_t s, uint16_t Mm)
{
	const char* Result = TC_SectionEditRefused();
	if (Result == nullptr)
	{
		if (s >= TCmaxSections) Result = "No such section";
		else if (Mm < 1 || Mm > TC_MaxSectionWidthMm) Result = "Width 1 to 2000 cm";
		else if (Mm != TCset.SectionWidthMm[s])
		{
			TCset.SectionWidthMm[s] = Mm;
			TC_GeometryChanged();
			Serial.print(F("TC: section "));
			Serial.print(s + 1);
			Serial.print(F(" width "));
			Serial.print(Mm);
			Serial.println(F(" mm"));
		}
	}
	return Result;
}

// every section (also those past the count) the same width
const char* TC_SetAllWidths(uint16_t Mm)
{
	const char* Result = TC_SectionEditRefused();
	if (Result == nullptr)
	{
		if (Mm < 1 || Mm > TC_MaxSectionWidthMm) Result = "Width 1 to 2000 cm";
		else
		{
			bool Changed = false;
			for (uint8_t s = 0; s < TCmaxSections; s++)
			{
				if (TCset.SectionWidthMm[s] != Mm)
				{
					TCset.SectionWidthMm[s] = Mm;
					Changed = true;
				}
			}
			if (Changed) TC_GeometryChanged();
			Serial.print(F("TC: all section widths "));
			Serial.print(Mm);
			Serial.println(F(" mm"));
		}
	}
	return Result;
}

// ISOBUS_Relay_Types_Design.md § 4.3: the Relays page's Save, every relay's type and section at once. Refused with
// master on or during a calibration run (as the sections); the outputs follow on the next CheckRelays.
const char* TC_SetRelays(const uint8_t* Types, const uint8_t* Sections)
{
	const char* Result = TC_SectionEditRefused();
	if (Result == nullptr)
	{
		for (uint8_t i = 0; i < TC_RELAYS && Result == nullptr; i++)
		{
			if (!TC_RelayTypeValid(Types[i])) Result = "Unknown relay type";
			else if (Sections[i] >= TC_MaxOutput) Result = "Output 1 to 16";
		}
		if (Result == nullptr)
		{
			memcpy(TCset.RelayType, Types, sizeof(TCset.RelayType));
			memcpy(TCset.RelaySection, Sections, sizeof(TCset.RelaySection));
			TC_SaveSettings();
			Serial.print(F("TC: relays"));
			for (uint8_t i = 0; i < TC_RELAYS; i++)
			{
				Serial.print(' ');
				Serial.print(TCset.RelayType[i]);
				Serial.print('/');
				Serial.print(TCset.RelaySection[i] + 1);
			}
			Serial.println();
		}
	}
	return Result;
}

// Auto Sec: auto (the TC's sections) or manual (every section switched on). ByTC = a 160 command from the TC; the
// VT shows "(TC)" then (V2). A change is reported to the TC as DDI 160, whoever made it (B4)
bool TC_SetAutoSections(bool On, bool ByTC)
{
	if (On != TC_AutoSections)
	{
		TC_AutoSections = On;
		TC_LinkChanged = true;
		if (ByTC) TC_AutoSecByTC = On ? 1 : 2;
		if (ISOBUStc->get_is_connected()) ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BOOM, static_cast<std::uint16_t>(isobus::DataDescriptionIndex::SectionControlState));
	}
	Serial.print(On ? F("TC: sections auto") : F("TC: sections manual"));
	Serial.println(ByTC ? F(" (TC)") : F(""));
	return true;
}


// products other than fans (a fan is always auto): 0 all auto, 1 all manual, 2 mixed; all auto with none
uint8_t TC_RateAutoState()
{
	uint8_t Auto = 0;
	uint8_t Manual = 0;
	for (uint8_t r = 0; r < TC_RateCount(); r++)
	{
		if (Sensor[r].ControlType != Fan_ct)
		{
			if (AutoOn[r]) Auto++; else Manual++;
		}
	}
	uint8_t Result = 0;
	if (Manual > 0) Result = (Auto > 0) ? 2 : 1;
	return Result;
}

// one key for all products, as RC's Auto / Manual button: all auto -> all manual, otherwise all auto
bool TC_ToggleAutoAll()
{
	bool ToAuto = (TC_RateAutoState() != 0);
	for (uint8_t r = 0; r < TC_RateCount(); r++)
	{
		if (Sensor[r].ControlType != Fan_ct) TC_SetAuto(r, ToAuto);
	}
	return true;
}

// the operator's rate for a product, per ha; also the default rate (DDI 3 / 8 / 13, process data on change, § 7.3):
// a TC that subscribed gets the new value at once, no DDOP re-upload
void TC_SetOperatorRate(uint8_t r, float Rate)
{
	if (r < TCmaxRates && Rate >= 0.0f && Rate <= TC_MaxOperatorRate)
	{
		if (Rate != TCset.OperatorRate[r])
		{
			TCset.OperatorRate[r] = Rate;
			TC_SaveSettings();
#if TC_RX_DDIS
			if (TC_DefaultOn && TC_IsBin(r) && ISOBUStc->get_is_connected()) ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BIN_BASE + r, TCset.RateDDI[r] + 2);
#endif
		}
		Serial.print(F("TC: operator rate "));
		Serial.print(r + 1);
		Serial.print(F(": "));
		Serial.print(Rate, 2);
		Serial.println(TC_RateUnit(r));
	}
	else
	{
		Serial.println(F("TC: operator rate out of range"));
	}
}

// + / - held in auto (Board_Auto_Manual_Sections_Design.md § 4.6, V4): the base rate x or / (1 + 0.025 x step) in RAM
// only; TC_SaveOperatorRate stores it once, on release. A base rate of 0 starts at Start (1 in the shown unit)
void TC_StepOperatorRate(uint8_t r, int8_t Dir, uint8_t Step, float Start)
{
	if (r < TCmaxRates)
	{
		float Rate = TCset.OperatorRate[r];
		float Factor = 1.0f + 0.025f * Step;
		if (Rate <= 0.0f) Rate = (Dir > 0) ? Start : 0.0f;
		else Rate = (Dir > 0) ? Rate * Factor : Rate / Factor;
		if (Rate > TC_MaxOperatorRate) Rate = TC_MaxOperatorRate;
		TCset.OperatorRate[r] = Rate;
	}
}

// the held base rate stored, and sent to a TC as the default rate (as TC_SetOperatorRate)
void TC_SaveOperatorRate(uint8_t r)
{
	if (r < TCmaxRates)
	{
		TC_SaveSettings();
#if TC_RX_DDIS
		if (TC_DefaultOn && TC_IsBin(r) && ISOBUStc->get_is_connected()) ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BIN_BASE + r, TCset.RateDDI[r] + 2);
#endif
		Serial.print(F("TC: operator rate "));
		Serial.print(r + 1);
		Serial.print(F(": "));
		Serial.print(TCset.OperatorRate[r], 2);
		Serial.println(TC_RateUnit(r));
	}
}

#if TC_RX_DDIS
// 158 as reported: the TC asked for 1, the operator hasn't turned VR off and the product is enabled (§ 7.3). A change is
// reported. Answer = called for the TC's own 158 command.
void TC_UpdateRx(uint8_t r, bool Answer)
{
	// disabled on the VT = 3, not installed (§ 7.3): the product isn't in use, so RC shows no refusal for it
	uint8_t NewRx = (TC_NotInstalled[r] || !TC_ProductOn(r)) ? 3 : ((TC_RxRequest[r] && !TCset.VrOff[r]) ? 1 : 0);
	bool Changed = NewRx != TC_Rx[r];
	// Q-a: on the TC's own 158 = 1 the setpoint resets and the TC sends it straight after. When the operator turns
	// VR back on the TC sends nothing (AOG-TC, bench 2026-11-27), so the TC's latest rate, kept while 158 = 0, applies.
	if (Answer && NewRx == 1 && TC_Rx[r] != 1) TC_TargetRate[r] = 0.0f;
	TC_Rx[r] = NewRx;
	if (Changed)
	{
		Serial.print(F("TC: bin "));
		Serial.print(r);
		Serial.print(F(" 158 = "));
		Serial.println(NewRx);
	}
	if ((Changed || Answer) && TC_IsBin(r) && ISOBUStc->get_is_connected())
	{
		ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BIN_BASE + r, DDI_RX_STATE);	// reported even when unchanged: an answer
		ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BIN_BASE + r, DDI_RX_MODE);
	}
}

// the operator's VR choice for a product: off holds 158 at 0 (the TC's 158 = 1 refused, D2)
void TC_SetVrOff(uint8_t r, bool Off)
{
	if (r < TCmaxRates)
	{
		if ((Off ? 1 : 0) != TCset.VrOff[r])
		{
			TCset.VrOff[r] = Off ? 1 : 0;
			TC_SaveSettings();
		}
		Serial.print(F("TC: bin "));
		Serial.print(r);
		Serial.println(Off ? F(" VR off (operator rate)") : F(" VR on"));
		TC_UpdateRx(r, false);
	}
}
#endif

// the rate the bin applies, per ha: the TC's while it commands with 158 = 1, else the operator's
float TC_EffectiveRate(uint8_t r)
{
	float Result = TCset.OperatorRate[r];
#if TC_RX_DDIS
	// the TC's setpoint whatever 287 says (287 only labels it, ISO / Rx_HandBack_vs_OffMap_Design.md § 6); at 287 = 2 it is
	// our live default rate (§ 7.2)
	if (TC_InCommand && TC_Rx[r] == 1) Result = TC_TargetRate[r];
#else
	if (TC_InCommand) Result = TC_TargetRate[r];	// legacy implement: the TC's rate always
#endif
	return Result;
}

float TC_ActiveWidthM()
{
	float Result = 0.0f;
	for (uint8_t i = 0; i < TCset.SectionCount; i++)
	{
		bool on = (i < 8) ? bitRead(RelayLo, i) : bitRead(RelayHi, i - 8);
		if (on) Result += TCset.SectionWidthMm[i] * 0.001f;
	}
	return Result;
}

// the width the target uses: the sections on, or during a bypass prime (sections shut) the sections it primes for
// (Prime_Isobus_Design.md § 12 B6)
float TC_TargetWidthM(uint8_t r)
{
	return TC_PrimeBypassing() ? TC_PrimeWidthM(r) : TC_ProductWidthM(r, false);	// the product's own groups on (P5 B1); P5 G3
}

// metered units per minute: the bin's rate (litres, kg or seeds per ha) x metered units per ISO unit
// x ha per minute; 0 until the units are set. The VT build adds the minimum flow (§ 21 P5): with master on, a
// section on, moving and a rate, the target is never below it (RC's floor in 32500 needs ProductOn: ha/min > 0).
float TC_TargetUPM(uint8_t r)
{
	float Result = 0.0f;
	float speedKmh = TC_TargetSpeedKmh();	// the prime speed while priming and stopped (Prime_Isobus_Design.md T4)
	float widthM = TC_TargetWidthM(r);		// a bypass prime: the sections that will open (§ 12 B6)
	float Rate = TC_EffectiveRate(r);
	if (TC_ProductMaster(r) && TC_ProductOn(r) && Rate > 0.0f && TCset.UnitsPerISO[r] > 0.0f && speedKmh > 0.05f && widthM > 0.01f)
	{
		Result = (Rate * TCset.UnitsPerISO[r] * speedKmh * widthM) / 600.0f;
		float Floor = TC_MinUPM(r, Rate, widthM);
		if (Result < Floor) Result = Floor;
	}
	return Result;
}

// the minimum flow floor sets the target now (TC_TargetUPM's calculation): it is above the rate's flow (§ 23 status)
bool TC_MinActive(uint8_t r)
{
	bool Result = false;
	float speedKmh = TC_TargetSpeedKmh();	// as TC_TargetUPM
	float widthM = TC_TargetWidthM(r);
	float Rate = TC_EffectiveRate(r);
	if (r < TCmaxRates && TC_ProductMaster(r) && Rate > 0.0f && TCset.UnitsPerISO[r] > 0.0f && speedKmh > 0.05f && widthM > 0.01f)
	{
		float FromRate = (Rate * TCset.UnitsPerISO[r] * speedKmh * widthM) / 600.0f;
		Result = (TC_MinUPM(r, Rate, widthM) > FromRate);
	}
	return Result;
}

// litres, kg or seeds per ha actually applied by the bin, the inverse of TC_TargetUPM
float TC_ActualRate(uint8_t r)
{
	float Result = 0.0f;
	float speedKmh = SPEED_GetKmh();
	float widthM = TC_ProductWidthM(r, false);	// P5 B2
	if (r < TC_RateCount() && TCset.UnitsPerISO[r] > 0.0f && speedKmh > 0.05f && widthM > 0.01f)
	{
		Result = (Sensor[r].UPM * 600.0f) / (speedKmh * widthM * TCset.UnitsPerISO[r]);
	}
	return Result;
}

// ---- calibration (§ 20, several products at once § 20.6) ----

// every section's width, m (RC's TotalWidth: calibration targets the full width)
float TC_FullWidthM()
{
	float Result = 0.0f;
	for (uint8_t i = 0; i < TCset.SectionCount; i++) Result += TCset.SectionWidthMm[i] * 0.001f;
	return Result;
}

// step 1's target in L, kg or seeds per minute: base rate x full width x test speed / 600 (RC's Constant UPM)
float TC_CalTargetPerMin(uint8_t r)
{
	float Result = 0.0f;
	if (r < TCmaxRates) Result = TCset.OperatorRate[r] * TC_ProductWidthM(r, true) * TCset.CalSpeedKmh / 600.0f;	// the product's own cells (P5 B4)
	return Result;
}

// the measured flow in L, kg or seeds per minute
float TC_CalActualPerMin(uint8_t r)
{
	float Result = 0.0f;
	if (r < TC_RateCount() && TCset.UnitsPerISO[r] > 0.0f) Result = Sensor[r].UPM / TCset.UnitsPerISO[r];
	return Result;
}

// a product's pulses since its Start: live while it runs, kept after it stops
uint32_t TC_CalPulseCount(uint8_t r)
{
	uint32_t Result = 0;
	if (r < TCmaxRates)
	{
		Result = TC_CalPulsesP[r];
		if (TC_CalRunP[r]) Result = Sensor[r].TotalPulses - TC_CalStartPulsesP[r];
	}
	return Result;
}

// the catch the product's current meter cal expects, L, kg or seeds
float TC_CalExpected(uint8_t r)
{
	float Result = 0.0f;
	if (r < TCmaxRates && Sensor[r].MeterCal > 0.0f && TCset.UnitsPerISO[r] > 0.0f) Result = (TC_CalPulseCount(r) / Sensor[r].MeterCal) / TCset.UnitsPerISO[r];
	return Result;
}

// pulses per metered unit from the product's catch, 0 until a catch is entered
float TC_CalNewCal(uint8_t r)
{
	float Result = 0.0f;
	if (r < TCmaxRates && TC_CalMeasuredP[r] > 0.0f && TCset.UnitsPerISO[r] > 0.0f && TC_CalPulseCount(r) > 0)
	{
		Result = TC_CalPulseCount(r) / (TC_CalMeasuredP[r] * TCset.UnitsPerISO[r]);
	}
	return Result;
}

// a fan isn't calibrated (as RC)
bool TC_CalCanSelect(uint8_t r)
{
	return r < TC_RateCount() && Sensor[r].ControlType != Fan_ct;
}

// the calibration overview opens (Setup page Cal): refused with master on. Selections, pulses and catches start empty.
const char* TC_CalOpen()
{
	const char* Result = nullptr;
	if (MasterOn) Result = "Turn master off first";
	else if (TC_AnyMaster()) Result = "Still applying: wait";	// P6 D
	else
	{
		TC_CalActive = true;
		TC_CalBin = -1;
		for (uint8_t r = 0; r < TCmaxRates; r++)
		{
			TC_CalSelected[r] = false;
			TC_CalPulsesP[r] = 0;
			TC_CalMeasuredP[r] = 0.0f;
		}
		TC_CalEvent = TC_CAL_EVENT_NONE;
		Serial.println(F("TC: calibration open"));
	}
	return Result;
}

// a product's run ends: its outputs to 0, its pulses kept
void TC_CalStopProduct(uint8_t r)
{
	if (r < TCmaxRates && TC_CalRunP[r])
	{
		TC_TankUpdate(true);	// the pulses so far are the run's (Outstanding_Items A5 5a)
		TC_CalPulsesP[r] = Sensor[r].TotalPulses - TC_CalStartPulsesP[r];
		TC_CalRunP[r] = false;
		AutoOn[r] = TC_CalAutoWasP[r];
		Sensor[r].ManualAdjust = 0;
		Sensor[r].TargetUPM = 0.0f;
		Serial.print(F("TC: calibration product "));
		Serial.print(r + 1);
		Serial.print(F(" stopped, pulses "));
		Serial.println(TC_CalPulsesP[r]);
	}
}

// the run ends when no product is left running: outputs off, master off (back to normal Terminal control)
void TC_CalEndIfDone()
{
	bool any = false;
	for (uint8_t r = 0; r < TCmaxRates; r++) any = any || TC_CalRunP[r];
	if (TC_CalRunning && !any)
	{
		TC_CalRunning = false;
		MasterOn = false;
		Serial.println(F("TC: calibration run ended"));
	}
}

// Stop: every product
void TC_CalStop()
{
	for (uint8_t r = 0; r < TCmaxRates; r++) TC_CalStopProduct(r);
	TC_CalEndIfDone();
}

// the overview left (also the VT lost): a run stops
void TC_CalClose()
{
	TC_CalStop();
	TC_CalActive = false;
	TC_CalBin = -1;
}

// the product shown on the product calibration page (Lock, Cal PWM, Measured, Save act on it)
bool TC_CalShow(uint8_t r)
{
	bool Result = false;
	if (TC_CalActive && TC_CalCanSelect(r))
	{
		TC_CalBin = r;
		Result = true;
	}
	return Result;
}

// a product selected for the run (RC's power button); not while running, not a fan
const char* TC_CalSelect(uint8_t r, bool On)
{
	const char* Result = nullptr;
	if (!TC_CalActive) Result = "Open calibration first";
	else if (TC_CalRunning) Result = "Stop first";
	else if (!TC_CalCanSelect(r)) Result = "No calibration for a fan";
	else TC_CalSelected[r] = On;
	return Result;
}

// why product r can't start, nullptr = it can
const char* TC_CalStartError(uint8_t r)
{
	const char* Result = nullptr;
	bool step2 = TCset.CalLocked[r];
	if (TCset.UnitsPerISO[r] <= 0.0f) Result = "No units: Update Modules";
	else if (Sensor[r].MeterCal <= 0.0f) Result = "No meter cal";
	else if (!step2 && TC_CalTargetPerMin(r) <= 0.0f) Result = "Set the base rate";
	else if (step2 && !TC_IsValveType(r) && TCset.CalPWM[r] == 0) Result = "Enter Cal PWM";	// a motor would not run (RC: lgCalEnterPWM)
	return Result;
}

// Start: every selected product runs its own step (step 1 when not locked, else the catch test). Every selected
// product is checked first; if one can't start nothing starts and the reason names it ("P2: Enter Cal PWM").
const char* TC_CalStart()
{
	static char Message[32];
	const char* Result = nullptr;
	uint8_t selected = 0;
	for (uint8_t r = 0; r < TC_RateCount(); r++)
	{
		if (TC_CalSelected[r] && TC_CalCanSelect(r)) selected++;
	}
	if (!TC_CalActive) Result = "Open calibration first";
	else if (TC_CalRunning) Result = "Running";
	else if (MasterOn) Result = "Turn master off first";
	else if (selected == 0) Result = "Select a product (Cal)";
	else
	{
		for (uint8_t r = 0; r < TC_RateCount() && Result == nullptr; r++)
		{
			if (TC_CalSelected[r] && TC_CalCanSelect(r))
			{
				const char* error = TC_CalStartError(r);
				if (error != nullptr)
				{
					snprintf(Message, sizeof(Message), "P%u: %s", r + 1, error);
					Result = Message;
				}
			}
		}
		if (Result == nullptr)
		{
			TC_TankUpdate(true);	// the pulses so far count as before the run (Outstanding_Items A5 5a)
			for (uint8_t r = 0; r < TC_RateCount(); r++)
			{
				if (TC_CalSelected[r] && TC_CalCanSelect(r))
				{
					TC_CalAutoWasP[r] = AutoOn[r];
					TC_CalStep2P[r] = TCset.CalLocked[r];
					TC_CalStartPulsesP[r] = Sensor[r].TotalPulses;
					TC_CalPulsesP[r] = 0;
					TC_CalMeasuredP[r] = 0.0f;
					TC_CalSetCountP[r] = 0;
					TC_CalRunP[r] = true;
					Serial.print(F("TC: calibration product "));
					Serial.print(r + 1);
					Serial.println(TC_CalStep2P[r] ? F(" step 2 (catch test) started") : F(" step 1 (find PWM) started"));
				}
			}
			TC_CalStartMs = millis();
			TC_CalLastCheck = millis();
			TC_CalEvent = TC_CAL_EVENT_NONE;
			TC_CalRunning = true;
			MasterOn = true;				// inside the board only (TC_WorkStateOn)
		}
	}
	return Result;
}

// the lock of the product shown, as RC's lock button (frmMenuCalibrate btnLocked): toggled while it isn't running.
// Locked = its next run is the catch test, so locking by hand skips step 1 (a motor then needs its Cal PWM entered)
bool TC_CalToggleLock()
{
	bool Result = false;
	if (TC_CalBin >= 0 && !TC_CalRunP[TC_CalBin])
	{
		TCset.CalLocked[TC_CalBin] = TCset.CalLocked[TC_CalBin] ? 0 : 1;
		TC_SaveSettings();
		Serial.println(TCset.CalLocked[TC_CalBin] ? F("TC: calibration locked, next run is the catch test")
			: F("TC: calibration unlocked, next run is step 1"));
		Result = true;
	}
	return Result;
}

// a motor type's Cal PWM (0-255, RC's tbPWM): entered while locked and not running
bool TC_CalSetPWM(int32_t PWM)
{
	bool Result = false;
	if (TC_CalBin >= 0 && !TC_CalRunP[TC_CalBin] && TCset.CalLocked[TC_CalBin] && !TC_IsValveType(TC_CalBin) && PWM >= 0 && PWM <= 255)
	{
		TCset.CalPWM[TC_CalBin] = static_cast<uint8_t>(PWM);
		TC_SaveSettings();
		Result = true;
	}
	return Result;
}

// RC's names (Props.ControlTypeDescription)
const char* TC_ControlTypeName(uint8_t Type)
{
	const char* Result = "Not set";
	switch (Type)
	{
	case 0: Result = "Standard valve"; break;
	case 1: Result = "Combo Close"; break;
	case 2: Result = "Motor"; break;
	case 3: Result = "Motor/Weight"; break;
	case Fan_ct: Result = "Fan"; break;
	case TimedCombo_ct: Result = "Combo Timed"; break;
	}
	return Result;
}

bool TC_CalSetSpeed(float Kmh)
{
	bool Result = false;
	if (!TC_CalRunning && Kmh >= TC_CalMinSpeed && Kmh <= TC_CalMaxSpeed)
	{
		TCset.CalSpeedKmh = Kmh;
		TC_SaveSettings();
		Result = true;
	}
	return Result;
}

// the catch of product r, L, kg or seeds
bool TC_CalSetMeasured(uint8_t r, float Amount)
{
	bool Result = false;
	if (r < TCmaxRates && !TC_CalRunP[r] && Amount > 0.0f && Amount <= TC_CalMaxMeasured)
	{
		TC_CalMeasuredP[r] = Amount;
		Result = true;
	}
	return Result;
}

// Save: the shown product's new meter cal (RC's range); returns why it was refused, nullptr = saved
const char* TC_CalSave()
{
	const char* Result = nullptr;
	if (TC_CalBin < 0) Result = "No product";
	else if (TC_CalRunP[TC_CalBin]) Result = "Stop first";
	else
	{
		uint8_t r = TC_CalBin;
		float cal = TC_CalNewCal(r);
		if (!(cal > 0.0f && cal < 16701.0f)) Result = "Enter the catch";
		else
		{
			Sensor[r].MeterCal = cal;
			TCset.MeterCal[r] = cal;
			TC_SaveSettings();
			Serial.print(F("TC: meter cal saved, product "));
			Serial.print(r + 1);
			Serial.print(F(", "));
			Serial.println(cal, 3);
		}
	}
	return Result;
}

// a run, in TC_Update after the normal Terminal control: overrides the outputs
void TC_CalUpdate()
{
	if (TC_CalRunning)
	{
		// all sections on (Q2, as RC's calibrating module), whatever the TC and the section switches say
		uint16_t all = (TCset.SectionCount >= 16) ? 0xFFFF : static_cast<uint16_t>((1U << TCset.SectionCount) - 1);
		RelayLo = all & 0xFF;
		RelayHi = (all >> 8) & 0xFF;
		MasterOn = true;
		bool check = (millis() - TC_CalLastCheck >= 1000);
		if (check) TC_CalLastCheck = millis();

		for (uint8_t r = 0; r < TC_RateCount(); r++)
		{
			if (!TC_CalRunP[r])
			{
				Sensor[r].TargetUPM = 0.0f;		// not running: held at 0 (as RC parks them)
				Sensor[r].ManualAdjust = 0;
			}
			else if (TC_CalStep2P[r])
			{
				// catch test: manual at CalPWM (a valve's 0 holds where step 1 left it)
				FlowExpected[r] = true;
				AutoOn[r] = false;
				Sensor[r].ManualAdjust = TCset.CalPWM[r];
				Sensor[r].TargetUPM = 0.0f;
			}
			else
			{
				// find PWM: auto at the test target
				FlowExpected[r] = true;
				AutoOn[r] = true;
				Sensor[r].ManualAdjust = 0;
				Sensor[r].TargetUPM = TC_CalTargetPerMin(r) * TCset.UnitsPerISO[r];
				if (check)
				{
					float target = Sensor[r].TargetUPM;
					if (target > 0.0f && fabsf(target - Sensor[r].UPM) / target < 0.1f) TC_CalSetCountP[r]++;
					else TC_CalSetCountP[r] = 0;
					if (TC_CalSetCountP[r] > 3)
					{
						// locked (RC's MeterIsSet): the motor's PWM, 0 for a valve / combo; this product stops alone
						TCset.CalPWM[r] = TC_IsValveType(r) ? 0 : static_cast<uint8_t>(constrain(Sensor[r].PWM, 0.0f, 255.0f));
						TCset.CalLocked[r] = 1;
						TC_SaveSettings();
						Serial.print(F("TC: calibration product "));
						Serial.print(r + 1);
						Serial.print(F(" step 1 done, PWM "));
						Serial.println(TCset.CalPWM[r]);
						TC_CalStopProduct(r);
						TC_CalEvent = TC_CAL_EVENT_LOCKED;
						TC_CalEventBin = r;
					}
				}
			}
		}

		if (millis() - TC_CalStartMs >= TC_CalMaxRunMs)
		{
			Serial.println(F("TC: calibration stopped after 5 minutes"));
			TC_CalStop();
			TC_CalEvent = TC_CAL_EVENT_TIMEOUT;
		}
		TC_CalEndIfDone();
	}
}

uint32_t TC_EncodeWorkState(uint8_t lo, uint8_t hi)
{
	uint32_t value = 0;
	for (uint8_t i = 0; i < TCset.SectionCount; i++)
	{
		bool on = (i < 8) ? bitRead(lo, i) : bitRead(hi, i - 8);
		if (on) value |= (0x01UL << (i * 2));
	}
	return value;
}

// TC_DrivenLo/Hi (set in Relays.ino) are the sections actually driven; the relay outputs also carry master, bypass ...
// Reported as TC_ReportedLo/Hi: none while priming (§ 10)
void TC_ReportActualSectionState(bool force)
{
	if (TC_ProcessDataReady())
	{
		const uint8_t lo = TC_ReportedLo();
		const uint8_t hi = TC_ReportedHi();
		const bool changed = (lo != TC_LastReportedActualLo) || (hi != TC_LastReportedActualHi);
		const uint32_t since = millis() - TC_LastActualSectionReport;
		if (force || (since >= 250 && (changed || since >= 2000)))
		{
			TC_LastReportedActualLo = lo;
			TC_LastReportedActualHi = hi;
			TC_LastActualSectionReport = millis();
			ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BOOM, static_cast<std::uint16_t>(isobus::DataDescriptionIndex::ActualCondensedWorkState1_16));
			ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BOOM, TC_DDI_ACTUAL_WIDTH);	// the width changes with the sections
		}
	}
}

void TC_ApplyCondensedWorkState(int32_t value)
{
	TC_EnterCommand();
	byte Lo = 0;
	byte Hi = 0;
	for (uint8_t i = 0; i < TCset.SectionCount; i++)
	{
		if (((value >> (i * 2)) & 0x03) == 0x01)
		{
			if (i < 8) bitSet(Lo, i); else bitSet(Hi, i - 8);
		}
	}
	// the operator's master and section switches gate the TC's sections (TC_Update)
	TC_SectionLo = Lo;
	TC_SectionHi = Hi;
	TC_GateSections();		// while priming the sections stay on (Prime_Isobus_Design.md T3)
	TC_RefreshCommandTime();
	TC_ReportActualSectionState(true);
}

bool TC_RequestValue(std::uint16_t elementNumber, std::uint16_t DDI, std::int32_t& value, void*)
{
	bool Result = false;
	if (TC_ProcessDataReady())
	{
		int8_t r = TC_RateIndex(elementNumber);
		if (elementNumber == TC_ELEMENT_BOOM)
		{
			Result = true;
			if (DDI == static_cast<std::uint16_t>(isobus::DataDescriptionIndex::ActualCondensedWorkState1_16))
			{
				value = static_cast<std::int32_t>(TC_EncodeWorkState(TC_ReportedLo(), TC_ReportedHi()));	// none while priming (§ 10)
			}
			else if (DDI == static_cast<std::uint16_t>(isobus::DataDescriptionIndex::SetpointCondensedWorkState1_16))
			{
				value = static_cast<std::int32_t>(TC_EncodeWorkState(RelayLo, RelayHi));
			}
			else if (DDI == static_cast<std::uint16_t>(isobus::DataDescriptionIndex::ActualSpeed))
			{
				value = static_cast<std::int32_t>(SPEED_GetKmh() * 277.7778f);	// mm/s
			}
			else if (DDI == static_cast<std::uint16_t>(isobus::DataDescriptionIndex::ActualWorkState))
			{
				value = TC_WorkStateOn() ? 1 : 0;	// the implement's work state = master (both modes), 0 while calibrating or priming
			}
			else if (DDI == static_cast<std::uint16_t>(isobus::DataDescriptionIndex::SectionControlState))
			{
				value = TC_AutoSections ? 1 : 0;	// B2: 1 auto, 0 manual
			}
			else if (DDI == TC_DDI_ACTUAL_WIDTH)
			{
				// mm: the width the rates use; 0 while priming, as its sections are reported off (§ 10)
				value = TC_PrimeOn ? 0 : static_cast<std::int32_t>(TC_ActiveWidthM() * 1000.0f + 0.5f);
			}
			else
			{
				Result = false;
			}
		}
		else if (r >= 0)
		{
			Result = true;
			if (DDI == TCset.RateDDI[r])
			{
				value = TC_PerHaToValue(r, TC_TargetRate[r]);
			}
			else if (DDI == TC_ActualRateDDI(r))
			{
				value = TC_PerHaToValue(r, TC_ActualRate(r));
			}
			else if (DDI == TC_TotalDDI(r))
			{
				value = TC_ReportedTotal(r);
			}
			else if (DDI == TC_DDI_TOTAL_AREA)
			{
				// m2; drops to 0 when the area is reset on the VT; int32 holds 214 748 ha
				float m2 = TCtk.AreaHa[r] * 10000.0f;
				value = (m2 < 2.0e9f) ? static_cast<std::int32_t>(m2) : 2000000000;
			}
			else if (DDI == TC_DDI_ACTUAL_WIDTH)
			{
				// mm: the product's own width on (delayed by its offset); 0 while priming, as the boom's
				value = TC_PrimeOn ? 0 : static_cast<std::int32_t>(TC_ProductWidthM(r, false) * 1000.0f + 0.5f);
			}
#if TC_RX_DDIS
			else if (DDI == DDI_RX_STATE)
			{
				// bench tool: x<bin> also swallows the requests in the window after an ignored command
				Result = !(TC_IgnoreRequestUntil[r] != 0 && static_cast<int32_t>(millis() - TC_IgnoreRequestUntil[r]) < 0);
				value = (TC_NotInstalled[r] || !TC_ProductOn(r)) ? 3 : TC_Rx[r];	// n<bin> or disabled: 3 also after a TC restart (TC_ClearCommands sets 0)
			}
			else if (DDI == DDI_RX_SOURCE)
			{
				value = TC_RxSource[r];
			}
			else if (DDI == DDI_RX_MODE)
			{
				value = (TC_Rx[r] == 1) ? 1 : 2;	// 1 TC rate (incl. 287 = 2), 2 manual entry: handed back / refused (§ 7.8 B)
			}
			else if (TC_DefaultOn && DDI == TCset.RateDDI[r] + 2)
			{
				value = TC_PerHaToValue(r, TCset.OperatorRate[r]);	// default rate 3 / 8 / 13 = the VT base rate (§ 7.3)
			}
#endif
			else
			{
				Result = false;
			}
		}
	}
	return Result;
}

bool TC_ValueCommand(std::uint16_t elementNumber, std::uint16_t DDI, std::int32_t value, void*)
{
	bool Result = false;
	if (ISOBUStc->get_is_connected())
	{
		int8_t r = TC_RateIndex(elementNumber);
		if (elementNumber == TC_ELEMENT_BOOM && DDI == static_cast<std::uint16_t>(isobus::DataDescriptionIndex::SetpointCondensedWorkState1_16))
		{
			TC_ApplyCondensedWorkState(value);
			Result = true;
		}
		else if (elementNumber == TC_ELEMENT_BOOM && DDI == static_cast<std::uint16_t>(isobus::DataDescriptionIndex::SectionControlState))
		{
			// B3: AOG's ISOBUS button, or the TC by itself (field opened, connect): 1 auto, 0 manual; 2 / 3 change nothing.
			// Always answered with a report, also when nothing changed, so the TC sees the state it really is
			bool Changes = (value == 0 || value == 1) && ((value == 1) != TC_AutoSections);
			if (Changes) TC_SetAutoSections(value == 1, true);		// reports the change itself (B4)
			else ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BOOM, static_cast<std::uint16_t>(isobus::DataDescriptionIndex::SectionControlState));
			Result = true;
		}
#if TC_RX_DDIS
		else if (r >= 0 && DDI == DDI_RX_STATE)
		{
			// prescription control state from the TC
			TC_EnterCommand();
			Result = true;
			if (TC_IgnoreCount[r] > 0)
			{
				TC_IgnoreCount[r]--;
				TC_IgnoreRequestUntil[r] = millis() + TC_IgnoreRequestMs;	// no change, no report, no answer to the request that follows
				if (TC_IgnoreRequestUntil[r] == 0) TC_IgnoreRequestUntil[r] = 1;	// 0 = no window
				Serial.print(F("TC: bin "));
				Serial.print(r);
				Serial.print(F(" 158 = "));
				Serial.print(value);
				Serial.println(F(" ignored (x)"));
			}
			else
			{
				bool Request = (value == 1);
				if (Request && TC_RefuseNext[r])
				{
					TC_RefuseNext[r] = false;
					Request = false;
					Serial.print(F("TC: bin "));
					Serial.print(r);
					Serial.println(F(" refuses 158 = 1 (r)"));
				}
				// the board's own refusal: no note on the VT, the operator chose it there (Rx_HandBack_vs_OffMap_Design.md § 7.8)
				if (Request && TCset.VrOff[r])
				{
					Serial.print(F("TC: bin "));
					Serial.print(r);
					Serial.println(F(" refuses 158 = 1, VR off by the operator"));
				}
				else if (Request && !TC_ProductOn(r))
				{
					Serial.print(F("TC: bin "));
					Serial.print(r);
					Serial.println(F(" refuses 158 = 1, product disabled on the VT"));
				}
				TC_RxHandBack[r] = (value == 0);
				TC_RxRequest[r] = Request;
				TC_UpdateRx(r, true);
			}
		}
		else if (r >= 0 && DDI == DDI_RX_SOURCE)
		{
			TC_EnterCommand();
			TC_RxSource[r] = value;
			Serial.print(F("TC: bin "));
			Serial.print(r);
			Serial.print(F(" 287 = "));
			Serial.println(value);
			Result = true;
		}
		else if (r >= 0 && DDI == TCset.RateDDI[r] && TC_Rx[r] != 1)
		{
			// a strict implement ignores rate commands while prescription control is off; the rate is kept
			// (not applied) so an operator VR on goes straight to the TC's latest rate
			TC_EnterCommand();
			TC_TargetRate[r] = TC_ValueToPerHa(r, value);
			if (!TC_RateIgnoredLogged[r])
			{
				Serial.print(F("TC: rate "));
				Serial.print(r + 1);
				Serial.println(F(" ignored, 158 = 0 (operator rate)"));
				TC_RateIgnoredLogged[r] = true;
			}
			Result = true;
		}
#endif
#if TC_TASK_TOTALS
		else if (r >= 0 && TC_IsBin(r) && DDI == TC_TotalDDI(r))
		{
			// the TC sets the field's stored total (a resume): count on from it
			TC_StartTaskTotal(r, value);
			ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BIN_BASE + r, TC_TotalDDI(r));
			Serial.print(F("TC: total "));
			Serial.print(r + 1);
			Serial.print(F(" set to "));
			Serial.println(value);
			Result = true;
		}
#endif
		else if (r >= 0 && DDI == TCset.RateDDI[r])
		{
			TC_EnterCommand();
			TC_RateIgnoredLogged[r] = false;
			float NewRate = TC_ValueToPerHa(r, value);
			if (NewRate != TC_TargetRate[r])
			{
				Serial.print(F("TC: rate "));
				Serial.print(r + 1);
				Serial.print(F(": "));
				Serial.print(NewRate, 2);
				Serial.println(TC_RateUnit(r));
			}
			if (TCset.UnitsPerISO[r] <= 0.0f && NewRate > 0.0f && !TC_UnitsWarned[r])
			{
				Serial.print(F("TC: rate "));
				Serial.print(r + 1);
				Serial.println(F(" ignored, units not set in RC"));	// TC_TargetUPM stays 0
				TC_UnitsWarned[r] = true;
			}
			TC_TargetRate[r] = NewRate;
			TC_RefreshCommandTime();
			Result = true;
		}
	}
	return Result;
}

// structure label character of a bin's type: V volume, M mass, C count
char TC_TypeChar(uint8_t r)
{
	char Result = (TCset.RateDDI[r] == 6) ? 'M' : ((TCset.RateDDI[r] == 11) ? 'C' : 'V');
	if (TC_IsFan(r)) Result = 'F';		// no bin (Fan_Monitor_Design.md)
	return Result;
}

std::shared_ptr<isobus::DeviceDescriptorObjectPool> TC_CreateDDOP()
{
	using DeviceElementType = isobus::task_controller_object::DeviceElementObject::Type;
	using PropertiesBit = isobus::task_controller_object::DeviceProcessDataObject::PropertiesBit;
	using Trigger = isobus::task_controller_object::DeviceProcessDataObject::AvailableTriggerMethods;

	const uint8_t Rates = TC_RateCount();
	auto ddop = std::make_shared<isobus::DeviceDescriptorObjectPool>(4);
	std::array<std::uint8_t, isobus::task_controller_object::DeviceObject::MAX_STRUCTURE_AND_LOCALIZATION_LABEL_LENGTH> localization = { 'e','n',0,0,0,0,0xFF };
	// change the structure label whenever the DDOP changes (ISO 11783-10; AgIsoStack logs an error and a TC may
	// keep its stored copy otherwise): 'R' + the layout letter + 5 base-36 characters from the bins' types, the bin count, the
	// default rate flag, the 158 / 287 / 288 flag and a checksum of the bin names (designators) and DVPs. Same content, same label. Extended label: the
	// same 7 characters + one type letter per bin (V volume, M mass, C count), readable in a TC's log.
	const uint32_t RateChecksums = 2958;	// 20412 structure codes x 2958 < 36^5
	uint32_t Hash = 2166136261UL;			// FNV-1a; the default rates are process data now (§ 7.3), not in the label
	for (uint8_t r = 0; r < Rates; r++)
	{
		// each name with its terminator, so "AB" + "" and "A" + "B" differ
		for (uint8_t i = 0; i <= TC_NameLength; i++)
		{
			Hash ^= static_cast<uint8_t>(TCset.Name[r][i]);
			Hash *= 16777619UL;
			if (TCset.Name[r][i] == 0) break;
		}
	}
	Hash ^= TC_DvpHash();		// § 12c: the bins' rate presentations
	Hash *= 16777619UL;
	TC_DvpHashBuilt = TC_DvpHash();
	uint32_t Checksum = Hash % RateChecksums;
	uint32_t Code = 0;
	for (uint8_t r = 0; r < TCmaxRates; r++)
	{
		uint8_t Type = 0;
		if (r < Rates) Type = (TCset.RateDDI[r] == 6) ? 1 : ((TCset.RateDDI[r] == 11) ? 2 : 0);
		Code = Code * 3 + Type;
	}
	Code = Code * (TCmaxRates + 1) + Rates;
#if TC_RX_DDIS
	Code = Code * 2 + (TC_DefaultOn ? 1 : 0);
	Code = Code * 2 + 1;
#else
	Code = Code * 2;
	Code = Code * 2;
#endif
	Code = Code * RateChecksums + Checksum;
	const char Base36[] = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
	// layout letter: change by hand when the DDOP's layout changes (the code above has no room left), so a TC
	// that keeps pools by label asks for the new one. C = Group 3 step 2a, D = with DDI 141 on the boom (15a),
	// E = DDI 67 / 70 on the boom, DDI 116 per bin (VT build), bin names from the VT (§ 12b), F = rate DVPs (§ 12c),
	// G = the default rate as process data (on change) instead of a property (Rx_HandBack_vs_OffMap_Design.md § 7.3),
	// H = DDI 160 section control state on the boom (Board_Auto_Manual_Sections_Design.md B1)
	// I = Actual Rate without the Total trigger, DDI 67 per bin (Board_Booms_P6_Design.md A, B)
	const char LayoutLetter = 'I';
#if TC_TASK_TOTALS
	const char LabelLetter = 'T';	// the Total is settable: another pool than the 'R' build's
#else
	const char LabelLetter = 'R';
#endif
	char structureLabel[8] = { LabelLetter,LayoutLetter,0,0,0,0,0,0 };
	for (int8_t i = 6; i >= 2; i--)
	{
		structureLabel[i] = Base36[Code % 36];
		Code /= 36;
	}
	std::vector<std::uint8_t> extendedLabel(structureLabel, structureLabel + 7);
	for (uint8_t r = 0; r < Rates; r++) extendedLabel.push_back(static_cast<std::uint8_t>(TC_TypeChar(r)));
	Serial.print(F("TC: DDOP label "));
	Serial.println(structureLabel);

	ddop->add_device(InoDescription, String(InoID).c_str(), String(MDL.ID).c_str(), structureLabel, localization, extendedLabel, ISOBUSicf->get_NAME().get_full_name());
	ddop->add_device_element("Boom", TC_ELEMENT_BOOM, 0, DeviceElementType::Function, TC_OBJ_BOOM);

	const uint8_t settable = static_cast<std::uint8_t>(PropertiesBit::MemberOfDefaultSet) | static_cast<std::uint8_t>(PropertiesBit::Settable);
	const uint8_t measurement = static_cast<std::uint8_t>(PropertiesBit::MemberOfDefaultSet);
	const uint8_t onChange = static_cast<std::uint8_t>(Trigger::OnChange);
	const uint8_t reported = static_cast<std::uint8_t>(Trigger::OnChange) | static_cast<std::uint8_t>(Trigger::TimeInterval) | static_cast<std::uint8_t>(Trigger::Total);
	// a rate is not a total: with the Total trigger a TC stored it as one of the field's totals (Board_Booms_P6_Design.md A)
	const uint8_t rateReported = static_cast<std::uint8_t>(Trigger::OnChange) | static_cast<std::uint8_t>(Trigger::TimeInterval);

	ddop->add_device_process_data("Set Section State", static_cast<std::uint16_t>(isobus::DataDescriptionIndex::SetpointCondensedWorkState1_16), isobus::NULL_OBJECT_ID, settable, onChange, TC_OBJ_DPD_SETPOINT_WORK_STATE);
	ddop->add_device_process_data("Actual Section State", static_cast<std::uint16_t>(isobus::DataDescriptionIndex::ActualCondensedWorkState1_16), isobus::NULL_OBJECT_ID, measurement, onChange, TC_OBJ_DPD_ACTUAL_WORK_STATE);
	ddop->add_device_process_data("Actual Speed", static_cast<std::uint16_t>(isobus::DataDescriptionIndex::ActualSpeed), isobus::NULL_OBJECT_ID, measurement, onChange, TC_OBJ_DPD_ACTUAL_SPEED);
	// work state = master; not settable, so a TC records it but doesn't use it for section control
	ddop->add_device_process_data("Work State", static_cast<std::uint16_t>(isobus::DataDescriptionIndex::ActualWorkState), isobus::NULL_OBJECT_ID, measurement, onChange, TC_OBJ_DPD_WORK_STATE);
	// B1: auto / manual sections; settable, so the TC (AOG's ISOBUS button) can set it, on change so a VT key press reaches it
	ddop->add_device_process_data("Section Control", static_cast<std::uint16_t>(isobus::DataDescriptionIndex::SectionControlState), isobus::NULL_OBJECT_ID, settable, onChange, TC_OBJ_DPD_SECTION_CONTROL);
	// § 12b: the width of the sections on (the width the rates use) and every section's width, so a TC can record
	// width and area per implement
	ddop->add_device_process_data("Actual Width", TC_DDI_ACTUAL_WIDTH, TC_OBJ_DVP_WIDTH, measurement, onChange, TC_OBJ_DPD_ACTUAL_WIDTH);
	ddop->add_device_property("Max Width", static_cast<std::int32_t>(TC_FullWidthM() * 1000.0f + 0.5f), TC_DDI_MAX_WIDTH, TC_OBJ_DVP_WIDTH, TC_OBJ_DPT_MAX_WIDTH);

	auto boom = std::static_pointer_cast<isobus::task_controller_object::DeviceElementObject>(ddop->get_object_by_id(TC_OBJ_BOOM));
	if (boom != nullptr)
	{
		boom->add_reference_to_child_object(TC_OBJ_DPD_SETPOINT_WORK_STATE);
		boom->add_reference_to_child_object(TC_OBJ_DPD_ACTUAL_WORK_STATE);
		boom->add_reference_to_child_object(TC_OBJ_DPD_ACTUAL_SPEED);
		boom->add_reference_to_child_object(TC_OBJ_DPD_WORK_STATE);
		boom->add_reference_to_child_object(TC_OBJ_DPD_SECTION_CONTROL);
		boom->add_reference_to_child_object(TC_OBJ_DPD_ACTUAL_WIDTH);
		boom->add_reference_to_child_object(TC_OBJ_DPT_MAX_WIDTH);
	}

	// a bin per rate sensor under the boom; rate DDIs follow the product's type from RC:
	// 1/2 volume, 6/7 mass, 11/12 count per area
	for (uint8_t r = 0; r < Rates; r++)
	{
		if (TC_IsBin(r))	// a fan has no bin (Fan_Monitor_Design.md)
		{
			// the bin's designator = the product name from the VT (Products_Sections_Modules_Design.md § 1), else "Rate N"
			char binName[TC_NameLength + 1];
			if (TCset.Name[r][0] != 0) strcpy(binName, TCset.Name[r]);
			else snprintf(binName, sizeof(binName), "Rate %u", r + 1);
			ddop->add_device_element(binName, TC_ELEMENT_BIN_BASE + r, TC_OBJ_BOOM, DeviceElementType::Bin, TC_OBJ_BIN_BASE + r);
			// § 12c: the rate's presentation = the unit the VT shows (product unit per ha / ac), so RC shows the same
			const uint16_t RateDVP = TC_OBJ_DVP_RATE_BASE + r;
			ddop->add_device_value_presentation(VT_PerAreaUnit(r), 0, TC_DvpScale(r), 2, RateDVP);
			ddop->add_device_process_data("Target Rate", TCset.RateDDI[r], RateDVP, settable, onChange, TC_OBJ_DPD_SETPOINT_RATE_BASE + r);
			ddop->add_device_process_data("Actual Rate", TC_ActualRateDDI(r), RateDVP, measurement, rateReported, TC_OBJ_DPD_ACTUAL_RATE_BASE + r);
#if TC_TASK_TOTALS
			ddop->add_device_process_data("Total", TC_TotalDDI(r), isobus::NULL_OBJECT_ID, settable, reported, TC_OBJ_DPD_TOTAL_BASE + r);
#else
			ddop->add_device_process_data("Total", TC_TotalDDI(r), isobus::NULL_OBJECT_ID, measurement, reported, TC_OBJ_DPD_TOTAL_BASE + r);
#endif
			// § 12b: the area the bin applied on (the VT's area count; reset on the VT)
			ddop->add_device_process_data("Area", TC_DDI_TOTAL_AREA, isobus::NULL_OBJECT_ID, measurement, reported, TC_OBJ_DPD_AREA_BASE + r);
			// the product's own width on: products can cover different sections (Board_Booms_P6_Design.md B)
			ddop->add_device_process_data("Working Width", TC_DDI_ACTUAL_WIDTH, TC_OBJ_DVP_WIDTH, measurement, onChange, TC_OBJ_DPD_BIN_WIDTH_BASE + r);

#if TC_RX_DDIS
			// prescription control and the default rate (3 / 8 / 13, the rate DDI + 2) = the operator's rate, as process data
			// on change so a VT base-rate edit reaches the TC at once without a re-upload (Rx_HandBack_vs_OffMap_Design.md § 7.3)
			ddop->add_device_process_data("Rx Control State", DDI_RX_STATE, isobus::NULL_OBJECT_ID, settable, onChange, TC_OBJ_DPD_RX_STATE_BASE + r);
			ddop->add_device_process_data("Rx Source", DDI_RX_SOURCE, isobus::NULL_OBJECT_ID, settable, onChange, TC_OBJ_DPD_RX_SOURCE_BASE + r);
			ddop->add_device_process_data("Rx Mode", DDI_RX_MODE, isobus::NULL_OBJECT_ID, measurement, onChange, TC_OBJ_DPD_RX_MODE_BASE + r);
			if (TC_DefaultOn)
			{
				ddop->add_device_process_data("Default Rate", TCset.RateDDI[r] + 2, RateDVP, measurement, onChange, TC_OBJ_DPT_DEFAULT_BASE + r);
			}
#endif

			auto bin = std::static_pointer_cast<isobus::task_controller_object::DeviceElementObject>(ddop->get_object_by_id(TC_OBJ_BIN_BASE + r));
			if (bin != nullptr)
			{
				bin->add_reference_to_child_object(TC_OBJ_DPD_SETPOINT_RATE_BASE + r);
				bin->add_reference_to_child_object(TC_OBJ_DPD_ACTUAL_RATE_BASE + r);
				bin->add_reference_to_child_object(TC_OBJ_DPD_TOTAL_BASE + r);
				bin->add_reference_to_child_object(TC_OBJ_DPD_AREA_BASE + r);
				bin->add_reference_to_child_object(TC_OBJ_DPD_BIN_WIDTH_BASE + r);
#if TC_RX_DDIS
				bin->add_reference_to_child_object(TC_OBJ_DPD_RX_STATE_BASE + r);
				bin->add_reference_to_child_object(TC_OBJ_DPD_RX_SOURCE_BASE + r);
				bin->add_reference_to_child_object(TC_OBJ_DPD_RX_MODE_BASE + r);
				if (TC_DefaultOn) bin->add_reference_to_child_object(TC_OBJ_DPT_DEFAULT_BASE + r);
#endif
			}
		}
	}

	ddop->add_device_value_presentation("m", 0, 0.001f, 2, TC_OBJ_DVP_WIDTH);

	for (uint8_t i = 0; i < TCset.SectionCount; i++)
	{
		uint16_t sectionObjectID = TC_OBJ_SECTION_BASE + i;
		uint16_t widthPropertyID = TC_OBJ_DPT_WIDTH_BASE + i;
		char name[12];
		snprintf(name, sizeof(name), "Sec %02u", i + 1);

		// element numbers are unique in the DDOP: the device is 0, the boom 1, sections from 2, bins from 20
		ddop->add_device_element(name, TC_ELEMENT_BOOM + 1 + i, TC_OBJ_BOOM, DeviceElementType::Section, sectionObjectID);
		ddop->add_device_property("Width", static_cast<std::int32_t>(TCset.SectionWidthMm[i]), static_cast<std::uint16_t>(isobus::DataDescriptionIndex::DefaultWorkingWidth), TC_OBJ_DVP_WIDTH, widthPropertyID);

		auto section = std::static_pointer_cast<isobus::task_controller_object::DeviceElementObject>(ddop->get_object_by_id(sectionObjectID));
		if (section != nullptr)
		{
			section->add_reference_to_child_object(widthPropertyID);
		}
	}

	return ddop;
}

FLASHMEM void TC_Begin()
{
	TC_LoadSettings();
	TC_LoadTank();		// § 23
	TC_LoadUnits();		// § 26
	TC_LoadRows();		// Board_Product_Rows_Design.md § 3.6
	TC_LoadOffsets();	// Board_Booms_P6_Design.md part D

	const isobus::NAMEFilter filterTC(isobus::NAME::NAMEParameters::FunctionCode, static_cast<std::uint8_t>(isobus::NAME::Function::TaskController));
	const std::vector<isobus::NAMEFilter> tcNameFilters = { filterTC };
	ISOBUStcPartner = isobus::CANNetworkManager::CANNetwork.create_partnered_control_function(0, tcNameFilters);

	// No VT partner:for a TC below version 4 AgIsoStack then asks that VT for the language
	// command, and with no VT on the bus the request can't be sent and the TC client resets every 6 s (bench
	// 2026-11-27). nullptr asks globally, which any terminal answers.
	ISOBUStc = std::make_shared<isobus::TaskControllerClient>(ISOBUStcPartner, ISOBUSicf, nullptr);
	// the most sections the board can have (§ 24 S2): the TC gets this in the technical data once per connection, so
	// a count raised later on the VT still fits; the DDOP says how many there are
	ISOBUStc->configure(TC_CreateDDOP(), 1, TCmaxSections, 0, true, false, false, false, true);
	ISOBUStc->add_request_value_callback(TC_RequestValue, nullptr);
	ISOBUStc->add_value_command_callback(TC_ValueCommand, nullptr);
	ISOBUStc->initialize(false);

	// AOG-TaskController's hello (§ 16 A7)
	isobus::CANNetworkManager::CANNetwork.add_any_control_function_parameter_group_number_callback(TC_PGN_PROPRIETARY_A, TC_OnProprietaryA, nullptr);
	TC_LastMasterOn = TC_WorkStateOn();
}

void TC_PrintStatus()
{
	Serial.print(F("TC status: master "));
	Serial.print(MasterOn ? F("on") : F("off"));
	Serial.print(F(", TC "));
	Serial.print(ISOBUStc->get_is_connected() ? (TC_InCommand ? F("commanding") : F("connected")) : F("not connected"));
	Serial.print(F(", sections 0x"));
	Serial.print(RelayHi, HEX);
	Serial.print(F(" "));
	Serial.print(RelayLo, HEX);
	Serial.print(F(", width "));
	Serial.print(TC_ActiveWidthM(), 2);
	Serial.print(F(" m, speed "));
	Serial.print(SPEED_GetKmh(), 1);
	Serial.println(F(" km/h"));
	Serial.print(F("  AOG-TaskController hello "));
	if (TC_AogTcSeen())
	{
		Serial.print(F("seen (version "));
		Serial.print(TC_HelloVersion >> 8);
		Serial.print(F("."));
		Serial.print(TC_HelloVersion & 0xFF);
		Serial.print(F(")"));
	}
	else
	{
		Serial.print(F("not seen"));
	}
	Serial.print(F(", to TC: "));
	if (!TC_ProcessDataReady()) Serial.println(F("not sent (no TC)"));
	else if (!TC_AogTcSeen()) Serial.println(F("not sent (not AOG-TaskController)"));
	else if (TC_MasterSentAt == 0) Serial.println(F("not sent yet"));
	else
	{
		Serial.print(TC_MasterSentOn ? F("master on") : F("master off"));
		Serial.print(F(", sent "));
		Serial.print((millis() - TC_MasterSentAt) / 1000.0f, 1);
		Serial.println(F(" s ago"));
	}
	Serial.print(F("  sections "));
	Serial.print(TC_AutoSections ? F("auto") : F("manual"));
	Serial.print(F(", switches 1-"));
	Serial.print(TCset.SectionCount);
	Serial.print(F(": "));
	Serial.print(F(" switches "));
	for (uint8_t i = 0; i < TC_KeyCount(); i++) Serial.print(TC_KeySwitchOn(i) ? F("1") : F("0"));
	Serial.print(F(", TC asks 0x"));
	Serial.print(TC_SectionHi, HEX);
	Serial.print(F(" "));
	Serial.println(TC_SectionLo, HEX);
	// P6 D: each product's offset and the sections it sees
	Serial.print(F("  offsets, m:"));
	for (uint8_t r = 0; r < TC_RateCount(); r++)
	{
		Serial.print(F(" "));
		Serial.print(TCof.OffsetMm[r] * 0.001f, 2);
		Serial.print(F(" (0x"));
		Serial.print(TC_SectionsFor(r), HEX);
		Serial.print(F(")"));
	}
	Serial.print(F(", distance "));
	Serial.print(TC_DelayDistance, 1);
	Serial.print(F(" m, "));
	Serial.print(TC_DelayCount);
	Serial.print(F(" changes"));
	Serial.println(TC_DelayLive ? F(", no delay now") : (SPEED_Reversing() ? F(", reversing") : F("")));
	Serial.print(F("  section widths, cm:"));	// § 24 S3
	for (uint8_t s = 0; s < TCset.SectionCount && s < TCmaxSections; s++)
	{
		Serial.print(F(" "));
		Serial.print(TCset.SectionWidthMm[s] * 0.1f, 1);	// mm stored (§ 27)
	}
	Serial.print(F(" (full width "));
	Serial.print(TC_FullWidthM(), 2);
	Serial.println(F(" m)"));
	Serial.print(F("  VT units: "));	// § 26 N2
	Serial.print((TCun.Mode == TC_UNITS_METRIC) ? F("metric") : ((TCun.Mode == TC_UNITS_IMPERIAL) ? F("imperial") : F("terminal")));
	Serial.print(F(", in use: "));
	Serial.print(VT_AreaImperial() ? F("ac, ") : F("ha, "));
	Serial.println(VT_DistanceImperial() ? F("mph, in, ft") : F("km/h, cm, m"));
	// VT_Pressure_Design.md § 3.9
	float kpa = 0.0f;
	Serial.print(F("  pressure: raw "));
	Serial.print(PressureReading);
	Serial.print(F(", "));
	if (TC_PressureKpa(kpa))
	{
		Serial.print(kpa, 1);
		Serial.print(F(" kPa"));
	}
	else
	{
		Serial.print(F("no reading"));
	}
	Serial.print(F(", max "));
	if (MDL.MaxPressureReading == 0xFFFF) Serial.print(F("off"));
	else
	{
		Serial.print(TCset.PressMaxKpa, 0);
		Serial.print(F(" kPa (raw "));
		Serial.print(MDL.MaxPressureReading);
		Serial.print(F(")"));
	}
	Serial.print(F(", gate "));
	Serial.println(PressureGateLatched ? F("latched") : (PressureGateActive ? F("active") : F("idle")));
	// Prime_Isobus_Design.md T1 / T5
	Serial.print(F("  prime "));
	if (TC_PrimeArmed)
	{
		Serial.print(F("armed ("));
		Serial.print(TC_PrimeArmSecondsLeft());
		Serial.print(F(" s), "));
	}
	else Serial.print(TC_PrimeOn ? F("on, ") : F("off, "));
	if (TC_PrimeOn)
	{
		Serial.print(TC_PrimeSecondsLeft());
		Serial.print(F(" s left, sections 0x"));
		Serial.print(TC_PrimeSections(), HEX);
		Serial.print(F(", target speed "));
		Serial.print(TC_TargetSpeedKmh(), 2);
		Serial.print(F(" km/h; "));
	}
	Serial.print(TCset.PrimeRatePct);
	Serial.print(F(" % at "));
	Serial.print(TCset.PrimeSpeedKmh, 1);
	Serial.print(F(" km/h, "));
	Serial.print(TCset.PrimeTimeS);
	Serial.print(F(" s, end on movement "));
	if (TCset.PrimeEndOnMove)
	{
		Serial.print(F("at "));
		Serial.print(TC_PrimeEndKmh(), 1);	// bypass: at most 2 km/h (§ 12)
		Serial.print(F(" km/h"));
	}
	else Serial.print(F("off"));
	Serial.print(TCset.PrimeShowButton ? F(", button shown") : F(", button hidden"));
	Serial.println(TCset.PrimeBypass ? F(", through bypass") : F(", through sections"));	// § 12 B10
	if (TC_CalActive)
	{
		Serial.print(F("  calibration open, test speed "));
		Serial.print(TCset.CalSpeedKmh, 1);
		Serial.println(TC_CalRunning ? F(" km/h, running") : F(" km/h, stopped"));
		for (uint8_t c = 0; c < TC_RateCount(); c++)
		{
			if (!TC_CalSelected[c] && TC_CalBin != c) continue;
			Serial.print(F("  cal product "));
			Serial.print(c + 1);
			Serial.print(TC_CalSelected[c] ? F(" selected") : F(" shown"));
			Serial.print(TC_CalRunP[c] ? (TC_CalStep2P[c] ? F(", step 2 running") : F(", step 1 running")) : F(", stopped"));
			Serial.print(TCset.CalLocked[c] ? F(", locked, PWM ") : F(", not locked, PWM "));
			Serial.print(TCset.CalPWM[c]);
			Serial.print(F(", target "));
			Serial.print(TC_CalTargetPerMin(c), 2);
			Serial.print(F("/min, actual "));
			Serial.print(TC_CalActualPerMin(c), 2);
			Serial.print(F("/min, pulses "));
			Serial.print(TC_CalPulseCount(c));
			Serial.print(F(", expected "));
			Serial.print(TC_CalExpected(c), 2);
			Serial.print(F(", measured "));
			Serial.print(TC_CalMeasuredP[c], 2);
			Serial.print(F(", cal "));
			Serial.print(Sensor[c].MeterCal, 3);
			Serial.print(F(" -> "));
			Serial.println(TC_CalNewCal(c), 3);
		}
	}
	for (uint8_t r = 0; r < TC_RateCount(); r++)
	{
		Serial.print(F("  bin "));
		Serial.print(r);
		Serial.print(F(": operator "));
		Serial.print(TCset.OperatorRate[r], 2);
		Serial.print(F(", TC "));
		Serial.print(TC_TargetRate[r], 2);
		Serial.print(F(", applied "));
		Serial.print(TC_EffectiveRate(r), 2);
		Serial.print(TC_RateUnit(r));
#if TC_RX_DDIS
		Serial.print(F(", VR "));
		Serial.print(TCset.VrOff[r] ? F("off") : F("on"));
		Serial.print(F(", TC asks "));
		Serial.print(TC_RxRequest[r] ? 1 : 0);
		Serial.print(F(", 158 = "));
		Serial.print(TC_Rx[r]);
#endif
		Serial.print(AutoOn[r] ? F(", auto") : F(", manual PWM "));
		if (!AutoOn[r]) Serial.print(TC_ManualPWM[r]);
		Serial.print(F(", target "));
		Serial.print(Sensor[r].TargetUPM, 3);
		Serial.print(F(" UPM, actual "));
		Serial.print(Sensor[r].UPM, 3);
		Serial.println((TCset.UnitsPerISO[r] > 0.0f) ? F("") : F(", units not set"));
		// the VT's product settings (§ 21)
		Serial.print(F("    \""));
		Serial.print(TCset.Name[r]);
		Serial.print(F("\", "));
		Serial.print(TC_ControlTypeName(Sensor[r].ControlType));
		Serial.print(F(", quantity "));
		Serial.print(TCset.QuantityUnit[r]);
		Serial.print(F(", meter cal "));
		Serial.print(Sensor[r].MeterCal, 3);
		Serial.print(TCset.DensityOn[r] ? F(", density ") : F(", density off "));
		Serial.print(TCset.Density[r], 3);
		Serial.print(F(", "));
		Serial.print(TCset.UnitsPerISO[r], 6);
		Serial.print(F(" per L/kg/seed, min "));
		Serial.print((TCset.MinMode[r] == TC_MIN_FIXED) ? F("fixed ") : ((TCset.MinMode[r] == TC_MIN_SPEED) ? F("by speed ") : F("off ")));
		Serial.print(TCset.MinValue[r], 1);
		Serial.print(F(" (now "));
		Serial.print(TC_MinUPM(r, TC_EffectiveRate(r), TC_ProductWidthM(r, false)), 3);
		Serial.print(F(" UPM), width "));
		Serial.print(TC_ProductWidthM(r, false), 2);	// P5 B8: the product's own
		Serial.print(F(" m, Kp "));
		Serial.print(TC_PidGet(r, TC_PID_KP));
		Serial.print(F(", Ki "));
		Serial.print(TC_PidGet(r, TC_PID_KI));
		Serial.print(F(", PWM "));
		Serial.print(TC_PidGet(r, TC_PID_MINPWM));
		Serial.print(F("-"));
		Serial.print(TC_PidGet(r, TC_PID_MAXPWM));
		Serial.println(F(" %"));
		// T6: the tank (§ 23)
		Serial.print(F("   tank: size "));
		Serial.print(TCtk.Size[r], 1);
		Serial.print(F(", left "));
		Serial.print(TCtk.Left[r], 1);
		Serial.print(F(" ("));
		Serial.print(TC_TankPercent(r));
		Serial.print(F(" %), applied "));
		Serial.print(TCtk.Applied[r], 1);
		Serial.print(F(", area "));
		Serial.print(TCtk.AreaHa[r], 2);
		Serial.print(F(" ha, area left "));
		Serial.print(TC_AreaLeftHa(r), 2);
		Serial.println(F(" ha"));
	}
}

// Serial commands, stand-ins for the VT keys until batch 2a-2, then service tools:
//   M         master on / off (Terminal mode)
//   o<bin> <r>  operator rate for the bin, per ha (e.g. o0 120)
//   v<bin>      the operator's VR on / off for the bin (off: 158 stays 0, operator rate)
//   a<bin>      auto / manual for the bin (Terminal mode; manual + / - on the VT's product page)
//   A           auto / manual for all products (Terminal mode; all auto -> all manual, otherwise all auto)
//   s<n>        section n (1-16) switched on / off (Terminal mode)
//   S           Auto Sec: AOG's section control / manual sections (Terminal mode)
//   c<bin>      calibration: the bin selected / not for the run (opens the calibration)
//   c           calibration run start / stop: each selected bin runs step 1 if not locked, else the catch test
//   C<bin>      calibration lock on / off (locked: the next run is the catch test, so locking skips step 1)
//   m<bin> <a>  calibration: the measured catch, L, kg or seeds (Save on the VT)
//   P           prime: as the VT's Prime button (Prime_Isobus_Design.md T5 / § 9): stop, disarm, arm (master off) or start
//   ?           status
// Bench tools for the Group 2 step 3 tests (TC_RX_DDIS):
//   r<bin>      refuse the next 158 = 1 (answer 0)
//   x<bin> [n]  ignore the next n 158 commands (default 1): no change, no report, no answer to the request after
//   n<bin>      158 = 3 (not installed) on / off: reported, and every 158 command and request answered with 3
//   d           default rate property in the DDOP on / off (DDOP re-uploaded)
// <bin> is 0-5 (Rate 1 - Rate 6). One command per line.
void TC_SerialCommands()
{
	static char Line[16];
	static uint8_t Len = 0;
	while (Serial.available())
	{
		char c = (char)Serial.read();
		if (c == '\r' || c == '\n')
		{
			Line[Len] = 0;
			if (Len > 0)
			{
				char Cmd = Line[0];
				int Bin = (Len > 1 && Line[1] >= '0' && Line[1] <= '9') ? Line[1] - '0' : -1;
				bool BinOk = Bin >= 0 && Bin < TC_RateCount();
				if (Cmd == 'M')
				{
					TC_SetMaster(!MasterOn);
				}
				else if (Cmd == 'P')
				{
					// as the VT's Prime button: stop, disarm, arm (master off) or start
					const char* error = TC_PressPrime();
					if (error != nullptr)
					{
						Serial.print(F("TC: prime refused: "));
						Serial.println(error);
					}
				}
				else if (Cmd == 'o' && BinOk)
				{
					TC_SetOperatorRate(Bin, (Len > 2) ? atof(Line + 2) : -1.0f);
				}
				else if (Cmd == 'f' && BinOk && Len > 2)
				{
					// f<bin> <m>: the product's distance behind the front-most one (P6 D)
					uint16_t OffsetMm[TCmaxRates];
					memcpy(OffsetMm, TCof.OffsetMm, sizeof(OffsetMm));
					float Metres = atof(Line + 2);
					const char* error = "0 to 30 m";
					if (Metres >= 0.0f && Metres <= TC_MaxOffsetMm * 0.001f)
					{
						OffsetMm[Bin] = static_cast<uint16_t>(Metres * 1000.0f + 0.5f);
						error = TC_IsFan(Bin) ? "A fan has no offset" : TC_SetOffsets(OffsetMm);
					}
					if (error != nullptr)
					{
						Serial.print(F("TC: refused: "));
						Serial.println(error);
					}
				}
				else if (Cmd == '?')
				{
					TC_PrintStatus();
				}
				else if (Cmd == 'L')
				{
					TC_PrintAlarms();
				}
				else if (Cmd == 'a' && BinOk)
				{
					TC_SetAuto(Bin, !AutoOn[Bin]);
				}
				else if (Cmd == 'A')
				{
					TC_ToggleAutoAll();
				}
				else if (Cmd == 's' && Len > 1 && atoi(Line + 1) >= 1)
				{
					uint8_t s = static_cast<uint8_t>(atoi(Line + 1) - 1);
					TC_SetKey(s, !TC_KeySwitchOn(s));	// s<n>: key n (P5 C6)
				}
				else if (Cmd == 'w' && Len > 1)
				{
					TC_RowsCommand(Line);	// the Output page's rows (P5 E9)
				}
				else if (Cmd == 'S')
				{
					TC_SetAutoSections(!TC_AutoSections, false);
				}
				else if (Cmd == 'c' && Len == 1)
				{
					// calibration run start / stop (the selected products)
					const char* error = nullptr;
					if (TC_CalRunning) TC_CalStop();
					else error = TC_CalStart();
					if (error != nullptr)
					{
						Serial.print(F("TC: calibration refused: "));
						Serial.println(error);
					}
				}
				else if (Cmd == 'c' && BinOk)
				{
					// the bin selected / not for the run (opens the calibration if it isn't open)
					const char* error = nullptr;
					if (!TC_CalActive) error = TC_CalOpen();
					if (error == nullptr) error = TC_CalSelect(Bin, !TC_CalSelected[Bin]);
					if (error != nullptr)
					{
						Serial.print(F("TC: calibration refused: "));
						Serial.println(error);
					}
					else
					{
						Serial.print(F("TC: calibration product "));
						Serial.print(Bin + 1);
						Serial.println(TC_CalSelected[Bin] ? F(" selected") : F(" not selected"));
					}
				}
				else if (Cmd == 'C' && BinOk)
				{
					if (!TC_CalShow(Bin)) Serial.println(F("TC: open the calibration first (c<bin>)"));
					else if (!TC_CalToggleLock()) Serial.println(F("TC: stop the run first"));
				}
				else if (Cmd == 'm' && BinOk && Len > 2)
				{
					if (!TC_CalActive) Serial.println(F("TC: open the calibration first (c<bin>)"));
					else if (!TC_CalSetMeasured(Bin, atof(Line + 2))) Serial.println(F("TC: measured amount out of range, or running"));
					else
					{
						Serial.print(F("TC: catch entered, new cal "));
						Serial.println(TC_CalNewCal(Bin), 3);
					}
				}
#if TC_RX_DDIS
				else if (Cmd == 'v' && BinOk)
				{
					TC_SetVrOff(Bin, !TCset.VrOff[Bin]);
				}
				else if (Cmd == 'd')
				{
					TC_DefaultOn = !TC_DefaultOn;
					TC_DDOPNeedsReupload = true;
					Serial.println(TC_DefaultOn ? F("TC bench: default rate on, DDOP re-upload") : F("TC bench: default rate off, DDOP re-upload"));
				}
				else if (Cmd == 'r' && BinOk)
				{
					TC_RefuseNext[Bin] = true;
					Serial.print(F("TC bench: bin "));
					Serial.print(Bin);
					Serial.println(F(" refuses the next 158 = 1"));
				}
				else if (Cmd == 'x' && BinOk)
				{
					int n = (Len > 2) ? atoi(Line + 2) : 0;
					if (n < 1) n = 1;
					if (n > 9) n = 9;
					TC_IgnoreCount[Bin] = (uint8_t)n;
					Serial.print(F("TC bench: bin "));
					Serial.print(Bin);
					Serial.print(F(" ignores the next "));
					Serial.print(n);
					Serial.println(F(" 158 command(s)"));
				}
				else if (Cmd == 'n' && BinOk)
				{
					TC_NotInstalled[Bin] = !TC_NotInstalled[Bin];
					Serial.print(F("TC bench: bin "));
					Serial.print(Bin);
					Serial.println(TC_NotInstalled[Bin] ? F(" 158 not installed (3) on") : F(" 158 not installed (3) off"));
					TC_UpdateRx(Bin, false);	// the change goes to the TC at once
				}
#endif
				else
				{
#if TC_RX_DDIS
					Serial.println(F("TC: M, o<bin> <rate>, f<bin> <m behind>, v<bin>, a<bin>, A, s<n>, S, c<bin>, c, C<bin>, m<bin> <a>, L, ?; bench r<bin>, x<bin> [n], n<bin>, d"));
#else
					Serial.println(F("TC: M, o<bin> <rate>, f<bin> <m behind>, a<bin>, A, s<n>, S, c<bin>, c, C<bin>, m<bin> <a>, L, ?"));
#endif
				}
			}
			Len = 0;
		}
		else if (Len < sizeof(Line) - 1)
		{
			Line[Len++] = c;
		}
	}
}

void TC_Update()
{
	TC_SerialCommands();
	TC_UpdateConnectionState();
	ISOBUStc->update();
	TC_UpdateConnectionState();

	if (!ISOBUStc->get_is_connected())
	{
		TC_LeaveCommand();		// does nothing unless the TC was commanding
	}

	// the operator's master and section switches gate the TC's sections (a switched-off section
	// stops here at once, without waiting for AOG; also with an OEM TC). Prime first: it may end here (master off,
	// time, moving), and while it runs every section not switched off is on (Prime_Isobus_Design.md T2 / T3)
	TC_PrimeUpdate();
	TC_GateSections();
	TC_UpdateDelay();		// P6 D

	// manual drives only with master and a section on (Q1, D3: no application without the TC's sections)
	for (uint8_t r = 0; r < TC_RateCount(); r++)
	{
		// P5 B5: the product's own cells (§ 12 B7: a bypass prime flows with the sections shut)
		bool CanApply = TC_ProductMaster(r) && (TC_ProductCellsOn(r) || TC_BypassPriming(r));	// P5 G2: only with its bypass
		Sensor[r].ManualAdjust = (!AutoOn[r] && CanApply && TC_ProductOn(r)) ? TC_ManualPWM[r] : 0;	// a disabled product applies nothing (§ 7.3)
	}

	// each bin's rate becomes its sensor's target as speed and active width change
	TC_RefreshCommandTime();
	for (uint8_t r = 0; r < TC_RateCount(); r++)
	{
		// a fan: no target (monitor only), its pulses always counted for the RPM (RC's rule: a fan expects flow)
		Sensor[r].TargetUPM = TC_IsFan(r) ? 0.0f : TC_TargetUPM(r);
		FlowExpected[r] = TC_IsFan(r) || TC_ProductCellsOn(r) || TC_BypassPriming(r);	// RC's flow-path rule: one of its cells is on (P5 B5); or a bypass prime through its bypass (§ 12 B7, P5 G2)
	}

	TC_CalUpdate();		// a calibration run overrides the outputs (§ 20)
	TC_TankUpdate(false);	// tank, applied and area (§ 23)
#if TC_TASK_TOTALS
	TC_UpdateTaskTotals();
#endif
	TC_UpdateRateAlarm();	// § 28

	// a product name change goes into the bin's designator, re-uploaded only while master is off (an operator rate change
	// no longer needs one: the default rate is process data, § 7.3)
	if (TC_NameChanged && !TC_AnyMaster())
	{
		TC_NameChanged = false;
		TC_DDOPNeedsReupload = true;
	}
	// and a change of the unit the VT shows (§ 12c: the rate DVP, so RC follows)
	if (TC_UnitsChanged && !TC_AnyMaster())
	{
		TC_UnitsChanged = false;
		TC_DDOPNeedsReupload = true;
	}

	TC_UpdateMasterLink();

	if (TC_DDOPNeedsReupload && ISOBUStc->get_is_connected())
	{
		TC_DDOPNeedsReupload = false;
		TC_ReuploadAt = millis() | 1;
		// F8 (§ 21.15): AgIsoStack's re-upload of a DeviceDescriptorObjectPool clears its binary, then goes deactivate ->
		// delete -> request transfer without regenerating it, so it asks for a 0-byte transfer, the TC times the client
		// out and only the full reconnect uploads (~10 s). The board builds the binary itself and uses the pointer form,
		// which takes its size from here. TC_DDOPBinary stays alive: a later reconnect reads it again.
		auto ddop = TC_CreateDDOP();
		uint8_t serverVersion = static_cast<uint8_t>(ISOBUStc->get_connected_tc_version());
		if (serverVersion < ddop->get_task_controller_compatibility_level()) ddop->set_task_controller_compatibility_level(serverVersion);	// as AgIsoStack's ProcessDDOP
		TC_DDOPBinary.clear();
		if (ddop->generate_binary_object_pool(TC_DDOPBinary) && !TC_DDOPBinary.empty())
		{
			ISOBUStc->reupload_device_descriptor_object_pool(TC_DDOPBinary.data(), static_cast<std::uint32_t>(TC_DDOPBinary.size()));
		}
		else
		{
			Serial.println(F("TC: DDOP binary not generated, not re-uploaded"));
		}
	}

	if (TC_ProcessDataReady() && (millis() - TC_LastReport >= 1000))
	{
		TC_LastReport = millis();
		TC_ReportActualSectionState(false);
		for (uint8_t r = 0; r < TC_RateCount(); r++)
		{
			if (TC_IsBin(r))
			{
				ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BIN_BASE + r, TC_ActualRateDDI(r));
				ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BIN_BASE + r, TC_TotalDDI(r));
				ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BIN_BASE + r, TC_DDI_TOTAL_AREA);
				ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BIN_BASE + r, TC_DDI_ACTUAL_WIDTH);
			}
		}
		ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BOOM, TC_DDI_ACTUAL_WIDTH);
		ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BOOM, static_cast<std::uint16_t>(isobus::DataDescriptionIndex::ActualSpeed));
		ISOBUStc->on_value_changed_trigger(TC_ELEMENT_BOOM, static_cast<std::uint16_t>(isobus::DataDescriptionIndex::ActualWorkState));
	}
}

// after section count or widths change (later: from RC or the VT)
void TC_GeometryChanged()
{
	TC_SaveSettings();
	TC_DDOPNeedsReupload = true;
}

#endif
