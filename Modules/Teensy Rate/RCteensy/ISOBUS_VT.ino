// ISOBUS_VT.ino - run screen and controls on a virtual terminal (ISOBUS build only)
// Group 3 step 1 (IsoBus\Group3_Step1_VT_Run_Screen_Design.md): the run screen. Per product:
// target, actual, unit and state; the sections; speed, width and the TC link.
// The ISOBUS build is always Terminal mode (Group3_Step2_Rate_Source_Design.md § 18): the VT controls the
// board and, through AOG-TaskController, AOG's auto and section buttons.
// Group 3 step 2a-2 (§ 14), 15b (§ 17), keys as RC's main screen (§ 19):
// - Run: keys Home, Master, Rx (all products), Auto Rate (all products), Auto Sec, Setup. Each key's
//   background colour shows its state (green on, teal off, yellow mixed, red Rx on without a map rate;
//   § 21.18), as RC's buttons do; no header status lines. Every page: Home on top, Master second where shown (§ 21.18). Each product name is a button
//   (the VT's own border): touch it, or on a VT without touch move the VT's focus to it and press
//   Enter, to open that product's page. Each section is a button: touch switches it off / on.
// - Product page (selected product): values, Rx state, base rate input, auto / manual and the PWM;
//   keys Rx, Auto (coloured for the product), +, -, Setup, Back.
// - Product settings (§ 21, the product page's Setup key): name, type, quantity unit, density and minimum
//   flow as RC's; keys PID, PID 2, Back (to the product page). PID and PID 2: Back (to the settings).
//   RC's 32502 is ignored in this build.
// - Setup: firmware, module, description; keys Cal (calibration, § 20), Boom (§ 24, the Sections page: section count and
//   widths, the board being the authority for any TC; Same sets every width to section 1's), Press (pressure), Relays
//   (ISOBUS_Relay_Types_Design.md: each relay's type and section, Save / Renumber / Reset).
// The keys call ISOBUS_TC.ino (TC_SetMaster, TC_SetVrOff, TC_SetAuto, TC_ToggleAutoAll,
// TC_SetAutoSections, TC_SetSectionSwitch, TC_SetManualPWM, TC_SetOperatorRate); a refused key shows
// a message for 4 s in the message bar at the bottom (§ 21.15), which also warns while the TC isn't connected.
//
// The object pool is built in code at start-up (ISO 11783-6 binary records: object ID, type,
// attributes), the same method as AOG-TaskController's rate source page (assign_page.cpp). All 6
// rows and 16 sections are always in the pool; rows past the sensor count and sections past the
// section count are hidden at run time, so the pool only changes with the firmware. Its 7
// character version label ("RC" + 5 hex digits of the pool's CRC) lets the VT store it, and works
// with VT versions 3 and 4 as well as 5+. Layout is in 480 x 480 units; the client scales it.
//
// Updates: nothing is sent before the client is connected. After each connect every value goes
// once; then a scan every 500 ms sends only what changed. Numbers, section colours and hide/show
// are single frames (at most VT_SCAN_BUDGET per scan). Text longer than 3 characters needs a
// transport session, and only one can run to the VT at a time, so text goes one string every
// VT_STRING_GAP_MS. A send that fails is not marked as sent and is tried again later.
//
// Units (§ 26): metric or imperial from the terminal's Language Command (area, distance) or the Setup override;
// quantities in each product's own unit. Display only: stored values and the TC stay metric / ISO.
//
// Not here yet: the address claim re-request
// (AOG-TaskController bdf83e4; only if bench test 4 shows the race).

#if ISOBUS_ENABLED

// ---- ISO 11783-6 object types ----
const uint8_t VT_TYPE_WORKING_SET = 0;
const uint8_t VT_TYPE_DATA_MASK = 1;
const uint8_t VT_TYPE_CONTAINER = 3;
const uint8_t VT_TYPE_SOFT_KEY_MASK = 4;
const uint8_t VT_TYPE_KEY = 5;
const uint8_t VT_TYPE_BUTTON = 6;
const uint8_t VT_TYPE_INPUT_STRING = 8;
const uint8_t VT_TYPE_INPUT_NUMBER = 9;
const uint8_t VT_TYPE_INPUT_LIST = 10;
const uint8_t VT_TYPE_OUTPUT_STRING = 11;
const uint8_t VT_TYPE_OUTPUT_NUMBER = 12;
const uint8_t VT_TYPE_OUTPUT_RECTANGLE = 14;
const uint8_t VT_TYPE_NUMBER_VARIABLE = 21;
const uint8_t VT_TYPE_FONT_ATTRIBUTES = 23;
const uint8_t VT_TYPE_LINE_ATTRIBUTES = 24;
const uint8_t VT_TYPE_FILL_ATTRIBUTES = 25;
const uint8_t VT_TYPE_OBJECT_POINTER = 27;

// ---- colours (VT standard palette), fonts, justification ----
const uint8_t VT_BLACK = 0;
const uint8_t VT_WHITE = 1;			// input fields
const uint8_t VT_TEAL = 3;			// button faces and stateless soft keys, white text (§ 21.17)
const uint8_t VT_SILVER = 7;		// mask background, as AOG-TaskController's pool
const uint8_t VT_GREY = 8;			// section off
const uint8_t VT_GREEN = 40;		// on / active: keys, sections, calibration tick; #00CC00 (cube r 0, g 4, b 0), darker than
									// lime (user 2026-11-29, § 21.18), black label
const uint8_t VT_RED = 12;			// section switched off by the operator; Master off; Rx on without a map rate
const uint8_t VT_YELLOW = 14;		// key: mixed (some products one way, some the other)
const uint8_t VT_INPUT_FILL = 230;	// inputs: light yellow #FFFFCC (colour cube 16 + 36 r + 6 g + b), in a 2 px black
									// frame; read-only values are white without one (§ 21.12)
const uint8_t VT_MESSAGE_FILL = 223;	// message bar: light orange #FFCC99 (cube r 5, g 4, b 3), not an input's yellow (§ 21.15)
const uint8_t VT_FONT_8X12 = 2;
const uint8_t VT_FONT_12X16 = 3;
const uint8_t VT_FONT_16X24 = 5;
const uint8_t VT_LEFT_MIDDLE = 0x04;
const uint8_t VT_CENTRE_MIDDLE = 0x05;
const uint8_t VT_RIGHT_MIDDLE = 0x06;
const uint8_t VT_TRANSPARENT = 0x01;	// output string / number option bit 0

// ---- object IDs ----
const uint16_t VT_ID_WORKING_SET = 0;
const uint16_t VT_ID_DESIGNATOR = 1;		// "RC <module ID>" in the VT's working set list
const uint16_t VT_ID_FONT_NORMAL = 100;		// 12 x 16
const uint16_t VT_ID_FONT_LARGE = 101;		// 16 x 24
const uint16_t VT_ID_FONT_SMALL = 102;		// 8 x 12
const uint16_t VT_ID_FONT_DENSITY = 103;	// 12 x 16, the "Density" label: grey when disabled (§ 21.10)
const uint16_t VT_ID_FONT_DENSITY_VALUE = 104;	// 12 x 16, the "Density value" label
// 12 x 16, a value's label and unit, greyed with its disabled input while its switch is off (user 2026-12-13: greyed,
// not hidden, as density)
const uint16_t VT_ID_FONT_MINVALUE = 140;		// product settings: the minimum's value (minimum Off)
const uint16_t VT_ID_FONT_BAND = 141;			// product settings: the rate alarm's band (alarm Off)
const uint16_t VT_ID_FONT_PM_END = 142;			// Prime page: the end speed (end on movement Off)
const uint16_t VT_ID_FONT_PRIME = 143;			// 12 x 16, the Prime button's label: white, black on yellow (armed, as the keys K3)
const uint16_t VT_ID_FONT_BUTTON = 105;		// 12 x 16 white: text on a teal button face (§ 21.17)
const uint16_t VT_ID_FONT_KEY = 106;		// 12 x 16 white: labels of the stateless (teal) soft keys (K1)
// key fonts are used by keys only (K2a): AgIsoVirtualTerminal seems to scale a font object once, where first drawn,
// so a font shared with a mask (drawn 1:1) showed unscaled on the ~62 px keys
const uint16_t VT_ID_FONT_BUTTON_LARGE = 108;	// 16 x 24 white: + / - on the product page (§ 21.18)
const uint16_t VT_ID_FONT_PWM = 109;		// 12 x 16, the product page's PWM line: black (no longer greyed in auto, user 2026-12-01)
const uint16_t VT_ID_FONT_KEY_BLACK = 107;		// 12 x 16 black, keys only: state key labels on green / yellow (K3)
// K3 (§ 21.18): a state key shows its label through an object pointer, switched between a white label (1300 + k)
// and a black one (1500 + k). Change Font Attributes is not used on keys: AgIsoVirtualTerminal applied its size
// unscaled, so changed labels came out larger than the others.
const uint16_t VT_ID_KEY_POINTER_BASE = 1400;
const uint16_t VT_ID_KEY_LABEL_BLACK_BASE = 1500;
const uint16_t VT_ID_LINE_BLACK = 110;
const uint16_t VT_ID_LINE_INPUT = 111;		// input frames: black, 1 px (was 2, § 21.12)
const uint16_t VT_ID_FILL_INPUT = 112;
const uint16_t VT_ID_FILL_MESSAGE = 113;	// the message bar's fill (§ 21.15)
const uint16_t VT_ID_LINE_EDGE = 114;		// button edge: black, VT_EDGE px, bottom and right only (§ 21.17)
const uint16_t VT_ID_FILL_BUTTON = 115;		// button face: teal
const uint8_t VT_EDGE = 2;					// edge width (user 2026-11-29: 2 px)
const uint8_t VT_SUPPRESS_TOP_LEFT = 0x09;	// Output Rectangle line suppression: bit 0 top, bit 3 left
// input frames (§ 21.12): a rectangle 2 px larger on each side, placed at the input's x - 2, y - 2 just before it;
// shared by every input of that size
const uint16_t VT_ID_FRAME_24 = 120;		// number inputs 110 x 24
const uint16_t VT_ID_FRAME_28 = 121;		// number inputs 110 x 28
const uint16_t VT_ID_FRAME_NAME = 122;		// the name input 160 x 28
const uint16_t VT_ID_FRAME_LIST = 123;		// input lists 200 x 28
const int16_t VT_FRAME = 2;
// button backgrounds, the button's size
const uint16_t VT_ID_BFRAME_NAME = 124;		// product name buttons 118 x 36: teal face, black edge bottom and right (§ 21.17)
const uint16_t VT_ID_BFRAME_CAL = 125;		// calibration overview Cal select 36 x 36: 1 px black outline, no fill (§ 21.13)
// read-only field frames (§ 21.17): 1 px black, no fill, VT_FRAME larger on each side, placed at the field's
// x - 2, y - 2 just before it (as the input frames); shared by every field of that size
const uint16_t VT_ID_FFRAME_110 = 126;		// 110 x 20
const uint16_t VT_ID_FFRAME_156 = 127;		// 156 x 20
const uint16_t VT_ID_FFRAME_270 = 128;		// 270 x 20
const uint16_t VT_ID_FFRAME_120 = 129;		// 120 x 20
const uint16_t VT_ID_FFRAME_276 = 131;		// 276 x 20
const uint16_t VT_ID_BFRAME_PM = 132;		// product page + / - buttons 60 x 44: teal face, edge (§ 21.18)
const uint16_t VT_ID_BFRAME_WIDE = 133;		// product page Tank / Area buttons 170 x 34: teal face, edge (§ 23)
const uint16_t VT_ID_BFRAME_BAR = 134;		// tank bar frame 44 x 220 (vertical, user 2026-11-30), 1 px, no fill
const uint16_t VT_ID_FILL_BAR_EMPTY = 136;	// tank bar's empty part: silver, as the mask
// the PWM line's own objects: only the - / + faces change with auto / manual (user 2026-12-01)
const uint16_t VT_ID_FILL_BUTTON_PM = 137;	// - / + face: teal (both modes, V4)
const uint16_t VT_ID_FFRAME_PWM = 138;		// the PWM value's frame 64 x 24
const uint16_t VT_ID_LINE_PWM = 139;		// its line: black
const uint16_t VT_ID_FILL_BAR = 135;		// tank bar fill: green, red below 10 %
const uint16_t VT_ID_MASK = 1000;			// run screen
const uint16_t VT_ID_MASK_PRODUCT = 1001;
const uint16_t VT_ID_MASK_SETUP = 1002;
const uint16_t VT_ID_MASK_CAL = 1003;		// product calibration page (§ 20)
const uint16_t VT_ID_MASK_CALO = 1004;		// calibration overview (§ 20.6), from the Setup page
const uint16_t VT_ID_SKM_CALO = 1104;
const uint16_t VT_ID_SKM_RUN = 1100;		// soft key masks
const uint16_t VT_ID_SKM_PRODUCT = 1101;
const uint16_t VT_ID_SKM_SETUP = 1102;
const uint16_t VT_ID_SKM_CAL = 1103;
const uint16_t VT_ID_KEY_BASE = 1200;		// key k: 1200 + k, its label 1300 + k
const uint16_t VT_ID_KEY_LABEL_BASE = 1300;
const uint16_t VT_ID_TITLE = 2000;
const uint16_t VT_ID_MESSAGE = 2004;		// the message bar's text (a refused key, or the No TC warning)
const uint16_t VT_ID_MESSAGE_BAR = 2005;	// container at the bottom of every mask, hidden with nothing to show (§ 21.15)
const uint16_t VT_ID_MESSAGE_RECT = 2006;	// its light orange box, 1 px black frame
// rate alarm (§ 28 V2): a red button over the whole bar, inside the bar's container, shown only while an unsilenced
// alarm shows; pressing it silences every product in alarm
const uint16_t VT_ID_ALARM_C = 2007;		// container, hidden at start
const uint16_t VT_ID_ALARM_BUTTON = 2008;
const uint16_t VT_ID_ALARM_RECT = 2009;		// red box, 1 px black frame
const uint16_t VT_ID_ALARM_TEXT = 2010;		// "Rate low: <name>" in white
const uint16_t VT_ID_FILL_ALARM = 116;		// red
const uint8_t VT_KEYCODE_ALARM = 84;
const uint32_t VT_ALARM_SOUND_REPEAT_MS = 60000;	// 255 x 0.5 s lasts ~127 s: sent again well before it runs out
const int16_t VT_MESSAGE_BAR_Y = 450;
const uint16_t VT_MESSAGE_BAR_HEIGHT = 30;
const uint8_t VT_MESSAGE_LENGTH = 39;		// 12 x 16 font in 468 px
const uint16_t VT_ID_HEAD_BASE = 2090;		// 2090-2094 column heads
const uint16_t VT_ID_ROW_BASE = 2100;		// row r: 2100 + 10 r + offset below
const uint16_t VT_ID_ROW_BUTTON_BASE = 2200;	// row r's name as a button: touch selects the product
const uint8_t VT_KEYCODE_ROW_BASE = 20;		// its key code: 20 + r (soft keys use 1-10)
const uint8_t VT_ROW_CONTAINER = 0;
const uint8_t VT_ROW_NAME = 1;
const uint8_t VT_ROW_TARGET = 2;
const uint8_t VT_ROW_TARGET_VAR = 3;
const uint8_t VT_ROW_ACTUAL = 4;
const uint8_t VT_ROW_ACTUAL_VAR = 5;
const uint8_t VT_ROW_UNIT = 6;
const uint8_t VT_ROW_STATE = 7;
const uint8_t VT_ROW_ACTUAL_FONT = 8;		// the actual's own font: red while the product is in alarm (§ 28 V5)
const uint16_t VT_ID_SECTION_CONTAINER_BASE = 2300;	// + s
const uint16_t VT_ID_SECTION_RECT_BASE = 2320;		// + s
const uint16_t VT_ID_SECTION_FILL_BASE = 2340;		// + s
const uint16_t VT_ID_SECTION_BUTTON_BASE = 2360;	// + s: touch switches the section on / off (batch 15b)
const uint16_t VT_ID_SECTION_LABEL_BASE = 2380;	// + s: its number "1"-"16", on the button (user 2026-12-06)
const uint8_t VT_KEYCODE_SECTION_BASE = 40;			// its key code: 40 + s
// section buttons (user 2026-12-06): 28 px wide every 29 px, the row centred for the section count
const uint16_t VT_SECTION_WIDTH = 28;
const uint16_t VT_SECTION_PITCH = 29;
const int16_t VT_SECTION_Y = 350;
const uint16_t VT_ID_SPEED_LABEL = 2400;
const uint16_t VT_ID_SPEED = 2401;
const uint16_t VT_ID_SPEED_VAR = 2402;
const uint16_t VT_ID_SPEED_UNIT = 2403;
const uint16_t VT_ID_WIDTH_LABEL = 2405;
const uint16_t VT_ID_WIDTH = 2406;
const uint16_t VT_ID_WIDTH_VAR = 2407;
const uint16_t VT_ID_WIDTH_UNIT = 2408;
const uint16_t VT_ID_PRESSURE = 2409;		// VT_Pressure_Design.md § 3.5: "250 kPa" on the speed / width line, after the width (bottom right until 2026-12-13); blank with no reading

// Pressure page (VT_Pressure_Design.md § 3.7, Setup's Press key): staged values, Save keeps them
const uint16_t VT_ID_MASK_PRESSURE = 1015;
const uint16_t VT_ID_SKM_PRESSURE = 1115;
const uint16_t VT_ID_PR_TITLE = 3900;
const uint16_t VT_ID_PR_LABEL_BASE = 3901;		// 3901-3908, VT_PR_LINES labels
const uint16_t VT_ID_PR_READING = 3910;			// live raw reading, output
const uint16_t VT_ID_PR_READING_VAR = 3911;
const uint16_t VT_ID_PR_INPUT_BASE = 3912;		// + field: inputs 3912-3917 (VT_PR_RAW1 ... VT_PR_MAX)
const uint16_t VT_ID_PR_VAR_BASE = 3920;		// + field: their variables 3920-3925
const uint16_t VT_ID_PR_UNIT = 3926;			// the pressure unit beside each pressure input (one object, placed 3 times)
const uint16_t VT_ID_PR_NOW = 3927;				// live pressure "250 kPa" / "No reading"
// Use buttons beside the two point readings: the live raw reading into that point (staged)
const uint16_t VT_ID_PR_USE1 = 3928;
const uint16_t VT_ID_PR_USE2 = 3929;
const uint16_t VT_ID_PR_USE_LABEL = 3930;		// "Use", shared by both buttons
const uint16_t VT_ID_BFRAME_USE = 3931;			// 60 x 32: teal face, black edge bottom and right (§ 21.17)
const uint16_t VT_ID_PR_USE0 = 3932;			// the zero reading's
const uint8_t VT_KEYCODE_PR_USE1 = 85;
const uint8_t VT_KEYCODE_PR_USE2 = 86;
const uint8_t VT_KEYCODE_PR_USE0 = 87;
const uint8_t VT_KEYCODE_W_COPY = 96;
const uint8_t VT_KEYCODE_OT_HOLD = 97;
const uint8_t VT_PR_RAW1 = 0;					// fields, in page order
const uint8_t VT_PR_KPA1 = 1;
const uint8_t VT_PR_RAW2 = 2;
const uint8_t VT_PR_KPA2 = 3;
const uint8_t VT_PR_ZERO = 4;
const uint8_t VT_PR_MAX = 5;
const uint8_t VT_PR_FIELDS = 6;
const uint8_t VT_PR_LINES = 8;					// Reading, the 6 fields, Now

// Relays page (ISOBUS_Relay_Types_Design.md § 4.3, P5 F3: the app's form; Layout's Relays key): relays 1-8 at x 5,
// 9-16 at x 244, a row every 40 from y 68. Row i: its number, the type list (Output, Main Valve, Master, Slave, Power,
// None), the Invert button and (Output only) the output number, in container 4010 + i. Staged values: Save keeps them.
const uint16_t VT_ID_MASK_RELAYS = 1016;
const uint16_t VT_ID_SKM_RELAYS = 1116;
const uint16_t VT_ID_RL_ITEM_BASE = 4000;		// 4000-4005 the type list's items (VT_RL_TYPES)
const uint16_t VT_ID_RL_CONTAINER_BASE = 4010;	// + i
const uint16_t VT_ID_RL_NUMBER_BASE = 4030;		// + i, "1"-"16"
const uint16_t VT_ID_RL_TYPE_BASE = 4050;		// + i, input list
const uint16_t VT_ID_RL_TYPE_VAR_BASE = 4070;	// + i
const uint16_t VT_ID_RL_SEC_CONTAINER_BASE = 4090;	// + i, the output input and its frame: hidden for other types
const uint16_t VT_ID_RL_SEC_BASE = 4110;		// + i, input number 1-16: the output (stored as RelaySection, 0-based)
const uint16_t VT_ID_RL_SEC_VAR_BASE = 4130;	// + i
const uint16_t VT_ID_RL_TITLE = 4150;
const uint16_t VT_ID_RL_HEAD_BASE = 4151;		// 4151 "Type", 4152 "Output", 4155 "Inv" over each column
const uint16_t VT_ID_RL_NOTE = 4153;			// "No relay on output: 7, 8" (small font), blank when every output used has one
const uint16_t VT_ID_FRAME_SEC = 4154;			// the output inputs' frame, 44 x 28
const uint16_t VT_ID_RL_HEAD_INV = 4155;
const uint16_t VT_ID_FRAME_RL_TYPE = 4156;		// the type lists' frame, 100 x 28
const uint16_t VT_ID_RL_HINT_BASE = 4157;		// 4157-4158: the hint's two lines (the app's type hint, P5 F7)
const uint8_t VT_RL_HINT_LENGTH = 58;			// 8 px a character in 470
const uint16_t VT_ID_RL_INV_BASE = 4760;		// + i, the Invert button: "On" / "Off"
const uint16_t VT_ID_RL_INV_TEXT_BASE = 4780;
const uint16_t VT_ID_RL_INV_FILL_BASE = 4800;
const uint16_t VT_ID_RL_INV_FACE_BASE = 4820;	// to 4835
const uint8_t VT_KEYCODE_RL_INV = 98;
const uint16_t VT_ID_RL_NUMBTN_BASE = 4840;	// + i, the relay number as a flat button: a tap shows its hint (P5 F7), to 4855
const uint8_t VT_KEYCODE_RL_NUM = 99;
const int16_t VT_RL_TYPE_W = 100;				// "Main Valve" in the 8 x 12 font
const int16_t VT_RL_INV_W = 48;
const uint8_t VT_RL_TYPES = 6;
const uint8_t VT_RL_NOTE_LENGTH = 56;			// 8 px a character in 470

// P5 part E-R (Board_Product_Rows_Design.md 5.1R): the Output page (Layout's Output key), the app's Outputs page
// on the VT. The sections across the top (number, width); a block per product that follows sections (name line:
// Switch, Output, Sections hold; an Output line and a Switch line of number fields, 0 = none). 4 blocks; More shows
// products 5-6. Staged in TC_RowsEdit until Save.
const uint16_t VT_ID_MASK_OUTPUT = 1018;
const uint16_t VT_ID_SKM_OUTPUT = 1118;			// Home, Save, Reset, Back
const uint16_t VT_ID_SKM_OUTPUT_MORE = 1119;	// ... and More, with more than 4 products (R9)
const uint16_t VT_ID_OT_TITLE = 4300;
const uint16_t VT_ID_OT_HEAD_SEC = 4301;		// "Sec" left of the header
const uint16_t VT_ID_OT_LBL_OUTPUT = 4303;		// "Output", small: gutter and name line (shared)
const uint16_t VT_ID_OT_LBL_SWITCH = 4304;		// "Switch"
const uint16_t VT_ID_OT_HOLD_FONT = 4309;		// the hold buttons' text: 8 x 12, white
const uint16_t VT_ID_OT_NOTE = 4313;
const uint16_t VT_ID_OT_HEAD_FILL = 4314;		// the header cells' fill
const uint16_t VT_ID_OT_GUT_OUTPUT = 4315;		// "Output" / "Switch" left of a block's cells (an object once per parent)
const uint16_t VT_ID_OT_GUT_SWITCH = 4316;
const uint16_t VT_ID_OT_BLOCK_BASE = 4320;		// + b: name line and gutter labels, hidden when unused
const uint16_t VT_ID_OT_NAME_BASE = 4324;		// + b, the product's name (slot)
const uint16_t VT_ID_OT_PKEY_BASE = 4328;		// + b, product switch 0-16
const uint16_t VT_ID_OT_PKEY_VAR_BASE = 4332;
const uint16_t VT_ID_OT_POUT_BASE = 4336;		// + b, product output 0-16
const uint16_t VT_ID_OT_POUT_VAR_BASE = 4340;
const uint16_t VT_ID_OT_HOLD_BASE = 4344;		// + b, on / off button: "Sections hold on" / "Sections hold off"
const uint16_t VT_ID_OT_HOLD_TEXT_BASE = 4348;
const uint16_t VT_ID_OT_HOLD_FILL_BASE = 4352;
const uint16_t VT_ID_OT_HOLD_FACE_BASE = 4356;
const uint16_t VT_ID_OT_HCOL_BASE = 4360;		// + s, header cell container (moved with the count)
const uint16_t VT_ID_OT_HRECT_BASE = 4376;		// + s, its frame (resized)
const uint16_t VT_ID_OT_HNUM_BASE = 4392;		// + s, "1"-"16"
const uint16_t VT_ID_OT_CELL_BASE = 4440;		// + 16 b + s: a column's Output and Switch cells (moved, hidden)
const uint16_t VT_ID_OT_COUT_BASE = 4504;		// + 16 b + s, output 1-16 (resized, coloured)
const uint16_t VT_ID_OT_COUT_VAR_BASE = 4568;
const uint16_t VT_ID_OT_CSW_BASE = 4632;		// + 16 b + s, switch 0-16
const uint16_t VT_ID_OT_CSW_VAR_BASE = 4696;	// to 4759
const uint16_t VT_OT_HOLD_W = 142;				// "Sections hold off": 17 x 8 px
// R3 (revised 2026-12-21, user): a colour per output number, the same in every block (same colour = same relay):
// 16 light colours of the VT palette's colour cube (16 + 36 r + 6 g + b)
// stronger colours (bench 2026-12-21: the light tints looked alike): orange, blue, green, magenta, yellow, cyan, red,
// violet, lime, pink, sea green, ochre, sky blue, brick, slate blue, olive
const uint8_t VT_OtColours[TC_MaxOutput] = { 215, 75, 77, 213, 227, 87, 203, 141, 155, 218, 72, 179, 117, 174, 104, 185 };
const uint8_t VT_OT_BLOCKS = 4;
const int16_t VT_OT_GUTTER = 64;				// left of the columns: "Section", 7 x 8 px
const int16_t VT_OT_AREA = 412;					// the columns' width: 16 sections = 25 px
const int16_t VT_OT_MAX_COL = 103;
const int16_t VT_OT_CELL_H = 22;
const uint8_t VT_OT_SIZED = 10;					// objects resized per column: header frame and number, 4 Output and 4 Switch cells
const uint16_t VT_OT_HEAD_H = 20;				// the header: section numbers only (widths dropped, bench 2026-12-21: on the Layout page)
const uint32_t VT_OT_FAST_MS = 100;			// the next scan while a layout is still being sent
// P5 F3: the list's order (Output, Main Valve, Master, Slave, Power, None) -> the stored type (RC's RelayTypes values,
// TC_RLY_*), without and with Invert (Power and None have no Invert)
const uint8_t VT_RlPlain[VT_RL_TYPES] = { TC_RLY_SECTION, TC_RLY_MAIN, TC_RLY_MASTER, TC_RLY_SLAVE, TC_RLY_POWER, TC_RLY_NONE };
const uint8_t VT_RlInverted[VT_RL_TYPES] = { TC_RLY_INV_SECTION, TC_RLY_INV_MAIN, TC_RLY_INV_MASTER, TC_RLY_BYPASS, TC_RLY_POWER, TC_RLY_NONE };

// Prime page (Prime_Isobus_Design.md V4, Setup's Prime key): a line every 40 from y 60, as the Pressure page; staged
// values, Save keeps them
// Offset page (Board_Booms_P6_Design.md part D; Layout's Offset key): a row per product, not the fans (as the app):
// its name and how far it is behind the front-most product
const uint16_t VT_ID_MASK_OFFSET = 1019;
const uint16_t VT_ID_SKM_OFFSET = 1120;
const uint16_t VT_ID_OF_TITLE = 4860;
const uint16_t VT_ID_OF_HEAD = 4861;			// "Behind, m" / "Behind, ft" over the inputs
const uint16_t VT_ID_OF_NOTE_BASE = 4862;		// 4862-4863: what the distance is
const uint16_t VT_ID_OF_CONTAINER_BASE = 4870;	// + k, row k (hidden past the products)
const uint16_t VT_ID_OF_NAME_BASE = 4880;		// + k
const uint16_t VT_ID_OF_INPUT_BASE = 4890;		// + k, input number, tenths of m or ft
const uint16_t VT_ID_OF_VAR_BASE = 4900;		// + k
const uint16_t VT_ID_MASK_PRIME = 1017;
const uint16_t VT_ID_SKM_PRIME = 1117;
const uint16_t VT_ID_PM_TITLE = 4200;
const uint16_t VT_ID_PM_LABEL_BASE = 4201;		// 4201-4207, VT_PM_LINES labels
const uint16_t VT_ID_PM_INPUT_BASE = 4210;		// + field: inputs 4210-4213 (VT_PM_PCT ... VT_PM_END)
const uint16_t VT_ID_PM_VAR_BASE = 4215;		// + field: their variables 4215-4218
const uint16_t VT_ID_PM_UNIT_PCT = 4220;		// "%"
const uint16_t VT_ID_PM_UNIT_TIME = 4221;		// "s"
const uint16_t VT_ID_PM_UNIT_SPEED = 4222;		// "km/h" / "mph" beside the prime speed
const uint16_t VT_ID_PM_UNIT_END = 4223;		// ... and the end speed
const uint16_t VT_ID_PM_ENDMOVE = 4230;			// on / off button: end on movement
const uint16_t VT_ID_PM_ENDMOVE_TEXT = 4231;
const uint16_t VT_ID_PM_ENDMOVE_FILL = 4232;
const uint16_t VT_ID_PM_ENDMOVE_FACE = 4233;
const uint16_t VT_ID_PM_SHOW = 4234;			// on / off button: the Prime button shown
const uint16_t VT_ID_PM_SHOW_TEXT = 4235;
const uint16_t VT_ID_PM_SHOW_FILL = 4236;
const uint16_t VT_ID_PM_SHOW_FACE = 4237;
const uint8_t VT_KEYCODE_PM_ENDMOVE = 93;
const uint8_t VT_KEYCODE_PM_SHOW = 94;
const uint16_t VT_ID_PM_BYPASS = 4245;			// Sections / Bypass button: prime through (§ 12 B11)
const uint16_t VT_ID_PM_BYPASS_TEXT = 4246;
const uint16_t VT_ID_PM_BYPASS_FILL = 4247;
const uint16_t VT_ID_PM_BYPASS_FACE = 4248;
const uint8_t VT_KEYCODE_PM_BYPASS = 95;
const uint8_t VT_PM_PCT = 0;					// number fields, in page order
const uint8_t VT_PM_SPEED = 1;
const uint8_t VT_PM_TIME = 2;
const uint8_t VT_PM_END = 3;
const uint8_t VT_PM_FIELDS = 4;
const uint8_t VT_PM_LINES = 7;					// rate, speed, time, end on movement, end speed, Prime button, prime through
// the Prime button (§ 4a): in the footer the run and product pages share, between the width and the pressure
const uint16_t VT_ID_PRIME_C = 4240;			// its container: hidden when the Prime page's switch is off
const uint16_t VT_ID_PRIME_BTN = 4241;
const uint16_t VT_ID_PRIME_LABEL = 4242;
const uint16_t VT_ID_PRIME_FILL = 4243;			// teal, green while priming
const uint16_t VT_ID_PRIME_FACE = 4244;
const uint8_t VT_KEYCODE_PRIME = 92;
const uint16_t VT_PRIME_WIDTH = 100;
const uint16_t VT_PRIME_HEIGHT = 36;				// was 28; taller into the gap below the sections (user 2026-12-13)
// bottom right on the speed / width line; the pressure moved into the gap after the width (user 2026-12-13: swapped)
const int16_t VT_PRIME_X = 376;					// to 476 of the 480 mask, as the pressure was (480 - 96 - 4)
const int16_t VT_PRIME_Y = 396;					// bottom at 432 as before (speed / width line y 410); 6 px below the sections (350-390)
const int16_t VT_PRESSURE_X = 262;				// 96 wide, right-aligned: 262-358 (the width unit ends at 249)

// product page: label k at 2500 + k, value objects below
const uint16_t VT_ID_P_TITLE = 2490;
const uint16_t VT_ID_P_LABEL_BASE = 2500;
const uint16_t VT_ID_P_TARGET = 2520;
const uint16_t VT_ID_P_TARGET_VAR = 2521;
const uint16_t VT_ID_P_TARGET_UNIT = 2522;
const uint16_t VT_ID_P_ACTUAL = 2523;
const uint16_t VT_ID_P_ACTUAL_VAR = 2524;
const uint16_t VT_ID_P_ACTUAL_UNIT = 2525;
const uint16_t VT_ID_P_STATE = 2526;
const uint16_t VT_ID_P_VARRATE = 2527;		// "On (map rate)", "Off (base rate)", ...
const uint16_t VT_ID_P_OPRATE = 2528;		// input number: the base (operator) rate, tenths per ha
const uint16_t VT_ID_P_OPRATE_VAR = 2529;
const uint16_t VT_ID_P_OPRATE_UNIT = 2530;
const uint16_t VT_ID_P_CONTROL = 2533;
const uint16_t VT_ID_P_PWM = 2534;			// output in %, variable = % + 100 (offset -100)
const uint16_t VT_ID_P_PWM_VAR = 2535;
const uint16_t VT_ID_P_PWM_UNIT = 2536;
const uint16_t VT_ID_P_MINUS = 2537;		// buttons beside PWM output (§ 21.18 P2), hold to repeat
const uint16_t VT_ID_P_PLUS = 2538;
const uint16_t VT_ID_P_MINUS_LABEL = 2539;
const uint16_t VT_ID_P_PLUS_LABEL = 2540;
const uint8_t VT_KEYCODE_P_MINUS = 80;
const uint8_t VT_KEYCODE_P_PLUS = 81;
const uint8_t VT_P_LINES = 3;				// labels: Actual, Target, PWM output (§ 23 V1; the PWM one in its container)
// § 23 V1: Tank and Area buttons (RC's main screen), the tank bar, the PWM line in a container (always shown)
const uint16_t VT_ID_P_TANK_BTN = 2541;
const uint16_t VT_ID_P_TANK_LABEL = 2542;	// "Tank left" / "Tank applied" / "Bin empty"
const uint16_t VT_ID_P_TANK = 2543;			// tenths of the quantity unit
const uint16_t VT_ID_P_TANK_VAR = 2544;
const uint16_t VT_ID_P_TANK_UNIT = 2545;
const uint16_t VT_ID_P_AREA_BTN = 2546;
const uint16_t VT_ID_P_AREA_LABEL = 2547;	// "Area left" / "Area applied"
const uint16_t VT_ID_P_AREA = 2548;			// hundredths of ha
const uint16_t VT_ID_P_AREA_VAR = 2549;
const uint16_t VT_ID_P_AREA_UNIT = 2550;
const uint16_t VT_ID_P_BAR = 2552;			// fill rectangle, the whole inside of the frame: green, red below 10 %
const uint16_t VT_ID_P_BAR_EMPTY = 2553;	// silver cover from the top, its height = the empty part: the level rises
											// from the bottom (Change Size keeps the top-left corner)
const uint16_t VT_ID_P_BAR_PCT = 2554;		// level as one text, "62%", centred over the bar (2555-2556 no longer used)
const uint16_t VT_ID_P_RATE_C = 2558;		// Fan_Monitor_Design.md: everything after Actual, hidden for a fan
const uint16_t VT_ID_SKM_PRODUCT_FAN = 1113;	// the product page's keys for a fan: Home, Setup
const uint16_t VT_ID_SKM_PSET_FAN = 1114;		// the settings page's keys for a fan: Home, Back
const uint16_t VT_ID_P_PWM_CONTAINER = 2557;	// PWM label, value, % and - / +: always shown and active; - / + active in both modes (V4)
const uint8_t VT_KEYCODE_P_TANK = 82;
const uint8_t VT_KEYCODE_P_AREA = 83;
const uint16_t VT_BAR_WIDTH = 40;			// inside the 44 x 220 frame, 2 px from each side (vertical bar)
const uint16_t VT_BAR_HEIGHT = 216;

// tank page (§ 23 V5) and the Yes / No page (Q7: user asked for a page, not a double press)
const uint16_t VT_ID_MASK_TANK = 1009;
const uint16_t VT_ID_SKM_TANK = 1109;
const uint16_t VT_ID_MASK_MORE = 1010;		// density and minimum (§ 23 V7)
const uint16_t VT_ID_SKM_MORE = 1110;
const uint16_t VT_ID_MASK_CONFIRM = 1011;
const uint16_t VT_ID_SKM_CONFIRM = 1111;
const uint16_t VT_ID_T_TITLE = 3600;		// "<name>: tank"
const uint16_t VT_ID_T_LABEL_BASE = 3601;	// 3601-3604: In tank, Tank size, Applied, Area applied
const uint16_t VT_ID_T_LEFT = 3610;			// input, tenths of the quantity unit
const uint16_t VT_ID_T_LEFT_VAR = 3611;
const uint16_t VT_ID_T_SIZE = 3612;			// input, tenths of the quantity unit (moved from the product settings page 2026-12-06)
const uint16_t VT_ID_T_SIZE_VAR = 3613;
const uint16_t VT_ID_T_APPLIED = 3614;
const uint16_t VT_ID_T_APPLIED_VAR = 3615;
const uint16_t VT_ID_T_AREA = 3616;			// hundredths of ha
const uint16_t VT_ID_T_AREA_VAR = 3617;
const uint16_t VT_ID_T_UNIT_BASE = 3620;	// 3620-3622 the quantity unit, 3623 "ha"
const uint16_t VT_ID_Q_TITLE = 3630;		// the confirm page's question, two lines
const uint16_t VT_ID_Q_LINE2 = 3631;
const uint16_t VT_ID_M_TITLE = 3640;		// More page: "<name>: More" (density, minimum, rate alarm)

// Sections page (§ 24 U2, Setup's Sections key): the count, and each section's width in cm in two columns of 8.
// Section s: its number, input frame and input in container 3710 + s (hidden past the count)
const uint16_t VT_ID_MASK_SECTIONS = 1012;
const uint16_t VT_ID_SKM_SECTIONS = 1112;
const uint16_t VT_ID_W_TITLE = 3700;
const uint16_t VT_ID_W_COUNT_LABEL = 3701;
const uint16_t VT_ID_W_COUNT = 3702;		// input number, 1-16
const uint16_t VT_ID_W_COUNT_VAR = 3703;
const uint16_t VT_ID_W_HEAD_BASE = 3704;	// 3704-3705 "Width, cm" over each column
const uint16_t VT_ID_W_HEAD2_CONTAINER = 3706;	// the second column's head: hidden with 8 sections or fewer
const uint16_t VT_ID_W_TOTAL_LABEL = 3707;		// "Total", right of the count: the sections' full width, to check
const uint16_t VT_ID_W_TOTAL_FRAME = 3708;		// read-only frame, 84 wide
const uint16_t VT_ID_W_TOTAL = 3709;			// cm in hundredths of m: 2 decimals
const uint16_t VT_ID_W_TOTAL_VAR = 3790;
const uint16_t VT_ID_W_TOTAL_UNIT = 3791;
const uint16_t VT_ID_W_COPY = 3792;			// P5 D5: Copy, beside section 1's width: every width = section 1's (was the Same key)
const uint16_t VT_ID_W_COPY_LABEL = 3793;
const uint16_t VT_ID_W_CONTAINER_BASE = 3710;	// + s
const uint16_t VT_ID_W_NUMBER_BASE = 3730;		// + s
const uint16_t VT_ID_W_INPUT_BASE = 3750;		// + s, input number, cm
const uint16_t VT_ID_W_VAR_BASE = 3770;			// + s
const uint32_t VT_MaxWidthCm = 2000;			// TC_MaxSectionWidthMm in the units shown (§ 27 V3)
const uint32_t VT_MaxWidthIn = 787;

// setup page
const uint16_t VT_ID_S_TITLE = 2600;
const uint16_t VT_ID_S_LABEL_BASE = 2610;
const uint16_t VT_ID_S_FIRMWARE = 2621;
const uint16_t VT_ID_S_MODULE = 2622;
const uint16_t VT_ID_S_DESCRIPTION = 2623;
const uint16_t VT_ID_S_HINT = 2624;
// Units line (§ 26 V6): Terminal / Metric / Imperial, and what is in use
const uint16_t VT_ID_S_UNITS = 2625;			// input list
const uint16_t VT_ID_S_UNITS_VAR = 2626;
const uint16_t VT_ID_S_UNITS_ITEM_BASE = 2627;	// 3 items
const uint16_t VT_ID_S_UNITS_INUSE = 2630;		// "In use: ac, mph, psi" (pressure added 2026-12-13)
// Pressure unit line (VT_Pressure_Design.md § 3.6): Auto / psi / kPa / bar
const uint16_t VT_ID_S_PUNIT = 2631;			// input list
const uint16_t VT_ID_S_PUNIT_VAR = 2632;
const uint16_t VT_ID_S_PUNIT_ITEM_BASE = 2633;	// 4 items, 2633-2636
const uint8_t VT_S_LINES = 5;	// Firmware, Module, Description, Units (§ 26), Pressure unit

// calibration page (§ 20): label k at 2710 + k, values below; amounts and flows in L, kg or seeds
const uint16_t VT_ID_C_TITLE = 2700;
const uint16_t VT_ID_C_LABEL_BASE = 2710;
const uint16_t VT_ID_C_STEP = 2730;
const uint16_t VT_ID_C_SPEED = 2731;			// input number, tenths of km/h
const uint16_t VT_ID_C_SPEED_VAR = 2732;
const uint16_t VT_ID_C_SPEED_UNIT = 2733;
const uint16_t VT_ID_C_RATE = 2734;				// input number on the product page's base rate variable
const uint16_t VT_ID_C_RATE_UNIT = 2735;
const uint16_t VT_ID_C_TARGET = 2736;			// hundredths per minute
const uint16_t VT_ID_C_TARGET_VAR = 2737;
const uint16_t VT_ID_C_TARGET_UNIT = 2738;
const uint16_t VT_ID_C_ACTUAL = 2739;
const uint16_t VT_ID_C_ACTUAL_VAR = 2740;
const uint16_t VT_ID_C_ACTUAL_UNIT = 2741;
const uint16_t VT_ID_C_PWM = 2742;				// %, variable = % + 100
const uint16_t VT_ID_C_PWM_VAR = 2743;
const uint16_t VT_ID_C_PWM_UNIT = 2744;
const uint16_t VT_ID_C_PULSES = 2745;
const uint16_t VT_ID_C_PULSES_VAR = 2746;
const uint16_t VT_ID_C_EXPECTED = 2747;			// hundredths
const uint16_t VT_ID_C_EXPECTED_VAR = 2748;
const uint16_t VT_ID_C_EXPECTED_UNIT = 2749;
const uint16_t VT_ID_C_MEASURED = 2750;			// input number, hundredths
const uint16_t VT_ID_C_MEASURED_VAR = 2751;
const uint16_t VT_ID_C_MEASURED_UNIT = 2752;
const uint16_t VT_ID_C_CAL = 2753;				// meter cal, hundredths (pulses per RC unit)
const uint16_t VT_ID_C_CAL_VAR = 2754;
const uint16_t VT_ID_C_NEWCAL = 2755;
const uint16_t VT_ID_C_NEWCAL_VAR = 2756;
const uint16_t VT_ID_C_TYPE = 2757;				// control type, RC's names
const uint16_t VT_ID_C_CALPWM_CONTAINER = 2758;	// Cal PWM label + input: motor types only (RC hides it for valves)
const uint16_t VT_ID_C_CALPWM = 2759;			// input number, 0-255 as RC
const uint16_t VT_ID_C_CALPWM_VAR = 2760;
const uint8_t VT_C_LINES = 12;
const uint8_t VT_C_LINE_CALPWM = 6;				// its label is in the container

// calibration overview (§ 20.6): a row per product, row r's objects at 2900 + 20 r + offset
const uint16_t VT_ID_O_TITLE = 2800;
const uint16_t VT_ID_O_HEAD_BASE = 2810;		// 2810-2815 column heads
const uint16_t VT_ID_O_SPEED_LABEL = 2820;
const uint16_t VT_ID_O_ROW_BASE = 2900;
const uint8_t VT_O_CONTAINER = 0;
const uint8_t VT_O_NAME_BUTTON = 1;				// opens the product calibration page
const uint8_t VT_O_NAME = 2;
const uint8_t VT_O_CAL_CONTAINER = 3;			// hidden for a fan
const uint8_t VT_O_CAL_BUTTON = 4;				// selects the product for the run
const uint8_t VT_O_CAL_RECT = 5;
const uint8_t VT_O_CAL_FILL = 6;				// green selected, silver not
const uint8_t VT_O_STEP = 7;
const uint8_t VT_O_ACTUAL = 8;					// hundredths per minute
const uint8_t VT_O_ACTUAL_VAR = 9;
const uint8_t VT_O_PULSES = 10;
const uint8_t VT_O_PULSES_VAR = 11;
const uint8_t VT_O_EXPECTED = 12;				// hundredths
const uint8_t VT_O_EXPECTED_VAR = 13;
const uint8_t VT_KEYCODE_O_NAME_BASE = 60;		// key codes: 60 + r name, 70 + r Cal
const uint8_t VT_KEYCODE_O_CAL_BASE = 70;

// product settings (§ 21): product page Setup -> its settings -> PID or PID 2 (each Back to the settings)
const uint16_t VT_ID_MASK_PSET = 1006;
const uint16_t VT_ID_MASK_PID = 1007;
const uint16_t VT_ID_MASK_PIDA = 1008;			// "PID 2"
const uint16_t VT_ID_SKM_PSET = 1106;
const uint16_t VT_ID_SKM_PID = 1107;			// Back only, both PID pages
// product settings page: label k at 3410 + k
const uint16_t VT_ID_SET_TITLE = 3400;
const uint16_t VT_ID_SET_LABEL_BASE = 3410;
const uint8_t VT_SET_LINES = 9;				// labels: Name, Type, Quantity, Meter cal, Density (off / on), Density value, Minimum,
												// Min value (as RC), Base rate. § 23: lines 4-7 on the More page. Tank size moved to
												// the tank page (user 2026-12-06)
const uint8_t VT_SET_LINE_DENSITY = 5;			// its label is in the density container
const uint8_t VT_SET_LINE_MINVALUE = 7;			// in the min value container
const uint8_t VT_SET_LINE_BASERATE = 8;
const uint16_t VT_ID_SET_BASERATE_UNIT = 3447;	// the base rate input is the product page's old one (VT_ID_P_OPRATE)
// More page rate alarm (§ 28 V1); own label IDs: 3420 (after the 10 labels) is the name input
const uint16_t VT_ID_SET_ALARM_LABEL = 3448;	// "Rate alarm"
const uint16_t VT_ID_SET_BAND_LABEL = 3449;		// "Band ±"
// on / off buttons (user 2026-12-12, were Off / On input lists): the button, its text, its own fill and face
const uint16_t VT_ID_SET_ALARM = 3490;			// button On / Off
const uint16_t VT_ID_SET_ALARM_TEXT = 3491;
const uint16_t VT_ID_SET_ALARM_FILL = 3492;
const uint16_t VT_ID_SET_ALARM_FACE = 3493;
const uint16_t VT_ID_SET_BAND_CONTAINER = 3494;	// greyed with the alarm off (was hidden until 2026-12-13)
const uint16_t VT_ID_SET_BAND = 3495;			// input number, whole %, 0-60
const uint16_t VT_ID_SET_BAND_VAR = 3496;
const uint16_t VT_ID_SET_BAND_UNIT = 3497;		// "%"
// More page product enable and note tone (Rx_HandBack_vs_OffMap_Design.md § 7.3 / 7.4), in the old quantity items' 3460-3467
const uint16_t VT_ID_SET_ENABLED_LABEL = 3460;	// "Product"
const uint16_t VT_ID_SET_ENABLED = 3461;		// button Enabled / Disabled
const uint16_t VT_ID_SET_ENABLED_TEXT = 3462;
const uint16_t VT_ID_SET_ENABLED_FILL = 3463;
const uint16_t VT_ID_SET_ENABLED_FACE = 3464;
const uint16_t VT_ID_SET_TONE_LABEL = 3465;		// "Message beep" (all products; on the Setup page since 2026-12-12)
const uint16_t VT_ID_SET_TONE = 3466;			// button On / Off
const uint16_t VT_ID_SET_TONE_TEXT = 3467;
const uint16_t VT_ID_SET_TONE_FILL = 3472;
const uint16_t VT_ID_SET_TONE_FACE = 3473;
const uint8_t VT_KEYCODE_SET_DENSITYON = 88;	// the on / off buttons' key codes
const uint8_t VT_KEYCODE_SET_ALARM = 89;
const uint8_t VT_KEYCODE_SET_ENABLED = 90;
const uint8_t VT_KEYCODE_SET_TONE = 91;
const uint16_t VT_TOGGLE_WIDTH = 120;			// 8 characters ("Disabled") of the 12 x 16 font, centred
const uint16_t VT_TOGGLE_HEIGHT = 32;
const uint8_t VT_TYPE_ITEMS = 6;				// RC's control types 0-5, Fan = monitor only (Fan_Monitor_Design.md)
// setup page (Fan_Monitor_Design.md): the rate lines (Quantity, Meter cal, Base rate, Tank size) in a container hidden
// for a fan; the fan's lines (Pulses / rev, Low RPM, High RPM) in one shown in their place
const uint16_t VT_ID_SET_RATE_C = 3474;
const uint16_t VT_ID_SET_FAN_C = 3475;			// fan IDs 3474-3479 and 3483-3488 (3480-3482 are the minimum list items)
const uint16_t VT_ID_SET_FAN_PPR_LABEL = 3476;	// "Pulses / rev"
const uint16_t VT_ID_SET_FAN_LOW_LABEL = 3477;	// "Low RPM"
const uint16_t VT_ID_SET_FAN_HIGH_LABEL = 3478;	// "High RPM"
const uint16_t VT_ID_SET_FAN_PPR = 3479;		// input number, hundredths of pulses per rev (the meter cal)
const uint16_t VT_ID_SET_FAN_PPR_VAR = 3483;
const uint16_t VT_ID_SET_FAN_LOW = 3484;		// input number, rpm, 0 = off
const uint16_t VT_ID_SET_FAN_LOW_VAR = 3485;
const uint16_t VT_ID_SET_FAN_HIGH = 3486;
const uint16_t VT_ID_SET_FAN_HIGH_VAR = 3487;
const uint16_t VT_ID_SET_FAN_RPM_UNIT = 3488;	// "rpm"
const uint16_t VT_ID_SET_NAME = 3420;			// input string
const uint16_t VT_ID_SET_TYPE = 3421;			// input lists and their variables
const uint16_t VT_ID_SET_TYPE_VAR = 3422;
const uint16_t VT_ID_SET_QTY = 3423;			// RC's quantity unit
const uint16_t VT_ID_SET_QTY_VAR = 3424;
const uint16_t VT_ID_SET_DENSITYON = 3425;		// RC's density check box: button On / Off, grey for a unit that isn't mass
const uint16_t VT_ID_SET_DENSITYON_TEXT = 3426;
const uint16_t VT_ID_SET_DENSITY_CONTAINER = 3427;	// always shown; the input is disabled unless density applies
const uint16_t VT_ID_SET_DENSITY = 3428;		// input number, thousandths of quantity units per meter unit
const uint16_t VT_ID_SET_DENSITY_VAR = 3429;
const uint16_t VT_ID_SET_DENSITY_UNIT = 3430;
const uint16_t VT_ID_SET_MINMODE = 3431;
const uint16_t VT_ID_SET_MINMODE_VAR = 3432;
const uint16_t VT_ID_SET_MINVALUE_CONTAINER = 3433;	// greyed with the minimum off (was hidden until 2026-12-13)
const uint16_t VT_ID_SET_MINVALUE = 3434;		// input number, tenths of the product unit per minute or of km/h, mph
const uint16_t VT_ID_SET_MINVALUE_VAR = 3435;
const uint16_t VT_ID_SET_MINVALUE_UNIT = 3436;
const uint16_t VT_ID_SET_STATUS = 3437;			// "Units incomplete ..." when the factor can't be worked out
const uint16_t VT_ID_SET_METERCAL = 3438;		// input number, thousandths of pulses per unit (§ 21.14)
const uint16_t VT_ID_SET_METERCAL_VAR = 3439;
const uint16_t VT_ID_SET_METERCAL_UNIT = 3440;	// "/US Gal", "/ft3": the meter unit shown
const uint16_t VT_ID_SET_DENSITY_KGM3 = 3441;	// kg only: the same variable in kg/m3, whole numbers (§ 21.18 D1)
const uint16_t VT_ID_SET_DENSITY_GEN_C = 3442;	// container: the general density input (lb/ft3, t/m3)
const uint16_t VT_ID_SET_DENSITY_KGM3_C = 3443;	// container: the kg/m3 input
const uint16_t VT_ID_SET_TYPE_ITEM_BASE = 3450;		// list items (output strings)
const uint16_t VT_ID_SET_QTY_ITEM_BASE = 3800;		// 11 items (TC_QTY_SETTINGS; 3460-3467 before Units_Plan.md § 9)
const uint16_t VT_ID_SET_DENSITYON_FILL = 3470;	// the density button's fill and face
const uint16_t VT_ID_SET_DENSITYON_FACE = 3471;
const uint16_t VT_ID_SET_MINMODE_ITEM_BASE = 3480;
// PID pages: field f (ISOBUS_TC.ino TC_PID_*) label 3510 + f, input 3530 + f, variable 3550 + f, unit 3570 + f
const uint16_t VT_ID_PID_TITLE = 3500;			// "PID: <name>"
const uint16_t VT_ID_PID2_TITLE = 3501;			// "PID 2: <name>"
const uint16_t VT_ID_PID_LABEL_BASE = 3510;
const uint16_t VT_ID_PID_INPUT_BASE = 3530;
const uint16_t VT_ID_PID_VAR_BASE = 3550;
const uint16_t VT_ID_PID_UNIT_BASE = 3570;
const uint16_t VT_ID_PID_TIMED_CONTAINER = 3590;	// fields 6-8, timed combo only
const uint8_t VT_PID_FIELDS = 16;
const uint8_t VT_PID_MAIN_LAST = 8;				// fields 0-8 on the PID page (6-8 in the container), 9-15 on the advanced page

// keys (index k: object 1200 + k, label 1300 + k, key code k + 1). Fixed labels; the background colour
// shows the state (§ 19), as RC's main screen buttons
enum VT_Key : uint8_t
{
	VT_KEY_MASTER = 0,
	VT_KEY_SETUP,
	VT_KEY_RX,			// product page: Rx for the selected product
	VT_KEY_AUTO,		// product page: auto / manual for the selected product
	VT_KEY_HOME,		// every page, top key: back to the run page (§ 21.18; + / - are buttons now)
	VT_KEY_BACK,
	VT_KEY_RX_ALL,		// run page: Rx for every product (as RC's one Rx button)
	VT_KEY_AUTO_RATE,	// run page: auto / manual for every product
	VT_KEY_AUTO_SEC,	// run page: AOG's section control / manual sections
	VT_KEY_CAL,			// Setup and product settings pages: opens the calibration overview (§ 20.6, § 21.16)
	VT_KEY_CAL_RUN,		// calibration overview: "Start" / "Stop" for the selected products (green while running)
	VT_KEY_CAL_LOCK,	// calibration page: lock on / off, green when locked (RC's lock button; locking skips step 1)
	VT_KEY_CAL_SAVE,	// calibration page: save the new meter cal
	VT_KEY_PSETUP,		// product page: the product's settings (§ 21)
	VT_KEY_PID,			// product settings page: its PID page
	VT_KEY_PID2,		// product settings page: its PID 2 page
	VT_KEY_TANK,		// product page: the tank page (§ 23)
	VT_KEY_MORE,		// product settings page: density and minimum
	VT_KEY_FILL,		// tank page: tank left = tank size
	VT_KEY_RESET_QTY,	// tank page: asks, then clears the applied quantity (RC: tank form)
	VT_KEY_RESET_AREA,	// tank page: asks, then clears the applied area (RC: area reset button)
	VT_KEY_YES,			// confirm page
	VT_KEY_NO,
	VT_KEY_SECTIONS,	// Setup page: the Layout page (§ 24 U1; P5 D1, was "Boom")
	VT_KEY_OUTPUT,		// Layout page: the Output page (P5 D1; was Same, now the page's Copy button)
	VT_KEY_PRESSURE,	// Setup page: the Pressure page (VT_Pressure_Design.md § 3.6); its Save is VT_KEY_CAL_SAVE
	VT_KEY_RESET,		// PID, PID 2, More and Relays pages: asks, then that page's settings back to the defaults
	VT_KEY_RELAYS,		// Layout page (P5 D3; was Setup): the Relays page (ISOBUS_Relay_Types_Design.md); its Save is VT_KEY_CAL_SAVE
	VT_KEY_RENUMBER,	// Relays page: as RC's Renumber, from the row changed last
	VT_KEY_PRIME,		// Setup page: the Prime page (Prime_Isobus_Design.md V5); its Save is VT_KEY_CAL_SAVE
	VT_KEY_OFFSET,		// Layout page, below Relays: the Offset page (P6 D); its Save is VT_KEY_CAL_SAVE
	VT_KEY_COUNT
};

// keys whose colour shows a state (VT_ScanKeys); the others are always teal (§ 21.18)
bool VT_KeyHasState(uint8_t k)
{
	bool Result = (k == VT_KEY_MASTER || k == VT_KEY_RX || k == VT_KEY_AUTO || k == VT_KEY_RX_ALL || k == VT_KEY_AUTO_RATE
		|| k == VT_KEY_AUTO_SEC || k == VT_KEY_CAL_RUN || k == VT_KEY_CAL_LOCK);
	return Result;
}

const uint8_t VT_ROWS = 6;
const uint8_t VT_SECTIONS = 16;
const uint16_t VT_MASK_SIZE = 480;

// x of section s on the run page with `count` sections shown: the row centred (user 2026-12-06)
int16_t VT_SectionX(uint8_t count, uint8_t s)
{
	int16_t rowWidth = static_cast<int16_t>(VT_SECTION_PITCH * count - (VT_SECTION_PITCH - VT_SECTION_WIDTH));
	int16_t start = (static_cast<int16_t>(VT_MASK_SIZE) - rowWidth) / 2;
	return static_cast<int16_t>(start + VT_SECTION_PITCH * s);
}
const uint16_t VT_DESIGNATOR_HEIGHT = 80;
const uint32_t VT_SCAN_MS = 500;
const uint8_t VT_SCAN_BUDGET = 24;			// single-frame sends per scan (CAN transmit queue is 64)
const uint32_t VT_STRING_GAP_MS = 50;
const uint32_t VT_UNSENT = 0xFFFFFFFF;		// "last sent" before the first send (values are clamped below it)

std::shared_ptr<isobus::VirtualTerminalClient> ISOBUSvt;
std::vector<uint8_t> VT_Pool;		// kept: the client uploads from it, again after a VT restart
char VT_Label[8];
bool VT_WasConnected = false;
uint32_t VT_LastScan = 0;
uint32_t VT_LastStringSend = 0;

// numbers, colours and hide/show: last value sent (VT_UNSENT = send it)
uint32_t VT_SentTarget[VT_ROWS];
uint32_t VT_SentActual[VT_ROWS];
uint32_t VT_SentRowShown[VT_ROWS];
uint32_t VT_SentSectionShown[VT_SECTIONS];
uint32_t VT_SentSectionColour[VT_SECTIONS];
uint32_t VT_SentSectionX[VT_SECTIONS];		// its x on the run page (centred row); the pool starts at the 16-section x
uint32_t VT_SentSectionPX[VT_SECTIONS];		// the same on the product page
uint32_t VT_SentSpeed;
uint32_t VT_SentWidth;
uint32_t VT_SentPTarget;
uint32_t VT_SentPActual;
uint32_t VT_SentPOpRate;
uint32_t VT_SentPPWM;
uint32_t VT_SentPRateShown;			// Fan_Monitor_Design.md: the product page's rate lines
uint32_t VT_SentPSkm;					// its soft key mask (product or fan)
uint32_t VT_SentSetSkm;					// the settings page's soft key mask (product or fan)
uint32_t VT_SentPMinusEnabled;	// - / + enabled in manual only
uint32_t VT_SentPPlusEnabled;
uint32_t VT_SentPPmFace;		// - / + face colour
uint32_t VT_SentPPmText;		// - / + text colour
uint32_t VT_SentPTank;
uint32_t VT_SentPArea;
uint32_t VT_SentPBarWidth;
uint32_t VT_SentPBarColour;
uint32_t VT_SentTLeft;			// tank page
uint32_t VT_SentTSize;
uint32_t VT_SentTApplied;
uint32_t VT_SentTArea;
uint32_t VT_SentWCount;			// Sections page (§ 24)
uint32_t VT_SentWHead2Shown;
uint32_t VT_SentWTotal;
uint32_t VT_SentSUnits;			// Setup page Units list (§ 26)
uint32_t VT_SentSPUnit;			// Setup page Pressure unit list (VT_Pressure_Design.md § 3.6)
uint32_t VT_SentPrReading;		// Pressure page (§ 3.7)
uint32_t VT_SentPr[VT_PR_FIELDS];
float VT_PrEdit[VT_PR_FIELDS];	// the page's staged values: raw readings, and pressures in kPa; Save keeps them
bool VT_PrEdited = false;		// a staged value differs from the stored one
// Relays page: the staged types and sections (stored values, TC_RLY_* and 0-based), Save keeps them
uint8_t VT_RlType[TC_RELAYS];
uint8_t VT_RlSection[TC_RELAYS];
bool VT_RlEdited = false;
uint8_t VT_RlLastRow = 0;		// the row changed or tapped last: Renumber starts there (RC's current row), its hint shows
uint8_t VT_OtPage = 0;			// P5 R9: 0 = products 1-4 that follow sections, 1 = 5-6
bool VT_OtEdited = false;
uint32_t VT_SentOtSkm;
uint32_t VT_SentOtBlockShown[VT_OT_BLOCKS];
uint32_t VT_SentOtPKey[VT_OT_BLOCKS];
uint32_t VT_SentOtPOut[VT_OT_BLOCKS];
uint32_t VT_SentOtHold[VT_OT_BLOCKS];
uint32_t VT_SentOtHShown[VT_SECTIONS];
uint32_t VT_SentOtHXY[VT_SECTIONS];
uint32_t VT_SentOtCShown[VT_OT_BLOCKS * VT_SECTIONS];
uint32_t VT_SentOtCXY[VT_OT_BLOCKS * VT_SECTIONS];
uint32_t VT_SentOtCOut[VT_OT_BLOCKS * VT_SECTIONS];
uint32_t VT_SentOtCSw[VT_OT_BLOCKS * VT_SECTIONS];
uint32_t VT_SentOtCOutColour[VT_OT_BLOCKS * VT_SECTIONS];
uint32_t VT_SentOtCSwColour[VT_OT_BLOCKS * VT_SECTIONS];
uint32_t VT_OtSizedW[VT_SECTIONS];		// the width a column's objects have on the VT (VT_UNSENT after a pool load)
uint32_t VT_OtSizingW[VT_SECTIONS];		// the width being sent ...
uint8_t VT_OtSizeStep[VT_SECTIONS];		// ... and how many of its VT_OT_SIZED objects have it

uint32_t VT_SentRlType[TC_RELAYS];
uint32_t VT_SentRlSec[TC_RELAYS];
uint32_t VT_SentRlSecShown[TC_RELAYS];
uint32_t VT_SentRlInv[TC_RELAYS];
uint32_t VT_SentRlNum[TC_RELAYS];
// Prime page (Prime_Isobus_Design.md V4): the staged settings, Save keeps them; numbers as the page shows them
// Offset page (P6 D): every product's staged offset, mm, by product; the rows' last sent values
uint16_t VT_OfEdit[TCmaxRates] = { 0 };
bool VT_OfEdited = false;
uint32_t VT_SentOf[TCmaxRates];
uint32_t VT_SentOfShown[TCmaxRates];
float VT_PmEdit[VT_PM_FIELDS];	// %, km/h, s, km/h (stored units)
uint8_t VT_PmEndOnMove = 0;
uint8_t VT_PmShow = 1;
uint8_t VT_PmBypass = 0;		// § 12: prime through the bypass
bool VT_PmEdited = false;
uint32_t VT_SentPm[VT_PM_FIELDS];
uint32_t VT_SentPmEndMove;
uint32_t VT_SentPmShow;
uint32_t VT_SentPmBypass;
uint32_t VT_SentPmEndEnabled;	// the end speed greyed while end on movement is Off (user 2026-12-13)
uint32_t VT_SentPmEndColour;
uint32_t VT_SentPrimeShown;		// the Prime button (§ 4a)
uint32_t VT_SentPrimeColour;
uint32_t VT_SentPrimeLabel;		// its label's colour (§ 9: black on yellow)
uint32_t VT_SentWShown[VT_SECTIONS];
uint32_t VT_SentWWidth[VT_SECTIONS];
uint32_t VT_SentKeyColour[VT_KEY_COUNT];
uint32_t VT_SentKeyLabel[VT_KEY_COUNT];		// the label a state key's pointer shows (K3)
uint32_t VT_SentCSpeed;
uint32_t VT_SentCTarget;
uint32_t VT_SentCActual;
uint32_t VT_SentCPWM;
uint32_t VT_SentCPulses;
uint32_t VT_SentCExpected;
uint32_t VT_SentCMeasured;
uint32_t VT_SentCCal;
uint32_t VT_SentCNewCal;
uint32_t VT_SentCCalPWM;
uint32_t VT_SentCCalPWMShown;
uint32_t VT_SentORowShown[VT_ROWS];
uint32_t VT_SentOCalShown[VT_ROWS];
uint32_t VT_SentOCalColour[VT_ROWS];
uint32_t VT_SentOActual[VT_ROWS];
uint32_t VT_SentOPulses[VT_ROWS];
uint32_t VT_SentOExpected[VT_ROWS];
// product settings page (§ 21), the selected product's
const uint8_t VT_SET_SENT_TYPE = 0;
const uint8_t VT_SET_SENT_QTY = 1;
const uint8_t VT_SET_SENT_DENSITYON = 2;
const uint8_t VT_SET_SENT_DENSITY = 3;
const uint8_t VT_SET_SENT_DENSITYON_ENABLED = 4;	// unused since the density button (its face goes grey instead)
const uint8_t VT_SET_SENT_MINMODE = 5;
const uint8_t VT_SET_SENT_MINVALUE = 6;
const uint8_t VT_SET_SENT_MINVALUE_SHOWN = 7;		// since 2026-12-13: the min value input enabled (greyed, not hidden)
const uint8_t VT_SET_SENT_DENSITY_ENABLED = 8;
const uint8_t VT_SET_SENT_DENSITY_COLOUR = 9;
const uint8_t VT_SET_SENT_DENSITY_VALUE_COLOUR = 10;
const uint8_t VT_SET_SENT_METERCAL = 11;
const uint8_t VT_SET_SENT_DENSITY_KG_SHOWN = 12;		// the kg/m3 input shown (§ 21.18 D1)
const uint8_t VT_SET_SENT_DENSITY_GEN_SHOWN = 13;
const uint8_t VT_SET_SENT_DENSITY_KG_ENABLED = 14;
// 15 unused (was the tank size, now on the tank page: VT_SentTSize)
const uint8_t VT_SET_SENT_ALARM = 16;			// § 28 V1
const uint8_t VT_SET_SENT_BAND = 17;
const uint8_t VT_SET_SENT_BAND_SHOWN = 18;		// since 2026-12-13: the band input enabled (greyed, not hidden)
const uint8_t VT_SET_SENT_ENABLED = 19;			// § 7.3
const uint8_t VT_SET_SENT_TONE = 20;			// § 7.4, sent on the Setup page
const uint8_t VT_SET_SENT_RATE_SHOWN = 21;		// Fan_Monitor_Design.md
const uint8_t VT_SET_SENT_FAN_SHOWN = 22;
const uint8_t VT_SET_SENT_FAN_PPR = 23;
const uint8_t VT_SET_SENT_FAN_LOW = 24;
const uint8_t VT_SET_SENT_FAN_HIGH = 25;
const uint8_t VT_SET_SENT_MINVALUE_COLOUR = 26;	// the min value's label and unit greyed
const uint8_t VT_SET_SENT_BAND_COLOUR = 27;		// the band's label and unit greyed
const uint8_t VT_SET_SENT_COUNT = 28;
uint32_t VT_SentSet[VT_SET_SENT_COUNT];
uint32_t VT_SentPid[VT_PID_FIELDS];
uint32_t VT_SentPidTimedShown;

// pages and keys
uint16_t VT_ActiveMask = VT_ID_MASK;
uint16_t VT_CalReturnMask = VT_ID_MASK_SETUP;	// Back on the calibration overview goes here: Setup or the product settings (§ 21.16)
// the Yes / No page (§ 23 Q7): what Yes does, and where both go back to
const uint8_t VT_CONFIRM_NONE = 0;
const uint8_t VT_CONFIRM_RESET_QTY = 1;
const uint8_t VT_CONFIRM_RESET_AREA = 2;
const uint8_t VT_CONFIRM_DEFAULT_PID = 3;	// the Reset key: PID page (fields 0-8)
const uint8_t VT_CONFIRM_DEFAULT_PID2 = 4;	// PID 2 page (9-15)
const uint8_t VT_CONFIRM_DEFAULT_MORE = 5;	// More page (minimum, rate alarm)
const uint8_t VT_CONFIRM_DEFAULT_RELAYS = 6;	// Relays page: staged as RC's Reset (all Output, relay n = output n)
const uint8_t VT_CONFIRM_DEFAULT_OUTPUT = 7;	// Output page (P5 E4): the shown product's row back to the default, staged
uint8_t VT_ConfirmAction = VT_CONFIRM_NONE;
uint16_t VT_ConfirmReturnMask = VT_ID_MASK_TANK;
uint8_t VT_Selected = 0;				// selected product (row)
uint32_t VT_MessageUntil = 0;			// message shown until (millis), 0 = none
char VT_MessageText[VT_MESSAGE_LENGTH + 1] = "";
uint32_t VT_SentMessageShown;			// the message bar shown / hidden
uint32_t VT_SentAlarmShown;				// the red alarm bar over it (§ 28 V2)
uint32_t VT_SentActualColour[VT_ROWS];	// run page actual: red in alarm (§ 28 V5)
bool VT_SoundOn = false;				// § 28 V4: the alarm tone was started and not stopped
uint32_t VT_SoundSentAt = 0;
bool VT_AlarmFlash = false;				// the alarm bar's text: true "Rate low (N)", false "<n>. <name>"
uint32_t VT_AlarmFlipAt = 0;			// when the text swaps next
const uint32_t VT_ALARM_FLASH_MS = 450;	// RC's FlashTimer is 500: a little less, so every 500 ms scan swaps it
uint8_t VT_SoundCount = 0;				// unsilenced alarms when last sent: more = a new alarm, start it again
int8_t VT_HeldDir = 0;					// + / - held: 1 / -1, 0 = none
uint32_t VT_HeldSince = 0;
uint32_t VT_HeldLastEvent = 0;			// last pressed / still-held event: a lost release times out
uint32_t VT_HeldLastStep = 0;
uint8_t VT_HeldStep = 0;				// RC's RateStep: grows 1 every 2 s held, up to 10
const uint32_t VT_HOLD_TICK_MS = 250;	// RC's AdjustDelay
const uint32_t VT_HOLD_STEP_MS = 2000;	// RC's StepDelay
const uint8_t VT_HOLD_MAX_STEP = 10;
const int16_t VT_MOTOR_STEP = 10;		// RC's ManualMotorStepSize
const int16_t VT_VALVE_RAMP = 15;		// RC's ValveRampPerTick
const uint32_t VT_HOLD_TIMEOUT_MS = 1500;
const uint32_t VT_MESSAGE_MS = 4000;
const uint32_t VT_NO_TC_AFTER_MS = 10000;	// the No TC warning waits until the TC has been down this long (§ 21.15 F5)
const char* const VT_NO_TC_TEXT = "No TC: AOG rates and sections stopped";
const char* const VT_NO_TC_MANUAL_TEXT = "No TC: manual, not recorded";	// V3: manual sections keep applying
bool VT_HeldAuto = false;				// + / - held in auto: the base rate steps (V4), saved on release
uint8_t VT_HeldProduct = 0;				// the product whose base rate is held
const uint32_t VT_NO_TC_RATE_AFTER_MS = 3000;	// "No TC rate" waits this long, so the 158 handshake doesn't flash it
isobus::EventCallbackHandle VT_KeyListener;
isobus::EventCallbackHandle VT_NumberListener;
isobus::EventCallbackHandle VT_ButtonListener;
isobus::EventCallbackHandle VT_StringListener;

// text: the scan sets Want, VT_SendOneString sends the first that differs from Sent
const uint8_t VT_MAX_TEXT = 60;
struct VT_StringSlot
{
	uint16_t ID;
	uint8_t Length;					// the output string's fixed length; text is padded with spaces
	char Want[VT_MAX_TEXT + 1];
	char Sent[VT_MAX_TEXT + 1];
	bool SentValid;
	bool Centred;					// centre-justified string: pad on both sides, not only after
};

enum VT_Slot : uint8_t
{
	VT_SLOT_DESIGNATOR = 0,
	VT_SLOT_UNIT_BASE,							// + r
	VT_SLOT_STATE_BASE = VT_SLOT_UNIT_BASE + VT_ROWS,	// + r
	VT_SLOT_MESSAGE = VT_SLOT_STATE_BASE + VT_ROWS,
	VT_SLOT_P_TITLE,
	VT_SLOT_P_TARGET_UNIT,
	VT_SLOT_P_ACTUAL_UNIT,
	VT_SLOT_S_MODULE,
	VT_SLOT_S_DESCRIPTION,
	VT_SLOT_C_TITLE,
	VT_SLOT_C_TYPE,
	VT_SLOT_C_STEP,
	VT_SLOT_C_RATE_UNIT,
	VT_SLOT_C_TARGET_UNIT,
	VT_SLOT_C_ACTUAL_UNIT,
	VT_SLOT_C_EXPECTED_UNIT,
	VT_SLOT_C_MEASURED_UNIT,
	VT_SLOT_KEY_CAL_RUN,
	VT_SLOT_KEY_CAL_RUN_BLACK,					// its black label (K3)
	VT_SLOT_O_STEP_BASE,						// + r
	VT_SLOT_ROW_NAME_BASE = VT_SLOT_O_STEP_BASE + VT_ROWS,	// + r: run page names (§ 21 V5)
	VT_SLOT_O_NAME_BASE = VT_SLOT_ROW_NAME_BASE + VT_ROWS,	// + r: calibration overview names
	VT_SLOT_SET_TITLE = VT_SLOT_O_NAME_BASE + VT_ROWS,
	VT_SLOT_SET_NAME,							// the name input's value
	VT_SLOT_SET_MINVALUE_UNIT,
	VT_SLOT_SET_DENSITY_UNIT,
	VT_SLOT_SET_STATUS,
	VT_SLOT_PID_TITLE,
	VT_SLOT_PID2_TITLE,
	VT_SLOT_P_TANK_LABEL,						// § 23
	VT_SLOT_P_TANK_UNIT,
	VT_SLOT_P_AREA_LABEL,
	VT_SLOT_T_TITLE,
	VT_SLOT_T_UNIT_BASE,						// + 0-2: In tank, Tank size, Applied
	VT_SLOT_SET_BASERATE_UNIT = VT_SLOT_T_UNIT_BASE + 3,
	VT_SLOT_SET_METERCAL_UNIT,					// "/US Gal", "/ft3"
	VT_SLOT_M_TITLE,
	VT_SLOT_ALARM,				// § 28 V2: the alarm bar's text
	VT_SLOT_Q_LINE1,
	VT_SLOT_Q_LINE2,
	// unit texts that follow the units (§ 26 V5)
	VT_SLOT_SPEED_UNIT,			// run page footer
	VT_SLOT_WIDTH_UNIT,
	VT_SLOT_P_AREA_UNIT,
	VT_SLOT_T_AREA_UNIT,
	VT_SLOT_C_SPEED_UNIT,		// calibration test speed
	VT_SLOT_W_HEAD_BASE,		// + 0-1: Sections page "Width, cm" / "Width, in"
	VT_SLOT_W_TOTAL_UNIT = VT_SLOT_W_HEAD_BASE + 2,
	VT_SLOT_S_UNITS_INUSE,
	VT_SLOT_P_BAR_PCT,			// product page tank level "62%", centred over the bar
	VT_SLOT_PRESSURE,			// VT_Pressure_Design.md: run page "250 kPa"
	VT_SLOT_PR_UNIT,			// Pressure page: the unit beside the pressure inputs
	VT_SLOT_PR_NOW,				// Pressure page: the live pressure
	VT_SLOT_RL_NOTE,			// Relays page: outputs used with no Output relay
	VT_SLOT_RL_INV_BASE,		// Relays page (P5 F3): + i, the Invert button's "On" / "Off"
	VT_SLOT_RL_HINT_BASE = VT_SLOT_RL_INV_BASE + TC_RELAYS,	// + 0-1: the hint's lines (P5 F7)
	VT_SLOT_SET_DENSITYON = VT_SLOT_RL_HINT_BASE + 2,		// the on / off buttons' text (user 2026-12-12)
	VT_SLOT_SET_ALARM,
	VT_SLOT_SET_ENABLED,
	VT_SLOT_SET_TONE,
	VT_SLOT_PM_ENDMOVE,			// Prime page: the on / off buttons' text (Prime_Isobus_Design.md V4)
	VT_SLOT_PM_SHOW,
	VT_SLOT_PM_BYPASS,			// Prime page: Sections / Bypass (§ 12)
	VT_SLOT_PM_SPEED_UNIT,		// Prime page: km/h / mph
	VT_SLOT_PM_END_UNIT,
	VT_SLOT_OT_NAME_BASE,		// Output page (P5 R6): + b, block b's product name
	VT_SLOT_OT_HOLD_BASE = VT_SLOT_OT_NAME_BASE + VT_OT_BLOCKS,	// + b, "On" / "Off"
	VT_SLOT_OT_NOTE = VT_SLOT_OT_HOLD_BASE + VT_OT_BLOCKS,
	VT_SLOT_OF_HEAD,			// Offset page (P6 D): the unit in the heading
	VT_SLOT_OF_NAME_BASE,		// + k, row k's product name
	VT_SLOT_OF_LAST = VT_SLOT_OF_NAME_BASE + TCmaxRates - 1,
	VT_SLOT_COUNT
};

VT_StringSlot VT_Str[VT_SLOT_COUNT];

// ---- pool writer ----

struct VT_Child
{
	uint16_t ID;
	int16_t X;
	int16_t Y;
};

// The object writers are members, not free functions: the Arduino IDE puts prototypes of free
// functions at the top of the sketch, before these types exist.
class VT_Writer
{
public:
	explicit VT_Writer(std::vector<uint8_t>& out) : bytes(out) {}

	void u8(uint8_t value) { bytes.push_back(value); }

	void u16(uint16_t value)
	{
		bytes.push_back(value & 0xFF);
		bytes.push_back(value >> 8);
	}

	void u32(uint32_t value)
	{
		for (uint8_t i = 0; i < 4; i++) bytes.push_back((value >> (8 * i)) & 0xFF);
	}

	void f32(float value)
	{
		uint32_t raw;
		memcpy(&raw, &value, 4);	// IEEE 754, little endian like the pool
		u32(raw);
	}

	void header(uint16_t id, uint8_t type)
	{
		u16(id);
		u8(type);
	}

	void children(const VT_Child* list, uint8_t count)
	{
		for (uint8_t i = 0; i < count; i++)
		{
			u16(list[i].ID);
			u16(static_cast<uint16_t>(list[i].X));
			u16(static_cast<uint16_t>(list[i].Y));
		}
	}

	void WorkingSet(const VT_Child* list, uint8_t count)
	{
		header(VT_ID_WORKING_SET, VT_TYPE_WORKING_SET);
		u8(VT_SILVER);		// background
		u8(1);				// selectable
		u16(VT_ID_MASK);	// active mask
		u8(count);
		u8(0);				// macros
		u8(0);				// languages
		children(list, count);
	}

	void DataMask(uint16_t id, uint16_t softKeyMask, const VT_Child* list, uint8_t count)
	{
		header(id, VT_TYPE_DATA_MASK);
		u8(VT_SILVER);
		u16(softKeyMask);
		u8(count);
		u8(0);				// macros
		children(list, count);
	}

	// soft key mask: key object IDs only, no positions
	void SoftKeyMask(uint16_t id, const uint16_t* keys, uint8_t count)
	{
		header(id, VT_TYPE_SOFT_KEY_MASK);
		u8(VT_SILVER);
		u8(count);
		u8(0);				// macros
		for (uint8_t i = 0; i < count; i++) u16(keys[i]);
	}

	// object pointer: shows the object it points to; Change Numeric Value switches it (K3)
	void ObjectPointer(uint16_t id, uint16_t value)
	{
		header(id, VT_TYPE_OBJECT_POINTER);
		u16(value);
	}

	// key with one child filling it (a label, or a pointer to one); background teal (§ 21.18; the scan colours
	// a state key)
	void Key(uint16_t id, uint8_t keyCode, uint16_t label, uint8_t background = VT_SILVER)
	{
		header(id, VT_TYPE_KEY);
		u8(background);
		u8(keyCode);
		u8(1);				// children
		u8(0);				// macros
		u16(label);
		u16(0);
		u16(0);
	}

	// button with one child and no VT border (§ 21.13): its look is our own rectangle the button's size, drawn first
	// (teal face + edge § 21.17, or a 1 px outline); frame NULL_OBJECT_ID = none (the child draws its own)
	void Button(uint16_t id, uint16_t width, uint16_t height, uint8_t keyCode, uint16_t child, int16_t x, int16_t y, uint16_t frame = isobus::NULL_OBJECT_ID, uint8_t background = VT_SILVER)
	{
		bool framed = (frame != isobus::NULL_OBJECT_ID);
		header(id, VT_TYPE_BUTTON);
		u16(width);
		u16(height);
		u8(background);		// background (teal under a teal face, § 21.17)
		u8(VT_GREY);		// border colour (not drawn: no border)
		u8(keyCode);
		u8(0x20);			// options: momentary, no border (bit 5: the face is the whole button), filled face
		u8(framed ? 2 : 1);	// children
		u8(0);				// macros
		if (framed)
		{
			u16(frame);
			u16(0);
			u16(0);
		}
		u16(child);
		u16(static_cast<uint16_t>(x));
		u16(static_cast<uint16_t>(y));
	}

	// input number: the VT's own keypad; Change Numeric Value comes back for this object
	void InputNumber(uint16_t id, uint16_t width, uint16_t height, uint16_t font, uint16_t variable, uint32_t minimum, uint32_t maximum, float scale, uint8_t decimals, uint8_t justification = VT_RIGHT_MIDDLE)
	{
		header(id, VT_TYPE_INPUT_NUMBER);
		u16(width);
		u16(height);
		u8(VT_INPUT_FILL);	// background: shows it is an input
		u16(font);
		u8(0);				// options: opaque
		u16(variable);
		u32(0);				// value (the variable's is used)
		u32(minimum);
		u32(maximum);
		u32(0);				// offset
		f32(scale);
		u8(decimals);
		u8(0);				// fixed format
		u8(justification);
		u8(0x01);			// options 2: enabled
		u8(0);				// macros
	}

	// input string: the VT's own keyboard; Change String Value comes back for this object (§ 21)
	void InputString(uint16_t id, uint16_t width, uint16_t height, uint16_t font, uint8_t length)
	{
		header(id, VT_TYPE_INPUT_STRING);
		u16(width);
		u16(height);
		u8(VT_INPUT_FILL);	// background: shows it is an input
		u16(font);
		u16(isobus::NULL_OBJECT_ID);	// input attributes: any character
		u8(0);				// options: opaque, no wrap
		u16(isobus::NULL_OBJECT_ID);	// no string variable
		u8(VT_LEFT_MIDDLE);
		u8(length);
		for (uint8_t i = 0; i < length; i++) u8(' ');
		u8(1);				// enabled
		u8(0);				// macros
	}

	// input list: the selected item's index comes back as Change Numeric Value (§ 21)
	void InputList(uint16_t id, uint16_t width, uint16_t height, uint16_t variable, uint16_t firstItem, uint8_t count)
	{
		header(id, VT_TYPE_INPUT_LIST);
		u16(width);
		u16(height);
		u16(variable);
		u8(0);				// value (the variable's is used)
		u8(count);
		u8(0x01);			// options: enabled
		u8(0);				// macros
		for (uint8_t i = 0; i < count; i++) u16(firstItem + i);
	}

	void Container(uint16_t id, uint16_t width, uint16_t height, const VT_Child* list, uint8_t count, bool hidden = false)
	{
		header(id, VT_TYPE_CONTAINER);
		u16(width);
		u16(height);
		u8(hidden ? 1 : 0);	// VT_Scan shows / hides what is used
		u8(count);
		u8(0);				// macros
		children(list, count);
	}

	// field = an input list's item: an opaque box in fieldColour (the input colour). Read-only values are transparent
	// like labels and get a 1 px frame rectangle in the mask instead (§ 21.17)
	void OutputString(uint16_t id, uint16_t width, uint16_t height, uint16_t font, uint8_t length, const char* text, uint8_t justification = VT_LEFT_MIDDLE, bool field = false, uint8_t fieldColour = VT_WHITE)
	{
		header(id, VT_TYPE_OUTPUT_STRING);
		u16(width);
		u16(height);
		u8(field ? fieldColour : VT_SILVER);	// background (not drawn when transparent)
		u16(font);
		u8(field ? 0 : VT_TRANSPARENT);
		u16(isobus::NULL_OBJECT_ID);	// no string variable
		u8(justification);
		u16(length);
		size_t textLength = strlen(text);
		for (uint8_t i = 0; i < length; i++) u8(i < textLength ? text[i] : ' ');	// exactly `length` bytes
		u8(0);				// macros
	}

	// default one decimal: the variable holds tenths. Shown = (variable + offset) x scale. Always transparent; a
	// read-only value's frame is a rectangle in the mask (§ 21.17)
	void OutputNumber(uint16_t id, uint16_t width, uint16_t height, uint16_t font, uint16_t variable, int32_t offset = 0, float scale = 0.1f, uint8_t decimals = 1, uint8_t justification = VT_RIGHT_MIDDLE)
	{
		header(id, VT_TYPE_OUTPUT_NUMBER);
		u16(width);
		u16(height);
		u8(VT_SILVER);		// background (not drawn: transparent)
		u16(font);
		u8(VT_TRANSPARENT);
		u16(variable);
		u32(0);				// value (the variable's is used)
		u32(static_cast<uint32_t>(offset));
		f32(scale);
		u8(decimals);
		u8(0);				// fixed format
		u8(justification);
		u8(0);				// macros
	}

	void NumberVariable(uint16_t id)
	{
		header(id, VT_TYPE_NUMBER_VARIABLE);
		u32(0);
	}

	// suppress: sides not drawn (bit 0 top, 1 right, 2 bottom, 3 left)
	void Rectangle(uint16_t id, uint16_t width, uint16_t height, uint16_t line, uint16_t fill, uint8_t suppress = 0)
	{
		header(id, VT_TYPE_OUTPUT_RECTANGLE);
		u16(line);
		u16(width);
		u16(height);
		u8(suppress);
		u16(fill);
		u8(0);				// macros
	}

	void FontAttributes(uint16_t id, uint8_t size, uint8_t colour = VT_BLACK)
	{
		header(id, VT_TYPE_FONT_ATTRIBUTES);
		u8(colour);
		u8(size);
		u8(0);				// ISO 8859-1
		u8(0);				// style
		u8(0);				// macros
	}

	void LineAttributes(uint16_t id, uint8_t colour, uint8_t width)
	{
		header(id, VT_TYPE_LINE_ATTRIBUTES);
		u8(colour);
		u8(width);
		u16(0xFFFF);		// solid
		u8(0);				// macros
	}

	void FillAttributes(uint16_t id, uint8_t colour)
	{
		header(id, VT_TYPE_FILL_ATTRIBUTES);
		u8(2);				// fill with the fill colour
		u8(colour);
		u16(isobus::NULL_OBJECT_ID);	// no pattern
		u8(0);				// macros
	}

private:
	std::vector<uint8_t>& bytes;
};

uint16_t VT_RowID(uint8_t r, uint8_t offset)
{
	return VT_ID_ROW_BASE + 10 * r + offset;
}

uint32_t VT_CRC32(const std::vector<uint8_t>& data)
{
	uint32_t crc = 0xFFFFFFFF;
	for (uint8_t b : data)
	{
		crc ^= b;
		for (uint8_t k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320 & (0 - (crc & 1)));
	}
	return ~crc;
}

// the type list = RC's control types 0-5 (Fan back, monitor only: Fan_Monitor_Design.md)
uint8_t VT_TypeFromIndex(uint32_t Index)
{
	uint8_t Result = StandardValve_ct;
	if (Index <= TimedCombo_ct) Result = static_cast<uint8_t>(Index);
	return Result;
}

uint8_t VT_IndexFromType(uint8_t Type)
{
	uint8_t Result = 0;
	if (Type <= TimedCombo_ct) Result = Type;
	return Result;
}

// product settings (§ 21): a product's settings (from its product page's Setup key), PID and PID 2. The pages
// show the selected product (VT_Selected); the scan fills in its values. Appends to VT_Pool (its own writer: a
// free function can't take a VT_Writer, the generated prototypes come before the class).
FLASHMEM void VT_BuildProductSettings()
{
	VT_Writer w(VT_Pool);
	uint8_t n = 0;

	// product settings, as RC's: label at x 5, value at x 200, a line every 44 from y 56; the density value and
	// min value in containers (label + input + unit) hidden when they don't apply
	const char* SetLabel[VT_SET_LINES] = { "Name", "Type", "Quantity", "Meter cal", "Density", "Density value", "Minimum", "Min value",
		"Base rate" };
	// § 23 V6: Product (enabled, first: Rx_HandBack_vs_OffMap_Design.md § 7.3, user 2026-12-04), Name, Type, Quantity,
	// Meter cal, Base rate, Tank size; density and minimum on the More page (V7)
	// From Quantity down (y 186) the rate lines are in a container hidden for a fan, the fan's lines in one in their
	// place (Fan_Monitor_Design.md)
	VT_Child set[1 + 3 + 6 + 2 + 2];
	n = 0;
	set[n++] = { VT_ID_SET_TITLE, 0, 8 };
	set[n++] = { VT_ID_SET_ENABLED_LABEL, 5, 60 };
	for (uint8_t i = 0; i < 2; i++) set[n++] = { static_cast<uint16_t>(VT_ID_SET_LABEL_BASE + i), 5, static_cast<int16_t>(104 + 44 * i) };
	// each input after its frame (drawn first), 2 px up and left (§ 21.12)
	set[n++] = { VT_ID_SET_ENABLED, 200, 54 - VT_FRAME };	// on / off button (user 2026-12-12)
	set[n++] = { VT_ID_FRAME_NAME, 200 - VT_FRAME, 98 - VT_FRAME };
	set[n++] = { VT_ID_SET_NAME, 200, 98 };
	set[n++] = { VT_ID_FRAME_LIST, 200 - VT_FRAME, 142 - VT_FRAME };
	set[n++] = { VT_ID_SET_TYPE, 200, 142 };
	set[n++] = { VT_ID_SET_RATE_C, 0, 186 - VT_FRAME };
	set[n++] = { VT_ID_SET_FAN_C, 0, 186 - VT_FRAME };
	set[n++] = { VT_ID_SET_STATUS, 5, 410 };
	set[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_PSET, VT_ID_SKM_PSET, set, n);
	w.OutputString(VT_ID_SET_BASERATE_UNIT, 120, 20, VT_ID_FONT_NORMAL, 10, "");
	// the rate lines, relative to y 186 - VT_FRAME: Quantity, Meter cal, Base rate (tank size: the tank page)
	const VT_Child rateLines[] = {
		{ static_cast<uint16_t>(VT_ID_SET_LABEL_BASE + 2), 5, 6 + VT_FRAME },
		{ static_cast<uint16_t>(VT_ID_SET_LABEL_BASE + 3), 5, 50 + VT_FRAME },
		{ static_cast<uint16_t>(VT_ID_SET_LABEL_BASE + VT_SET_LINE_BASERATE), 5, 94 + VT_FRAME },
		{ VT_ID_FRAME_LIST, 200 - VT_FRAME, 0 },
		{ VT_ID_SET_QTY, 200, VT_FRAME },
		{ VT_ID_FRAME_28, 200 - VT_FRAME, 44 },	// meter cal under the quantity (§ 21.14)
		{ VT_ID_SET_METERCAL, 200, 44 + VT_FRAME },
		{ VT_ID_SET_METERCAL_UNIT, 320, 50 + VT_FRAME },
		{ VT_ID_FRAME_24, 200 - VT_FRAME, 90 },	// base rate: the product page's old input (same variable)
		{ VT_ID_P_OPRATE, 200, 90 + VT_FRAME },
		{ VT_ID_SET_BASERATE_UNIT, 320, 94 + VT_FRAME } };
	w.Container(VT_ID_SET_RATE_C, VT_MASK_SIZE, 116 + 2 * VT_FRAME, rateLines, 11);
	// a fan's lines (Fan_Monitor_Design.md): pulses per rev (the meter cal), the alarm limits
	const VT_Child fanLines[] = {
		{ VT_ID_SET_FAN_PPR_LABEL, 5, 6 + VT_FRAME },
		{ VT_ID_SET_FAN_LOW_LABEL, 5, 50 + VT_FRAME },
		{ VT_ID_SET_FAN_HIGH_LABEL, 5, 94 + VT_FRAME },
		{ VT_ID_FRAME_28, 200 - VT_FRAME, 0 },
		{ VT_ID_SET_FAN_PPR, 200, VT_FRAME },
		{ VT_ID_FRAME_28, 200 - VT_FRAME, 44 },
		{ VT_ID_SET_FAN_LOW, 200, 44 + VT_FRAME },
		{ VT_ID_SET_FAN_RPM_UNIT, 320, 50 + VT_FRAME },
		{ VT_ID_FRAME_28, 200 - VT_FRAME, 88 },
		{ VT_ID_SET_FAN_HIGH, 200, 88 + VT_FRAME },
		{ VT_ID_SET_FAN_RPM_UNIT, 320, 94 + VT_FRAME } };
	w.Container(VT_ID_SET_FAN_C, VT_MASK_SIZE, 116 + 2 * VT_FRAME, fanLines, 11, true);	// hidden until the scan shows it
	w.OutputString(VT_ID_SET_FAN_PPR_LABEL, 180, 20, VT_ID_FONT_NORMAL, 12, "Pulses / rev");
	w.OutputString(VT_ID_SET_FAN_LOW_LABEL, 180, 20, VT_ID_FONT_NORMAL, 7, "Low RPM");
	w.OutputString(VT_ID_SET_FAN_HIGH_LABEL, 180, 20, VT_ID_FONT_NORMAL, 8, "High RPM");
	w.InputNumber(VT_ID_SET_FAN_PPR, 110, 28, VT_ID_FONT_NORMAL, VT_ID_SET_FAN_PPR_VAR, 1, 1000000UL, 0.01f, 2);	// 0.01 - 10,000
	w.NumberVariable(VT_ID_SET_FAN_PPR_VAR);
	w.InputNumber(VT_ID_SET_FAN_LOW, 110, 28, VT_ID_FONT_NORMAL, VT_ID_SET_FAN_LOW_VAR, 0, TC_MaxFanRPM, 1.0f, 0);	// 0 = off
	w.NumberVariable(VT_ID_SET_FAN_LOW_VAR);
	w.InputNumber(VT_ID_SET_FAN_HIGH, 110, 28, VT_ID_FONT_NORMAL, VT_ID_SET_FAN_HIGH_VAR, 0, TC_MaxFanRPM, 1.0f, 0);
	w.NumberVariable(VT_ID_SET_FAN_HIGH_VAR);
	w.OutputString(VT_ID_SET_FAN_RPM_UNIT, 96, 20, VT_ID_FONT_NORMAL, 3, "rpm");

	// § 23 V7: the More page, density and minimum (same objects as before), a line every 44 from y 54, then the rate
	// alarm (Message beep, for all products, moved to the Setup page 2026-12-12)
	VT_Child more[1 + 2 + 6 + 4 + 2];
	n = 0;
	more[n++] = { VT_ID_M_TITLE, 0, 8 };
	more[n++] = { static_cast<uint16_t>(VT_ID_SET_LABEL_BASE + VT_SET_LINE_DENSITY - 1), 5, 60 };
	more[n++] = { static_cast<uint16_t>(VT_ID_SET_LABEL_BASE + VT_SET_LINE_MINVALUE - 1), 5, 148 };
	more[n++] = { VT_ID_SET_DENSITYON, 200, 54 - VT_FRAME };	// on / off button (user 2026-12-12)
	more[n++] = { VT_ID_SET_DENSITY_CONTAINER, 0, 98 - VT_FRAME };
	more[n++] = { VT_ID_FRAME_LIST, 200 - VT_FRAME, 142 - VT_FRAME };
	more[n++] = { VT_ID_SET_MINMODE, 200, 142 };
	more[n++] = { VT_ID_SET_MINVALUE_CONTAINER, 0, 186 - VT_FRAME };
	// § 28 V1: rate alarm Off / On, its band hidden while Off (as the min value)
	more[n++] = { VT_ID_SET_ALARM_LABEL, 5, 236 };
	more[n++] = { VT_ID_SET_ALARM, 200, 230 - VT_FRAME };
	more[n++] = { VT_ID_SET_BAND_CONTAINER, 0, 274 - VT_FRAME };
	more[n++] = { VT_ID_SET_STATUS, 5, 410 };
	more[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_MORE, VT_ID_SKM_MORE, more, n);
	w.OutputString(VT_ID_M_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, TC_NameLength + 13, "", VT_CENTRE_MIDDLE);	// "<name>: More" (30 characters fit)
	w.OutputString(VT_ID_SET_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, TC_NameLength, "", VT_CENTRE_MIDDLE);
	for (uint8_t k = 0; k < VT_SET_LINES; k++)
	{
		// the two density labels have their own fonts, greyed with their disabled inputs (§ 21.10)
		uint16_t font = VT_ID_FONT_NORMAL;
		if (k == VT_SET_LINE_DENSITY - 1) font = VT_ID_FONT_DENSITY;
		else if (k == VT_SET_LINE_DENSITY) font = VT_ID_FONT_DENSITY_VALUE;
		else if (k == VT_SET_LINE_MINVALUE) font = VT_ID_FONT_MINVALUE;	// greyed with the minimum Off
		w.OutputString(VT_ID_SET_LABEL_BASE + k, 180, 20, font, strlen(SetLabel[k]), SetLabel[k]);
	}
	w.InputString(VT_ID_SET_NAME, 160, 28, VT_ID_FONT_NORMAL, TC_NameLength);

	// RC's, as TC_ControlTypeName; Fan = monitor only (Fan_Monitor_Design.md)
	const char* TypeItems[VT_TYPE_ITEMS] = { "Standard valve", "Combo Close", "Motor", "Motor/Weight", "Fan", "Combo Timed" };
	// RC's units in UnitTable order (the index is the setting), then Auto of each type (Units_Plan.md § 9)
	const char* QtyItems[TC_QTY_SETTINGS] = { "Imp. gallons", "US gallons", "Litres", "Lbs", "kg", "Tonnes", "Seeds", "kSeeds",
		"Auto (volume)", "Auto (mass)", "Auto (seeds)" };
	const char* MinItems[TC_MIN_MODES] = { "Off", "Fixed flow", "By speed" };
	w.InputList(VT_ID_SET_TYPE, 200, 28, VT_ID_SET_TYPE_VAR, VT_ID_SET_TYPE_ITEM_BASE, VT_TYPE_ITEMS);
	w.NumberVariable(VT_ID_SET_TYPE_VAR);
	// list items as fields in the input colour: the list shows as an input box (§ 21.11, 21.12)
	for (uint8_t i = 0; i < VT_TYPE_ITEMS; i++) w.OutputString(VT_ID_SET_TYPE_ITEM_BASE + i, 200, 24, VT_ID_FONT_NORMAL, strlen(TypeItems[i]), TypeItems[i], VT_LEFT_MIDDLE, true, VT_INPUT_FILL);
	w.InputList(VT_ID_SET_QTY, 200, 28, VT_ID_SET_QTY_VAR, VT_ID_SET_QTY_ITEM_BASE, TC_QTY_SETTINGS);
	w.NumberVariable(VT_ID_SET_QTY_VAR);
	for (uint8_t i = 0; i < TC_QTY_SETTINGS; i++) w.OutputString(VT_ID_SET_QTY_ITEM_BASE + i, 200, 24, VT_ID_FONT_NORMAL, strlen(QtyItems[i]), QtyItems[i], VT_LEFT_MIDDLE, true, VT_INPUT_FILL);
	w.InputList(VT_ID_SET_MINMODE, 200, 28, VT_ID_SET_MINMODE_VAR, VT_ID_SET_MINMODE_ITEM_BASE, TC_MIN_MODES);
	w.NumberVariable(VT_ID_SET_MINMODE_VAR);
	for (uint8_t i = 0; i < TC_MIN_MODES; i++) w.OutputString(VT_ID_SET_MINMODE_ITEM_BASE + i, 200, 24, VT_ID_FONT_NORMAL, strlen(MinItems[i]), MinItems[i], VT_LEFT_MIDDLE, true, VT_INPUT_FILL);

	// meter cal, pulses per unit, RC's range (TC_SetMeterCalVT)
	w.InputNumber(VT_ID_SET_METERCAL, 110, 28, VT_ID_FONT_NORMAL, VT_ID_SET_METERCAL_VAR, 1, 16700000UL, 0.001f, 3);
	w.NumberVariable(VT_ID_SET_METERCAL_VAR);
	w.OutputString(VT_ID_SET_METERCAL_UNIT, 96, 20, VT_ID_FONT_NORMAL, 8, "");		// "/US Gal", "/ft3": per the meter unit shown

	// containers 2 px higher than the line, so the input's frame fits inside them
	const VT_Child density[] = {
		{ static_cast<uint16_t>(VT_ID_SET_LABEL_BASE + VT_SET_LINE_DENSITY), 5, 6 + VT_FRAME },
		{ VT_ID_FRAME_28, 200 - VT_FRAME, 0 },
		{ VT_ID_SET_DENSITY_GEN_C, 200, VT_FRAME },
		{ VT_ID_SET_DENSITY_KGM3_C, 200, VT_FRAME },
		{ VT_ID_SET_DENSITY_UNIT, 320, 6 + VT_FRAME } };
	w.Container(VT_ID_SET_DENSITY_CONTAINER, VT_MASK_SIZE, 28 + 2 * VT_FRAME, density, 5);
	// two inputs on the same variable (thousandths of quantity units per meter unit), one shown at a time
	// (VT_ScanSettings): lb/ft3 and t/m3 with 3 decimals, and for kg the same number as whole kg/m3 (§ 21.18 D1:
	// kg per litre x 1000 = kg/m3). The stored density and the meter cal (per litre) don't change.
	const VT_Child densityGen[] = { { VT_ID_SET_DENSITY, 0, 0 } };
	w.Container(VT_ID_SET_DENSITY_GEN_C, 110, 28, densityGen, 1);
	const VT_Child densityKg[] = { { VT_ID_SET_DENSITY_KGM3, 0, 0 } };
	w.Container(VT_ID_SET_DENSITY_KGM3_C, 110, 28, densityKg, 1, true);	// hidden until the scan shows it
	w.InputNumber(VT_ID_SET_DENSITY, 110, 28, VT_ID_FONT_NORMAL, VT_ID_SET_DENSITY_VAR, 1, 10000000UL, 0.001f, 3);	// 0.001 - 10,000 (TC_MaxDensity)
	w.InputNumber(VT_ID_SET_DENSITY_KGM3, 110, 28, VT_ID_FONT_NORMAL, VT_ID_SET_DENSITY_VAR, 1, 10000000UL, 1.0f, 0);	// 1 - 10,000,000 kg/m3
	w.NumberVariable(VT_ID_SET_DENSITY_VAR);
	w.OutputString(VT_ID_SET_DENSITY_UNIT, 96, 20, VT_ID_FONT_NORMAL, 8, "");		// "lb/unit": quantity units per meter unit
	const VT_Child minValue[] = {
		{ static_cast<uint16_t>(VT_ID_SET_LABEL_BASE + VT_SET_LINE_MINVALUE), 5, 6 + VT_FRAME },
		{ VT_ID_FRAME_28, 200 - VT_FRAME, 0 },
		{ VT_ID_SET_MINVALUE, 200, VT_FRAME },
		{ VT_ID_SET_MINVALUE_UNIT, 320, 6 + VT_FRAME } };
	w.Container(VT_ID_SET_MINVALUE_CONTAINER, VT_MASK_SIZE, 28 + 2 * VT_FRAME, minValue, 4);
	w.InputNumber(VT_ID_SET_MINVALUE, 110, 28, VT_ID_FONT_NORMAL, VT_ID_SET_MINVALUE_VAR, 0, 1000000UL, 0.1f, 1);	// 0 - 100,000 (TC_MaxMinValue)
	w.NumberVariable(VT_ID_SET_MINVALUE_VAR);
	w.OutputString(VT_ID_SET_MINVALUE_UNIT, 132, 20, VT_ID_FONT_MINVALUE, 11, "");		// "Imp Gal/min" or km/h

	// § 28 V1: rate alarm. "±" is 0xB1 in the VT's ISO 8859-1 font
	w.OutputString(VT_ID_SET_ALARM_LABEL, 180, 20, VT_ID_FONT_NORMAL, 10, "Rate alarm");
	w.OutputString(VT_ID_SET_BAND_LABEL, 180, 20, VT_ID_FONT_BAND, 6, "Band \xB1");	// greyed with the alarm Off
	const VT_Child band[] = {
		{ VT_ID_SET_BAND_LABEL, 5, 6 + VT_FRAME },
		{ VT_ID_FRAME_28, 200 - VT_FRAME, 0 },
		{ VT_ID_SET_BAND, 200, VT_FRAME },
		{ VT_ID_SET_BAND_UNIT, 320, 6 + VT_FRAME } };
	w.Container(VT_ID_SET_BAND_CONTAINER, VT_MASK_SIZE, 28 + 2 * VT_FRAME, band, 4);
	w.InputNumber(VT_ID_SET_BAND, 110, 28, VT_ID_FONT_NORMAL, VT_ID_SET_BAND_VAR, 0, TC_MaxAlarmBand, 1.0f, 0);	// 0-60 %
	w.NumberVariable(VT_ID_SET_BAND_VAR);
	w.OutputString(VT_ID_SET_BAND_UNIT, 24, 20, VT_ID_FONT_BAND, 1, "%");
	// § 7.3 / 7.4: product enable; note and refusal sound (on the Setup page)
	w.OutputString(VT_ID_SET_ENABLED_LABEL, 180, 20, VT_ID_FONT_NORMAL, 7, "Product");
	w.OutputString(VT_ID_SET_TONE_LABEL, 180, 20, VT_ID_FONT_NORMAL, 12, "Message beep");
	// on / off buttons (user 2026-12-12, were Off / On lists): one press toggles; the face shows the state (green on,
	// teal off, grey when it can't be turned on), so each has its own fill; the text is centred (VT_SLOT_SET_*)
	const uint16_t Toggles[4][5] = {
		{ VT_ID_SET_DENSITYON, VT_ID_SET_DENSITYON_TEXT, VT_ID_SET_DENSITYON_FILL, VT_ID_SET_DENSITYON_FACE, VT_KEYCODE_SET_DENSITYON },
		{ VT_ID_SET_ALARM, VT_ID_SET_ALARM_TEXT, VT_ID_SET_ALARM_FILL, VT_ID_SET_ALARM_FACE, VT_KEYCODE_SET_ALARM },
		{ VT_ID_SET_ENABLED, VT_ID_SET_ENABLED_TEXT, VT_ID_SET_ENABLED_FILL, VT_ID_SET_ENABLED_FACE, VT_KEYCODE_SET_ENABLED },
		{ VT_ID_SET_TONE, VT_ID_SET_TONE_TEXT, VT_ID_SET_TONE_FILL, VT_ID_SET_TONE_FACE, VT_KEYCODE_SET_TONE } };
	for (uint8_t i = 0; i < 4; i++)
	{
		w.FillAttributes(Toggles[i][2], VT_TEAL);
		w.Rectangle(Toggles[i][3], VT_TOGGLE_WIDTH, VT_TOGGLE_HEIGHT, VT_ID_LINE_EDGE, Toggles[i][2], VT_SUPPRESS_TOP_LEFT);
		w.Button(Toggles[i][0], VT_TOGGLE_WIDTH, VT_TOGGLE_HEIGHT, static_cast<uint8_t>(Toggles[i][4]), Toggles[i][1], 12, 6, Toggles[i][3], VT_TEAL);
		w.OutputString(Toggles[i][1], 96, 20, VT_ID_FONT_BUTTON, 8, "");
	}
	w.OutputString(VT_ID_SET_STATUS, 470, 16, VT_ID_FONT_SMALL, 40, "");

	// PID fields (ISOBUS_TC.ino TC_PID_*): label, input in RC's 32502 units, unit
	const char* PidLabel[VT_PID_FIELDS] = { "Kp", "Ki", "Min PWM", "Max PWM", "Deadband", "Max integral", "Min start", "Adjust", "Pause",
		"Brake point", "Slow adjust", "Slew rate", "PID time", "Min Hz", "Max Hz", "Flow window" };
	const char* PidUnit[VT_PID_FIELDS] = { " ", " ", "%", "%", "%", " ", "%", "ms", "ms", "%", "%", " ", "ms", "Hz", "Hz", "ms" };
	for (uint8_t f = 0; f < VT_PID_FIELDS; f++)
	{
		float scale = 1.0f;
		uint8_t decimals = 0;
		if (f == TC_PID_DEADBAND || f == TC_PID_MAXINT || f == TC_PID_MINHZ)
		{
			scale = 0.1f;
			decimals = 1;
		}
		w.OutputString(VT_ID_PID_LABEL_BASE + f, 180, 20, VT_ID_FONT_NORMAL, strlen(PidLabel[f]), PidLabel[f]);
		w.InputNumber(VT_ID_PID_INPUT_BASE + f, 110, 28, VT_ID_FONT_NORMAL, VT_ID_PID_VAR_BASE + f, TC_PidMin[f], TC_PidMax[f], scale, decimals);
		w.NumberVariable(VT_ID_PID_VAR_BASE + f);
		w.OutputString(VT_ID_PID_UNIT_BASE + f, 40, 20, VT_ID_FONT_NORMAL, strlen(PidUnit[f]), PidUnit[f]);
	}
	w.OutputString(VT_ID_PID_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, 5 + TC_NameLength, "", VT_CENTRE_MIDDLE);	// "PID: " + the name
	w.OutputString(VT_ID_PID2_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, 7 + TC_NameLength, "", VT_CENTRE_MIDDLE);	// "PID 2: " + the name

	// PID page: fields 0-5, then 6-8 (timed combo) in a container; a line every 40 from y 56
	VT_Child pid[1 + 4 * 6 + 2];
	n = 0;
	pid[n++] = { VT_ID_PID_TITLE, 0, 8 };
	for (uint8_t f = 0; f < TC_PID_TMINSTART; f++)
	{
		int16_t y = 56 + 40 * f;
		pid[n++] = { static_cast<uint16_t>(VT_ID_PID_LABEL_BASE + f), 5, static_cast<int16_t>(y + 6) };
		pid[n++] = { VT_ID_FRAME_28, 200 - VT_FRAME, static_cast<int16_t>(y - VT_FRAME) };
		pid[n++] = { static_cast<uint16_t>(VT_ID_PID_INPUT_BASE + f), 200, y };
		pid[n++] = { static_cast<uint16_t>(VT_ID_PID_UNIT_BASE + f), 320, static_cast<int16_t>(y + 6) };
	}
	pid[n++] = { VT_ID_PID_TIMED_CONTAINER, 0, 56 + 40 * TC_PID_TMINSTART - VT_FRAME };
	pid[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_PID, VT_ID_SKM_PID, pid, n);
	VT_Child timed[4 * 3];
	n = 0;
	for (uint8_t f = TC_PID_TMINSTART; f <= VT_PID_MAIN_LAST; f++)
	{
		int16_t y = 40 * (f - TC_PID_TMINSTART) + VT_FRAME;		// the container starts 2 px higher, for the frames
		timed[n++] = { static_cast<uint16_t>(VT_ID_PID_LABEL_BASE + f), 5, static_cast<int16_t>(y + 6) };
		timed[n++] = { VT_ID_FRAME_28, 200 - VT_FRAME, static_cast<int16_t>(y - VT_FRAME) };
		timed[n++] = { static_cast<uint16_t>(VT_ID_PID_INPUT_BASE + f), 200, y };
		timed[n++] = { static_cast<uint16_t>(VT_ID_PID_UNIT_BASE + f), 320, static_cast<int16_t>(y + 6) };
	}
	w.Container(VT_ID_PID_TIMED_CONTAINER, VT_MASK_SIZE, 120 + 2 * VT_FRAME, timed, n);

	// PID 2: fields 9-15
	VT_Child pida[1 + 4 * 7 + 1];
	n = 0;
	pida[n++] = { VT_ID_PID2_TITLE, 0, 8 };
	for (uint8_t f = VT_PID_MAIN_LAST + 1; f < VT_PID_FIELDS; f++)
	{
		int16_t y = 56 + 40 * (f - VT_PID_MAIN_LAST - 1);
		pida[n++] = { static_cast<uint16_t>(VT_ID_PID_LABEL_BASE + f), 5, static_cast<int16_t>(y + 6) };
		pida[n++] = { VT_ID_FRAME_28, 200 - VT_FRAME, static_cast<int16_t>(y - VT_FRAME) };
		pida[n++] = { static_cast<uint16_t>(VT_ID_PID_INPUT_BASE + f), 200, y };
		pida[n++] = { static_cast<uint16_t>(VT_ID_PID_UNIT_BASE + f), 320, static_cast<int16_t>(y + 6) };
	}
	pida[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_PIDA, VT_ID_SKM_PID, pida, n);
}

// Sections page (§ 24 U2): the count at y 54, "Width, cm" over two columns, sections 1-8 at x 5 and 9-16 at x 250,
// a row every 40 from y 108. Each section's number, input frame and input in a container, hidden past the count.
FLASHMEM void VT_BuildSections()
{
	VT_Writer w(VT_Pool);
	VT_Child page[1 + 3 + 4 + 2 + VT_SECTIONS + 1 + 1];
	uint8_t n = 0;
	page[n++] = { VT_ID_W_TITLE, 0, 8 };
	page[n++] = { VT_ID_W_COUNT_LABEL, 5, 60 };
	page[n++] = { VT_ID_FRAME_28, 110 - VT_FRAME, 54 - VT_FRAME };	// just after "Sections" (96 px from x 5; bench 2026-11-30)
	page[n++] = { VT_ID_W_COUNT, 110, 54 };
	// the total width on the same line (user 2026-11-30: to confirm the widths), read-only with its frame (§ 21.17)
	page[n++] = { VT_ID_W_TOTAL_LABEL, 240, 60 };
	page[n++] = { VT_ID_W_TOTAL_FRAME, 310 - VT_FRAME, 60 - VT_FRAME };
	page[n++] = { VT_ID_W_TOTAL, 310, 60 };
	page[n++] = { VT_ID_W_TOTAL_UNIT, 400, 60 };
	page[n++] = { VT_ID_W_HEAD_BASE + 0, 40, 90 };
	page[n++] = { VT_ID_W_HEAD2_CONTAINER, 285, 90 };
	for (uint8_t s = 0; s < VT_SECTIONS; s++)
	{
		int16_t x = (s < 8) ? 5 : 250;
		int16_t y = 108 + 40 * (s % 8) - VT_FRAME;		// the container starts 2 px higher, for the input's frame
		page[n++] = { static_cast<uint16_t>(VT_ID_W_CONTAINER_BASE + s), x, y };
	}
	page[n++] = { VT_ID_W_COPY, 160, 108 - VT_FRAME };	// P5 D5: right of section 1, left of the second column (x 250)
	page[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_SECTIONS, VT_ID_SKM_SECTIONS, page, n);
	w.OutputString(VT_ID_W_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, 6, "Layout", VT_CENTRE_MIDDLE);	// P5 D4
	w.Button(VT_ID_W_COPY, 60, 32, VT_KEYCODE_W_COPY, VT_ID_W_COPY_LABEL, 6, 8, VT_ID_BFRAME_USE, VT_TEAL);	// as the Pressure page's Use
	w.OutputString(VT_ID_W_COPY_LABEL, 48, 16, VT_ID_FONT_BUTTON, 4, "Copy");	// 4 x 12 px (36 cut it to "Cop", bench 2026-12-21)
	w.OutputString(VT_ID_W_COUNT_LABEL, 180, 20, VT_ID_FONT_NORMAL, 8, "Sections");
	w.InputNumber(VT_ID_W_COUNT, 110, 28, VT_ID_FONT_NORMAL, VT_ID_W_COUNT_VAR, 1, TCmaxSections, 1.0f, 0);
	w.NumberVariable(VT_ID_W_COUNT_VAR);
	w.OutputString(VT_ID_W_TOTAL_LABEL, 60, 20, VT_ID_FONT_NORMAL, 5, "Total");
	w.Rectangle(VT_ID_W_TOTAL_FRAME, 84 + 2 * VT_FRAME, 20 + 2 * VT_FRAME, VT_ID_LINE_BLACK, isobus::NULL_OBJECT_ID);
	w.OutputNumber(VT_ID_W_TOTAL, 84, 20, VT_ID_FONT_NORMAL, VT_ID_W_TOTAL_VAR, 0, 0.01f, 2);	// 320.00 m at most
	w.NumberVariable(VT_ID_W_TOTAL_VAR);
	w.OutputString(VT_ID_W_TOTAL_UNIT, 24, 20, VT_ID_FONT_NORMAL, 2, "m");	// "m" / "ft" (§ 26)
	for (uint8_t i = 0; i < 2; i++) w.OutputString(VT_ID_W_HEAD_BASE + i, 110, 16, VT_ID_FONT_SMALL, 9, "Width, cm", VT_RIGHT_MIDDLE);	// over the right-aligned inputs
	const VT_Child head2[] = { { static_cast<uint16_t>(VT_ID_W_HEAD_BASE + 1), 0, 0 } };
	w.Container(VT_ID_W_HEAD2_CONTAINER, 110, 16, head2, 1, true);	// shown by the scan with more than 8 sections
	for (uint8_t s = 0; s < VT_SECTIONS; s++)
	{
		const VT_Child sec[] = {
			{ static_cast<uint16_t>(VT_ID_W_NUMBER_BASE + s), 0, 6 + VT_FRAME },
			{ VT_ID_FRAME_28, 35 - VT_FRAME, 0 },
			{ static_cast<uint16_t>(VT_ID_W_INPUT_BASE + s), 35, VT_FRAME } };
		// hidden in the pool: the scan shows those in use, so the unused ones don't flash on the first open (bench 2026-11-30)
		w.Container(VT_ID_W_CONTAINER_BASE + s, 35 + 110 + 2 * VT_FRAME, 28 + 2 * VT_FRAME, sec, 3, true);
		char number[3];
		snprintf(number, sizeof(number), "%u", s + 1);
		w.OutputString(VT_ID_W_NUMBER_BASE + s, 30, 20, VT_ID_FONT_NORMAL, 2, number, VT_RIGHT_MIDDLE);
		w.InputNumber(VT_ID_W_INPUT_BASE + s, 110, 28, VT_ID_FONT_NORMAL, VT_ID_W_VAR_BASE + s, 1, VT_MaxWidthCm, 1.0f, 0);	// cm or in: VT_OnNumber checks the inch range
		w.NumberVariable(VT_ID_W_VAR_BASE + s);
	}
}

// VT_Pressure_Design.md § 3.7: the Pressure page (Setup's Press key). A line every 40 from y 60: label at x 5, value
// at x 220, the unit at x 340. Raw readings as whole counts (the numbers RC's page uses); pressures in tenths of the
// display unit. The inputs hold staged values: Save (VT_KEY_CAL_SAVE) keeps them.
FLASHMEM void VT_BuildPressure()
{
	VT_Writer w(VT_Pool);
	const char* Label[VT_PR_LINES] = { "Reading now", "Point 1 reading", "Point 1 pressure", "Point 2 reading",
		"Point 2 pressure", "Zero reading", "Max pressure", "Pressure now" };
	VT_Child page[1 + VT_PR_LINES + 2 + 2 * VT_PR_FIELDS + 3 + 2 + 3 + 1];
	uint8_t n = 0;
	page[n++] = { VT_ID_PR_TITLE, 0, 8 };
	for (uint8_t k = 0; k < VT_PR_LINES; k++) page[n++] = { static_cast<uint16_t>(VT_ID_PR_LABEL_BASE + k), 5, static_cast<int16_t>(66 + 40 * k) };
	// line 0: the live raw reading, read-only with its frame (§ 21.17)
	page[n++] = { VT_ID_FFRAME_110, 220 - VT_FRAME, 66 - VT_FRAME };
	page[n++] = { VT_ID_PR_READING, 220, 66 };
	// lines 1-6: the inputs (frames § 21.12); a pressure field has the unit beside it
	for (uint8_t f = 0; f < VT_PR_FIELDS; f++)
	{
		int16_t y = 60 + 40 * (f + 1);
		page[n++] = { VT_ID_FRAME_28, 220 - VT_FRAME, static_cast<int16_t>(y - VT_FRAME) };
		page[n++] = { static_cast<uint16_t>(VT_ID_PR_INPUT_BASE + f), 220, y };
		if (f == VT_PR_KPA1 || f == VT_PR_KPA2 || f == VT_PR_MAX) page[n++] = { VT_ID_PR_UNIT, 340, static_cast<int16_t>(y + 6) };
		if (f == VT_PR_RAW1) page[n++] = { VT_ID_PR_USE1, 340, static_cast<int16_t>(y - 2) };
		if (f == VT_PR_RAW2) page[n++] = { VT_ID_PR_USE2, 340, static_cast<int16_t>(y - 2) };
		if (f == VT_PR_ZERO) page[n++] = { VT_ID_PR_USE0, 340, static_cast<int16_t>(y - 2) };
	}
	// line 7: the live pressure, read-only
	page[n++] = { VT_ID_FFRAME_120, 220 - VT_FRAME, 66 + 40 * 7 - VT_FRAME };
	page[n++] = { VT_ID_PR_NOW, 220, 66 + 40 * 7 };
	page[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_PRESSURE, VT_ID_SKM_PRESSURE, page, n);
	w.OutputString(VT_ID_PR_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, 8, "Pressure", VT_CENTRE_MIDDLE);
	for (uint8_t k = 0; k < VT_PR_LINES; k++) w.OutputString(VT_ID_PR_LABEL_BASE + k, 210, 20, VT_ID_FONT_NORMAL, strlen(Label[k]), Label[k]);
	w.OutputNumber(VT_ID_PR_READING, 110, 20, VT_ID_FONT_NORMAL, VT_ID_PR_READING_VAR, 0, 1.0f, 0);
	w.NumberVariable(VT_ID_PR_READING_VAR);
	for (uint8_t f = 0; f < VT_PR_FIELDS; f++)
	{
		bool raw = (f == VT_PR_RAW1 || f == VT_PR_RAW2 || f == VT_PR_ZERO);
		if (raw) w.InputNumber(VT_ID_PR_INPUT_BASE + f, 110, 28, VT_ID_FONT_NORMAL, VT_ID_PR_VAR_BASE + f, 0, 65535, 1.0f, 0);
		else w.InputNumber(VT_ID_PR_INPUT_BASE + f, 110, 28, VT_ID_FONT_NORMAL, VT_ID_PR_VAR_BASE + f, 0, 1000000, 0.1f, 1);	// tenths of psi, kPa or bar
		w.NumberVariable(VT_ID_PR_VAR_BASE + f);
	}
	w.OutputString(VT_ID_PR_UNIT, 48, 20, VT_ID_FONT_NORMAL, 3, "kPa");
	w.Rectangle(VT_ID_BFRAME_USE, 60, 32, VT_ID_LINE_EDGE, VT_ID_FILL_BUTTON, VT_SUPPRESS_TOP_LEFT);
	w.Button(VT_ID_PR_USE1, 60, 32, VT_KEYCODE_PR_USE1, VT_ID_PR_USE_LABEL, 12, 8, VT_ID_BFRAME_USE, VT_TEAL);
	w.Button(VT_ID_PR_USE2, 60, 32, VT_KEYCODE_PR_USE2, VT_ID_PR_USE_LABEL, 12, 8, VT_ID_BFRAME_USE, VT_TEAL);
	w.Button(VT_ID_PR_USE0, 60, 32, VT_KEYCODE_PR_USE0, VT_ID_PR_USE_LABEL, 12, 8, VT_ID_BFRAME_USE, VT_TEAL);
	w.OutputString(VT_ID_PR_USE_LABEL, 36, 16, VT_ID_FONT_BUTTON, 3, "Use");
	w.OutputString(VT_ID_PR_NOW, 120, 20, VT_ID_FONT_NORMAL, 10, "");
}

// Prime_Isobus_Design.md V4: the Prime page (Setup's Prime key), laid out as the Pressure page: a line every 40 from
// y 60, label at x 5, value at x 220, unit at x 340. Speeds in tenths of km/h or mph (§ 26). The inputs and the two
// on / off buttons hold staged values: Save (VT_KEY_CAL_SAVE) keeps them.
FLASHMEM void VT_BuildPrime()
{
	VT_Writer w(VT_Pool);
	const char* Label[VT_PM_LINES] = { "Prime rate", "Prime speed", "On time", "End on movement", "End speed", "Prime button", "Prime through" };
	VT_Child page[1 + VT_PM_LINES + 3 * VT_PM_FIELDS + 3 + 1];	// title, labels, frame + input + unit per field, 3 buttons, bar
	uint8_t n = 0;
	page[n++] = { VT_ID_PM_TITLE, 0, 8 };
	for (uint8_t k = 0; k < VT_PM_LINES; k++) page[n++] = { static_cast<uint16_t>(VT_ID_PM_LABEL_BASE + k), 5, static_cast<int16_t>(66 + 40 * k) };
	// lines 0, 1, 2 and 4: the number inputs (frames § 21.12) and their units
	const uint8_t FieldLine[VT_PM_FIELDS] = { 0, 1, 2, 4 };
	const uint16_t FieldUnit[VT_PM_FIELDS] = { VT_ID_PM_UNIT_PCT, VT_ID_PM_UNIT_SPEED, VT_ID_PM_UNIT_TIME, VT_ID_PM_UNIT_END };
	for (uint8_t f = 0; f < VT_PM_FIELDS; f++)
	{
		int16_t y = 60 + 40 * FieldLine[f];
		page[n++] = { VT_ID_FRAME_28, 220 - VT_FRAME, static_cast<int16_t>(y - VT_FRAME) };
		page[n++] = { static_cast<uint16_t>(VT_ID_PM_INPUT_BASE + f), 220, y };
		page[n++] = { FieldUnit[f], 340, static_cast<int16_t>(y + 6) };
	}
	// lines 3, 5 and 6: the on / off buttons (as the product settings' ones)
	page[n++] = { VT_ID_PM_ENDMOVE, 220, 60 + 40 * 3 - 2 };
	page[n++] = { VT_ID_PM_SHOW, 220, 60 + 40 * 5 - 2 };
	page[n++] = { VT_ID_PM_BYPASS, 220, 60 + 40 * 6 - 2 };	// § 12 B12: prime through Sections / Bypass
	page[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_PRIME, VT_ID_SKM_PRIME, page, n);
	w.OutputString(VT_ID_PM_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, 12, "Primed Start", VT_CENTRE_MIDDLE);	// RC's page name (user 2026-12-13)
	// the end speed's label and unit have their own font: greyed with its disabled input while end on movement is Off
	for (uint8_t k = 0; k < VT_PM_LINES; k++) w.OutputString(VT_ID_PM_LABEL_BASE + k, 210, 20, (k == 4) ? VT_ID_FONT_PM_END : VT_ID_FONT_NORMAL, strlen(Label[k]), Label[k]);
	// the VT keeps them in range; the board checks the km/h range on Save (the shown unit may be mph)
	w.InputNumber(VT_ID_PM_INPUT_BASE + VT_PM_PCT, 110, 28, VT_ID_FONT_NORMAL, VT_ID_PM_VAR_BASE + VT_PM_PCT, TC_PrimeMinPct, TC_PrimeMaxPct, 1.0f, 0);	// 1-100 %
	w.InputNumber(VT_ID_PM_INPUT_BASE + VT_PM_SPEED, 110, 28, VT_ID_FONT_NORMAL, VT_ID_PM_VAR_BASE + VT_PM_SPEED, 1, 400, 0.1f, 1);
	w.InputNumber(VT_ID_PM_INPUT_BASE + VT_PM_TIME, 110, 28, VT_ID_FONT_NORMAL, VT_ID_PM_VAR_BASE + VT_PM_TIME, 0, TC_PrimeMaxTimeS, 1.0f, 0);
	w.InputNumber(VT_ID_PM_INPUT_BASE + VT_PM_END, 110, 28, VT_ID_FONT_NORMAL, VT_ID_PM_VAR_BASE + VT_PM_END, 1, 50, 0.1f, 1);
	for (uint8_t f = 0; f < VT_PM_FIELDS; f++) w.NumberVariable(VT_ID_PM_VAR_BASE + f);
	w.OutputString(VT_ID_PM_UNIT_PCT, 48, 20, VT_ID_FONT_NORMAL, 1, "%");
	w.OutputString(VT_ID_PM_UNIT_TIME, 48, 20, VT_ID_FONT_NORMAL, 1, "s");
	w.OutputString(VT_ID_PM_UNIT_SPEED, 60, 20, VT_ID_FONT_NORMAL, 4, "km/h");
	w.OutputString(VT_ID_PM_UNIT_END, 60, 20, VT_ID_FONT_PM_END, 4, "km/h");
	const uint16_t Toggles[3][5] = {
		{ VT_ID_PM_ENDMOVE, VT_ID_PM_ENDMOVE_TEXT, VT_ID_PM_ENDMOVE_FILL, VT_ID_PM_ENDMOVE_FACE, VT_KEYCODE_PM_ENDMOVE },
		{ VT_ID_PM_SHOW, VT_ID_PM_SHOW_TEXT, VT_ID_PM_SHOW_FILL, VT_ID_PM_SHOW_FACE, VT_KEYCODE_PM_SHOW },
		{ VT_ID_PM_BYPASS, VT_ID_PM_BYPASS_TEXT, VT_ID_PM_BYPASS_FILL, VT_ID_PM_BYPASS_FACE, VT_KEYCODE_PM_BYPASS } };
	for (uint8_t i = 0; i < 3; i++)
	{
		w.FillAttributes(Toggles[i][2], VT_TEAL);
		w.Rectangle(Toggles[i][3], VT_TOGGLE_WIDTH, VT_TOGGLE_HEIGHT, VT_ID_LINE_EDGE, Toggles[i][2], VT_SUPPRESS_TOP_LEFT);
		w.Button(Toggles[i][0], VT_TOGGLE_WIDTH, VT_TOGGLE_HEIGHT, static_cast<uint8_t>(Toggles[i][4]), Toggles[i][1], 12, 6, Toggles[i][3], VT_TEAL);
		w.OutputString(Toggles[i][1], 96, 20, VT_ID_FONT_BUTTON, 8, "");
	}
}

// Board_Booms_P6_Design.md part D: the Offset page. Row k at y 84 + 44 k: the product's name and its distance behind the
// front-most product. The inputs hold staged values: Save (VT_KEY_CAL_SAVE) keeps them.
FLASHMEM void VT_BuildOffset()
{
	VT_Writer w(VT_Pool);
	VT_Child page[1 + 1 + TCmaxRates + 2 + 1];
	uint8_t n = 0;
	page[n++] = { VT_ID_OF_TITLE, 0, 8 };
	page[n++] = { VT_ID_OF_HEAD, 240, 62 };
	for (uint8_t k = 0; k < TCmaxRates; k++) page[n++] = { static_cast<uint16_t>(VT_ID_OF_CONTAINER_BASE + k), 5, static_cast<int16_t>(84 + 44 * k - VT_FRAME) };
	page[n++] = { VT_ID_OF_NOTE_BASE + 0, 5, 360 };
	page[n++] = { VT_ID_OF_NOTE_BASE + 1, 5, 378 };
	page[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_OFFSET, VT_ID_SKM_OFFSET, page, n);
	w.OutputString(VT_ID_OF_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, 6, "Offset", VT_CENTRE_MIDDLE);
	w.OutputString(VT_ID_OF_HEAD, 110, 16, VT_ID_FONT_SMALL, 10, "Behind, m", VT_RIGHT_MIDDLE);	// over the right-aligned inputs
	const char* Note[2] = { "Distance behind the front-most product.", "0 = at the front." };
	for (uint8_t i = 0; i < 2; i++) w.OutputString(VT_ID_OF_NOTE_BASE + i, 470, 16, VT_ID_FONT_SMALL, strlen(Note[i]), Note[i]);
	for (uint8_t k = 0; k < TCmaxRates; k++)
	{
		const VT_Child row[] = {
			{ static_cast<uint16_t>(VT_ID_OF_NAME_BASE + k), 0, 6 + VT_FRAME },
			{ VT_ID_FRAME_28, 235 - VT_FRAME, 0 },
			{ static_cast<uint16_t>(VT_ID_OF_INPUT_BASE + k), 235, VT_FRAME } };
		w.Container(VT_ID_OF_CONTAINER_BASE + k, 235 + 110 + 2 * VT_FRAME, 28 + 2 * VT_FRAME, row, 3, true);	// shown by the scan
		w.OutputString(VT_ID_OF_NAME_BASE + k, 228, 20, VT_ID_FONT_NORMAL, TC_NameLength, "");
		w.InputNumber(VT_ID_OF_INPUT_BASE + k, 110, 28, VT_ID_FONT_NORMAL, VT_ID_OF_VAR_BASE + k, 0, 984, 0.1f, 1);	// 98.4 ft = 30 m: VT_OnNumber checks m
		w.NumberVariable(VT_ID_OF_VAR_BASE + k);
	}
}

// ISOBUS_Relay_Types_Design.md § 4.3, P5 F3 (the app's form): the Relays page. Row i at x 5 (1-8) or 244 (9-16),
// y 68 + 40 (i % 8): number (24, right-aligned), type list (100, in its frame), Invert button (48), the output input
// (44) in its own container, shown for Output only. Under the rows the note (y 390) and the hint (y 408, 426).
FLASHMEM void VT_BuildRelays()
{
	VT_Writer w(VT_Pool);
	VT_Child page[1 + 6 + TC_RELAYS + 4];
	uint8_t n = 0;
	page[n++] = { VT_ID_RL_TITLE, 0, 8 };
	for (uint8_t c = 0; c < 2; c++)
	{
		int16_t x = (c == 0) ? 5 : 244;
		page[n++] = { VT_ID_RL_HEAD_BASE + 0, static_cast<int16_t>(x + 28), 48 };	// "Type"
		page[n++] = { VT_ID_RL_HEAD_INV, static_cast<int16_t>(x + 134 + 12), 48 };	// "Inv"
		page[n++] = { VT_ID_RL_HEAD_BASE + 1, static_cast<int16_t>(x + 186), 48 };	// "Output"
	}
	for (uint8_t i = 0; i < TC_RELAYS; i++)
	{
		int16_t x = (i < 8) ? 5 : 244;
		int16_t y = 68 + 40 * (i % 8) - VT_FRAME;		// the container starts 2 px higher, for the inputs' frames
		page[n++] = { static_cast<uint16_t>(VT_ID_RL_CONTAINER_BASE + i), x, y };
	}
	page[n++] = { VT_ID_RL_NOTE, 5, 390 };
	page[n++] = { VT_ID_RL_HINT_BASE + 0, 5, 408 };
	page[n++] = { VT_ID_RL_HINT_BASE + 1, 5, 426 };
	page[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_RELAYS, VT_ID_SKM_RELAYS, page, n);
	w.OutputString(VT_ID_RL_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, 6, "Relays", VT_CENTRE_MIDDLE);
	w.OutputString(VT_ID_RL_HEAD_BASE + 0, 110, 16, VT_ID_FONT_SMALL, 4, "Type");
	w.OutputString(VT_ID_RL_HEAD_BASE + 1, 48, 16, VT_ID_FONT_SMALL, 6, "Output");
	w.OutputString(VT_ID_RL_HEAD_INV, 24, 16, VT_ID_FONT_SMALL, 3, "Inv");
	for (uint8_t k = 0; k < 2; k++) w.OutputString(VT_ID_RL_HINT_BASE + k, 470, 16, VT_ID_FONT_SMALL, VT_RL_HINT_LENGTH, "");
	w.OutputString(VT_ID_RL_NOTE, 470, 16, VT_ID_FONT_SMALL, VT_RL_NOTE_LENGTH, "");
	w.Rectangle(VT_ID_FRAME_SEC, 44 + 2 * VT_FRAME, 28 + 2 * VT_FRAME, VT_ID_LINE_INPUT, VT_ID_FILL_INPUT);
	w.Rectangle(VT_ID_FRAME_RL_TYPE, VT_RL_TYPE_W + 2 * VT_FRAME, 28 + 2 * VT_FRAME, VT_ID_LINE_INPUT, VT_ID_FILL_INPUT);
	const char* Items[VT_RL_TYPES] = { "Output", "Main Valve", "Master", "Slave", "Power", "None" };	// VT_RlPlain order
	for (uint8_t k = 0; k < VT_RL_TYPES; k++) w.OutputString(VT_ID_RL_ITEM_BASE + k, VT_RL_TYPE_W, 24, VT_ID_FONT_SMALL, strlen(Items[k]), Items[k], VT_LEFT_MIDDLE, true, VT_INPUT_FILL);
	for (uint8_t i = 0; i < TC_RELAYS; i++)
	{
		const VT_Child row[] = {
			{ static_cast<uint16_t>(VT_ID_RL_NUMBTN_BASE + i), 0, VT_FRAME },
			{ VT_ID_FRAME_RL_TYPE, 26, 0 },
			{ static_cast<uint16_t>(VT_ID_RL_TYPE_BASE + i), 26 + VT_FRAME, VT_FRAME },
			{ static_cast<uint16_t>(VT_ID_RL_INV_BASE + i), 134, VT_FRAME },
			{ static_cast<uint16_t>(VT_ID_RL_SEC_CONTAINER_BASE + i), 186, 0 } };
		w.Container(VT_ID_RL_CONTAINER_BASE + i, 186 + 44 + 2 * VT_FRAME, 28 + 2 * VT_FRAME, row, 5);
		char number[3];
		snprintf(number, sizeof(number), "%u", i + 1);
		// the number is a flat button on the page's colour (no border): a tap shows its hint; white = the hint's row
		w.Button(VT_ID_RL_NUMBTN_BASE + i, 24, 28, VT_KEYCODE_RL_NUM, VT_ID_RL_NUMBER_BASE + i, 0, 4);
		w.OutputString(VT_ID_RL_NUMBER_BASE + i, 24, 20, VT_ID_FONT_NORMAL, 2, number, VT_RIGHT_MIDDLE);
		w.InputList(VT_ID_RL_TYPE_BASE + i, VT_RL_TYPE_W, 28, VT_ID_RL_TYPE_VAR_BASE + i, VT_ID_RL_ITEM_BASE, VT_RL_TYPES);
		w.NumberVariable(VT_ID_RL_TYPE_VAR_BASE + i);
		// Invert: green On, teal Off, grey for Power and None (as the other on / off buttons)
		w.FillAttributes(VT_ID_RL_INV_FILL_BASE + i, VT_TEAL);
		w.Rectangle(VT_ID_RL_INV_FACE_BASE + i, VT_RL_INV_W, 28, VT_ID_LINE_EDGE, VT_ID_RL_INV_FILL_BASE + i, VT_SUPPRESS_TOP_LEFT);
		w.Button(VT_ID_RL_INV_BASE + i, VT_RL_INV_W, 28, VT_KEYCODE_RL_INV, VT_ID_RL_INV_TEXT_BASE + i, 4, 4, VT_ID_RL_INV_FACE_BASE + i, VT_TEAL);
		w.OutputString(VT_ID_RL_INV_TEXT_BASE + i, 36, 16, VT_ID_FONT_BUTTON, 3, "");
		const VT_Child sec[] = {
			{ VT_ID_FRAME_SEC, 0, 0 },
			{ static_cast<uint16_t>(VT_ID_RL_SEC_BASE + i), VT_FRAME, VT_FRAME } };
		// hidden in the pool: the scan shows it for Output rows (with or without Invert)
		w.Container(VT_ID_RL_SEC_CONTAINER_BASE + i, 44 + 2 * VT_FRAME, 28 + 2 * VT_FRAME, sec, 2, true);
		w.InputNumber(VT_ID_RL_SEC_BASE + i, 44, 28, VT_ID_FONT_NORMAL, VT_ID_RL_SEC_VAR_BASE + i, 1, TCmaxSections, 1.0f, 0);
		w.NumberVariable(VT_ID_RL_SEC_VAR_BASE + i);
	}
}

// P5 E-R (design 5.1R): the Output page. Title y 4; header (section numbers) y 34; block b at y 72 + 88 b: name
// line (name, Switch, Output, Sections hold) and the gutter labels in the block's container, the Output and Switch
// cells of each column in their own container (moved and resized by the scan for the section count). Note y 428.
FLASHMEM void VT_BuildOutput()
{
	VT_Writer w(VT_Pool);
	VT_Child page[1 + 1 + VT_SECTIONS + VT_OT_BLOCKS + VT_OT_BLOCKS * VT_SECTIONS + 2];
	uint8_t n = 0;
	page[n++] = { VT_ID_OT_TITLE, 0, 4 };
	page[n++] = { VT_ID_OT_HEAD_SEC, 5, 37 };
	for (uint8_t s = 0; s < VT_SECTIONS; s++) page[n++] = { static_cast<uint16_t>(VT_ID_OT_HCOL_BASE + s), static_cast<int16_t>(VT_OT_GUTTER + 25 * s), 34 };
	for (uint8_t b = 0; b < VT_OT_BLOCKS; b++) page[n++] = { static_cast<uint16_t>(VT_ID_OT_BLOCK_BASE + b), 0, static_cast<int16_t>(72 + 88 * b) };
	// the cells after the blocks: drawn over the blocks' containers
	for (uint8_t b = 0; b < VT_OT_BLOCKS; b++)
	{
		for (uint8_t s = 0; s < VT_SECTIONS; s++)
		{
			page[n++] = { static_cast<uint16_t>(VT_ID_OT_CELL_BASE + VT_SECTIONS * b + s), static_cast<int16_t>(VT_OT_GUTTER + 25 * s), static_cast<int16_t>(72 + 88 * b + 30) };
		}
	}
	page[n++] = { VT_ID_OT_NOTE, 5, 428 };
	page[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_OUTPUT, VT_ID_SKM_OUTPUT, page, n);
	w.OutputString(VT_ID_OT_TITLE, VT_MASK_SIZE, 26, VT_ID_FONT_LARGE, 6, "Output", VT_CENTRE_MIDDLE);
	w.OutputString(VT_ID_OT_HEAD_SEC, 56, 14, VT_ID_FONT_SMALL, 7, "Section");
	w.OutputString(VT_ID_OT_LBL_OUTPUT, 48, 16, VT_ID_FONT_SMALL, 6, "Output");
	w.OutputString(VT_ID_OT_LBL_SWITCH, 48, 16, VT_ID_FONT_SMALL, 6, "Switch");
	w.OutputString(VT_ID_OT_GUT_OUTPUT, 56, 16, VT_ID_FONT_SMALL, 6, "Output");
	w.OutputString(VT_ID_OT_GUT_SWITCH, 56, 16, VT_ID_FONT_SMALL, 6, "Switch");
	w.OutputString(VT_ID_OT_NOTE, 470, 16, VT_ID_FONT_SMALL, VT_RL_NOTE_LENGTH, "");
	w.FillAttributes(VT_ID_OT_HEAD_FILL, VT_WHITE);
	w.FontAttributes(VT_ID_OT_HOLD_FONT, VT_FONT_8X12, VT_WHITE);

	// header: a container per section, its frame resized with the column
	for (uint8_t s = 0; s < VT_SECTIONS; s++)
	{
		const VT_Child col[] = {
			{ static_cast<uint16_t>(VT_ID_OT_HRECT_BASE + s), 0, 0 },
			{ static_cast<uint16_t>(VT_ID_OT_HNUM_BASE + s), 0, 3 } };
		w.Container(VT_ID_OT_HCOL_BASE + s, VT_OT_MAX_COL, VT_OT_HEAD_H, col, 2, true);
		w.Rectangle(VT_ID_OT_HRECT_BASE + s, 23, VT_OT_HEAD_H, VT_ID_LINE_INPUT, VT_ID_OT_HEAD_FILL);
		char number[3];
		snprintf(number, sizeof(number), "%u", s + 1);
		w.OutputString(VT_ID_OT_HNUM_BASE + s, 23, 14, VT_ID_FONT_SMALL, 2, number, VT_CENTRE_MIDDLE);	// resized with the column: centred
	}

	// blocks: name line and gutter labels
	for (uint8_t b = 0; b < VT_OT_BLOCKS; b++)
	{
		const VT_Child line[] = {
			{ static_cast<uint16_t>(VT_ID_OT_NAME_BASE + b), 5, 5 },
			{ VT_ID_OT_LBL_SWITCH, 156, 8 },
			{ static_cast<uint16_t>(VT_ID_OT_PKEY_BASE + b), 206, 3 },
			{ VT_ID_OT_LBL_OUTPUT, 244, 8 },
			{ static_cast<uint16_t>(VT_ID_OT_POUT_BASE + b), 294, 3 },
			{ static_cast<uint16_t>(VT_ID_OT_HOLD_BASE + b), 334, 3 },
			{ VT_ID_OT_GUT_OUTPUT, 5, 33 },
			{ VT_ID_OT_GUT_SWITCH, 5, 59 } };
		w.Container(VT_ID_OT_BLOCK_BASE + b, VT_MASK_SIZE, 84, line, 8, true);
		w.OutputString(VT_ID_OT_NAME_BASE + b, 144, 20, VT_ID_FONT_NORMAL, TC_NameLength, "");
		w.InputNumber(VT_ID_OT_PKEY_BASE + b, 30, VT_OT_CELL_H, VT_ID_FONT_NORMAL, VT_ID_OT_PKEY_VAR_BASE + b, 0, TC_MaxKey, 1.0f, 0, VT_CENTRE_MIDDLE);
		w.NumberVariable(VT_ID_OT_PKEY_VAR_BASE + b);
		w.InputNumber(VT_ID_OT_POUT_BASE + b, 30, VT_OT_CELL_H, VT_ID_FONT_NORMAL, VT_ID_OT_POUT_VAR_BASE + b, 0, TC_MaxOutput, 1.0f, 0, VT_CENTRE_MIDDLE);
		w.NumberVariable(VT_ID_OT_POUT_VAR_BASE + b);
		// R6 (revised 2026-12-21, user): the button says it, as the Enabled / Disabled button: green on, teal off,
		// grey where hold can't act
		w.FillAttributes(VT_ID_OT_HOLD_FILL_BASE + b, VT_TEAL);
		w.Rectangle(VT_ID_OT_HOLD_FACE_BASE + b, VT_OT_HOLD_W, VT_OT_CELL_H, VT_ID_LINE_EDGE, VT_ID_OT_HOLD_FILL_BASE + b, VT_SUPPRESS_TOP_LEFT);
		w.Button(VT_ID_OT_HOLD_BASE + b, VT_OT_HOLD_W, VT_OT_CELL_H, VT_KEYCODE_OT_HOLD, VT_ID_OT_HOLD_TEXT_BASE + b, 3, 4, VT_ID_OT_HOLD_FACE_BASE + b, VT_TEAL);
		w.OutputString(VT_ID_OT_HOLD_TEXT_BASE + b, 136, 14, VT_ID_OT_HOLD_FONT, 17, "");
	}

	// cells: a column's Output and Switch number fields, resized and coloured by the scan (R3, R4: 0 = none)
	for (uint8_t i = 0; i < VT_OT_BLOCKS * VT_SECTIONS; i++)
	{
		const VT_Child cell[] = {
			{ static_cast<uint16_t>(VT_ID_OT_COUT_BASE + i), 0, 0 },
			{ static_cast<uint16_t>(VT_ID_OT_CSW_BASE + i), 0, 26 } };
		w.Container(VT_ID_OT_CELL_BASE + i, VT_OT_MAX_COL, 26 + VT_OT_CELL_H, cell, 2, true);
		w.InputNumber(VT_ID_OT_COUT_BASE + i, 23, VT_OT_CELL_H, VT_ID_FONT_SMALL, VT_ID_OT_COUT_VAR_BASE + i, 1, TC_MaxOutput, 1.0f, 0, VT_CENTRE_MIDDLE);
		w.NumberVariable(VT_ID_OT_COUT_VAR_BASE + i);
		w.InputNumber(VT_ID_OT_CSW_BASE + i, 23, VT_OT_CELL_H, VT_ID_FONT_SMALL, VT_ID_OT_CSW_VAR_BASE + i, 0, TC_MaxKey, 1.0f, 0, VT_CENTRE_MIDDLE);
		w.NumberVariable(VT_ID_OT_CSW_VAR_BASE + i);
	}
}

// Layout (design § 3): header y 0-50, column heads y 55, rows y 78 + 45 r, sections y 350,
// speed and width y 410, message bar y 450-480 (§ 21.15). Text widths: 12 px a character in the normal font, 8 in the small one.
FLASHMEM void VT_BuildPool()
{
	VT_Pool.clear();
	VT_Pool.reserve(36864);		// the pool is 33068 B with the Output and Relays pages (P5 F, bench 2026-12-21): room to grow, no re-allocation
	VT_Writer w(VT_Pool);

	// the designator fills the working set's soft-key-sized area (80 x 80 at the scaling height), text centred
	const VT_Child wsChildren[] = { { VT_ID_DESIGNATOR, 0, 0 } };
	w.WorkingSet(wsChildren, 1);
	// 16 x 24 font: "RC 25" (5 characters) is 80 wide, the full button
	w.OutputString(VT_ID_DESIGNATOR, VT_DESIGNATOR_HEIGHT, VT_DESIGNATOR_HEIGHT, VT_ID_FONT_LARGE, 5, "RC", VT_CENTRE_MIDDLE);

	w.FontAttributes(VT_ID_FONT_NORMAL, VT_FONT_12X16);
	w.FontAttributes(VT_ID_FONT_LARGE, VT_FONT_16X24);
	w.FontAttributes(VT_ID_FONT_SMALL, VT_FONT_8X12);
	w.LineAttributes(VT_ID_LINE_INPUT, VT_BLACK, 1);	// 1 px (user 2026-11-29); the frame stays VT_FRAME larger, its fill matches the input
	w.FillAttributes(VT_ID_FILL_INPUT, VT_INPUT_FILL);
	w.Rectangle(VT_ID_FRAME_24, 110 + 2 * VT_FRAME, 24 + 2 * VT_FRAME, VT_ID_LINE_INPUT, VT_ID_FILL_INPUT);
	w.Rectangle(VT_ID_FRAME_28, 110 + 2 * VT_FRAME, 28 + 2 * VT_FRAME, VT_ID_LINE_INPUT, VT_ID_FILL_INPUT);
	w.Rectangle(VT_ID_FRAME_NAME, 160 + 2 * VT_FRAME, 28 + 2 * VT_FRAME, VT_ID_LINE_INPUT, VT_ID_FILL_INPUT);
	w.Rectangle(VT_ID_FRAME_LIST, 200 + 2 * VT_FRAME, 28 + 2 * VT_FRAME, VT_ID_LINE_INPUT, VT_ID_FILL_INPUT);
	// button look (§ 21.17): teal face, black edge on the bottom and right only, white text
	w.FontAttributes(VT_ID_FONT_BUTTON, VT_FONT_12X16, VT_WHITE);
	w.FontAttributes(VT_ID_FONT_KEY, VT_FONT_12X16, VT_WHITE);
	w.FontAttributes(VT_ID_FONT_KEY_BLACK, VT_FONT_12X16);	// keys only (K3)
	w.FontAttributes(VT_ID_FONT_BUTTON_LARGE, VT_FONT_16X24, VT_WHITE);
	w.FillAttributes(VT_ID_FILL_BUTTON_PM, VT_TEAL);	// own fill (teal in both modes since V4)
	w.Rectangle(VT_ID_BFRAME_PM, 60, 44, VT_ID_LINE_EDGE, VT_ID_FILL_BUTTON_PM, VT_SUPPRESS_TOP_LEFT);	// 60 x 44 (user 2026-12-18): + ends at 400, left of the tank bar (436)
	w.LineAttributes(VT_ID_LINE_PWM, VT_BLACK, 1);
	w.Rectangle(VT_ID_FFRAME_PWM, 60 + 2 * VT_FRAME, 20 + 2 * VT_FRAME, VT_ID_LINE_PWM, isobus::NULL_OBJECT_ID);	// value 60 wide ("-100")
	w.Rectangle(VT_ID_BFRAME_WIDE, 170, 34, VT_ID_LINE_EDGE, VT_ID_FILL_BUTTON, VT_SUPPRESS_TOP_LEFT);	// Tank / Area (§ 23)
	w.Rectangle(VT_ID_BFRAME_BAR, VT_BAR_WIDTH + 4, VT_BAR_HEIGHT + 4, VT_ID_LINE_BLACK, isobus::NULL_OBJECT_ID);
	w.FillAttributes(VT_ID_FILL_BAR, VT_GREEN);
	w.LineAttributes(VT_ID_LINE_EDGE, VT_BLACK, VT_EDGE);
	w.FillAttributes(VT_ID_FILL_BUTTON, VT_TEAL);
	w.Rectangle(VT_ID_BFRAME_NAME, 118, 36, VT_ID_LINE_EDGE, VT_ID_FILL_BUTTON, VT_SUPPRESS_TOP_LEFT);
	w.Rectangle(VT_ID_BFRAME_CAL, 36, 36, VT_ID_LINE_BLACK, isobus::NULL_OBJECT_ID);
	// read-only field frames (§ 21.17): 1 px black, no fill
	w.Rectangle(VT_ID_FFRAME_110, 110 + 2 * VT_FRAME, 20 + 2 * VT_FRAME, VT_ID_LINE_BLACK, isobus::NULL_OBJECT_ID);
	w.Rectangle(VT_ID_FFRAME_156, 156 + 2 * VT_FRAME, 20 + 2 * VT_FRAME, VT_ID_LINE_BLACK, isobus::NULL_OBJECT_ID);
	w.Rectangle(VT_ID_FFRAME_270, 270 + 2 * VT_FRAME, 20 + 2 * VT_FRAME, VT_ID_LINE_BLACK, isobus::NULL_OBJECT_ID);
	w.Rectangle(VT_ID_FFRAME_120, 120 + 2 * VT_FRAME, 20 + 2 * VT_FRAME, VT_ID_LINE_BLACK, isobus::NULL_OBJECT_ID);
	w.Rectangle(VT_ID_FFRAME_276, 276 + 2 * VT_FRAME, 20 + 2 * VT_FRAME, VT_ID_LINE_BLACK, isobus::NULL_OBJECT_ID);
	w.FontAttributes(VT_ID_FONT_DENSITY, VT_FONT_12X16);
	w.FontAttributes(VT_ID_FONT_DENSITY_VALUE, VT_FONT_12X16);
	w.FontAttributes(VT_ID_FONT_MINVALUE, VT_FONT_12X16);
	w.FontAttributes(VT_ID_FONT_BAND, VT_FONT_12X16);
	w.FontAttributes(VT_ID_FONT_PM_END, VT_FONT_12X16);
	w.FontAttributes(VT_ID_FONT_PRIME, VT_FONT_12X16, VT_WHITE);
	w.FontAttributes(VT_ID_FONT_PWM, VT_FONT_12X16);
	w.LineAttributes(VT_ID_LINE_BLACK, VT_BLACK, 1);

	// the message bar (§ 21.15): a light orange box with a 1 px black frame, the text inside, at the bottom of every mask
	w.FillAttributes(VT_ID_FILL_MESSAGE, VT_MESSAGE_FILL);
	w.Rectangle(VT_ID_MESSAGE_RECT, VT_MASK_SIZE, VT_MESSAGE_BAR_HEIGHT, VT_ID_LINE_BLACK, VT_ID_FILL_MESSAGE);
	// § 28 V2: the rate alarm, a red button over the whole bar (last child: drawn on top), hidden until an alarm
	const VT_Child bar[] = { { VT_ID_MESSAGE_RECT, 0, 0 }, { VT_ID_MESSAGE, 6, 7 }, { VT_ID_ALARM_C, 0, 0 } };
	w.Container(VT_ID_MESSAGE_BAR, VT_MASK_SIZE, VT_MESSAGE_BAR_HEIGHT, bar, 3);
	w.OutputString(VT_ID_MESSAGE, VT_MASK_SIZE - 12, 16, VT_ID_FONT_NORMAL, VT_MESSAGE_LENGTH, "");
	w.FillAttributes(VT_ID_FILL_ALARM, VT_RED);
	w.Rectangle(VT_ID_ALARM_RECT, VT_MASK_SIZE, VT_MESSAGE_BAR_HEIGHT, VT_ID_LINE_BLACK, VT_ID_FILL_ALARM);
	const VT_Child alarm[] = { { VT_ID_ALARM_BUTTON, 0, 0 } };
	w.Container(VT_ID_ALARM_C, VT_MASK_SIZE, VT_MESSAGE_BAR_HEIGHT, alarm, 1, true);
	w.Button(VT_ID_ALARM_BUTTON, VT_MASK_SIZE, VT_MESSAGE_BAR_HEIGHT, VT_KEYCODE_ALARM, VT_ID_ALARM_TEXT, 6, 7, VT_ID_ALARM_RECT, VT_RED);
	w.OutputString(VT_ID_ALARM_TEXT, VT_MASK_SIZE - 12, 16, VT_ID_FONT_BUTTON, VT_MESSAGE_LENGTH, "");	// white on red

	// the Prime button (Prime_Isobus_Design.md § 4a), on the run and product pages: its own fill so the face shows
	// prime on (green) or off (teal); its container hidden in the pool, the scan shows it when the Prime page says so
	const VT_Child prime[] = { { VT_ID_PRIME_BTN, 0, 0 } };
	w.Container(VT_ID_PRIME_C, VT_PRIME_WIDTH, VT_PRIME_HEIGHT, prime, 1, true);
	w.FillAttributes(VT_ID_PRIME_FILL, VT_TEAL);
	w.Rectangle(VT_ID_PRIME_FACE, VT_PRIME_WIDTH, VT_PRIME_HEIGHT, VT_ID_LINE_EDGE, VT_ID_PRIME_FILL, VT_SUPPRESS_TOP_LEFT);
	w.Button(VT_ID_PRIME_BTN, VT_PRIME_WIDTH, VT_PRIME_HEIGHT, VT_KEYCODE_PRIME, VT_ID_PRIME_LABEL, (VT_PRIME_WIDTH - 60) / 2, (VT_PRIME_HEIGHT - 16) / 2, VT_ID_PRIME_FACE, VT_TEAL);
	w.OutputString(VT_ID_PRIME_LABEL, 60, 16, VT_ID_FONT_PRIME, 5, "Prime");

	// data mask children
	const uint8_t MaskCount = 1 + 5 + VT_ROWS + VT_SECTIONS + 7 + 1 + 1;	// title, heads, rows, sections, speed / width line + message bar, pressure, Prime (number variables are not children)
	VT_Child mask[MaskCount];
	uint8_t n = 0;
	mask[n++] = { VT_ID_TITLE, 0, 10 };		// centred; the module is on the working set button; the keys show master, Rx and auto (§ 19)
	// VT_Pressure_Design.md § 3.5: on the speed / width line (20 px high vs 16), after the width since 2026-12-13
	// (the Prime button took bottom right)
	mask[n++] = { VT_ID_PRESSURE, VT_PRESSURE_X, 408 };
	const int16_t HeadX[5] = { 5, 122, 202, 290, 384 };
	for (uint8_t i = 0; i < 5; i++) mask[n++] = { static_cast<uint16_t>(VT_ID_HEAD_BASE + i), HeadX[i], 55 };
	for (uint8_t r = 0; r < VT_ROWS; r++) mask[n++] = { VT_RowID(r, VT_ROW_CONTAINER), 0, static_cast<int16_t>(78 + 45 * r) };
	for (uint8_t s = 0; s < VT_SECTIONS; s++) mask[n++] = { static_cast<uint16_t>(VT_ID_SECTION_CONTAINER_BASE + s), VT_SectionX(VT_SECTIONS, s), VT_SECTION_Y };
	// boxes as wide as their widest value, 4 px apart (user 2026-12-06); no speed source text: "No speed source"
	// goes in the message bar
	mask[n++] = { VT_ID_SPEED_LABEL, 5, 410 };
	mask[n++] = { VT_ID_SPEED, 49, 410 };
	mask[n++] = { VT_ID_SPEED_UNIT, 85, 410 };
	mask[n++] = { VT_ID_WIDTH_LABEL, 137, 410 };
	mask[n++] = { VT_ID_WIDTH, 189, 410 };		// one character more after the label: "100.0" fills its box (user 2026-12-06)
	mask[n++] = { VT_ID_WIDTH_UNIT, 233, 410 };
	mask[n++] = { VT_ID_PRIME_C, VT_PRIME_X, VT_PRIME_Y };	// Prime_Isobus_Design.md § 4a
	mask[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK, VT_ID_SKM_RUN, mask, n);

	// header and column heads
	w.OutputString(VT_ID_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, 11, "RateControl", VT_CENTRE_MIDDLE);
	w.OutputString(VT_ID_PRESSURE, 96, 20, VT_ID_FONT_NORMAL, 8, "", VT_RIGHT_MIDDLE);	// "1000 kPa" at most
	const char* Heads[5] = { "Product", "Target", "Actual", "Unit", "State" };
	for (uint8_t i = 0; i < 5; i++)
	{
		// Target and Actual over their right-aligned numbers (same x and width)
		uint8_t justify = (i == 1 || i == 2) ? VT_RIGHT_MIDDLE : VT_LEFT_MIDDLE;
		w.OutputString(VT_ID_HEAD_BASE + i, 80, 16, VT_ID_FONT_SMALL, strlen(Heads[i]), Heads[i], justify);
	}

	// product rows
	for (uint8_t r = 0; r < VT_ROWS; r++)
	{
		const VT_Child row[] = {
			{ static_cast<uint16_t>(VT_ID_ROW_BUTTON_BASE + r), 2, 2 },	// the name: opens the product page
			{ VT_RowID(r, VT_ROW_TARGET), 122, 10 },	// right-aligned, ends at 202
			{ VT_RowID(r, VT_ROW_ACTUAL), 202, 10 },	// ends at 282
			{ VT_RowID(r, VT_ROW_UNIT), 290, 10 },
			{ VT_RowID(r, VT_ROW_STATE), 384, 10 } };	// 8 characters x 12 = 96, ends at 480
		w.Container(VT_RowID(r, VT_ROW_CONTAINER), VT_MASK_SIZE, 40, row, 5);

		char name[10];
		snprintf(name, sizeof(name), "Product %u", r + 1);
		// teal face (§ 21.17): the name centred on the face above the 2 px edge (116 x 34)
		w.Button(VT_ID_ROW_BUTTON_BASE + r, 118, 36, VT_KEYCODE_ROW_BASE + r, VT_RowID(r, VT_ROW_NAME), 3, 7, VT_ID_BFRAME_NAME, VT_TEAL);
		w.OutputString(VT_RowID(r, VT_ROW_NAME), 110, 20, VT_ID_FONT_BUTTON, 9, name);
		w.OutputNumber(VT_RowID(r, VT_ROW_TARGET), 80, 20, VT_ID_FONT_NORMAL, VT_RowID(r, VT_ROW_TARGET_VAR));
		w.NumberVariable(VT_RowID(r, VT_ROW_TARGET_VAR));
		w.FontAttributes(VT_RowID(r, VT_ROW_ACTUAL_FONT), VT_FONT_12X16);	// own font: red in alarm (§ 28 V5)
		w.OutputNumber(VT_RowID(r, VT_ROW_ACTUAL), 80, 20, VT_RowID(r, VT_ROW_ACTUAL_FONT), VT_RowID(r, VT_ROW_ACTUAL_VAR));
		w.NumberVariable(VT_RowID(r, VT_ROW_ACTUAL_VAR));
		w.OutputString(VT_RowID(r, VT_ROW_UNIT), 94, 20, VT_ID_FONT_SMALL, 11, "");	// small, as its head: "Imp Gal/ac" fits before State
		w.OutputString(VT_RowID(r, VT_ROW_STATE), 96, 20, VT_ID_FONT_NORMAL, 8, "");
	}

	// sections: each a button (touch switches it on / off, batch 15b) in a container (hidden past the section
	// count) holding its own fill, so its colour changes alone
	for (uint8_t s = 0; s < VT_SECTIONS; s++)
	{
		const VT_Child sec[] = { { static_cast<uint16_t>(VT_ID_SECTION_BUTTON_BASE + s), 0, 0 } };
		w.Container(VT_ID_SECTION_CONTAINER_BASE + s, VT_SECTION_WIDTH, 40, sec, 1);
		// no VT border (§ 21.13): the coloured block fills the button (drawn first, the button's frame), its 1 px black
		// line is the outline; the number on top, centred (transparent, so a touch on it is the button's)
		w.Button(VT_ID_SECTION_BUTTON_BASE + s, VT_SECTION_WIDTH, 40, VT_KEYCODE_SECTION_BASE + s, VT_ID_SECTION_LABEL_BASE + s, 0, 0, VT_ID_SECTION_RECT_BASE + s);
		w.Rectangle(VT_ID_SECTION_RECT_BASE + s, VT_SECTION_WIDTH, 40, VT_ID_LINE_BLACK, VT_ID_SECTION_FILL_BASE + s);
		w.FillAttributes(VT_ID_SECTION_FILL_BASE + s, VT_GREY);
		char number[3];
		snprintf(number, sizeof(number), "%u", s + 1);
		w.OutputString(VT_ID_SECTION_LABEL_BASE + s, VT_SECTION_WIDTH, 40, VT_ID_FONT_SMALL, strlen(number), number, VT_CENTRE_MIDDLE);
	}

	// footer
	w.OutputString(VT_ID_SPEED_LABEL, 40, 16, VT_ID_FONT_SMALL, 5, "Speed");
	w.OutputNumber(VT_ID_SPEED, 32, 16, VT_ID_FONT_SMALL, VT_ID_SPEED_VAR);	// "99.9"
	w.NumberVariable(VT_ID_SPEED_VAR);
	w.OutputString(VT_ID_SPEED_UNIT, 32, 16, VT_ID_FONT_SMALL, 4, "km/h");
	w.OutputString(VT_ID_WIDTH_LABEL, 40, 16, VT_ID_FONT_SMALL, 5, "Width");
	w.OutputNumber(VT_ID_WIDTH, 40, 16, VT_ID_FONT_SMALL, VT_ID_WIDTH_VAR);	// "999.9" (ft)
	w.NumberVariable(VT_ID_WIDTH_VAR);
	w.OutputString(VT_ID_WIDTH_UNIT, 16, 16, VT_ID_FONT_SMALL, 2, "m");	// "m" / "ft" (§ 26)

	// keys: a fixed label filling each (key code = index + 1). Every key is teal with a white label when off or idle
	// (§ 21.18); a state key's background and label colour show its state (VT_ScanKeys). Two lines (a line feed
	// ends a line, ISO 11783-6): the bench VT draws keys ~65 px wide in the same font, so 8 characters on one line
	// were cut off
	const char* KeyText[VT_KEY_COUNT] = { "Master", "Setup", "Rx", "Auto\nRate", "Home", "Back", "Rx", "Auto\nRate", "Auto\nSec",
		"Cal", "Start", "Lock", "Save", "Rate\nSetup", "PID", "PID 2", "Tank", "More", "Fill", "Reset\nQty", "Reset\nArea", "Yes", "No",
		"Layout", "Output", "Press", "Reset", "Relays", "Re-\nnumber", "Prime", "Offset" };	// Start / Stop: VT_SLOT_KEY_CAL_RUN (both 5 characters)
	for (uint8_t k = 0; k < VT_KEY_COUNT; k++)
	{
		// 12 x 16 (K1): the VT scales the 80 px key down to ~62 px, so 8 x 12 was too small; "Master" (6 x 12 = 72)
		// is the longest line. Key-only fonts (K2a): AgIsoVirtualTerminal scales a font object once, where first
		// drawn. A state key has a white and a black label and shows one through its object pointer (K3); fonts are
		// never changed at run time.
		const uint16_t label = VT_ID_KEY_LABEL_BASE + k;
		if (VT_KeyHasState(k))
		{
			const uint16_t pointer = VT_ID_KEY_POINTER_BASE + k;
			const uint16_t black = VT_ID_KEY_LABEL_BLACK_BASE + k;
			w.Key(VT_ID_KEY_BASE + k, k + 1, pointer, VT_TEAL);
			w.ObjectPointer(pointer, label);	// white on teal to start; the scan switches it
			w.OutputString(black, VT_DESIGNATOR_HEIGHT, VT_DESIGNATOR_HEIGHT, VT_ID_FONT_KEY_BLACK, strlen(KeyText[k]), KeyText[k], VT_CENTRE_MIDDLE);
		}
		else
		{
			w.Key(VT_ID_KEY_BASE + k, k + 1, label, VT_TEAL);
		}
		w.OutputString(label, VT_DESIGNATOR_HEIGHT, VT_DESIGNATOR_HEIGHT, VT_ID_FONT_KEY, strlen(KeyText[k]), KeyText[k], VT_CENTRE_MIDDLE);
	}
	// Home is the top key on every page, the run page included, and Master second where it is shown (§ 21.18 H2, changed
	// 2026-12-13 to match AOG-TaskController's pages). The product and Setup pages have no Back: it went to the run page too
	// (K3, option a)
	const uint16_t RunKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_MASTER, VT_ID_KEY_BASE + VT_KEY_RX_ALL,
		VT_ID_KEY_BASE + VT_KEY_AUTO_RATE, VT_ID_KEY_BASE + VT_KEY_AUTO_SEC, VT_ID_KEY_BASE + VT_KEY_SETUP };
	// the product page: Home, then Master as the run page (user 2026-12-06: with one product it is the main page)
	const uint16_t ProductKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_MASTER, VT_ID_KEY_BASE + VT_KEY_RX,
		VT_ID_KEY_BASE + VT_KEY_AUTO, VT_ID_KEY_BASE + VT_KEY_TANK, VT_ID_KEY_BASE + VT_KEY_PSETUP };	// + / - are buttons beside PWM output (§ 21.18 P1); Tank (§ 23)
	const uint16_t SetupKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_CAL, VT_ID_KEY_BASE + VT_KEY_SECTIONS,
		VT_ID_KEY_BASE + VT_KEY_PRESSURE, VT_ID_KEY_BASE + VT_KEY_PRIME };	// P5 D2 (Relays on Layout); § 24 U1, VT_Pressure_Design.md § 3.6, ISOBUS_Relay_Types_Design.md, Prime_Isobus_Design.md V5
	// ISOBUS_Relay_Types_Design.md § 4.3: as the Pressure page, Save keeps the staged values, Home or Back drops them
	const uint16_t RelaysKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_CAL_SAVE, VT_ID_KEY_BASE + VT_KEY_RENUMBER,
		VT_ID_KEY_BASE + VT_KEY_RESET, VT_ID_KEY_BASE + VT_KEY_BACK };
	// VT_Pressure_Design.md § 3.7: Save keeps the staged values; Home or Back without Save drops them
	const uint16_t PressureKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_CAL_SAVE, VT_ID_KEY_BASE + VT_KEY_BACK };
	const uint16_t SectionsKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_OUTPUT, VT_ID_KEY_BASE + VT_KEY_RELAYS,
		VT_ID_KEY_BASE + VT_KEY_OFFSET, VT_ID_KEY_BASE + VT_KEY_BACK };	// the Layout page (P5 D3; Offset P6 D)
	const uint16_t BackKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_BACK };
	const uint16_t ResetKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_RESET, VT_ID_KEY_BASE + VT_KEY_BACK };	// PID, PID 2, More
	const uint16_t SetKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_CAL, VT_ID_KEY_BASE + VT_KEY_PID,
		VT_ID_KEY_BASE + VT_KEY_PID2, VT_ID_KEY_BASE + VT_KEY_MORE, VT_ID_KEY_BASE + VT_KEY_BACK };	// More (§ 23 V6)
	const uint16_t TankKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_FILL, VT_ID_KEY_BASE + VT_KEY_RESET_QTY,
		VT_ID_KEY_BASE + VT_KEY_RESET_AREA, VT_ID_KEY_BASE + VT_KEY_BACK };
	const uint16_t ConfirmKeys[] = { VT_ID_KEY_BASE + VT_KEY_YES, VT_ID_KEY_BASE + VT_KEY_NO };
	const uint16_t CalKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_CAL_LOCK, VT_ID_KEY_BASE + VT_KEY_CAL_SAVE,
		VT_ID_KEY_BASE + VT_KEY_BACK };
	const uint16_t CalOKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_CAL_RUN, VT_ID_KEY_BASE + VT_KEY_BACK };
	w.SoftKeyMask(VT_ID_SKM_RUN, RunKeys, 6);
	w.SoftKeyMask(VT_ID_SKM_PRODUCT, ProductKeys, 6);
	const uint16_t FanKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_PSETUP };	// Fan_Monitor_Design.md
	w.SoftKeyMask(VT_ID_SKM_PRODUCT_FAN, FanKeys, 2);
	w.SoftKeyMask(VT_ID_SKM_PSET_FAN, BackKeys, 2);		// a fan's settings: no Cal, PID, PID 2 or More
	w.SoftKeyMask(VT_ID_SKM_SETUP, SetupKeys, sizeof(SetupKeys) / sizeof(SetupKeys[0]));	// 5 since P5 D2 (6 read past the list: "RC 0")
	w.SoftKeyMask(VT_ID_SKM_RELAYS, RelaysKeys, 5);
	// P5 R8 / R9: Save keeps the staged rows, Home or Back drops them (as the Relays page); More with 5-6 products
	const uint16_t OutputKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_CAL_SAVE, VT_ID_KEY_BASE + VT_KEY_RESET,
		VT_ID_KEY_BASE + VT_KEY_BACK };
	w.SoftKeyMask(VT_ID_SKM_OUTPUT, OutputKeys, 4);
	const uint16_t OutputMoreKeys[] = { VT_ID_KEY_BASE + VT_KEY_HOME, VT_ID_KEY_BASE + VT_KEY_CAL_SAVE, VT_ID_KEY_BASE + VT_KEY_RESET,
		VT_ID_KEY_BASE + VT_KEY_MORE, VT_ID_KEY_BASE + VT_KEY_BACK };
	w.SoftKeyMask(VT_ID_SKM_OUTPUT_MORE, OutputMoreKeys, 5);
	w.SoftKeyMask(VT_ID_SKM_PRESSURE, PressureKeys, 3);
	w.SoftKeyMask(VT_ID_SKM_PRIME, PressureKeys, 3);	// Prime_Isobus_Design.md V4: Home, Save, Back, as the Pressure page
	w.SoftKeyMask(VT_ID_SKM_SECTIONS, SectionsKeys, 5);
	w.SoftKeyMask(VT_ID_SKM_OFFSET, PressureKeys, 3);	// P6 D: Home, Save, Back
	w.SoftKeyMask(VT_ID_SKM_PSET, SetKeys, 6);
	w.SoftKeyMask(VT_ID_SKM_TANK, TankKeys, 5);
	w.SoftKeyMask(VT_ID_SKM_MORE, ResetKeys, 3);
	w.SoftKeyMask(VT_ID_SKM_CONFIRM, ConfirmKeys, 2);
	w.SoftKeyMask(VT_ID_SKM_PID, ResetKeys, 3);
	w.SoftKeyMask(VT_ID_SKM_CAL, CalKeys, 4);
	w.SoftKeyMask(VT_ID_SKM_CALO, CalOKeys, 3);

	// product page (the selected product), § 23 V1: Actual, Target, the Tank and Area buttons (RC's main screen), the
	// tank bar, the PWM line (manual only). The status (old State + Rx lines) is in the message bar (V4); the base
	// rate input is on the product settings page (V6).
	const char* PLabel[VT_P_LINES] = { "Actual", "Target", "PWM output" };	// shows the live PWM in auto too (user 2026-11-30)
	VT_Child page[40];
	n = 0;
	page[n++] = { VT_ID_P_TITLE, 0, 10 };
	// five lines evenly spaced beside the tank bar (user 2026-11-30): values at y 60, 107, 154, 201, 248 (47 apart), so
	// the last line's - / + end at y 274 with the bar. Buttons sit 7 above their value line, the PWM line's container 8.
	page[n++] = { VT_ID_P_LABEL_BASE + 0, 5, 60 };
	// read-only values: a 1 px frame just before each (§ 21.17); 16 px left of the other pages (x 184 / 304) so
	// "Imp Gal/ac" ends at 424, clear of the tank bar (436)
	page[n++] = { VT_ID_FFRAME_110, 184 - VT_FRAME, 60 - VT_FRAME };
	page[n++] = { VT_ID_P_ACTUAL, 184, 60 };
	page[n++] = { VT_ID_P_ACTUAL_UNIT, 304, 60 };
	// Fan_Monitor_Design.md: everything after Actual in one container from y 32 (the bar's %), hidden for a fan
	page[n++] = { VT_ID_P_RATE_C, 0, 32 };
	// the run page's sections, speed / width line and pressure, the same objects at the same places (user 2026-12-06:
	// with one product the product page is the main page); VT_ScanFooter updates them on either page
	for (uint8_t s = 0; s < VT_SECTIONS; s++) page[n++] = { static_cast<uint16_t>(VT_ID_SECTION_CONTAINER_BASE + s), VT_SectionX(VT_SECTIONS, s), VT_SECTION_Y };
	page[n++] = { VT_ID_SPEED_LABEL, 5, 410 };
	page[n++] = { VT_ID_SPEED, 49, 410 };
	page[n++] = { VT_ID_SPEED_UNIT, 85, 410 };
	page[n++] = { VT_ID_WIDTH_LABEL, 137, 410 };
	page[n++] = { VT_ID_WIDTH, 189, 410 };
	page[n++] = { VT_ID_WIDTH_UNIT, 233, 410 };
	page[n++] = { VT_ID_PRESSURE, VT_PRESSURE_X, 408 };
	page[n++] = { VT_ID_PRIME_C, VT_PRIME_X, VT_PRIME_Y };	// Prime_Isobus_Design.md § 4a: as the run page
	page[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_PRODUCT, VT_ID_SKM_PRODUCT, page, n);
	// the rate lines, at their page positions less 32
	const VT_Child rateLines[] = {
		{ VT_ID_P_LABEL_BASE + 1, 5, 107 - 32 },
		{ VT_ID_FFRAME_110, 184 - VT_FRAME, 107 - VT_FRAME - 32 },
		{ VT_ID_P_TARGET, 184, 107 - 32 },
		{ VT_ID_P_TARGET_UNIT, 304, 107 - 32 },
		{ VT_ID_P_TANK_BTN, 5, 147 - 32 },
		{ VT_ID_FFRAME_110, 184 - VT_FRAME, 154 - VT_FRAME - 32 },
		{ VT_ID_P_TANK, 184, 154 - 32 },
		{ VT_ID_P_TANK_UNIT, 304, 154 - 32 },
		{ VT_ID_P_AREA_BTN, 5, 194 - 32 },
		{ VT_ID_FFRAME_110, 184 - VT_FRAME, 201 - VT_FRAME - 32 },
		{ VT_ID_P_AREA, 184, 201 - 32 },
		{ VT_ID_P_AREA_UNIT, 304, 201 - 32 },
		// tank bar, vertical down the right edge beside the value lines (user 2026-11-30): frame y 54-274, the % centred above it
		{ VT_ID_BFRAME_BAR, 436, 54 - 32 },		// to the mask's right edge (480): room for - / + beside it
		{ VT_ID_P_BAR, 438, 56 - 32 },
		{ VT_ID_P_BAR_EMPTY, 438, 56 - 32 },	// after the fill: drawn over it
		{ VT_ID_P_BAR_PCT, 432, 0 },			// "62%" as one centred text, 48 wide over the 44 wide bar
		{ VT_ID_P_PWM_CONTAINER, 0, 240 - 32 } };	// value line y 248
	w.Container(VT_ID_P_RATE_C, VT_MASK_SIZE, 290 - 32, rateLines, 17);
	w.OutputString(VT_ID_P_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, TC_NameLength + 3, "", VT_CENTRE_MIDDLE);	// "1. " + name
	for (uint8_t k = 0; k < VT_P_LINES; k++)
	{
		uint16_t font = (k == 2) ? VT_ID_FONT_PWM : VT_ID_FONT_NORMAL;	// PWM line: its own font, always black
		w.OutputString(VT_ID_P_LABEL_BASE + k, 176, 20, font, strlen(PLabel[k]), PLabel[k]);
	}
	w.OutputNumber(VT_ID_P_TARGET, 110, 20, VT_ID_FONT_NORMAL, VT_ID_P_TARGET_VAR, 0, 0.1f, 1);	// values framed, transparent (§ 21.17)
	w.NumberVariable(VT_ID_P_TARGET_VAR);
	w.OutputString(VT_ID_P_TARGET_UNIT, 120, 20, VT_ID_FONT_NORMAL, 10, "");
	w.OutputNumber(VT_ID_P_ACTUAL, 110, 20, VT_ID_FONT_NORMAL, VT_ID_P_ACTUAL_VAR, 0, 0.1f, 1);
	w.NumberVariable(VT_ID_P_ACTUAL_VAR);
	w.OutputString(VT_ID_P_ACTUAL_UNIT, 120, 20, VT_ID_FONT_NORMAL, 10, "");
	// Tank and Area: teal buttons (as the name buttons), touch switches what they show (RC's main screen)
	w.Button(VT_ID_P_TANK_BTN, 170, 34, VT_KEYCODE_P_TANK, VT_ID_P_TANK_LABEL, 6, 7, VT_ID_BFRAME_WIDE, VT_TEAL);
	w.OutputString(VT_ID_P_TANK_LABEL, 156, 20, VT_ID_FONT_BUTTON, 12, "");
	w.OutputNumber(VT_ID_P_TANK, 110, 20, VT_ID_FONT_NORMAL, VT_ID_P_TANK_VAR, 0, 0.1f, 1);
	w.NumberVariable(VT_ID_P_TANK_VAR);
	w.OutputString(VT_ID_P_TANK_UNIT, 96, 20, VT_ID_FONT_NORMAL, 8, "");
	w.Button(VT_ID_P_AREA_BTN, 170, 34, VT_KEYCODE_P_AREA, VT_ID_P_AREA_LABEL, 6, 7, VT_ID_BFRAME_WIDE, VT_TEAL);
	w.OutputString(VT_ID_P_AREA_LABEL, 156, 20, VT_ID_FONT_BUTTON, 12, "");
	w.OutputNumber(VT_ID_P_AREA, 110, 20, VT_ID_FONT_NORMAL, VT_ID_P_AREA_VAR, 0, 0.01f, 2);
	w.NumberVariable(VT_ID_P_AREA_VAR);
	w.OutputString(VT_ID_P_AREA_UNIT, 40, 20, VT_ID_FONT_NORMAL, 2, "ha");
	// tank bar: a frame, and inside it a fill whose width follows the level (Change Size); no outline (all sides suppressed)
	w.Rectangle(VT_ID_P_BAR, VT_BAR_WIDTH, VT_BAR_HEIGHT, VT_ID_LINE_BLACK, VT_ID_FILL_BAR, 0x0F);
	w.Rectangle(VT_ID_P_BAR_EMPTY, VT_BAR_WIDTH, VT_BAR_HEIGHT, VT_ID_LINE_BLACK, VT_ID_FILL_BAR_EMPTY, 0x0F);	// empty until the scan sizes it
	w.FillAttributes(VT_ID_FILL_BAR_EMPTY, VT_SILVER);
	w.OutputString(VT_ID_P_BAR_PCT, 48, 20, VT_ID_FONT_NORMAL, 4, "", VT_CENTRE_MIDDLE);	// "100%" fits
	// the PWM line in a container, always shown; - / + active in both modes (V4)
	const VT_Child pwmLine[] = {
		{ VT_ID_P_LABEL_BASE + 2, 5, 8 },
		{ VT_ID_FFRAME_PWM, 184 - VT_FRAME, 8 - VT_FRAME },	// its own frame, always black
		{ VT_ID_P_PWM, 184, 8 },	// 60 wide, left edge under the Area value (user 2026-12-06)
		{ VT_ID_P_PWM_UNIT, 250, 8 },
		{ VT_ID_P_MINUS, 268, 2 },	// beside PWM output (§ 21.18 P2), 60 x 44 (user 2026-12-18), 12 apart
		{ VT_ID_P_PLUS, 340, 2 } };
	w.Container(VT_ID_P_PWM_CONTAINER, VT_MASK_SIZE, 48, pwmLine, 6);	// always shown; page y 240-288, inside the rate block (to 290)
	// operator rate in tenths per ha, 0 - 10,000,000 (TC_MaxOperatorRate); on the product settings page now (V6)
	w.InputNumber(VT_ID_P_OPRATE, 110, 24, VT_ID_FONT_NORMAL, VT_ID_P_OPRATE_VAR, 0, 100000000UL, 0.1f, 1);
	w.NumberVariable(VT_ID_P_OPRATE_VAR);
	w.OutputNumber(VT_ID_P_PWM, 60, 20, VT_ID_FONT_PWM, VT_ID_P_PWM_VAR, -100, 1.0f, 0);
	w.NumberVariable(VT_ID_P_PWM_VAR);
	w.OutputString(VT_ID_P_PWM_UNIT, 24, 20, VT_ID_FONT_PWM, 1, "%");
	// + / - (§ 21.18 P2): teal buttons with the edge, the sign centred on the face (58 x 42 above the 2 px edge);
	// pressed / still held / released as the old soft keys, so hold-to-repeat works as before
	w.Button(VT_ID_P_MINUS, 60, 44, VT_KEYCODE_P_MINUS, VT_ID_P_MINUS_LABEL, 0, 0, VT_ID_BFRAME_PM, VT_TEAL);
	w.OutputString(VT_ID_P_MINUS_LABEL, 58, 42, VT_ID_FONT_BUTTON_LARGE, 1, "-", VT_CENTRE_MIDDLE);
	w.Button(VT_ID_P_PLUS, 60, 44, VT_KEYCODE_P_PLUS, VT_ID_P_PLUS_LABEL, 0, 0, VT_ID_BFRAME_PM, VT_TEAL);
	w.OutputString(VT_ID_P_PLUS_LABEL, 58, 42, VT_ID_FONT_BUTTON_LARGE, 1, "+", VT_CENTRE_MIDDLE);

	// tank page (§ 23 V5, from the product page's Tank key): In tank (input), Tank size, Applied, Area applied;
	// label at x 5, value at x 200, a line every 44 from y 56
	const char* TLabel[4] = { "In tank", "Tank size", "Applied", "Area applied" };
	VT_Child tank[1 + 4 + 4 * 3 + 1];
	n = 0;
	tank[n++] = { VT_ID_T_TITLE, 0, 8 };
	for (uint8_t i = 0; i < 4; i++) tank[n++] = { static_cast<uint16_t>(VT_ID_T_LABEL_BASE + i), 5, static_cast<int16_t>(60 + 44 * i) };
	tank[n++] = { VT_ID_FRAME_28, 200 - VT_FRAME, 54 - VT_FRAME };
	tank[n++] = { VT_ID_T_LEFT, 200, 54 };
	tank[n++] = { VT_ID_T_UNIT_BASE + 0, 320, 60 };
	tank[n++] = { VT_ID_FRAME_28, 200 - VT_FRAME, 98 - VT_FRAME };	// an input as In tank (user 2026-12-06)
	tank[n++] = { VT_ID_T_SIZE, 200, 98 };
	tank[n++] = { VT_ID_T_UNIT_BASE + 1, 320, 104 };
	tank[n++] = { VT_ID_FFRAME_110, 200 - VT_FRAME, 148 - VT_FRAME };
	tank[n++] = { VT_ID_T_APPLIED, 200, 148 };
	tank[n++] = { VT_ID_T_UNIT_BASE + 2, 320, 148 };
	tank[n++] = { VT_ID_FFRAME_110, 200 - VT_FRAME, 192 - VT_FRAME };
	tank[n++] = { VT_ID_T_AREA, 200, 192 };
	tank[n++] = { VT_ID_T_UNIT_BASE + 3, 320, 192 };
	tank[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_TANK, VT_ID_SKM_TANK, tank, n);
	w.OutputString(VT_ID_T_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, TC_NameLength + 6, "", VT_CENTRE_MIDDLE);	// "<name>: tank"
	for (uint8_t i = 0; i < 4; i++) w.OutputString(VT_ID_T_LABEL_BASE + i, 180, 20, VT_ID_FONT_NORMAL, strlen(TLabel[i]), TLabel[i]);
	w.InputNumber(VT_ID_T_LEFT, 110, 28, VT_ID_FONT_NORMAL, VT_ID_T_LEFT_VAR, 0, 10000000UL, 0.1f, 1);	// 0 - 1,000,000 (TC_MaxTank)
	w.NumberVariable(VT_ID_T_LEFT_VAR);
	w.InputNumber(VT_ID_T_SIZE, 110, 28, VT_ID_FONT_NORMAL, VT_ID_T_SIZE_VAR, 0, 10000000UL, 0.1f, 1);	// 0 - 1,000,000 (TC_MaxTank)
	w.NumberVariable(VT_ID_T_SIZE_VAR);
	w.OutputNumber(VT_ID_T_APPLIED, 110, 20, VT_ID_FONT_NORMAL, VT_ID_T_APPLIED_VAR, 0, 0.1f, 1);
	w.NumberVariable(VT_ID_T_APPLIED_VAR);
	w.OutputNumber(VT_ID_T_AREA, 110, 20, VT_ID_FONT_NORMAL, VT_ID_T_AREA_VAR, 0, 0.01f, 2);
	w.NumberVariable(VT_ID_T_AREA_VAR);
	for (uint8_t i = 0; i < 3; i++) w.OutputString(VT_ID_T_UNIT_BASE + i, 96, 20, VT_ID_FONT_NORMAL, 8, "");
	w.OutputString(VT_ID_T_UNIT_BASE + 3, 40, 20, VT_ID_FONT_NORMAL, 2, "ha");

	// Yes / No page (§ 23 Q7): a question in two centred lines; Yes does VT_ConfirmAction, both go back
	const VT_Child confirm[] = {
		{ VT_ID_Q_TITLE, 0, 160 },
		{ VT_ID_Q_LINE2, 0, 190 },
		{ VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y } };
	w.DataMask(VT_ID_MASK_CONFIRM, VT_ID_SKM_CONFIRM, confirm, 3);
	w.OutputString(VT_ID_Q_TITLE, VT_MASK_SIZE, 20, VT_ID_FONT_NORMAL, 24, "", VT_CENTRE_MIDDLE);	// "Reset applied quantity" / "Reset applied area"
	w.OutputString(VT_ID_Q_LINE2, VT_MASK_SIZE, 20, VT_ID_FONT_NORMAL, TC_NameLength + 5, "", VT_CENTRE_MIDDLE);	// "for <name>?"

	// setup page: label at x 5, value at x 220, a line every 40 from y 70; hint under them
	const char* SLabel[VT_S_LINES] = { "Firmware", "Module", "Description", "Units", "Pressure unit" };
	VT_Child setup[2 + 2 * VT_S_LINES + 2 + VT_S_LINES + 3];	// + a frame per value (§ 21.17), + Message beep
	n = 0;
	setup[n++] = { VT_ID_S_TITLE, 0, 10 };
	// labels every 40 from y 70; the Pressure unit line after Units' "In use" line (y 256 + 6)
	for (uint8_t k = 0; k < VT_S_LINES; k++) setup[n++] = { static_cast<uint16_t>(VT_ID_S_LABEL_BASE + k), 5, static_cast<int16_t>(k < 4 ? 70 + 40 * k : 262) };
	setup[n++] = { VT_ID_FFRAME_120, 220 - VT_FRAME, 70 - VT_FRAME };
	setup[n++] = { VT_ID_S_FIRMWARE, 220, 70 };
	setup[n++] = { VT_ID_FFRAME_120, 220 - VT_FRAME, 110 - VT_FRAME };
	setup[n++] = { VT_ID_S_MODULE, 220, 110 };
	setup[n++] = { VT_ID_FRAME_LIST, 220 - VT_FRAME, 144 - VT_FRAME };	// an input (user 2026-12-22), as the lists under it
	setup[n++] = { VT_ID_S_DESCRIPTION, 220, 144 };
	// § 26 V6: Units list (input box look, as the product settings lists) and what is in use under it
	setup[n++] = { VT_ID_FRAME_LIST, 220 - VT_FRAME, 184 - VT_FRAME };
	setup[n++] = { VT_ID_S_UNITS, 220, 184 };
	setup[n++] = { VT_ID_S_UNITS_INUSE, 220, 220 };
	// VT_Pressure_Design.md § 3.6: Pressure unit list
	setup[n++] = { VT_ID_FRAME_LIST, 220 - VT_FRAME, 256 - VT_FRAME };
	setup[n++] = { VT_ID_S_PUNIT, 220, 256 };
	// Message beep (Rx_HandBack_vs_OffMap_Design.md § 7.4; user 2026-12-12: one setting for the board, so here, not
	// on each product's More page): a note's beep and a refusal's two
	setup[n++] = { VT_ID_SET_TONE_LABEL, 5, 306 };
	setup[n++] = { VT_ID_SET_TONE, 220, 300 - VT_FRAME };	// on / off button
	setup[n++] = { VT_ID_S_HINT, 5, 354 };
	setup[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_SETUP, VT_ID_SKM_SETUP, setup, n);
	w.OutputString(VT_ID_S_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, 5, "Setup", VT_CENTRE_MIDDLE);
	for (uint8_t k = 0; k < VT_S_LINES; k++) w.OutputString(VT_ID_S_LABEL_BASE + k, 200, 20, VT_ID_FONT_NORMAL, strlen(SLabel[k]), SLabel[k]);
	char firmware[8];
	snprintf(firmware, sizeof(firmware), "%u", InoID);
	w.OutputString(VT_ID_S_FIRMWARE, 120, 20, VT_ID_FONT_NORMAL, strlen(firmware), firmware);
	w.OutputString(VT_ID_S_MODULE, 120, 20, VT_ID_FONT_NORMAL, 3, "");
	w.InputString(VT_ID_S_DESCRIPTION, 200, 28, VT_ID_FONT_NORMAL, 16);	// 16 x 12 px
	const char* Hint = "This terminal sets master, rates, Rx, auto and sections.";
	w.OutputString(VT_ID_S_HINT, 470, 16, VT_ID_FONT_SMALL, strlen(Hint), Hint);
	const char* UnitsItems[TC_UNITS_MODES] = { "Terminal", "Metric", "Imperial" };	// TC_UNITS_* order
	w.InputList(VT_ID_S_UNITS, 200, 28, VT_ID_S_UNITS_VAR, VT_ID_S_UNITS_ITEM_BASE, TC_UNITS_MODES);
	w.NumberVariable(VT_ID_S_UNITS_VAR);
	for (uint8_t i = 0; i < TC_UNITS_MODES; i++) w.OutputString(VT_ID_S_UNITS_ITEM_BASE + i, 200, 24, VT_ID_FONT_NORMAL, strlen(UnitsItems[i]), UnitsItems[i], VT_LEFT_MIDDLE, true, VT_INPUT_FILL);
	w.OutputString(VT_ID_S_UNITS_INUSE, 200, 16, VT_ID_FONT_SMALL, 24, "");	// "In use: ha, km/h, kPa" (8 x 12 font: 25 fit)
	const char* PUnitItems[TC_PRESS_UNITS] = { "Auto", "psi", "kPa", "bar" };	// TC_PRESS_* order
	w.InputList(VT_ID_S_PUNIT, 200, 28, VT_ID_S_PUNIT_VAR, VT_ID_S_PUNIT_ITEM_BASE, TC_PRESS_UNITS);
	w.NumberVariable(VT_ID_S_PUNIT_VAR);
	for (uint8_t i = 0; i < TC_PRESS_UNITS; i++) w.OutputString(VT_ID_S_PUNIT_ITEM_BASE + i, 200, 24, VT_ID_FONT_NORMAL, strlen(PUnitItems[i]), PUnitItems[i], VT_LEFT_MIDDLE, true, VT_INPUT_FILL);

	// product calibration page (§ 20, from the overview): label at x 5, value at x 200 (numbers right-aligned to
	// 310), unit at x 320, a line every 32 from y 48. Runs start and stop on the overview (§ 20.6).
	const char* CLabel[VT_C_LINES] = { "Type", "Step", "Base rate", "Target", "Actual", "PWM output", "Cal PWM",
		"Pulses", "Expected", "Measured", "Meter cal", "New cal" };
	VT_Child cal[2 + VT_C_LINES + 20 + 9];	// + 9 field frames (§ 21.17)
	n = 0;
	cal[n++] = { VT_ID_C_TITLE, 0, 8 };
	for (uint8_t k = 0; k < VT_C_LINES; k++)
	{
		if (k != VT_C_LINE_CALPWM) cal[n++] = { static_cast<uint16_t>(VT_ID_C_LABEL_BASE + k), 5, static_cast<int16_t>(48 + 32 * k) };
	}
	// read-only values: a 1 px frame just before each (§ 21.17)
	cal[n++] = { VT_ID_FFRAME_276, 200 - VT_FRAME, 48 - VT_FRAME };
	cal[n++] = { VT_ID_C_TYPE, 200, 48 };
	cal[n++] = { VT_ID_FFRAME_276, 200 - VT_FRAME, 80 - VT_FRAME };
	cal[n++] = { VT_ID_C_STEP, 200, 80 };
	cal[n++] = { VT_ID_FRAME_24, 200 - VT_FRAME, 110 - VT_FRAME };	// input frames (§ 21.12)
	cal[n++] = { VT_ID_C_RATE, 200, 110 };
	cal[n++] = { VT_ID_C_RATE_UNIT, 320, 112 };
	cal[n++] = { VT_ID_FFRAME_110, 200 - VT_FRAME, 144 - VT_FRAME };
	cal[n++] = { VT_ID_C_TARGET, 200, 144 };
	cal[n++] = { VT_ID_C_TARGET_UNIT, 320, 144 };
	cal[n++] = { VT_ID_FFRAME_110, 200 - VT_FRAME, 176 - VT_FRAME };
	cal[n++] = { VT_ID_C_ACTUAL, 200, 176 };
	cal[n++] = { VT_ID_C_ACTUAL_UNIT, 320, 176 };
	cal[n++] = { VT_ID_FFRAME_110, 200 - VT_FRAME, 208 - VT_FRAME };
	cal[n++] = { VT_ID_C_PWM, 200, 208 };
	cal[n++] = { VT_ID_C_PWM_UNIT, 320, 208 };
	cal[n++] = { VT_ID_C_CALPWM_CONTAINER, 0, 238 - VT_FRAME };
	cal[n++] = { VT_ID_FFRAME_110, 200 - VT_FRAME, 272 - VT_FRAME };
	cal[n++] = { VT_ID_C_PULSES, 200, 272 };
	cal[n++] = { VT_ID_FFRAME_110, 200 - VT_FRAME, 304 - VT_FRAME };
	cal[n++] = { VT_ID_C_EXPECTED, 200, 304 };
	cal[n++] = { VT_ID_C_EXPECTED_UNIT, 320, 304 };
	cal[n++] = { VT_ID_FRAME_24, 200 - VT_FRAME, 334 - VT_FRAME };
	cal[n++] = { VT_ID_C_MEASURED, 200, 334 };
	cal[n++] = { VT_ID_C_MEASURED_UNIT, 320, 336 };
	cal[n++] = { VT_ID_FFRAME_110, 200 - VT_FRAME, 368 - VT_FRAME };
	cal[n++] = { VT_ID_C_CAL, 200, 368 };
	cal[n++] = { VT_ID_FFRAME_110, 200 - VT_FRAME, 400 - VT_FRAME };
	cal[n++] = { VT_ID_C_NEWCAL, 200, 400 };
	cal[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_CAL, VT_ID_SKM_CAL, cal, n);
	w.OutputString(VT_ID_C_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, 10 + TC_NameLength, "", VT_CENTRE_MIDDLE);	// "Calibrate " + the name
	for (uint8_t k = 0; k < VT_C_LINES; k++) w.OutputString(VT_ID_C_LABEL_BASE + k, 180, 20, VT_ID_FONT_NORMAL, strlen(CLabel[k]), CLabel[k]);
	w.OutputString(VT_ID_C_TYPE, 276, 20, VT_ID_FONT_NORMAL, 14, "");
	w.OutputString(VT_ID_C_STEP, 276, 20, VT_ID_FONT_NORMAL, 23, "");
	// Cal PWM (motor types only, as RC): label and input in a container hidden for valve types
	const VT_Child calPwm[] = {
		{ static_cast<uint16_t>(VT_ID_C_LABEL_BASE + VT_C_LINE_CALPWM), 5, 2 + VT_FRAME },
		{ VT_ID_FRAME_24, 200 - VT_FRAME, 0 },
		{ VT_ID_C_CALPWM, 200, VT_FRAME } };
	w.Container(VT_ID_C_CALPWM_CONTAINER, VT_MASK_SIZE, 24 + 2 * VT_FRAME, calPwm, 3);
	w.InputNumber(VT_ID_C_CALPWM, 110, 24, VT_ID_FONT_NORMAL, VT_ID_C_CALPWM_VAR, 0, 255, 1.0f, 0);
	w.NumberVariable(VT_ID_C_CALPWM_VAR);
	w.InputNumber(VT_ID_C_RATE, 110, 24, VT_ID_FONT_NORMAL, VT_ID_P_OPRATE_VAR, 0, 100000000UL, 0.1f, 1);	// the product page's base rate
	w.OutputString(VT_ID_C_RATE_UNIT, 120, 20, VT_ID_FONT_NORMAL, 10, "");
	w.OutputNumber(VT_ID_C_TARGET, 110, 20, VT_ID_FONT_NORMAL, VT_ID_C_TARGET_VAR, 0, 0.01f, 2);
	w.NumberVariable(VT_ID_C_TARGET_VAR);
	w.OutputString(VT_ID_C_TARGET_UNIT, 132, 20, VT_ID_FONT_NORMAL, 11, "");
	w.OutputNumber(VT_ID_C_ACTUAL, 110, 20, VT_ID_FONT_NORMAL, VT_ID_C_ACTUAL_VAR, 0, 0.01f, 2);
	w.NumberVariable(VT_ID_C_ACTUAL_VAR);
	w.OutputString(VT_ID_C_ACTUAL_UNIT, 132, 20, VT_ID_FONT_NORMAL, 11, "");
	w.OutputNumber(VT_ID_C_PWM, 110, 20, VT_ID_FONT_NORMAL, VT_ID_C_PWM_VAR, -100, 1.0f, 0);
	w.NumberVariable(VT_ID_C_PWM_VAR);
	w.OutputString(VT_ID_C_PWM_UNIT, 24, 20, VT_ID_FONT_NORMAL, 1, "%");
	w.OutputNumber(VT_ID_C_PULSES, 110, 20, VT_ID_FONT_NORMAL, VT_ID_C_PULSES_VAR, 0, 1.0f, 0);
	w.NumberVariable(VT_ID_C_PULSES_VAR);
	w.OutputNumber(VT_ID_C_EXPECTED, 110, 20, VT_ID_FONT_NORMAL, VT_ID_C_EXPECTED_VAR, 0, 0.01f, 2);
	w.NumberVariable(VT_ID_C_EXPECTED_VAR);
	w.OutputString(VT_ID_C_EXPECTED_UNIT, 96, 20, VT_ID_FONT_NORMAL, 7, "");
	w.InputNumber(VT_ID_C_MEASURED, 110, 24, VT_ID_FONT_NORMAL, VT_ID_C_MEASURED_VAR, 0, 10000000UL, 0.01f, 2);	// TC_CalMaxMeasured
	w.NumberVariable(VT_ID_C_MEASURED_VAR);
	w.OutputString(VT_ID_C_MEASURED_UNIT, 96, 20, VT_ID_FONT_NORMAL, 7, "");
	w.OutputNumber(VT_ID_C_CAL, 110, 20, VT_ID_FONT_NORMAL, VT_ID_C_CAL_VAR, 0, 0.01f, 2);
	w.NumberVariable(VT_ID_C_CAL_VAR);
	w.OutputNumber(VT_ID_C_NEWCAL, 110, 20, VT_ID_FONT_NORMAL, VT_ID_C_NEWCAL_VAR, 0, 0.01f, 2);
	w.NumberVariable(VT_ID_C_NEWCAL_VAR);

	// calibration overview (§ 20.6, Setup page Cal): a row per product as RC's calibration form. Name button
	// (opens the product calibration page) at 2, Cal button (selects it) at 124, then Step, Actual (/min),
	// Pulses, Expected in the small font; rows y 78 + 45 r as the run page; test speed under them
	const uint8_t OCount = 1 + 6 + VT_ROWS + 5;	// title, heads, rows, speed label / frame / input / unit, message
	VT_Child over[OCount];
	n = 0;
	over[n++] = { VT_ID_O_TITLE, 0, 8 };
	const char* OHeads[6] = { "Product", "Cal", "Step", "Actual/min", "Pulses", "Expected" };
	const int16_t OHeadX[6] = { 5, 124, 166, 236, 320, 400 };
	for (uint8_t i = 0; i < 6; i++) over[n++] = { static_cast<uint16_t>(VT_ID_O_HEAD_BASE + i), OHeadX[i], 55 };
	for (uint8_t r = 0; r < VT_ROWS; r++) over[n++] = { static_cast<uint16_t>(VT_ID_O_ROW_BASE + 20 * r + VT_O_CONTAINER), 0, static_cast<int16_t>(78 + 45 * r) };
	over[n++] = { VT_ID_O_SPEED_LABEL, 5, 360 };
	over[n++] = { VT_ID_FRAME_24, 200 - VT_FRAME, 356 - VT_FRAME };	// input frame (§ 21.12)
	over[n++] = { VT_ID_C_SPEED, 200, 356 };
	over[n++] = { VT_ID_C_SPEED_UNIT, 320, 360 };
	over[n++] = { VT_ID_MESSAGE_BAR, 0, VT_MESSAGE_BAR_Y };
	w.DataMask(VT_ID_MASK_CALO, VT_ID_SKM_CALO, over, n);
	w.OutputString(VT_ID_O_TITLE, VT_MASK_SIZE, 30, VT_ID_FONT_LARGE, 11, "Calibration", VT_CENTRE_MIDDLE);
	for (uint8_t i = 0; i < 6; i++)
	{
		uint8_t justify = (i >= 3) ? VT_RIGHT_MIDDLE : VT_LEFT_MIDDLE;	// over the right-aligned numbers
		uint16_t width = (i >= 3) ? 80 : 60;	// "Actual/min" is 10 characters = 80
		w.OutputString(VT_ID_O_HEAD_BASE + i, width, 16, VT_ID_FONT_SMALL, strlen(OHeads[i]), OHeads[i], justify);
	}
	for (uint8_t r = 0; r < VT_ROWS; r++)
	{
		uint16_t base = VT_ID_O_ROW_BASE + 20 * r;
		const VT_Child row[] = {
			{ static_cast<uint16_t>(base + VT_O_NAME_BUTTON), 2, 2 },
			{ static_cast<uint16_t>(base + VT_O_CAL_CONTAINER), 124, 2 },
			{ static_cast<uint16_t>(base + VT_O_STEP), 166, 12 },
			{ static_cast<uint16_t>(base + VT_O_ACTUAL), 236, 12 },
			{ static_cast<uint16_t>(base + VT_O_PULSES), 320, 12 },
			{ static_cast<uint16_t>(base + VT_O_EXPECTED), 400, 12 } };
		w.Container(base + VT_O_CONTAINER, VT_MASK_SIZE, 40, row, 6);
		char name[10];
		snprintf(name, sizeof(name), "Product %u", r + 1);
		w.Button(base + VT_O_NAME_BUTTON, 118, 36, VT_KEYCODE_O_NAME_BASE + r, base + VT_O_NAME, 3, 7, VT_ID_BFRAME_NAME, VT_TEAL);	// as the run page (§ 21.17)
		w.OutputString(base + VT_O_NAME, 110, 20, VT_ID_FONT_BUTTON, 9, name);
		const VT_Child calSel[] = { { static_cast<uint16_t>(base + VT_O_CAL_BUTTON), 0, 0 } };
		w.Container(base + VT_O_CAL_CONTAINER, 36, 36, calSel, 1);
		w.Button(base + VT_O_CAL_BUTTON, 36, 36, VT_KEYCODE_O_CAL_BASE + r, base + VT_O_CAL_RECT, 4, 4, VT_ID_BFRAME_CAL);
		w.Rectangle(base + VT_O_CAL_RECT, 28, 28, VT_ID_LINE_BLACK, base + VT_O_CAL_FILL);
		w.FillAttributes(base + VT_O_CAL_FILL, VT_SILVER);
		w.OutputString(base + VT_O_STEP, 68, 16, VT_ID_FONT_SMALL, 8, "");
		w.OutputNumber(base + VT_O_ACTUAL, 80, 16, VT_ID_FONT_SMALL, base + VT_O_ACTUAL_VAR, 0, 0.01f, 2);
		w.NumberVariable(base + VT_O_ACTUAL_VAR);
		w.OutputNumber(base + VT_O_PULSES, 80, 16, VT_ID_FONT_SMALL, base + VT_O_PULSES_VAR, 0, 1.0f, 0);
		w.NumberVariable(base + VT_O_PULSES_VAR);
		w.OutputNumber(base + VT_O_EXPECTED, 80, 16, VT_ID_FONT_SMALL, base + VT_O_EXPECTED_VAR, 0, 0.01f, 2);
		w.NumberVariable(base + VT_O_EXPECTED_VAR);
	}
	w.OutputString(VT_ID_O_SPEED_LABEL, 180, 20, VT_ID_FONT_NORMAL, 10, "Test speed");
	w.InputNumber(VT_ID_C_SPEED, 110, 24, VT_ID_FONT_NORMAL, VT_ID_C_SPEED_VAR, 1, 400, 0.1f, 1);	// km/h or mph (§ 26): the board checks 0.5 - 40.0 km/h
	w.NumberVariable(VT_ID_C_SPEED_VAR);
	w.OutputString(VT_ID_C_SPEED_UNIT, 60, 20, VT_ID_FONT_NORMAL, 4, "km/h");

	VT_BuildProductSettings();
	VT_BuildSections();
	VT_BuildPressure();		// VT_Pressure_Design.md § 3.7
	VT_BuildRelays();		// ISOBUS_Relay_Types_Design.md § 4.3
	VT_BuildOffset();	// P6 D
	VT_BuildPrime();		// Prime_Isobus_Design.md V4
	VT_BuildOutput();		// P5 E2

	snprintf(VT_Label, sizeof(VT_Label), "RC%05lX", (unsigned long)(VT_CRC32(VT_Pool) & 0xFFFFF));
}

// ---- live values ----

void VT_SetSlot(uint8_t slot, uint16_t id, uint8_t length)
{
	VT_Str[slot].ID = id;
	VT_Str[slot].Length = length;
	VT_Str[slot].Want[0] = 0;
	VT_Str[slot].SentValid = false;
	VT_Str[slot].Centred = false;
}

FLASHMEM void VT_InitSlots()
{
	VT_SetSlot(VT_SLOT_DESIGNATOR, VT_ID_DESIGNATOR, 5);
	VT_Str[VT_SLOT_DESIGNATOR].Centred = true;
	for (uint8_t r = 0; r < VT_ROWS; r++)
	{
		VT_SetSlot(VT_SLOT_UNIT_BASE + r, VT_RowID(r, VT_ROW_UNIT), 11);
		VT_SetSlot(VT_SLOT_STATE_BASE + r, VT_RowID(r, VT_ROW_STATE), 8);
	}
	VT_SetSlot(VT_SLOT_MESSAGE, VT_ID_MESSAGE, VT_MESSAGE_LENGTH);
	VT_SetSlot(VT_SLOT_P_TITLE, VT_ID_P_TITLE, TC_NameLength + 3);	// "1. " before the name
	VT_Str[VT_SLOT_P_TITLE].Centred = true;
	VT_SetSlot(VT_SLOT_P_TARGET_UNIT, VT_ID_P_TARGET_UNIT, 10);
	VT_SetSlot(VT_SLOT_P_ACTUAL_UNIT, VT_ID_P_ACTUAL_UNIT, 10);
	// § 23: Tank / Area buttons, tank page, settings units, More and confirm pages
	VT_SetSlot(VT_SLOT_P_TANK_LABEL, VT_ID_P_TANK_LABEL, 12);
	VT_SetSlot(VT_SLOT_P_TANK_UNIT, VT_ID_P_TANK_UNIT, 8);
	VT_SetSlot(VT_SLOT_P_AREA_LABEL, VT_ID_P_AREA_LABEL, 12);
	VT_SetSlot(VT_SLOT_T_TITLE, VT_ID_T_TITLE, TC_NameLength + 6);
	VT_Str[VT_SLOT_T_TITLE].Centred = true;
	for (uint8_t i = 0; i < 3; i++) VT_SetSlot(VT_SLOT_T_UNIT_BASE + i, VT_ID_T_UNIT_BASE + i, 8);
	VT_SetSlot(VT_SLOT_SET_BASERATE_UNIT, VT_ID_SET_BASERATE_UNIT, 10);
	VT_SetSlot(VT_SLOT_SET_METERCAL_UNIT, VT_ID_SET_METERCAL_UNIT, 8);
	VT_SetSlot(VT_SLOT_ALARM, VT_ID_ALARM_TEXT, VT_MESSAGE_LENGTH);
	VT_SetSlot(VT_SLOT_M_TITLE, VT_ID_M_TITLE, TC_NameLength + 13);
	VT_Str[VT_SLOT_M_TITLE].Centred = true;
	VT_SetSlot(VT_SLOT_Q_LINE1, VT_ID_Q_TITLE, 24);
	VT_Str[VT_SLOT_Q_LINE1].Centred = true;
	VT_SetSlot(VT_SLOT_Q_LINE2, VT_ID_Q_LINE2, TC_NameLength + 5);
	VT_Str[VT_SLOT_Q_LINE2].Centred = true;
	VT_SetSlot(VT_SLOT_S_MODULE, VT_ID_S_MODULE, 3);
	VT_SetSlot(VT_SLOT_S_DESCRIPTION, VT_ID_S_DESCRIPTION, 16);
	VT_SetSlot(VT_SLOT_C_TITLE, VT_ID_C_TITLE, 10 + TC_NameLength);
	VT_Str[VT_SLOT_C_TITLE].Centred = true;
	VT_SetSlot(VT_SLOT_C_TYPE, VT_ID_C_TYPE, 14);
	VT_SetSlot(VT_SLOT_C_STEP, VT_ID_C_STEP, 23);
	VT_SetSlot(VT_SLOT_C_RATE_UNIT, VT_ID_C_RATE_UNIT, 10);
	VT_SetSlot(VT_SLOT_C_TARGET_UNIT, VT_ID_C_TARGET_UNIT, 11);
	VT_SetSlot(VT_SLOT_C_ACTUAL_UNIT, VT_ID_C_ACTUAL_UNIT, 11);
	VT_SetSlot(VT_SLOT_C_EXPECTED_UNIT, VT_ID_C_EXPECTED_UNIT, 7);
	VT_SetSlot(VT_SLOT_C_MEASURED_UNIT, VT_ID_C_MEASURED_UNIT, 7);
	VT_SetSlot(VT_SLOT_KEY_CAL_RUN, VT_ID_KEY_LABEL_BASE + VT_KEY_CAL_RUN, 5);
	VT_Str[VT_SLOT_KEY_CAL_RUN].Centred = true;
	VT_SetSlot(VT_SLOT_KEY_CAL_RUN_BLACK, VT_ID_KEY_LABEL_BLACK_BASE + VT_KEY_CAL_RUN, 5);	// K3: both labels say Start / Stop
	VT_Str[VT_SLOT_KEY_CAL_RUN_BLACK].Centred = true;
	for (uint8_t r = 0; r < VT_ROWS; r++) VT_SetSlot(VT_SLOT_O_STEP_BASE + r, VT_ID_O_ROW_BASE + 20 * r + VT_O_STEP, 8);
	// product names (§ 21 V5): the run page and overview rows have room for 9 characters, the rest for all 12
	for (uint8_t r = 0; r < VT_ROWS; r++)
	{
		VT_SetSlot(VT_SLOT_ROW_NAME_BASE + r, VT_RowID(r, VT_ROW_NAME), 9);
		VT_SetSlot(VT_SLOT_O_NAME_BASE + r, VT_ID_O_ROW_BASE + 20 * r + VT_O_NAME, 9);
	}
	VT_SetSlot(VT_SLOT_SET_TITLE, VT_ID_SET_TITLE, TC_NameLength);
	VT_Str[VT_SLOT_SET_TITLE].Centred = true;
	VT_SetSlot(VT_SLOT_SET_NAME, VT_ID_SET_NAME, TC_NameLength);
	VT_SetSlot(VT_SLOT_SET_MINVALUE_UNIT, VT_ID_SET_MINVALUE_UNIT, 11);
	VT_SetSlot(VT_SLOT_SET_DENSITY_UNIT, VT_ID_SET_DENSITY_UNIT, 8);
	VT_SetSlot(VT_SLOT_SET_STATUS, VT_ID_SET_STATUS, 40);
	VT_SetSlot(VT_SLOT_PID_TITLE, VT_ID_PID_TITLE, 5 + TC_NameLength);
	VT_Str[VT_SLOT_PID_TITLE].Centred = true;
	VT_SetSlot(VT_SLOT_PID2_TITLE, VT_ID_PID2_TITLE, 7 + TC_NameLength);
	VT_Str[VT_SLOT_PID2_TITLE].Centred = true;
	// § 26 V5
	VT_SetSlot(VT_SLOT_SPEED_UNIT, VT_ID_SPEED_UNIT, 4);
	VT_SetSlot(VT_SLOT_WIDTH_UNIT, VT_ID_WIDTH_UNIT, 2);
	VT_SetSlot(VT_SLOT_P_AREA_UNIT, VT_ID_P_AREA_UNIT, 2);
	VT_SetSlot(VT_SLOT_T_AREA_UNIT, VT_ID_T_UNIT_BASE + 3, 2);
	VT_SetSlot(VT_SLOT_C_SPEED_UNIT, VT_ID_C_SPEED_UNIT, 4);
	for (uint8_t i = 0; i < 2; i++) VT_SetSlot(VT_SLOT_W_HEAD_BASE + i, VT_ID_W_HEAD_BASE + i, 9);
	VT_SetSlot(VT_SLOT_W_TOTAL_UNIT, VT_ID_W_TOTAL_UNIT, 2);
	VT_SetSlot(VT_SLOT_S_UNITS_INUSE, VT_ID_S_UNITS_INUSE, 24);
	VT_SetSlot(VT_SLOT_P_BAR_PCT, VT_ID_P_BAR_PCT, 4);
	VT_Str[VT_SLOT_P_BAR_PCT].Centred = true;
	// VT_Pressure_Design.md: the run page's pressure is right-aligned, so its text comes padded at the front (VT_PressureText)
	VT_SetSlot(VT_SLOT_PRESSURE, VT_ID_PRESSURE, 8);
	VT_SetSlot(VT_SLOT_PR_UNIT, VT_ID_PR_UNIT, 3);
	VT_SetSlot(VT_SLOT_PR_NOW, VT_ID_PR_NOW, 10);
	VT_SetSlot(VT_SLOT_RL_NOTE, VT_ID_RL_NOTE, VT_RL_NOTE_LENGTH);
	for (uint8_t i = 0; i < TC_RELAYS; i++)
	{
		VT_SetSlot(VT_SLOT_RL_INV_BASE + i, VT_ID_RL_INV_TEXT_BASE + i, 3);
		VT_Str[VT_SLOT_RL_INV_BASE + i].Centred = true;
	}
	for (uint8_t k = 0; k < 2; k++) VT_SetSlot(VT_SLOT_RL_HINT_BASE + k, VT_ID_RL_HINT_BASE + k, VT_RL_HINT_LENGTH);
	for (uint8_t b = 0; b < VT_OT_BLOCKS; b++)
	{
		VT_SetSlot(VT_SLOT_OT_NAME_BASE + b, VT_ID_OT_NAME_BASE + b, TC_NameLength);	// P5 R6
		VT_SetSlot(VT_SLOT_OT_HOLD_BASE + b, VT_ID_OT_HOLD_TEXT_BASE + b, 17);
		VT_Str[VT_SLOT_OT_HOLD_BASE + b].Centred = true;
	}
	VT_SetSlot(VT_SLOT_OT_NOTE, VT_ID_OT_NOTE, VT_RL_NOTE_LENGTH);
	VT_SetSlot(VT_SLOT_OF_HEAD, VT_ID_OF_HEAD, 10);
	for (uint8_t k = 0; k < TCmaxRates; k++) VT_SetSlot(VT_SLOT_OF_NAME_BASE + k, VT_ID_OF_NAME_BASE + k, TC_NameLength);
	// the on / off buttons' text, centred in 8 characters (user 2026-12-12)
	const uint16_t ToggleText[4] = { VT_ID_SET_DENSITYON_TEXT, VT_ID_SET_ALARM_TEXT, VT_ID_SET_ENABLED_TEXT, VT_ID_SET_TONE_TEXT };
	for (uint8_t i = 0; i < 4; i++)
	{
		VT_SetSlot(VT_SLOT_SET_DENSITYON + i, ToggleText[i], 8);
		VT_Str[VT_SLOT_SET_DENSITYON + i].Centred = true;
	}
	// Prime_Isobus_Design.md V4: the Prime page's on / off buttons and speed units
	VT_SetSlot(VT_SLOT_PM_ENDMOVE, VT_ID_PM_ENDMOVE_TEXT, 8);
	VT_Str[VT_SLOT_PM_ENDMOVE].Centred = true;
	VT_SetSlot(VT_SLOT_PM_SHOW, VT_ID_PM_SHOW_TEXT, 8);
	VT_Str[VT_SLOT_PM_SHOW].Centred = true;
	VT_SetSlot(VT_SLOT_PM_BYPASS, VT_ID_PM_BYPASS_TEXT, 8);
	VT_Str[VT_SLOT_PM_BYPASS].Centred = true;
	VT_SetSlot(VT_SLOT_PM_SPEED_UNIT, VT_ID_PM_UNIT_SPEED, 4);
	VT_SetSlot(VT_SLOT_PM_END_UNIT, VT_ID_PM_UNIT_END, 4);
}

// text longer than the slot's string is cut to it (a centred one would otherwise pad wrongly)
void VT_Want(uint8_t slot, const char* text)
{
	uint8_t max = (VT_Str[slot].Length < VT_MAX_TEXT) ? VT_Str[slot].Length : VT_MAX_TEXT;
	strncpy(VT_Str[slot].Want, text, max);
	VT_Str[slot].Want[max] = 0;
}

// the product's name, or "Product N" when none is set (§ 21)
void VT_NameText(uint8_t r, char* out, size_t size)
{
	if (r < TCmaxRates && TCset.Name[r][0] != 0) snprintf(out, size, "%s", TCset.Name[r]);
	else snprintf(out, size, "Product %u", r + 1);
}

// the product settings and PID pages' numbers are sent again (another product, or a refused change)
void VT_ForgetSettingsSent()
{
	for (uint8_t i = 0; i < VT_SET_SENT_COUNT; i++) VT_SentSet[i] = VT_UNSENT;
	for (uint8_t f = 0; f < VT_PID_FIELDS; f++) VT_SentPid[f] = VT_UNSENT;
	VT_SentPidTimedShown = VT_UNSENT;
	VT_Str[VT_SLOT_SET_NAME].SentValid = false;
}

// the Pressure page's values are sent again (opened, a unit change, or Save shows the values kept)
void VT_ForgetPressureSent()
{
	VT_SentSPUnit = VT_UNSENT;
	VT_SentPrReading = VT_UNSENT;
	for (uint8_t f = 0; f < VT_PR_FIELDS; f++) VT_SentPr[f] = VT_UNSENT;
}

// the Prime page's values are sent again (opened, an edit or Save)
void VT_ForgetPrimeSent()
{
	for (uint8_t f = 0; f < VT_PM_FIELDS; f++) VT_SentPm[f] = VT_UNSENT;
	VT_SentPmEndMove = VT_UNSENT;
	VT_SentPmShow = VT_UNSENT;
	VT_SentPmBypass = VT_UNSENT;
	VT_SentPmEndEnabled = VT_UNSENT;
	VT_SentPmEndColour = VT_UNSENT;
}

// the Offset page's values are sent again (opened or Save)
void VT_ForgetOffsetSent()
{
	for (uint8_t k = 0; k < TCmaxRates; k++)
	{
		VT_SentOf[k] = VT_UNSENT;
		VT_SentOfShown[k] = VT_UNSENT;
	}
}

// the Relays page's values are sent again (opened, Reset, Renumber or Save)
void VT_ForgetRelaysSent()
{
	for (uint8_t i = 0; i < TC_RELAYS; i++)
	{
		VT_SentRlType[i] = VT_UNSENT;
		VT_SentRlSec[i] = VT_UNSENT;
		VT_SentRlSecShown[i] = VT_UNSENT;
		VT_SentRlInv[i] = VT_UNSENT;
		VT_SentRlNum[i] = VT_UNSENT;
	}
}

// the Output page's values are sent again (opened, another view, an edit, Reset or Save); the layout stays
void VT_ForgetOutputValues()
{
	VT_SentOtSkm = VT_UNSENT;
	for (uint8_t b = 0; b < VT_OT_BLOCKS; b++)
	{
		VT_SentOtBlockShown[b] = VT_UNSENT;
		VT_SentOtPKey[b] = VT_UNSENT;
		VT_SentOtPOut[b] = VT_UNSENT;
		VT_SentOtHold[b] = VT_UNSENT;
	}
	for (uint8_t s = 0; s < VT_SECTIONS; s++)
	{
		VT_SentOtHShown[s] = VT_UNSENT;
	}
	for (uint8_t i = 0; i < VT_OT_BLOCKS * VT_SECTIONS; i++)
	{
		VT_SentOtCShown[i] = VT_UNSENT;
		VT_SentOtCOut[i] = VT_UNSENT;
		VT_SentOtCSw[i] = VT_UNSENT;
		VT_SentOtCOutColour[i] = VT_UNSENT;
		VT_SentOtCSwColour[i] = VT_UNSENT;
	}
}

// the Sections page's values are sent again (opened, or a refused change shows the value kept)
void VT_ForgetSectionsSent()
{
	VT_SentWCount = VT_UNSENT;
	VT_SentWHead2Shown = VT_UNSENT;
	VT_SentWTotal = VT_UNSENT;
	for (uint8_t s = 0; s < VT_SECTIONS; s++)
	{
		VT_SentWShown[s] = VT_UNSENT;
		VT_SentWWidth[s] = VT_UNSENT;
	}
}

// ... and the layout too (a pool load: positions and sizes back to the pool's)
void VT_ForgetOutputSent()
{
	VT_ForgetOutputValues();
	for (uint8_t s = 0; s < VT_SECTIONS; s++)
	{
		VT_SentOtHXY[s] = VT_UNSENT;
		VT_OtSizedW[s] = VT_UNSENT;
		VT_OtSizingW[s] = VT_UNSENT;
		VT_OtSizeStep[s] = 0;
	}
	for (uint8_t i = 0; i < VT_OT_BLOCKS * VT_SECTIONS; i++) VT_SentOtCXY[i] = VT_UNSENT;
}

// after a (re)connect: everything is sent again
void VT_ForgetSent()
{
	for (uint8_t r = 0; r < VT_ROWS; r++)
	{
		VT_SentTarget[r] = VT_UNSENT;
		VT_SentActual[r] = VT_UNSENT;
		VT_SentRowShown[r] = VT_UNSENT;
	}
	VT_SentMessageShown = VT_UNSENT;
	VT_SentAlarmShown = VT_UNSENT;
	for (uint8_t r = 0; r < VT_ROWS; r++) VT_SentActualColour[r] = VT_UNSENT;
	VT_SoundOn = false;		// a new VT connection: the tone starts again if an alarm is up
	VT_SoundCount = 0;
	VT_SentPTarget = VT_UNSENT;
	VT_SentPActual = VT_UNSENT;
	VT_SentPOpRate = VT_UNSENT;
	VT_SentPPWM = VT_UNSENT;
	VT_SentPRateShown = VT_UNSENT;
	VT_SentPSkm = VT_UNSENT;
	VT_SentSetSkm = VT_UNSENT;
	VT_SentPMinusEnabled = VT_UNSENT;
	VT_SentPPlusEnabled = VT_UNSENT;
	VT_SentPPmFace = VT_UNSENT;
	VT_SentPPmText = VT_UNSENT;
	VT_SentPTank = VT_UNSENT;
	VT_SentPArea = VT_UNSENT;
	VT_SentPBarWidth = VT_UNSENT;
	VT_SentPBarColour = VT_UNSENT;
	VT_SentTLeft = VT_UNSENT;
	VT_SentTSize = VT_UNSENT;
	VT_SentTApplied = VT_UNSENT;
	VT_SentTArea = VT_UNSENT;
	VT_SentSUnits = VT_UNSENT;
	VT_ForgetSectionsSent();
	VT_ForgetPressureSent();
	VT_ForgetRelaysSent();
	VT_ForgetPrimeSent();
	VT_ForgetOffsetSent();
	VT_ForgetOutputSent();
	VT_SentPrimeShown = VT_UNSENT;
	VT_SentPrimeColour = VT_UNSENT;
	VT_SentPrimeLabel = VT_UNSENT;
	for (uint8_t k = 0; k < VT_KEY_COUNT; k++)
	{
		VT_SentKeyColour[k] = VT_UNSENT;
		VT_SentKeyLabel[k] = VT_UNSENT;
	}
	VT_SentCSpeed = VT_UNSENT;
	VT_SentCTarget = VT_UNSENT;
	VT_SentCActual = VT_UNSENT;
	VT_SentCPWM = VT_UNSENT;
	VT_SentCPulses = VT_UNSENT;
	VT_SentCExpected = VT_UNSENT;
	VT_SentCMeasured = VT_UNSENT;
	VT_SentCCal = VT_UNSENT;
	VT_SentCNewCal = VT_UNSENT;
	VT_SentCCalPWM = VT_UNSENT;
	VT_SentCCalPWMShown = VT_UNSENT;
	for (uint8_t r = 0; r < VT_ROWS; r++)
	{
		VT_SentORowShown[r] = VT_UNSENT;
		VT_SentOCalShown[r] = VT_UNSENT;
		VT_SentOCalColour[r] = VT_UNSENT;
		VT_SentOActual[r] = VT_UNSENT;
		VT_SentOPulses[r] = VT_UNSENT;
		VT_SentOExpected[r] = VT_UNSENT;
	}
	VT_ForgetSettingsSent();
	for (uint8_t s = 0; s < VT_SECTIONS; s++)
	{
		VT_SentSectionShown[s] = VT_UNSENT;
		VT_SentSectionColour[s] = VT_UNSENT;
		VT_SentSectionX[s] = VT_UNSENT;
		VT_SentSectionPX[s] = VT_UNSENT;
	}
	VT_SentSpeed = VT_UNSENT;
	VT_SentWidth = VT_UNSENT;
	for (uint8_t i = 0; i < VT_SLOT_COUNT; i++) VT_Str[i].SentValid = false;
}

uint32_t VT_Tenths(float value)
{
	uint32_t Result = 0;
	if (value > 0.0f)	// also false for NaN
	{
		if (value > 9999999.0f) value = 9999999.0f;
		Result = static_cast<uint32_t>(value * 10.0f + 0.5f);
	}
	return Result;
}

// sensors with units per litre, kg or seed (TC_UnitsPerISO, from the VT's settings)
bool VT_HasUnits(uint8_t r)
{
	return (r < TCmaxRates) && (TCset.UnitsPerISO[r] > 0.0f);
}

// ---- display units (§ 26): the board keeps metric / ISO; values are converted when sent to the VT and read back ----
const float VT_AC_PER_HA = 2.47105f;
const float VT_KMH_PER_MPH = 1.609344f;
const float VT_CM_PER_IN = 2.54f;
const float VT_M_PER_FT = 0.3048f;

// acres: the Setup override, else the terminal's Language Command area units (NoAction / reserved = metric)
bool VT_AreaImperial()
{
	bool Result = (TCun.Mode == TC_UNITS_IMPERIAL);
	if (TCun.Mode == TC_UNITS_TERMINAL)
	{
		Result = (ISOBUSvt->languageCommandInterface.get_commanded_area_units() == isobus::LanguageCommandInterface::AreaUnits::ImperialUS);
	}
	return Result;
}

// mph, inches, feet: the Setup override, else the terminal's distance units
bool VT_DistanceImperial()
{
	bool Result = (TCun.Mode == TC_UNITS_IMPERIAL);
	if (TCun.Mode == TC_UNITS_TERMINAL)
	{
		Result = (ISOBUSvt->languageCommandInterface.get_commanded_distance_units() == isobus::LanguageCommandInterface::DistanceUnits::ImperialUS);
	}
	return Result;
}

// ---- pressure units (VT_Pressure_Design.md § 3.4): stored kPa; Auto = psi with imperial units (§ 26), else kPa ----
const float VT_KPA_PER_PSI = 6.894757f;
const float VT_KPA_PER_BAR = 100.0f;

// Auto: the Setup override (Imperial psi, Metric kPa), else the terminal's own pressure units (user 2026-12-13;
// until then it followed the distance units)
uint8_t VT_PressureUnit()
{
	uint8_t Result = TCset.PressUnit;
	if (Result == TC_PRESS_AUTO)
	{
		bool imperial = (TCun.Mode == TC_UNITS_IMPERIAL);
		if (TCun.Mode == TC_UNITS_TERMINAL)
		{
			imperial = (ISOBUSvt->languageCommandInterface.get_commanded_pressure_units() == isobus::LanguageCommandInterface::PressureUnits::ImperialUS);
		}
		Result = imperial ? TC_PRESS_PSI : TC_PRESS_KPA;
	}
	return Result;
}

// kPa in one display unit
float VT_PressureFactor()
{
	float Result = 1.0f;
	uint8_t unit = VT_PressureUnit();
	if (unit == TC_PRESS_PSI) Result = VT_KPA_PER_PSI;
	else if (unit == TC_PRESS_BAR) Result = VT_KPA_PER_BAR;
	return Result;
}

const char* VT_PressureAbbr()
{
	const char* Result = "kPa";
	uint8_t unit = VT_PressureUnit();
	if (unit == TC_PRESS_PSI) Result = "psi";
	else if (unit == TC_PRESS_BAR) Result = "bar";
	return Result;
}

// "250 kPa", "36 psi", "2.5 bar" (§ 3.4); false = no reading. Width > 0: padded at the front to that width (right-aligned)
bool VT_PressureText(char* out, size_t size, uint8_t width)
{
	float kpa = 0.0f;
	bool Result = TC_PressureKpa(kpa);
	char value[16] = "";
	if (Result)
	{
		float shown = kpa / VT_PressureFactor();
		if (VT_PressureUnit() == TC_PRESS_BAR)
		{
			uint32_t tenths = static_cast<uint32_t>(shown * 10.0f + 0.5f);	// no float printf
			snprintf(value, sizeof(value), "%lu.%lu %s", (unsigned long)(tenths / 10), (unsigned long)(tenths % 10), VT_PressureAbbr());
		}
		else snprintf(value, sizeof(value), "%lu %s", (unsigned long)(shown + 0.5f), VT_PressureAbbr());
	}
	snprintf(out, size, "%*s", width, value);
	return Result;
}

// litres, kg or seeds in one of the product's shown units (stored metric, Units_Plan.md § 9)
float VT_QtyFactor(uint8_t r)
{
	float Result = 1.0f;
	if (r < TCmaxRates) Result = TC_QtyFactor[TC_ShownUnit(r)];
	return Result;
}

// a rate per ha in litres, kg or seeds -> the product's unit per ha or ac, and back
float VT_RateOut(uint8_t r, float IsoPerHa)
{
	float Result = IsoPerHa / VT_QtyFactor(r);
	if (VT_AreaImperial()) Result /= VT_AC_PER_HA;
	return Result;
}

float VT_RateIn(uint8_t r, float Shown)
{
	float Result = Shown * VT_QtyFactor(r);
	if (VT_AreaImperial()) Result *= VT_AC_PER_HA;
	return Result;
}

// calibration amounts (§ 27 V4): a tonne product's in kg (0.01 t = 10 kg was too coarse for a catch), else its own unit
bool VT_CalInKg(uint8_t r)
{
	return (r < TCmaxRates && TC_ShownUnit(r) == TC_QTY_TONNE);
}

float VT_CalFactor(uint8_t r)
{
	return VT_CalInKg(r) ? 1.0f : VT_QtyFactor(r);
}

// a calibration amount (or per minute) in litres, kg or seeds -> the product's unit (kg for tonnes), and back
float VT_AmountOut(uint8_t r, float Iso)
{
	return Iso / VT_CalFactor(r);
}

float VT_AmountIn(uint8_t r, float Shown)
{
	return Shown * VT_CalFactor(r);
}

// meter cal shown = stored x this (Units_Plan.md § 9): stored per litre, kg or seed; shown per the product's unit,
// or with density on per the meter's unit (ft³ for lb, m³ for t, litre for kg; the density inputs, § 21.18 D1)
float VT_MeterFactor(uint8_t r)
{
	float Result = 1.0f;
	if (r < TCmaxRates)
	{
		if (TCset.DensityOn[r] == 1) Result = TC_MeterLitres(TC_ShownUnit(r));
		else Result = VT_QtyFactor(r);
	}
	return Result;
}

// density shown = stored kg per litre x this: product units per meter unit (lb/ft³, t/m³; kg/L, shown as kg/m³)
float VT_DensityFactor(uint8_t r)
{
	float Result = 1.0f;
	if (r < TCmaxRates) Result = TC_MeterLitres(TC_ShownUnit(r)) / VT_QtyFactor(r);
	return Result;
}

uint32_t VT_Thousandths(float value)
{
	uint32_t Result = 0;
	if (value > 0.0f)	// also false for NaN
	{
		if (value > 4000000.0f) value = 4000000.0f;
		Result = static_cast<uint32_t>(value * 1000.0f + 0.5f);
	}
	return Result;
}

float VT_AreaOut(float Ha)
{
	return VT_AreaImperial() ? Ha * VT_AC_PER_HA : Ha;
}

float VT_SpeedOut(float Kmh)
{
	return VT_DistanceImperial() ? Kmh / VT_KMH_PER_MPH : Kmh;
}

float VT_SpeedIn(float Shown)
{
	return VT_DistanceImperial() ? Shown * VT_KMH_PER_MPH : Shown;
}

// a section width: mm stored (§ 27), whole cm or whole inches shown
uint32_t VT_WidthOut(uint16_t Mm)
{
	return VT_DistanceImperial() ? static_cast<uint32_t>(Mm / (VT_CM_PER_IN * 10.0f) + 0.5f) : (Mm + 5u) / 10u;
}

uint32_t VT_WidthIn(uint32_t Shown)
{
	return VT_DistanceImperial() ? static_cast<uint32_t>(Shown * VT_CM_PER_IN * 10.0f + 0.5f) : Shown * 10u;
}

// the width range in the units shown (§ 27 V3): 2000 cm, 787 in (20 m)
uint32_t VT_MaxWidthShown()
{
	return VT_DistanceImperial() ? VT_MaxWidthIn : VT_MaxWidthCm;
}

const char* VT_WidthRangeText()
{
	return VT_DistanceImperial() ? "Width 1 to 787 in" : "Width 1 to 2000 cm";
}

const char* VT_AreaAbbr()
{
	return VT_AreaImperial() ? "ac" : "ha";
}

const char* VT_SpeedAbbr()
{
	return VT_DistanceImperial() ? "mph" : "km/h";
}

// Per hectare: the board sets every bin's rate (Terminal mode), and its rates are per hectare
bool VT_PerHa(uint8_t r)
{
	return r < TCmaxRates;
}

float VT_UPMtoPerHa(uint8_t r, float upm)
{
	float Result = 0.0f;
	float speedKmh = SPEED_GetKmh();
	float widthM = TC_ProductWidthM(r, false);	// the product's own width (P5 B2)
	if (speedKmh > 0.05f && widthM > 0.01f) Result = (upm * 600.0f) / (speedKmh * widthM * TCset.UnitsPerISO[r]);
	return Result;
}

// the run and product pages' rate unit: the product's unit per ha or ac (§ 26), else RC's per minute. The text is
// built in a buffer: use it before the next call (VT_Want copies it).
const char* VT_UnitText(uint8_t r)
{
	const char* Result = "/min";
	if (TC_IsFan(r)) Result = "rpm";	// Fan_Monitor_Design.md
	else if (VT_PerHa(r)) Result = VT_PerAreaUnit(r);
	return Result;
}

const char* VT_StateText(uint8_t r)
{
	const char* Result = "Off";
	if (r < TCmaxRates && !TC_ProductOn(r)) Result = "Disabled";	// first: the operator's choice explains the rest (§ 7.3)
	else if (!SensorConnected[r]) Result = "No comm";
	else if (TC_IsFan(r))
	{
		// Fan_Monitor_Design.md: its alarm, else running or off
		if (TC_AlarmKind[r] == TC_ALARM_HIGH) Result = "High";
		else if (TC_AlarmKind[r] == TC_ALARM_LOW) Result = "Low";
		else if (TC_FanRPM(r) > 0.0f) Result = "Running";
	}
	else if (r < TCmaxRates && !VT_HasUnits(r)) Result = "No units";
	else if (Applying[r] && TC_PrimeOn) Result = "Priming";	// Prime_Isobus_Design.md § 4a
	else if (Applying[r]) Result = "Applying";
	return Result;
}

void VT_RowValues(uint8_t r, uint32_t& target, uint32_t& actual)
{
	if (TC_IsFan(r))
	{
		target = 0;		// a fan has no target (monitor only, Fan_Monitor_Design.md)
		actual = VT_Tenths(TC_FanRPM(r));
	}
	else if (r < TCmaxRates)
	{
		target = VT_Tenths(VT_RateOut(r, TC_EffectiveRate(r)));	// the TC's rate with 158 = 1, else the operator's
		actual = VT_Tenths(VT_RateOut(r, TC_ActualRate(r)));
	}
	else if (VT_PerHa(r))
	{
		target = VT_Tenths(VT_RateOut(r, VT_UPMtoPerHa(r, Sensor[r].TargetUPM)));
		actual = VT_Tenths(VT_RateOut(r, VT_UPMtoPerHa(r, Sensor[r].UPM)));
	}
	else
	{
		target = VT_Tenths(Sensor[r].TargetUPM);
		actual = VT_Tenths(Sensor[r].UPM);
	}
}


// one single-frame send if the value changed and the budget allows; true = budget left
bool VT_SendNumber(uint16_t variable, uint32_t value, uint32_t& sent, uint8_t& budget)
{
	if (value != sent && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_numeric_value(variable, value)) sent = value;
	}
	return budget > 0;
}

void VT_SendShown(uint16_t container, bool shown, uint32_t& sent, uint8_t& budget)
{
	uint32_t value = shown ? 1 : 0;
	if (value != sent && budget > 0)
	{
		budget--;
		auto command = shown ? isobus::VirtualTerminalClient::HideShowObjectCommand::ShowObject : isobus::VirtualTerminalClient::HideShowObjectCommand::HideObject;
		if (ISOBUSvt->send_hide_show_object(container, command)) sent = value;
	}
}

void VT_SendColour(uint16_t fill, uint8_t colour, uint32_t& sent, uint8_t& budget)
{
	if (colour != sent && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_fill_attributes(fill, isobus::VirtualTerminalClient::FillType::FillWithSpecifiedColourInFillColourAttribute, colour, isobus::NULL_OBJECT_ID)) sent = colour;
	}
}

// the products this board has (rows and selection)
uint8_t VT_ProductCount()
{
	return (MDL.SensorCount < VT_ROWS) ? MDL.SensorCount : VT_ROWS;
}

// products with the operator's VR on
uint8_t VT_ProductsWithVR()
{
	uint8_t Result = 0;
	for (uint8_t i = 0; i < VT_ProductCount(); i++)
	{
		if (!TCset.VrOff[i]) Result++;
	}
	return Result;
}

// a per-area rate's unit (§ 26): the product's unit per ha or ac, e.g. "gal/ac" (8 characters at most). Built in a
// buffer: use it before the next call (VT_Want copies it).
const char* VT_PerAreaUnit(uint8_t r)
{
	static char text[12];
	snprintf(text, sizeof(text), "%s/%s", VT_QtyAbbr(r), VT_AreaAbbr());
	return text;
}

// a product's Rx: 0 off, 1 on with the map rate, 2 on without one (no job / no map: base rate, RC's red),
// 3 on but the TC handed the rate back (158 = 0: Rx off at the rate source; base rate, green: normal under ISO, a short
// note when it happens, Rx_HandBack_vs_OffMap_Design.md § 7.4), 4 on with the TC's setpoint labelled default
// (287 = 2: RC off the map; our live default rate, green)
const uint8_t VT_RX_OFF = 0;
const uint8_t VT_RX_MAP = 1;
const uint8_t VT_RX_NO_MAP = 2;
const uint8_t VT_RX_HANDBACK = 3;
const uint8_t VT_RX_DEFAULT = 4;
uint8_t VT_RxState(uint8_t r)
{
	uint8_t Result = VT_RX_NO_MAP;
	if (TC_InCommand && TC_Rx[r] == 1) Result = (TC_RxSource[r] == TC_RX_SOURCE_DEFAULT) ? VT_RX_DEFAULT : VT_RX_MAP;
	else if (TCset.VrOff[r]) Result = VT_RX_OFF;
	else if (TC_InCommand && TC_RxHandBack[r]) Result = VT_RX_HANDBACK;
	return Result;
}

// Rx on here, the TC in command, but its rate not applied (red Rx key): the TC doesn't supply a rate (a TC without
// rates). The bar says so (user 2026-12-01).
bool VT_NoTcRate(uint8_t r)
{
	return TC_InCommand && TC_ProductOn(r) && !TC_IsFan(r) && VT_RxState(r) == VT_RX_NO_MAP;	// not for a disabled product (§ 7.3) or a fan
}


// a state key's background colour (Change Background Colour, ISO 11783-6) and its label's colour (its own font,
// § 21.18 C2): black on green / yellow, white on teal / red. Each sent when it changes.
void VT_SendKeyColour(uint8_t key, uint8_t colour, uint8_t& budget)
{
	if (colour != VT_SentKeyColour[key] && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_background_colour(VT_ID_KEY_BASE + key, colour)) VT_SentKeyColour[key] = colour;
	}
	// K3: point the key at its black or white label (Change Numeric Value on the object pointer)
	uint16_t label = (colour == VT_GREEN || colour == VT_YELLOW) ? VT_ID_KEY_LABEL_BLACK_BASE + key : VT_ID_KEY_LABEL_BASE + key;
	VT_SendNumber(VT_ID_KEY_POINTER_BASE + key, label, VT_SentKeyLabel[key], budget);
}

// the keys show their state (§ 19, § 21.18): green active, teal off / idle, yellow mixed, Rx red when on without
// a map rate
void VT_ScanKeys(uint8_t& budget)
{
	VT_SendKeyColour(VT_KEY_MASTER, MasterOn ? VT_GREEN : VT_TEAL, budget);

	uint8_t rxAll = VT_TEAL;
#if TC_RX_DDIS
	uint8_t on = 0;
	uint8_t enabled = 0;
	bool noMap = false;
	for (uint8_t i = 0; i < VT_ProductCount(); i++)
	{
		if (!TC_ProductOn(i) || TC_IsFan(i)) continue;		// a disabled product (§ 7.3) or a fan isn't in the all-products key
		enabled++;
		uint8_t rx = VT_RxState(i);
		if (rx == VT_RX_MAP || rx == VT_RX_DEFAULT || rx == VT_RX_HANDBACK) on++;	// a hand-back is on (normal, § 7.4)
		if (rx == VT_RX_NO_MAP) noMap = true;	// red if any product's Rx is red
	}
	if (noMap) rxAll = VT_RED;
	else if (on > 0) rxAll = (on == enabled) ? VT_GREEN : VT_YELLOW;
#endif
	VT_SendKeyColour(VT_KEY_RX_ALL, rxAll, budget);

	uint8_t rateAuto = TC_RateAutoState();		// fans don't count (always auto)
	VT_SendKeyColour(VT_KEY_AUTO_RATE, (rateAuto == 0) ? VT_GREEN : ((rateAuto == 1) ? VT_TEAL : VT_YELLOW), budget);
	VT_SendKeyColour(VT_KEY_AUTO_SEC, TC_AutoSections ? VT_GREEN : VT_TEAL, budget);

	// product page: the selected product
	uint8_t r = VT_Selected;
	uint8_t rx = VT_TEAL;
#if TC_RX_DDIS
	uint8_t state = VT_RxState(r);
	// green while Rx is on (map rate, the default rate off the map, or handed back: normal under ISO, § 7.4), teal off or
	// the product disabled (§ 7.3), red without a TC rate
	rx = (state == VT_RX_MAP || state == VT_RX_DEFAULT || state == VT_RX_HANDBACK) ? VT_GREEN : ((state == VT_RX_NO_MAP) ? VT_RED : VT_TEAL);
	if (!TC_ProductOn(r) || TC_IsFan(r)) rx = VT_TEAL;
#endif
	VT_SendKeyColour(VT_KEY_RX, rx, budget);
	VT_SendKeyColour(VT_KEY_AUTO, AutoOn[r] ? VT_GREEN : VT_TEAL, budget);

	// calibration pages: Start / Stop green while running, Lock green when locked
	VT_SendKeyColour(VT_KEY_CAL_RUN, TC_CalRunning ? VT_GREEN : VT_TEAL, budget);
	VT_SendKeyColour(VT_KEY_CAL_LOCK, (TC_CalBin >= 0 && TCset.CalLocked[TC_CalBin]) ? VT_GREEN : VT_TEAL, budget);
}

void VT_Message(const char* text)
{
	strncpy(VT_MessageText, text, VT_MESSAGE_LENGTH);
	VT_MessageText[VT_MESSAGE_LENGTH] = 0;
	VT_Want(VT_SLOT_MESSAGE, VT_MessageText);
	VT_MessageUntil = millis() + VT_MESSAGE_MS;
	if (VT_MessageUntil == 0) VT_MessageUntil = 1;
}

void VT_ScanRun(uint8_t& budget)
{
	// product rows (rows past this board's product count are never read)
	for (uint8_t r = 0; r < VT_ROWS; r++)
	{
		bool shown = (r < MDL.SensorCount) && (r < MaxProductCount);
		VT_SendShown(VT_RowID(r, VT_ROW_CONTAINER), shown, VT_SentRowShown[r], budget);
		if (shown)
		{
			uint32_t target, actual;
			VT_RowValues(r, target, actual);
			VT_SendNumber(VT_RowID(r, VT_ROW_TARGET_VAR), target, VT_SentTarget[r], budget);
			VT_SendNumber(VT_RowID(r, VT_ROW_ACTUAL_VAR), actual, VT_SentActual[r], budget);
			VT_SendFontColour(VT_RowID(r, VT_ROW_ACTUAL_FONT), TC_AlarmShown(r) ? VT_RED : VT_BLACK, VT_SentActualColour[r], budget);	// § 28 V5
		}
	}

	VT_ScanFooter(budget);
}

// one section's x on one page (the VT keeps a child's position per parent)
void VT_SendSectionX(uint16_t mask, uint8_t s, uint32_t x, uint32_t& sent, uint8_t& budget)
{
	if (x != sent && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_child_position(VT_ID_SECTION_CONTAINER_BASE + s, mask, static_cast<uint16_t>(x), static_cast<uint16_t>(VT_SECTION_Y))) sent = x;
	}
}

// sections and the speed / width line: on the run page and the product page (user 2026-12-06)
void VT_ScanFooter(uint8_t& budget)
{
	// keys (P5 C7, Board_Product_Rows_Design.md 5.2-5.3): 1 to the highest key used; red = switched off, green = on and
	// something it switches is on, grey = on, nothing it switches on (as Q3 of § 17 with one key per section)
	uint8_t keyCount = TC_KeyCount();
	if (keyCount > VT_SECTIONS) keyCount = VT_SECTIONS;
	for (uint8_t s = 0; s < VT_SECTIONS; s++)
	{
		bool shown = s < keyCount;
		if (shown)
		{
			// centred row (user 2026-12-06): moved before it shows, so it doesn't jump. Not sent = shown where it was;
			// the next scan sends it (the budget is per scan). Both pages, so a page opened later is already right.
			uint32_t x = static_cast<uint32_t>(VT_SectionX(keyCount, s));
			VT_SendSectionX(VT_ID_MASK, s, x, VT_SentSectionX[s], budget);
			VT_SendSectionX(VT_ID_MASK_PRODUCT, s, x, VT_SentSectionPX[s], budget);
		}
		VT_SendShown(VT_ID_SECTION_CONTAINER_BASE + s, shown, VT_SentSectionShown[s], budget);
		if (shown)
		{
			uint8_t colour = !TC_KeySwitchOn(s) ? VT_RED : (TC_KeyAnyOn(s + 1) ? VT_GREEN : VT_GREY);
			VT_SendColour(VT_ID_SECTION_FILL_BASE + s, colour, VT_SentSectionColour[s], budget);
		}
	}

	// footer
	VT_SendNumber(VT_ID_SPEED_VAR, VT_Tenths(VT_SpeedOut(SPEED_GetKmh())), VT_SentSpeed, budget);	// km/h or mph (§ 26)
	// P5 B6: the run page the machine's sections on, the product page that product's own width
	float width = (VT_ActiveMask == VT_ID_MASK_PRODUCT) ? TC_ProductWidthM(VT_Selected, false) : TC_ActiveWidthM();
	if (VT_DistanceImperial()) width /= VT_M_PER_FT;
	VT_SendNumber(VT_ID_WIDTH_VAR, VT_Tenths(width), VT_SentWidth, budget);	// m or ft

	// the Prime button (Prime_Isobus_Design.md § 4a, § 9): shown as the Prime page says; green while priming, yellow
	// while armed (black label there, as the keys), teal otherwise
	VT_SendShown(VT_ID_PRIME_C, TCset.PrimeShowButton == 1, VT_SentPrimeShown, budget);
	VT_SendColour(VT_ID_PRIME_FILL, TC_PrimeOn ? VT_GREEN : (TC_PrimeArmed ? VT_YELLOW : VT_TEAL), VT_SentPrimeColour, budget);
	VT_SendFontColour(VT_ID_FONT_PRIME, (TC_PrimeArmed && !TC_PrimeOn) ? VT_BLACK : VT_WHITE, VT_SentPrimeLabel, budget);
}

// § 23 V1: Actual, Target, Tank, Area, bar; the PWM line in manual only (V2)
void VT_ScanProduct(uint8_t& budget)
{
	uint8_t r = VT_Selected;
	// Fan_Monitor_Design.md: a fan shows Actual (rpm) only, with Home and Setup keys
	bool fan = TC_IsFan(r);
	VT_SendShown(VT_ID_P_RATE_C, !fan, VT_SentPRateShown, budget);
	uint16_t skm = fan ? VT_ID_SKM_PRODUCT_FAN : VT_ID_SKM_PRODUCT;
	if (skm != VT_SentPSkm && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_softkey_mask(isobus::VirtualTerminalClient::MaskType::DataMask, VT_ID_MASK_PRODUCT, skm)) VT_SentPSkm = skm;
	}
	uint32_t target, actual;
	VT_RowValues(r, target, actual);
	VT_SendNumber(VT_ID_P_TARGET_VAR, target, VT_SentPTarget, budget);
	VT_SendNumber(VT_ID_P_ACTUAL_VAR, actual, VT_SentPActual, budget);

	// Tank: left or applied (RC's main screen); the bin alarm shows 0 (display only, as RC)
	float tank = (TCtk.ShowLeft ? TCtk.Left[r] : TCtk.Applied[r]) / VT_QtyFactor(r);	// stored metric, shown in the product's unit
	if (BinEmpty[r]) tank = 0.0f;
	VT_SendNumber(VT_ID_P_TANK_VAR, VT_Tenths(tank), VT_SentPTank, budget);
	float area = TCtk.ShowAreaLeft ? TC_AreaLeftHa(r) : TCtk.AreaHa[r];
	VT_SendNumber(VT_ID_P_AREA_VAR, VT_Hundredths(VT_AreaOut(area)), VT_SentPArea, budget);	// ha or ac (§ 26)

	// vertical bar: the fill is green (red below 10 %) and always full height; the silver cover over its top is the
	// empty part, so the level rises from the bottom
	uint8_t percent = TC_TankPercent(r);
	char pct[6];
	snprintf(pct, sizeof(pct), "%u%%", percent);
	VT_Want(VT_SLOT_P_BAR_PCT, pct);	// one centred text over the bar
	VT_SendColour(VT_ID_FILL_BAR, (percent < 10) ? VT_RED : VT_GREEN, VT_SentPBarColour, budget);
	uint16_t empty = static_cast<uint16_t>((static_cast<uint32_t>(VT_BAR_HEIGHT) * (100 - percent)) / 100);
	if (empty < 1) empty = 1;		// a size of 0 isn't sent; 1 px at full
	if (empty != VT_SentPBarWidth && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_size_command(VT_ID_P_BAR_EMPTY, VT_BAR_WIDTH, empty)) VT_SentPBarWidth = empty;	// sent value: the cover's height
	}

	// PWM line: label, value and frame always active (user 2026-12-01). - / + are enabled in both modes, teal faces
	// and white signs: manual steps the PWM, auto the base rate (Board_Auto_Manual_Sections_Design.md V4)
	VT_SendEnabled(VT_ID_P_MINUS, true, VT_SentPMinusEnabled, budget);
	VT_SendEnabled(VT_ID_P_PLUS, true, VT_SentPPlusEnabled, budget);
	VT_SendColour(VT_ID_FILL_BUTTON_PM, VT_TEAL, VT_SentPPmFace, budget);
	uint8_t sign = VT_WHITE;
	if (sign != VT_SentPPmText && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_font_attributes(VT_ID_FONT_BUTTON_LARGE, sign, static_cast<isobus::VirtualTerminalClient::FontSize>(VT_FONT_16X24), 0, 0)) VT_SentPPmText = sign;
	}
	int16_t pwm = AutoOn[r] ? static_cast<int16_t>(constrain(Sensor[r].PWM, -255.0f, 255.0f)) : TC_ManualPWM[r];
	int16_t pwmPercent = (pwm >= 0) ? (pwm * 100 + 127) / 255 : -((-pwm * 100 + 127) / 255);	// as RC shows PWM, in %
	VT_SendNumber(VT_ID_P_PWM_VAR, static_cast<uint32_t>(pwmPercent + 100), VT_SentPPWM, budget);

	VT_ScanFooter(budget);	// sections and the speed / width line, as the run page (user 2026-12-06)
}

// § 23 V5: the tank page
void VT_ScanTank(uint8_t& budget)
{
	uint8_t r = VT_Selected;
	VT_SendNumber(VT_ID_T_LEFT_VAR, VT_Tenths(TCtk.Left[r] / VT_QtyFactor(r)), VT_SentTLeft, budget);	// stored metric
	VT_SendNumber(VT_ID_T_SIZE_VAR, VT_Tenths(TCtk.Size[r] / VT_QtyFactor(r)), VT_SentTSize, budget);
	VT_SendNumber(VT_ID_T_APPLIED_VAR, VT_Tenths(TCtk.Applied[r] / VT_QtyFactor(r)), VT_SentTApplied, budget);
	VT_SendNumber(VT_ID_T_AREA_VAR, VT_Hundredths(VT_AreaOut(TCtk.AreaHa[r])), VT_SentTArea, budget);	// ha or ac (§ 26)
}

// VT_Pressure_Design.md § 3.7: the Pressure page, the live raw reading and the staged values (pressures in tenths of
// the display unit)
void VT_ScanPressure(uint8_t& budget)
{
	VT_SendNumber(VT_ID_PR_READING_VAR, PressureReading, VT_SentPrReading, budget);
	float factor = VT_PressureFactor();
	for (uint8_t f = 0; f < VT_PR_FIELDS; f++)
	{
		bool raw = (f == VT_PR_RAW1 || f == VT_PR_RAW2 || f == VT_PR_ZERO);
		float shown = raw ? VT_PrEdit[f] : VT_PrEdit[f] / factor * 10.0f;
		VT_SendNumber(VT_ID_PR_VAR_BASE + f, static_cast<uint32_t>(shown + 0.5f), VT_SentPr[f], budget);
	}
}

// the page opens with the stored values staged
void VT_PressureLoadEdit()
{
	VT_PrEdit[VT_PR_RAW1] = TCset.PressRaw1;
	VT_PrEdit[VT_PR_KPA1] = TCset.PressKpa1;
	VT_PrEdit[VT_PR_RAW2] = TCset.PressRaw2;
	VT_PrEdit[VT_PR_KPA2] = TCset.PressKpa2;
	VT_PrEdit[VT_PR_ZERO] = TCset.PressZero;
	VT_PrEdit[VT_PR_MAX] = TCset.PressMaxKpa;
	VT_PrEdited = false;
	VT_ForgetPressureSent();
}

// Prime_Isobus_Design.md V4: the page opens with the stored prime settings staged
void VT_PrimeLoadEdit()
{
	VT_PmEdit[VT_PM_PCT] = TCset.PrimeRatePct;
	VT_PmEdit[VT_PM_SPEED] = TCset.PrimeSpeedKmh;
	VT_PmEdit[VT_PM_TIME] = TCset.PrimeTimeS;
	VT_PmEdit[VT_PM_END] = TCset.PrimeEndSpeedKmh;
	VT_PmEndOnMove = TCset.PrimeEndOnMove;
	VT_PmShow = TCset.PrimeShowButton;
	VT_PmBypass = TCset.PrimeBypass;
	VT_PmEdited = false;
	VT_ForgetPrimeSent();
}

// the staged prime settings: speeds in tenths of km/h or mph (§ 26), the on / off buttons' faces and text
void VT_ScanPrime(uint8_t& budget)
{
	VT_SendNumber(VT_ID_PM_VAR_BASE + VT_PM_PCT, static_cast<uint32_t>(VT_PmEdit[VT_PM_PCT] + 0.5f), VT_SentPm[VT_PM_PCT], budget);
	VT_SendNumber(VT_ID_PM_VAR_BASE + VT_PM_SPEED, VT_Tenths(VT_SpeedOut(VT_PmEdit[VT_PM_SPEED])), VT_SentPm[VT_PM_SPEED], budget);
	VT_SendNumber(VT_ID_PM_VAR_BASE + VT_PM_TIME, static_cast<uint32_t>(VT_PmEdit[VT_PM_TIME] + 0.5f), VT_SentPm[VT_PM_TIME], budget);
	VT_SendNumber(VT_ID_PM_VAR_BASE + VT_PM_END, VT_Tenths(VT_SpeedOut(VT_PmEdit[VT_PM_END])), VT_SentPm[VT_PM_END], budget);
	// § 12 B13: Bypass needs end on movement: shown On with a grey face (a press is refused) while Bypass is staged
	VT_SendToggle(VT_ID_PM_ENDMOVE_FILL, VT_SLOT_PM_ENDMOVE, VT_PmEndOnMove == 1, VT_PmBypass != 1, "On", "Off", VT_SentPmEndMove, budget);
	// the end speed applies only with end on movement (as RC's Primed page): greyed, its input disabled, while Off
	bool endOn = (VT_PmEndOnMove == 1);
	VT_SendEnabled(VT_ID_PM_INPUT_BASE + VT_PM_END, endOn, VT_SentPmEndEnabled, budget);
	VT_SendFontColour(VT_ID_FONT_PM_END, endOn ? VT_BLACK : VT_GREY, VT_SentPmEndColour, budget);
	VT_SendToggle(VT_ID_PM_SHOW_FILL, VT_SLOT_PM_SHOW, VT_PmShow == 1, true, "Shown", "Hidden", VT_SentPmShow, budget);
	VT_SendToggle(VT_ID_PM_BYPASS_FILL, VT_SLOT_PM_BYPASS, VT_PmBypass == 1, true, "Bypass", "Sections", VT_SentPmBypass, budget);
}

// P6 D: the Offset page opens with the stored offsets staged
void VT_OffsetLoadEdit()
{
	memcpy(VT_OfEdit, TCof.OffsetMm, sizeof(VT_OfEdit));
	VT_OfEdited = false;
	VT_ForgetOffsetSent();
}

// the product on row k of the Offset page: the products in use, enabled or not, without the fans; 0xFF = none
uint8_t VT_OfProductAt(uint8_t k)
{
	uint8_t Result = 0xFF;
	uint8_t seen = 0;
	for (uint8_t p = 0; p < VT_ProductCount() && p < TCmaxRates && Result == 0xFF; p++)
	{
		if (!TC_IsFan(p))
		{
			if (seen == k) Result = p;
			seen++;
		}
	}
	return Result;
}

// the staged offsets in tenths of m or ft
void VT_ScanOffset(uint8_t& budget)
{
	VT_Want(VT_SLOT_OF_HEAD, VT_DistanceImperial() ? "Behind, ft" : "Behind, m");
	for (uint8_t k = 0; k < TCmaxRates; k++)
	{
		uint8_t p = VT_OfProductAt(k);
		bool used = (p != 0xFF);
		VT_SendShown(VT_ID_OF_CONTAINER_BASE + k, used, VT_SentOfShown[k], budget);
		if (used)
		{
			char text[TC_NameLength + 12];
			VT_NameText(p, text, sizeof(text));
			VT_Want(VT_SLOT_OF_NAME_BASE + k, text);
			float behind = VT_OfEdit[p] * 0.001f;
			if (VT_DistanceImperial()) behind /= VT_M_PER_FT;
			VT_SendNumber(VT_ID_OF_VAR_BASE + k, VT_Tenths(behind), VT_SentOf[k], budget);
		}
	}
}

// row k's input: staged until Save; refused with master on or a calibration running, as the Relays page
void VT_OnOffsetNumber(uint8_t k, uint32_t value)
{
	uint8_t p = VT_OfProductAt(k);
	if (p != 0xFF)
	{
		const char* error = TC_SectionEditRefused();
		float mm = value * 100.0f * (VT_DistanceImperial() ? VT_M_PER_FT : 1.0f);
		if (error == nullptr && mm > TC_MaxOffsetMm + 0.5f) error = VT_DistanceImperial() ? "Offset 0 to 98.4 ft" : "Offset 0 to 30 m";
		if (error != nullptr) VT_Refused(error);
		else
		{
			VT_OfEdit[p] = static_cast<uint16_t>(mm + 0.5f);
			VT_OfEdited = true;
			VT_Message("Press Save to keep");
		}
	}
	VT_SentOf[k] = VT_UNSENT;		// shows the value kept
}

// ISOBUS_Relay_Types_Design.md § 4.3: the page opens with the stored relays staged
void VT_RelaysLoadEdit()
{
	memcpy(VT_RlType, TCset.RelayType, sizeof(VT_RlType));
	memcpy(VT_RlSection, TCset.RelaySection, sizeof(VT_RlSection));
	VT_RlEdited = false;
	VT_RlLastRow = 0;
	VT_ForgetRelaysSent();
}

// the list index of a stored type, with or without Invert (None for one not in the list)
uint8_t VT_RlIndexOfType(uint8_t Type)
{
	uint8_t Result = VT_RL_TYPES - 1;
	for (uint8_t k = 0; k < VT_RL_TYPES; k++)
	{
		if (VT_RlPlain[k] == Type || VT_RlInverted[k] == Type) Result = k;
	}
	return Result;
}

// a stored type has Invert on (Output, Main Valve, Master, Slave inverted)
bool VT_RlInvertOn(uint8_t Type)
{
	bool Result = (Type == TC_RLY_INV_SECTION || Type == TC_RLY_INV_MAIN || Type == TC_RLY_INV_MASTER || Type == TC_RLY_BYPASS);
	return Result;
}

// the stored type for list index Index with Invert
uint8_t VT_RlTypeOf(uint8_t Index, bool Invert)
{
	uint8_t Result = TC_RLY_NONE;
	if (Index < VT_RL_TYPES) Result = Invert ? VT_RlInverted[Index] : VT_RlPlain[Index];
	return Result;
}

// Invert can act on the type (not Power or None)
bool VT_RlCanInvert(uint8_t Type)
{
	uint8_t k = VT_RlIndexOfType(Type);
	bool Result = (VT_RlPlain[k] != VT_RlInverted[k]);
	return Result;
}

// written out (not one line) so Visual Micro makes its prototype
bool VT_RlUsesSection(uint8_t Type)
{
	bool Result = (Type == TC_RLY_SECTION || Type == TC_RLY_INV_SECTION);
	return Result;
}

// "1-4, 7": the numbers whose bits are set (bit n = n) as runs, appended
void VT_AppendRuns(char* text, size_t size, size_t& len, uint32_t mask)
{
	uint8_t k = 1;
	bool first = true;
	while (k <= TC_MaxOutput)
	{
		if (!bitRead(mask, k)) k++;
		else
		{
			uint8_t start = k;
			while (k <= TC_MaxOutput && bitRead(mask, k)) k++;
			if (len < size - 1)
			{
				const char* lead = first ? "" : ", ";
				if (k - start == 1) len += snprintf(text + len, size - len, "%s%u", lead, start);
				else len += snprintf(text + len, size - len, "%s%u-%u", lead, start, k - 1);
				if (len >= size) len = size - 1;
			}
			first = false;
		}
	}
}

// text split at a space into two lines of VT_RL_HINT_LENGTH at most (each line sized VT_RL_HINT_LENGTH + 1)
void VT_SplitHint(const char* text, char* line1, char* line2)
{
	size_t n = strlen(text);
	size_t cut = n;
	if (n > VT_RL_HINT_LENGTH)
	{
		cut = VT_RL_HINT_LENGTH;
		while (cut > 0 && text[cut] != ' ') cut--;
		if (cut == 0) cut = VT_RL_HINT_LENGTH;
	}
	snprintf(line1, VT_RL_HINT_LENGTH + 1, "%.*s", static_cast<int>(cut), text);
	const char* rest = text + cut;
	while (*rest == ' ') rest++;
	snprintf(line2, VT_RL_HINT_LENGTH + 1, "%s", rest);
}

// P5 F7: the Relays page's hint (the app's type hint), for the row changed last: what its type does; an Output relay
// first says what its output drives on the Output page (stored rows)
void VT_RelayHint(char* line1, char* line2)
{
	uint8_t i = (VT_RlLastRow < TC_RELAYS) ? VT_RlLastRow : 0;
	uint8_t type = VT_RlType[i];
	bool inv = VT_RlInvertOn(type);
	const char* rule = "Not used.";
	switch (VT_RlIndexOfType(type))
	{
	case 0: rule = inv ? "On while its output is off. Example: a valve's close side." : "On while its output is on."; break;
	case 1: rule = inv ? "On while the main valve is closed. Example: the close relay of a two-relay main valve." : "On while master is on and, in auto, moving or priming. Example: a shut-off for the boom."; break;
	case 2: rule = inv ? "On while master is off." : "Follows the Master switch."; break;
	case 3: rule = inv ? "On while no output is on, e.g. a bypass valve. For one product: Output + Invert on its product output." : "On while any output is on. Example: pump, clutch or seeder drive."; break;
	case 4: rule = "Always on."; break;
	default: break;
	}
	if (VT_RlUsesSection(type))
	{
		// "Relay 3, output 3: NH3 1-4, Tank 1 (product)", then the rule
		uint8_t out = VT_RlSection[i] + 1;
		char text[VT_RL_HINT_LENGTH + 1];
		size_t len = snprintf(text, sizeof(text), "Relay %u, output %u:", i + 1, out);
		bool any = false;
		uint8_t count = (TCset.SectionCount <= TCmaxSections) ? TCset.SectionCount : TCmaxSections;
		for (uint8_t p = 0; p < TCmaxRates && len < sizeof(text) - 1; p++)
		{
			if (TC_RowUsed(p))
			{
				uint32_t secs = 0;
				for (uint8_t s = 0; s < count; s++)
				{
					if (TCrw.Row[p].Output[s] == out) secs |= (1UL << (s + 1));
				}
				bool product = (TCrw.Row[p].ProductOutput == out);
				if (secs != 0 || product)
				{
					char name[TC_NameLength + 1];
					VT_NameText(p, name, sizeof(name));
					len += snprintf(text + len, sizeof(text) - len, "%s %s", any ? "," : "", name);
					if (len >= sizeof(text)) len = sizeof(text) - 1;
					if (secs != 0 && len < sizeof(text) - 1)
					{
						text[len++] = ' ';
						text[len] = 0;
						VT_AppendRuns(text, sizeof(text), len, secs);
					}
					if (product && len < sizeof(text) - 1)
					{
						len += snprintf(text + len, sizeof(text) - len, " (product)");
						if (len >= sizeof(text)) len = sizeof(text) - 1;
					}
					any = true;
				}
			}
		}
		if (!any) snprintf(text, sizeof(text), "Relay %u: output %u not used, the relay stays off.", i + 1, out);
		snprintf(line1, VT_RL_HINT_LENGTH + 1, "%s", text);
		snprintf(line2, VT_RL_HINT_LENGTH + 1, "%s", rule);
	}
	else
	{
		char text[2 * VT_RL_HINT_LENGTH + 2];
		snprintf(text, sizeof(text), "Relay %u: %s", i + 1, rule);
		VT_SplitHint(text, line1, line2);
	}
}

// the staged relays: each row's type, its Invert, its output input shown for Output, and the note of outputs used on
// the Output page (stored rows) with no Output relay (64 sends at most: three scans)
void VT_ScanRelays(uint8_t& budget)
{
	uint32_t covered = 0;		// bit n = output n has an Output relay
	for (uint8_t i = 0; i < TC_RELAYS; i++)
	{
		bool uses = VT_RlUsesSection(VT_RlType[i]);
		VT_SendNumber(VT_ID_RL_TYPE_VAR_BASE + i, VT_RlIndexOfType(VT_RlType[i]), VT_SentRlType[i], budget);
		VT_SendBackground(VT_ID_RL_NUMBTN_BASE + i, (i == VT_RlLastRow) ? VT_WHITE : VT_SILVER, VT_SentRlNum[i], budget);
		VT_SendToggle(VT_ID_RL_INV_FILL_BASE + i, VT_SLOT_RL_INV_BASE + i, VT_RlInvertOn(VT_RlType[i]), VT_RlCanInvert(VT_RlType[i]), "On", "Off", VT_SentRlInv[i], budget);
		VT_SendShown(VT_ID_RL_SEC_CONTAINER_BASE + i, uses, VT_SentRlSecShown[i], budget);
		if (uses) VT_SendNumber(VT_ID_RL_SEC_VAR_BASE + i, VT_RlSection[i] + 1u, VT_SentRlSec[i], budget);
		if (uses && VT_RlSection[i] < TC_MaxOutput) covered |= (1UL << (VT_RlSection[i] + 1));
	}
	// F5: "No relay on output: 7, 8" (the Output page's words)
	uint32_t used = 0;
	uint8_t count = (TCset.SectionCount <= TCmaxSections) ? TCset.SectionCount : TCmaxSections;
	for (uint8_t p = 0; p < TCmaxRates; p++)
	{
		if (TC_RowUsed(p))
		{
			if (TCrw.Row[p].ProductOutput >= 1 && TCrw.Row[p].ProductOutput <= TC_MaxOutput) used |= (1UL << TCrw.Row[p].ProductOutput);
			for (uint8_t s = 0; s < count; s++)
			{
				if (TCrw.Row[p].Output[s] >= 1 && TCrw.Row[p].Output[s] <= TC_MaxOutput) used |= (1UL << TCrw.Row[p].Output[s]);
			}
		}
	}
	uint32_t missing = used & ~covered;
	char note[VT_RL_NOTE_LENGTH + 1] = "";
	size_t len = 0;
	if (missing != 0)
	{
		len = snprintf(note, sizeof(note), "No relay on output: ");
		VT_AppendNumbers(note, sizeof(note), len, missing);
	}
	VT_Want(VT_SLOT_RL_NOTE, (len == 0) ? " " : note);	// " ": an empty text is never sent (VT_SendOneString), so the old note would stay
	char line1[VT_RL_HINT_LENGTH + 1];
	char line2[VT_RL_HINT_LENGTH + 1];
	VT_RelayHint(line1, line2);
	VT_Want(VT_SLOT_RL_HINT_BASE + 0, (line1[0] == 0) ? " " : line1);
	VT_Want(VT_SLOT_RL_HINT_BASE + 1, (line2[0] == 0) ? " " : line2);
}

// P5 R1: the products whose blocks the Output page shows, in order: enabled, in use, not a fan (as the app)
uint8_t VT_OtShownCount()
{
	uint8_t Result = 0;
	for (uint8_t p = 0; p < TCmaxRates; p++)
	{
		if (TC_RowUsed(p)) Result++;
	}
	return Result;
}

// the product shown in slot k (0-based over both views), 0xFF = none
uint8_t VT_OtProductAt(uint8_t k)
{
	uint8_t Result = 0xFF;
	uint8_t seen = 0;
	for (uint8_t p = 0; p < TCmaxRates && Result == 0xFF; p++)
	{
		if (TC_RowUsed(p))
		{
			if (seen == k) Result = p;
			seen++;
		}
	}
	return Result;
}

// "3, 5, 7": the numbers whose bits are set (bit n = n), appended to the note
void VT_AppendNumbers(char* note, size_t size, size_t& len, uint32_t mask)
{
	bool first = true;
	for (uint8_t k = 1; k <= TC_MaxOutput; k++)
	{
		if (bitRead(mask, k) && len < size - 1)
		{
			len += snprintf(note + len, size - len, first ? "%u" : ", %u", k);
			if (len >= size) len = size - 1;
			first = false;
		}
	}
}

// P5 R7: the note line, the first reminder that applies (Save is not refused), as the app's Save message:
// an output shared (the products using it cover different sections with it: clsOutputs.SharedOutputs), a switch
// used as a product switch and a section switch (SwitchesBoth), an output with no relay
void VT_OutputNote(char* note, size_t size)
{
	uint8_t count = (TCset.SectionCount < TCmaxSections) ? TCset.SectionCount : TCmaxSections;
	uint32_t used = 0;
	uint32_t shared = 0;
	for (uint8_t k = 1; k <= TC_MaxOutput; k++)
	{
		bool have = false;
		uint16_t firstCells = 0;
		for (uint8_t p = 0; p < TCmaxRates; p++)
		{
			if (TC_RowUsed(p))
			{
				uint16_t cells = 0;
				bool uses = (TC_RowsEdit[p].ProductOutput == k);
				for (uint8_t s = 0; s < count; s++)
				{
					if (TC_RowsEdit[p].Output[s] == k)
					{
						cells |= static_cast<uint16_t>(1U << s);
						uses = true;
					}
				}
				if (uses)
				{
					used |= (1UL << k);
					if (!have)
					{
						firstCells = cells;
						have = true;
					}
					else if (cells != firstCells) shared |= (1UL << k);
				}
			}
		}
	}
	uint32_t both = 0;
	for (uint8_t k = 1; k <= TC_MaxKey; k++)
	{
		bool asProduct = false;
		bool asSection = false;
		for (uint8_t p = 0; p < TCmaxRates; p++)
		{
			if (TC_RowUsed(p))
			{
				if (TC_RowsEdit[p].ProductKey == k) asProduct = true;
				for (uint8_t s = 0; s < count; s++)
				{
					if (TC_RowsEdit[p].Key[s] == k) asSection = true;
				}
			}
		}
		if (asProduct && asSection) both |= (1UL << k);
	}
	uint32_t covered = 0;
	for (uint8_t i = 0; i < TC_RELAYS; i++)
	{
		if (TCset.RelayType[i] == TC_RLY_SECTION || TCset.RelayType[i] == TC_RLY_INV_SECTION) covered |= (1UL << (TCset.RelaySection[i] + 1));
	}
	uint32_t missing = used & ~covered;
	size_t len = 0;
	note[0] = 0;
	if (shared != 0)
	{
		len = snprintf(note, size, "Shared outputs: ");
		VT_AppendNumbers(note, size, len, shared);
	}
	else if (both != 0)
	{
		len = snprintf(note, size, "Product and section switch: ");
		VT_AppendNumbers(note, size, len, both);
	}
	else if (missing != 0)
	{
		len = snprintf(note, size, "No relay on output: ");
		VT_AppendNumbers(note, size, len, missing);
	}
}

// a child's position in its parent, sent when it changes
void VT_SendChildXY(uint16_t parent, uint16_t id, int16_t x, int16_t y, uint32_t& sent, uint8_t& budget)
{
	uint32_t value = static_cast<uint32_t>(static_cast<uint16_t>(x)) | (static_cast<uint32_t>(static_cast<uint16_t>(y)) << 16);
	if (value != sent && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_child_position(id, parent, static_cast<uint16_t>(x), static_cast<uint16_t>(y))) sent = value;
	}
}

// an input's background colour, sent when it changes (R3)
void VT_SendBackground(uint16_t id, uint8_t colour, uint32_t& sent, uint8_t& budget)
{
	if (colour != sent && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_background_colour(id, colour)) sent = colour;
	}
}


// R2: the columns' objects resized to the column width (header frame and number, 4 Output and 4 Switch cells), a
// few per scan; the VT keeps the sizes until the pool is loaded again
void VT_SizeOutputColumns(uint8_t count, int16_t colW, uint8_t& budget)
{
	uint32_t width = static_cast<uint32_t>(colW - 2);
	for (uint8_t s = 0; s < count && budget > 0; s++)
	{
		if (VT_OtSizingW[s] != width)
		{
			VT_OtSizingW[s] = width;
			VT_OtSizeStep[s] = 0;
		}
		bool sending = true;
		while (VT_OtSizedW[s] != width && budget > 0 && sending)
		{
			uint8_t k = VT_OtSizeStep[s];
			uint16_t id = VT_ID_OT_HRECT_BASE + s;
			uint16_t height = VT_OT_HEAD_H;
			if (k == 1)
			{
				id = VT_ID_OT_HNUM_BASE + s;	// centred: as wide as the column
				height = 14;
			}
			else if (k >= 2 && k < 2 + VT_OT_BLOCKS)
			{
				id = VT_ID_OT_COUT_BASE + VT_SECTIONS * (k - 2) + s;
				height = VT_OT_CELL_H;
			}
			else if (k >= 2 + VT_OT_BLOCKS)
			{
				id = VT_ID_OT_CSW_BASE + VT_SECTIONS * (k - 2 - VT_OT_BLOCKS) + s;
				height = VT_OT_CELL_H;
			}
			budget--;
			sending = ISOBUSvt->send_change_size_command(id, static_cast<uint16_t>(width), height);
			if (sending)
			{
				VT_OtSizeStep[s] = k + 1;
				if (VT_OtSizeStep[s] >= VT_OT_SIZED) VT_OtSizedW[s] = width;
			}
		}
	}
}

// P5 E-R ER3: the page: soft keys (More with more than 4 products), the header for the section count, each shown
// product's block (staged values), groups coloured, hold greyed where it can't act; work left over scans again soon
void VT_ScanOutput(uint8_t& budget)
{
	uint8_t shown = VT_OtShownCount();
	if (VT_OtPage * VT_OT_BLOCKS >= shown) VT_OtPage = 0;
	uint32_t skm = (shown > VT_OT_BLOCKS) ? VT_ID_SKM_OUTPUT_MORE : VT_ID_SKM_OUTPUT;
	if (skm != VT_SentOtSkm && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_softkey_mask(isobus::VirtualTerminalClient::MaskType::DataMask, VT_ID_MASK_OUTPUT, static_cast<uint16_t>(skm))) VT_SentOtSkm = skm;
	}
	uint8_t count = (TCset.SectionCount < VT_SECTIONS) ? TCset.SectionCount : VT_SECTIONS;
	int16_t colW = (count > 0) ? VT_OT_AREA / count : VT_OT_MAX_COL;
	if (colW > VT_OT_MAX_COL) colW = VT_OT_MAX_COL;

	// header: placed before it shows (as the run screen's sections)
	for (uint8_t s = 0; s < VT_SECTIONS; s++)
	{
		bool on = s < count;
		if (on) VT_SendChildXY(VT_ID_MASK_OUTPUT, VT_ID_OT_HCOL_BASE + s, VT_OT_GUTTER + colW * s, 34, VT_SentOtHXY[s], budget);
		VT_SendShown(VT_ID_OT_HCOL_BASE + s, on, VT_SentOtHShown[s], budget);
	}

	char text[TC_NameLength + 12];
	for (uint8_t b = 0; b < VT_OT_BLOCKS; b++)
	{
		uint8_t p = VT_OtProductAt(VT_OtPage * VT_OT_BLOCKS + b);
		bool used = (p != 0xFF);
		VT_SendShown(VT_ID_OT_BLOCK_BASE + b, used, VT_SentOtBlockShown[b], budget);
		if (used)
		{
			TCrow& Row = TC_RowsEdit[p];
			VT_NameText(p, text, sizeof(text));
			VT_Want(VT_SLOT_OT_NAME_BASE + b, text);
			VT_SendNumber(VT_ID_OT_PKEY_VAR_BASE + b, Row.ProductKey, VT_SentOtPKey[b], budget);
			VT_SendNumber(VT_ID_OT_POUT_VAR_BASE + b, Row.ProductOutput, VT_SentOtPOut[b], budget);
			bool holdOk = TC_HoldAllowed(p, Row.ProductOutput);
			VT_SendToggle(VT_ID_OT_HOLD_FILL_BASE + b, VT_SLOT_OT_HOLD_BASE + b, Row.Hold == 1, holdOk, "Sections hold on", "Sections hold off", VT_SentOtHold[b], budget);
		}
		for (uint8_t s = 0; s < VT_SECTIONS; s++)
		{
			uint8_t i = VT_SECTIONS * b + s;
			bool on = used && s < count;
			if (on) VT_SendChildXY(VT_ID_MASK_OUTPUT, VT_ID_OT_CELL_BASE + i, VT_OT_GUTTER + colW * s, 72 + 88 * b + 30, VT_SentOtCXY[i], budget);
			VT_SendShown(VT_ID_OT_CELL_BASE + i, on, VT_SentOtCShown[i], budget);
			if (on)
			{
				TCrow& Row = TC_RowsEdit[p];
				uint8_t out = (Row.Output[s] >= 1 && Row.Output[s] <= TC_MaxOutput) ? Row.Output[s] : 1;
				uint8_t colour = VT_OtColours[out - 1];		// R3: the output's own colour (the switch cell too)
				VT_SendNumber(VT_ID_OT_COUT_VAR_BASE + i, Row.Output[s], VT_SentOtCOut[i], budget);
				VT_SendNumber(VT_ID_OT_CSW_VAR_BASE + i, Row.Key[s], VT_SentOtCSw[i], budget);
				VT_SendBackground(VT_ID_OT_COUT_BASE + i, colour, VT_SentOtCOutColour[i], budget);
				VT_SendBackground(VT_ID_OT_CSW_BASE + i, colour, VT_SentOtCSwColour[i], budget);
			}
		}
	}
	VT_SizeOutputColumns(count, colW, budget);
	char note[VT_RL_NOTE_LENGTH + 1];
	VT_OutputNote(note, sizeof(note));
	VT_Want(VT_SLOT_OT_NOTE, (note[0] == 0) ? " " : note);	// " ": an empty text is never sent
	if (budget == 0) VT_LastScan = millis() - VT_SCAN_MS + VT_OT_FAST_MS;	// more to send (a new layout): soon
}

// P5 ER4 / R5 / R5a: a typed number on the Output page, staged. Product switch / output 0-16 (0 = none); a cell's
// output 1-16 changes that cell only, and a cell that joins another group's output takes its switch; a cell's switch
// is set on every cell with its output (one switch per group, app decision 27)
void VT_OnOutputNumber(uint16_t id, uint32_t value)
{
	uint8_t kind = 0;		// 1 product switch, 2 product output, 3 cell output, 4 cell switch
	uint8_t idx = 0;
	if (id >= VT_ID_OT_PKEY_BASE && id < VT_ID_OT_PKEY_BASE + VT_OT_BLOCKS) { kind = 1; idx = id - VT_ID_OT_PKEY_BASE; }
	else if (id >= VT_ID_OT_PKEY_VAR_BASE && id < VT_ID_OT_PKEY_VAR_BASE + VT_OT_BLOCKS) { kind = 1; idx = id - VT_ID_OT_PKEY_VAR_BASE; }
	else if (id >= VT_ID_OT_POUT_BASE && id < VT_ID_OT_POUT_BASE + VT_OT_BLOCKS) { kind = 2; idx = id - VT_ID_OT_POUT_BASE; }
	else if (id >= VT_ID_OT_POUT_VAR_BASE && id < VT_ID_OT_POUT_VAR_BASE + VT_OT_BLOCKS) { kind = 2; idx = id - VT_ID_OT_POUT_VAR_BASE; }
	else if (id >= VT_ID_OT_COUT_BASE && id < VT_ID_OT_COUT_BASE + VT_OT_BLOCKS * VT_SECTIONS) { kind = 3; idx = id - VT_ID_OT_COUT_BASE; }
	else if (id >= VT_ID_OT_COUT_VAR_BASE && id < VT_ID_OT_COUT_VAR_BASE + VT_OT_BLOCKS * VT_SECTIONS) { kind = 3; idx = id - VT_ID_OT_COUT_VAR_BASE; }
	else if (id >= VT_ID_OT_CSW_BASE && id < VT_ID_OT_CSW_BASE + VT_OT_BLOCKS * VT_SECTIONS) { kind = 4; idx = id - VT_ID_OT_CSW_BASE; }
	else if (id >= VT_ID_OT_CSW_VAR_BASE && id < VT_ID_OT_CSW_VAR_BASE + VT_OT_BLOCKS * VT_SECTIONS) { kind = 4; idx = id - VT_ID_OT_CSW_VAR_BASE; }
	if (kind != 0)
	{
		uint8_t b = (kind <= 2) ? idx : idx / VT_SECTIONS;
		uint8_t s = (kind <= 2) ? 0 : idx % VT_SECTIONS;
		uint8_t p = VT_OtProductAt(VT_OtPage * VT_OT_BLOCKS + b);
		uint8_t count = (TCset.SectionCount < TCmaxSections) ? TCset.SectionCount : TCmaxSections;
		const char* error = TC_SectionEditRefused();
		if (error == nullptr && p == 0xFF) error = "No product";
		if (error == nullptr && value > TC_MaxOutput) error = "0 to 16";
		if (error == nullptr && kind == 3 && value < 1) error = "Output 1 to 16";
		if (error != nullptr) VT_Refused(error);
		else
		{
			TCrow& Row = TC_RowsEdit[p];
			uint8_t v = static_cast<uint8_t>(value);
			if (kind == 1) Row.ProductKey = v;
			else if (kind == 2) Row.ProductOutput = v;
			else if (kind == 3)
			{
				Row.Output[s] = v;
				bool joined = false;
				for (uint8_t t = 0; t < count && !joined; t++)
				{
					if (t != s && Row.Output[t] == v)
					{
						Row.Key[s] = Row.Key[t];
						joined = true;
					}
				}
			}
			else
			{
				for (uint8_t t = 0; t < count; t++)
				{
					if (Row.Output[t] == Row.Output[s]) Row.Key[t] = v;
				}
			}
			VT_OtEdited = true;
			VT_Message("Press Save to keep");
		}
		VT_ForgetOutputValues();
	}
}

// § 24 U2: the Sections page: the count, sections past it hidden, the widths (33 sends at most: two scans)
void VT_ScanSections(uint8_t& budget)
{
	VT_SendNumber(VT_ID_W_COUNT_VAR, TCset.SectionCount, VT_SentWCount, budget);
	VT_SendShown(VT_ID_W_HEAD2_CONTAINER, TCset.SectionCount > 8, VT_SentWHead2Shown, budget);
	uint32_t totalMm = 0;		// the sections in use (TC_FullWidthM)
	for (uint8_t s = 0; s < TCset.SectionCount && s < VT_SECTIONS; s++) totalMm += TCset.SectionWidthMm[s];
	// § 26: hundredths of m, or of ft when imperial (user: Total in feet); from mm (§ 27 V2)
	uint32_t total = VT_DistanceImperial() ? static_cast<uint32_t>(totalMm / (VT_M_PER_FT * 10.0f) + 0.5f) : (totalMm + 5u) / 10u;
	VT_SendNumber(VT_ID_W_TOTAL_VAR, total, VT_SentWTotal, budget);
	for (uint8_t s = 0; s < VT_SECTIONS; s++)
	{
		bool shown = s < TCset.SectionCount;
		VT_SendShown(VT_ID_W_CONTAINER_BASE + s, shown, VT_SentWShown[s], budget);
		if (shown) VT_SendNumber(VT_ID_W_VAR_BASE + s, VT_WidthOut(TCset.SectionWidthMm[s]), VT_SentWWidth[s], budget);	// cm or in
	}
}

// § 23 V4: the selected product's status for the message bar (the old State and Rx lines)
void VT_StatusText(uint8_t r, char* out, size_t size)
{
	if (r < TCmaxRates && !TC_ProductOn(r)) snprintf(out, size, "Off: disabled");	// § 7.3, first (as the run page row)
	else if (!SensorConnected[r]) snprintf(out, size, "No comm");
	else if (TC_IsFan(r)) snprintf(out, size, "Fan: monitor only");	// Fan_Monitor_Design.md
	else if (r < TCmaxRates && !VT_HasUnits(r)) snprintf(out, size, "No units");
	// a TC rate of 0 (e.g. a module at a 0% share): the target is 0, so it isn't applying, but say why (Q4, user 2026-12-04)
	else if (MasterOn && AutoOn[r] && (VT_RxState(r) == VT_RX_MAP || VT_RxState(r) == VT_RX_DEFAULT) && TC_EffectiveRate(r) <= 0.0f) snprintf(out, size, "Applying: TC rate 0");
	else if (!Applying[r]) snprintf(out, size, MasterOn ? "Off" : "Off: master off");
	else
	{
		uint8_t rx = VT_RxState(r);
		const char* source = "base rate, no map";
		if (TC_MinActive(r)) source = "minimum rate";	// the floor sets the target (user 2026-11-29)
		else if (rx == VT_RX_MAP) source = "map rate";
		else if (rx == VT_RX_DEFAULT) source = "default rate";	// 287 = 2: the TC's setpoint is our default (§ 7.3)
		else if (rx == VT_RX_OFF || rx == VT_RX_HANDBACK) source = "base rate";
		else if (!TC_InCommand) source = "base rate, no job";
		else source = "base rate, no Rx rate";
		snprintf(out, size, "Applying: %s", source);
	}
}

// the quantity unit's short name (RC's abbreviations), for the tank amounts
const char* VT_QtyAbbr(uint8_t r)
{
	// one set everywhere (§ 26 Q-A); the gallons named apart (user 2026-12-03): "Imp Gal/min" is the longest text
	static const char* const Abbr[TC_QTY_COUNT] = { "Imp Gal", "US Gal", "L", "lb", "kg", "t", "sd", "ksd" };
	const char* Result = "L";
	if (r < TCmaxRates) Result = Abbr[TC_ShownUnit(r)];
	return Result;
}

uint32_t VT_Hundredths(float value)
{
	uint32_t Result = 0;
	if (value > 0.0f)	// also false for NaN
	{
		if (value > 99999999.0f) value = 99999999.0f;
		Result = static_cast<uint32_t>(value * 100.0f + 0.5f);
	}
	return Result;
}

// the calibration page's numbers (§ 20)
void VT_ScanCal(uint8_t& budget)
{
	if (TC_CalBin >= 0)
	{
		uint8_t r = TC_CalBin;
		// § 26: base rate per ha or ac; per minute, expected and catch in the product's unit (Q-B)
		VT_SendNumber(VT_ID_P_OPRATE_VAR, VT_Tenths(VT_RateOut(r, TCset.OperatorRate[r])), VT_SentPOpRate, budget);
		VT_SendNumber(VT_ID_C_TARGET_VAR, VT_Hundredths(VT_AmountOut(r, TC_CalTargetPerMin(r))), VT_SentCTarget, budget);
		VT_SendNumber(VT_ID_C_ACTUAL_VAR, VT_Hundredths(VT_AmountOut(r, TC_CalActualPerMin(r))), VT_SentCActual, budget);
		int16_t pwm = static_cast<int16_t>(constrain(Sensor[r].PWM, -255.0f, 255.0f));
		int16_t percent = (pwm >= 0) ? (pwm * 100 + 127) / 255 : -((-pwm * 100 + 127) / 255);
		VT_SendNumber(VT_ID_C_PWM_VAR, static_cast<uint32_t>(percent + 100), VT_SentCPWM, budget);
		VT_SendNumber(VT_ID_C_PULSES_VAR, TC_CalPulseCount(r), VT_SentCPulses, budget);
		VT_SendNumber(VT_ID_C_EXPECTED_VAR, VT_Hundredths(VT_AmountOut(r, TC_CalExpected(r))), VT_SentCExpected, budget);
		VT_SendNumber(VT_ID_C_MEASURED_VAR, VT_Hundredths(VT_AmountOut(r, TC_CalMeasuredP[r])), VT_SentCMeasured, budget);
		VT_SendNumber(VT_ID_C_CAL_VAR, VT_Hundredths(Sensor[r].MeterCal * VT_MeterFactor(r)), VT_SentCCal, budget);	// per shown unit
		VT_SendNumber(VT_ID_C_NEWCAL_VAR, VT_Hundredths(TC_CalNewCal(r) * VT_MeterFactor(r)), VT_SentCNewCal, budget);

		// Cal PWM, motor types only (RC): the live PWM while step 1 runs, else the stored one; 0-255
		bool motor = !TC_IsValveType(r);
		VT_SendShown(VT_ID_C_CALPWM_CONTAINER, motor, VT_SentCCalPWMShown, budget);
		if (motor)
		{
			uint32_t calPwm = TCset.CalPWM[r];
			if (TC_CalRunP[r] && !TC_CalStep2P[r]) calPwm = static_cast<uint32_t>(constrain(Sensor[r].PWM, 0.0f, 255.0f));
			VT_SendNumber(VT_ID_C_CALPWM_VAR, calPwm, VT_SentCCalPWM, budget);
		}
	}
}

// a product's calibration step in 8 characters (the overview's Step column)
const char* VT_CalStepShort(uint8_t r)
{
	const char* Result = TCset.CalLocked[r] ? "2: Catch" : "1: PWM";
	if (TC_CalRunP[r]) Result = TC_CalStep2P[r] ? "Catch.." : "PWM..";
	return Result;
}

// the calibration overview's rows (§ 20.6)
void VT_ScanCalOverview(uint8_t& budget)
{
	VT_SendNumber(VT_ID_C_SPEED_VAR, VT_Tenths(VT_SpeedOut(TCset.CalSpeedKmh)), VT_SentCSpeed, budget);	// km/h or mph (§ 26)
	for (uint8_t r = 0; r < VT_ROWS; r++)
	{
		uint16_t base = VT_ID_O_ROW_BASE + 20 * r;
		bool shown = (r < VT_ProductCount());
		VT_SendShown(base + VT_O_CONTAINER, shown, VT_SentORowShown[r], budget);
		if (shown)
		{
			VT_SendShown(base + VT_O_CAL_CONTAINER, TC_CalCanSelect(r), VT_SentOCalShown[r], budget);
			VT_SendColour(base + VT_O_CAL_FILL, TC_CalSelected[r] ? VT_GREEN : VT_SILVER, VT_SentOCalColour[r], budget);
			VT_SendNumber(base + VT_O_ACTUAL_VAR, VT_Hundredths(VT_AmountOut(r, TC_CalActualPerMin(r))), VT_SentOActual[r], budget);	// § 26
			VT_SendNumber(base + VT_O_PULSES_VAR, TC_CalPulseCount(r), VT_SentOPulses[r], budget);
			VT_SendNumber(base + VT_O_EXPECTED_VAR, VT_Hundredths(VT_AmountOut(r, TC_CalExpected(r))), VT_SentOExpected[r], budget);
		}
	}
}

// a product's calibration amount unit: its own quantity unit (§ 26 Q-B), kg for tonnes (§ 27 V4)
const char* VT_AmountUnit(uint8_t r)
{
	return VT_CalInKg(r) ? "kg" : VT_QtyAbbr(r);
}

// built in a buffer: use it before the next call (VT_Want copies it)
const char* VT_PerMinUnit(uint8_t r)
{
	static char text[12];
	snprintf(text, sizeof(text), "%s/min", VT_AmountUnit(r));
	return text;
}

// an input enabled or disabled (Enable / Disable Object, VT version 4+), sent when it changes
void VT_SendEnabled(uint16_t id, bool enabled, uint32_t& sent, uint8_t& budget)
{
	uint32_t value = enabled ? 1 : 0;
	if (value != sent && budget > 0)
	{
		budget--;
		auto command = enabled ? isobus::VirtualTerminalClient::EnableDisableObjectCommand::EnableObject : isobus::VirtualTerminalClient::EnableDisableObjectCommand::DisableObject;
		if (ISOBUSvt->send_enable_disable_object(id, command)) sent = value;
	}
}

// a 12 x 16 font object's colour (labels greyed with their disabled inputs), sent when it changes
void VT_SendFontColour(uint16_t font, uint8_t colour, uint32_t& sent, uint8_t& budget)
{
	if (colour != sent && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_font_attributes(font, colour, static_cast<isobus::VirtualTerminalClient::FontSize>(VT_FONT_12X16), 0, 0)) sent = colour;
	}
}

// an on / off button (user 2026-12-12): its face green on, teal off, grey when it can't be turned on; its text
void VT_SendToggle(uint16_t fill, uint8_t slot, bool on, bool available, const char* onText, const char* offText, uint32_t& sent, uint8_t& budget)
{
	VT_SendColour(fill, !available ? VT_GREY : (on ? VT_GREEN : VT_TEAL), sent, budget);
	VT_Want(slot, on ? onText : offText);
}

// the selected product's settings (§ 21): list indexes, density and minimum
void VT_ScanSettings(uint8_t& budget)
{
	uint8_t r = VT_Selected;
	VT_SendNumber(VT_ID_SET_TYPE_VAR, VT_IndexFromType(Sensor[r].ControlType), VT_SentSet[VT_SET_SENT_TYPE], budget);
	VT_SendNumber(VT_ID_SET_QTY_VAR, TCset.QuantityUnit[r], VT_SentSet[VT_SET_SENT_QTY], budget);
	VT_SendNumber(VT_ID_SET_METERCAL_VAR, VT_Thousandths(Sensor[r].MeterCal * VT_MeterFactor(r)), VT_SentSet[VT_SET_SENT_METERCAL], budget);
	// § 23 V6: base rate (the product page's old input and variable) and tank size
	VT_SendNumber(VT_ID_P_OPRATE_VAR, VT_Tenths(VT_RateOut(r, TCset.OperatorRate[r])), VT_SentPOpRate, budget);	// § 26
	// density: mass units only, its value only with density on; greyed (labels and the button's face) rather than hidden
	// (§ 21.10)
	bool mass = (TC_SettingDDI(TCset.QuantityUnit[r]) == 6);
	bool density = mass && (TCset.DensityOn[r] == 1);
	VT_SendToggle(VT_ID_SET_DENSITYON_FILL, VT_SLOT_SET_DENSITYON, TCset.DensityOn[r] == 1, mass, "On", "Off", VT_SentSet[VT_SET_SENT_DENSITYON], budget);
	VT_SendFontColour(VT_ID_FONT_DENSITY, mass ? VT_BLACK : VT_GREY, VT_SentSet[VT_SET_SENT_DENSITY_COLOUR], budget);
	// kg: the kg/m3 input, otherwise the general one (§ 21.18 D1); both enabled with density
	bool kg = (TC_ShownUnit(r) == TC_QTY_KG);
	VT_SendShown(VT_ID_SET_DENSITY_GEN_C, !kg, VT_SentSet[VT_SET_SENT_DENSITY_GEN_SHOWN], budget);
	VT_SendShown(VT_ID_SET_DENSITY_KGM3_C, kg, VT_SentSet[VT_SET_SENT_DENSITY_KG_SHOWN], budget);
	VT_SendEnabled(VT_ID_SET_DENSITY, density, VT_SentSet[VT_SET_SENT_DENSITY_ENABLED], budget);
	VT_SendEnabled(VT_ID_SET_DENSITY_KGM3, density, VT_SentSet[VT_SET_SENT_DENSITY_KG_ENABLED], budget);
	VT_SendFontColour(VT_ID_FONT_DENSITY_VALUE, density ? VT_BLACK : VT_GREY, VT_SentSet[VT_SET_SENT_DENSITY_VALUE_COLOUR], budget);
	VT_SendNumber(VT_ID_SET_DENSITY_VAR, VT_Thousandths(TCset.Density[r] * VT_DensityFactor(r)), VT_SentSet[VT_SET_SENT_DENSITY], budget);
	VT_SendNumber(VT_ID_SET_MINMODE_VAR, TCset.MinMode[r], VT_SentSet[VT_SET_SENT_MINMODE], budget);
	bool minimum = (TCset.MinMode[r] != TC_MIN_OFF);
	// the min value greyed (label, unit, disabled input) with the minimum Off, not hidden (user 2026-12-13, as density)
	VT_SendEnabled(VT_ID_SET_MINVALUE, minimum, VT_SentSet[VT_SET_SENT_MINVALUE_SHOWN], budget);
	VT_SendFontColour(VT_ID_FONT_MINVALUE, minimum ? VT_BLACK : VT_GREY, VT_SentSet[VT_SET_SENT_MINVALUE_COLOUR], budget);
	// by speed: km/h or mph (§ 26); fixed: per minute in the product's unit (stored metric, Units_Plan.md § 9)
	float minValue = (TCset.MinMode[r] == TC_MIN_SPEED) ? VT_SpeedOut(TCset.MinValue[r]) : TCset.MinValue[r] / VT_QtyFactor(r);
	VT_SendNumber(VT_ID_SET_MINVALUE_VAR, VT_Tenths(minValue), VT_SentSet[VT_SET_SENT_MINVALUE], budget);
	// § 28 V1: rate alarm; its band greyed while Off, not hidden (user 2026-12-13, as density)
	bool alarm = (TCset.AlarmOn[r] == 1);
	VT_SendToggle(VT_ID_SET_ALARM_FILL, VT_SLOT_SET_ALARM, alarm, true, "On", "Off", VT_SentSet[VT_SET_SENT_ALARM], budget);
	VT_SendEnabled(VT_ID_SET_BAND, alarm, VT_SentSet[VT_SET_SENT_BAND_SHOWN], budget);
	VT_SendFontColour(VT_ID_FONT_BAND, alarm ? VT_BLACK : VT_GREY, VT_SentSet[VT_SET_SENT_BAND_COLOUR], budget);
	VT_SendNumber(VT_ID_SET_BAND_VAR, TCset.AlarmBand[r], VT_SentSet[VT_SET_SENT_BAND], budget);
	VT_SendToggle(VT_ID_SET_ENABLED_FILL, VT_SLOT_SET_ENABLED, TC_ProductOn(r), true, "Enabled", "Disabled", VT_SentSet[VT_SET_SENT_ENABLED], budget);	// § 7.3
	// Fan_Monitor_Design.md: a fan's lines in place of the rate lines, and its keys (Home, Back)
	bool fan = TC_IsFan(r);
	uint16_t skm = fan ? VT_ID_SKM_PSET_FAN : VT_ID_SKM_PSET;
	if (skm != VT_SentSetSkm && budget > 0)
	{
		budget--;
		if (ISOBUSvt->send_change_softkey_mask(isobus::VirtualTerminalClient::MaskType::DataMask, VT_ID_MASK_PSET, skm)) VT_SentSetSkm = skm;
	}
	VT_SendShown(VT_ID_SET_RATE_C, !fan, VT_SentSet[VT_SET_SENT_RATE_SHOWN], budget);
	VT_SendShown(VT_ID_SET_FAN_C, fan, VT_SentSet[VT_SET_SENT_FAN_SHOWN], budget);
	if (fan)
	{
		VT_SendNumber(VT_ID_SET_FAN_PPR_VAR, static_cast<uint32_t>(Sensor[r].MeterCal * 100.0f + 0.5f), VT_SentSet[VT_SET_SENT_FAN_PPR], budget);
		VT_SendNumber(VT_ID_SET_FAN_LOW_VAR, TCset.FanLowRPM[r], VT_SentSet[VT_SET_SENT_FAN_LOW], budget);
		VT_SendNumber(VT_ID_SET_FAN_HIGH_VAR, TCset.FanHighRPM[r], VT_SentSet[VT_SET_SENT_FAN_HIGH], budget);
	}
}

// the selected product's PID fields: First - Last (the PID page or the advanced page)
void VT_ScanPid(uint8_t first, uint8_t last, uint8_t& budget)
{
	uint8_t r = VT_Selected;
	if (first == 0) VT_SendShown(VT_ID_PID_TIMED_CONTAINER, Sensor[r].ControlType == TimedCombo_ct, VT_SentPidTimedShown, budget);
	for (uint8_t f = first; f <= last; f++) VT_SendNumber(VT_ID_PID_VAR_BASE + f, TC_PidGet(r, f), VT_SentPid[f], budget);
}

// § 28 V4, RC's pattern (clsAlarm.UpdateSound: its buzzer loops until silenced or cleared): Control Audio Signal,
// 255 activations of 300 ms on / 200 ms off at 3000 Hz (a single-tone terminal ignores the frequency), sent again
// every 60 s so it never runs out, and at once for a new alarm; stopped (0 activations) once no unsilenced alarm is
// left. A terminal without audio ignores it.
void VT_UpdateAlarmSound(uint8_t AlarmCount)
{
	if (AlarmCount > 0)
	{
		if (!VT_SoundOn || AlarmCount > VT_SoundCount || millis() - VT_SoundSentAt >= VT_ALARM_SOUND_REPEAT_MS)
		{
			if (ISOBUSvt->send_control_audio_signal(255, 3000, 300, 200))
			{
				VT_SoundOn = true;
				VT_SoundSentAt = millis();
			}
		}
	}
	else if (VT_SoundOn)
	{
		if (ISOBUSvt->send_control_audio_signal(0, 0, 0, 0)) VT_SoundOn = false;
	}
	VT_SoundCount = AlarmCount;
}

// ---- short notes (Rx_HandBack_vs_OffMap_Design.md § 7.4) ----
// A message on the bar for 5 s, every page, then gone (alarms show over it); one short tone with it if the More page's
// Message beep is on (one setting for all products) and no alarm sound is playing.
const uint32_t VT_NOTE_MS = 5000;
const uint32_t VT_RATE0_AFTER_MS = 2000;	// target 0 this long in a row before the note (zone edges, look-ahead)
uint8_t VT_NotePrevRx[TCmaxRates];			// VT_RxState at the last scan (0 = off at boot)
uint32_t VT_Rate0Since[TCmaxRates];			// 0 = not applying at 0
bool VT_Rate0Noted[TCmaxRates];				// noted; again only after its rate was above 0 or master off / on

void VT_Note(const char* text)
{
	VT_Message(text);
	VT_MessageUntil = millis() + VT_NOTE_MS;
	if (VT_MessageUntil == 0) VT_MessageUntil = 1;
	if (TCset.NoteTone == 1 && !VT_SoundOn) ISOBUSvt->send_control_audio_signal(1, 3000, 200, 0);
}

// a refused key, value or Save (user 2026-12-11): the reason on the bar and two short beeps (a note has one, the rate
// alarm repeats), so a refusal isn't missed; off with Message beep, none while an alarm tone sounds
void VT_Refused(const char* text)
{
	VT_Message(text);
	if (TCset.NoteTone == 1 && !VT_SoundOn) ISOBUSvt->send_control_audio_signal(2, 3000, 150, 100);
}

// Pressure / Relays pages (user 2026-12-12): Back or Home with unsaved changes stays on the page once, refused;
// pressed again within 5 s it leaves and the changes are dropped. Any other key, value or button asks again.
const uint32_t VT_LEAVE_AGAIN_MS = 5000;
uint32_t VT_LeaveAskedAt = 0;		// 0 = not asked
uint16_t VT_LeaveAskedMask = 0;

// true: the page may be left (nothing unsaved, or asked again in time)
bool VT_MayLeave()
{
	bool Result = true;
	bool edited = (VT_ActiveMask == VT_ID_MASK_PRESSURE && VT_PrEdited) || (VT_ActiveMask == VT_ID_MASK_RELAYS && VT_RlEdited)
		|| (VT_ActiveMask == VT_ID_MASK_PRIME && VT_PmEdited)	// Prime_Isobus_Design.md V4
		|| (VT_ActiveMask == VT_ID_MASK_OFFSET && VT_OfEdited)	// P6 D
		|| (VT_ActiveMask == VT_ID_MASK_OUTPUT && VT_OtEdited);	// P5 E3
	if (edited)
	{
		bool again = (VT_LeaveAskedAt != 0 && VT_LeaveAskedMask == VT_ActiveMask && millis() - VT_LeaveAskedAt < VT_LEAVE_AGAIN_MS);
		if (again)
		{
			const char* dropped = "Relays: not saved";
			if (VT_ActiveMask == VT_ID_MASK_PRESSURE) dropped = "Pressure: not saved";
			else if (VT_ActiveMask == VT_ID_MASK_PRIME) dropped = "Prime: not saved";
			else if (VT_ActiveMask == VT_ID_MASK_OUTPUT) dropped = "Output: not saved";
			else if (VT_ActiveMask == VT_ID_MASK_OFFSET) dropped = "Offset: not saved";
			VT_Message(dropped);
			VT_LeaveAskedAt = 0;
		}
		else
		{
			VT_Refused("Not saved: Save or press again");
			VT_LeaveAskedAt = millis();
			if (VT_LeaveAskedAt == 0) VT_LeaveAskedAt = 1;
			VT_LeaveAskedMask = VT_ActiveMask;
			Result = false;
		}
	}
	return Result;
}

// adds ", name" (or "name" first) to a note's list of products
void VT_NoteAdd(char* list, size_t size, uint8_t r)
{
	char name[TC_NameLength + 12];
	VT_NameText(r, name, sizeof(name));
	size_t used = strlen(list);
	if (used < size) snprintf(list + used, size - used, "%s%s", (used > 0) ? ", " : "", name);
}

// every scan: a TC hand-back while Rx is on here, and a product applying at a rate of 0
void VT_UpdateNotes()
{
	char handBack[VT_MESSAGE_LENGTH + 1] = "";
	char tcZero[VT_MESSAGE_LENGTH + 1] = "";
	char baseZero[VT_MESSAGE_LENGTH + 1] = "";
	for (uint8_t i = 0; i < VT_ProductCount() && i < TCmaxRates; i++)
	{
		uint8_t rx = VT_RxState(i);
		bool on = TC_ProductOn(i) && !TC_IsFan(i);	// a fan has no Rx (Fan_Monitor_Design.md)
		// the TC's 158 went 1 -> 0 while Rx is on here (§ 7.8: not the board's own refusal, which the operator chose)
		if (on && rx == VT_RX_HANDBACK && (VT_NotePrevRx[i] == VT_RX_MAP || VT_NotePrevRx[i] == VT_RX_DEFAULT)) VT_NoteAdd(handBack, sizeof(handBack), i);
		VT_NotePrevRx[i] = rx;

		// rate 0 (the rate the board runs, TC_EffectiveRate), applying in auto: on a drop and at the start of applying,
		// once until its rate is above 0 again or master goes off
		float rate = TC_EffectiveRate(i);
		if (!MasterOn || rate > 0.0f) VT_Rate0Noted[i] = false;
		bool applying = MasterOn && (RelayLo || RelayHi) && AutoOn[i] && on && SensorConnected[i]
			&& VT_HasUnits(i) && !TC_CalActive && Sensor[i].ControlType != Fan_ct;
		if (applying && rate <= 0.0f)
		{
			if (VT_Rate0Since[i] == 0) VT_Rate0Since[i] = millis() | 1;
			else if (!VT_Rate0Noted[i] && static_cast<int32_t>(millis() - VT_Rate0Since[i]) >= static_cast<int32_t>(VT_RATE0_AFTER_MS))
			{
				VT_Rate0Noted[i] = true;
				bool tcRate = (rx == VT_RX_MAP || rx == VT_RX_DEFAULT);	// the TC's setpoint, else the VT base rate
				if (tcRate) VT_NoteAdd(tcZero, sizeof(tcZero), i);
				else VT_NoteAdd(baseZero, sizeof(baseZero), i);
			}
		}
		else
		{
			VT_Rate0Since[i] = 0;
		}
	}

	char text[VT_MESSAGE_LENGTH + 1] = "";
	size_t used = 0;
	if (handBack[0] != 0) used += snprintf(text + used, sizeof(text) - used, "Rx off at rate source: %s", handBack);
	if (tcZero[0] != 0 && used < sizeof(text)) used += snprintf(text + used, sizeof(text) - used, "%sTC rate 0: %s", (used > 0) ? "; " : "", tcZero);
	if (baseZero[0] != 0 && used < sizeof(text)) snprintf(text + used, sizeof(text) - used, "%sBase rate 0: %s", (used > 0) ? "; " : "", baseZero);
	if (text[0] != 0) VT_Note(text);
}

// strings of every page (sent only when they change); numbers only for the page shown (budget)
void VT_Scan()
{
	uint8_t budget = VT_SCAN_BUDGET;
	char text[VT_MAX_TEXT + 1];
	if (VT_Selected >= VT_ProductCount()) VT_Selected = 0;	// the product count went down
	uint8_t r = VT_Selected;

	// designator, header and footer
	snprintf(text, sizeof(text), "RC %u", MDL.ID);
	VT_Want(VT_SLOT_DESIGNATOR, text);
	// message bar (§ 21.15): a message for 4 s, else the No TC warning (TC down 10 s), else hidden
	if (VT_MessageUntil != 0 && static_cast<int32_t>(millis() - VT_MessageUntil) >= 0) VT_MessageUntil = 0;
	// V2: the TC changed auto / manual (AOG's ISOBUS button, a field opened, a connect), so the operator sees why
	if (TC_AutoSecByTC != 0)
	{
		VT_Message((TC_AutoSecByTC == 1) ? "Sections: auto (TC)" : "Sections: manual (TC)");
		TC_AutoSecByTC = 0;
	}
	// F5: only after 10 s down in a row, so a boot connect or a DDOP re-upload (a units change) doesn't show it
	static uint32_t tcDownSince = 0;	// 0 = connected
	bool noTC = false;
	if (ISOBUStc->get_is_connected()) tcDownSince = 0;
	else
	{
		if (tcDownSince == 0) tcDownSince = millis() | 1;
		// F7: a re-upload the board started itself restarts the count, so several quick units changes don't show it
		uint32_t from = tcDownSince;
		if (TC_ReuploadAt != 0 && static_cast<int32_t>(TC_ReuploadAt - from) > 0) from = TC_ReuploadAt;
		noTC = static_cast<int32_t>(millis() - from) >= static_cast<int32_t>(VT_NO_TC_AFTER_MS);	// signed, as noRate below
	}
	// No TC rate (user 2026-12-01): every page, while a product's Rx is on and the TC's rate isn't applied, after
	// VT_NO_TC_RATE_AFTER_MS in a row so the 158 handshake or a DDOP re-upload doesn't flash it. First product + "+N more".
	static uint32_t noRateSince = 0;	// 0 = no product without a TC rate
	uint8_t noRateCount = 0;
	uint8_t noRateFirst = 0;
	for (uint8_t i = 0; i < VT_ProductCount(); i++)
	{
		if (VT_NoTcRate(i))
		{
			if (noRateCount == 0) noRateFirst = i;
			noRateCount++;
		}
	}
	if (noRateCount == 0) noRateSince = 0;
	else if (noRateSince == 0) noRateSince = millis() | 1;
	// signed: a start set to millis() | 1 can be 1 ms ahead, which unsigned reads as ~49 days (flashed the line)
	bool noRate = (noRateSince != 0) && static_cast<int32_t>(millis() - noRateSince) >= static_cast<int32_t>(VT_NO_TC_RATE_AFTER_MS);
	// No speed source (user 2026-12-06): master on, no ISOBUS speed (its 1 s timeout) and no wheel sensor pin, for
	// VT_NO_TC_RATE_AFTER_MS in a row so a short gap in the speed messages doesn't flash it
	static uint32_t noSpeedSince = 0;	// 0 = a source, or master off
	if (!MasterOn || SPEED_HasISOBUSSpeed() || MDL.WheelSpeedPin != NC) noSpeedSince = 0;
	else if (noSpeedSince == 0) noSpeedSince = millis() | 1;
	bool noSpeed = (noSpeedSince != 0) && static_cast<int32_t>(millis() - noSpeedSince) >= static_cast<int32_t>(VT_NO_TC_RATE_AFTER_MS);
	VT_UpdateNotes();	// Rx_HandBack_vs_OffMap_Design.md § 7.4: short notes (a message, shown first below)
	// § 23 V4: on the product page the bar shows the product's status when nothing else is up
	bool status = (VT_ActiveMask == VT_ID_MASK_PRODUCT);
	if (VT_MessageUntil != 0) VT_Want(VT_SLOT_MESSAGE, VT_MessageText);
	else if (noTC) VT_Want(VT_SLOT_MESSAGE, TC_AutoSections ? VT_NO_TC_TEXT : VT_NO_TC_MANUAL_TEXT);
	else if (TC_PrimeOn)
	{
		// Prime_Isobus_Design.md V3: the countdown; with end on movement the time counts while below the end speed
		char primeText[VT_MESSAGE_LENGTH + 1];
		if (TC_PrimeBypassing()) snprintf(primeText, sizeof(primeText), "Bypass priming: %u s", TC_PrimeSecondsLeft());	// § 12 B15
		else if (TCset.PrimeEndOnMove) snprintf(primeText, sizeof(primeText), "Priming until moving: %u s", TC_PrimeSecondsLeft());
		else snprintf(primeText, sizeof(primeText), "Priming: %u s", TC_PrimeSecondsLeft());
		VT_Want(VT_SLOT_MESSAGE, primeText);
	}
	else if (TC_PrimeArmed)
	{
		// Prime_Isobus_Design.md § 9: armed, waiting for master (30 s)
		char armText[VT_MESSAGE_LENGTH + 1];
		snprintf(armText, sizeof(armText), "Prime armed: turn Master on (%u s)", TC_PrimeArmSecondsLeft());
		VT_Want(VT_SLOT_MESSAGE, armText);
	}
	else if (noRate)
	{
		char name[TC_NameLength + 12];
		VT_NameText(noRateFirst, name, sizeof(name));
		char noRateText[VT_MESSAGE_LENGTH + 1];
		if (noRateCount > 1) snprintf(noRateText, sizeof(noRateText), "No Rx rate available: %s +%u", name, noRateCount - 1);
		else snprintf(noRateText, sizeof(noRateText), "No Rx rate available: %s", name);
		VT_Want(VT_SLOT_MESSAGE, noRateText);
	}
	else if (noSpeed) VT_Want(VT_SLOT_MESSAGE, "No speed source");
	else if (status)
	{
		char statusText[VT_MESSAGE_LENGTH + 1];
		VT_StatusText(r, statusText, sizeof(statusText));
		VT_Want(VT_SLOT_MESSAGE, statusText);
	}
	// F6: shown only once its new text is on the VT (no stale text); hidden at once; kept shown while its text changes
	bool barWanted = (VT_MessageUntil != 0) || noTC || TC_PrimeOn || TC_PrimeArmed || noRate || noSpeed || status;
	const VT_StringSlot& bar = VT_Str[VT_SLOT_MESSAGE];
	bool textThere = bar.SentValid && (strcmp(bar.Want, bar.Sent) == 0);
	bool barShown = (VT_SentMessageShown == 1);
	// § 28 V3: a rate alarm is top priority: the red button over the bar, kept while
	// silenced (as RC's alarm button: silencing stops only the sound). The bar's own text below goes on as before
	// and shows again once every alarm has cleared.
	// The text flashes as RC's alarm button: every 0.5 s it swaps between "Rate low (N)" and "<n>. <name>", silenced
	// or not (user 2026-12-04). Own timer: a key forces an early scan, which mustn't flip it.
	// VT_Pressure_Design.md § 3.8: the pressure gate's alarm counts with them and shows first (steady text)
	TC_UpdatePressureAlarm();
	uint8_t pressAlarm = TC_PressureAlarm();
	uint8_t alarmCount = TC_AlarmCount(true) + ((pressAlarm != TC_PRESS_ALARM_NONE) ? 1 : 0);
	// the alarm text before this scan's: the bar shows once either half of the flashing pair is on the VT. Checked
	// only against this scan's new text, it never matched (it changes every scan and goes out after the check), so the
	// bar showed only after a key's early scan (fan bench 2026-12-04).
	static char prevAlarmText[VT_MAX_TEXT + 1] = "";
	if (alarmCount > 0)
	{
		if (static_cast<int32_t>(millis() - VT_AlarmFlipAt) >= 0)
		{
			strcpy(prevAlarmText, VT_Str[VT_SLOT_ALARM].Want);
			VT_AlarmFlash = !VT_AlarmFlash;
			VT_AlarmFlipAt = millis() + VT_ALARM_FLASH_MS;
		}
		uint8_t a = TC_AlarmFirst();
		char alarmText[VT_MESSAGE_LENGTH + 1];
		if (pressAlarm != TC_PRESS_ALARM_NONE)
		{
			// plain hyphen: the VT's ISO 8859-1 font has no dash
			const char* kind = (pressAlarm == TC_PRESS_ALARM_LATCHED) ? "Pressure latched - master off" : "Pressure high";
			if (alarmCount > 1) snprintf(alarmText, sizeof(alarmText), "%s (%u)", kind, alarmCount);
			else snprintf(alarmText, sizeof(alarmText), "%s", kind);
		}
		else if (VT_AlarmFlash)
		{
			const char* kind = (TC_AlarmKind[a] == TC_ALARM_HIGH) ? "Rate high" : "Rate low";
			if (TC_IsFan(a)) kind = (TC_AlarmKind[a] == TC_ALARM_HIGH) ? "Fan high" : "Fan low";	// Fan_Monitor_Design.md
			if (alarmCount > 1) snprintf(alarmText, sizeof(alarmText), "%s (%u)", kind, alarmCount);
			else snprintf(alarmText, sizeof(alarmText), "%s", kind);
		}
		else
		{
			char name[TC_NameLength + 12];
			VT_NameText(a, name, sizeof(name));
			snprintf(alarmText, sizeof(alarmText), "%u. %s", a + 1, name);
		}
		VT_Want(VT_SLOT_ALARM, alarmText);
	}
	else
	{
		VT_AlarmFlash = false;		// the next alarm starts on "Rate low" / "Rate high"
		VT_AlarmFlipAt = millis();
		prevAlarmText[0] = 0;		// no stale text from an earlier alarm
	}
	const VT_StringSlot& alarmSlot = VT_Str[VT_SLOT_ALARM];
	bool alarmTextThere = alarmSlot.SentValid && (strcmp(alarmSlot.Want, alarmSlot.Sent) == 0
		|| (prevAlarmText[0] != 0 && strcmp(prevAlarmText, alarmSlot.Sent) == 0));
	bool alarmShown = (alarmCount > 0) && (alarmTextThere || VT_SentAlarmShown == 1);
	uint8_t barBudget = 2;		// its own: the pages' number budget is spent below
	VT_SendShown(VT_ID_ALARM_C, alarmShown, VT_SentAlarmShown, barBudget);
	VT_SendShown(VT_ID_MESSAGE_BAR, (barWanted && (textThere || barShown)) || alarmShown, VT_SentMessageShown, barBudget);
	VT_UpdateAlarmSound(TC_AlarmCount(false) + ((pressAlarm != TC_PRESS_ALARM_NONE && !TC_PressSilenced) ? 1 : 0));	// unsilenced only
	for (uint8_t i = 0; i < VT_ProductCount(); i++)
	{
		VT_Want(VT_SLOT_UNIT_BASE + i, VT_UnitText(i));
		VT_Want(VT_SLOT_STATE_BASE + i, VT_StateText(i));
	}

	// names (§ 21 V5)
	for (uint8_t i = 0; i < VT_ProductCount(); i++)
	{
		VT_NameText(i, text, sizeof(text));
		VT_Want(VT_SLOT_ROW_NAME_BASE + i, text);
		VT_Want(VT_SLOT_O_NAME_BASE + i, text);
	}

	// product settings and PID pages (the selected product)
	VT_NameText(r, text, sizeof(text));
	VT_Want(VT_SLOT_SET_TITLE, text);
	VT_Want(VT_SLOT_SET_NAME, TCset.Name[r][0] ? TCset.Name[r] : " ");	// a space: an empty Want isn't sent
	char pidTitle[VT_MAX_TEXT + 1];
	snprintf(pidTitle, sizeof(pidTitle), "PID: %s", text);
	VT_Want(VT_SLOT_PID_TITLE, pidTitle);
	snprintf(pidTitle, sizeof(pidTitle), "PID 2: %s", text);
	VT_Want(VT_SLOT_PID2_TITLE, pidTitle);
	// fixed minimum per minute in the product's unit (stored litres, kg or seeds per minute, shown / VT_QtyFactor)
	char minUnit[12];
	snprintf(minUnit, sizeof(minUnit), "%s/min", VT_QtyAbbr(r));
	VT_Want(VT_SLOT_SET_MINVALUE_UNIT, (TCset.MinMode[r] == TC_MIN_SPEED) ? VT_SpeedAbbr() : minUnit);
	// density = quantity units per meter unit, for mass units only (§ 21.10): the meter is volumetric, so the unit
	// is named as farmers use it (RC: lb/min / density = ft3/min). No unit shown for the others (§ 21.12).
	const char* DensityUnit = " ";
	uint8_t shown = TC_ShownUnit(r);
	if (shown == TC_QTY_LB) DensityUnit = "lb/ft3";
	else if (shown == TC_QTY_KG) DensityUnit = "kg/m3";	// § 21.18 D1 (stored kg per litre)
	else if (shown == TC_QTY_TONNE) DensityUnit = "t/m3";
	VT_Want(VT_SLOT_SET_DENSITY_UNIT, DensityUnit);
	VT_Want(VT_SLOT_SET_STATUS, (TCset.UnitsPerISO[r] > 0.0f || TC_IsFan(r)) ? " " : "Set the density value: rate not applied");

	// product page: "1. PD1", the number as RC's main screen (user 2026-12-06)
	char pTitle[VT_MAX_TEXT + 1];
	snprintf(pTitle, sizeof(pTitle), "%u. %s", r + 1, text);
	VT_Want(VT_SLOT_P_TITLE, pTitle);
	VT_Want(VT_SLOT_P_TARGET_UNIT, VT_UnitText(r));
	VT_Want(VT_SLOT_P_ACTUAL_UNIT, VT_UnitText(r));
	// § 23: Tank / Area button texts, units, tank page, settings units, More and confirm pages
	VT_Want(VT_SLOT_P_TANK_LABEL, BinEmpty[r] ? "Bin empty" : (TCtk.ShowLeft ? "Tank left" : "Tank applied"));	// 12 characters fit
	VT_Want(VT_SLOT_P_TANK_UNIT, VT_QtyAbbr(r));
	VT_Want(VT_SLOT_P_AREA_LABEL, TCtk.ShowAreaLeft ? "Area left" : "Area applied");
	char tankTitle[VT_MAX_TEXT + 1];
	snprintf(tankTitle, sizeof(tankTitle), "%s: tank", text);
	VT_Want(VT_SLOT_T_TITLE, tankTitle);
	for (uint8_t i = 0; i < 3; i++) VT_Want(VT_SLOT_T_UNIT_BASE + i, VT_QtyAbbr(r));
	VT_Want(VT_SLOT_SET_BASERATE_UNIT, VT_PerAreaUnit(r));
	// meter cal per meter unit (VT_MeterFactor): density on = the volume the density is per, else the product's unit
	char calUnit[10];
	const char* meterUnit = VT_QtyAbbr(r);
	if (TCset.DensityOn[r] == 1)
	{
		if (shown == TC_QTY_LB) meterUnit = "ft3";
		else if (shown == TC_QTY_TONNE) meterUnit = "m3";
		else meterUnit = "L";
	}
	snprintf(calUnit, sizeof(calUnit), "/%s", meterUnit);
	VT_Want(VT_SLOT_SET_METERCAL_UNIT, calUnit);
	snprintf(tankTitle, sizeof(tankTitle), "%s: More", text);	// § 28 Q4
	VT_Want(VT_SLOT_M_TITLE, tankTitle);
	snprintf(tankTitle, sizeof(tankTitle), "for %s?", text);
	if (VT_ConfirmAction == VT_CONFIRM_DEFAULT_RELAYS) snprintf(tankTitle, sizeof(tankTitle), "all to Output?");	// no product
	else if (VT_ConfirmAction == VT_CONFIRM_DEFAULT_OUTPUT) snprintf(tankTitle, sizeof(tankTitle), "for all products?");	// P5 R8
	VT_Want(VT_SLOT_Q_LINE2, tankTitle);
	const char* question = "Reset applied quantity";
	if (VT_ConfirmAction == VT_CONFIRM_RESET_AREA) question = "Reset applied area";
	else if (VT_ConfirmAction == VT_CONFIRM_DEFAULT_PID) question = "Reset PID to defaults";
	else if (VT_ConfirmAction == VT_CONFIRM_DEFAULT_PID2) question = "Reset PID 2 to defaults";
	else if (VT_ConfirmAction == VT_CONFIRM_DEFAULT_MORE) question = "Reset More to defaults";
	else if (VT_ConfirmAction == VT_CONFIRM_DEFAULT_RELAYS) question = "Reset relays";
	else if (VT_ConfirmAction == VT_CONFIRM_DEFAULT_OUTPUT) question = "Reset outputs";
	VT_Want(VT_SLOT_Q_LINE1, question);

	// setup page
	snprintf(text, sizeof(text), "%u", MDL.ID);
	VT_Want(VT_SLOT_S_MODULE, text);
	char description[17];
	memcpy(description, MDLboard.Text, 16);
	description[16] = 0;
	VT_Want(VT_SLOT_S_DESCRIPTION, description[0] ? description : " ");	// a space: an empty Want isn't sent

	// unit texts (§ 26 V5) and what is in use (V6)
	bool distImperial = VT_DistanceImperial();
	VT_Want(VT_SLOT_SPEED_UNIT, VT_SpeedAbbr());
	VT_Want(VT_SLOT_C_SPEED_UNIT, VT_SpeedAbbr());
	VT_Want(VT_SLOT_WIDTH_UNIT, distImperial ? "ft" : "m");
	VT_Want(VT_SLOT_W_TOTAL_UNIT, distImperial ? "ft" : "m");
	for (uint8_t i = 0; i < 2; i++) VT_Want(VT_SLOT_W_HEAD_BASE + i, distImperial ? "Width, in" : "Width, cm");
	VT_Want(VT_SLOT_P_AREA_UNIT, VT_AreaAbbr());
	VT_Want(VT_SLOT_T_AREA_UNIT, VT_AreaAbbr());
	snprintf(text, sizeof(text), "In use: %s, %s, %s", VT_AreaAbbr(), VT_SpeedAbbr(), VT_PressureAbbr());	// pressure: user 2026-12-13
	VT_Want(VT_SLOT_S_UNITS_INUSE, text);
	// VT_Pressure_Design.md § 3.5 / 3.7: run page (8 wide, right-aligned: blank = 8 spaces) and the Pressure page
	VT_PressureText(text, sizeof(text), 8);
	VT_Want(VT_SLOT_PRESSURE, text);
	VT_Want(VT_SLOT_PR_UNIT, VT_PressureAbbr());
	if (!VT_PressureText(text, sizeof(text), 0)) strcpy(text, "No reading");
	VT_Want(VT_SLOT_PR_NOW, text);
	VT_Want(VT_SLOT_PM_SPEED_UNIT, VT_SpeedAbbr());	// Prime_Isobus_Design.md V4
	VT_Want(VT_SLOT_PM_END_UNIT, VT_SpeedAbbr());
	// Prime_Isobus_Design.md V3: why prime ended, once
	if (TC_PrimeTakeSkipNote())
	{
		// P5 G2: the app's "Not primed (no bypass): ...", shortened to fit the 39-character bar: "Not primed: Tank 1, NH3"
		char skipped[VT_MESSAGE_LENGTH + 1];
		size_t len = snprintf(skipped, sizeof(skipped), "Not primed: ");
		bool first = true;
		for (uint8_t p = 0; p < TCmaxRates && len < sizeof(skipped) - 1; p++)
		{
			if (TC_RowUsed(p) && !TC_HasBypass(p))
			{
				char name[TC_NameLength + 1];
				VT_NameText(p, name, sizeof(name));
				len += snprintf(skipped + len, sizeof(skipped) - len, "%s%s", first ? "" : ", ", name);
				if (len >= sizeof(skipped)) len = sizeof(skipped) - 1;
				first = false;
			}
		}
		VT_Message(skipped);
	}
	uint8_t primeEnd = TC_PrimeTakeEndReason();
	if (primeEnd == TC_PRIME_END_TIME) VT_Message("Prime ended: time");
	else if (primeEnd == TC_PRIME_END_MOVING) VT_Message("Prime ended: moving");
	else if (primeEnd == TC_PRIME_END_MASTER) VT_Message("Prime ended: master off");
	else if (primeEnd == TC_PRIME_END_CAL) VT_Message("Prime ended: calibration");
	else if (primeEnd == TC_PRIME_END_BUTTON) VT_Message("Prime stopped");
	else if (primeEnd == TC_PRIME_DISARM_TIME || primeEnd == TC_PRIME_DISARM_BUTTON) VT_Message("Prime disarmed");	// § 9
	else if (primeEnd == TC_PRIME_DISARM_CAL) VT_Message("Prime disarmed: calibration");
	else if (primeEnd == TC_PRIME_NOT_STARTED)
	{
		char notStarted[VT_MESSAGE_LENGTH + 1];
		snprintf(notStarted, sizeof(notStarted), "Prime not started: %s", TC_PrimeRefusal);
		VT_Refused(notStarted);		// with the refusal beep
	}

	// calibration page (§ 20)
	if (TC_CalBin >= 0)
	{
		uint8_t c = TC_CalBin;
		char name[TC_NameLength + 1];
		VT_NameText(c, name, sizeof(name));
		snprintf(text, sizeof(text), "Calibrate %s", name);
		VT_Want(VT_SLOT_C_TITLE, text);
		VT_Want(VT_SLOT_C_TYPE, TC_ControlTypeName(Sensor[c].ControlType));	// set on the product settings page (§ 21)
		const char* step = TCset.CalLocked[c] ? "2: Catch test" : "1: Find PWM";
		if (TC_CalRunP[c]) step = TC_CalStep2P[c] ? "2: Catch test, running" : "1: Find PWM, running";
		VT_Want(VT_SLOT_C_STEP, step);
		VT_Want(VT_SLOT_C_RATE_UNIT, VT_PerAreaUnit(c));
		VT_Want(VT_SLOT_C_TARGET_UNIT, VT_PerMinUnit(c));
		VT_Want(VT_SLOT_C_ACTUAL_UNIT, VT_PerMinUnit(c));
		VT_Want(VT_SLOT_C_EXPECTED_UNIT, VT_AmountUnit(c));
		VT_Want(VT_SLOT_C_MEASURED_UNIT, VT_AmountUnit(c));
	}
	VT_Want(VT_SLOT_KEY_CAL_RUN, TC_CalRunning ? "Stop" : "Start");
	VT_Want(VT_SLOT_KEY_CAL_RUN_BLACK, TC_CalRunning ? "Stop" : "Start");
	for (uint8_t i = 0; i < VT_ProductCount(); i++) VT_Want(VT_SLOT_O_STEP_BASE + i, TC_CalCanSelect(i) ? VT_CalStepShort(i) : "Fan");
	if (TC_CalEvent == TC_CAL_EVENT_LOCKED)
	{
		snprintf(text, sizeof(text), "P%u: step 1 done", TC_CalEventBin + 1);
		VT_Message(text);
	}
	else if (TC_CalEvent == TC_CAL_EVENT_TIMEOUT) VT_Message("Stopped: 5 min limit");
	TC_CalEvent = TC_CAL_EVENT_NONE;

	VT_ScanKeys(budget);
	if (VT_ActiveMask == VT_ID_MASK_PSET || VT_ActiveMask == VT_ID_MASK_MORE) VT_ScanSettings(budget);
	else if (VT_ActiveMask == VT_ID_MASK_TANK) VT_ScanTank(budget);
	else if (VT_ActiveMask == VT_ID_MASK_SECTIONS) VT_ScanSections(budget);
	else if (VT_ActiveMask == VT_ID_MASK_SETUP)
	{
		VT_SendNumber(VT_ID_S_UNITS_VAR, TCun.Mode, VT_SentSUnits, budget);	// § 26 V6
		VT_SendNumber(VT_ID_S_PUNIT_VAR, TCset.PressUnit, VT_SentSPUnit, budget);	// VT_Pressure_Design.md § 3.6
		VT_SendToggle(VT_ID_SET_TONE_FILL, VT_SLOT_SET_TONE, TCset.NoteTone == 1, true, "On", "Off", VT_SentSet[VT_SET_SENT_TONE], budget);	// § 7.4, Message beep
	}
	else if (VT_ActiveMask == VT_ID_MASK_PRESSURE) VT_ScanPressure(budget);
	else if (VT_ActiveMask == VT_ID_MASK_PRIME) VT_ScanPrime(budget);
	else if (VT_ActiveMask == VT_ID_MASK_RELAYS) VT_ScanRelays(budget);
	else if (VT_ActiveMask == VT_ID_MASK_OFFSET) VT_ScanOffset(budget);	// P6 D
	else if (VT_ActiveMask == VT_ID_MASK_OUTPUT) VT_ScanOutput(budget);	// P5 E7
	else if (VT_ActiveMask == VT_ID_MASK_PID) VT_ScanPid(0, VT_PID_MAIN_LAST, budget);
	else if (VT_ActiveMask == VT_ID_MASK_PIDA) VT_ScanPid(VT_PID_MAIN_LAST + 1, VT_PID_FIELDS - 1, budget);
	else if (VT_ActiveMask == VT_ID_MASK_CALO) VT_ScanCalOverview(budget);
	else if (VT_ActiveMask == VT_ID_MASK_CAL) VT_ScanCal(budget);
	else if (VT_ActiveMask == VT_ID_MASK_PRODUCT) VT_ScanProduct(budget);
	else if (VT_ActiveMask == VT_ID_MASK) VT_ScanRun(budget);
}

// ---- pages and keys ----

void VT_ShowMask(uint16_t mask)
{
	if (ISOBUSvt->send_change_active_mask(VT_ID_WORKING_SET, mask))
	{
		VT_ActiveMask = mask;
		VT_LastScan = millis() - VT_SCAN_MS;	// its values at once
	}
}

void VT_StopHold()
{
	if (VT_HeldDir != 0)
	{
		VT_HeldDir = 0;
		if (VT_HeldAuto) TC_SaveOperatorRate(VT_HeldProduct);	// V4: the base rate stored once, on release
		else if (TC_IsValveType(VT_Selected)) TC_SetManualPWM(VT_Selected, 0);	// released: the valve holds
	}
}

// + / - held: RC's rate buttons (clsRateAdjustController), every 250 ms. Manual: the PWM; auto: the base rate (V4)
void VT_UpdateHold()
{
	if (VT_HeldDir != 0)
	{
		uint8_t r = VT_Selected;
		if (millis() - VT_HeldLastEvent >= VT_HOLD_TIMEOUT_MS || VT_ActiveMask != VT_ID_MASK_PRODUCT || AutoOn[r] != VT_HeldAuto || r != VT_HeldProduct)
		{
			VT_StopHold();	// release lost, page or product left, or auto / manual changed
		}
		else if (millis() - VT_HeldLastStep >= VT_HOLD_TICK_MS)
		{
			VT_HeldLastStep = millis();
			if (VT_HeldStep == 0 || (millis() - VT_HeldSince >= static_cast<uint32_t>(VT_HeldStep) * VT_HOLD_STEP_MS && VT_HeldStep < VT_HOLD_MAX_STEP)) VT_HeldStep++;
			if (VT_HeldAuto)
			{
				// § 4.6: x or / (1 + 0.025 x step), as RC's Rate Set; from 0 it starts at 1 in the shown unit
				TC_StepOperatorRate(r, VT_HeldDir, VT_HeldStep, VT_RateIn(r, 1.0f));
			}
			else if (TC_IsValveType(r))
			{
				int16_t magnitude = abs(TC_ManualPWM[r]);
				if (magnitude < Sensor[r].MinPWM) magnitude = Sensor[r].MinPWM;	// first: jump to the minimum
				else magnitude = (magnitude + VT_VALVE_RAMP > 255) ? 255 : magnitude + VT_VALVE_RAMP;
				TC_SetManualPWM(r, magnitude * VT_HeldDir);
			}
			else
			{
				TC_SetManualPWM(r, TC_ManualPWM[r] + VT_HeldDir * VT_HeldStep * VT_MOTOR_STEP);
			}
		}
	}
}

void VT_PlusMinus(int8_t dir, isobus::VirtualTerminalClient::KeyActivationCode code)
{
	using Code = isobus::VirtualTerminalClient::KeyActivationCode;
	uint8_t r = VT_Selected;
	if (code == Code::ButtonPressedOrLatched)
	{
		if (TC_IsFan(r)) VT_Refused("A fan is monitor only");	// Fan_Monitor_Design.md: no rate, no PWM
		else
		{
			VT_HeldAuto = AutoOn[r];		// V4: auto steps the base rate, manual the PWM
			VT_HeldProduct = r;
			VT_HeldDir = dir;
			VT_HeldSince = millis();
			VT_HeldLastEvent = millis();
			VT_HeldLastStep = millis() - VT_HOLD_TICK_MS;	// first step at once
			VT_HeldStep = 0;
		}
	}
	else if (code == Code::ButtonStillHeld)
	{
		if (VT_HeldDir == dir) VT_HeldLastEvent = millis();
	}
	else
	{
		VT_StopHold();	// released or aborted
	}
}

void VT_OnKey(const isobus::VirtualTerminalClient::VTKeyEvent& event)
{
	using Code = isobus::VirtualTerminalClient::KeyActivationCode;
	if (event.objectID >= VT_ID_KEY_BASE && event.objectID < VT_ID_KEY_BASE + VT_KEY_COUNT)
	{
		uint8_t key = static_cast<uint8_t>(event.objectID - VT_ID_KEY_BASE);
		uint8_t r = VT_Selected;
		if (event.keyEvent == Code::ButtonPressedOrLatched)
		{
			if (key != VT_KEY_HOME && key != VT_KEY_BACK) VT_LeaveAskedAt = 0;	// leaving asks again
			switch (key)
			{
			case VT_KEY_HOME:
				// back to the run page (§ 21.18 H3; on the run page it shows it again); refused during a calibration run (Q4)
				VT_StopHold();
				if (VT_ActiveMask == VT_ID_MASK_CAL || VT_ActiveMask == VT_ID_MASK_CALO)
				{
					if (TC_CalRunning) VT_Refused("Stop calibration first");
					else
					{
						TC_CalClose();
						VT_ShowMask(VT_ID_MASK);
					}
				}
				else if (VT_MayLeave())		// Pressure / Relays with unsaved changes: once more to leave (§ 3.7)
				{
					VT_ShowMask(VT_ID_MASK);
				}
				break;
			case VT_KEY_MASTER:
				if (!TC_SetMaster(!MasterOn)) VT_Refused("Calibrating");
				else if (MasterOn && TC_AutoSections && !TC_ProcessDataReady()) VT_Message("Master on: no TC");	// V1: in manual the board applies
				break;
			case VT_KEY_SETUP:
				VT_ShowMask(VT_ID_MASK_SETUP);
				break;
			case VT_KEY_RX:
#if TC_RX_DDIS
				if (TC_IsFan(r)) VT_Refused("A fan is monitor only");
				else TC_SetVrOff(r, !TCset.VrOff[r]);
#else
				VT_Refused("No Rx in this build");
#endif
				break;
			case VT_KEY_RX_ALL:
#if TC_RX_DDIS
			{
				// as RC's one Rx button: all on -> all off, otherwise all on
				bool AllOn = true;
				for (uint8_t i = 0; i < VT_ProductCount(); i++)
				{
					if (!TC_IsFan(i) && TCset.VrOff[i]) AllOn = false;	// a fan has no Rx (Fan_Monitor_Design.md)
				}
				for (uint8_t i = 0; i < VT_ProductCount(); i++)
				{
					if (!TC_IsFan(i)) TC_SetVrOff(i, AllOn);
				}
			}
#else
				VT_Refused("No Rx in this build");
#endif
				break;
			case VT_KEY_AUTO_RATE:
				VT_StopHold();
				TC_ToggleAutoAll();
				break;
			case VT_KEY_AUTO_SEC:
				// V2: the board's own auto / manual (DDI 160), the last press wins
				TC_SetAutoSections(!TC_AutoSections, false);
				VT_Message(TC_AutoSections ? "Sections: auto" : "Sections: manual");
				break;
			case VT_KEY_AUTO:
				if (TC_IsFan(r)) VT_Refused("A fan is monitor only");	// Fan_Monitor_Design.md
				else
				{
					VT_StopHold();
					TC_SetAuto(r, !AutoOn[r]);
				}
				break;
			case VT_KEY_BACK:
				VT_StopHold();
				if (VT_ActiveMask == VT_ID_MASK_CAL)
				{
					VT_ShowMask(VT_ID_MASK_CALO);	// product calibration page -> the overview (a run goes on)
				}
				else if (VT_ActiveMask == VT_ID_MASK_CALO)
				{
					TC_CalClose();					// the overview left: a run stops
					if (VT_CalReturnMask == VT_ID_MASK_PSET) VT_ForgetSettingsSent();	// shows a meter cal just saved (§ 21.16 C3)
					VT_ShowMask(VT_CalReturnMask);
				}
				else if (VT_ActiveMask == VT_ID_MASK_PID || VT_ActiveMask == VT_ID_MASK_PIDA || VT_ActiveMask == VT_ID_MASK_MORE) VT_ShowMask(VT_ID_MASK_PSET);	// § 21 V6, § 23 V7
				else if (VT_ActiveMask == VT_ID_MASK_TANK) VT_ShowMask(VT_ID_MASK_PRODUCT);	// § 23 V8
				else if (VT_ActiveMask == VT_ID_MASK_SECTIONS) VT_ShowMask(VT_ID_MASK_SETUP);	// § 24 U4
				else if (VT_ActiveMask == VT_ID_MASK_PRESSURE || VT_ActiveMask == VT_ID_MASK_RELAYS || VT_ActiveMask == VT_ID_MASK_PRIME
					|| VT_ActiveMask == VT_ID_MASK_OUTPUT || VT_ActiveMask == VT_ID_MASK_OFFSET)
				{
					// VT_Pressure_Design.md § 3.7: no Save = dropped, after a second Back. Relays: back to Layout (P5 D6)
					if (VT_MayLeave())
					{
						if (VT_ActiveMask == VT_ID_MASK_RELAYS || VT_ActiveMask == VT_ID_MASK_OUTPUT || VT_ActiveMask == VT_ID_MASK_OFFSET)
						{
							VT_ForgetSectionsSent();
							VT_ShowMask(VT_ID_MASK_SECTIONS);
						}
						else VT_ShowMask(VT_ID_MASK_SETUP);
					}
				}
				else if (VT_ActiveMask == VT_ID_MASK_PSET) VT_ShowMask(VT_ID_MASK_PRODUCT);
				else
				{
					VT_ShowMask(VT_ID_MASK);
				}
				break;
			case VT_KEY_CAL:
			{
				// the calibration overview (§ 20.6), from Setup or from a product's settings (§ 21.16): from a product,
				// that product is ticked and Back returns to its settings
				const char* error = TC_CalOpen();
				if (error != nullptr) VT_Refused(error);
				else
				{
					VT_SentCMeasured = VT_UNSENT;	// selections and catches start empty
					if (VT_ActiveMask == VT_ID_MASK_PSET)
					{
						VT_CalReturnMask = VT_ID_MASK_PSET;
						const char* selectError = TC_CalSelect(VT_Selected, true);
						if (selectError != nullptr) VT_Refused(selectError);
					}
					else
					{
						VT_CalReturnMask = VT_ID_MASK_SETUP;
					}
					VT_ShowMask(VT_ID_MASK_CALO);
				}
				break;
			}
			case VT_KEY_CAL_RUN:
				if (TC_CalRunning) TC_CalStop();
				else
				{
					const char* error = TC_CalStart();
					if (error != nullptr) VT_Refused(error);
				}
				break;
			case VT_KEY_CAL_LOCK:
				// as RC's lock button: locking by hand skips step 1
				if (!TC_CalToggleLock()) VT_Refused("Running: stop first");
				else if (TC_CalBin >= 0 && TCset.CalLocked[TC_CalBin]) VT_Message(TC_IsValveType(TC_CalBin) ? "Next run: catch test" : "Catch test: check Cal PWM");
				else VT_Message("Next run: step 1");
				break;
			case VT_KEY_CAL_SAVE:
				if (VT_ActiveMask == VT_ID_MASK_PRESSURE)
				{
					// VT_Pressure_Design.md § 3.7: the staged values, all or nothing
					const char* error = TC_SetPressure(VT_PrEdit[VT_PR_RAW1], VT_PrEdit[VT_PR_KPA1], VT_PrEdit[VT_PR_RAW2],
						VT_PrEdit[VT_PR_KPA2], VT_PrEdit[VT_PR_ZERO], VT_PrEdit[VT_PR_MAX]);
					if (error == nullptr) VT_PressureLoadEdit();	// shows what is stored now
					if (error != nullptr) VT_Refused(error);
					else VT_Message("Pressure saved");
				}
				else if (VT_ActiveMask == VT_ID_MASK_RELAYS)
				{
					// ISOBUS_Relay_Types_Design.md § 4.3: every relay at once; refused with master on
					const char* error = TC_SetRelays(VT_RlType, VT_RlSection);
					if (error == nullptr) VT_RelaysLoadEdit();	// shows what is stored now
					if (error != nullptr) VT_Refused(error);
					else VT_Message("Relays saved");
				}
				else if (VT_ActiveMask == VT_ID_MASK_OFFSET)
				{
					// P6 D: every product's staged offset at once; refused with master on or a calibration running
					const char* error = TC_SetOffsets(VT_OfEdit);
					if (error == nullptr) VT_OffsetLoadEdit();	// shows what is stored now
					if (error != nullptr) VT_Refused(error);
					else VT_Message("Offset saved");
				}
				else if (VT_ActiveMask == VT_ID_MASK_OUTPUT)
				{
					// P5 E3: every product's staged row at once; refused with master on or a calibration running
					const char* error = TC_SaveRowsEdit();
					if (error != nullptr) VT_Refused(error);
					else
					{
						TC_LoadRowsEdit();		// shows what is stored now
						VT_OtEdited = false;
						VT_ForgetOutputValues();
						VT_Message("Output saved");
					}
				}
				else if (VT_ActiveMask == VT_ID_MASK_PRIME)
				{
					// Prime_Isobus_Design.md V4: the staged settings, all or nothing; refused while priming. The speeds'
					// ranges are km/h; the VT input can't know them in mph, so a speed out of range is refused here with
					// the range in the page's unit (user 2026-12-13); TC_SetPrime checks again
					const char* error = nullptr;
					static char rangeText[VT_MESSAGE_LENGTH + 1];
					float speed = VT_PmEdit[VT_PM_SPEED];
					float end = VT_PmEdit[VT_PM_END];
					const char* name = nullptr;
					float low = 0.0f, high = 0.0f;
					if (!(speed >= TC_CalMinSpeed && speed <= TC_CalMaxSpeed))
					{
						name = "Prime speed";
						low = TC_CalMinSpeed;
						high = TC_CalMaxSpeed;
					}
					else if (!(end >= TC_PrimeMinEndKmh && end <= TC_PrimeMaxEndKmh))
					{
						name = "End speed";
						low = TC_PrimeMinEndKmh;
						high = TC_PrimeMaxEndKmh;
					}
					if (name != nullptr)
					{
						// rounded inwards, so a value at the shown limit is accepted
						uint32_t lo = static_cast<uint32_t>(ceilf(VT_SpeedOut(low) * 10.0f - 0.001f));
						uint32_t hi = static_cast<uint32_t>(floorf(VT_SpeedOut(high) * 10.0f + 0.001f));
						snprintf(rangeText, sizeof(rangeText), "%s %lu.%lu-%lu.%lu %s", name, lo / 10, lo % 10, hi / 10, hi % 10, VT_SpeedAbbr());
						error = rangeText;
					}
					if (error == nullptr) error = TC_SetPrime(static_cast<uint8_t>(VT_PmEdit[VT_PM_PCT] + 0.5f), speed,
						static_cast<uint16_t>(VT_PmEdit[VT_PM_TIME] + 0.5f), VT_PmEndOnMove, end, VT_PmShow, VT_PmBypass);
					if (error == nullptr) VT_PrimeLoadEdit();	// shows what is stored now
					if (error != nullptr) VT_Refused(error);
					else VT_Message("Prime saved");
				}
				else
				{
					const char* error = TC_CalSave();
					if (error != nullptr) VT_Refused(error);
					else VT_Message("Meter cal saved");
				}
				break;
			case VT_KEY_PRESSURE:
				VT_PressureLoadEdit();
				VT_ShowMask(VT_ID_MASK_PRESSURE);
				break;
			case VT_KEY_RELAYS:
				VT_RelaysLoadEdit();
				VT_ShowMask(VT_ID_MASK_RELAYS);
				break;
			case VT_KEY_OFFSET:
				VT_OffsetLoadEdit();	// P6 D
				VT_ShowMask(VT_ID_MASK_OFFSET);
				break;
			case VT_KEY_PRIME:
				VT_PrimeLoadEdit();		// Prime_Isobus_Design.md V5
				VT_ShowMask(VT_ID_MASK_PRIME);
				break;
			case VT_KEY_RENUMBER:
			{
				// as RC's Renumber, from the row changed last (RC's current row); staged until Save. No relay edits with
				// master on or a calibration running (user 2026-12-12: Save would be refused and Master isn't on this page)
				const char* error = TC_SectionEditRefused();
				if (error != nullptr) VT_Refused(error);
				else
				{
					TC_RenumberRelays(VT_RlType, VT_RlSection, VT_RlLastRow);
					VT_RlEdited = true;
					VT_ForgetRelaysSent();
					char text[VT_MESSAGE_LENGTH + 1];
					snprintf(text, sizeof(text), "Renumbered from relay %u: Save", VT_RlLastRow + 1);
					VT_Message(text);
				}
				break;
			}
			case VT_KEY_PSETUP:
				VT_StopHold();
				VT_ForgetSettingsSent();	// this product's values
				VT_ShowMask(VT_ID_MASK_PSET);
				break;
			case VT_KEY_PID:
				if (TC_IsFan(r)) VT_Refused("A fan is monitor only: no PID");	// Fan_Monitor_Design.md
				else VT_ShowMask(VT_ID_MASK_PID);
				break;
			case VT_KEY_PID2:
				if (TC_IsFan(r)) VT_Refused("A fan is monitor only: no PID");
				else VT_ShowMask(VT_ID_MASK_PIDA);
				break;
			// § 23: tank page, More page, Fill, Reset with the Yes / No page
			case VT_KEY_TANK:
				VT_StopHold();
				if (TC_IsFan(r))
				{
					VT_Refused("A fan is monitor only");	// Fan_Monitor_Design.md
				}
				else
				{
					VT_SentTLeft = VT_UNSENT;		// this product's values
					VT_SentTSize = VT_UNSENT;
					VT_SentTApplied = VT_UNSENT;
					VT_SentTArea = VT_UNSENT;
					VT_ShowMask(VT_ID_MASK_TANK);
				}
				break;
			case VT_KEY_MORE:
				if (VT_ActiveMask == VT_ID_MASK_OUTPUT)
				{
					// P5 R9: the Output page's other view, products 5-6 (shown only with more than 4)
					VT_OtPage = (VT_OtPage == 0) ? 1 : 0;
					VT_ForgetOutputValues();
				}
				else if (TC_IsFan(r)) VT_Refused("A fan is monitor only");	// Fan_Monitor_Design.md
				else
				{
					VT_ForgetSettingsSent();
					VT_ShowMask(VT_ID_MASK_MORE);
				}
				break;
			case VT_KEY_FILL:
			{
				const char* error = TC_FillTank(r);
				if (error != nullptr) VT_Refused(error);
				else VT_Message("Tank filled");
				VT_SentTLeft = VT_UNSENT;
				break;
			}
			case VT_KEY_RESET_QTY:
			case VT_KEY_RESET_AREA:
				// separate, as RC; the question's text follows the action (VT_Scan)
				VT_ConfirmAction = (key == VT_KEY_RESET_AREA) ? VT_CONFIRM_RESET_AREA : VT_CONFIRM_RESET_QTY;
				VT_ConfirmReturnMask = VT_ActiveMask;
				VT_ShowMask(VT_ID_MASK_CONFIRM);
				break;
			case VT_KEY_RESET:
			{
				// PID, PID 2, More or Relays: the page it's on says which settings; no relay edits with master on
				const char* error = (VT_ActiveMask == VT_ID_MASK_RELAYS) ? TC_SectionEditRefused() : nullptr;
				if (VT_ActiveMask == VT_ID_MASK_OUTPUT) error = TC_SectionEditRefused();	// P5 R8
				if (error != nullptr) VT_Refused(error);
				else
				{
					if (VT_ActiveMask == VT_ID_MASK_PID) VT_ConfirmAction = VT_CONFIRM_DEFAULT_PID;
					else if (VT_ActiveMask == VT_ID_MASK_PIDA) VT_ConfirmAction = VT_CONFIRM_DEFAULT_PID2;
					else if (VT_ActiveMask == VT_ID_MASK_RELAYS) VT_ConfirmAction = VT_CONFIRM_DEFAULT_RELAYS;
					else if (VT_ActiveMask == VT_ID_MASK_OUTPUT) VT_ConfirmAction = VT_CONFIRM_DEFAULT_OUTPUT;
					else VT_ConfirmAction = VT_CONFIRM_DEFAULT_MORE;
					VT_ConfirmReturnMask = VT_ActiveMask;
					VT_ShowMask(VT_ID_MASK_CONFIRM);
				}
				break;
			}
			case VT_KEY_YES:
				if (VT_ConfirmAction == VT_CONFIRM_RESET_QTY)
				{
					TC_ResetAppliedQty(r);
					VT_Message("Applied quantity reset");
				}
				else if (VT_ConfirmAction == VT_CONFIRM_RESET_AREA)
				{
					TC_ResetAppliedArea(r);
					VT_Message("Applied area reset");
				}
				else if (VT_ConfirmAction == VT_CONFIRM_DEFAULT_PID || VT_ConfirmAction == VT_CONFIRM_DEFAULT_PID2)
				{
					uint8_t first = (VT_ConfirmAction == VT_CONFIRM_DEFAULT_PID) ? 0 : VT_PID_MAIN_LAST + 1;
					uint8_t last = (VT_ConfirmAction == VT_CONFIRM_DEFAULT_PID) ? VT_PID_MAIN_LAST : VT_PID_FIELDS - 1;
					TC_PidDefaults(r, first, last);
					for (uint8_t f = first; f <= last; f++) VT_SentPid[f] = VT_UNSENT;
					VT_Message("PID defaults set");
				}
				else if (VT_ConfirmAction == VT_CONFIRM_DEFAULT_MORE)
				{
					TC_MoreDefaults(r);
					VT_ForgetSettingsSent();
					VT_Message("Defaults set");
				}
				else if (VT_ConfirmAction == VT_CONFIRM_DEFAULT_RELAYS)
				{
					// RC's Reset: all Output (no Invert), relay n = output n; staged, Save keeps it
					for (uint8_t i = 0; i < TC_RELAYS; i++)
					{
						VT_RlType[i] = TC_RLY_SECTION;
						VT_RlSection[i] = i;
					}
					VT_RlEdited = true;
					VT_RlLastRow = 0;
					VT_ForgetRelaysSent();
					VT_Message("Defaults: press Save to keep");
				}
				else if (VT_ConfirmAction == VT_CONFIRM_DEFAULT_OUTPUT)
				{
					// P5 R8: every product's row back to the default (cell s = output s + 1, switch s + 1), as the
					// Relays page's Reset; staged
					for (uint8_t p = 0; p < TCmaxRates; p++) TC_DefaultEditRow(p);
					VT_OtEdited = true;
					VT_ForgetOutputValues();
					VT_Message("Defaults: press Save to keep");
				}
				VT_ConfirmAction = VT_CONFIRM_NONE;
				VT_SentTApplied = VT_UNSENT;
				VT_SentTArea = VT_UNSENT;
				VT_ShowMask(VT_ConfirmReturnMask);
				break;
			case VT_KEY_NO:
				VT_ConfirmAction = VT_CONFIRM_NONE;
				VT_ShowMask(VT_ConfirmReturnMask);
				break;
			// § 24: the Sections page, and Same (every width = section 1's)
			case VT_KEY_SECTIONS:
				VT_ForgetSectionsSent();
				VT_ShowMask(VT_ID_MASK_SECTIONS);
				break;
			case VT_KEY_OUTPUT:
				// P5 E-R: the stored rows staged; products 1-4 shown
				TC_LoadRowsEdit();
				VT_OtPage = 0;
				VT_OtEdited = false;
				VT_ForgetOutputValues();
				VT_ShowMask(VT_ID_MASK_OUTPUT);
				break;
			}
			VT_LastScan = millis() - VT_SCAN_MS;	// show the result at once
		}
	}
}

// run page buttons: a product name selects that product and opens its page; a section switches it on / off.
// Product page: + / - beside PWM output (§ 21.18 P3), every event (pressed, still held, released) for hold-to-repeat.
void VT_OnButton(const isobus::VirtualTerminalClient::VTKeyEvent& event)
{
	using Code = isobus::VirtualTerminalClient::KeyActivationCode;
	if (event.keyEvent == Code::ButtonPressedOrLatched) VT_LeaveAskedAt = 0;	// e.g. a Use reading: leaving asks again
	if (event.objectID == VT_ID_P_PLUS) VT_PlusMinus(1, event.keyEvent);
	else if (event.objectID == VT_ID_P_MINUS) VT_PlusMinus(-1, event.keyEvent);
	else if (event.keyEvent == Code::ButtonPressedOrLatched && event.objectID == VT_ID_ALARM_BUTTON)
	{
		TC_SilenceAlarms();			// § 28 Q6: every product now in alarm, until back in band
		VT_LastScan = millis() - VT_SCAN_MS;
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && event.objectID >= VT_ID_RL_NUMBTN_BASE && event.objectID < VT_ID_RL_NUMBTN_BASE + TC_RELAYS)
	{
		// P5 F7: a relay number tapped: its hint shows, and Renumber starts there (RC's current row); nothing changes
		VT_RlLastRow = static_cast<uint8_t>(event.objectID - VT_ID_RL_NUMBTN_BASE);
		VT_LastScan = millis() - VT_SCAN_MS;
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && event.objectID >= VT_ID_RL_INV_BASE && event.objectID < VT_ID_RL_INV_BASE + TC_RELAYS)
	{
		// P5 F3: relay i's Invert, staged until Save; not for Power or None; refused with master on, as the type
		uint8_t i = static_cast<uint8_t>(event.objectID - VT_ID_RL_INV_BASE);
		const char* error = TC_SectionEditRefused();
		if (error == nullptr && !VT_RlCanInvert(VT_RlType[i])) error = "Power, None: no Invert";
		if (error != nullptr) VT_Refused(error);
		else
		{
			VT_RlType[i] = VT_RlTypeOf(VT_RlIndexOfType(VT_RlType[i]), !VT_RlInvertOn(VT_RlType[i]));
			VT_RlEdited = true;
			VT_RlLastRow = i;
			VT_Message("Press Save to keep");
		}
		VT_SentRlInv[i] = VT_UNSENT;
		VT_LastScan = millis() - VT_SCAN_MS;
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && event.objectID >= VT_ID_OT_HOLD_BASE && event.objectID < VT_ID_OT_HOLD_BASE + VT_OT_BLOCKS)
	{
		// P5 R6: block b's Sections hold, staged until Save; only where it can act (RC's HoldAllowed)
		uint8_t b = static_cast<uint8_t>(event.objectID - VT_ID_OT_HOLD_BASE);
		uint8_t p = VT_OtProductAt(VT_OtPage * VT_OT_BLOCKS + b);
		const char* error = TC_SectionEditRefused();
		if (error == nullptr && p == 0xFF) error = "No product";
		if (error == nullptr && !TC_HoldAllowed(p, TC_RowsEdit[p].ProductOutput)) error = "Hold: needs a product output";
		if (error != nullptr) VT_Refused(error);
		else
		{
			TC_RowsEdit[p].Hold = (TC_RowsEdit[p].Hold == 1) ? 0 : 1;
			VT_OtEdited = true;
			VT_Message("Press Save to keep");
		}
		VT_SentOtHold[b] = VT_UNSENT;
		VT_LastScan = millis() - VT_SCAN_MS;
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && event.objectID == VT_ID_W_COPY)
	{
		// P5 D5: every width = section 1's (§ 24 U3, was the Same key)
		uint16_t mm = TCset.SectionWidthMm[0];
		const char* error = TC_SetAllWidths(mm);
		if (error != nullptr) VT_Refused(error);
		else
		{
			char text[VT_MESSAGE_LENGTH + 1];
			snprintf(text, sizeof(text), "All sections %lu %s", (unsigned long)VT_WidthOut(mm), VT_DistanceImperial() ? "in" : "cm");	// § 26
			VT_Message(text);
		}
		VT_ForgetSectionsSent();
		VT_LastScan = millis() - VT_SCAN_MS;
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && (event.objectID == VT_ID_PR_USE1 || event.objectID == VT_ID_PR_USE2
		|| event.objectID == VT_ID_PR_USE0))
	{
		// VT_Pressure_Design.md § 3.7: the live raw reading into point 1, point 2 or the zero, staged like a typed value
		if (!TC_PressureSensor()) VT_Refused("No pressure reading");
		else
		{
			uint8_t f = VT_PR_ZERO;
			const char* what = "Zero";
			if (event.objectID == VT_ID_PR_USE1)
			{
				f = VT_PR_RAW1;
				what = "Point 1";
			}
			else if (event.objectID == VT_ID_PR_USE2)
			{
				f = VT_PR_RAW2;
				what = "Point 2";
			}
			VT_PrEdit[f] = static_cast<float>(PressureReading);
			VT_PrEdited = true;
			VT_SentPr[f] = VT_UNSENT;
			char text[VT_MESSAGE_LENGTH + 1];
			snprintf(text, sizeof(text), "%s reading %u: press Save", what, (unsigned)PressureReading);
			VT_Message(text);
		}
		VT_LastScan = millis() - VT_SCAN_MS;
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && (event.objectID == VT_ID_SET_DENSITYON || event.objectID == VT_ID_SET_ALARM
		|| event.objectID == VT_ID_SET_ENABLED || event.objectID == VT_ID_SET_TONE))
	{
		// the on / off buttons (user 2026-12-12): one press toggles; a refusal shows why, the face shows what was kept
		uint8_t r = VT_Selected;
		const char* error = nullptr;
		if (event.objectID == VT_ID_SET_DENSITYON) error = TC_SetDensityOn(r, TCset.DensityOn[r] != 1);
		else if (event.objectID == VT_ID_SET_ALARM) TC_SetAlarm(r, TCset.AlarmOn[r] != 1);			// § 28 V1
		else if (event.objectID == VT_ID_SET_ENABLED) TC_SetProductOn(r, !TC_ProductOn(r));		// § 7.3
		else TC_SetNoteTone(TCset.NoteTone != 1);												// § 7.4, saved at once as Units
		if (error != nullptr) VT_Refused(error);
		VT_ForgetSettingsSent();	// a density change also enables or greys its value
		VT_LastScan = millis() - VT_SCAN_MS;
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && event.objectID == VT_ID_PRIME_BTN)
	{
		// Prime_Isobus_Design.md V2 / § 9: stop when priming, disarm when armed, arm with master off, else start; a
		// refusal shows why
		const char* error = TC_PressPrime();
		if (error != nullptr) VT_Refused(error);
		VT_LastScan = millis() - VT_SCAN_MS;	// the new colour at once
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && (event.objectID == VT_ID_PM_ENDMOVE || event.objectID == VT_ID_PM_SHOW
		|| event.objectID == VT_ID_PM_BYPASS))
	{
		// Prime_Isobus_Design.md V4: the Prime page's on / off buttons, staged until Save
		if (event.objectID == VT_ID_PM_ENDMOVE && VT_PmBypass == 1)
		{
			VT_Refused("Bypass needs End on movement");	// § 12: greyed On while Bypass is staged
		}
		else
		{
			if (event.objectID == VT_ID_PM_ENDMOVE) VT_PmEndOnMove = (VT_PmEndOnMove == 1) ? 0 : 1;
			else if (event.objectID == VT_ID_PM_SHOW) VT_PmShow = (VT_PmShow == 1) ? 0 : 1;
			else
			{
				// § 12 B14: Bypass turns end on movement On (it stays On back on Sections)
				VT_PmBypass = (VT_PmBypass == 1) ? 0 : 1;
				if (VT_PmBypass == 1) VT_PmEndOnMove = 1;
			}
			VT_PmEdited = true;
			VT_ForgetPrimeSent();
			VT_Message("Press Save to keep");
		}
		VT_LastScan = millis() - VT_SCAN_MS;
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && event.objectID == VT_ID_P_TANK_BTN)
	{
		TC_ToggleTankShow();		// § 23 V9: tank left <-> applied, all products (RC)
		VT_LastScan = millis() - VT_SCAN_MS;
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && event.objectID == VT_ID_P_AREA_BTN)
	{
		TC_ToggleAreaShow();		// area left <-> area applied
		VT_LastScan = millis() - VT_SCAN_MS;
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && event.objectID >= VT_ID_ROW_BUTTON_BASE && event.objectID < VT_ID_ROW_BUTTON_BASE + VT_ROWS)
	{
		uint8_t r = static_cast<uint8_t>(event.objectID - VT_ID_ROW_BUTTON_BASE);
		if (r < VT_ProductCount())
		{
			VT_Selected = r;
			VT_ShowMask(VT_ID_MASK_PRODUCT);
		}
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && event.objectID >= VT_ID_SECTION_BUTTON_BASE && event.objectID < VT_ID_SECTION_BUTTON_BASE + VT_SECTIONS)
	{
		uint8_t s = static_cast<uint8_t>(event.objectID - VT_ID_SECTION_BUTTON_BASE);
		if (!TC_SetKey(s, !TC_KeySwitchOn(s))) VT_Refused("No such switch");	// P5 C7: switch s + 1 (R11: the word is switch)
		VT_LastScan = millis() - VT_SCAN_MS;	// the new colour at once
	}
	else if (event.keyEvent == Code::ButtonPressedOrLatched && event.objectID >= VT_ID_O_ROW_BASE && event.objectID < VT_ID_O_ROW_BASE + 20 * VT_ROWS)
	{
		// calibration overview (§ 20.6): a name opens the product calibration page, Cal selects the product
		uint8_t r = static_cast<uint8_t>((event.objectID - VT_ID_O_ROW_BASE) / 20);
		uint8_t offset = static_cast<uint8_t>((event.objectID - VT_ID_O_ROW_BASE) % 20);
		if (r < VT_ProductCount())
		{
			if (offset == VT_O_NAME_BUTTON)
			{
				if (!TC_CalShow(r)) VT_Refused("No calibration for a fan");
				else
				{
					VT_SentCMeasured = VT_UNSENT;	// another product's values
					VT_SentCCalPWM = VT_UNSENT;
					VT_SentCCalPWMShown = VT_UNSENT;
					VT_ShowMask(VT_ID_MASK_CAL);
				}
			}
			else if (offset == VT_O_CAL_BUTTON)
			{
				const char* error = TC_CalSelect(r, !TC_CalSelected[r]);
				if (error != nullptr) VT_Refused(error);
			}
		}
		VT_LastScan = millis() - VT_SCAN_MS;
	}
}

// the operator rate entered on the product page (tenths per ha); the VT keeps it in range. Terminals differ
// in the ID they send: the input object's (ISO 11783-6) or its number variable's (AgIsoVirtualTerminal).
void VT_OnNumber(const isobus::VirtualTerminalClient::VTChangeNumericValueEvent& event)
{
	VT_LeaveAskedAt = 0;	// an edit: leaving asks again
	if (event.objectID == VT_ID_P_OPRATE || event.objectID == VT_ID_C_RATE || event.objectID == VT_ID_P_OPRATE_VAR)
	{
		// the product page's or the calibration page's base rate (same variable)
		uint8_t r = (VT_ActiveMask == VT_ID_MASK_CAL && TC_CalBin >= 0) ? TC_CalBin : VT_Selected;
		TC_SetOperatorRate(r, VT_RateIn(r, event.value * 0.1f));	// the product's unit per ha or ac -> ISO per ha (§ 26)
		VT_SentPOpRate = VT_UNSENT;		// shows the value kept (the old one if refused)
	}
	else if (event.objectID == VT_ID_C_SPEED || event.objectID == VT_ID_C_SPEED_VAR)
	{
		if (!TC_CalSetSpeed(VT_SpeedIn(event.value * 0.1f))) VT_Refused(TC_CalRunning ? "Running: stop first" : "Speed out of range");
		VT_SentCSpeed = VT_UNSENT;
	}
	else if (event.objectID == VT_ID_C_CALPWM || event.objectID == VT_ID_C_CALPWM_VAR)
	{
		// as RC's tbPWM: only while locked and stopped
		if (!TC_CalSetPWM(static_cast<int32_t>(event.value))) VT_Refused(TC_CalRunning ? "Stop first" : "Lock first");
		VT_SentCCalPWM = VT_UNSENT;		// shows the value kept
	}
	else if (event.objectID == VT_ID_C_MEASURED || event.objectID == VT_ID_C_MEASURED_VAR)
	{
		if (TC_CalBin < 0 || !TC_CalSetMeasured(TC_CalBin, VT_AmountIn(TC_CalBin, event.value * 0.01f))) VT_Refused("Amount out of range");	// product unit (§ 26 Q-B), kg for tonnes (§ 27)
		VT_SentCMeasured = VT_UNSENT;
	}
	else if (event.objectID == VT_ID_T_LEFT || event.objectID == VT_ID_T_LEFT_VAR)
	{
		// § 23 V5: In tank, tenths of the quantity unit
		const char* error = TC_SetTankLeft(VT_Selected, event.value * 0.1f * VT_QtyFactor(VT_Selected));	// stored metric
		if (error != nullptr) VT_Refused(error);
		VT_SentTLeft = VT_UNSENT;		// shows the value kept
	}
	else if (event.objectID == VT_ID_T_SIZE || event.objectID == VT_ID_T_SIZE_VAR)
	{
		// Tank size, tenths of the quantity unit (user 2026-12-06: on the tank page, no longer in the settings)
		const char* error = TC_SetTankSize(VT_Selected, event.value * 0.1f * VT_QtyFactor(VT_Selected));	// stored metric
		if (error != nullptr) VT_Refused(error);
		VT_SentTSize = VT_UNSENT;		// shows the value kept
		VT_SentTLeft = VT_UNSENT;		// In tank drops to a smaller size
	}
	else if (event.objectID == VT_ID_W_COUNT || event.objectID == VT_ID_W_COUNT_VAR)
	{
		// § 24 U4: the section count; a refusal shows why and the count kept
		const char* error = TC_SetSectionCount(static_cast<uint8_t>(event.value > TCmaxSections ? 0 : event.value));
		if (error != nullptr) VT_Refused(error);
		VT_ForgetSectionsSent();
	}
	else if ((event.objectID >= VT_ID_W_INPUT_BASE && event.objectID < VT_ID_W_INPUT_BASE + VT_SECTIONS) ||
		(event.objectID >= VT_ID_W_VAR_BASE && event.objectID < VT_ID_W_VAR_BASE + VT_SECTIONS))
	{
		// § 24 U4: a section's width, cm or in (§ 26) -> mm (§ 27); the range checked in the units shown (§ 27 V3)
		uint8_t s = static_cast<uint8_t>((event.objectID >= VT_ID_W_VAR_BASE) ? event.objectID - VT_ID_W_VAR_BASE : event.objectID - VT_ID_W_INPUT_BASE);
		const char* error = TC_SectionEditRefused();
		if (error == nullptr)
		{
			if (event.value < 1 || event.value > VT_MaxWidthShown()) error = VT_WidthRangeText();
			else
			{
				uint32_t mm = VT_WidthIn(event.value);
				error = TC_SetSectionWidth(s, static_cast<uint16_t>(mm > TC_MaxSectionWidthMm ? 0 : mm));
			}
		}
		if (error != nullptr) VT_Refused(error);
		VT_ForgetSectionsSent();
	}
	else if (event.objectID == VT_ID_S_UNITS || event.objectID == VT_ID_S_UNITS_VAR)
	{
		const char* error = TC_SetUnitsMode(static_cast<uint8_t>(event.value));	// § 26 V6; every page follows on its next scan
		if (error != nullptr) VT_Refused(error);	// refused: the list goes back to the stored mode (re-sent below)
		VT_SentSUnits = VT_UNSENT;
	}
	else if (event.objectID == VT_ID_S_PUNIT || event.objectID == VT_ID_S_PUNIT_VAR)
	{
		TC_SetPressureUnit(static_cast<uint8_t>(event.value));	// VT_Pressure_Design.md § 3.6, saved at once as Units
		VT_SentSPUnit = VT_UNSENT;
	}
	else if ((event.objectID >= VT_ID_PR_INPUT_BASE && event.objectID < VT_ID_PR_INPUT_BASE + VT_PR_FIELDS) ||
		(event.objectID >= VT_ID_PR_VAR_BASE && event.objectID < VT_ID_PR_VAR_BASE + VT_PR_FIELDS))
	{
		// § 3.7: staged until Save; pressures come in tenths of the display unit, kept in kPa
		uint8_t f = static_cast<uint8_t>((event.objectID >= VT_ID_PR_VAR_BASE) ? event.objectID - VT_ID_PR_VAR_BASE : event.objectID - VT_ID_PR_INPUT_BASE);
		bool raw = (f == VT_PR_RAW1 || f == VT_PR_RAW2 || f == VT_PR_ZERO);
		VT_PrEdit[f] = raw ? static_cast<float>(event.value) : event.value * 0.1f * VT_PressureFactor();
		VT_PrEdited = true;
		VT_SentPr[f] = VT_UNSENT;
		VT_Message("Press Save to keep");
	}
	else if ((event.objectID >= VT_ID_PM_INPUT_BASE && event.objectID < VT_ID_PM_INPUT_BASE + VT_PM_FIELDS) ||
		(event.objectID >= VT_ID_PM_VAR_BASE && event.objectID < VT_ID_PM_VAR_BASE + VT_PM_FIELDS))
	{
		// Prime_Isobus_Design.md V4: staged until Save; speeds come in tenths of km/h or mph, kept in km/h
		uint8_t f = static_cast<uint8_t>((event.objectID >= VT_ID_PM_VAR_BASE) ? event.objectID - VT_ID_PM_VAR_BASE : event.objectID - VT_ID_PM_INPUT_BASE);
		bool speed = (f == VT_PM_SPEED || f == VT_PM_END);
		VT_PmEdit[f] = speed ? VT_SpeedIn(event.value * 0.1f) : static_cast<float>(event.value);
		VT_PmEdited = true;
		VT_SentPm[f] = VT_UNSENT;
		VT_Message("Press Save to keep");
	}
	else if (event.objectID >= VT_ID_OF_INPUT_BASE && event.objectID < VT_ID_OF_INPUT_BASE + TCmaxRates) VT_OnOffsetNumber(event.objectID - VT_ID_OF_INPUT_BASE, event.value);	// P6 D
	else if (event.objectID >= VT_ID_OF_VAR_BASE && event.objectID < VT_ID_OF_VAR_BASE + TCmaxRates) VT_OnOffsetNumber(event.objectID - VT_ID_OF_VAR_BASE, event.value);
	else if ((event.objectID >= VT_ID_RL_TYPE_BASE && event.objectID < VT_ID_RL_TYPE_BASE + TC_RELAYS) ||
		(event.objectID >= VT_ID_RL_TYPE_VAR_BASE && event.objectID < VT_ID_RL_TYPE_VAR_BASE + TC_RELAYS))
	{
		// ISOBUS_Relay_Types_Design.md § 4.3: a relay's type (list index), staged until Save; refused with master on or
		// a calibration running (user 2026-12-12), the list goes back to the staged type (re-sent below)
		uint8_t i = static_cast<uint8_t>((event.objectID >= VT_ID_RL_TYPE_VAR_BASE) ? event.objectID - VT_ID_RL_TYPE_VAR_BASE : event.objectID - VT_ID_RL_TYPE_BASE);
		const char* error = TC_SectionEditRefused();
		if (error != nullptr) VT_Refused(error);
		else if (event.value < VT_RL_TYPES)
		{
			VT_RlType[i] = VT_RlTypeOf(static_cast<uint8_t>(event.value), VT_RlInvertOn(VT_RlType[i]));	// keeps its Invert
			VT_RlEdited = true;
			VT_RlLastRow = i;
			VT_Message("Press Save to keep");
		}
		VT_SentRlType[i] = VT_UNSENT;
		VT_SentRlInv[i] = VT_UNSENT;
		VT_SentRlSecShown[i] = VT_UNSENT;
		VT_SentRlSec[i] = VT_UNSENT;
	}
	else if ((event.objectID >= VT_ID_RL_SEC_BASE && event.objectID < VT_ID_RL_SEC_BASE + TC_RELAYS) ||
		(event.objectID >= VT_ID_RL_SEC_VAR_BASE && event.objectID < VT_ID_RL_SEC_VAR_BASE + TC_RELAYS))
	{
		// an Output relay's output, 1-16, staged until Save; refused with master on, as the type
		uint8_t i = static_cast<uint8_t>((event.objectID >= VT_ID_RL_SEC_VAR_BASE) ? event.objectID - VT_ID_RL_SEC_VAR_BASE : event.objectID - VT_ID_RL_SEC_BASE);
		const char* error = TC_SectionEditRefused();
		if (error != nullptr) VT_Refused(error);
		else if (event.value >= 1 && event.value <= TCmaxSections)
		{
			VT_RlSection[i] = static_cast<uint8_t>(event.value - 1);
			VT_RlEdited = true;
			VT_RlLastRow = i;
			VT_Message("Press Save to keep");
		}
		else VT_Refused("Output 1 to 16");
		VT_SentRlSec[i] = VT_UNSENT;
	}
	else if (event.objectID >= VT_ID_OT_PKEY_BASE && event.objectID < VT_ID_OT_CSW_VAR_BASE + VT_OT_BLOCKS * VT_SECTIONS)
	{
		VT_OnOutputNumber(event.objectID, event.value);		// P5 ER4
	}
	else
	{
		VT_OnSettingsNumber(event.objectID, event.value);
	}
	VT_LastScan = millis() - VT_SCAN_MS;
}

// the product settings and PID pages (§ 21): a list's index or an input's value, for the selected product. A
// refused change shows why, and the page shows the value kept.
void VT_OnSettingsNumber(uint16_t id, uint32_t value)
{
	uint8_t r = VT_Selected;
	const char* error = nullptr;
	bool known = true;
	if (id == VT_ID_SET_TYPE || id == VT_ID_SET_TYPE_VAR) error = TC_SetProductType(r, VT_TypeFromIndex(value));
	else if (id == VT_ID_SET_QTY || id == VT_ID_SET_QTY_VAR) error = TC_SetQuantityUnit(r, static_cast<uint8_t>(value));	// a unit or Auto (Units_Plan.md § 9)
	else if (id == VT_ID_SET_METERCAL || id == VT_ID_SET_METERCAL_VAR) error = TC_SetMeterCalVT(r, value * 0.001f / VT_MeterFactor(r));	// per shown unit -> stored
	else if (id == VT_ID_SET_DENSITY || id == VT_ID_SET_DENSITY_KGM3 || id == VT_ID_SET_DENSITY_VAR) error = TC_SetDensity(r, value * 0.001f / VT_DensityFactor(r));	// shown (kg/m3 = thousandths of kg/L) -> kg per litre
	else if (id == VT_ID_SET_MINMODE || id == VT_ID_SET_MINMODE_VAR) TC_SetMinMode(r, static_cast<uint8_t>(value));
	else if (id == VT_ID_SET_BAND || id == VT_ID_SET_BAND_VAR) error = TC_SetAlarmBand(r, value);
	else if (id == VT_ID_SET_FAN_PPR || id == VT_ID_SET_FAN_PPR_VAR) error = TC_SetMeterCalVT(r, value * 0.01f);	// Fan_Monitor_Design.md
	else if (id == VT_ID_SET_FAN_LOW || id == VT_ID_SET_FAN_LOW_VAR) error = TC_SetFanLimit(r, false, value);
	else if (id == VT_ID_SET_FAN_HIGH || id == VT_ID_SET_FAN_HIGH_VAR) error = TC_SetFanLimit(r, true, value);
	else if (id == VT_ID_SET_MINVALUE || id == VT_ID_SET_MINVALUE_VAR)
	{
		float minValue = value * 0.1f;
		if (TCset.MinMode[r] == TC_MIN_SPEED) minValue = VT_SpeedIn(minValue);	// km/h or mph (§ 26)
		else minValue *= VT_QtyFactor(r);		// per minute in the shown unit -> stored metric
		if (!TC_SetMinValue(r, minValue)) error = "Out of range";
	}
	else if (id >= VT_ID_PID_INPUT_BASE && id < VT_ID_PID_INPUT_BASE + VT_PID_FIELDS) error = TC_PidSet(r, id - VT_ID_PID_INPUT_BASE, value);
	else if (id >= VT_ID_PID_VAR_BASE && id < VT_ID_PID_VAR_BASE + VT_PID_FIELDS) error = TC_PidSet(r, id - VT_ID_PID_VAR_BASE, value);
	else known = false;

	if (known)
	{
		if (error != nullptr) VT_Refused(error);
		VT_ForgetSettingsSent();	// shows what was kept (a type or units change can also move other values)
	}
}

// the Setup page's Description: the board's label, as RC's 32506 stores it (0-padded, saved at once). Blank = no label
void VT_SetDescription(const char* Text)
{
	char label[sizeof(MDLboard.Text)] = { 0 };
	uint8_t n = 0;
	for (uint8_t i = 0; Text[i] != 0 && n < sizeof(label); i++)
	{
		if (Text[i] >= 0x20 && Text[i] <= 0x7E) label[n++] = Text[i];
	}
	while (n > 0 && label[n - 1] == ' ') label[--n] = 0;
	if (memcmp(label, MDLboard.Text, sizeof(label)) != 0)
	{
		memcpy(MDLboard.Text, label, sizeof(label));
		SaveBoardID();
	}
}

// the name typed on the product settings page (§ 21), the description on the Setup page
void VT_OnString(const isobus::VirtualTerminalClient::VTChangeStringValueEvent& event)
{
	if (event.objectID == VT_ID_SET_NAME)
	{
		TC_SetName(VT_Selected, event.value.c_str());
		VT_Str[VT_SLOT_SET_NAME].SentValid = false;		// shows the name kept (trimmed)
		VT_LastScan = millis() - VT_SCAN_MS;
	}
	else if (event.objectID == VT_ID_S_DESCRIPTION)
	{
		VT_SetDescription(event.value.c_str());
		VT_Str[VT_SLOT_S_DESCRIPTION].SentValid = false;	// shows the text kept (trimmed)
		VT_LastScan = millis() - VT_SCAN_MS;
	}
}

// the first string that changed, at most one every VT_STRING_GAP_MS (one transport session at a time)
void VT_SendOneString()
{
	if (millis() - VT_LastStringSend >= VT_STRING_GAP_MS)
	{
		bool done = false;
		for (uint8_t i = 0; i < VT_SLOT_COUNT && !done; i++)
		{
			VT_StringSlot& slot = VT_Str[i];
			if (slot.Want[0] != 0 && (!slot.SentValid || strcmp(slot.Want, slot.Sent) != 0))
			{
				done = true;
				VT_LastStringSend = millis();
				char padded[VT_MAX_TEXT + 1];
				uint8_t length = strlen(slot.Want);
				uint8_t lead = slot.Centred ? (slot.Length - length) / 2 : 0;
				memset(padded, ' ', slot.Length);					// also clears the old text's tail
				memcpy(padded + lead, slot.Want, length);
				if (ISOBUSvt->send_change_string_value(slot.ID, slot.Length, padded))
				{
					strcpy(slot.Sent, slot.Want);
					slot.SentValid = true;
				}
			}
		}
	}
}

// ---- connection ----

FLASHMEM void VT_LogState()
{
	static uint32_t lastPrint = 0;
	static bool lastPartnerValid = false;
	static bool lastConnected = false;

	bool partnerValid = (ISOBUSvtPartner != nullptr) && ISOBUSvtPartner->get_address_valid();
	bool connected = ISOBUSvt->get_is_connected();
	if ((partnerValid != lastPartnerValid) || (connected != lastConnected) || (!connected && (millis() - lastPrint >= 5000)))
	{
		lastPrint = millis();
		lastPartnerValid = partnerValid;
		lastConnected = connected;

		Serial.print(F("VT: terminal "));
		Serial.print(partnerValid ? F("found") : F("waiting"));
		if (partnerValid)
		{
			Serial.print(F(" addr=0x"));
			Serial.print(ISOBUSvtPartner->get_address(), HEX);
		}
		Serial.print(F(" connected="));
		Serial.println(connected ? F("yes") : F("no"));
	}
}

FLASHMEM void VT_Begin()
{
	const isobus::NAMEFilter filterVT(isobus::NAME::NAMEParameters::FunctionCode, static_cast<std::uint8_t>(isobus::NAME::Function::VirtualTerminal));
	const std::vector<isobus::NAMEFilter> vtNameFilters = { filterVT };
	ISOBUSvtPartner = isobus::CANNetworkManager::CANNetwork.create_partnered_control_function(0, vtNameFilters);

	ISOBUSvt = std::make_shared<isobus::VirtualTerminalClient>(ISOBUSvtPartner, ISOBUSicf);
	VT_BuildPool();
	VT_InitSlots();
	VT_ForgetSent();
	// pointer form: the stack's vector overload is never uploaded (it leaves the data pointer null).
	// VT_Pool is not changed after this, so the pointer stays valid.
	ISOBUSvt->set_object_pool(0, VT_Pool.data(), static_cast<uint32_t>(VT_Pool.size()), VT_Label);
	ISOBUSvt->set_object_pool_scaling(0, VT_MASK_SIZE, VT_DESIGNATOR_HEIGHT);
	VT_KeyListener = ISOBUSvt->get_vt_soft_key_event_dispatcher().add_listener(VT_OnKey);
	VT_NumberListener = ISOBUSvt->get_vt_change_numeric_value_event_dispatcher().add_listener(VT_OnNumber);
	VT_ButtonListener = ISOBUSvt->get_vt_button_event_dispatcher().add_listener(VT_OnButton);
	VT_StringListener = ISOBUSvt->get_vt_change_string_value_event_dispatcher().add_listener(VT_OnString);
	ISOBUSvt->initialize(false);

	Serial.print(F("VT: pool "));
	Serial.print(VT_Pool.size());
	Serial.print(F(" B, label "));
	Serial.println(VT_Label);
}

// every 500 ms: the terminal's volume / mass units for Auto products (TC_ShownUnit), held 2 s so a VT reset's
// passing defaults don't flicker, and a change of any shown rate unit (the DVP) flagged for the next master off.
// Nothing stored changes (stored metric, Units_Plan.md § 9).
uint32_t VT_UnitsLast = 0;
uint32_t VT_UnitsSince = 0;
uint8_t VT_UnitsSeenVolume = 3;
uint8_t VT_UnitsSeenMass = 3;

void VT_UnitsFollow()
{
	uint32_t now = millis();
	if (now - VT_UnitsLast >= 500)
	{
		VT_UnitsLast = now;

		uint8_t Volume = 3;
		uint8_t Mass = 3;
		if (ISOBUSvt->languageCommandInterface.get_language_command_timestamp() != 0)
		{
			Volume = static_cast<uint8_t>(ISOBUSvt->languageCommandInterface.get_commanded_volume_units());
			Mass = static_cast<uint8_t>(ISOBUSvt->languageCommandInterface.get_commanded_mass_units());
		}
		if (Volume != VT_UnitsSeenVolume || Mass != VT_UnitsSeenMass)
		{
			VT_UnitsSeenVolume = Volume;
			VT_UnitsSeenMass = Mass;
			VT_UnitsSince = now;
		}
		else if (now - VT_UnitsSince >= 2000 && (Volume != TC_TermVolume || Mass != TC_TermMass))
		{
			TC_TermVolume = Volume;
			TC_TermMass = Mass;
			Serial.print(F("VT: terminal units volume "));
			Serial.print(Volume);
			Serial.print(F(", mass "));
			Serial.println(Mass);
		}


		// ha / ac changes the shown rate unit too: its DVP goes to the TC (RC) at the next master off
		if (TC_DvpHash() != TC_DvpHashBuilt) TC_UnitsChanged = true;
	}
}

void VT_Update()
{
	ISOBUSvt->update();
	VT_LogState();

	bool connected = ISOBUSvt->get_is_connected();
	if (connected && !VT_WasConnected)
	{
		VT_ForgetSent();
		VT_ActiveMask = VT_ID_MASK;				// the working set's active mask after a (re)load
		VT_CalReturnMask = VT_ID_MASK_SETUP;	// § 21.16 C4
		VT_LastScan = millis() - VT_SCAN_MS;	// scan at once
	}
	if (!connected) VT_StopHold();
	if (!connected && VT_WasConnected && TC_CalActive)
	{
		TC_CalClose();		// the VT lost: a calibration run stops (the VT is its dead-man, § 20 C7)
		Serial.println(F("VT: lost, calibration closed"));
	}
	VT_WasConnected = connected;
	VT_UnitsFollow();

	if (connected)
	{
		VT_UpdateHold();
		if (millis() - VT_LastScan >= VT_SCAN_MS)
		{
			VT_LastScan = millis();
			VT_Scan();
		}
		VT_SendOneString();
	}
}

#endif
