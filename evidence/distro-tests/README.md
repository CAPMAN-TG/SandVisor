# SandVisor Linux live boot checks

Run date: 2026-12-30. These are ISO live-session checks on the Windows laptop using SandVisor's QEMU 11.2.0 backend, WHPX acceleration, two virtual CPUs, NAT networking, a 24 GiB dynamic disk, and 128 MiB configured video memory. The desktop checks booted from the ISO and did not install an operating system to the virtual disk.

## Results

| Guest image | Desktop | Allocation | Result | Evidence |
| --- | --- | ---: | --- | --- |
| Debian 13.8 Live | XFCE | 1536 MiB | Pass: live desktop visible | [XFCE screenshot](debian-xfce-run2/Debian_13_XFCE_Live-091s-1280x800.png) |
| Debian 13.8 Live | GNOME | 1536 MiB | Pass: GNOME Welcome visible; display changed to 1024×768 | [GNOME screenshot](debian-gnome/Debian_13_GNOME_Live-106s-1024x768.png) |
| Debian 13.8 Live | KDE Plasma | 1536 MiB | Pass: KDE Welcome Center visible; display changed to 1024×768 | [KDE screenshot](debian-kde/Debian_13_KDE_Live-106s-1024x768.png) |
| Debian 13.8 Live | Cinnamon | 1536 MiB | Pass: live desktop visible | [Cinnamon screenshot](debian-cinnamon/Debian_13_Cinnamon_Live-091s-1280x800.png) |
| Debian 13.8 Live | LXDE | 1536 MiB | Pass: live desktop visible | [LXDE screenshot](debian-lxde/Debian_13_LXDE_Live-091s-1280x800.png) |
| Debian 13.8 Live | LXQt | 1536 MiB | Pass: live desktop visible; display changed to 1024×768 | [LXQt screenshot](debian-lxqt/Debian_13_LXQt_Live-107s-1024x768.png) |
| Debian 13.8 Live | MATE | 1536 MiB | Pass: live desktop visible | [MATE screenshot](debian-mate/Debian_13_MATE_Live-091s-1280x800.png) |
| openSUSE Tumbleweed Live (2026-12-28 snapshot) | XFCE | 1536 MiB | Pass: XFCE desktop and openSUSE Welcome visible | [openSUSE screenshot](opensuse-xfce/openSUSE_Tumbleweed_Xfce_Live-106s-1280x800.png) |
| MX Linux 25.4 Live | XFCE | 1024 MiB | Pass: XFCE desktop and MX Welcome visible | [MX screenshot](mx-xfce/MX_Linux_25.4_XFCE_Live-106s-1280x800.png) |
| Fedora 45 Live | XFCE | 1536 MiB; Virtio2D and QXL attempts | Unconfirmed: reached the ISO media check/startup path, but no XFCE desktop appeared during observed runs | [QXL run screenshot](fedora-xfce-qxl-escape/Fedora_45_Xfce_Live-091s-1024x768.png) |
| Linux Mint 27 Live | XFCE | 1536 MiB | Unconfirmed: still showing the Mint boot logo at 106 seconds | [Mint screenshot](mint-xfce/Linux_Mint_27_Xfce_Live-106s-1024x768.png) |
| Manjaro 27.1 Live | XFCE | 1024 MiB | Unconfirmed: startup reached the Pacman keyring stage but stayed on the text boot console through a 4-minute run | [Manjaro screenshot](manjaro-xfce-long/Manjaro_27.1_XFCE_Live-227s-1024x768.png) |
| Xubuntu 26.04.1 Live | XFCE | 2048 MiB | Inconclusive: remained on the boot splash during a longer attempt; the run was stopped as available host RAM fell below 700 MiB | [Xubuntu screenshot](xubuntu-xfce-long/Xubuntu_26.04.1_XFCE_Live-181s-1024x768.png) |
| antiX 26.1 Full | IceWM | 1024 MiB | Pass: live desktop visible | [antiX screenshot](antix-icewm/antiX_26.1_IceWM_Live-106s-1280x800.png) |
| Lubuntu 26.04.1 Live | LXQt | 1024 MiB | Unconfirmed: remained on the splash after both standard and longer boot attempts | [Lubuntu screenshot](lubuntu-lxqt-long/Lubuntu_26.04.1_LXQt_Live-226s-1024x768.png) |
| Q4OS 6.11 Trinity Live | Trinity | 1024 MiB; QXL | Pass: Q4OS Display Setup dialog appeared | [Q4OS screenshot](q4os-trinity-qxl-long/Q4OS_6.11_Trinity_Live-121s-1024x768.png) |
| SparkyLinux 8.5 Live | LXQt | 1024 MiB | Pass: LXQt desktop visible | [Sparky screenshot](sparky-lxqt/Sparky_8.5_LXQt_Live-106s-1024x768.png) |
| PorteuX 3.0 Live | XFCE | 1024 MiB; WHPX and TCG attempts | Unconfirmed: WHPX CPU model was rejected as lacking x86-64-v2; TCG reached a login console but no desktop appeared after `startx` | [PorteuX screenshot](porteux-xfce-tcg-startx/PorteuX_3.0_XFCE_Live-136s-1024x768.png) |
| Slax 2026.13 Live | Fluxbox | 1024 MiB | Unconfirmed: reached the graphical language chooser, but the desktop did not appear during the run | [Slax screenshot](slax-fluxbox/Slax_2026.13_Fluxbox_Live-106s-1280x800.png) |
| Linux Lite 8.2 Live | XFCE | 2048 MiB | Unconfirmed: splash persisted past 2 minutes, then the framebuffer went black without showing XFCE | [Linux Lite screenshot](linux-lite-xfce-long/Linux_Lite_8.2_XFCE_Live-166s-1024x768.png) |
| Peppermint OS Void 2026 Live | XFCE | 1536 MiB | Unconfirmed: reached the live login; documented login and `startx` left a black framebuffer | [Peppermint screenshot](peppermint-void-xfce-login/Peppermint_Void_2026_XFCE_Live-166s-1024x768.png) |
| Devuan Excalibur 6.1.1 Live | XFCE | 768 MiB | Pass: live desktop visible | [Devuan screenshot](devuan-xfce/Devuan_Excalibur_6.1.1_XFCE_Live-106s-1280x800.png) |
| TrixiePup64 2606 Live | Labwc (Wayland) | 768 MiB | Pass: graphical Quick Setup and desktop visible | [TrixiePup screenshot](trixiepup-wayland/TrixiePup64_2606_Labwc_Live-106s-1280x800.png) |
| BunsenLabs Carbon-2 Live | Openbox | 1024 MiB | Pass: desktop visible; Picom reported OpenGL unavailable and offered to continue without desktop effects | [BunsenLabs screenshot](bunsenlabs-openbox/BunsenLabs_Carbon-2_Openbox_Live-106s-1280x800.png) |

The report contains 24 distro and desktop smoke checks: 15 passed and 9 remained unconfirmed or inconclusive. A Fedora 45 LXQt retry was not launched because SandVisor blocked its 1536 MiB allocation while only 1041 MiB of host RAM was available.

## Scope and limits

- A pass means the guest rendered its live desktop in the SandVisor console. It does not establish install reliability, graphics acceleration quality, USB support, snapshot behavior, or compatibility with every guest workload.
- These were smoke checks, not performance benchmarks. CPU use and host memory were sampled by the runner, but the runs were not controlled comparisons against VirtualBox.
- Display resizing was visibly confirmed for Debian GNOME, KDE, and LXQt. A resize request was also sent in other runs; it is only counted above when the screenshot shows the changed framebuffer.
- Live-session shutdown commonly ignored ACPI. The isolated QEMU process was then stopped through its private QMP channel; no host VM data was modified.
- Results marked unconfirmed are not claims that the distribution is incompatible. They need a follow-up run with more boot-specific investigation or different resource settings.
- Disposable distro VMs and the downloaded ISO cache were removed after the checks. The pre-existing Alpine VMs were left alone. Screenshots and this report are the retained test artifacts under `evidence/distro-tests`.
