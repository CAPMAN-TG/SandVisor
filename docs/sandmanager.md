# SandManager

SandManager is the Linux catalog and ISO download view in SandVisor. Open it from the main window, choose an available edition, and use **Downloads** in the header to inspect transfers and downloaded images. The catalog includes the 24 configurations in `catalog/compatibility.json`, backed by the [December 30 test evidence](../evidence/distro-tests/README.md). A successful live desktop boot is not a completed operating system installation. Inconclusive tests and untested editions do not imply incompatibility.

The desktop selector labels each edition as tested or untested/unconfirmed. Compatibility is specific to the tested distribution version and desktop. Some catalog entries only describe editions: their Download button stays disabled until a direct source is discovered. Imported ISOs are marked unverified.

The Downloads view shows status, size, progress, speed and time remaining when known. Pause and Stop keep a partial file; Resume uses HTTP ranges when available. A mirror that rejects a range can require a restart. Downloads with an official SHA-256 value are verified before use; a failed verification is blocked from VM creation. The ISO location can be changed and downloaded images can be located or deleted from the view. Imported files are forgotten rather than deleted.

## Catalog providers

`src/Core/SandManager.cs` contains publisher-specific discovery for Debian's live image checksum list, Ubuntu release indexes, Fedora's Workstation download page and Linux Mint's edition/download pages. Results are cached locally and refreshed on request. These providers depend on publisher formats and network availability; refresh may leave some entries without a source. Additional desktops in the catalog do not automatically gain a URL or an inherited compatibility result. New providers should return publisher URLs and their matching checksums, and preserve exact version and desktop matching.

Local catalog metadata, download state and downloaded images are excluded from Git. Never commit ISO images, partial downloads, local paths or VM disks.

## Validation and limitations

On December 30, 2026, an official Debian XFCE image downloaded through SandManager and its SHA-256 check passed. A separate live download exercised Pause, Resume and Stop; the partial file was retained. A server returned HTTP 416 for a range request, and the client fell back to a fresh transfer. The Windows offline tests exercised the catalog, desktop selector and VM settings dialog. These checks do not establish that creating and booting a VM from the downloaded ISO works end to end. Provider availability, extended downloads, network interruption recovery and additional guest boot paths need more testing.
