"""Render the README/social images for SandVisor.

Requires Pillow (already installed under .work/py by the QA tooling) and the
Segoe UI fonts that ship with Windows. Outputs land in docs/assets/.
"""
from pathlib import Path
import shutil
import sys

project = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(project / ".work/py"))

from PIL import Image, ImageDraw, ImageFilter, ImageFont  # noqa: E402

ASSETS = project / "docs" / "assets"
FONTS = Path(r"C:\Windows\Fonts")
NAVY = "#11223b"
DEEP = "#0b1729"
MINT = "#63e5cc"
INK = "#182438"
SUB = "#617185"
SAND = "#0f8a7a"
VBOX = "#5367c9"


def font(name, size):
    return ImageFont.truetype(str(FONTS / name), size)


def regular(size):
    return font("segoeui.ttf", size)


def semibold(size):
    return font("seguisb.ttf", size)


def bold(size):
    return font("segoeuib.ttf", size)


# The geometric mark from tools/icon.py, drawn on a 32-unit grid.
MARK_TOP = [(4, 11), (16, 4), (28, 11), (16, 18)]
MARK_BOTTOM = [(4, 15), (16, 22), (28, 15), (28, 20), (16, 27), (4, 20)]


def draw_mark(image, x, y, size, tile=True):
    """Draw the SandVisor mark with its top-left corner at (x, y)."""
    scale = size / 512
    layer = Image.new("RGBA", image.size, (0, 0, 0, 0))
    pen = ImageDraw.Draw(layer)
    if tile:
        pen.rounded_rectangle(
            (x, y, x + size - 1, y + size - 1), radius=115 * scale, fill=NAVY
        )
    ox = x + 0
    oy = y
    for data, color in ((MARK_TOP, MINT), (MARK_BOTTOM, "#e5fffa")):
        pen.polygon([(ox + px * 16 * scale, oy + py * 16 * scale) for px, py in data], fill=color)
    image.alpha_composite(layer)


def rounded_mask(size, radius):
    mask = Image.new("L", (size[0] * 2, size[1] * 2), 0)
    ImageDraw.Draw(mask).rounded_rectangle(
        (0, 0, size[0] * 2 - 1, size[1] * 2 - 1), radius=radius * 2, fill=255
    )
    return mask.resize(size, Image.LANCZOS)


def vertical_gradient(size, top, bottom):
    width, height = size
    image = Image.new("RGB", size)
    draw = ImageDraw.Draw(image)
    top_rgb = tuple(int(top[i : i + 2], 16) for i in (1, 3, 5))
    bottom_rgb = tuple(int(bottom[i : i + 2], 16) for i in (1, 3, 5))
    for row in range(height):
        t = row / max(1, height - 1)
        color = tuple(round(a + (b - a) * t) for a, b in zip(top_rgb, bottom_rgb))
        draw.line([(0, row), (width, row)], fill=color)
    return image


def make_logo():
    size = 1024
    image = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw_mark(image, 0, 0, size, tile=True)
    image.resize((512, 512), Image.LANCZOS).save(ASSETS / "logo.png")


def make_banner():
    w, h, s = 1280, 400, 2
    W, H = w * s, h * s
    image = vertical_gradient((W, H), "#0a1628", "#12314c").convert("RGBA")

    # Soft glow and concentric arcs behind the screenshot.
    glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    g = ImageDraw.Draw(glow)
    g.ellipse((int(1.00 * W), int(-0.35 * H), int(1.75 * W), int(1.05 * H)), fill=(45, 212, 191, 34))
    glow = glow.filter(ImageFilter.GaussianBlur(90 * s))
    image.alpha_composite(glow)
    arcs = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    a = ImageDraw.Draw(arcs)
    for radius in (330, 430, 530):
        a.ellipse(
            (int(0.72 * W - radius * s), int(0.52 * H - radius * s),
             int(0.72 * W + radius * s), int(0.52 * H + radius * s)),
            outline=(99, 229, 204, 38), width=2 * s,
        )
    image.alpha_composite(arcs)

    # Left: mark, wordmark, tagline and chips.
    mark_size = 84 * s
    draw_mark(image, 62 * s, 84 * s, mark_size, tile=True)
    draw = ImageDraw.Draw(image)
    draw.text((164 * s, 92 * s), "SandVisor", font=bold(82 * s), fill="#ffffff")
    draw.text(
        (64 * s, 212 * s),
        "A focused Windows desktop for Linux virtual machines",
        font=regular(24 * s), fill="#d6e4f2",
    )
    chips = ["QEMU 11.2", "WHPX", "WPF \u00b7 .NET 10", "Alpine Linux lab"]
    x = 64 * s
    y = 276 * s
    for label in chips:
        f = semibold(18 * s)
        tw = draw.textlength(label, font=f)
        pad = 18 * s
        draw.rounded_rectangle(
            (x, y, x + tw + pad * 2, y + 40 * s), radius=20 * s,
            fill=(22, 53, 80, 235), outline=(74, 125, 165, 200), width=1 * s,
        )
        draw.text((x + pad, y + 8 * s), label, font=f, fill="#c9f3ec")
        x += tw + pad * 2 + 12 * s

    # Right: the real Overview screenshot with rounded corners and a soft shadow.
    shot = Image.open(project / "evidence" / "windows-20261230-030820" / "live.png").convert("RGB")
    target_h = 336 * s
    target_w = round(shot.width * target_h / shot.height)
    shot = shot.resize((target_w, target_h), Image.LANCZOS)
    px = W - 60 * s - target_w
    py = (H - target_h) // 2
    shadow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle(
        (px - 4 * s, py + 8 * s, px + target_w + 4 * s, py + target_h + 14 * s),
        radius=18 * s, fill=(0, 0, 0, 150),
    )
    shadow = shadow.filter(ImageFilter.GaussianBlur(18 * s))
    image.alpha_composite(shadow)
    mask = rounded_mask((target_w, target_h), 14 * s)
    image.paste(shot, (px, py), mask)
    ImageDraw.Draw(image).rounded_rectangle(
        (px, py, px + target_w - 1, py + target_h - 1), radius=14 * s,
        outline=(120, 165, 205, 150), width=1 * s,
    )

    image.resize((w, h), Image.LANCZOS).convert("RGB").save(ASSETS / "banner.png")


BENCH = [
    {
        "title": "Time to Linux ready",
        "unit": "s", "lower": True, "decimals": 2,
        "s": (7.80, "6.34\u20138.69"), "v": (21.85, "21.21\u201322.01"),
        "note": "2.80\u00d7 faster from process launch to the Linux READY marker",
    },
    {
        "title": "Resident memory under load",
        "unit": "MiB", "lower": True, "decimals": 1,
        "s": (301.6, "298.2\u2013301.8"), "v": (275.3, "270.1\u2013275.3"),
        "note": "VirtualBox peaks 8.7% lower in sampled working set",
    },
    {
        "title": "Private commit under load",
        "unit": "MiB", "lower": True, "decimals": 1,
        "s": (864.5, "863.8\u2013865.7"), "v": (448.1, "448.0\u2013448.1"),
        "note": "SandVisor reserves 1.93\u00d7 more private bytes",
    },
    {
        "title": "16 MiB fill + verify",
        "unit": "rounds/s", "lower": False, "decimals": 1,
        "s": (132.4, "117.3\u2013139.6"), "v": (76.4, "75.9\u201378.8"),
        "note": "SandVisor completes 1.73\u00d7 more rounds per second",
    },
    {
        "title": "64 MiB read + verify",
        "unit": "MiB/s", "lower": False, "decimals": 1,
        "s": (375.9, "346.5\u2013435.1"), "v": (209.6, "196.4\u2013214.2"),
        "note": "SandVisor verifies 1.79\u00d7 faster from direct guest I/O",
    },
    {
        "title": "Framebuffer fill + submit",
        "unit": "MPix/s", "lower": False, "decimals": 1,
        "s": (111.9, "97.8\u2013187.0"), "v": (183.1, "177.1\u2013191.7"),
        "note": "VirtualBox submits 2D frames 1.64\u00d7 faster (CPU drawing only)",
    },
]


def make_benchmark_chart():
    w, h, s = 1280, 840, 2
    W, H = w * s, h * s
    image = Image.new("RGB", (W, H), "#ffffff")
    d = ImageDraw.Draw(image)

    d.text((56 * s, 38 * s), "SandVisor vs VirtualBox", font=bold(34 * s), fill=NAVY)
    d.text(
        (56 * s, 86 * s),
        "Same Alpine Linux workload on a 16 GB Core Ultra 5 125U laptop \u00b7 1 vCPU \u00b7 384 MiB RAM \u00b7 128 MiB graphics",
        font=regular(17 * s), fill=SUB,
    )
    # Legend
    lx = 856 * s
    ly = 48 * s
    for color, label in ((SAND, "SandVisor / QEMU"), (VBOX, "VirtualBox 7.2.24")):
        d.rounded_rectangle((lx, ly + 5 * s, lx + 14 * s, ly + 19 * s), radius=4 * s, fill=color)
        d.text((lx + 22 * s, ly), label, font=semibold(16 * s), fill=INK)
        lx += 22 * s + d.textlength(label, font=semibold(16 * s)) + 28 * s

    card_w, card_h = 572, 192
    gap = 24
    x0, y0 = 56, 136
    for index, item in enumerate(BENCH):
        col, row = index % 2, index // 2
        cx, cy = x0 + col * (card_w + gap), y0 + row * (card_h + gap)
        d.rounded_rectangle(
            (cx * s, cy * s, (cx + card_w) * s, (cy + card_h) * s), radius=14 * s,
            fill="#f7f9fb", outline="#e2e8f0", width=1 * s,
        )
        d.text((cx * s + 22 * s, cy * s + 16 * s), item["title"], font=bold(19 * s), fill=INK)
        tag = "lower is better" if item["lower"] else "higher is better"
        tf = regular(13 * s)
        tw = d.textlength(tag, font=tf)
        d.text(((cx + card_w) * s - 22 * s - tw, cy * s + 21 * s), tag, font=tf, fill=SUB)

        scale_max = max(item["s"][0], item["v"][0])
        label_x = cx + 22
        bar_x = cx + 110
        bar_max = 300
        value_right = cx + card_w - 22
        for offset, (label, (value, spread), color) in enumerate(
            (("SandVisor", item["s"], SAND), ("VirtualBox", item["v"], VBOX))
        ):
            ry = cy + 78 + offset * 46
            d.text((label_x * s, (ry - 10) * s), label, font=semibold(14 * s), fill=INK)
            d.rounded_rectangle(
                (bar_x * s, (ry - 8) * s, (bar_x + bar_max) * s, (ry + 8) * s),
                radius=8 * s, fill="#e8edf3",
            )
            bw = max(14, round(bar_max * value / scale_max))
            d.rounded_rectangle(
                (bar_x * s, (ry - 8) * s, (bar_x + bw) * s, (ry + 8) * s),
                radius=8 * s, fill=color,
            )
            shown = f"{value:,.{item['decimals']}f} {item['unit']}"
            vf = bold(16 * s)
            d.text((value_right * s - d.textlength(shown, font=vf), (ry - 21) * s), shown, font=vf, fill=INK)
            rf = regular(12 * s)
            d.text(((value_right - 0) * s - d.textlength(spread, font=rf), (ry + 2) * s), spread, font=rf, fill=SUB)

        d.line((cx * s + 22 * s, (cy + 157) * s, (cx + card_w - 22) * s, (cy + 157) * s), fill="#e2e8f0", width=1 * s)
        d.text((cx * s + 22 * s, (cy + 166) * s), item["note"], font=semibold(13 * s), fill=NAVY)

    fy = 780
    d.text(
        (56 * s, fy * s),
        "Median of 4 alternating runs per engine (order VSSVSVVS); value ranges are shown beside each bar. Bars are scaled to the larger median in each card.",
        font=regular(13 * s), fill=SUB,
    )
    d.text(
        (56 * s, (fy + 21) * s),
        "Process counters only and cache, power and Windows scheduling are uncontrolled. CPU drawing is not 3D or gaming throughput. Raw data, definitions and caveats: docs/comparison.md",
        font=regular(13 * s), fill=SUB,
    )
    image.resize((w, h), Image.LANCZOS).save(ASSETS / "benchmark-summary.png")


def copy_screenshots():
    sources = {
        "screenshot-overview.png": project / "evidence" / "windows-20261230-030820" / "live.png",
        "screenshot-console.png": project / "evidence" / "windows-20261230-030820" / "console.png",
        "screenshot-new-machine.png": project / "evidence" / "windows-20261230-030820" / "custom-iso.png",
        "screenshot-snapshots.png": project / "evidence" / "windows-20261230-030820" / "snapshots.png",
        "screenshot-alpine-desktop.png": project / "evidence" / "desktop-setup-verified" / "owner-desktop.png",
    }
    for name, source in sources.items():
        shutil.copyfile(source, ASSETS / name)


if __name__ == "__main__":
    ASSETS.mkdir(parents=True, exist_ok=True)
    make_logo()
    make_banner()
    make_benchmark_chart()
    copy_screenshots()
    for path in sorted(ASSETS.iterdir()):
        print(f"{path.name:34} {path.stat().st_size:>9,} bytes")
