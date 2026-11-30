// In its own header: the Arduino IDE puts function prototypes at the top of the sketch, before any
// type defined in the .ino itself.
#pragma once
#include <stdint.h>

struct TestResult
{
	uint32_t Sent = 0;			// frames accepted by write()
	uint32_t Refused = 0;		// write() calls refused (queue full); the frame is retried
	uint32_t MaxQueue = 0;		// largest queue count seen
	uint32_t Failures = 0;		// expectations the sketch can check itself
};
