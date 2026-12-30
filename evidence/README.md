# Evidence index

This folder contains the raw outputs behind the claims in the README and `docs/`. Each run directory holds engine arguments, engine and serial logs, captured frames or screenshots, and machine-readable results where applicable.

**Publication note:** the only content change made for publication is replacement of the local Windows account name in file paths with the generic profile folder `C:\Users\user\…`. Counters, timestamps, logs, images and machine-readable results are otherwise as recorded on the test laptop.

## Summaries

| File | What it selects |
|---|---|
| [`series-balanced-60.json`](series-balanced-60.json) · [`balanced-60.csv`](balanced-60.csv) | The eight accepted alternating SandVisor/VirtualBox runs used in [docs/balanced-60.md](../docs/balanced-60.md) |
| [`series-paired-60.json`](series-paired-60.json) | Earlier series with one pre-boot VirtualBox registration failure; excluded in full from the medians |
| [`graphics-verified.json`](graphics-verified.json) | Selected BAR probe and Linux QXL driver-occupancy run for each tier in [docs/graphics.md](../docs/graphics.md) |
| [`mesa-packages.json`](mesa-packages.json) | Alpine packages used in the optional offline OpenGL diagnostic ISO |
| [`tiers-20261229-212854.json`](tiers-20261229-212854.json) | Six QXL tier probe summary |

## Run directories

| Pattern | Purpose |
|---|---|
| `20261229-2102…` to `20261229-2124…` | Early pilots plus the first and replacement benchmark series (`bench` = SandVisor, `vbox-bench` = VirtualBox, `probe` = QXL BAR probes) |
| `20261229-165843-lifecycle-*` | Three-boot disk restore, pause/resume, removal and recovery check |
| `20261229-2126…` to `20261229-2139…`, `20261230-0244…`, `20261230-0257…` | Console and display-path checks (`display`, `renderer`, `screen-*`) for VirtIO 2D, QXL, QXL + VirGL and VK Venus attempt |
| `20261230-024052-full-2048-*`, `20261230-024301-full-1024-*`, `20261230-025148-full-4096-*` | Full byte write/readback of the large QXL BAR mappings |
| `20261230-0248…` to `20261230-0250…-surfaces-*` | Linux QXL driver surface-pool occupancy runs for 128 MiB through 4 GiB |
| `20261230-0258…` to `20261230-0318…-installer-Bios-*` | Stock Alpine Extended ISO installation attempts; the final directory (`installer-Bios-20261230-031810`) contains the passing install and disk-only boot |
| `20261229-2126…`, `20261229-2127…`, `20261230-0304…`, `20261230-0305…`, `20261230-0308…-windows-*` | Windows UI tests; the final directory (`windows-20261230-030820`) contains the passing run and screenshots used in the README |
| `desktop-setup-verified/` | Login screen and `Owner` XFCE desktop screenshots from the provisioned Alpine desktop VM |
| `graphics-pilots/` | Early static inspection material for the QXL/VirGL setup |

Raw evidence is append-only. If a later run supersedes an earlier failed attempt, the new run is added and the report points to the accepted result rather than rewriting history.
