# Changelog

All notable changes to SandVisor are recorded here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and this project adheres to [Semantic Versioning](https://semver.org/) for its own code.

## [0.1.0] — 2026-12-30

First public source snapshot. Early prototype; expect rough edges and breaking changes.

### Added

- **Desktop application (WPF, .NET 10)**: machine library, hardware presets, new-machine dialog, overview dashboard, console, snapshots and activity views.
- **Virtual machine lifecycle**: create, start, pause, resume, ACPI shutdown, reset and forced power off through QMP; a Windows job object prevents orphaned QEMU processes.
- **Virtual hardware**: 1 CPU up to the host logical processor count (max 64), 256 MiB–128 GiB RAM in 64 MiB steps, 1–2048 GiB dynamic qcow2 disks, local ISO boot, BIOS or UEFI firmware, and optional QEMU user-mode NAT.
- **Graphics**: VirtIO 2D with guest resizing, Standard VGA, QXL with 128 MiB–4 GiB host-backed surface memory, and an experimental QXL + VirGL OpenGL render node.
- **Console**: built-in RFB 3.8 viewer over an exclusive loopback socket, keyboard and pointer input, fullscreen (`F11`), fit-to-window, resize request, screenshot capture.
- **Storage and recovery**: offline snapshots as verified standalone images, checkpoint-preserving restore, Recently deleted recovery.
- **Monitoring**: live CPU, resident memory, private bytes and disk throughput, plus retained samples from the latest session and serial/engine log tails.
- **CLI (`sv.exe`)**: provisioning and QA commands for lab creation, desktop preparation, snapshots, lifecycle checks, graphics memory probes, display tests, installer tests and benchmark trials.
- **Guest lab**: reproducible Alpine Linux images with an init script, test utility, QXL surface occupancy test, OpenGL probe and Vulkan probe.
- **Benchmark harness**: balanced alternating SandVisor/QEMU and VirtualBox series, report generator and raw evidence capture.
- **Documentation and evidence**: architecture notes, graphics verification, VirtualBox research, build and license notes, paired benchmark report and screenshots under `docs/`, `research/` and `evidence/`.

### Verified in the reference workspace

- Alpine Linux boots to root shell and to an XFCE desktop (`Owner` account with sudo).
- Lifecycle and three-boot snapshot restore test passed.
- Windows UI test passed against a live VM, including console pixel comparison with an independent QEMU capture.
- Full byte readback of 128 MiB, 256 MiB, 512 MiB, 1 GiB, 2 GiB and 4 GiB QXL BAR mappings; Linux driver filled the surface pool at every tier with zero mismatches.
- OpenGL 2.1 triangle rendered through VirGL/ANGLE and presented on the QXL console; Vulkan is unavailable on this host configuration.
- Stock Alpine Extended ISO install completed with `setup-disk` and booted from disk without the ISO (BIOS).
- Balanced comparison: 4 valid runs per engine; see [docs/balanced-60.md](docs/balanced-60.md).

### Known limitations

- Windows 11 x64 host only; Linux guests only.
- Offline snapshots only; no saved RAM state, live snapshots, USB passthrough, shared folders, clipboard sharing or guest agents.
- No Vulkan, Direct3D, GPU passthrough or physical GPU memory sharing.
- UEFI boot and a 256 MiB UEFI BAR probe passed, but a complete UEFI OS installation is not part of the recorded evidence.
- QEMU binaries, Linux images, VM disks and built executables are not part of this source repository.

[0.1.0]: https://github.com/CAPMAN-TG/SandVisor/releases/tag/v0.1.0
