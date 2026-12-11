"""Compiles KhoraLauncher.exe from launcher/KhoraLauncher.cs.

    python tools/build_exe.py --url https://example.org/khora/ --keys public_keys.txt --icon icon.png --out KhoraLauncher.exe

--keys: a text file with two lines "name modulus", the modulus being the 3072-bit public modulus of an RSA key in
hexadecimal (768 characters). The launcher installs nothing but a list signed by one of these two keys.
--url: the address the launcher reads its updates from.
Needs Windows with the .NET Framework 4 (its C# compiler) and Python with Pillow.
"""
import argparse
import os
import subprocess
import sys

from PIL import Image

HERE = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
SOURCE = os.path.join(HERE, "launcher", "KhoraLauncher.cs")
MANIFEST = os.path.join(HERE, "launcher", "KhoraLauncher.manifest")
BACKGROUND = os.path.join(HERE, "launcher", "background.jpg")
CSC = r"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"


def read_keys(path):
    """The two public moduli (hexadecimal) of a file of lines "name modulus"."""
    out = []
    for line in open(path, encoding="ascii"):
        parts = line.split()
        if len(parts) == 2:
            out.append(parts[1].upper())
    if len(out) != 2 or any(len(k) != 768 for k in out):
        sys.exit("%s must hold two 3072-bit moduli" % path)
    return out


def source_for(url, keys):
    """The source as it is compiled: the address of the updates and the two public keys written in it."""
    source = open(SOURCE, encoding="utf-8").read()
    if source.count("@PUBLIC_KEYS@") != 1:
        sys.exit("the place of the public keys was not found in the launcher")
    source = source.replace("@PUBLIC_KEYS@", ", ".join('"%s"' % k for k in keys))
    return source, source.replace("@BASE_URL@", url)


def prepare(work, compiled, icon_png):
    """Writes into work what the compiler reads: the source, and the icon in the two forms the program holds."""
    open(os.path.join(work, "KhoraLauncher.cs"), "w", encoding="utf-8-sig").write(compiled)
    icon = Image.open(icon_png).convert("RGBA")
    icon.resize((128, 128), Image.NEAREST if icon.width < 64 else Image.LANCZOS).save(os.path.join(work, "icon.png"))
    icon.save(os.path.join(work, "icon.ico"), sizes=[(16, 16), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])


def compile_launcher(work, out, *more):
    return subprocess.run([
        CSC, "/nologo", "/target:winexe", "/optimize+", "/platform:anycpu", "/codepage:65001", *more,
        "/out:" + out, "/win32icon:" + os.path.join(work, "icon.ico"),
        "/win32manifest:" + MANIFEST, "/resource:" + os.path.join(work, "icon.png") + ",icon.png",
        "/resource:" + BACKGROUND + ",background.jpg",
        "/r:System.dll", "/r:System.Core.dll", "/r:System.Drawing.dll", "/r:System.Windows.Forms.dll",
        "/r:System.Web.Extensions.dll", "/r:Microsoft.VisualBasic.dll", "/r:System.Numerics.dll",
        "/r:" + os.path.join(os.path.dirname(CSC), "WPF", "PresentationCore.dll"), "/r:" + os.path.join(os.path.dirname(CSC), "WPF", "WindowsBase.dll"),
        "/r:" + os.path.join(os.path.dirname(CSC), "System.Xaml.dll"),
        os.path.join(work, "KhoraLauncher.cs"),
    ], capture_output=True, text=True, encoding="cp850", errors="replace")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--url", required=True, help="address the launcher reads its updates from")
    parser.add_argument("--keys", required=True, help="file of the two public keys")
    parser.add_argument("--icon", required=True, help="picture of the icon (png)")
    parser.add_argument("--out", default="KhoraLauncher.exe")
    args = parser.parse_args()
    url = args.url if args.url.endswith("/") else args.url + "/"
    import tempfile
    with tempfile.TemporaryDirectory() as work:
        prepare(work, source_for(url, read_keys(args.keys))[1], args.icon)
        result = compile_launcher(work, os.path.abspath(args.out))
    if result.returncode != 0:
        sys.exit("launcher did not compile:\n" + result.stdout + result.stderr)
    print(os.path.abspath(args.out))


if __name__ == "__main__":
    main()
