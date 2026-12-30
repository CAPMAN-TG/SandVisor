# SandVisor vs VirtualBox

SandVisor is **not** a VirtualBox fork or a re-skin. It is an independent Windows VM manager built on QEMU and Windows Hypervisor Platform (WHPX). Oracle VirtualBox was studied at source level and kept as a stock, unmodified reference for this comparison.

The numbers below come from one controlled workload run on the same laptop, with the same Alpine Linux image, on both engines. This page collects the measured results, the feature differences that matter in day-to-day use, and the limits of what the tests can claim.

- [Benchmark summary chart](assets/benchmark-summary.png)
- [Full benchmark report and definitions](balanced-60.md)
- [Raw series](../evidence/series-balanced-60.json) · [CSV by run](../evidence/balanced-60.csv) · [Interactive chart](balanced-60.html)

![SandVisor and VirtualBox benchmark summary](assets/benchmark-summary.png)

## Results at a glance

| | SandVisor / QEMU | VirtualBox 7.2.24 |
|---|---|---|
| Boot to Linux ready | **7.80 s** median | 21.85 s median |
| Host process memory under load | 301.6 MiB resident · 864.5 MiB private | **275.3 MiB** resident · **448.1 MiB** private |
| Guest memory used at ready | **89.1 MiB** | 111.1 MiB |
| 16 MiB fill + verify | **132.4 rounds/s** | 76.4 rounds/s |
| 64 MiB read + verify | **375.9 MiB/s** | 209.6 MiB/s |
| 2D framebuffer fill + submit | 111.9 MPix/s | **183.1 MPix/s** |

**Reading the trade-off.** In this workload SandVisor reached a usable Linux userspace almost three times sooner and moved more guest-side memory and storage data per second. VirtualBox used less host process memory and submitted 2D frames faster. Neither engine won every row, and the right choice depends on what you optimize for.

## Measured results

Medians are shown in bold with the observed minimum–maximum in brackets. There were **4 valid runs per engine**, alternated in the order `VSSVSVVS` (S = SandVisor, V = VirtualBox). Ranges describe this run set only; they are not confidence intervals.

| Measurement | SandVisor / QEMU | VirtualBox 7.2.24 | Edge |
|---|---:|---:|---|
| Process launch to Linux ready (s) | **7.80** (6.34–8.69) | 21.85 (21.21–22.01) | SandVisor, 2.80× faster |
| Guest monotonic time at ready (s) | **2.32** (1.67–2.87) | 4.14 (3.90–4.77) | SandVisor |
| Guest non-available at ready (MiB) | **89.1** (88.9–89.2) | 111.1 (110.2–111.2) | SandVisor, ~20% less guest memory |
| Guest non-available under load (MiB) | **104.2** (103.9–105.5) | 127.0 (126.8–127.2) | SandVisor |
| Video BAR span (MiB) | **128** | **128** | Same reported aperture |
| Engine working set under load (MiB) | 301.6 (298.2–301.8) | **275.3** (270.1–275.3) | VirtualBox, 8.7% lower |
| Engine private bytes under load (MiB) | 864.5 (863.8–865.7) | **448.1** (448.0–448.1) | VirtualBox, 1.93× lower |
| Peak sampled engine working set (MiB) | 303.4 (301.3–304.9) | **278.8** (272.2–278.8) | VirtualBox |
| Engine CPU share under load (% of 14 logical CPUs) | 6.72 (6.17–6.88) | 6.83 (6.77–6.88) | Tied within overlap |
| Approx. host CPU time per 100 rounds (ms) | **715.8** (679.2–736.2) | 1,247.3 (1,220.7–1,253.3) | SandVisor, 1.74× less |
| 16 MiB fill + verify (rounds/s) | **132.4** (117.3–139.6) | 76.4 (75.9–78.8) | SandVisor, 1.73× more |
| Framebuffer fill + submit (MPix/s) | 111.9 (97.8–187.0) | **183.1** (177.1–191.7) | VirtualBox, 1.64× faster |
| 64 MiB write + sync (MiB/s) | 141.8 (136.7–201.4) | **166.1** (153.9–244.3) | VirtualBox, 1.17× faster |
| 64 MiB read + verify (MiB/s) | **375.9** (346.5–435.1) | 209.6 (196.4–214.2) | SandVisor, 1.79× faster |
| Guest stress duration (s) | **60.01** | **60.02** (60.01–60.03) | Nominal 60 s workload |
| Data mismatches / differing frame pixels | **0** | **0** | Both produced the expected image |

The full table also includes per-trial links to serial logs and raw host samples in [balanced-60.md](balanced-60.md).

### What each engine ran

| | SandVisor | VirtualBox |
|---|---|---|
| Version | QEMU 11.2.0 | VirtualBox 7.2.24 r175303 |
| Execution | WHPX only | VBoxHeadless with NEM on the Microsoft hypervisor |
| Machine | Q35 | PIIX3 |
| Disk | qcow2 on emulated SATA | VDI on Intel AHCI |
| Graphics | QXL + Linux `qxl` driver (64 MiB primary region, 128 MiB surface pool) | VMSVGA + `vmwgfx`, 3D disabled |
| Console during test | GUI and remote display disconnected | Headless |
| Guest | Same Alpine x86-64 ISO, SHA-256 `c82c6ae5…c6d5b4`, kernel `7.3.9-0-virt` | Same |
| Resources | 1 vCPU, 384 MiB RAM, 128 MiB graphics, BIOS, 1 GiB dynamic disk, optical boot, no network | Same |
| Host | Windows 11, Intel Core Ultra 5 125U, 16 GB RAM, 14 logical processors | Same |

The chipset, disk format, display adapter, guest driver and host cache policy are **part of each stack**. These results describe each complete stack on this workload, not an isolated measurement of QEMU versus VirtualBox code.

### Definitions and limits

- **Launch time** starts immediately before creating the engine process and ends at the first serial `SV READY` marker after Linux driver initialization. It includes firmware, the optical loader and Linux boot. It excludes library setup, disk creation and desktop login. Serial polling is nominally 50 ms.
- **Guest memory** is `MemTotal − MemAvailable` inside Linux. Each BAR span is a PCI resource length from guest sysfs.
- **Host memory and CPU** sample the engine processes about twice per second. QEMU is one process. VirtualBox sums `VBoxHeadless` and its descendants. Shared pages can count more than once. Windows services, kernel, hypervisor, caches and the QA controllers are excluded. These are process counters, not total system cost. On this laptop a 384 MiB guest still consumed roughly 0.86 GiB of private commit under QEMU.
- **CPU cost per 100 rounds** divides the steady CPU rate by the full stress phase's guest rounds per second. It is an estimate, not a bare-metal measurement.
- **Frame test**: Linux writes 160 full 800 × 600 32-bit frames through DRM and submits each. Timing ends at submission. The final captured host frame matched all 1,440,000 RGB channel values of an independently generated pattern on both engines. It does not measure scanout, vsync, 3D or gaming.
- **Storage test**: 64 one-MiB direct guest writes with a final `fdatasync`, then a read that verifies every 32-bit word. Guest page cache is bypassed; host cache and controller effects can still influence the result. This is not a random-IOPS or SSD-capability estimate.
- **Stress test**: 480.1 guest seconds total, 49,771 rounds with zero reported mismatches. Short-duration validation only.
- **Uncontrolled variables**: host cache state, power management, background work and Windows scheduling. Available physical RAM at launch ranged from 1,259 to 1,830 MiB. Results are specific to this laptop and should not be generalized to other hardware or long-running workloads.

## Feature comparison

The benchmark covers one Linux workload. The table below compares what the two products offer more broadly. "SandVisor" entries are limited to what is implemented and tested in this repository; "VirtualBox" entries describe the stock 7.2.24 release.

| Capability | SandVisor (v0.1.0 prototype) | VirtualBox 7.2.24 |
|---|---|---|
| Nature | Independent WPF manager around QEMU 11.2 and WHPX | Mature cross-platform hypervisor with its own engine, GUI and CLI |
| Host platforms | Windows 11 x64 | Windows, Linux, macOS (Intel and Apple silicon variants) |
| Guest operating systems | Linux tested (Alpine lab, installed Alpine desktop, stock Alpine ISO). Windows guests not demonstrated | Broad: Linux, Windows, BSD and others |
| Virtual graphics memory | QXL host-backed surface pool in six tiers from 128 MiB to 4 GiB; full byte readback and Linux driver occupancy verified at every tier | Public per-VM VRAM setting limited to 0–256 MiB in the studied 7.2.24 release, with separate internal and device limits ([research](../research/01-virtualbox.md)) |
| Where graphics memory lives | Host RAM, accounted as process commit. Not dedicated GPU VRAM | Host RAM / device-managed memory; also not dedicated GPU VRAM |
| 3D acceleration | Experimental: OpenGL 2.1 through a separate VirtIO-GPU VirGL render node and ANGLE. No Vulkan, Direct3D or PCI passthrough | VMSVGA 3D for qualifying guests (OpenGL on Linux, Direct3D on Windows depending on drivers) |
| Snapshots | Offline disk, firmware and hardware snapshots. Each snapshot is a verified standalone disk copy; restoring preserves the previous disk as a checkpoint | Online and offline snapshots, differencing disks, saved RAM state |
| Saved runtime state | Not implemented | Save/restore VM state, live snapshots |
| Console | Built-in RFB viewer over an exclusive loopback socket: keyboard, mouse, fullscreen, fit-to-window, resize request, frame capture | Mature GUI with seamless mouse integration, shared clipboard and drag-and-drop via Guest Additions |
| Networking | Offline by default; optional QEMU user-mode NAT | NAT, bridged, host-only, internal, port forwarding |
| USB and host integration | Emulated USB tablet for pointer input only. No USB passthrough, shared folders, clipboard sharing or guest agents | USB device passthrough, shared folders, clipboard, Guest Additions |
| Storage | qcow2 dynamic disks on emulated SATA; local ISO files only | VDI/VMDK/VHD and others, multiple storage controllers, optical media |
| Management and automation | WPF desktop app plus `sv.exe` provisioning and QA CLI | `VBoxManage`, SDK bindings, VBoxShell and third-party tooling |
| Installer path | Stock Alpine Extended ISO install verified under BIOS (installed, then booted without the ISO). UEFI boot verified, but a full UEFI OS install is not in the recorded test set | Mature unattended and interactive installers for many guests |
| Distribution | Source repository. QEMU binaries, Linux images and VM disks are **not** bundled | Signed installers and packages for all supported hosts |
| License | MIT for this project; upstream components keep their own licenses | GPLv3 with component-specific terms |

## When to choose which

**SandVisor is a good fit when you want:**

- A lightweight, open-source Windows desktop for small Linux labs and disposable test machines.
- Fast cold boot to a Linux shell and large host-backed 2D surfaces for Linux graphics experiments (QXL pools up to 4 GiB, verified with the in-tree Linux driver).
- Fully readable source, raw benchmark evidence and a small codebase to learn from or extend.
- Built-in offline disk checkpoints with explicit disk copies and no background services.

**VirtualBox is a better fit when you need:**

- Windows, BSD or mixed guest fleets, or long-term production use.
- Live snapshots with saved RAM state, USB passthrough, shared folders, clipboard integration or Guest Additions.
- Cross-platform hosts, bonded networking modes, encryption and a large ecosystem of existing images and tooling.
- Commercial support, signed releases and a long track record.

**Use neither as your only copy of important data.** SandVisor is an early prototype; keep independent backups.

## Reproducing the comparison

Run these from a Windows x64 checkout with an installed, idle VirtualBox 7.2.24 and the built SandVisor lab images. Use sequential runs on an otherwise idle host.

```powershell
python tools\series.py --seconds 60 --order VSSVSVVS --name my-paired-run
python tools\report.py --series my-paired-run --logical ([Environment]::ProcessorCount)
```

The earlier `series-paired-60.json` had a pre-boot VirtualBox registration failure during back-to-back launches (VBoxSVC briefly kept the previous test profile open). That series was excluded in full. The harness now waits for the previous VBoxSVC instance to exit and checks the private profile before boot; the eight runs in `balanced-60` are the replacement series. See [build and licenses](build-and-licenses.md#verification-commands) for the full verification sequence.
