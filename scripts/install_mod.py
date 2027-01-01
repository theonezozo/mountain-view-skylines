#!/usr/bin/env python3
"""Install only this local mod, preserving every existing settings entry and save."""
import argparse
import io
import shutil
import struct
import subprocess
from datetime import datetime
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DATA = Path.home() / "Library/Application Support/Colossal Order/Cities_Skylines"
MOD = DATA / "Addons/Mods/MountainViewRecreation"
SOAKS = ("crime", "airport", "metro")
# Outside this range the importer logs "Unknown request" and leaves request.txt pending (CrimeSampleFrames, a uint).
MIN_FRAMES, MAX_FRAMES = 4096, 2**32 - 1


def read_string(stream):
    length = shift = 0
    while True:
        byte = stream.read(1)[0]
        length |= (byte & 127) << shift
        if byte < 128:
            break
        shift += 7
    return stream.read(length).decode("utf-8")


def write_string(value):
    raw = value.encode("utf-8")
    length, prefix = len(raw), bytearray()
    while length >= 128:
        prefix.append((length & 127) | 128)
        length >>= 7
    prefix.append(length)
    return bytes(prefix) + raw


def mono_hash(value):
    result = 0
    for code in struct.unpack("<" + "H" * (len(value.encode("utf-16le")) // 2), value.encode("utf-16le")):
        result = (result * 31 + code) & 0xFFFFFFFF
    return result if result < 2**31 else result - 2**32


def enable_mod(path, mod):
    original = path.read_bytes()
    stream = io.BytesIO(original)
    if stream.read(6) != b"CGSF\x04\x00":
        raise ValueError("Unrecognized settings format; enable the mod through Content Manager instead")
    count = struct.unpack("<i", stream.read(4))[0]
    for _ in range(count):
        read_string(stream)
        stream.read(4)
    bool_start = stream.tell()
    count = struct.unpack("<i", stream.read(4))[0]
    entries = []
    for _ in range(count):
        name = read_string(stream)
        entries.append((name, stream.read(1)))
    bool_end = stream.tell()
    key = mod.name + str(mono_hash(str(mod))) + ".enabled"
    replaced = False
    for index, (name, value) in enumerate(entries):
        if name == key:
            entries[index] = (name, b"\x01")
            replaced = True
    if not replaced:
        entries.append((key, b"\x01"))
    payload = struct.pack("<i", len(entries))
    payload += b"".join(write_string(name) + value for name, value in entries)
    modified = original[:bool_start] + payload + original[bool_end:]
    if modified != original:
        backup = ROOT / "build" / ("userGameState-" + datetime.now().strftime("%Y%m%d-%H%M%S-%f") + ".cgs")
        backup.parent.mkdir(parents=True, exist_ok=True)
        backup.write_bytes(original)
        temporary = path.with_suffix(".mountainview.tmp")
        temporary.write_bytes(modified)
        temporary.replace(path)
        print(f"Enabled only {key}; settings backup: {backup}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--request", choices=("probe", "build", "verify", "repair", "terrain", "audit", "lots", "integrate", "settle", "diagnose", "crime", "airport", "metro"))
    parser.add_argument("--frames", type=int, help="soak length in simulation frames (crime, airport and metro requests only)")
    args = parser.parse_args()
    if args.frames is not None and args.request not in SOAKS:
        parser.error("--frames only applies to --request crime, airport or metro")
    if args.frames is not None and not MIN_FRAMES <= args.frames <= MAX_FRAMES:
        parser.error(f"--frames must be from {MIN_FRAMES} to {MAX_FRAMES}; the importer refuses any other length "
                     "and leaves the request pending")
    running = subprocess.run(["pgrep", "-x", "Cities"], capture_output=True)
    if running.returncode == 0:
        raise RuntimeError("Quit Cities: Skylines before installing or enabling this mod")
    request = MOD / "request.txt"
    if request.exists():
        raise RuntimeError("A request is already pending; it runs at the next game start, so nothing is installed or "
                           "queued until it has run or been removed")
    MOD.mkdir(parents=True, exist_ok=True)
    shutil.copy2(ROOT / "build/MountainViewRecreation.dll", MOD)
    for filename in ("city.xml", "terrain.raw", "zoning.raw", "zone-target.raw"):
        source = ROOT / "data" / filename
        if source.exists():
            shutil.copy2(source, MOD)
    enable_mod(DATA / "userGameState.cgs", MOD)
    if args.request:
        request.write_text(args.request + (f":{args.frames}" if args.frames is not None else "") + "\n")
    print(f"Installed: {MOD}")


if __name__ == "__main__":
    main()
