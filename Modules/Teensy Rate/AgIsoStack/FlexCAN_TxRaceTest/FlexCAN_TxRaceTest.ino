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
// Serial monitor (115200, line feed): 1-8 run one test, a runs all, ? lists them.
//   1  Queue empty, mailbox free: 200 frames 5 ms apart; each must go straight out (queue stays 0).
//   2  Queue empty, mailbox busy: pairs of frames back to back; the second must be queued (queue 1).
//   3  Queue not empty, mailbox free: 2000 frames in bursts of 8; order on the bus must hold.
//   4  Queue full: fill until refused, check nothing was overwritten, then drain.
//   5  Stress (the race): 20,000 sequential frames, retry-on-full in a tight loop, as AgIsoStack's
//      update() does. Before the fix: N, N+65, N+2 jumps. After: none.
//   6  Non-sequential path: 20,000 frames, seq = 0, retry-on-full. Order is not promised on this
//      path (several mailboxes), so only loss and duplicates are checked.
//   7  events(), non-sequential (AgIsoStack++ issue #988): as 6, with events() after every write
//      and while retrying. Only loss and duplicates are checked.
//   8  events(), mixed: as 7, every 4th frame sequential. A sequential frame at the front of the
//      queue waits for its own mailbox, so the interrupt leaves the other mailboxes idle; once it
//      has gone, events() finds a non-sequential frame at the front and several free mailboxes.
//      #988: that frame is sent once per free mailbox and the frames behind it are dropped.
//      Before the fix: repeated and missing counters. After: none.
//   9  events(), deterministic (as megax on tonton81/FlexCAN_T4 #78): interrupts off, 24
//      non-sequential frames (the first fill the transmit mailboxes, the rest queue), wait until
//      every mailbox has sent, then one events() call: the queue must shrink by exactly 1.
//      #988: it shrinks by the number of free mailboxes (the front frame repeated, the rest lost).
//      Self-checking on serial; the trace shows the same as repeats + missing counters.
// Tests 7-9 call events(), which from then on hands received frames to OnReceive only from
// events() (FlexCAN_T4's isEventsUsed): power-cycle before running tests 1-6 again.
//
// Keep AOG-TaskController off while it runs (the bus is near 100 % during tests 3-9).

#include <AgIsoStack.hpp>	// first, as RCteensy: Visual Micro finds the library by its main header
#include <FlexCAN_T4.hpp>	// AgIsoStack's (patched) FlexCAN_T4 copy, not the Teensyduino one
#include "TestResult.h"

FlexCAN_T4<CAN1, RX_SIZE_2, TX_SIZE_64> Bus;

const uint32_t TestID = 0x1CFF55F0;
uint8_t RunNumber = 0;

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

// As SendRetry, calling events() after the write and while retrying (tests 7-8)
void SendRetryEvents(const CAN_message_t& msg, TestResult& r)
{
	while (!Bus.write(msg))
	{
		r.Refused++;
		Bus.events();
	}
	r.Sent++;
	Bus.events();
	uint32_t q = Bus.getTXQueueCount();
	if (q > r.MaxQueue) r.MaxQueue = q;
}

void WaitDrained(bool callEvents = false)
{
	uint32_t start = millis();
	while (Bus.getTXQueueCount() > 0 && millis() - start < 2000)
	{
		if (callEvents) Bus.events();
	}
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

// Tests 7-8: events() after every write; seqEvery = every n-th frame sequential (0 = none)
void StressEvents(uint8_t test, const char* name, uint32_t seqEvery)
{
	TestResult r;
	uint32_t t = millis();
	for (uint32_t i = 0; i < 20000; i++)
	{
		bool sequential = (seqEvery > 0) && (i % seqEvery == 0);
		CAN_message_t msg = MakeFrame(test, i, sequential);
		SendRetryEvents(msg, r);
	}
	WaitDrained(true);
	if (Bus.getTXQueueCount() > 0) r.Failures++;	// queue never drained
	Report(test, name, r, millis() - t);
	Serial.printf("  queue left %lu; check the trace for repeated / missing counters (#988)\n", Bus.getTXQueueCount());
}

// Test 9: one events() call with every transmit mailbox free and frames queued
void Test9()
{
	TestResult r;
	uint32_t t = millis();
	const uint32_t Frames = 24;
	for (uint8_t round = 0; round < 10; round++)
	{
		uint32_t base = round * Frames;
		__disable_irq();	// no transmit interrupt refills a mailbox until the check is done
		for (uint32_t i = 0; i < Frames; i++)
		{
			CAN_message_t msg = MakeFrame(9, base + i, false);
			if (Bus.write(msg)) r.Sent++;
			else r.Refused++;
		}
		delayMicroseconds(10000);	// every loaded mailbox sends (8-byte frame ~0.5 ms at 250 kbit/s)
		uint32_t before = Bus.getTXQueueCount();
		Bus.events();	// re-enables only this bus's NVIC line; interrupts stay off globally
		uint32_t after = Bus.getTXQueueCount();
		__enable_irq();
		if (before == 0 || before - after != 1) r.Failures++;
		if (round == 0 || before - after != 1)
			Serial.printf("  round %u: queue %lu -> %lu after one events() (expected -1)\n", round, before, after);
		if (before > r.MaxQueue) r.MaxQueue = before;
		WaitDrained(true);
		delay(5);
	}
	Report(9, "events(), deterministic", r, millis() - t);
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
	case '7': StressEvents(7, "events(), non-sequential", 0); break;
	case '8': StressEvents(8, "events(), mixed (every 4th sequential)", 4); break;
	case '9': Test9(); break;
	}
}

void Help()
{
	Serial.println("FlexCAN_T4 tx race test: 1-9 run one test, a all, ? this list");
	Serial.println(" 1 queue empty/mailbox free  2 queue empty/mailbox busy  3 queue not empty/mailbox free");
	Serial.println(" 4 queue full  5 stress sequential  6 stress non-sequential");
	Serial.println(" 7 events() non-sequential  8 events() mixed  9 events() deterministic (#988)");
	Serial.println(" (7-9 switch receive to events(): power-cycle before 1-6 again)");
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
		if (c >= '1' && c <= '9') RunTest(c);
		else if (c == 'a')
		{
			for (char t = '1'; t <= '9'; t++) RunTest(t);
			Serial.println("All tests done: stop PCAN-View and save the trace");
		}
		else if (c == '?') Help();
	}
}
