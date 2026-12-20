# BmwDs2Scan v0.1.0 — first release (draft)

Open-source diagnostics for older BMW models (about 1995–2003) over the K-line:
E36, E38, E39, E46, E52, E53, E83, E85. Works with cheap USB K-line cables,
including the common "BMW Scanner 1.4" box.

## Downloads

- **Windows (win-x64):** desktop app + command line, with the EDIABAS .prg
  backend if the plug-in build succeeded (you supply the .prg files from your
  own EDIABAS/INPA installation).
- **Linux (linux-x64):** desktop app + command line, tested target Linux Mint.
  Run `linux-setup.sh` once for the BMW Scanner box, then log out and in.

No car at hand? Choose **Demo car** in the app, or run:

```
bmwds2scan-cli scan --demo --chassis E39
bmwds2scan-cli faults SRS --demo
```

Or try it in the browser (demo car anywhere; a real cable in Chrome/Edge):
https://tibortoth8807.github.io/BmwDs2Scan/

## What it does

- Scan which modules are fitted, read identification, read and clear fault memory.
- DS2 backend speaks the protocol itself (9600 baud, even parity); fault bytes
  are shown raw. The Windows .prg backend decodes codes and texts.
- Not included, on purpose: flashing, clearing airbag crash data, key
  programming / EWS. Coding is planned, with mandatory backup.

## Status — please read

Tested against a **simulated car** in CI (Windows + Linux). **Not yet tested
on a real car.** First real-car reports, especially from E39s with the BMW
Scanner box, will decide what needs fixing — please open an issue with your
chassis, cable and what happened.

Work with the engine off and a healthy battery, and note faults before
clearing them. Unofficial project, not affiliated with BMW AG. GPL-3.0.
