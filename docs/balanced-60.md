# Linux workload on the Core Ultra 5 125U

Series [balanced-60](../evidence/series-balanced-60.json) · [values by run](../evidence/balanced-60.csv) · [comparison chart](balanced-60.html)

4 runs per engine. Values show the **median** and the observed minimum to maximum. Order `VSSVSVVS`, with S for SandVisor / QEMU and V for VirtualBox. The ranges describe this run set. They are not confidence intervals.

| Measurement | SandVisor / QEMU | VirtualBox |
|---|---:|---:|
| Process launch to Linux ready (s) | **7.80** (6.34–8.69) | **21.85** (21.21–22.01) |
| Guest monotonic time at ready (s) | **2.32** (1.67–2.87) | **4.14** (3.90–4.77) |
| Guest non-available at ready (MiB) | **89.1** (88.9–89.2) | **111.1** (110.2–111.2) |
| Guest non-available under load (MiB) | **104.2** (103.9–105.5) | **127.0** (126.8–127.2) |
| Video BAR span (MiB) | **128** | **128** |
| Engine working set under load (MiB) | **301.6** (298.2–301.8) | **275.3** (270.1–275.3) |
| Engine private bytes under load (MiB) | **864.5** (863.8–865.7) | **448.1** (448.0–448.1) |
| Peak sampled engine working set (MiB) | **303.4** (301.3–304.9) | **278.8** (272.2–278.8) |
| Engine CPU share under load (%) | **6.72** (6.17–6.88) | **6.83** (6.77–6.88) |
| Approx. host CPU time / 100 rounds (ms) | **715.8** (679.2–736.2) | **1,247.3** (1,220.7–1,253.3) |
| 16 MiB fill + verify (rounds/s) | **132.4** (117.3–139.6) | **76.4** (75.9–78.8) |
| Framebuffer fill + submit (MPix/s) | **111.9** (97.8–187.0) | **183.1** (177.1–191.7) |
| 64 MiB write + sync (MiB/s) | **141.8** (136.7–201.4) | **166.1** (153.9–244.3) |
| 64 MiB read + verify (MiB/s) | **375.9** (346.5–435.1) | **209.6** (196.4–214.2) |
| Guest stress duration (s) | **60.01** | **60.02** (60.01–60.03) |

## What ran

On Windows 11 with 14 logical processors, the same Alpine x86-64 ISO (SHA-256 `c82c6ae5d346facce8794c937e1f8770996c620c558158da5227dd88d5c6d5b4`, kernel `7.3.9-0-virt`) ran one VM at a time. Each used one vCPU, 384 MiB of guest RAM, a 128 MiB graphics setting, BIOS, a 1 GiB dynamic SATA disk, optical boot and no network. Available physical RAM at launch ranged from 1259 to 1830 MiB. Cache, power, background work and Windows scheduling were uncontrolled.

* SandVisor used QEMU 11.2.0, WHPX only, Q35, qcow2, QXL and the Linux qxl driver. QXL has a separate 64 MiB primary region. Testing ran with the GUI and remote display disconnected.
* VirtualBox 7.2.24r175303 used VBoxHeadless, NEM on the Microsoft hypervisor, PIIX3 with Intel AHCI, VDI, VMSVGA and vmwgfx, with 3D disabled. Engine logs contain the NEM selection. The different chipset, disk format, device model, driver and host cache policy are part of each stack.

## Measurement definitions

* Launch time starts immediately before creating the engine process. It includes the engine, firmware, optical loader and Linux up to the first serial SV READY marker after driver initialization. It excludes library setup, disk creation and desktop login. Serial polling is nominally 50 ms. The guest clock starts later.
* Linux memory uses MemTotal minus MemAvailable. The steady value uses the median five-second tick. Each BAR span is a resource length from guest PCI sysfs. See the separate [graphics tests](graphics.md) for coverage.
* Windows samples were taken approximately twice per second. For the steady values the window is ready + 15 s to ready + 45 s. Resident and private numbers are medians in that window. Peak is over the whole run. QEMU is one process. VirtualBox sums the VBoxHeadless parent and descendants. Shared pages can count more than once. Services, kernel, hypervisor, the control programs and caches outside those processes are excluded. These are process counters, not total system cost.
* CPU is the time-weighted process CPU delta divided by elapsed time and 14 logical processors. One saturated logical processor is roughly 7.14%. Estimated CPU cost per 100 rounds divides that steady CPU rate by the full stress phase's guest rounds per second. Clock differences, process accounting and virtualization work outside the measured processes limit interpretation. No bare-metal comparison was made.
* Each graphics run wrote 160 full 800 × 600 32-bit frames in Linux, with a memory barrier and successful DRM dirty submission per frame. Timing ends after submission. All 1,440,000 final RGB channel values matched a separately generated pattern in every captured host frame. Only the final image was verified. MPix/s does not measure scanout, vsync or accelerated 3D.
* Storage wrote 64 one-MiB blocks with direct guest I/O and a final fdatasync on a new, marker-checked disk. Reads verify every 32-bit word. Filesystem cache is bypassed in the guest. Host cache, image metadata and controller behavior can still affect the result. This small sequential test does not estimate SSD capability or random IOPS.
* Each stress round fills and verifies a 16 MiB buffer. Across 480.1 guest seconds, 49,771 rounds completed with zero reported mismatches. Each VM powered down. This is short-duration validation. Long-term stability, Windows guests and the Ryzen desktop remain unmeasured here.

## Traceability

Each row links to the serial output and raw host samples. Sibling files contain the actual capture and engine settings.

| Trial | Engine | Ready (s) | Load rounds | Read + verify (MiB/s) |
|---|---|---:|---:|---:|
| [1](../evidence/20261229-211456-vbox-bench-128-6a8c22/serial.log) | [VirtualBox](../evidence/20261229-211456-vbox-bench-128-6a8c22/run.json) | 21.982 | 4597 | 210.82 |
| [2](../evidence/20261229-211628-bench-128-c512da/serial.log) | [SandVisor](../evidence/20261229-211628-bench-128-c512da/run.json) | 7.214 | 8375 | 398.93 |
| [3](../evidence/20261229-211741-bench-128-0ee395/serial.log) | [SandVisor](../evidence/20261229-211741-bench-128-0ee395/run.json) | 6.343 | 7936 | 435.10 |
| [4](../evidence/20261229-211854-vbox-bench-128-871fc8/serial.log) | [VirtualBox](../evidence/20261229-211854-vbox-bench-128-871fc8/run.json) | 21.711 | 4579 | 208.40 |
| [5](../evidence/20261229-212026-bench-128-b11697/serial.log) | [SandVisor](../evidence/20261229-212026-bench-128-b11697/run.json) | 8.391 | 7041 | 352.84 |
| [6](../evidence/20261229-212141-vbox-bench-128-5742a7/serial.log) | [VirtualBox](../evidence/20261229-212141-vbox-bench-128-5742a7/run.json) | 22.012 | 4556 | 196.43 |
| [7](../evidence/20261229-212313-vbox-bench-128-3904bc/serial.log) | [VirtualBox](../evidence/20261229-212313-vbox-bench-128-3904bc/run.json) | 21.213 | 4733 | 214.22 |
| [8](../evidence/20261229-212447-bench-128-6fc4c9/serial.log) | [SandVisor](../evidence/20261229-212447-bench-128-6fc4c9/run.json) | 8.686 | 7954 | 346.48 |

The earlier [paired run](../evidence/series-paired-60.json) had a pre-boot VirtualBox registration failure during back-to-back launches. It was excluded in full. The harness now waits for the previous VBoxSVC instance to exit and verifies the private profile before boot. Pilot and graphics-only runs do not enter these medians.
