# SandVisor architecture

The [VirtualBox investigation](../research/01-virtualbox.md) came first. It found separate management, device and guest-driver limits. Raising a field in the settings schema would leave multiple other constraints unresolved.

## Decision

Build an independent Windows VM manager and console using an unmodified, separately obtained [QEMU system emulator](https://www.qemu.org/download/) and [Windows Hypervisor Platform](https://www.qemu.org/docs/master/system/whpx.html). Keep Oracle software solely as a measured reference. SandVisor owns machine configuration, media preparation, lifecycle, monitoring, viewer, guest lab, hardware choices and evidence collection. QEMU implements the PC and virtual devices. The installed Microsoft hypervisor runs hardware-assisted guest code when WHPX is selected.

| Option | Advantages | Costs in this project |
|---|---|---|
| VirtualBox fork | Mature graphical frontend, devices, Guest Additions and snapshot chains | The public VRAM ceiling is only one constraint. A fork adds a build and signing chain, security servicing, compatibility testing, packaging and license obligations. |
| New monitor from scratch | Freedom to choose guest memory layout and implement the device ABI | A reliable x86 platform also needs interrupt controllers, timers, firmware integration, storage, input, networking, display drivers and extensive correctness testing. |
| Independent manager using QEMU | Existing Windows acceleration, a 64-bit graphics aperture, machine-readable controls and mature Linux device drivers | Depends on matching runtime and firmware files. The Windows backend and 2D viewer constrain graphics performance. Disk copies cost space and time. |

## The live system

```text
Windows 11 / current user
  SandVisor.exe (C#, WPF)         sv.exe (tests and provisioning)
            |                                |
            +-------- SandVisor.Core ---------+
                        |    |          |
           private QMP  |    |          +-- qemu-img  →  offline clones and checks
               stdio    |    +-- RFB 3.8 over one reverse loopback connection
                        |                 |
                qemu-system-x86_64.exe ---+
                  |     |       |         |
                 WHPX   q35    QXL      virtual SATA
                  |     |       |         +-- read-only ISO
           Hyper-V      |       |         +-- standalone qcow2 disk
                        |   Linux DRM
                      BIOS / UEFI  →  guest kernel and userspace
```

### Execution and resource limits

[Settings](../src/Core/Machines.cs) validates CPU, memory, display, firmware, networking, disk capacity and ISO path. Windows memory and hypervisor capability checks are read-only. At launch the VM needs commit headroom for guest RAM, graphics, device overhead and a host reserve. A second check considers currently available physical RAM. The checks reduce the risk of a bad launch. They are estimates and do not reserve host resources. The manager never turns on Windows features. If WHPX is unavailable, the user can explicitly select TCG, a software CPU emulator.

[Session](../src/Core/Session.cs) passes a list of arguments directly to a specific executable with default devices off. The virtual CPU topology is one socket with one thread per virtual core. WHPX relies on Windows scheduling, without affinity changes, elevated process priority or disabling domain protections. Virtual processors are scheduled work, not dedicated host cores. Guest memory address translation, QEMU buffers, hypervisor resources and Windows commit are separate. A 384 MiB VM can consume considerably more host commit.

A process has one [QMP](https://www.qemu.org/docs/master/interop/qmp-spec.html) stream. An asynchronous reader resolves commands by ID while stderr is drained independently. The UI waits for the handshake. It can query status, pause and resume execution, send ACPI shutdown, reset and explicitly force power off. Pause retains all VM memory. ACPI must be handled by the guest. Only forced shutdown or reset can intentionally interrupt an active guest. The manager refuses a normal close while a VM is running. A private [Windows job object](../src/Core/ProcessLifetime.cs) tracks the newly launched engine. Unexpected manager exit closes its last handle and terminates the engine. This protects against orphaned workers but is equivalent to abrupt guest power loss. Always request guest shutdown first.

### Storage and recovery

[Library](../src/Core/Library.cs) discovers the installation from `SandVisor.root`. Machine names are labels. Only GUIDs identify machine directories and volume sets. Each registration needs a matching ownership marker, manifest and private volume. An exclusive lease prevents a second cooperating process from starting or editing the same machine. Revisions detect a stale settings dialog. The app rejects linked storage paths, external qcow2 backing files, unsupported capacities and header mismatches. Use a trusted local folder. These checks do not protect against a malicious user who can replace the program or its files.

* The machine has a dynamic qcow2 v3 system disk on emulated SATA. A local ISO is a separate read-only device. A UEFI guest gets its own 528 KiB EDK II variable store and shared read-only firmware code. Guest firmware selection has no effect on host Secure Boot.
* An offline snapshot copies the current allocated data into a new standalone image with qemu-img, checks the copy and retains the former volume under a checkpoint. The manifest is written to a new file, flushed and replaced on the same filesystem. This makes the selected disk explicit at each commit.
* Restore clones the selected volume, reuses its virtual hardware settings, and preserves the old active disk. Only the ISO path is stored. Keep the original ISO or eject it after restore. Growing a disk preserves a checkpoint. Partitions and filesystems are separate guest operations.
* Removing a machine moves it to `recycle`. Recovery moves it back. A failed initial image build is kept under `.work/incomplete`. Interrupted copies may leave unreferenced data. Nothing removes old checkpoints automatically. These local copies are not independent backups. There is no RAM save/resume format or live snapshot.
* SandVisor does not register, open or import existing VirtualBox disks. [Comparison jobs](../tools/vbox_trial.py) use distinct temporary profiles, generated machine IDs, disposable VDIs and a network-disabled VM. Setup verifies the private registration before issuing new machine commands. No host hardware or shared folders are attached.

### Console and monitoring

[RemoteDisplay](../src/Core/RemoteDisplay.cs) briefly listens on an exclusive ephemeral IPv4 loopback endpoint. QEMU initiates the connection. The client checks both addresses, both ports and the owning PID, then closes the listener. Its RFB mode has no network authentication and must stay local. The viewer requests incremental raw BGRX rectangles and caps framebuffer dimensions. A WPF bitmap updates on changes. Console, overview and hidden panels use different repaint schedules. There is no browser, web service, shared host clipboard or open remote desktop server.

[Viewer](../src/Desktop/Viewer.cs) translates common US key symbols and pointer coordinates. F11 controls fullscreen. Right Ctrl releases guest keyboard focus. Keys and buttons are released on focus loss. The viewer can request a size via RFB ExtendedDesktopSize. Drivers and guest software decide whether to apply it. Fit-to-window only rescales the image. The displayed resolution always comes from received frame dimensions. The camera saves a local preview in the active disk folder. Users should treat captures and guest serial logs as potentially sensitive.

[History](../src/Core/History.cs) keeps up to 120 recent samples for the latest session, labeled separately from live data. CPU is the share of all host logical processors charged to QEMU. Working set, private bytes and system disk counters are sampled using Windows process data and QMP. Total VM overhead can include other processes and kernel resources. Serial and engine views read the tail of the latest log. Repeated sessions accumulate files and serial output can grow.

### Boot and integration

[The lab builder](../tools/build_guest.py) uses verified Alpine Linux media, an unmodified distribution kernel and its matching modules. The startup archive contains [an init script](../guest/init), a small [Linux test utility](../guest/svlab.c) and an Alpine minirootfs. The lab boots from a private hybrid image with a BIOS boot record and a third partition starting at 64 MiB. A GUID supplied through fw_cfg must match the new partition marker before the guest formats ext4. The system then switches root. Subsequent boots mount the existing root. A [local shell](../guest/lab-init) and ACPI handler support clean exit. The ISO alone offers a separate RAM-only shell.

For normal installation choose a custom Linux ISO, a new disk and BIOS or UEFI. The installer owns its own partitions. SandVisor leaves the host boot chain, kernel, existing virtual machines and network adapters alone. Optional QEMU user-mode NAT adds an e1000e virtual adapter. It allows outbound connections and can reach local services. Keep it disabled for isolated testing. The virtual USB tablet uses a guest xHCI controller without USB passthrough. There are no host kernel additions. Windows guests are a later goal.

### Source map

| Area | Entry point |
|---|---|
| Desktop library, hardware and power | [MainWindow](../src/Desktop/MainWindow.xaml.cs), [MachineDialog](../src/Desktop/MachineDialog.xaml.cs) |
| Display and input | [Viewer](../src/Desktop/Viewer.cs), [RFB reader](../src/Core/RemoteDisplay.cs) |
| Devices and monitor | [Session](../src/Core/Session.cs), [QEMU invocation reference](https://www.qemu.org/docs/master/system/qemu-manpage.html) |
| Disks and settings | [Library](../src/Core/Library.cs), [QEMU disk images](https://www.qemu.org/docs/master/system/images.html) |
| Validation | [CLI](../src/Cli/Program.cs), [benchmarks](../src/Cli/Bench.cs), [Windows tests](../src/Tests/Program.cs), [series](../tools/series.py) |
