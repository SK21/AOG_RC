
// If both onboard relays and remote relays are enabled, onboard relays will do 0-7, remote will do 8-15.
// If only one or the other are enabled it will do 0-15.

uint8_t Relays8[] = { 7,5,3,1,8,10,12,14 }; // 8 relay module and a PCA9535PW
uint8_t Relays16[] = { 15,14,13,12,11,10,9,8,0,1,2,3,4,5,6,7 }; // 16 relay module and a PCA9535PW

uint8_t NewLo = 0;
uint8_t NewHi = 0;

void CheckRelays()
{
	bool Connected = false;
	for (int i = 0; i < MDL.SensorCount; i++)
	{
		if (SensorConnected[i])
		{
			Connected = true;
			break;
		}
	}

#if ISOBUS_ENABLED
	// the board's own relay types (ISOBUS_Relay_Types_Design.md): RC's 32501 isn't sent in ISOBUS mode.
	// Comm loss = master off, no section on: Bypass, Invert_Section, Invert_Master and Power on (RC's set).
	if (Connected)
	{
		TC_RelayOutputs(MasterOn, static_cast<uint16_t>(RelayLo | (RelayHi << 8)), NewLo, NewHi);
		TC_DrivenLo = RelayLo;
		TC_DrivenHi = RelayHi;
	}
	else
	{
		TC_RelayOutputs(false, 0, NewLo, NewHi);
		TC_DrivenLo = 0;
		TC_DrivenHi = 0;
	}
#else
	if (Connected)
	{
		NewLo = RelayLo;
		NewHi = RelayHi;
	}
	else
	{
		// connection lost, enable power and inverted relays
		// for valves that require power to close
		NewLo = PowerRelayLo | InvertedLo;
		NewHi = PowerRelayHi | InvertedHi;
	}
#endif

	// onboard relays
	byte End = 15;
	if (MDL.RemoteRelayControl > 0) End = 7; // remote does last 8
	ControlSwitch(0, End, MDL.OnboardRelayControl);


	// remote relays
	byte Start = 0;
	if (MDL.OnboardRelayControl > 0) Start = 8; // onboard does first 8
	ControlSwitch(Start, 15, MDL.RemoteRelayControl);
}

void ControlSwitch(byte Start, byte End, byte Control)
{
	uint8_t Rlys;
	bool BitState;
	uint8_t IOpin;

	switch (Control)
	{
	case 1:
		// GPIOs
		for (int j = 0; j < 2; j++)
		{
			if (j < 1) Rlys = NewLo; else Rlys = NewHi;
			for (int i = 0; i < 8; i++)
			{
				int Pin = i + j * 8;
				if (MDL.RelayControlPins[Pin] < NC && Pin >= Start && Pin <= End) // check if relay is enabled
				{
					if (bitRead(Rlys, i)) digitalWrite(MDL.RelayControlPins[i + j * 8], MDL.InvertRelay); else digitalWrite(MDL.RelayControlPins[i + j * 8], !MDL.InvertRelay);
				}
			}
		}
		break;

	case 2:
		// PCA9555 8 relays
		if (PCA9555PW_found)
		{
			uint8_t RelayByte = (Start == 0) ? NewLo : NewHi;
			for (int i = 0; i < 8; i++)
			{
				IOpin = Relays8[i];
				if (bitRead(RelayByte, i))
				{
					PCA.write(IOpin, PCA95x5::Level::L);
				}
				else
				{
					PCA.write(IOpin, PCA95x5::Level::H);
				}
			}
		}
		break;

	case 3:
		// PCA9555 16 relays
		if (PCA9555PW_found)
		{
			for (int i = 0; i < 16; i++)
			{
				if (i >= Start && i <= End)
				{
					if (i < 8)
					{
						BitState = bitRead(NewLo, i);
					}
					else
					{
						BitState = bitRead(NewHi, i - 8);
					}
					IOpin = Relays16[i];
					if (BitState)
					{
						PCA.write(IOpin, PCA95x5::Level::L);
					}
					else
					{
						PCA.write(IOpin, PCA95x5::Level::H);
					}
				}
			}
		}
		break;

	case 4:
		// MCP23017 control pins, example { 8,9,10,11,12,13,14,15,7,6,5,4,3,2,1,0 }

		if (MCP23017_found)
		{
			uint8_t mcpOutA = 0;
			uint8_t mcpOutB = 0;
			uint8_t Relay;
			uint8_t RelayBanks[] = { NewLo, NewHi };

			for (int bit = 0; bit < 8; bit++)
			{
				for (int bank = 0; bank < 2; bank++)
				{
					Relay = bit + bank * 8;
					if (Relay >= Start && Relay <= End)
					{
						if ((RelayBanks[bank] & (1 << bit)) == (1 << bit))
						{
							if (MDL.RelayControlPins[Relay] < 8)
							{
								mcpOutA |= (1 << MDL.RelayControlPins[Relay]);
							}
							else
							{
								mcpOutB |= (1 << (MDL.RelayControlPins[Relay] - 8));
							}
						}
					}
				}
			}

			if (MDL.InvertRelay)
			{
				mcpOutA = (uint8_t)~mcpOutA;
				mcpOutB = (uint8_t)~mcpOutB;
			}

			// Now send the output bytes.
			Wire.beginTransmission(MCP23017address);
			Wire.write(0x12);         // Starting register address (GPIOA)
			Wire.write(mcpOutA);      // GPA value
			Wire.write(mcpOutB);      // GPB value
			Wire.endTransmission();
		}
		break;
	}
}


