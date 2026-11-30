// FlexCAN_T4 transmit race test (RateControl Outstanding_Items A5 8j,
// Design Docs\FlexCAN_T4_TX_Race_Bug_Report.md).
//
// Runs on the RC Teensy 4.1 board (CAN1, 250 kbit/s) with PCAN-View recording the bus. Uses the
// FlexCAN_T4 bundled in the AgIsoStack library (FlexCAN_T4.hpp), set up as AgIsoStack's
// FlexCANT4Plugin does it, with a 64-frame transmit queue.
//
// Every frame: ID 0x1CFF55F0 (proprietary B, source 0xF0), bytes 0-3 = frame counter (little
// endian, from 0 in each test), byte 4 = test number, byte 5 = run number, bytes 6-7 = 0xFF.
// check_trace.ps1 checks the counters per test in the saved .trc file.
//
// Serial monitor (115200, line feed): 1-6 run one test, a runs all, ? lists them.
//   1  Queue empty, mailbox free: 200 frames 5 ms apart; each must go straight out (queue stays 0).
//   2  Queue empty, mailbox busy: pairs of frames back to back; the second must be queued (queue 1).
//   3  Queue not empty, mailbox free: 2000 frames in bursts of 8; order on the bus must hold.
//   4  Queue full: fill until refused, check nothing was overwritten, then drain.
//   5  Stress (the race): 20,000 sequential frames, retry-on-full in a tight loop, as AgIsoStack's
//      update() does. Before the fix: N, N+65, N+2 jumps. After: none.
//   6  Non-sequential path: 20,000 frames, seq = 0, retry-on-full. Order is not promised on this
//      path (several mailboxes), so only loss and duplicates are checked.
//
// Keep AOG-TaskController off while it runs (the bus is near 100 % during tests 3-6).

// BEFORE-FIX BASELINE: the same tests against the UNPATCHED FlexCAN_T4 that AgIsoStack++ bundles
// (src\ = hardware_integration/lib/Teensy/FlexCan_T4, without FlexCAN_T4_tx_race.patch). The
// AgIsoStack library must NOT be included here: its plugin instantiates the same FlexCAN_T4 template
// (CAN1, RX_SIZE_2, TX_SIZE_64), so the linker could mix the patched and unpatched write().
// Run numbers start at 101 so the frames can't be mistaken for the fixed sketch's (1-6).
#include "src/FlexCAN_T4.hpp"
#include "TestResult.h"

FlexCAN_T4<CAN1, RX_SIZE_2, TX_SIZE_64> Bus;

const uint32_t TestID = 0x1CFF55F0;
uint8_t RunNumber = 100;

volatile uint32_t ReceivedCount = 0;
void OnReceive(const CAN_message_t& msg) { ReceivedCount++; }

CAN_message_t MakeFrame(uint8_t test, uint32_t counter, bool sequential)
{
	CAN_message_t msg;
	msg.id = TestID;
	msg.flags.extended = 1;
	msg.len = 8;
	msg.seq = sequential ? 1 : 0;
	msg.buf[0] = counter & 0xFF;
	msg.buf[1] = (counter >> 8) & 0xFF;
	msg.buf[2] = (counter >> 16) & 0xFF;
	msg.buf[3] = (counter >> 24) & 0xFF;
	msg.buf[4] = test;
	msg.buf[5] = RunNumber;
	msg.buf[6] = 0xFF;
	msg.buf[7] = 0xFF;
	return msg;
}

// Sends one frame, retrying while the queue is full (as AgIsoStack keeps a refused frame)
void SendRetry(const CAN_message_t& msg, TestResult& r)
{
	while (!Bus.write(msg)) r.Refused++;
	r.Sent++;
	uint32_t q = Bus.getTXQueueCount();
	if (q > r.MaxQueue) r.MaxQueue = q;
}

void WaitDrained()
{
	uint32_t start = millis();
	while (Bus.getTXQueueCount() > 0 && millis() - start < 2000) {}
	delay(20);	// the last frame leaves the mailbox
}

void Report(uint8_t test, const char* name, const TestResult& r, uint32_t ms)
{
	Serial.printf("Test %u %s: sent %lu, refused %lu, max queue %lu, %lu ms, self-check %s\n",
		test, name, r.Sent, r.Refused, r.MaxQueue, ms, r.Failures ? "FAILED" : "ok");
	if (r.Failures) Serial.printf("  %lu self-check failure(s)\n", r.Failures);
}

void Test1()
{
	TestResult r;
	uint32_t t = millis();
	for (uint32_t i = 0; i < 200; i++)
	{
		CAN_message_t msg = MakeFrame(1, i, true);
		SendRetry(msg, r);
		if (Bus.getTXQueueCount() != 0) r.Failures++;	// must have gone straight to the mailbox
		delay(5);
	}
	WaitDrained();
	Report(1, "queue empty, mailbox free", r, millis() - t);
}

void Test2()
{
	TestResult r;
	uint32_t t = millis();
	for (uint32_t i = 0; i < 400; i += 2)
	{
		CAN_message_t a = MakeFrame(2, i, true);
		CAN_message_t b = MakeFrame(2, i + 1, true);
		SendRetry(a, r);
		SendRetry(b, r);	// a is still on the wire: b must wait in the queue
		if (Bus.getTXQueueCount() != 1) r.Failures++;
		delay(5);
	}
	WaitDrained();
	Report(2, "queue empty, mailbox busy", r, millis() - t);
}

void Test3()
{
	TestResult r;
	uint32_t t = millis();
	for (uint32_t i = 0; i < 2000; i++)
	{
		CAN_message_t msg = MakeFrame(3, i, true);
		SendRetry(msg, r);
		// every 8 frames, pause about the time 4 frames take, so new frames arrive while the
		// queue is draining and the mailbox keeps coming free
		if ((i & 7) == 7) delayMicroseconds(2200);
	}
	WaitDrained();
	Report(3, "queue not empty, mailbox free", r, millis() - t);
}

void Test4()
{
	TestResult r;
	uint32_t t = millis();
	uint32_t counter = 0;
	// fill without retrying: stop at the first refusal
	while (true)
	{
		CAN_message_t msg = MakeFrame(4, counter, true);
		if (!Bus.write(msg)) { r.Refused++; break; }
		r.Sent++;
		counter++;
		uint32_t q = Bus.getTXQueueCount();
		if (q > r.MaxQueue) r.MaxQueue = q;
		if (counter > 1000) { r.Failures++; break; }	// never refused: no full check
	}
	if (r.MaxQueue != 64) r.Failures++;
	// the refused frame (counter) is sent now, after the drain: the trace must show 0 .. counter
	// with no gap (a full queue that overwrote would lose the oldest frames)
	WaitDrained();
	CAN_message_t last = MakeFrame(4, counter, true);
	SendRetry(last, r);
	WaitDrained();
	Report(4, "queue full", r, millis() - t);
	Serial.printf("  accepted before refusal: %lu (expected 65: 1 in the mailbox + 64 queued)\n", counter);
}

void Stress(uint8_t test, const char* name, bool sequential)
{
	TestResult r;
	uint32_t t = millis();
	for (uint32_t i = 0; i < 20000; i++)
	{
		CAN_message_t msg = MakeFrame(test, i, sequential);
		SendRetry(msg, r);
	}
	WaitDrained();
	Report(test, name, r, millis() - t);
}

void RunTest(char c)
{
	RunNumber++;
	switch (c)
	{
	case '1': Test1(); break;
	case '2': Test2(); break;
	case '3': Test3(); break;
	case '4': Test4(); break;
	case '5': Stress(5, "stress, sequential", true); break;
	case '6': Stress(6, "stress, non-sequential", false); break;
	}
}

void Help()
{
	Serial.println("FlexCAN_T4 tx race test, BEFORE FIX (unpatched): 1-6 run one test, a all, ? this list");
	Serial.println(" 1 queue empty/mailbox free  2 queue empty/mailbox busy  3 queue not empty/mailbox free");
	Serial.println(" 4 queue full  5 stress sequential  6 stress non-sequential");
}

void setup()
{
	Serial.begin(115200);
	delay(1500);
	// as AgIsoStack's FlexCANT4Plugin::open()
	Bus.begin();
	Bus.setBaudRate(250000);
	Bus.enableFIFO();
	Bus.enableFIFOInterrupt();
	Bus.onReceive(OnReceive);
	Help();
}

void loop()
{
	if (Serial.available())
	{
		char c = Serial.read();
		if (c >= '1' && c <= '6') RunTest(c);
		else if (c == 'a')
		{
			for (char t = '1'; t <= '6'; t++) RunTest(t);
			Serial.println("All tests done: stop PCAN-View and save the trace");
		}
		else if (c == '?') Help();
	}
}
