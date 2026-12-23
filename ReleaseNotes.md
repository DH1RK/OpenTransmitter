## R01.01

- New codec **H.264** (software, NVIDIA, AMD, Intel) with command templates and the same default profiles as H.265.
  Software and NVIDIA have been tried by the author; AMD and Intel are untested.
- Default profile AV1 NVIDIA 1500 kS: FEC 2/3 instead of 5/6
- After an update, default profiles of a new codec are added to your profiles. Profiles you already have stay unchanged.

**Update from R01.00:** delete the folder `defaults` in the old installation, then unpack into the same folder. Your
settings and profiles in `userdata` are kept. Your own copy of
the AV1 NVIDIA 1500 kS profile keeps FEC 5/6: change it in the app if you want 2/3.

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
