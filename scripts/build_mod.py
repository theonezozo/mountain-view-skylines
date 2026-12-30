#!/usr/bin/env python3
"""Compile against the user's installed game; no game assemblies are redistributed."""
import os
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
GAME = Path.home() / "Library/Application Support/Steam/steamapps/common/Cities_Skylines/Cities.app"
MANAGED = GAME / "Contents/Resources/Data/Managed"


def main():
    dotnet = ROOT / ".tools/dotnet/dotnet"
    compilers = list((ROOT / ".tools/dotnet/sdk").glob("*/Roslyn/bincore/csc.dll"))
    if not compilers:
        raise RuntimeError("Install the local .NET 8 SDK into .tools/dotnet first")
    output = ROOT / "build/MountainViewRecreation.dll"
    output.parent.mkdir(exist_ok=True)
    references = [
        "mscorlib", "System", "System.Core", "System.Xml", "UnityEngine",
        "ColossalManaged", "ICities", "Assembly-CSharp",
    ]
    command = [
        str(dotnet), str(sorted(compilers)[-1]), "/noconfig", "/nostdlib+",
        "/target:library", "/langversion:5", "/optimize+", "/nologo",
        f"/out:{output}",
    ]
    command.extend(f"/reference:{MANAGED / (name + '.dll')}" for name in references)
    command.extend(str(path) for path in sorted((ROOT / "mod").glob("*.cs")))
    subprocess.run(command, check=True, env={
        **os.environ, "DOTNET_ROOT": str(dotnet.parent), "DOTNET_CLI_TELEMETRY_OPTOUT": "1",
    })
    print(f"Built {output}")


if __name__ == "__main__":
    main()
