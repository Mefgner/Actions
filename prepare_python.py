"""Prepare the private Python that Setup installs for the intent worker.

python prepare_python.py

Downloads pinned official files, checks their hashes and writes .python/, which build-installer.ps1 packages.
The worker then needs neither Python nor the Visual C++ runtime on the user's computer. A build from source
takes NumPy and ONNX Runtime from the same folder.
"""
import hashlib
import shutil
import urllib.request
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
OUT = HERE / ".python"
CACHE = OUT / "downloads"

# Hashes published by python.org and PyPI. NumPy and ONNX Runtime must match the Python version (cp314).
PYTHON = ("https://www.python.org/ftp/python/3.14.7/python-3.14.7-embed-amd64.zip",
          "d297e5ff019966817ad8502465176139f2d3d840fa4ed84b13bed399a6ab1f15")
NUMPY = ("https://files.pythonhosted.org/packages/a4/73/d2c08231e4fde7e415501fd02c715d96e98599b2d8384445933944152984/"
         "numpy-2.5.3-cp314-cp314-win_amd64.whl",
         "2c25dfa72943e4336ddb6b0ee4277b47a0c85bede0807530ec68103bf58e2c10")
ONNX = ("https://files.pythonhosted.org/packages/da/50/bcc038601b4c044f07925ac11dc04e8ad4bbea87db9b4b3a2ac0823c6ddb/"
        "onnxruntime-1.32.0-cp314-cp314-win_amd64.whl",
        "2b08ee990d00ab2ee129c5e039f7339963335a4d76f5bd22bfb4f896ae1cec0a")
MSVC = ("https://files.pythonhosted.org/packages/57/99/0571bb13baed5596b7b941254a51ed1bb70fa81e6f8d2bac25b104a84aa3/"
        "msvc_runtime-14.51.36231-cp314-cp314-win_amd64.whl",
        "55a017355394fa78f87dbab6967cf2131398671ca0a77f8c97dadfc6c6f3de38")

# onnxruntime needs MSVCP140, which neither Windows nor Python includes. All four come from one version.
MSVC_DLLS = {"vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "msvcp140_1.dll"}
# Whisper runs as its own program, so a voice package keeps a set beside it. ggml also needs OpenMP.
VOICE_DLLS = {"vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "vcomp140.dll"}
UNUSED_FOLDERS = {"tests", "f2py", "include"}
UNUSED_FILES = {".pyi", ".lib", ".h", ".a", ".pyc"}


def fetch(source):
    url, expected = source
    path = CACHE / url.rsplit("/", 1)[1]
    if not path.exists():
        print(f"Downloading {path.name}")
        with urllib.request.urlopen(url, timeout=60) as reply:
            path.write_bytes(reply.read())
    if hashlib.sha256(path.read_bytes()).hexdigest() != expected:
        path.unlink()
        raise SystemExit(f"Wrong hash: {path.name}. The file was removed.")
    return zipfile.ZipFile(path)


def main():
    CACHE.mkdir(parents=True, exist_ok=True)
    runtime, lib, voice = OUT / "runtime", OUT / "lib", OUT / "voice"
    for folder in (runtime, lib, voice):
        shutil.rmtree(folder, ignore_errors=True)
        folder.mkdir()

    with fetch(PYTHON) as archive:
        archive.extractall(runtime)
    with fetch(MSVC) as archive:
        found = {Path(name).name.lower(): name for name in archive.namelist()}
        for folder, names in ((runtime, MSVC_DLLS), (voice, VOICE_DLLS)):
            for name in names:
                (folder / name).write_bytes(archive.read(found[name]))
            (folder / "LICENSE-msvc.txt").write_bytes(archive.read(found["license"]))
    for package in (NUMPY, ONNX):
        with fetch(package) as archive:
            for name in archive.namelist():
                path = Path(name)
                if not name.endswith("/") and not UNUSED_FOLDERS & set(path.parts[:-1]) and path.suffix not in UNUSED_FILES:
                    archive.extract(name, lib)

    for folder in (runtime, lib, voice):
        size = sum(file.stat().st_size for file in folder.rglob("*") if file.is_file())
        print(f"{folder.relative_to(HERE)}: {size / 1e6:.0f} MB")


if __name__ == "__main__":
    main()
