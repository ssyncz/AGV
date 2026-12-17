"""Fix Unity 2020.1.0f1c1 WebGL runtime vs 2020.1.0f1 editor version mismatch.

本机 Unity 编辑器是国际版 2020.1.0f1（revision 2ab9c4179772），但 Unity 官方下载地址
在国内会重定向到 unitychina.cn，下载到的 WebGL Build Support 是 2020.1.0f1c1
（revision 7a56d016043e）。构建出来的 .wasm 运行时把版本号写死为 f1c1，加载由 f1
编辑器生成的 .data 时会报：

    Invalid serialized file version. File: "globalgamemanagers".
    Expected version: 2020.1.0f1c1. Actual version: 2020.1.0f1.

两者是同一代 2020.1.0f1 引擎，仅区域构建号不同。此脚本原地把 wasm 中的 c1 版本/修订号
替换为 f1 的版本/修订号（用 NUL 填充保持文件长度和所有偏移不变），使 WebGL 运行时
与编辑器生成的数据版本一致。

重新打包 WebGL 后如果出现同样错误，重新运行本脚本即可：
    python scripts/patch_webgl_wasm_version.py
"""

from pathlib import Path
import sys


def patch_wasm(wasm_path: Path) -> bool:
    data = bytearray(wasm_path.read_bytes())
    original_size = len(data)

    # 复合字符串：版本 + 修订号；长度不同，使用 NUL 补齐到原始长度。
    composite_pairs = [
        (b"2020.1.0f1c1_7a56d016043e", b"2020.1.0f1_2ab9c4179772"),
        (b"2020.1.0f1c1 (7a56d016043e)", b"2020.1.0f1 (2ab9c4179772)"),
    ]
    replaced = 0
    for old, new in composite_pairs:
        if len(new) > len(old):
            raise RuntimeError(f"replacement longer than original: {old!r} -> {new!r}")
        padded = new + b"\x00" * (len(old) - len(new))
        start = 0
        while True:
            idx = data.find(old, start)
            if idx < 0:
                break
            data[idx:idx + len(old)] = padded
            replaced += 1
            start = idx + len(old)

    # 剩余单独出现的版本号：变长 2 字节，用 NUL 补齐。
    old = b"2020.1.0f1c1"
    new = b"2020.1.0f1\x00\x00"
    start = 0
    while True:
        idx = data.find(old, start)
        if idx < 0:
            break
        data[idx:idx + len(old)] = new
        replaced += 1
        start = idx + len(old)

    if len(data) != original_size:
        raise RuntimeError("internal error: wasm size changed")

    if replaced == 0:
        if b"2020.1.0f1c1" in data:
            raise RuntimeError("found c1 version but could not patch")
        return False

    if b"2020.1.0f1c1" in data or b"7a56d016043e" in data:
        raise RuntimeError("still contains c1 version strings after patch")

    wasm_path.write_bytes(data)
    return True


def main() -> int:
    root = Path(__file__).resolve().parent.parent
    wasm = root / "frontend" / "public" / "unity-twin" / "Build" / "unity-twin.wasm"
    if len(sys.argv) > 1:
        wasm = Path(sys.argv[1])
    if not wasm.is_file():
        print(f"wasm not found: {wasm}")
        return 1
    changed = patch_wasm(wasm)
    print(("patched: " if changed else "already ok: ") + str(wasm))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
