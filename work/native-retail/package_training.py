"""Build the separately installable Windows private Training kit from its sources."""
from pathlib import Path
import json
import subprocess
import zipfile

root=Path(__file__).resolve().parent
dist=root/"distribution"
managed=root/"client/Battlerite_Data/Managed"
compiler=root.parent/"training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe"
sources=root.parent/"training-lab/skynet/Battlerite Server Emulator/Network/Lidgren.Network"
outputs=root.parent.parent/"outputs"
def compile_to(name,files,refs=(),args=()):
    subprocess.run([str(compiler),"/nologo","/warn:0","/optimize+","/out:"+str(dist/name),
        *args,*["/r:"+str(ref) for ref in refs],*map(str,files)],check=True)
net=sources/"NetConnection.cs"
(dist/net.name).write_text(net.read_text(encoding="utf-8-sig").replace("using SKYNET;",""),encoding="utf8")
compile_to("VesperNet.dll",[*sorted(f for f in sources.glob("*.cs") if f!=net),dist/net.name],
           [managed/"MergedShared.dll",managed/"MergedUnity.dll"],["/target:library","/unsafe"])
datasrc=[root/"BuildVesper.cs",root/"VesperMovement.cs"]
datasrc.extend(sorted(root.glob("VesperMetadata*.cs")))
datasrc.extend(sorted(root.glob("IllaoiMetadata*.cs")))
compile_to("BuildVesper.exe",datasrc)
hostsrc=["TrainingReferenceHost","PrivateRoomStatus","NativeTrainingInput","NativeTrainingFrames","NativeVesperPlayers","NativeVesperCombat","VesperCue","PrivateInputEdges"]
if (root/"NativeVesperSupport.cs").is_file():
    hostsrc.extend(["NativeVesperSupport","NativeSparringDummy","NativeVesperDuel"])
hostsrc.extend(p.stem for p in sorted(root.glob("NativeIllaoi*.cs")))
compile_to("NativeHealthHost.exe",[root/(n+".cs") for n in hostsrc],
    [dist/"VesperNet.dll",managed/"MergedShared.dll",managed/"MergedUnity.dll","System.Web.Extensions.dll"])
readme="""Illaoi and Vesper | Private Battlerite

Play Illaoi.cmd opens the native Training arena with a Vesper sparring
partner. Move with WASD and aim with the mouse. M1 swings the idol at close
range. Q casts Call and Response: an idol strike toward the cursor followed
by a tentacle sweeping in from the arena wall. Both lanes lock on cast.
Host Illaoi vs Vesper.cmd opens the same matchup for two people. The first
connected player controls Illaoi, the second Vesper. Join with Join.cmd
from this same version of the kit. See the included Illaoi field guide for
all seven controls, both EX abilities, battlerites and practice combinations.

Extract this folder to a drive with room for a second Battlerite install. Run
Install.cmd. Setup looks for Battlerite in your Steam libraries (build 25058153).
The installer builds the playable copy in the private folder beside this file.

Solo.cmd opens Training on this PC. Host.cmd opens a two-player session on an
IPv4 address you choose. Your friend installs the same kit on their own copy
of Battlerite, opens Join.cmd, and enters that address. Both computers need a
route to each other on UDP 54322. The host window closes its server on exit.
The two-player session starts when both clients connect. Host Duel.cmd runs
a head-to-head round between the two Vespers on the same arena map. Your
opponent uses Join.cmd. Each starts with 190 HP.
Add -Windowed to a play launcher to open the client in a 960 x 540 window.

The host reads the matching local Training recording through tick 300, then
generates the private champions, movement and combat. Joiners only need their
retail install. A host needs the original 261126-032744.clientreplay from the
modding PC. Install.cmd picks it up automatically from the retail ClientReplays
folder there. You can also pass -Recording to Install.ps1. The recording stays
on the host. No retail game files are included in this kit.
The private install reads available content documents from disk, including
ItemProperties. Its retail service address list points to local destinations.

Vesper's controls and loadouts in Training

Edit Loadouts.json to choose battlerites for the first and second connecting
players. Aftertone gives Space a return cast. Quickstep speeds up the caster
after Echo Step. Long Memory extends Resonance. Passing Note modifies Canticle.
Sparring.cmd activates an enemy Training dummy with a dodgeable ground attack.
For two-player sparring use Host.cmd -Sparring. Each player controls one Vesper.

M1 Chime builds Resonance. M2 Undertone plants a fork that redirects your next
Chime crossing it. Space leaves a short-lived echo. Aim M1 at it to fire from
there, or recast Space with Aftertone to return. Q Tollgate triggers when an
enemy crosses the line. E Hush guards an ally or self and can drop a healing
bell. R Canticle heals on its outward path and can carry that bell back.
EX M2 Discord pushes marked enemies and EX E Sanctuary guards linked allies.
F Death Knell consumes three marks on the target. Energy skills cost 25.

The arena and client renderer come from your own game. The private host uses
the recorded scene opening and runs the subsequent combat simulation.

Modding the champion

Edit private/server/Vesper.json to tune the numeric values exposed there.
Illaoi's combat rules are in Source/Host/NativeIllaoiCombat.cs and
NativeIllaoiKit.cs. Her collection entries are in Source/Data, her
Blender model and motion generator is in Source/Art/build_illaoi.py,
and her HUD images are in private/client/VesperArt/illaoi.
The remaining ability rules are in Source/Host. Close the private server,
edit the C# sources and run Rebuild.cmd. This uses the Windows .NET Framework
compiler. The editable character model and motion sources are supplied in
the separate Bellkeeper Art Pack. Place a rebuilt VesperArt.bin and any
replacement PNG icons in private/client/VesperArt.
Use Rebuild.cmd -Data after editing Source/Data, or Rebuild.cmd -Client after
editing Source/Client. Pack.cmd exports a shareable kit with the active host,
your Vesper.json tuning, loadouts and artwork. Friends install it against
their own Steam copy.

For an existing copy of this kit, close the private game and host, extract
the new kit into the same folder, and run Update.cmd. It applies the shipped
runtime and art to that private copy. Keep copies of your edited artwork.
"""
out=outputs/"Illaoi vs Vesper - Private Arena Kit.zip"
tmp=out.with_suffix(".building")
with zipfile.ZipFile(tmp,"w",zipfile.ZIP_DEFLATED,compresslevel=7) as z:
    for n in ("Install.ps1","Play.ps1","Rebuild.ps1","Update.ps1","Pack.ps1","PrivateEndpoints.ps1"):z.write(dist/n,n)
    for label,script in [("Install","Install.ps1"),("Install for friends","Install.ps1 -JoinOnly"),("Check connection","Play.ps1 -Mode Check"),("Rebuild","Rebuild.ps1"),("Update","Update.ps1"),("Pack","Pack.ps1"),("Solo","Play.ps1 -Mode Solo"),("Sparring","Play.ps1 -Mode Solo -Sparring"),("Host","Play.ps1 -Mode Host"),("Host Duel","Play.ps1 -Mode Host -Duel"),("Play Illaoi","Play.ps1 -Mode Solo -Illaoi"),("Host Illaoi vs Vesper","Play.ps1 -Mode Host -Illaoi"),("Join","Play.ps1 -Mode Join")]:
        entry,*extra=script.split()
        cmd='@echo off\r\npowershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0'+entry+'" '+' '.join(extra)+' %*\r\nif errorlevel 1 pause\r\n'
        cmd=cmd.replace("if errorlevel 1 pause\r\n", "set code=%errorlevel%\r\nif not %code%==0 pause\r\n")
        if label=="Check connection":cmd+='if %code%==0 if "%~1"=="" pause\r\n'
        z.writestr(label+".cmd",cmd+"exit /b %code%\r\n")
    z.write(outputs/"Play with friends.md","Play with friends.md")
    z.writestr("Read me.txt","For setup and invitations, start with Play with friends.md.\n\n"+readme)
    z.writestr("Loadouts.json",json.dumps({"PlayerOne":["Aftertone","Passing Note"],"PlayerTwo":["Quickstep","Long Memory"],"Illaoi":["Long Reach","Stoneheart"]},indent=2)+"\n")
    z.write(outputs/"Illaoi - Field guide.md","Illaoi field guide.md")
    z.write(outputs/"Illaoi - Ability reference.png","Illaoi ability reference.png")
    for name in ("NativeHealthHost.exe","VesperNet.dll","BuildVesper.exe"):z.write(dist/name,"kit/"+name)
    for name in ("hashes.json","Mono.Cecil.dll","ObserveTraining.exe","TrainingTrace.dll"):z.write(root/name,"kit/"+name)
    tuning=json.loads((outputs/"Vesper.json").read_text(encoding="utf-8-sig"))
    tuning.pop("MoveSpeed",None)  # Native movement speed lives in NativeVesperPlayers.cs.
    z.writestr("kit/Vesper.json",json.dumps(tuning,indent=2)+"\n")
    art=root/"qa-client/VesperArt"
    for f in sorted(art.rglob("*")):
        if f.is_file():z.write(f,"kit/VesperArt/"+f.relative_to(art).as_posix())
    license_text=(root/"client/licenses.txt").read_text(encoding="utf-8-sig")
    section=license_text.split("Copyright (c) 2015 lidgren",1)[1].split("------",1)[0]
    z.writestr("Notices/Lidgren.txt","Copyright (c) 2015 lidgren"+section+"\nTransport source: SKYNET Battlerite Server Emulator, revision 3fc810ba069637d5811d7c4250641a64445a4f1d.\n")
    z.write(dist/"Cecil-LICENSE.txt","Notices/Mono.Cecil.txt")
    for n in hostsrc:z.write(root/(n+".cs"),"Source/Host/"+n+".cs")
    for f in datasrc: z.write(f,"Source/Data/"+f.name)
    for name in ("TrainingTrace","TrainingWireProfile","RosterCheck","VesperOffenseInput","VesperSupportInput","VesperRiteInput","VesperCue","PrivateInputEdges","VesperRig","VesperCostumeLight","VesperCastFx","VesperPresentation","VesperArenaFx","VesperPortrait"):
        z.write(root/(name+".cs"),"Source/Client/"+name+".cs")
    for f in sorted(root.glob("Illaoi*.cs")):
        if f not in datasrc and "Regression" not in f.name:z.write(f,"Source/Client/"+f.name)
    z.write(root.parent/"illaoi-art/build_illaoi.py","Source/Art/build_illaoi.py")
with zipfile.ZipFile(tmp) as z:assert z.testzip() is None
tmp.replace(out)
print(out,flush=True)
