<p align="center">
  <img src="docs/assets/banner.png" alt="SandVisor — a focused Windows desktop for Linux virtual machines" width="100%">
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-0f8a7a?style=flat-square" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2011%20x64-0078d4?style=flat-square" alt="Platform: Windows 11 x64">
  <img src="https://img.shields.io/badge/.NET-10-512bd4?style=flat-square" alt=".NET 10">
  <img src="https://img.shields.io/badge/engine-QEMU%2011.2-1f6feb?style=flat-square" alt="QEMU 11.2">
  <img src="https://img.shields.io/badge/status-v0.1%20prototype-d97706?style=flat-square" alt="Status: v0.1 prototype">
  <a href="https://github.com/CAPMAN-TG/SandVisor/actions/workflows/build.yml"><img src="https://github.com/CAPMAN-TG/SandVisor/actions/workflows/build.yml/badge.svg?branch=main" alt="Build status"></a>
</p>

**SandVisor** is a native Windows desktop for creating and running Linux virtual machines on [QEMU](https://www.qemu.org/) and the [Windows Hypervisor Platform](https://www.qemu.org/docs/master/system/whpx.html) (WHPX). It combines a focused WPF interface, a built-in console, offline checkpointing, live resource graphs, and a reproducible test bench in one small codebase.

It was built after a source-level study of VirtualBox showed that its graphics-memory limit is not a single setting you can simply raise. SandVisor takes a different route: it pairs an independent manager with QEMU's QXL device to expose up to **4 GiB of verified, host-backed virtual graphics memory** to Linux guests.

> **Project status: early prototype (v0.1.0).** Linux guests are the only ones demonstrated. There is no GPU passthrough, Vulkan/Direct3D support, saved RAM state, shared-folder integration or Windows guest support yet. Use disposable guests and keep independent backups.

## Highlights

- **SandManager catalog** — browse tested and unconfirmed Linux editions, choose a desktop environment, and download supported ISOs from publisher sources. The Downloads view shows progress and offers pause, stop, resume, retry and ISO reuse. A verified Debian XFCE download has been exercised; the complete catalog-to-VM boot flow still needs validation. Some editions are listed without a direct download source.
- **Machine library and presets** — create VMs with a guided dialog: 1 CPU up to `min(64, logical processors)`, 256 MiB–128 GiB RAM in 64 MiB steps, dynamic disks from 1 GiB to 2048 GiB, BIOS or UEFI, and hardware presets. Settings are validated before anything starts.
- **Power and lifecycle** — start, pause, resume, ACPI shutdown, reset and forced power off through QMP. A Windows job object ensures an unexpected manager exit cannot leave an orphaned VM process behind.
- **Live console** — keyboard and pointer input, fullscreen (`F11`), fit-to-window, guest resize requests, clipboard-free isolation, and framebuffer capture. The RFB stream is exposed only on an exclusive ephemeral loopback socket and checked against the QEMU process ID.
- **Storage and recovery** — standalone qcow2 disks, read-only ISO boot, and **offline snapshots** that copy allocated data into a new verified image. Restoring preserves the previous disk as a new checkpoint. Deleted machines move to **Recently deleted** for recovery.
- **Graphics options** — VirtIO 2D with real guest-driven resizing, Standard VGA, and QXL at 128 MiB, 256 MiB, 512 MiB, 1 GiB, 2 GiB or 4 GiB. An experimental *QXL + VirGL* mode adds a separate render node for guest OpenGL.
- **Monitoring that distinguishes memory sources** — host CPU, resident memory, private bytes and disk throughput are sampled live and retained for the latest session. Guest `MemAvailable` and host process working set are reported separately, because on this laptop they differ by hundreds of megabytes.
- **Evidence-first testing** — the Windows UI test, lifecycle test, graphics probes, stock Alpine installer test and paired VirtualBox comparison all write raw logs, screenshots and machine-readable results under [`evidence/`](evidence/).

See [SandManager documentation](docs/sandmanager.md) for supported catalog sources, download controls, validation and current limitations.

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/assets/screenshot-console.png" alt="SandVisor console tab running Alpine Linux"><br><b>Live console</b> — interactive Linux shell with fullscreen, fit-to-window, resize and capture controls.</td>
    <td width="50%"><img src="docs/assets/screenshot-snapshots.png" alt="SandVisor snapshots tab"><br><b>Offline snapshots</b> — verified disk copies with preserved checkpoints and one-click restore.</td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/assets/screenshot-new-machine.png" alt="SandVisor new machine dialog"><br><b>New machine</b> — presets, storage, firmware, accelerator and graphics controls with live memory-headroom feedback.</td>
    <td width="50%"><img src="docs/assets/screenshot-alpine-desktop.png" alt="XFCE desktop in the provisioned Alpine Linux VM"><br><b>Alpine desktop</b> — XFCE running as the <code>Owner</code> account with verified sudo access.</td>
  </tr>
</table>

## SandVisor vs VirtualBox

SandVisor is an independent QEMU-based manager, not a VirtualBox fork. To compare them fairly, the same Alpine Linux workload was run on both engines on the same 16 GB Core Ultra 5 125U laptop: **4 alternating runs per engine**, one vCPU, 384 MiB guest RAM, 128 MiB graphics, BIOS, a 1 GiB dynamic disk, no network, 60 seconds of stress and a verified display frame.

![SandVisor vs VirtualBox benchmark summary](docs/assets/benchmark-summary.png)

| Measurement | SandVisor / QEMU | VirtualBox 7.2.24 | Edge |
|---|---:|---:|---|
| Process launch to Linux ready (s) | **7.80** (6.34–8.69) | 21.85 (21.21–22.01) | SandVisor — 2.80× faster |
| Guest memory used at ready (MiB) | **89.1** (88.9–89.2) | 111.1 (110.2–111.2) | SandVisor |
| Engine working set under load (MiB) | 301.6 (298.2–301.8) | **275.3** (270.1–275.3) | VirtualBox — 8.7% lower |
| Engine private bytes under load (MiB) | 864.5 (863.8–865.7) | **448.1** (448.0–448.1) | VirtualBox — 1.93× lower |
| Approx. host CPU time per 100 stress rounds (ms) | **715.8** (679.2–736.2) | 1,247.3 (1,220.7–1,253.3) | SandVisor — 1.74× less |
| 16 MiB fill + verify (rounds/s) | **132.4** (117.3–139.6) | 76.4 (75.9–78.8) | SandVisor — 1.73× more |
| Framebuffer fill + submit (MPix/s) | 111.9 (97.8–187.0) | **183.1** (177.1–191.7) | VirtualBox — 1.64× faster |
| 64 MiB write + sync (MiB/s) | 141.8 (136.7–201.4) | **166.1** (153.9–244.3) | VirtualBox |
| 64 MiB read + verify (MiB/s) | **375.9** (346.5–435.1) | 209.6 (196.4–214.2) | SandVisor — 1.79× faster |

**What the numbers say:** SandVisor booted to a ready Linux userspace almost three times sooner, kept guest memory use lower, and led in the guest memory and storage-read tests. VirtualBox used less host process memory and was faster at framebuffer submission and 64 MiB writes. Engine CPU share under sustained load was effectively tied (6.72% vs 6.83% of 14 logical CPUs). Both engines produced the exact expected image in every run: zero differing RGB channel values.

**What the numbers do not say:** these are two complete stacks with different virtual hardware (QXL vs VMSVGA, qcow2 vs VDI, Q35 vs PIIX3). They are process-level counters from one laptop, not total system cost, and this is not a 3D, gaming or long-term stability benchmark. Interpret the results as a description of this workload, not a universal ranking.

### Feature comparison

| Capability | SandVisor (v0.1.0) | VirtualBox 7.2.24 |
|---|---|---|
| Host platforms | Windows 11 x64 | Windows, Linux, macOS |
| Guest systems demonstrated | Linux (Alpine) | Linux, Windows, BSD and more |
| Virtual graphics memory | QXL tiers from 128 MiB to 4 GiB, verified with the Linux `qxl` driver; host RAM backed, not GPU VRAM | Public VRAM setting capped at 0–256 MiB in the studied release, with separate internal limits |
| 3D acceleration | Experimental OpenGL 2.1 via a separate VirGL render node. No Vulkan, Direct3D or GPU passthrough | VMSVGA 3D for qualifying guests |
| Snapshots | Offline disk, firmware and hardware snapshots; standalone verified copies; previous disk preserved on restore | Online/offline snapshots, differencing disks, saved RAM state |
| Networking | Offline by default; optional QEMU user-mode NAT | NAT, bridged, host-only, internal, port forwarding |
| USB, clipboard, folders | Emulated USB tablet only | USB passthrough, shared folders, shared clipboard, Guest Additions |
| Distribution | Source repository; QEMU binaries, Linux images and VM disks are not bundled | Signed installers and packages |

For the full results table, methodology, stack configuration, feature matrix and "when to choose which" guidance, see **[docs/comparison.md](docs/comparison.md)**.

## Quick start (build from source)

This repository contains source code, build scripts and compact verification evidence. It intentionally does **not** ship QEMU binaries, Linux images, VM disks or built executables. The build scripts download and checksum the upstream components into git-ignored folders.

**Prerequisites:** Windows 11 x64 with WHPX enabled, [.NET 10 SDK](https://dotnet.microsoft.com/download) with Windows Desktop support, Python 3.11+, `curl.exe`, [7-Zip](https://www.7-zip.org/) in its default Program Files location, and a few gigabytes of free disk space (plus room for VM disks).

From a fresh clone in PowerShell:

```powershell
python -m pip install --target .work\py --only-binary=:all: -r tools\requirements.txt
python tools\get_qemu.py
python tools\stage_engine.py
python tools\get_zig.py
python tools\build_guest.py
python tools\build_guest.py --integrated
.\tools\build.ps1 -Tests
.\app\sv.exe lab
.\app\SandVisor.exe
```

`sv.exe lab` creates the offline **Alpine Linux** lab VM (1 vCPU, 384 MiB RAM, 4 GiB dynamic disk, VirtIO 2D). Select it in SandVisor and press **Start**. It opens directly to a root shell; type `exit` to shut it down cleanly. The lab is a command-line environment with no graphical desktop.

To run a graphical Alpine desktop, follow [docs/desktop-setup.md](docs/desktop-setup.md): prepare the **Alpine Desktop Setup** VM, install Alpine to its own disk, add a `wheel` user with sudo and install XFCE. The recorded reference workspace boots that image to LightDM and logs in as `Owner`. Since the published repo does not include the prebuilt VM disk, a fresh clone starts from the installer ISO.

> Keep `app/`, `runtime/`, `media/` and `machines/` beside `SandVisor.root` when running locally. The app itself does not require VirtualBox; VirtualBox is only used by the optional comparison tools.

## How it works

```text
Windows 11
  SandVisor.exe (WPF)          sv.exe (QA + provisioning CLI)
              \                  /
               SandVisor.Core (settings, library, QMP, RFB, history)
                 |        |             |
        QMP over stdio   qemu-img   RFB 3.8 over reverse loopback
                 |                      |
        qemu-system-x86_64 (WHPX, q35, QXL, SATA, ISO)
                 |
        Alpine Linux guest (DRM, lab init, test utilities)
```

- **`src/Core`** validates machine settings, manages the on-disk library and leases, launches QEMU with a minimal explicit device list, speaks QMP asynchronously, implements the RFB client, and samples host metrics.
- **`src/Desktop`** is the WPF application: library sidebar, overview, console, snapshots, activity log, and machine dialog.
- **`src/Cli`** (`sv.exe`) provides provisioning and the test harness: `check`, `lab`, `prepare-desktop`, `snapshot`, `trial`, `view-test`, `gpu-test`, `installer-test`.
- **`tools/`** fetches and verifies upstream components, builds the guest images, runs the paired VirtualBox series, renders reports and README assets.
- **`guest/`** contains the lab init scripts and C test utilities used inside disposable Alpine guests.

Read [docs/architecture.md](docs/architecture.md) for the design decisions, storage model and isolation boundaries.

## Verification at a glance

| Area | What was verified | Evidence |
|---|---|---|
| Lifecycle and storage | Three-boot disk restore test; pause, resume, removal and recovery | [lifecycle run](evidence/lifecycle-20261229-165843/check.txt) |
| Windows app | Live VM boot, console frames matched an independent QEMU capture (0 differing RGB pixels), fullscreen, pause/resume, clean shutdown, snapshots, stored metrics | [results.txt](evidence/windows-20261230-030820/results.txt) |
| QXL graphics memory | Every tier from 128 MiB to 4 GiB: full byte write/readback in the guest, plus the Linux `qxl` driver filling the surface pool with sampled verification and zero mismatches | [graphics.md](docs/graphics.md) · [graphics-verified.json](evidence/graphics-verified.json) |
| OpenGL path | VirGL through ANGLE on the Intel adapter exposed OpenGL 2.1; a guest triangle matched all 4,032 checked pixels and was presented on the QXL console | [check.txt](evidence/screen-Virgl-20261230-025734/check.txt) |
| Stock installer | Official Alpine Extended ISO verified by SHA-256; standard `setup-disk` completed and the disk booted without optical media (BIOS) | [results.txt](evidence/installer-Bios-20261230-031810/results.txt) |
| VirtualBox comparison | 8 valid alternating runs, every captured frame matched bit-for-bit; medians and ranges in the [comparison report](docs/balanced-60.md) | [series-balanced-60.json](evidence/series-balanced-60.json) |

## Limitations and roadmap

**Known limitations**

- Windows 11 x64 only; Linux guests only; no Windows guest support or Guest Additions equivalent.
- Snapshots are offline only; there is no saved RAM state and no live snapshot.
- No USB passthrough, shared folders, clipboard sharing, GPU passthrough, Vulkan or Direct3D.
- Large QXL tiers are host-RAM backed and are charged as Windows private commit; 4 GiB is only appropriate on a host with memory to spare. See [Memory budget](docs/graphics.md#memory-budget).
- The QXL lab console stayed at 1024 × 768 after an 800 × 600 resize request; window scaling and fullscreen work, and VirtIO 2D resizes were verified. The Linux console driver did not follow the request.
- The stock installer test covers BIOS; UEFI boot and a 256 MiB UEFI QXL BAR probe passed, but a complete UEFI OS install is not in the recorded evidence set.
- Killing the app or Windows interrupts a running guest (equivalent to power loss). Always shut the guest down first.
- The benchmark is a small, single-laptop sample. It is not a general performance claim.

**Possible next steps**

- Broader distro and UEFI installation coverage, and automated guest login checks.
- Display-mode negotiation for text consoles and better resize behavior.
- Packaging and license review for downloadable binary releases.
- Optional host integrations (clipboard, shared folders) designed with the same isolation boundaries.

## Documentation

| Document | Contents |
|---|---|
| [SandVisor vs VirtualBox](docs/comparison.md) | Measured comparison, methodology, feature matrix, when to choose which |
| [Benchmark report](docs/balanced-60.md) · [chart](docs/balanced-60.html) | Full results with ranges, definitions and per-trial trace links |
| [Graphics memory](docs/graphics.md) | QXL tiers, VirGL/OpenGL experiment, what was and was not proven |
| [Architecture](docs/architecture.md) | Design decisions, QMP/RFB flow, storage, recovery and security boundaries |
| [Build and licenses](docs/build-and-licenses.md) | Rebuild steps, provenance, upstream components and redistribution notes |
| [Alpine desktop setup](docs/desktop-setup.md) | XFCE desktop, `Owner` account, sudo configuration |
| [VirtualBox research](research/01-virtualbox.md) | Source-level study of VirtualBox 7.2.24 with REA inspection results |
| [Changelog](CHANGELOG.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md) | Release notes, development workflow, vulnerability reporting |

## License

SandVisor's own source code and documentation are released under the [MIT License](LICENSE). QEMU, SeaBIOS/EDK II, Alpine Linux, Mesa and other upstream components remain under their respective licenses and are downloaded separately by the build scripts; none are bundled in this repository. See [docs/build-and-licenses.md](docs/build-and-licenses.md) before redistributing a binary bundle or derived image.
