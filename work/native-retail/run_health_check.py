from pathlib import Path
import shutil
import re
import struct
import subprocess
import sys
import time
import uuid
import check_player_motion

root = Path(__file__).resolve().parent
qa = root / "qa-client"
service = root.parent / "training-lab/skynet/Battlerite Server Emulator/bin/Debug"
compiler = root.parent / "training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe"
evidence=Path(sys.argv[sys.argv.index("--evidence-dir")+1]) if "--evidence-dir" in sys.argv else root
evidence.mkdir(exist_ok=True,parents=True)
run = evidence / ("health-check-" + uuid.uuid4().hex)
run.mkdir()
binary = service / "NativeHealthHost.exe"
installed="--installed" in sys.argv
if installed:
    install=Path(sys.argv[sys.argv.index("--installed")+1]).resolve()/"private"
    qa,service=install/"client",install/"server"
    binary=service/"NativeHealthHost.exe"
else:
    hostfiles=["TrainingReferenceHost","PrivateRoomStatus","PrivateInputEdges","NativeTrainingInput","NativeTrainingFrames","NativeVesperCombat","NativeVesperPlayers","VesperCue"]
    if (root/"NativeVesperSupport.cs").is_file():
        hostfiles.extend(["NativeVesperSupport","NativeSparringDummy","NativeVesperDuel"])
    hostfiles.extend(f.stem for f in sorted(root.glob("NativeIllaoi*.cs")))
    subprocess.run([str(compiler), "/nologo", "/optimize+", "/r:" + str(service / "[SKYNET] Battlerite Server Emulator.exe"),
                    "/r:" + str(service/"MergedUnity.dll"), "/r:" + str(service/"MergedShared.dll"), "/out:" + str(binary),
                    "/r:System.Web.Extensions.dll", *[str(root/(name+".cs")) for name in hostfiles]],check=True)
walk = "--check-players" in sys.argv[1:]
bank = "--check-bank" in sys.argv[1:]
offense = next((s for s in ("echo","gate","duel","knell","illaoi","illaoi-kit","illaoi-landing","illaoi-flow","illaoi-movement","illaoi-spirit","illaoi-vessel","illaoi-readability") if "--check-"+s in sys.argv[1:]),None)
support_drill="--check-support" in sys.argv[1:]
rite_drill="--check-rites" in sys.argv[1:]
paired = walk or bank or bool(offense) or support_drill or rite_drill
address=sys.argv[sys.argv.index("--address")+1] if "--address" in sys.argv else "127.0.0.1"
duo = "--play-duo" in sys.argv[1:]
manual = duo or "--play" in sys.argv[1:]
cast = manual or paired or "--cast" in sys.argv[1:]
private = manual or paired or "--spawn" in sys.argv[1:]
check_art = "--check-art" in sys.argv[1:]
if check_art and (manual or not cast or not private):
    raise SystemExit("--check-art requires --cast --spawn")
def verify_presentation(dest):
    events=(dest/"art-runtime.txt").read_text().splitlines()
    binds=[line for line in events if line.startswith("bound actor=200/1 ")]
    assert any(re.search(r"originalRenderers=[1-9]\d* meshes=[1-9]\d* bones=[1-9]\d* clips=13 icons=12(?: champion=Vesper)?$",line) for line in binds), events
    visible_parts=[int(match.group(1)) for line in events for match in re.finditer(r"originalRenderers=(\d+)",line)]
    assert max(visible_parts)>=5,events
    assert not any(line.startswith("presentation error=") for line in events), events
    for kind,clip,count in [("Chime","Chime",4),("Knell","Death Knell",1)]:
        assert sum(line.startswith(f"cue={kind} actor=200/1 ") and line.endswith(" clip="+clip) for line in events)==count,events
    marks=[int(re.search(r" marks=(\d+)",line).group(1)) for line in events if line.startswith("cue=Mark ")]
    assert marks==[1,2,3] and sum(line.startswith("cue=Unprimed ") for line in events)==1,events
    for image in ["vesper-art-chime.png","vesper-art-knell.png"]:
        screenshot=(dest/image).read_bytes()
        assert screenshot.startswith(b"\x89PNG\r\n\x1a\n") and len(screenshot)>8192,image
def stock_index(type_id):
    data=(qa/"Battlerite/NetworkStructure.bin").read_bytes()
    version,count=struct.unpack_from("<ii",data)
    assert version==1 and count in ((11842,11845,11856) if installed else (11825,))
    if offense=="illaoi":assert count in (11845,11856)
    if offense in ("illaoi-kit","illaoi-landing","illaoi-flow","illaoi-movement","illaoi-spirit","illaoi-vessel","illaoi-readability"):assert count==11856
    offset=8
    ids=[]
    for _ in range(count):
        bits, value=struct.unpack_from("<ii",data,offset)
        ids.append(value)
        offset+=4+(bits+7)//8
    return sorted(ids,key=lambda value:(1937802501<=value<=1937802531,value)).index(type_id)
clients = 2 if duo or paired or (not manual and "--single" not in sys.argv[1:] and (cast or "--two" in sys.argv[1:])) else 1
print(run, flush=True)
with (run/"host.txt").open("w") as log, (run/"host.err").open("w") as err:
    mode = "--play-vesper" if manual else "--check-cast" if cast else "--check-health-two" if clients==2 else "--check-health"
    recording=service/"Training.clientreplay" if installed else qa/"Battlerite/ClientReplays/261126-032744.clientreplay"
    kit=service/"Vesper.json" if installed else root.parent.parent/"outputs/Vesper.json"
    options=[]
    if offense in ("illaoi","illaoi-kit","illaoi-landing","illaoi-flow","illaoi-movement","illaoi-spirit","illaoi-vessel","illaoi-readability"):
        options.extend(["--illaoi-duel","--rites-2","Quickstep"])
        if offense in ("illaoi-kit","illaoi-vessel","illaoi-readability"):
            options.extend(["--rites-1","Long Reach,Riptide,Stoneheart,Aftershock","--refill-training-energy","100","--kit-drill-start",str(run/"walk-start.txt")])
        elif offense=="illaoi-landing":
            options.extend(["--rites-1","Riptide"])
        elif offense in ("illaoi-flow","illaoi-movement","illaoi-spirit","illaoi-vessel","illaoi-readability"):
            options.extend(["--kit-drill-start",str(run/"walk-start.txt")])
    elif offense or support_drill or rite_drill:
        options.extend(["--rites-1","Long Memory,Passing Note" if rite_drill else "Aftertone","--rites-2","Quickstep"])
    if support_drill or rite_drill:
        options.extend(["--sparring-from",str(run/"walk-start.txt"),"--refill-training-energy","25" if rite_drill else "50"])
    if offense=="duel": options.append("--duel")
    if address!="127.0.0.1":options.extend(["--listen",address])
    links = {}
    host = subprocess.Popen([str(binary), str(recording), mode] + ([str(kit)] if cast else []) + (["--spawn-vesper",str(stock_index(402645651))] if private else []) + (["--single"] if clients==1 else []) + (["--check-art"] if check_art or paired else []) + (["--independent"] if duo or paired else []) + options,
                            cwd=service, stdout=log, stderr=err, creationflags=subprocess.CREATE_NO_WINDOW)
    games = []
    try:
        for _ in range(60):
            if host.poll() is not None: raise RuntimeError((run/"host.err").read_text())
            if "Waiting " in (run/"host.txt").read_text(): break
            time.sleep(.2)
        else: raise RuntimeError("Host did not become ready")
        if "--simulate-friend-link" in sys.argv or "--simulate-both-links" in sys.argv:
            if clients!=2: raise ValueError("The friend-link test needs two clients")
            from qa_friend_link import FriendLink
            links[1]=FriendLink(address,run/"friend-link.json")
            if "--simulate-both-links" in sys.argv:
                links[0]=FriendLink(address,run/"host-player-link.json")
        for index in range(clients):
            guest_link=links.get(index)
            connect_address="127.0.0.1" if guest_link else address
            connect_port=str(guest_link.port) if guest_link else "54322"
            dest = run / ("client-" + str(index+1))
            dest.mkdir()
            profile = dest / "Battlerite"
            seat_client=Path(sys.argv[sys.argv.index("--client-install")+1]).resolve()/"private/client" if installed and "--client-install" in sys.argv else qa
            if installed and index==1 and "--join-install" in sys.argv:
                seat_client=Path(sys.argv[sys.argv.index("--join-install")+1]).resolve()/"private/client"
            shutil.copytree(root/"kit-test/client/VesperPrivate" if private and not installed else seat_client/"Battlerite", profile, ignore=shutil.ignore_patterns("ClientReplays","cache"))
            games.append(subprocess.Popen([str(seat_client/"Battlerite.exe"), "-autoConn", "-gameIp", connect_address, "-gamePort", connect_port,
                         "-wireResultDir", str(dest), "-gamedatapath", str(profile),
                         "-screen-fullscreen", "0", "-screen-width", "960", "-screen-height", "540",
                         "-logFile", str(dest/"client.log")] + (["-privateReadabilityReview"] if "--hide-labels" in sys.argv else []) + ([] if manual else ["-profileTrainingWire"]) + (["-simulateVesperInput"] if cast and not paired and not manual and index == 0 else []) + (["-vesperTrainingProfile"] if private else []) + (["-simulateVesperWalk"] if walk else []) + (["-simulateVesperBank"] if bank else []) + (["-waitForVesperArt"] if check_art else []) + (["-simulateVesperOffense",offense] if offense else []) + (["-simulateVesperSupport"] if support_drill else []) + (["-simulateVesperRites"] if rite_drill else []) + (["-captureRemoteVesper"] if "--screenshot" in sys.argv else []) + (["-sampleVesperRoster","-checkPrivateRegistry"] if "--catalog" in sys.argv else []),cwd=seat_client))
            print("Client",index+1,"PID",games[-1].pid,flush=True)
        if manual:
            print("Aim at the dummy and tap primary fire three times. Press your ultimate key to use Death Knell. Close Battlerite to finish.",flush=True)
            while host.poll() is None and games[0].poll() is None:
                time.sleep(.5)
            sys.exit(host.returncode or 0)
        if check_art:
            for _ in range(500):
                logs=[run/f"client-{i+1}"/"art-runtime.txt" for i in range(clients)]
                if all(log.exists() and "bound actor=200/1 " in log.read_text() for log in logs):
                    (run/"art-ready").touch()
                    break
                if host.poll() is not None:
                    break
                time.sleep(.2)
        if paired:
            for _ in range(450):
                tracks=[check_player_motion.samples(run/f"client-{i}") for i in (1,2)]
                control_ready=True
                if offense in ("illaoi","illaoi-kit","illaoi-landing","illaoi-flow","illaoi-movement","illaoi-spirit","illaoi-vessel","illaoi-readability"):
                    host_output=(run/"host.txt").read_text()
                    control_ready=all(f"Control confirmed peer={peer} actor={actor}/1" in host_output for peer,actor in enumerate((200,202)))
                if offense in ("illaoi-kit","illaoi-landing","illaoi-flow","illaoi-movement","illaoi-spirit","illaoi-vessel","illaoi-readability"):
                    control_ready=control_ready and all((run/f"client-{i}"/"kit-input-ready.txt").exists() for i in (1,2))
                if offense=="illaoi-readability":
                    # A native controller can report ready before its visible
                    # champion finishes loading. Start this camera test only
                    # once both renderers have written a motion sample.
                    for seat in (1,2):
                        motion=run/f"client-{seat}"/"illaoi-motion.csv"
                        control_ready=control_ready and motion.is_file() and motion.stat().st_size>300
                if all(tracks) and control_ready:
                    start=max(max(track) for track in tracks)+(180 if offense in ("illaoi-kit","illaoi-landing","illaoi-flow","illaoi-movement","illaoi-spirit","illaoi-vessel","illaoi-readability") else 90)
                    tmp=run/"walk-start.tmp"
                    tmp.write_text(str(start))
                    tmp.replace(run/"walk-start.txt")
                    break
                if host.poll() is not None or any(g.poll() is not None for g in games):
                    break
                time.sleep(.2)
        host.wait(timeout=150)
        if paired:
            assert host.returncode==0 and "errors=0" in (run/"host.txt").read_text()
            if "--catalog" in sys.argv:
                for i in (1,2):
                    dest=run/f"client-{i}"
                    roster=(dest/"roster-result.txt").read_text()
                    assert "1937802501.in_roster=True" in roster and "error=" not in roster,roster
                    for n in range(31 if offense in ("illaoi-kit","illaoi-landing","illaoi-flow","illaoi-movement","illaoi-spirit","illaoi-vessel","illaoi-readability") else 17):
                        typ=1937802501+n
                        assert f"network={typ} index={11825+n} decoded={typ}" in roster
                    assert "pixels=512 otherTypeUsesNative=True" in (dest/"portrait-runtime.txt").read_text()
            if walk:
                report=check_player_motion.verify(run)
            elif support_drill:
                import verify_support
                report=verify_support.verify(run)
            elif rite_drill:
                import verify_rites
                report=verify_rites.verify(run)
            elif offense=="illaoi-movement":
                from verify_illaoi_movement import verify
                report=verify(run)
            elif offense=="illaoi-spirit":
                from verify_illaoi_spirit import verify
                report=verify(run)
            elif offense=="illaoi-flow":
                from verify_illaoi_flow import verify
                report=verify(run)
            elif offense=="illaoi-landing":
                from verify_illaoi_landing import verify
                report=verify(run)
            elif offense=="illaoi-readability":
                from verify_illaoi_readability import verify
                report=verify(run)
            elif offense=="illaoi-vessel":
                from verify_illaoi_vessel import verify
                report=verify(run)
            elif offense=="illaoi-kit":
                from verify_illaoi_kit import verify
                report=verify(run)
            elif offense=="illaoi":
                from verify_illaoi import verify
                report=verify(run)
            elif offense=="duel":
                import csv
                assert "Duel won actor=200 peer=0 defeated=202 hp=182" in (run/"host.txt").read_text()
                report=[]
                for i in (1,2):
                    dest=run/f"client-{i}"
                    seen={200:[],202:[]}
                    for r in csv.DictReader((dest/"support-vitals.csv").read_text().splitlines()):
                        seq=seen[int(r["actor"])]
                        hp=float(r["hp"])
                        if not seq or hp!=seq[-1]:seq.append(hp)
                    assert seen[200]==[190,182] and seen[202]==[190,182,174,166,130,122,114,106,70,62,54,46,10,2,0],seen
                    assert "cue=DuelWon actor=200/1" in (dest/"art-runtime.txt").read_text()
                    report.append(f"Client {i} observed the duel winner at 182 HP and opponent at 0 HP.")
            elif offense=="knell":
                events=(run/"host.txt").read_text()
                point=re.search(r"Undertone planted .*point=\{X:([^ ]+) Y:([^}]+)",events)
                assert point and abs(float(point[1])-1.25)<.02 and abs(float(point[2]))<.02,events
                report=[]
                for i in (1,2):
                    dest=run/f"client-{i}"
                    health=[s.split()[-1] for s in (dest/"frame-health.txt").read_text().splitlines()]
                    assert health==["60","52","44","36","0"],health
                    events=(dest/"art-runtime.txt").read_text()
                    seq=re.findall(r"cue=(Knell|KnellFailed|KnellRelease) actor=200/1 .*?tick=(\d+) marks=(\d+)",events)
                    assert [(s,m) for s,_,m in seq]==[("Knell","3"),("KnellFailed","3"),("Knell","3"),("KnellRelease","0")],seq
                    assert int(seq[3][1])-int(seq[2][1])==12
                    report.append(f"Client {i} observed interrupted Knell retaining 3 marks, then a confirmed 12-tick cast and 36 damage.")
            elif offense:
                report=[]
                expected=["60","52","40"] if offense=="echo" else ["60","52","44","36","28","16","10"]
                required=("EchoStep","RingEcho","EchoRelease","Backbeat") if offense=="echo" else ("Tollgate","Discord","DiscordDisc","DiscordPulse","GateSpent")
                for i in (1,2):
                    dest=run/f"client-{i}"
                    health=[s.split()[-1] for s in (dest/"frame-health.txt").read_text().splitlines()]
                    cues=(dest/"art-runtime.txt").read_text()
                    assert health==expected,health
                    assert all("cue="+name+" actor=200/1" in cues for name in required),cues
                    if offense=="echo":
                        assert "cue=EchoStep actor=202/1" in cues and "cue=Backbeat actor=202/1" not in cues
                    else:
                        assert "Y:5.5" in (dest/"dummy-positions.txt").read_text()
                    report.append(f"Client {i} observed {', '.join(required)} and HP {' -> '.join(health)}")
            else:
                events=(run/"host.txt").read_text()
                for event in ("Undertone planted","Undertone banked","Chime hit","Chime miss"):
                    assert events.count(event)==1,event
                report=[]
                for i in (1,2):
                    dest=run/f"client-{i}"
                    health=[s.split()[-1] for s in (dest/"frame-health.txt").read_text().splitlines()]
                    cues=(dest/"art-runtime.txt").read_text()
                    assert health==["60","52"] and "cue=ForkSpent actor=200/1" in cues and "cue=Mark actor=200/1" in cues,(health,cues)
                    report.append(f"Client {i} observed the redirected Chime and dummy health 60 to 52.")
            (run/"independent-players.txt").write_text("\n".join(report)+"\n")
            print("\n".join(report),flush=True)
            sys.exit(0)
        for index in range(clients):
            dest = run / ("client-" + str(index+1))
            values = (dest/"frame-health.txt").read_text().splitlines()
            print("Client",index+1,values,flush=True)
            expected = ["60","52","44","36","0"] if cast else ["60","52"]
            if [line.split()[1:] for line in values] != [["201/1" if private else "16/1",hp] for hp in expected] or host.returncode:
                sys.exit(1)
            if private:
                assert "VesperIndex=11825" in (dest/"dummy-schema.txt").read_text()
                assert "entity=200/1 type=1937802501" in (dest/"spawned-champion.txt").read_text()
                assert "entity=200/1 type=1937802501" in (dest/"actor-schema.txt").read_text()
                assert "value=Vesper" in (dest/"user-schema.txt").read_text()
            if check_art:
                verify_presentation(dest)
        if cast:
            events=(run/"host.txt").read_text()
            assert events.count("Chime miss peer=")==1 and events.count("Chime hit peer=")==3
            assert events.count("Death Knell unprimed")==1 and events.count("Death Knell detonated")==1
            assert "errors=0" in events
            if private:
                assert "actor={ Id: 200 Gen: 1}" in events
    finally:
        for process in [host] + games:
            if process is not None and process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=10)

        for link in links.values(): link.close()
