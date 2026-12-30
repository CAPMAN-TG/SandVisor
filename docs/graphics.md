# Graphics memory and hardware rendering

## What changed

The [VirtualBox review](../research/01-virtualbox.md) found a 256 MiB public configuration limit in this Oracle release, a separate internal VGA limit, and separate surface accounting. SandVisor leaves that installation untouched. For Linux applications that need large 2D surfaces, it uses an existing QEMU QXL device and a 64-bit PCI memory region. The implementation is a choice of device architecture plus a guest validation system. It does not change GPU firmware, claim dedicated host VRAM, or introduce a new physical GPU driver.

[Session.Args](../src/Core/Session.cs) configures `qxl-vga,ram_size_mb=64,vgamem_mb=16,vram_size_mb=32,vram64_size_mb=N`. The 64 MiB primary RAM region covers primary display and command data, including the VGA area. BAR4 spans N MiB. The 32 MiB legacy aperture is a view into the surface memory, so adding it to BAR4 would count some memory twice. The separate primary area and the surface pool both consume system resources. See [QEMU QXL device implementation](https://github.com/qemu/qemu/blob/v11.2.0/hw/display/qxl.c) and the [Linux QXL initialization path](https://github.com/torvalds/linux/blob/master/drivers/gpu/drm/qxl/qxl_kms.c).

In Linux, the QXL driver chooses the larger available surface mapping and registers a TTM resource manager. [The allocation ioctl](https://github.com/torvalds/linux/blob/master/drivers/gpu/drm/qxl/qxl_ioctl.c) reserves one extra row per object. [The object placement code](https://github.com/torvalds/linux/blob/master/drivers/gpu/drm/qxl/qxl_object.c) also permits fallback to the primary memory region. Allocation success alone therefore cannot prove that the configured surface pool was used. [The TTM implementation](https://github.com/torvalds/linux/blob/master/drivers/gpu/drm/qxl/qxl_ttm.c) publishes separate debug counters on the tested kernel. These diagnostics are kernel-specific.

## Measurements on Intel Core Ultra 5 125U

All rows below use an offline Linux guest, 1 vCPU, 384 MiB of guest RAM, WHPX and the stock Alpine QXL kernel driver. The 256 MiB BAR test also covers UEFI. The other listed BAR tests and all the driver occupancy runs used BIOS. Each measurement is from its own disposable disk. [Machine-readable selection](../evidence/graphics-verified.json) and [verification script](../tools/verify_graphics.py).

| Setting | Full BAR access | DRM objects | Object total (MiB) | Sampled DRM bytes | Occupied pool (MiB) | Mismatches |
|---|---:|---:|---:|---:|---:|---:|
| 128 MiB | [134,217,728 B](../evidence/20261229-212856-probe-128-b8e0b4/serial.log) | [9](../evidence/20261230-024821-surfaces-128-db0a3f/serial.log) | 125 | 8,040 | [128](../evidence/20261230-024821-surfaces-128-db0a3f/run.json) | 0 |
| 256 MiB | [268,435,456 B](../evidence/20261229-212919-probe-256-015a97/serial.log) | [17](../evidence/20261230-024838-surfaces-256-89aa4b/serial.log) | 253 | 16,264 | [256](../evidence/20261230-024838-surfaces-256-89aa4b/run.json) | 0 |
| 512 MiB | [536,870,912 B](../evidence/20261229-213011-probe-512-74c658/serial.log) | [33](../evidence/20261230-024853-surfaces-512-5aacc8/serial.log) | 509 | 32,712 | [512](../evidence/20261230-024853-surfaces-512-5aacc8/run.json) | 0 |
| 1,024 MiB | [1,073,741,824 B](../evidence/20261230-024301-full-1024-825ddb/serial.log) | [65](../evidence/20261230-024915-surfaces-1024-b49598/serial.log) | 1,021 | 65,608 | [1,024](../evidence/20261230-024915-surfaces-1024-b49598/run.json) | 0 |
| 2,048 MiB | [2,147,483,648 B](../evidence/20261230-024052-full-2048-b47f75/serial.log) | [129](../evidence/20261230-024953-surfaces-2048-958931/serial.log) | 2,045 | 131,400 | [2,048](../evidence/20261230-024953-surfaces-2048-958931/run.json) | 0 |
| 4,096 MiB | [4,294,967,296 B](../evidence/20261230-025148-full-4096-2a2b47/serial.log) | [257](../evidence/20261230-025031-surfaces-4096-4ca055/serial.log) | 4,093 | 262,984 | [4,096](../evidence/20261230-025031-surfaces-4096-4ca055/run.json) | 0 |

### What the checks mean

1. **Memory access before loading DRM.** [The guest probe](../guest/svlab.c) recognizes the virtual display by PCI vendor and device, checks the selected resource length and confirms no graphics driver has bound. On a marked scratch guest it writes a distinct 32-bit pattern by position, issues a memory barrier, then reads back and compares. A full run uses a four-byte stride and covers every byte. A sampled run uses one word per 64 KiB plus the final word. The script records the actual touched byte count, stride, errors and final value. This test does not write to host GPU memory.
2. **Concurrent driver allocations.** [The Linux DRM test](../guest/surfaces.c) runs after driver binding in a separate boot. It reads the guest's QXL TTM surface manager, fits objects into its real free intervals, maps them together, writes independent samples every 64 KiB and at each final word, then verifies the objects in reverse order. It checks that measured occupancy matches the selected tier and releases the handles. Each run started with 3 MiB occupied by the console. The table's buffer total includes QXL row padding. The driver test samples contents. It does not test every byte of each DRM object, guarantee all pages are physically resident together, or request a single multi-gigabyte texture.
3. **Actual drawing.** After each memory check, another 4 MiB surface was allocated, mapped, filled and completely verified through the driver. The guest submitted 160 800 × 600 32-bit frames. A QMP capture of the final frame matched all 1,440,000 expected RGB channel values. The drawing rate measures CPU writes plus DRM submission. It is neither a refresh rate nor 3D throughput.

The first allocation attempt used uniform 16 MiB objects, which left a final object in primary memory. A second attempt counted total free space but overlooked fragmentation around the console. The [split intervals](../evidence/20261230-024728-surfaces-128-6e42c0/serial.log) explain why even a one-MiB tail did not fit. The final test reads the actual available intervals, allocates smaller end objects and verifies the driver counters before, during and after. Earlier attempts remain distinguishable in the raw evidence.

## Selecting an adapter

| Choice | Memory control | Display and API behavior |
|---|---|---|
| QXL | 128 MiB to 4 GiB in six tiers | Linux QXL 2D. The lab has a 1024 × 768 console. Window scaling and fullscreen work. Its fbcon did not follow RFB size requests. |
| Standard VGA | 128, 256 or 512 MiB | Host-backed VGA framebuffer for compatibility. A 128 MiB [guest probe](../evidence/20261229-213147-probe-128-f99f03/serial.log) passed. The other VGA values are options, without the six-tier QXL evidence. |
| VirtIO 2D | 128 MiB to 4 GiB resource ceiling | 2D resources are allocated on demand. QEMU's max_hostmem is an accounting limit, not a fixed guest-visible VRAM aperture. [Actual resizes](../evidence/screen-Virtio2D-20261230-024527/check.txt) from 1280 × 800 to 800 × 600 and 1280 × 720 were confirmed by the display stream. |
| QXL + VirGL | Setting controls QXL surfaces only | QXL is the visible console. A separate experimental VirtIO render node can serve Linux OpenGL clients. It requires compatible guest Mesa and a working host renderer. Applications may need to select the render node. No automatic cross-device presentation is promised. |

## GPU APIs and limits

The working experiment uses two devices. A primary QXL card keeps the console readable. A separate virtio-gpu-gl-pci render node is served by QEMU with egl-headless. The [guest program](../guest/glcheck.c) uses EGL and a Mesa VirGL driver on that node. The standalone [module inventory](../evidence/renderer-gl-20261229-213648/run.json) includes virglrenderer, EGL, ANGLE-related libraries, D3D11, DXGI and the Intel user-mode driver. The [integrated run](../evidence/screen-Virgl-20261230-025734/check.txt) reported EGL 1.5, OpenGL 2.1 and Mesa 26.3.2 with an Intel ANGLE renderer. A host Direct3D translation path does not expose Direct3D to a guest application. There is no hardware utilization counter in this test.

1. The program compiled GLSL 1.20 shaders, drew a green triangle over a red field and verified all 4,032 off-diagonal pixels of a 64 × 64 target using glReadPixels. A newer shader version had failed on this context.
2. A separate 160-draw batch used an offscreen 800 × 600 target with a final glFinish. The elapsed 13.596 ms is specific to this small workload. It excludes the console transfer, display refresh and compositor. It is unsuitable as a frames-per-second figure.
3. For the visible proof, the program read back the triangle and copied its pixels using the CPU into the QXL framebuffer. [The host capture](../evidence/screen-Virgl-20261230-025734/present.png) contains the 320 × 320 enlargement centered at (352, 224). An independent [image check](../tools/verify_graphics.py) found 0 differences in 100,800 off-diagonal pixels. This is a deliberate copy in the test client. A general GL desktop would need a compositor or another presentation path.

Keep this option experimental. The [engine log](../evidence/screen-Virgl-20261230-025734/20261230-025734-759-c79768.engine.log) still has secondary VirtIO display errors (0x103 / 0x1203) and a GLib wait warning. Only the primary QXL screen is relied upon. The small installed Alpine lab omits the optional Mesa packages. Run the dedicated diagnostic via `app\sv.exe gpu-test Virgl` using the separately built graphics ISO.

[Venus initialization](../evidence/renderer-venus-20261229-213701/engine.log) failed because this Windows configuration lacked the required render server. The integrated guest also failed to enumerate a Vulkan device. Rutabaga was absent from the device inventory. No Vulkan, guest Direct3D, OpenGL version above 2.1, hardware video decode or direct GPU sharing is claimed. See the [QEMU device backends](https://www.qemu.org/docs/master/system/devices/virtio/virtio-gpu.html), [Mesa VirGL architecture](https://docs.mesa3d.org/drivers/virgl.html) and [ANGLE architecture](https://chromium.googlesource.com/angle/angle/+/main/README.md).

## Memory budget

Windows private bytes are commit charged to the process, while the working set counts resident pages. Neither is a reading of physical GPU VRAM. The 4 GiB driver test peaked at 4373 MiB resident and 4840.1 MiB private. Available host memory fell to 635 MiB during that run. A low initial working set is no guarantee that a high setting will stay cheap.

Start at 128 MiB on the 16 GB laptop. Prefer VirtIO 2D for a responsive resizable console or QXL when investigating surfaces. Increase the QXL pool only for measured application needs. On the Ryzen/RTX system, begin with the desktop preset and test the chosen driver locally. The 16 GB of NVIDIA VRAM is not pooled into the emulated card. The graphics stack can create host-managed resources through its renderer, but SandVisor implements no PCI passthrough, GPU partitioning or direct host VRAM sharing. High QXL allocations can increase paging with no improvement in 3D capability.
