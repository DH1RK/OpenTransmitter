## R01.03 - Compact view, DJ console, signs, spectrum fallback

**Requirements:** Windows 10 or 11 (64 bit), .NET Framework 4.7.2 or newer, a Pluto-compatible SDR (Zynq 7020 with Tezuka firmware, or Zynq 7010 with PlutoDVB2), ffmpeg (full build) and, for AV1 only, TSDuck; details in `README.md`. The commands and signs in the EIT are shown by OpenReceiver R02.00 or newer.

**Update from R01.02:** delete the folder `defaults` in the old installation, then unpack the zip into the same folder. Your settings and profiles in `userdata` are kept.

**Drive level:** several supplied profiles now have a much higher DRV than before (for example HEVC 1500 kS: 3.3 instead of -10.5). Your own profiles stay unchanged. Check **DRV delta** and **DRV max** of your device before you use a supplied profile or press *DEF*.

Since R01.02:

### New

- **Compact view** (#8)
  *Compact*, at the right of the tabs, shows a small window with the encoder, the presets in *Narrow*, *Normal* and *Wide*, PTT, Stop, LOC, DRV, buffer queue, up to three players (right-click to choose) and a small reception spectrum, which shows the level against the beacon while you transmit. *On Top* keeps it in front, *Full view* goes back. Mode, size and position are remembered.

- **DJ console Numark DJ2GO2 Touch** (#22, #26)
  Right *Play* button: PTT (hold to switch on, press to switch off). Browse encoder: turn for DRV in steps of 0.1 dB, press to store the profile. Switch it on under *Control*, group *Device*. The other controls belong to OpenReceiver, which can use the same console.

- **Signs and commands for the receivers** (#23)
  On the *EIT* tab: raise hand, like, heart, applause, laugh and surprised. *Clear* now also tells OpenReceiver to delete the texts of your station. Both need *EIT on*.

- **Fallback for the reception spectrum** (#29)
  When the BATC server delivers nothing for 15 s, another source with the same format is used until BATC is back, by default OpenReceiver on the same PC with a WB SDR (tick *Serve the spectrum to programs on this PC* there). The address is under *Control*, group *Local ports*, *Spectrum fallback*. A click on the source name at the top left of the *Reception Spectrum* switches between *BATC* (with the automatic fallback) and *WB SDR Rx* (only the fallback). Channels which the fallback receiver does not see are grey and not checked. The automatic switch has not been tried with a real outage of BATC.

### Changed

- **500 kS and more: PTT is locked above 10497 MHz** (#8)
  A dashed line in the spectrum shows the limit. If you change profile or channel while transmitting so that the signal reaches above it, PTT is switched off.

- **Compact and full view behave and name things the same way** (#28)
  The rows of the spectrum are named *Wide*, *Normal* and *Narrow*. PTT needs a running encoder and never starts it. After storing a profile both views show *stored*.

- **Full view like the compact view, and narrower** (#32)
  The window is 700 instead of 900 pixels wide. The reception spectrum has one mark per channel, *DRV* and PTT work as in the compact view, and buffer queue and input data are shown as wider graphs. Many controls have hints.

- **The last encoder is selected again at the next start** (#22)

- **Reception spectrum in the colours of OpenReceiver** (#35)
  Blue gradient background and a light grey curve, in the full and the compact view.

- **Title bar** (#35)
  The title reads *OpenTransmitter (DH1RK) - release*, also in the compact view. In the full window *Minimize* stands where *Maximize* was, so *Help* stays visible.

- **Supplied profiles updated**
  Audio delay, drive level and status values; some profiles are new. An existing installation keeps its own profiles and does not get the new ones added.

### Fixed

- **Blurry window icon in docks and task switchers** (#20)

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
