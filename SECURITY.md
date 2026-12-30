# Security policy

SandVisor is an early-stage local virtual machine manager. It is designed for disposable Linux labs and testing, not for hostile multi-tenant workloads or protecting sensitive data.

## Reporting a vulnerability

Please **do not open a public issue** for a security problem. Use GitHub's private vulnerability reporting on this repository (**Security** tab → **Report a vulnerability**). Include:

- Affected version or commit.
- Steps to reproduce, or a minimal proof of concept.
- What an attacker could achieve.
- Any suggested mitigation.

This is a volunteer prototype with no bug bounty and no guaranteed response time. Confirmed issues will be fixed on `main` and noted in the changelog when appropriate.

## Supported versions

| Version | Supported |
|---|---|
| `main` / 0.1.x prototype | Best-effort fixes only |

## Security model and known boundaries

- **Virtual machines are not a security boundary by themselves.** QEMU is a large C codebase; a guest escape could compromise the Windows user running SandVisor. Run untrusted guests and ISOs only if you accept that risk, keep QEMU updated, and use a low-privilege Windows account.
- **No privilege escalation is requested.** SandVisor runs as the current user and never enables Windows features. WHPX must already be available; if it is not, the user can explicitly choose software emulation (TCG).
- **Console transport is loopback-only and unauthenticated.** The RFB 3.8 stream is bound exclusively to an ephemeral IPv4 loopback socket, QEMU is told to connect to it, and the client verifies both addresses, both ports and the owning process ID before accepting. Do not expose or forward that port. There is no TLS, VNC password or remote console support.
- **Local files are trusted.** Machine names are labels; machine folders are identified by GUIDs with ownership markers and manifests. The library rejects linked paths, external backing files and header mismatches, but it is not designed to defend against a malicious local process or user who can replace the program or its files. Keep the installation in a trusted local directory.
- **Captured data is sensitive.** Screenshots, serial logs, engine logs and VM disks can contain guest secrets. Snapshots, checkpoints and **Recently deleted** keep disk copies; deleting a machine does not wipe data.
- **No disk encryption or secure erasure.** Protect the Windows account and disk yourself.
- **Guest accounts and networking.** The included desktop walkthrough uses a deliberately simple password and NAT networking. Do not reuse that password or store sensitive data in the lab VM. Change it with `passwd` before any real use.
- **Third-party components.** QEMU, firmware, Alpine Linux and optional Mesa packages are downloaded from upstream by the build scripts and retain their own security and licensing posture. The source repository does not distribute patched or custom builds of them.
- **Benchmark scripts.** The VirtualBox comparison tools create isolated temporary VirtualBox profiles and disposable VMs. They do not register, modify or delete your normal VirtualBox machines; keep them that way.

## Hardening checklist for users

1. Keep Windows, WHPX/Hyper-V, QEMU and SandVisor up to date.
2. Keep networking **Offline** unless the guest needs NAT access.
3. Treat downloaded ISOs as untrusted input; verify checksums from the distributor.
4. Do not store important or sensitive data in the bundled lab VMs; keep independent backups.
5. Shut guests down cleanly before closing SandVisor.
