"""Headless BAL-03 paired test. Build a disposable host, leaving the game and TeamChecks untouched."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.etree import ElementTree as ET


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=Path(__file__).resolve().parents[3])
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--workers", type=int, choices=[1, 2], default=1)
    args = parser.parse_args()
    root = args.source.resolve()
    tests = root / "ports/unity/team-tests"
    simulation = root / "ports/unity/Assets/Rubezh/Simulation"
    output = args.output.resolve()
    if output.exists():
        parser.error(f"Refusing to overwrite {output}")
    with tempfile.TemporaryDirectory(prefix="tower-probe-") as work:
        folder = Path(work)
        host = folder / "AlarmProbe.csproj"
        # Link all assets and simulation files from a single snapshot. Only the
        # disposable host receives the guard hook, after ordinary priority checks.
        project = ET.parse(tests / "TeamChecks.csproj")
        ET.SubElement(project.find("PropertyGroup"), "DefineConstants").text = "PUBLIC_TOWER_ALARM"
        for item in project.iter():
            for key in ("Include", "Inputs", "Command"):
                if key in item.attrib:
                    item.set(key, item.get(key).replace("../../../", root.as_posix() + "/")
                             .replace("../", tests.parent.as_posix() + "/"))
        name = "OfflineSkirmish.BotTactics.cs"
        project.find("ItemGroup/Compile").set("Exclude", (simulation / name).as_posix())
        project.write(host)
        source = (simulation / name).read_text(encoding="utf-8-sig")
        marker = "            if (TeamPlay && foe < 0 && TryFieldMove(i, rules, out var fieldMove)) return fieldMove;"
        if source.count(marker) != 1:
            raise RuntimeError("The simulation guard hook changed. Check its priorities before running.")
        extra = ("            if (TeamPlay && foe < 0 && TryPublicAlarm(i, team, rules, out var alarmMove))"
                 " return alarmMove;\n")
        (folder / name).write_text(source.replace(marker, extra + marker), encoding="utf-8")
        for path in [Path(__file__).with_name("PublicTowerAlarm.cs"), tests / "ArenaFixture.cs",
                     tests.parent / "gameplay-tests/Matrix.cs"]:
            shutil.copyfile(path, folder / path.name)
        env = dict(os.environ, DOTNET_PROCESSOR_COUNT=str(args.workers))
        subprocess.run([args.dotnet, "build", str(host), "-c", "Release", "-m:1", "--nologo"],
                       env=env, cwd=folder, check=True)
        subprocess.run([args.dotnet, str(folder / "bin/Release/net8.0/AlarmProbe.dll"),
                        "--tower-alarm", str(output), str(args.workers)], env=env, cwd=folder, check=True)


if __name__ == "__main__":
    main()
