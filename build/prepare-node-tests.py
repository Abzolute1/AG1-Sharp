"""Prepare the three Windows Node fixtures for offline AppContainer tests.

Run this before the gate. Nothing is installed, put on the user PATH, or
bundled with AG1. Only the third fixture needs the Visual C++ 2022 tools.
"""
import argparse
import hashlib
import os
from pathlib import Path, PurePosixPath
import shutil
import subprocess
import sys
import tarfile
import tempfile
import zipfile


ROOT = Path(__file__).resolve().parents[1]
TOOLS = ROOT / "artifacts" / "dev-toolchains"
BACKPORT = TOOLS / "node-v22.17.1-libuv-localpipe"
SOURCE = "node-v22.17.1"
PATCH = "2cadaa40167050baf7c6905ac897e6fb57afb2c6"
# https://nodejs.org/dist/v<version>/SHASUMS256.txt
OFFICIAL = (
    ("22.17.0", "nodejs", "721ab118a3aac8584348b132767eadf51379e0616f0db802cc1e66d7f0d98f85",
     "39d45b5933f339d3ebdebd76474893dab5d7da1038920f65cf5bbcf0f20f3636"),
    ("26.14.0", "nodejs-v26.14.0", "3a86e25cddbf8d669289f91130c59ba6b0d4a0f4726a5a1d85f26ea50806920c",
     "14c768f33959dd5678c37be4d8c31784f6821dedd3b7fe49831858d6d1345623"),
)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def check(path, expected):
    if digest(path) != expected:
        raise ValueError(f"Unexpected SHA-256 for {path.name}")


def download(url, destination, expected):
    if not destination.exists():
        # Use the Windows trust store and TLS implementation for both origins. Ignore
        # user curl configuration and verify the pinned digest before extraction.
        curl = Path(os.environ["SystemRoot"]) / "System32/curl.exe"
        subprocess.run([str(curl), "--disable", "--fail", "--silent", "--show-error",
                        "--location", "--proto", "=https", "--proto-redir", "=https",
                        "--retry", "3", "--max-time", "240", "--output", str(destination), url],
                       check=True)
    check(destination, expected)
    print(f"Verified {destination.name}", flush=True)


def target(folder, relative):
    result = folder / relative
    if not result.resolve().is_relative_to(TOOLS.resolve()) or result.is_symlink() or result.is_junction():
        raise ValueError("Unexpected test tool path")
    result.parent.mkdir(parents=True, exist_ok=True)
    return result


def unpack_stock(version, name, archive_hash, exe_hash, scratch):
    base = f"node-v{version}-win-x64"
    archive = scratch / (base + ".zip")
    download(f"https://nodejs.org/dist/v{version}/{base}.zip", archive, archive_hash)
    folder = TOOLS / name
    with zipfile.ZipFile(archive) as bundle:
        for member in bundle.infolist():
            if member.is_dir():
                continue
            path = PurePosixPath(member.filename).relative_to(base)
            if ".." in path.parts:
                raise ValueError("Bad path in Node ZIP")
            # The npm tests use the full 22.17.0 distribution only.
            if name != "nodejs" and path.as_posix() not in {"node.exe", "LICENSE"}:
                continue
            destination = target(folder, path)
            with bundle.open(member) as data:
                if destination.exists():
                    check(destination, hashlib.file_digest(data, "sha256").hexdigest())
                else:
                    with destination.open("xb") as output:
                        shutil.copyfileobj(data, output)
    check(folder / "node.exe", exe_hash)


def sources(bundle):
    for member in bundle:
        path = PurePosixPath(member.name)
        if not path.parts or path.parts[0] != SOURCE or ".." in path.parts:
            raise ValueError("Unexpected Node source archive path")
        # Node's test tree contains links. A release build needs no links.
        if member.isfile() or member.isdir():
            yield member


def build_backport(scratch):
    archive = scratch / (SOURCE + ".tar.xz")
    download("https://nodejs.org/dist/v22.17.1/node-v22.17.1.tar.xz", archive,
             "327415fd76fcebb98133bf56e2d90e3ac048b038fac2676f03b6db91074575b9")
    patch = scratch / "uv.patch"
    download(f"https://github.com/libuv/libuv/commit/{PATCH}.patch", patch,
             "69c9776d5d93346620e71019ad8931e949427d06d4dca1213f3f517af9027327")
    with tarfile.open(archive, mode="r|xz") as bundle:
        bundle.extractall(scratch, members=sources(bundle), filter="data")

    tree = scratch / SOURCE
    pipe = tree / "deps/uv/src/win/pipe.c"
    check(pipe, "4d370ce0bc10f8ae429f8acb2c7688d74b753e0177f347f5f3d337647e77ca38")
    # Apply only libuv's AppContainer compatibility change. Check the result
    # before running the upstream toolchain. The source is outside the checkout.
    env = dict(os.environ, GIT_CEILING_DIRECTORIES=str(scratch))
    subprocess.run(["git", "apply", "--include=deps/uv/src/win/pipe.c",
                    "--directory=deps/uv", str(patch)], check=True, cwd=tree, env=env)
    check(pipe, "c8b65a96d5a8e8b7764730c7bbdc2a678227901ce8b467f1605803874f5590c8")
    env["PATH"] = str(Path(sys.executable).parent) + os.pathsep + env["PATH"]
    env["msbuild_args"] = "/p:CL_MPCount=3 /p:UseMultiToolTask=true /p:EnforceProcessCountAcrossBuilds=true"
    subprocess.run([str(Path(os.environ["SystemRoot"]) / "System32/cmd.exe"),
                    "/d", "/c", "vcbuild.bat", "x64", "vs2022", "without-intl",
                    "no-cctest", "openssl-no-asm", "nosnapshot", "nonpm", "nocorepack"],
                   check=True, cwd=tree, env=env)
    for filename in ["LICENSE", "node.exe"]:
        source = tree / filename if filename == "LICENSE" else tree / "out/Release" / filename
        with source.open("rb") as data, target(BACKPORT, filename).open("xb") as output:
            shutil.copyfileobj(data, output)
    target(BACKPORT, "SHA256SUMS.txt").write_text(receipt(), encoding="ascii")


def receipt():
    files = [Path(__file__), BACKPORT / "node.exe", BACKPORT / "LICENSE"]
    return "".join(f"{digest(file)}  {file.name}\n" for file in files)


def verify_backport():
    if target(BACKPORT, "SHA256SUMS.txt").read_text(encoding="ascii") != receipt():
        raise ValueError("The cached Node fixture does not match the build recipe or files")
    print("Verified test-only Node 22.17.1 and libuv patch " + PATCH, flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--part", choices=("all", "stock", "backport", "verify"), default="all")
    part = parser.parse_args().part
    if sys.platform != "win32" or sys.version_info < (3, 12):
        parser.error("Use Python 3.12 on Windows x64.")
    if not TOOLS.resolve().is_relative_to(ROOT) or TOOLS.is_symlink() or TOOLS.is_junction():
        raise ValueError("Unexpected test tools directory")
    if part == "verify":
        verify_backport()
        return

    with tempfile.TemporaryDirectory(prefix="ag1node-") as directory:
        scratch = Path(directory).resolve()
        if scratch.parent != Path(tempfile.gettempdir()).resolve():
            raise ValueError("Unexpected test build directory")
        if part in ("stock", "all"):
            for spec in OFFICIAL:
                unpack_stock(*spec, scratch)
        if part in ("backport", "all"):
            if not BACKPORT.exists():
                build_backport(scratch)
            verify_backport()


if __name__ == "__main__":
    main()
