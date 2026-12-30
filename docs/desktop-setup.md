# Alpine graphical desktop

SandVisor's included lab is a small offline command-line environment. This page covers the separate **Alpine Desktop Setup** VM, which runs Alpine Linux 3.25.1 with XFCE, LightDM and a `wheel` user that has sudo access.

![Owner XFCE desktop](assets/screenshot-alpine-desktop.png)

## The recorded reference workspace

The workspace where SandVisor was developed contains a preinstalled **Alpine Desktop Setup** VM on its own 24 GiB virtual disk. It uses 2 GiB guest RAM, VirtIO 2D graphics, BIOS firmware and QEMU user-mode NAT networking.

- Graphical login: **`Owner`**
- Password: the simple password chosen during local provisioning (not stored in this repository). Change it with `passwd` after signing in.
- Sudoers: `/etc/sudoers.d/wheel` grants `%wheel ALL=(ALL:ALL) ALL`; the file passed `visudo -c`.
- Verified: the machine boots to the LightDM login screen, `Owner` signs in to XFCE, `sudo whoami` prints `root`, and `/usr/bin/startxfce4` exists.

Evidence: [login screen](../evidence/desktop-setup-verified/login.png) · [Owner desktop](../evidence/desktop-setup-verified/owner-desktop.png).

> **Lab-only password.** The original desktop VM uses a deliberately simple password so it is easy to remember during testing. It also has NAT networking to download packages. Do not reuse that password elsewhere or keep sensitive data in this VM.

## Recreating the desktop VM from a fresh clone

The public source repository does not include VM disks, so a fresh clone starts from the installer ISO. The build scripts and CLI prepare everything the same way the reference workspace was created.

1. Build SandVisor and the lab images as described in the [README quick start](../README.md#quick-start-build-from-source), then fetch the official extended Alpine ISO (checksum-verified by the script):

   ```powershell
   python tools\get_installer.py
   ```

2. Create the **Alpine Desktop Setup** machine with the installer attached (2 vCPUs, 2 GiB RAM, 24 GiB disk, VirtIO 2D, NAT, BIOS):

   ```powershell
   .\app\sv.exe prepare-desktop
   ```

3. Open `app\SandVisor.exe`, select **Alpine Desktop Setup** and press **Start**. At the installer login prompt, enter `root` (no password). Run `setup-alpine` and answer the prompts:
   - Choose your keyboard and hostname.
   - Choose `eth0` and DHCP for networking.
   - Set a root password and create your user (for example `Owner`), adding it to the `wheel` group when asked.
   - Select `sda` as the disk and `sys` as the install mode. Confirm that you are erasing the new 24 GiB virtual disk belonging to this VM only.
4. When installation finishes, run `poweroff`. In SandVisor, eject the ISO from the machine's settings, then start the VM again.
5. Sign in as `root` and install sudo, configure the `wheel` group, and install XFCE. Replace `Owner` with the username you created:

   ```sh
   ip link set eth0 up
   udhcpc -i eth0 -q -t 5 -T 3
   apk update
   apk add sudo
   adduser Owner wheel
   mkdir -p /etc/sudoers.d
   printf '%s\n' '%wheel ALL=(ALL:ALL) ALL' > /etc/sudoers.d/wheel
   chmod 0440 /etc/sudoers.d/wheel
   visudo -c
   setup-desktop xfce
   reboot
   ```

6. The VM should now boot to the LightDM graphical login. Sign in with your user account. Open a terminal and confirm `sudo whoami` prints `root`, entering **your user password** when prompted.

If you would rather keep the provisioning unattended, the CLI also exposes helper commands used during development. They read the account password from the `SV_OWNER_PASSWORD` environment variable and are not required for normal use:

```powershell
$env:SV_OWNER_PASSWORD = 'choose-a-password'
.\app\sv.exe configure-desktop <VM-UUID>   # first boot after a clean setup-alpine install
.\app\sv.exe verify-desktop <VM-UUID>      # checks Owner, wheel, XFCE and sudo
```

The `configure-desktop` helper expects a checkpoint named `Before Owner and XFCE setup`, NAT networking and a clean root login. The helper commands call `setup-desktop xfce` and were the path used for the reference workspace. The recorded stock-installer verification is separate: see [installer results](../evidence/installer-Bios-20261230-031810/results.txt) and [docs/comparison.md](comparison.md).

## Why the desktop is installed this way

The offline lab ISO is intentionally minimal and has no package repository. A full desktop needs networking and Alpine's package repositories, so the desktop VM is a normal installed Alpine system with its own persistent disk. The installer and desktop packages stay inside the guest; SandVisor adds no host drivers or Windows features.

Alpine documents the upstream [installation](https://docs.alpinelinux.org/setup-alpine.html) and [desktop setup](https://docs.alpinelinux.org/quickstart.html) commands.
