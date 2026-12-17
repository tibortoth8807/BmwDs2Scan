# BmwDs2Scan

**Open-source diagnostics for older BMW models (about 1995–2003) over the K-line: E36, E38, E39, E46, E52, E53,
E83, E85.** It runs on Windows and Linux (tested target: Linux Mint) and works with cheap USB K-line cables,
including the common "BMW Scanner 1.4" box.

> **Unofficial.** This project is not affiliated with, endorsed by or connected to BMW AG. "BMW" and model names are
> used only to say which cars it is for. No BMW software or files are included.

[![CI](https://github.com/tibortoth8807/BmwDs2Scan/actions/workflows/ci.yml/badge.svg)](https://github.com/tibortoth8807/BmwDs2Scan/actions/workflows/ci.yml)

**[Open it in the browser →](https://tibortoth8807.github.io/BmwDs2Scan/)** Try the demo car in any browser, or
connect a real K-line cable in Chrome or Edge on a computer. Nothing to install apart from the cable's driver.

## What it does

| | DS2 backend | EDIABAS .prg backend |
|---|---|---|
| Runs on | Windows, Linux, and in the browser (Chrome/Edge) | Windows |
| Needs | a K-line cable | a K-line cable and BMW's module description files (.prg), which you supply |
| Find which modules are fitted (scan) | ✔ | ✔ |
| Identification (part number, versions) | ✔ raw, part number recognised | ✔ decoded |
| Read fault memory | ✔ **raw bytes** | ✔ codes and texts |
| Clear fault memory | ✔ | ✔ |
| Demo mode with a simulated E39 | ✔ | – |

The DS2 backend speaks the protocol itself: 9600 baud, even parity, address-length-data-XOR telegrams on the
single-wire K-line. The commands for identification (0x00), reading (0x04) and clearing (0x05) fault memory are
shared by DS2 modules. What the fault bytes mean differs from module to module, so this backend shows them raw.

The .prg backend uses [EdiabasLib](https://github.com/uholeschak/ediabaslib), an open-source re-implementation of
BMW's EDIABAS runtime, together with the module description files from an existing EDIABAS/INPA installation
(usually `C:\EDIABAS\Ecu`). Those files tell, per module, how to read it and what each fault code means. Point the
app at that folder.

**Not included, on purpose:**
- **Flashing** engine software (DME/DDE). An interrupted write over K-line can leave a module unusable; use
  established tools for that.
- **Clearing crash data in the airbag module.** After a deployment the module and the fired parts must be
  replaced. Ordinary SRS fault codes can be read and cleared.
- **Key programming / EWS.** That needs the immobiliser's secret data, read from the module itself, not a
  diagnostic protocol.
- **Coding** (changing module options). This is planned, together with a mandatory backup of the original coding.

## Quick start

Download the package for your system from the Releases page, unzip it, and start `BmwDs2Scan` (desktop) or
`bmwds2scan-cli` (command line). No car at hand? Choose **Demo car** in the app, or:

```bash
bmwds2scan-cli scan --demo --chassis E39
bmwds2scan-cli faults SRS --demo
```

In the car: ignition on (engine off), cable in the OBD socket, then **Test adapter** → **Scan modules** → select a
module → **Read identification** / **Read fault memory**.

```bash
bmwds2scan-cli ports
bmwds2scan-cli probe --port /dev/ttyUSB0          # is this a plain K-line adapter?
bmwds2scan-cli scan  --port /dev/ttyUSB0 --chassis E39
bmwds2scan-cli faults DME --port COM3 --trace      # --trace prints every byte on the line
bmwds2scan-cli faults DME --port COM3 --backend ediabas --ecu C:\EDIABAS\Ecu
```

## In the browser

The web version is the same C# DS2 core compiled to WebAssembly (Blazor) and served from GitHub Pages. It talks to
the cable through the browser's **Web Serial API**: the browser shows a port picker, and only the port you choose is
opened. Web Serial exists in Chrome and Edge on Windows, Linux and macOS; Firefox and Safari can only run the demo
car. The cable's operating-system driver is needed exactly as for the desktop app (below). The .prg backend is not
available in the browser.

The **demo car** is not an emulated serial port. The program sends its DS2 telegrams to a made-up E39 inside the
program that echoes like a real cable and answers like real modules (with invented part numbers and faults), so
everything except the physical port runs as it would in a car. The automated tests use the same simulated car.

## The adapter

Any FTDI-based "INPA / K+DCAN" style cable that passes the K-line through should work. For older E-series cars the
cable must connect OBD pins 7 and 8 (some have a switch or internal jumper).

**"BMW Scanner 1.4" (PA Soft style) box.** It contains an FTDI chip with its own USB ID (`0333:0137`). Whether it is a
plain K-line adapter is what **Test adapter** finds out: it sends a harmless telegram and checks that it comes back
unchanged.

- **Windows:** install the driver that came with it. If no COM port appears, open Device Manager → *Universal Serial
  Bus controllers* → the BMW Scanner / *USB Serial Converter* → Properties → Advanced → tick **Load VCP**, replug.
- **Linux Mint:** run `sh linux-setup.sh` once (in the package, or `scripts/` in the repo). It tells the kernel's
  FTDI driver about the box's USB ID and adds you to the `dialout` group; log out and in once. The box then appears as
  `/dev/ttyUSB0` (and `/dev/bmw-kline`).

## Module list

[`modules.json`](src/BmwDs2Scan.Core/Modules/modules.json) lists the modules to scan: DS2 address, name, chassis and
the EDIABAS description file for the .prg backend. A `modules.json` next to the program replaces the built-in list, so
you can fix an address or file name without rebuilding. **The addresses and file names come from community
documentation and are marked `verified: false` until someone confirms them on a car.** Corrections are very welcome.

## Status: what is tested and what is not

- The DS2 protocol layer, the backends and the command line are tested against a **simulated car** that echoes like
  a real cable and can corrupt, cut off or delay answers (`tests/`, run in CI on Windows and Linux).
- **Not yet tested on a real car.** First real-car reports, especially from E39s with the BMW Scanner box, will
  decide what needs fixing.
- The .prg plug-in is built in CI from EdiabasLib's source. If that build fails, the Windows package still contains
  the DS2 backend.

## Build from source

```bash
dotnet build BmwDs2Scan.slnx
dotnet test tests/BmwDs2Scan.Tests
dotnet run --project src/BmwDs2Scan.App
dotnet run --project src/BmwDs2Scan.Web    # browser version on http://localhost:5xxx
# Windows .prg plug-in:
./build/fetch-ediabaslib.ps1
dotnet build src/BmwDs2Scan.Ediabas
```

```text
src/BmwDs2Scan.Core      DS2 telegrams and client, serial K-line, adapter test, module list, backends, simulated car
src/BmwDs2Scan.Ediabas   Windows plug-in: EdiabasLib + your .prg files (loaded at run time if present)
src/BmwDs2Scan.App       desktop app (Avalonia: Windows and Linux)
src/BmwDs2Scan.Web       browser version (Blazor WebAssembly + Web Serial), deployed to GitHub Pages
src/BmwDs2Scan.Cli       command line
tests/                   tests against the simulated car
```

## Safety

Diagnostics talk to safety-related systems. Work with the engine off and a healthy battery, read and note faults
before clearing them, and remember that clearing a fault repairs nothing. An airbag warning light that stays on means
the airbag system may not work: have it checked. You use this software at your own risk.

## License

GPL-3.0 (see [LICENSE](LICENSE)), because the .prg plug-in builds on EdiabasLib by Ulrich Holeschak, which is GPL-3.0.
