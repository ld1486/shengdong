"""从 assets/app-1024.png 生成全部端图标（仅依赖标准库）。

产物：
  assets/app-256.png、assets/app.ico（Windows 三端 exe 图标，多尺寸）
  安卓 mipmap-mdpi~xxxhdpi（学生端 / 教师端共用同一图标）
  wwwroot/m/icons/icon-192/256/512/1024.png（PWA 与网页）
  ios/Shengdong/.../AppIcon-1024.png（iOS Xcode 工程与 Web Clip）
  ios/MacApp/.../icon_*.png（macOS 学生端 / 教师端共用的 10 个尺寸）

用法：python scripts/make-icons.py
"""

import struct
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SOURCE = ROOT / "assets" / "app-1024.png"
ANDROID_RES = ROOT / "android" / "app" / "src" / "main" / "res"
WEB_ICONS = ROOT / "src" / "Shengdong.Server" / "wwwroot" / "m" / "icons"
DENSITIES = {"mdpi": 48, "hdpi": 72, "xhdpi": 96, "xxhdpi": 144, "xxxhdpi": 192}
ICO_SIZES = (16, 24, 32, 48, 64, 128, 256)
MAC_ICONSET = ROOT / "ios" / "MacApp" / "Assets.xcassets" / "AppIcon.appiconset"
# macOS 的 AppIcon.appiconset 按「点 × 倍数」列 10 个文件，文件名必须和
# ios/MacApp/Assets.xcassets/AppIcon.appiconset/Contents.json 里完全一致。
MAC_ICON_SIZES = (
    ("icon_16x16.png", 16),
    ("icon_16x16@2x.png", 32),
    ("icon_32x32.png", 32),
    ("icon_32x32@2x.png", 64),
    ("icon_128x128.png", 128),
    ("icon_128x128@2x.png", 256),
    ("icon_256x256.png", 256),
    ("icon_256x256@2x.png", 512),
    ("icon_512x512.png", 512),
    ("icon_512x512@2x.png", 1024),
)


def read_png(path):
    data = path.read_bytes()
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise SystemExit(f"不是 PNG: {path}")
    pos, header, idat = 8, None, []
    while pos < len(data):
        length = struct.unpack(">I", data[pos : pos + 4])[0]
        kind = data[pos + 4 : pos + 8]
        chunk = data[pos + 8 : pos + 8 + length]
        if kind == b"IHDR":
            header = chunk
        elif kind == b"IDAT":
            idat.append(chunk)
        pos += 12 + length
    width, height, depth, color_type = struct.unpack(">IIBB", header[:10])
    if depth != 8 or color_type not in (2, 6):
        raise SystemExit(f"暂不支持 depth={depth} colorType={color_type}")
    channels = 4 if color_type == 6 else 3
    raw = zlib.decompress(b"".join(idat))
    stride = width * channels
    pixels = bytearray(width * height * channels)
    offset = 0
    for y in range(height):
        filter_type = raw[offset]
        offset += 1
        row = y * stride
        for x in range(stride):
            value = raw[offset]
            offset += 1
            left = pixels[row + x - channels] if x >= channels else 0
            up = pixels[row - stride + x] if y > 0 else 0
            up_left = pixels[row - stride + x - channels] if (y > 0 and x >= channels) else 0
            if filter_type == 0:
                result = value
            elif filter_type == 1:
                result = value + left
            elif filter_type == 2:
                result = value + up
            elif filter_type == 3:
                result = value + (left + up) // 2
            elif filter_type == 4:
                p = left + up - up_left
                pa, pb, pc = abs(p - left), abs(p - up), abs(p - up_left)
                result = value + (left if pa <= pb and pa <= pc else up if pb <= pc else up_left)
            else:
                raise SystemExit(f"未知过滤器 {filter_type}")
            pixels[row + x] = result & 0xFF
    return width, height, channels, pixels


def resize(source, sw, sh, channels, dw, dh):
    """面积平均缩小，先乘 alpha 再还原，避免边缘发暗。"""
    out = bytearray(dw * dh * 4)
    for dy in range(dh):
        y0 = dy * sh / dh
        y1 = (dy + 1) * sh / dh
        for dx in range(dw):
            x0 = dx * sw / dw
            x1 = (dx + 1) * sw / dw
            r = g = b = a = weight = 0.0
            yi = int(y0)
            while yi < y1 and yi < sh:
                fy = min(y1, yi + 1) - max(y0, yi)
                if fy > 0:
                    xi = int(x0)
                    while xi < x1 and xi < sw:
                        fx = min(x1, xi + 1) - max(x0, xi)
                        if fx > 0:
                            w = fx * fy
                            base = (yi * sw + xi) * channels
                            alpha = source[base + 3] if channels == 4 else 255
                            scale = w * alpha / 255.0
                            r += source[base] * scale
                            g += source[base + 1] * scale
                            b += source[base + 2] * scale
                            a += w * alpha
                            weight += w
                        xi += 1
                yi += 1
            index = (dy * dw + dx) * 4
            if weight == 0:
                continue
            alpha = a / weight
            if alpha <= 0.5:
                out[index : index + 4] = b"\x00\x00\x00\x00"
                continue
            factor = weight * alpha / 255.0
            out[index] = min(255, round(r / factor))
            out[index + 1] = min(255, round(g / factor))
            out[index + 2] = min(255, round(b / factor))
            out[index + 3] = min(255, round(alpha))
    return out


def png_bytes(width, height, rgba):
    raw = bytearray()
    stride = width * 4
    for y in range(height):
        raw.append(0)
        raw.extend(rgba[y * stride : (y + 1) * stride])

    def chunk(kind, payload):
        return (
            struct.pack(">I", len(payload))
            + kind
            + payload
            + struct.pack(">I", zlib.crc32(kind + payload) & 0xFFFFFFFF)
        )

    header = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    return (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", header)
        + chunk(b"IDAT", zlib.compress(bytes(raw), 9))
        + chunk(b"IEND", b"")
    )


def write_png(path, width, height, rgba):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(png_bytes(width, height, rgba))


def write_ico(path, images):
    """images: [(size, png_bytes)]，用 PNG 压缩条目（Vista 及以上支持）。"""
    count = len(images)
    header = struct.pack("<HHH", 0, 1, count)
    offset = 6 + 16 * count
    entries, blobs = bytearray(), bytearray()
    for size, data in images:
        entries += struct.pack(
            "<BBBBHHII",
            0 if size >= 256 else size,
            0 if size >= 256 else size,
            0,
            0,
            1,
            32,
            len(data),
            offset,
        )
        blobs += data
        offset += len(data)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(header + entries + blobs)


def main():
    width, height, channels, pixels = read_png(SOURCE)
    print(f"source {width}x{height} channels={channels}")

    # 1) Windows 256px 位图（登录页/主界面 Logo）
    rgba256 = resize(pixels, width, height, channels, 256, 256)
    write_png(ROOT / "assets" / "app-256.png", 256, 256, rgba256)
    print("  windows 256px -> assets/app-256.png")

    # 2) Windows 多尺寸 ico
    ico_images = []
    for size in ICO_SIZES:
        rgba = resize(pixels, width, height, channels, size, size)
        ico_images.append((size, png_bytes(size, size, rgba)))
    write_ico(ROOT / "assets" / "app.ico", ico_images)
    print(f"  windows ico -> assets/app.ico ({', '.join(str(s) for s in ICO_SIZES)})")

    # 3) 安卓启动图标（学生端与教师端共用）
    for density, size in DENSITIES.items():
        rgba = resize(pixels, width, height, channels, size, size)
        target = ANDROID_RES / f"mipmap-{density}" / "ic_launcher.png"
        write_png(target, size, size, rgba)
        print(f"  android {density:8s} {size:3d}px -> {target.relative_to(ROOT)}")

    # 4) 网页 / PWA / iOS Web Clip
    for size in (192, 256, 512, 1024):
        rgba = resize(pixels, width, height, channels, size, size)
        target = WEB_ICONS / f"icon-{size}.png"
        write_png(target, size, size, rgba)
        print(f"  web     {size:4d}px -> {target.relative_to(ROOT)}")

    # 5) Xcode 工程 AppIcon
    ios_icon = ROOT / "ios" / "Shengdong" / "Assets.xcassets" / "AppIcon.appiconset" / "AppIcon-1024.png"
    if (ROOT / "ios").exists():
        rgba1024 = resize(pixels, width, height, channels, 1024, 1024)
        write_png(ios_icon, 1024, 1024, rgba1024)
        print(f"  ios     1024px -> {ios_icon.relative_to(ROOT)}")

    # 6) macOS 学生端 / 教师端 AppIcon（两端的图标一致，只是显示名与 SDRole 不同）
    #    只在 Lead 建好 ios/MacApp 之后才生成，避免提前造出半套工程目录。
    if (ROOT / "ios" / "MacApp").is_dir():
        cache = {}
        for name, size in MAC_ICON_SIZES:
            if size not in cache:
                cache[size] = resize(pixels, width, height, channels, size, size)
            target = MAC_ICONSET / name
            write_png(target, size, size, cache[size])
            print(f"  macos  {size:4d}px -> {target.relative_to(ROOT)}")
    else:
        print("  跳过 macOS 图标：ios/MacApp 还没建（先有 MacApp 工程再重跑本脚本）")


if __name__ == "__main__":
    main()
