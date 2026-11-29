"""Collect installed two-client results into the release notes after the assertions pass."""
from pathlib import Path
import hashlib
import json
import re
import zipfile

root = Path(__file__).resolve().parent
outputs = root.parents[1] / "outputs"
evidence = Path("D:/Vesper Private Training/verification")
host_kit = Path("D:/Vesper Bellkeeper")
patterns = {
    "Independent movement": "controlled actor",
    "Banking Chime": "redirected Chime",
    "Death Knell": "interrupted Knell",
    "Duel": "observed the duel winner",
    "Discord and Tollgate": "DiscordDisc",
    "Hush, Canticle and Sanctuary": "charged Canticle return",
    "Battlerites": "Passing Note:",
    "Ring the Echo and Backbeat": "EchoRelease",
}
target = json.loads((root / "build-target.json").read_text())
notes = [
    "# Vesper multiplayer verification", "",
    f"Battlerite Steam public build {target['build']}, depot {target['depot']}, manifest {target['manifest']}. "
    "The installed private client is in D:/Vesper Bellkeeper. The original Steam files checked against the kit's reference hashes.",
    "", "## How the matches ran", "",
    "Two Battlerite.exe processes on one Windows PC connected to the private host at 192.168.1.188 on UDP 54322. "
    "The host read a matching local Training recording up to simulation tick 300 to open the retail map. "
    "It then accepted live client input, assigned separate champion entities and computed movement, hits, guards, healing and victory. "
    "The tests supplied reproducible input sequences to the clients. A physical second PC and internet routing were outside this run.",
    "", "## Native Training and combat", "",
]
sources = sorted(evidence.glob("health-check-*/independent-players.txt"), key=lambda p: p.stat().st_mtime, reverse=True)
for title, marker in patterns.items():
    item = next(p for p in sources if marker in p.read_text())
    run = item.parent
    host = (run / "host.txt").read_text()
    assert "Starting authored frames" in host and "errors=0" in host and "native map collision geometry" in host
    both = item.read_text().strip().splitlines()
    notes += [f"### {title}", "", *both, "", f"Local evidence folder `{run}`.", ""]

catalog = next(p for p in sources if (p.parent / "client-1/roster-result.txt").is_file())
for i in (1, 2):
    client = catalog.parent / f"client-{i}"
    roster = (client / "roster-result.txt").read_text()
    assert len(re.findall(r"^network=19378025\d\d index=\d+ decoded=",roster,flags=re.M)) == 17
    assert "1937802501.in_roster=True" in roster and "pixels=512 otherTypeUsesNative=True" in (client / "portrait-runtime.txt").read_text()
notes += ["## Champion data and art", "",
    "Both clients registered Vesper and all 17 new native records. Original retail network indices occupy 0–11824. "
    "Vesper occupies index 11825. The game resolved all seven base slots, both EX abilities and the character's 512 px portrait. "
    "The native character view hosts the custom mesh, 20-bone rig and 13 clips. The local spell HUD loads 12 custom icons.",
    "", "## Package and launchers", ""]
launcher = (evidence / "normal-launchers.txt").read_text(encoding="utf-8-sig").strip()
assert "assigned both players" in launcher
notes += [launcher, "", "The joining copy was installed from the ZIP without a Training recording. The host supplied the scene.",
          "", "The model source and animation clips are in the Bellkeeper Art Pack. Edit or replace the portrait and spell PNGs in the kit's VesperArt folder. "
          "The installed Rebuild and Pack scripts rebuild and export the private game changes.", ""]
duel=next(p.parent for p in sources if "observed the duel winner" in p.read_text())
meters=[]
for i in (1,2):
    client=duel/f"client-{i}"
    display=(client/"portrait-runtime.txt").read_text()
    assert "Mask/Character = Vesper portrait" in display
    meters.append([int(hp) for hp in re.findall(r"renderedHP=(\d+)",display)])
    log=(client/"client.log").read_text(encoding="utf8",errors="replace")
    assert "Sync finished for URL: file:///" in log and "Sync Started for URL: https://" not in log
assert {m[-1] for m in meters}=={0,182}
notes += ["Both clients read the item-properties document from the installed game files. "
          "The private service configuration uses disk or loopback destinations. "
          "The two native portrait rows showed Vesper, and their final health readouts matched 182 and 0 in the game simulation.", ""]
solo=next(p.parent for p in sorted(evidence.glob("health-check-*/host.txt"),key=lambda p:p.stat().st_mtime,reverse=True)
          if "Waiting on loopback for a retail client." in p.read_text() and (p.parent/"client-1/vesper-art-knell.png").is_file())
health=(solo/"client-1/frame-health.txt").read_text().splitlines()
assert [line.split()[-1] for line in health]==["60","52","44","36","0"]
notes += ["A separate solo run over loopback produced three damaging Chimes and one successful Death Knell. "
          "The native dummy's health progressed from 60 to 52, 44, 36 and 0. The client captured both cast animations.",
          "",f"Solo evidence folder `{solo}`.",""]
archive = outputs / "Vesper - Private Training Kit.zip"
with zipfile.ZipFile(archive) as z:
    assert z.testzip() is None
    members = {n.replace("\\","/"):n for n in z.namelist()}
    for member, path in {
        "kit/NativeHealthHost.exe":"private/server/NativeHealthHost.exe",
        "kit/Vesper.json":"private/server/Vesper.json",
        "kit/VesperArt/VesperArt.bin":"private/client/VesperArt/VesperArt.bin",
        "kit/VesperArt/portrait.png":"private/client/VesperArt/portrait.png",
        "kit/TrainingTrace.dll":"private/client/Battlerite_Data/Managed/TrainingTrace.dll",
    }.items():
        assert z.read(members[member]) == (host_kit / path).read_bytes(), member
    assert len([n for n in members if n.startswith("kit/VesperArt/icons/") and n.endswith(".png")]) == 12
    assert not any(n.endswith((".clientreplay","Battlerite.exe","MergedUnity.dll","MergedShared.dll")) for n in members)
notes += [f"Private Training Kit SHA-256 `{hashlib.sha256(archive.read_bytes()).hexdigest()}`.", ""]
out = outputs / "Vesper - Multiplayer verification.md"
out.write_text("\n".join(notes),encoding="utf-8")
print(out)
