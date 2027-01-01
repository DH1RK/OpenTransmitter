# <img src="images/OpenTransmitter.png" alt="" width="48" align="center"> OpenTransmitter

**Release R01.03**

A Windows app for amateur radio digital TV (DATV): it encodes camera and microphone with ffmpeg and sends the
transport stream to an SDR, which transmits it as DVB-S2 (for example to QO-100).

**You need an amateur radio licence to transmit. You are responsible for every transmission.** The app shows a
disclaimer at start; you can read it again under *Help -> Disclaimer*.

## Features

- Profiles per codec and symbol rate on one button, with notes, status and a side by side comparison
  (optionally in Beyond Compare)
- Codecs H.264, H.265, H.266 (VVC) and AV1; encoder hardware SW, NVIDIA, AMD or Intel, with a test run that shows whether
  it works on your PC
- The ffmpeg command line is built from editable parts (tab "Command")
- ffmpeg status line inside the app; the bitrate turns red when it is more than 5 % above the TS rate. A click
  shows the full output
- PTT, power, fine tune and buffer telemetry over MQTT; several SDRs, each can be marked "RX only"
- DRV delta and DRV maximum per SDR, so the same profiles fit different hardware
- LOC mode to check picture and sound with a local player without transmitting
- EIT text and signs for the receivers, start buttons for your own programs
- Compact view and control with a DJ console
- Reception spectrum from BATC / AMSAT-UK, with a fallback source when it is down

## Boost your Karma

If you use and enjoy OpenTransmitter and would like to support the development, then you can donate via PayPal:

[![Donate via PayPal.me](https://img.shields.io/badge/PayPal.me-Donate-0070BA?logo=paypal&logoColor=white)](https://paypal.me/dh1rk)

## Requirements

| What | Notes |
|---|---|
| Windows 10 or 11, 64 bit | .NET Framework 4.7.2 or newer |
| SDR | Pluto-compatible SDR with Zynq 7020 and Tezuka firmware (e.g. LibreSDR, PlutoSky 7020, AntSDR E200/E310, SignalSDR Pro), or a Pluto with Zynq 7010 (e.g. Pluto Rev. B) with PlutoDVB2; controlled over MQTT only. Tezuka cannot transmit DATV on a Zynq 7010. |
| [ffmpeg](https://ffmpeg.org/download.html) | Windows builds: [gyan.dev](https://www.gyan.dev/ffmpeg/builds/), take a **full** build (H.266 needs `libvvenc`) |
| [TSDuck](https://tsduck.io/) (`tsp.exe`) | AV1 only |

## Installing ffmpeg and TSDuck

Neither is included; download them before the first start.

- **ffmpeg** needs no installation. Unpack the archive, for example to `C:\ffmpeg`, so that you have
  `C:\ffmpeg\bin\ffmpeg.exe`. The app also finds it in `ffmpeg\bin` next to the program, in
  `C:\Program Files\ffmpeg\bin` and on the `PATH`. Any other folder works too: choose `ffmpeg.exe` on the tab
  **Command**.
- **TSDuck** (only for AV1): run its installer and keep the default folder. The app finds `tsp.exe` there; if you
  installed it elsewhere, set the path on the tab **Control**.

**Versions I use.** Newer ones may work as well, but these are the ones on my station:

| Program | Version | Download |
|---|---|---|
| ffmpeg | `2026-12-17-git-56e11dfd4e`, full build from gyan.dev | [full_build.7z](https://github.com/GyanD/codexffmpeg/releases/download/2026-12-17-git-56e11dfd4e/ffmpeg-2026-12-17-git-56e11dfd4e-full_build.7z) or [full_build.zip](https://github.com/GyanD/codexffmpeg/releases/download/2026-12-17-git-56e11dfd4e/ffmpeg-2026-12-17-git-56e11dfd4e-full_build.zip) |
| TSDuck | 3.34-3197 | [installer](https://github.com/tsduck/tsduck/releases/download/v3.34-3197/TSDuck-Win64-3.34-3197.exe) ([release page](https://github.com/tsduck/tsduck/releases/tag/v3.34-3197)) |

## First start

1. Accept the disclaimer. On this first start the app opens the tab **Control**.
2. **Control**: enter your callsign and provider name, then press **Scan** to find your SDR (or enter its address).
   Mark devices that must never transmit as **RX only**.
3. **Control**, group "Device": set **DRV delta** and **DRV max** (see below).
4. **Control**, group "FFMPEG settings": choose video and audio device.
5. Tab **Command**: check the path of ffmpeg.
6. Tab **Profile**: pick codec and hardware, then a profile. Check the result with **LOC** first.
7. Press **PTT** to transmit. PTT is locked while the chosen channel is occupied in the reception spectrum, and for
   500 kS and more if the signal would reach above 10497 MHz.

## Reception spectrum

The spectrum comes from the BATC / AMSAT-UK server. When that delivers nothing for 15 s, OpenTransmitter takes the
fallback set under **Control**, group "Local ports", **Spectrum fallback**, and goes back as soon as BATC delivers again. The
source label at the top left of the "Reception Spectrum" switches with a click between **BATC** (as described) and **WB SDR Rx**
(only the fallback). The
default fallback is OpenReceiver on the same PC with a WB SDR (`ws://127.0.0.1:8096/wb/fft`; in OpenReceiver tick *Serve the spectrum
to programs on this PC*); the Raspberry Pi bridge of OpenReceiver works too (`ws://<rpi>:8096/wb/fft`). The frame of the
spectrum is green with BATC, orange with the fallback and red without data. Channels which the fallback receiver does not
see are grey: they are not checked, PTT stays possible.

## Compact view

*Compact*, at the right of the tabs, opens a small window for daily use; set everything up in the full view first. It has
the encoder, the presets in *Narrow* (125 kS and less), *Normal* (500, 333 and 250 kS) and *Wide* (1000 kS and more), PTT,
Stop, LOC, up to three players (right-click to choose) and a small reception spectrum. A preset starts the encoder, PTT is
locked until it runs. The DRV slider goes back to the value of the profile with a right-click; hold the right button for 3 s
to store the value in the profile. *On Top* keeps the window in front, *Full view* goes back.

## Signs and commands for the receivers

With *EIT on*, the buttons on the *EIT* tab send raise hand, like, heart, applause, laugh or surprised along with the
picture, and *Clear* tells the receivers to delete the texts of your station.
[OpenReceiver](https://github.com/DH1RK/OpenReceiver) R02.00 or newer shows them.

## DJ console

A Numark DJ2GO2 Touch can be switched on under **Control**, group "Device", **DJ console DJ2GO2**:

| Control | Function |
|---|---|
| Play, right deck | PTT: hold 0.6 s to switch on, press to switch off; the LED is on while transmitting |
| Browse encoder, turn | DRV in steps of 0.1 dB, never up beyond DRV max |
| Browse encoder, press | store the active profile |

PTT from the console follows the same locks as the button. The other controls of the console belong to OpenReceiver, which
can use it at the same time.

## Drive level

DRV is the TX gain sent to the SDR (0 dB is its maximum), not a calibrated output power. The supplied profiles
contain the values of the author's station and **can be far too high for yours**.

- **DRV delta [dB]** is added to the DRV of every profile for this device; the profile files are not changed.
  Set a clearly negative value before the first transmission, for example -15.
- To calibrate: pick a profile, adjust the power until it fits your station, then press **Set as global delta**.
- **DRV max [dBm]** limits what a profile can set (0 = no limit).

## Profiles

The supplied profiles are work in progress and a starting point only. Check every profile before you use it.

## LipSync: set the Audio Delay

`defaults\LipSync_Testsignal.mp4` flashes and beeps at the same instant every 2 s. [OpenReceiver](https://github.com/DH1RK/OpenReceiver) measures the offset between the two.

1. Add the file as a media source in OBS or vMix and let it loop. Its sound must take the same way to OpenTransmitter as your programme (in OBS with a monitoring device: switch on monitoring for this source).
2. Transmit with the profile you want to adjust and receive your own signal in OpenReceiver.
3. Read **LipSync** on its **TS Info** tab.
4. Sound *late*: lower **Audio Delay** by that much. Sound *early*: raise it. Save the profile.

Camera and microphone are not part of this measurement. A difference between the two is corrected at the microphone, not with Audio Delay.

## Tested

Transmitting with a LibreSDR; NVIDIA (H.264, H.265, AV1) and software encoders on Windows 11. PlutoDVB2 support is new and
only partly tested. AMD and Intel encoders have not been tried on real hardware yet; reports are welcome.

## Build

Visual Studio with .NET desktop development. Restore the NuGet packages listed in `sources\packages.config`, then
build `OpenTransmitter.sln` for x64.

## Log

Each start writes a file to `logs\` next to the program (the newest 10 are kept). For more detail start with
`--debuglevel 1`. Please attach the log to error reports.

## Licence

GPL-3.0, see [LICENSE](LICENSE). Copyright (c) 2026 Rüdiger, DH1RK. Third-party components: see
[THIRD-PARTY.md](THIRD-PARTY.md).

The software is provided "as is", without warranty of any kind.
