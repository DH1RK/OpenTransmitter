## R01.02 - PTT lock on occupied channels, LipSync

**Requirements:** Windows 10 or 11 (64 bit), .NET Framework 4.7.2 or newer, a Pluto-compatible SDR (Zynq 7020 with Tezuka firmware, or Zynq 7010 with PlutoDVB2), ffmpeg (full build) and, for AV1 only, TSDuck; details in `README.md`.

**Update from R01.01:** unpack the zip into the same folder. Your settings and profiles in `userdata` are kept, **including their Audio Delay** (see below).

Since R01.01:

### New

- **PTT is locked while the chosen channel is occupied** (#7)
  If the channel, with its whole symbol rate, overlaps a red field of the reception spectrum (500 to 33 kS rows), PTT cannot be switched on; the tooltip names the field. It is checked again after waiting for the empty queue. Switching off is always possible. Without spectrum data PTT stays possible, the tooltip says so.

- **LipSync test signal** (#11)
  `defaults\LipSync_Testsignal.mp4` flashes and beeps at the same instant. Play it in OBS or vMix and read the offset in OpenReceiver; how to set the Audio Delay with it is described in `README.md`.

- **Two default profiles**
  HEVC 500 kS QPSK 2/3 and AV1 NVIDIA 500 kS QPSK 2/3. New installations have them; an existing installation does not get them added.

### Changed

- **"Video Sync" is now "Audio Delay"**
  The value delays the sound. Profiles and command templates with the old name are still read.

- **Audio Delay 1000 ms instead of 1200 ms** (#11)
  In the program default and all supplied profiles. Profiles you already have keep their value: change it on the profile and press *Save*. The right value depends on your setup.

- **Help -> Website** opens the OpenTransmitter page.

### Fixed

- **PlutoDVB2: the Control tab stayed empty** (#9)
  Network, MAC, DNS and oscillator correction are now read from the PlutoDVB2 and shown read only.

## R01.01 - H.264 as a fourth codec

**Requirements:** Windows 10 or 11 (64 bit), .NET Framework 4.7.2 or newer, a Pluto-compatible SDR (Zynq 7020 with Tezuka firmware, or Zynq 7010 with PlutoDVB2), ffmpeg (full build) and, for AV1 only, TSDuck; details in `README.md`.

**Update from R01.00:** delete the folder `defaults` in the old installation, then unpack the zip into the same folder. Your settings and profiles in `userdata` are kept.

Since R01.00:

### New

- **H.264** (#3)  
  A fourth codec, button *H264* left of *HEVC*, with software encoding (libx264) and the encoders of NVIDIA, AMD and Intel. It has its own command templates and the same default profiles as H.265, with 4:2:0 8 bit. Software and NVIDIA have been tried by the author; AMD and Intel are untested.

- **Default profiles of a new codec after an update**  
  They are added to your profiles at start. Profiles you already have stay unchanged.

### Fixed

- **AV1 NVIDIA 1500 kS with the wrong FEC** (#1)  
  The default profile used QPSK 5/6 although its button reads QPSK 2/3. Your own copy of this profile keeps 5/6: change it in the app if you want 2/3.

## R01.00 - first public release

**Requirements:** Windows 10 or 11 (64 bit), .NET Framework 4.7.2 or newer, a Pluto-compatible SDR (Zynq 7020 with Tezuka firmware, or Zynq 7010 with PlutoDVB2), ffmpeg (full build) and, for AV1 only, TSDuck; details in `README.md`.

- **DVB-S2 transmitter for amateur radio DATV** with H.265, H.266 and AV1 (software and graphics card encoders)
- **Profiles** per symbol rate, modulation and FEC; editable ffmpeg command templates
- **SDR control over MQTT**, reception spectrum, channel selection, PTT
- **Drive level** correction and limit per device
- **Encoder status** in the app, local check of the transport stream with *LOC*
- **Start buttons** for your own programs

The supplied profiles are work in progress and contain the drive levels of the author's station. Read the section "Drive level" in `README.md` before the first transmission.
