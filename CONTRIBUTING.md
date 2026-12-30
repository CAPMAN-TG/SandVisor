# Contributing to SandVisor

Thanks for taking a look. SandVisor is an early prototype, so small, focused changes with clear evidence are much easier to review than large rewrites.

## Before you start

- Open an issue for anything larger than a bug fix or documentation correction, especially changes to disk layout, snapshot recovery, QMP/RFB handling or the library format.
- Security issues should go through [SECURITY.md](SECURITY.md), not the public issue tracker.
- By contributing, you agree that your contributions are licensed under the project's [MIT License](LICENSE).

## Ground rules

- **Do not commit binaries, disk images, ISO files, QEMU builds, VirtualBox installers or VM disks.** They are git-ignored and must stay out of the repository.
- **Do not commit real VM data, personal paths, tokens or passwords.** Benchmark and test evidence may be committed only after local user paths have been redacted.
- **Do not claim what was not verified.** If you change graphics, boot, snapshot or console behavior, add the raw result under `evidence/` and update the matching document.
- **Keep the app dependency-light.** SandVisor's C# projects have no NuGet dependencies; prefer the .NET base class library.
- **Preserve the isolation boundaries** described in [docs/architecture.md](docs/architecture.md): the RFB listener stays on loopback, QEMU is launched with an explicit device list, and the app never enables Windows features or modifies existing VirtualBox machines.

## Development setup

You need Windows 11 x64, a .NET 10 SDK with Windows Desktop support, Python 3.11+, `curl.exe` and 7-Zip in its default Program Files location.

```powershell
python -m pip install --target .work\py --only-binary=:all: -r tools\requirements.txt
python tools\get_qemu.py
python tools\stage_engine.py
python tools\get_zig.py
python tools\build_guest.py
python tools\build_guest.py --integrated
.\tools\build.ps1 -Tests
.\app\sv.exe lab
```

Build the C# projects only:

```powershell
dotnet build src\Core\Core.csproj -c Release
dotnet build src\Cli\Cli.csproj -c Release
dotnet build src\Desktop\Desktop.csproj -c Release
dotnet build src\Tests\Tests.csproj -c Release
```

Warnings are treated as errors, nullable reference types are enabled, and all projects target `net10.0-windows` on x64.

## Tests and evidence

| Check | Command | Notes |
|---|---|---|
| Library, settings, disk and manifest checks | `src\Tests\bin\Release\net10.0-windows\SandVisor.Tests.exe` | Boots a real VM; needs built lab media and WHPX. Do not run alongside benchmarks. |
| Built-in lifecycle and graphics checks | `.\app\sv.exe check` | Uses the local QA library, never your normal machines. |
| Display path | `.\app\sv.exe view-test Virtio2D` | Captures frames and compares console output with QEMU's own capture. |
| Graphics memory | `.\app\sv.exe trial probe 128 3 Bios` | Disposable offline VM; see [docs/graphics.md](docs/graphics.md). |
| Paired comparison | `python tools\series.py --seconds 60 --order VSSVSVVS --name my-run` then `python tools\report.py --series my-run --logical ([Environment]::ProcessorCount)` | Requires installed VirtualBox 7.2.24 and an idle host. Do not overwrite existing evidence directories. |
| README assets | `python tools\make_github_assets.py` | Regenerates `docs/assets/` from the latest recorded screenshots. |

Run high-memory tests (`1024`, `2048`, `4096`) only when you have several gigabytes of free RAM and commit available. They intentionally test host limits and can trigger paging.

Keep evidence directories append-only once committed. If a test was wrong, add a new run and explain the correction in the report instead of editing history.

## Pull requests

1. Branch from `main` and keep the change scoped.
2. Describe what changed, how it was tested, and what was **not** tested.
3. Include new or updated evidence for behavioral changes.
4. Update the README, the relevant `docs/` page and `CHANGELOG.md` when user-visible behavior changes.
5. Make sure `./tools/build.ps1 -Tests` still succeeds. CI runs the same Windows build on every push and pull request.

## Code style

- Match the surrounding C# style: file-scoped or top-level style as used in the file, explicit validation with actionable error messages, no unnecessary abstraction.
- Keep UI changes consistent with `src/Desktop/Theme.xaml` (navy, mint and paper palette, Segoe UI).
- User-facing errors should say what to do next, not just what failed.
- New upstream downloads belong in `tools/get_*.py` and must pin and verify a checksum, as the existing scripts do.
