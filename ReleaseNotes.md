## R01.00

First public release.

**Requirements:** Windows 10 or 11 (64 bit), .NET Framework 4.7.2 or newer, an SDR with Tezuka firmware or PlutoDVB2,
ffmpeg (full build) and, for AV1 only, TSDuck. Details in `README.md`.

- DVB-S2 transmitter for amateur radio DATV with H.265, H.266 and AV1 (software and graphics card encoders)
- Profiles per symbol rate, modulation and FEC; editable ffmpeg command templates
- SDR control over MQTT, reception spectrum, channel selection, PTT
- Drive level correction and limit per device
- Encoder status in the app, local check of the transport stream with **LOC**
- Start buttons for your own programs

The supplied profiles are work in progress and contain the drive levels of the author's station. Read the section
"Drive level" in `README.md` before the first transmission.
