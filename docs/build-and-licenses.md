# Build, provenance and packaging

## Windows release packaging

`tools/package.ps1` builds self-contained Windows x64 setup and portable launchers under `out/release`, plus SHA-256 checksums. It needs the .NET 10 SDK and a local 7-Zip installation. Run it with a fresh `.work/packaging` directory. Both launchers embed SandVisor and 7-Zip with its license notice; they download the pinned QEMU package directly from its publisher, verify its SHA-512, and extract it without running the QEMU installer. The EDK II variable-store template is fetched separately and checked against its pinned SHA-256. The launchers do not install drivers.

`SandVisor-Portable.exe` creates a new `SandVisor` folder alongside the launcher by default; `SandVisor-Setup.exe` defaults to a folder in the current user's local app data and adds a Start menu shortcut. Both allow the parent folder to be changed and refuse to overwrite an existing SandVisor folder. VM files and downloads live inside that folder. To remove an installation, preserve any VMs and ISO files you want, then delete that folder and its Start menu shortcut if present. The executables are unsigned and require network access for the initial engine download.

The repository is source-first: it contains the project, build scripts, documentation and compact evidence. It intentionally excludes VM state, operating system images, compiler downloads, Oracle software and QEMU binaries. After building, the local installation runs from `app/SandVisor.exe`; keep the application, `runtime`, `media`, `machines` and `SandVisor.root` together.

SandVisor's own source code and documentation are released under the [MIT License](../LICENSE). Upstream components remain under their own terms, as summarized below.

## Rebuild in a new folder

Use Windows x64, a .NET 10 SDK with Windows Desktop targeting support, Python 3.11 or later, curl.exe and 7-Zip in its normal Program Files location. This build used SDK 10.0.405, a .NET 10 Windows Desktop runtime, Python 3.15 and Zig 0.15.2. Running the framework-dependent application needs the .NET 10 Windows Desktop runtime. SandVisor itself has no NuGet package dependencies. The optional QA tools are installed under the build directory.

Run these PowerShell commands in a fresh copy of the source tree on a trusted local drive. They do not require elevation. Downloads go under `.work`. Keep a few gigabytes free for archives, extraction and temporary files, plus space for machine data.

```powershell
python -m pip install --target .work\py --only-binary=:all: -r tools\requirements.txt
python tools\get_qemu.py
python tools\stage_engine.py
python tools\get_zig.py
python tools\build_guest.py
python tools\build_guest.py --integrated
.\tools\build.ps1 -Tests
```

If your SDK is outside PATH, supply its full path with `-DotNet 'C:\path\to\dotnet.exe'`. A framework-dependent publish places the GUI and CLI in `app`. If desired, `-Portable` requests a self-contained .NET win-x64 build in `out/self-contained` and can require runtime pack downloads. Either build still uses the separate QEMU files and project marker. Avoid overwriting a running engine or a currently mounted ISO.

The two ordinary images share a pinned kernel and base distribution. `SandVisor-Linux.iso` is the frozen comparison workload. `SandVisor-Integrated.iso` adds stock in-guest USB modules and a separate driver occupancy test. New lab disks prefer the integrated image. The generated ISO metadata includes build dates, so an independent build need not have the same digest. Use the same physical ISO for both sides of a comparison. The variable store template is copied once per UEFI volume and is never shared for writes.

### Optional OpenGL test

```powershell
python tools\get_mesa.py
python tools\build_guest.py --graphics
.\app\sv.exe gpu-test Virgl
```

This downloads Alpine packages for one offline optical diagnostic. It does not change the host GPU stack. The builder reads the Alpine release's trusted key files from the previously verified minirootfs, verifies the signed APKINDEX and package signatures with the cryptography library, checks the signed data hashes, and records the package names and SHA-256 values in `.work/mesa/packages.json`. Repository maintenance can update the package versions. Use [the recorded package inventory](../evidence/mesa-packages.json) to identify the actual tested components. The desktop, QXL tests and guest OS installation do not require this optional media.

### Verification commands

```powershell
.\src\Tests\bin\Release\net10.0-windows\SandVisor.Tests.exe
.\app\sv.exe check
.\app\sv.exe view-test Virtio2D
.\app\sv.exe trial probe 128 3 Bios
.\app\sv.exe trial surfaces 256 3 Bios
python tools\series.py --seconds 60 --order VSSVSVVS --name my-paired-run
python tools\report.py --series my-paired-run --logical ([Environment]::ProcessorCount)
```

Use a new name for each series. The comparison needs an existing functional Oracle VirtualBox installation and an idle VBoxSVC. The main app has no VirtualBox dependency. The QA CLI uses `.work/qa` and each comparison uses a dedicated `.work/SV-reference-…` folder. Run tests sequentially on a host with sufficient free RAM and commit. The high-memory tests are optional and can consume several gigabytes of real host memory. A probe is a hardware test inside a newly created, offline VM. Do not attach the scratch media to other machines.

`tools/inspect_vbox.py` restarts the static evidence collection only if explicitly run. It expects the local REA CLI and installed Oracle programs. Its installation path is configurable in that script. Reproduction of the app itself does not use REA or the Oracle archives.

## Upstream components and redistribution

| Component | Provenance and local boundary |
|---|---|
| QEMU | [Project downloads](https://www.qemu.org/download/) link to the Windows builds. This lab uses the [2026-12-18 build](https://qemu.weilnetz.de/w64/qemu-w64-setup-20261218.exe), validated with the SHA-512 in [get_qemu.py](../tools/get_qemu.py), extracted with 7-Zip without executing its installer. [QEMU's license notice](https://www.qemu.org/docs/master/about/license.html) identifies GPLv2 with component-specific terms. Retain COPYING, COPYING.LIB and third-party notices. The engine runs as a separate executable accessed through documented arguments and QMP. |
| Firmware | SeaBIOS and EDK II code come from the QEMU distribution. The separate [blank EDK II variable store](https://github.com/qemu/qemu/blob/v10.2.0/pc-bios/edk2-i386-vars.fd.bz2) is verified after decompression by [stage_engine.py](../tools/stage_engine.py). See the [QEMU firmware inventory](https://github.com/qemu/qemu/tree/master/pc-bios) for individual component terms. |
| Alpine Linux | The [official x86-64 release directory](https://dl-cdn.alpinelinux.org/alpine/v3.25/releases/x86_64/) supplies the virt ISO and minirootfs. [build_guest.py](../tools/build_guest.py) pins SHA-256 values for both. Linux, BusyBox, syslinux, GRUB, e2fsprogs, Mesa, musl and other components retain their own licenses. [Alpine package sources](https://gitlab.alpinelinux.org/alpine/aports) and [Linux sources](https://www.kernel.org/) are upstream references. |
| Oracle VirtualBox | [The release](https://download.virtualbox.org/virtualbox/7.2.24/) was used for read-only study and a separate measured comparison. The application contains no Oracle binaries, headers, Extension Pack, Guest Additions or copied VirtualBox device implementation. See [research notes](../research/01-virtualbox.md). |
| Development tools | The [Zig download](https://ziglang.org/download/0.15.2/zig-x86_64-windows-0.15.2.zip) is verified by [get_zig.py](../tools/get_zig.py). The Python tools have a [requirements file](../tools/requirements.txt). They and the compilers are build-time dependencies. |

The build puts QEMU, firmware and guest images under git-ignored folders; none of those binaries are published in this repository. **Before distributing a binary bundle or derived Linux ISO** (including attaching one to a GitHub release), inventory every included component and satisfy its license, including any matching complete corresponding source, build material and notice obligations. Links to upstream projects alone do not fulfill those requirements. The MIT license covers SandVisor's own code and does not relicense QEMU, SeaBIOS/EDK II, Alpine Linux, Mesa or any other upstream component.
