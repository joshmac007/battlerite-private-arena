"""Export a compact result from a completed two-client private Training check."""
from pathlib import Path
import re
import shutil
import sys

run=Path(sys.argv[1])
out=Path(__file__).resolve().parents[2]/"outputs"
host=(run/"host.txt").read_text()
assert "Connected peers: 2" in host and "Recorded bootstrap ended at tick 300" in host
assert "errors=0" in host and host.count("Chime hit peer=")==3 and host.count("Chime miss peer=")==1
assert host.count("Death Knell unprimed")==1 and host.count("Death Knell detonated")==1
assert "actor={ Id: 200 Gen: 1} hover={ Id: 201 Gen: 1}" in host
report=["Vesper in native private Training | Steam build 25058153", "",
        "Two retail client processes connected to 127.0.0.1:54322. A local recording supplied the Training world through tick 300. The host then generated the champion, dummy, player assignment and combat updates.",
        "One client simulated ability inputs through GameClient.SetInput. Both clients shared the same player identity.",
        "", "Server combat events"]
report.extend(x for x in host.splitlines() if re.match(r"Chime (cast|hit|miss)|Death Knell",x))
for i in (1,2):
    client=run/("client-"+str(i))
    assert "entity=200/1 type=1937802501" in (client/"actor-schema.txt").read_text()
    assert "value=Vesper" in (client/"user-schema.txt").read_text()
    assert "distance=4" in (client/"training-positions.txt").read_text()
    health=(client/"frame-health.txt").read_text().splitlines()
    assert [s.split()[1:] for s in health]==[["201/1",n] for n in ["60","52","44","36","0"]]
    assert "To: FullscreenGameplay" in (client/"client.log").read_text(errors="replace")
    report += ["",f"Client {i} controlled Vesper 200/1, four units from dummy 201/1."]
    report += [f"  Sample {s.split()[0]}    Dummy HP {s.split()[2]}" for s in health]
    presentation=(client/"art-runtime.txt").read_text()
    assert re.search(r"bound actor=200/1 .*originalRenderers=[1-9]\d* meshes=15 bones=20 clips=13 icons=12",presentation)
    assert len(re.findall(r"cue=Chime .*clip=Chime$",presentation,re.M))==4
    assert "clip=Death Knell" in presentation and "marks=3 clip=" in presentation
    report.extend(line for line in presentation.splitlines() if line.startswith(("bound actor=", "native attachments updated", "cue=")))
report += ["","Each client displayed Vesper’s original model over the controlled actor, with Chime, Death Knell and three Resonance pips in a custom HUD. The host accepted the two casts and triggered their animations and spell effects. The remaining ability animations are art assets. Free movement, independently controlled players and a match with friends remain unverified.",
           "The match connection used loopback. The retail client can contact its usual online services during startup."]
(out/"Vesper - Native Training combat results.txt").write_text("\n".join(report)+"\n",encoding="utf-8-sig")
shutil.copyfile(run/"client-1/vesper-aimed-hit.png",out/"Vesper - Native Training combat.png")
