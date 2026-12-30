# VirtualBox on this host

29 December 2026 · Investigation before engine selection · Windows x64

The installed Oracle binaries identify themselves as **7.2.24 r175303**. I used the [official source archive](https://download.virtualbox.org/virtualbox/7.2.24/VirtualBox-7.2.24.tar.bz2) (SHA-256 `5edaf2571f419052470d2884ec38896867300b6314b2acf752591854c07c82d8`), the matching [manual](https://download.virtualbox.org/virtualbox/7.2.24/UserManual.pdf) and [SDK](https://download.virtualbox.org/virtualbox/7.2.24/VirtualBoxSDK-7.2.24-175303.zip). All three matched [Oracle's hashes](https://download.virtualbox.org/virtualbox/7.2.24/SHA256SUMS). Paths below start in `src/VBox` of this archive unless specified. Line numbers refer to the release, so the [upstream development tree](https://github.com/VirtualBox/virtualbox) may differ.

## What the installation tells us

[REA 7.2.0 results](../research/rea-imports.json) include file fingerprints, evidence IDs and imported symbol names for all five x64 PE files. [Repeat the read-only inspection](../tools/inspect_vbox.py) with `python tools/inspect_vbox.py`. All five static import reads reported complete coverage. No decompiler or attachment to a running process was needed.

| Local file | DLLs / imports | Selected evidence |
|---|---:|---|
| VBoxManage.exe | 17 / 419 | COM activation, VDCreateBase and VDOpen |
| VBoxC.dll | 16 / 656 | COM activation and marshaling, runtime synchronization |
| VBoxHeadless.dll | 12 / 170 | COM and event APIs, runtime loading |
| VBoxVMM.dll | 8 / 544 | SUPR3QueryVTCaps, SUPR3CallVMMR0Ex, RTLdrLoadEx |
| VBoxDD.dll | 23 / 777 | VDRead, VDWrite, network and device setup libraries |

Imports show available links. They cannot establish that a particular VM used one. The Windows native execution module resolves hypervisor functions at runtime. Their absence in the ordinary import table is expected. This is a native, predominantly C++ engine with assembly and C components. The SDK, command line, and GUI are different interfaces to its management layer. Neither the executable metadata nor a coding style establishes authorship by AI.

## Execution and memory

* The execution manager selects hardware virtualization, native host execution or instruction emulation according to CPU state and availability (VMM/VMMR3/EMR3.cpp 1292–1311). HM has Intel VMX and AMD SVM paths in VMM/VMMR0/target-x86. It can enter guest code and service exits such as intercepted I/O. A vCPU is scheduled on host threads. Assigning four vCPUs does not reserve four physical cores.
* With the Microsoft hypervisor active, NEM can use Windows Hypervisor Platform. See VMM/VMMR3/target-x86/NEMR3Native-win-x86.cpp 604–641, 1855, 5161 and 5352–5573 for loading, partition creation, guest execution, RAM and MMIO mappings. WHvGetCapability(HypervisorPresent) succeeded here and returned true. VBoxManage reported hardware virtualization and nested paging. WMI's direct firmware virtualization flag was false. Only a run log can settle the path actually used (manual §11.30).
* PGM registers physical ranges and manages the guest page view. GMM supplies and accounts for pages on applicable paths (VMM/VMMR3/PGMR3Phys.cpp 2074 and 4747–4761, GMMR3.cpp 104–130). With EPT or NPT, the guest maps virtual to guest physical addresses and hardware supplies the next translation to host memory (§5.10). RAM, display buffers, device memory, paging structures, caches and the frontend have different accounting. Guest MemAvailable, hypervisor process working set and host commit answer different questions.

## The three different graphics limits

1. **What users can configure.** The local `VBoxManage list systemproperties` reports 0–256 MB globally. Main/xml/VirtualBox-settings.xsd 786–791 sets 256. SchemaDefs.xsl 156–160 carries this into MaxGuestVRAM. Main/src-server/PlatformPropertiesImpl.cpp 924–975 clamps each controller to that value and GraphicsAdapterImpl.cpp 234–252 rejects out-of-range inputs. Minimums depend on controller and 3D. This is the binding public limit.
2. **What the device can map.** Main/src-client/ConsoleImplConfigCommon.cpp 5108–5130 converts MiB to bytes. The root header include/VBox/param.h 282 sets VGA_VRAM_MAX to 1 GiB and also defines a 128 MiB SVGA constant. The range code explicitly uses the larger bound before the schema clamp. Devices/Graphics/DevVGA.cpp 6718–6733 validates the 32-bit byte count. Lines 6956–6974 create PCI MMIO2 regions for the FIFO and VRAM. DevVGA.h 353 sizes a dirty bitmap using the macro. The 256 MB example in a comment at DevVGA.cpp 419 is not the current compiled bound.
3. **What the guest sees.** DevVGA-SVGA.cpp 1192–1204 exposes configured VRAM and a 32-bit framebuffer address. Lines 1380–1383 return the separate 512 MiB surface constant (DevVGA-SVGA.h 170). The memory object limit is separate again at 1513. A reported surface budget does not establish a usable linear framebuffer of the same size. A 4 GiB byte count cannot fit this 32-bit field. A larger device needs compatible address placement, resource accounting, guest support, migration formats and bounds checks.

VMSVGA emulates a VMware-style adapter for Linux. The FIFO carries commands and the software tracks changed regions. DisplayImpl.cpp 641, 1664 and 2151 handle resizing, mode hints and capture. Oracle documents optional guest 3D via drivers, with OpenGL 4.1 on qualifying Linux/Mesa systems and Direct3D 11.0/11.1 on qualifying Windows guests (manual pp. 116–117). The graphics directory contains SVGA3d OpenGL and DX11 backends. A Vulkan requirement for some **host** video decoding says nothing about a guest Vulkan ICD. None of these paths dedicates a physical graphics card.

## Devices, boot, persistence and integration

| Subsystem | Trace in release source | Consequences |
|---|---|---|
| Storage | Main/src-client/ConsoleImplConfigCommon.cpp 1360, 1625, 1695 and 4479. Devices/Storage/DevAHCI.cpp. Storage/VD.cpp 6018, 6300, 6755. | Guest ATA commands reach a controller, a logical unit and a virtual disk backend. Dynamic images consume host space as blocks are populated. A DVD can supply a read-only ISO while an independent disk receives an OS install. |
| Network | Main/src-client/ConsoleImplConfigCommon.cpp 2134. Devices/Network/DevE1000.cpp, DevVirtioNet.cpp and DrvNAT.cpp. | The emulated NIC and its attachment are separate. User-mode NAT translates guest traffic, bridging connects to an external network, and a disconnected lab needs neither. NAT is not isolation from host services. |
| USB | ConsoleImplConfigCommon.cpp 4101–4296. Devices/USB/DevXHCI.cpp and DevEHCI.cpp. | OHCI/EHCI/xHCI expose guest buses. VUSB separates these from physical devices, filters and the proxy. An emulated tablet need not capture a host device. |
| Firmware | Main/src-client/ConsoleImplConfigX86.cpp 1497 and 1572–1655. Manual §5.22. | A guest PC BIOS follows boot order and El Torito or disk boot records. EFI loads EFI boot applications and can retain a per-VM variable store. This is separate from host UEFI and Secure Boot. |
| Snapshots | Main/src-server/SnapshotImpl.cpp 1742, 1862, 2330 and 2422. VMM/VMMR3/SSMR3.cpp 5488 and 9253. Manual §§5.7 and 8.5. | Disk state branches through differencing images. Deleting a snapshot can merge blocks. The saved-state manager separately serializes machine/device state. An online snapshot can include RAM. Restoring a disk alone does not resume running code. |
| Guest Additions | Devices/VMMDev/VMMDev.cpp and VMMDevHGCM.cpp. ConsoleImplConfigCommon.cpp 3959–4063. Manual ch. 7. | The guest driver and services communicate through VMMDev and HGCM, supporting features such as mode changes, clipboard and shared folders. An unmodified installer may only offer a fixed video mode. |

## Conditions for a fair test

Use a new machine and new disks only. Boot the same kernel, initramfs, memory, CPU count, firmware, storage controller type and video budget. Keep the guest network detached. Document unavoidable model differences. Identify the actual accelerator from startup evidence. Separate launch-to-ready time from guest uptime, process memory from guest memory, CPU work from scanout, and a short stability run from long-term reliability. A sparse BAR probe alone cannot prove simultaneous full capacity or 3D performance.

## Licensing boundary

The archive's COPYING, preliminary notes 1–3, identifies GPLv3 for most base code with component-specific licenses and a limited exception for marked dual-licensed headers. [Oracle source and license](https://github.com/VirtualBox/virtualbox/blob/main/COPYING). Rebuilding a modified engine introduces source distribution, compatibility, driver signing, host hardening and update obligations. No Extension Pack is installed. No proprietary component is required for this evaluation. Use documented command protocols and leave bundled third-party software under its own terms.
