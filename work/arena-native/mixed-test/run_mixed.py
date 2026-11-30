from pathlib import Path
import argparse
import csv
import hashlib
import shutil
import subprocess
import time
import uuid

from build_observer import OUTPUT, PRIVATE, link_dir

STOCK = Path("D:/Steam/steamapps/common/Battlerite")
RECORD = STOCK / "Battlerite/ClientReplays/261124-055058.clientreplay"
HOST = OUTPUT.parent / "mixed-server/MixedArenaHost.exe"


def ui_evidence_ready(target, n):
    for i in range(n):
        file = target / f"client-{i+1}/mixed-topbar.csv"
        if not file.is_file():
            return False
        with file.open() as f:
            rows = [r for r in csv.DictReader(f) if r["phase"] == "1597037275" and r.get("uiUntil")]
        if len(rows) < 2 or int(rows[-1]["tick"]) - int(rows[0]["tick"]) < 330:
            return False
    return True


def run(n, timeout, observer, host_path, hud_probe, projectile_probe, address, roster, volley_probe, defense_probe,mvp_probe,owner_probe=False,headless_guests=False,slam_probe=False,wall_probe=False, wall_window_only=False,leap_probe=False,charge_probe=False,short_charge=False,barrage_probe=False,short_barrage=False,fireball_probe=False,short_fireball=False,fireball_camera=False,storm_probe=False,short_searing=False,short_searing_fire=False,generated_opening=False,short_flamestrike=False,short_molten=False,short_hammer=False,short_intervene=False,red_comeback=False,short_prestige=False,short_soul_links=False,short_pixie=False,short_realm=False,short_guide=False,short_orb=False,short_sword=False,short_portal=False,short_wind=False,short_electric=False,short_bash=False,short_mace=False,short_clap=False,short_barrier=False,short_toxic=False,short_grip=False,short_clarity=False,short_entangle=False,short_clutch=False,short_grasp=False,short_whiplash=False,short_vault=False,short_husk=False,short_burrow=False,short_network=False,short_dead_roots=False,grip_edge=False,short_frost_bolt=False,short_ice_lance=False,short_prism=False,short_flash_freeze=False,ordered_seats=False,kit_cycle=False,drill_plan=None,client_port=54373):
    if grip_edge:
        short_grip = True
    if short_bash or short_mace or short_clap or short_barrier or short_toxic:
        short_electric = True
    if short_wind:
        short_sword = True
    if short_burrow or short_network or short_dead_roots or short_frost_bolt or short_ice_lance or short_prism or short_flash_freeze:
        short_searing=True
    if short_husk:
        short_vault = True
    if short_vault or short_whiplash or short_grasp or short_clutch or short_entangle or short_clarity or short_grip or short_electric or short_flamestrike or short_molten or short_hammer or short_intervene or short_prestige or short_soul_links or short_pixie or short_realm or short_guide or short_orb or short_sword or short_portal:
        short_searing = True
    if red_comeback:
        fireball_probe = True  # Also enable orderly replay flush on match end.
    if roster and len(roster.split(",")) != n:
        raise ValueError("The selected roster needs one champion per seat.")
    source_file = observer / "source-root.txt"
    source = Path(source_file.read_text()) if source_file.exists() else PRIVATE
    target = OUTPUT / (str(n) + "-mixed-" + uuid.uuid4().hex[:8])
    target.mkdir()
    print(target, flush=True)
    (target / "guest-source.txt").write_text(str(source))
    steam_source = host_path.parent.parent / "steam-source.txt"
    stock = Path(steam_source.read_text(encoding="utf-8-sig").strip()) if steam_source.is_file() else STOCK
    (target / "stock-source.txt").write_text(str(stock))
    (target / "host-sha256.txt").write_text(hashlib.sha256(host_path.read_bytes()).hexdigest())
    (target / "listen-address.txt").write_text(address)
    (target / "client-port.txt").write_text(str(client_port))
    if red_comeback:
        (target / "expected-winners.txt").write_text("1,2,2,2")
    if roster:
        (target / "roster.txt").write_text(roster)
    opening = "--local-opening" if generated_opening else str(RECORD)
    (target / "opening-source.txt").write_text(opening)
    clients = []
    for i in range(n):
        dest = target / f"client-{i+1}"
        dest.mkdir()
        shutil.copytree(source / "Battlerite", dest / "Battlerite",
                        ignore=shutil.ignore_patterns("cache", "ClientReplays"))
        # Retail content synchronization also writes relative to the executable.
        # Give every seat its own root and writable Battlerite/Content-Data.
        image = observer / ("owner-client" if i < 4 else "guest-client")
        for path in image.iterdir():
            if path.name == "Battlerite":
                continue
            if path.is_dir():
                link_dir(dest / path.name, path)
            else:
                shutil.copy2(path, dest / path.name)
    with (target / "host.txt").open("w") as out, (target / "host.err").open("w") as err:
        host = subprocess.Popen([str(host_path), str(source), str(stock), opening, str(n), address, "54373"] + ([roster] if roster else []),
                                cwd=host_path.parent, stdout=out, stderr=err, creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            deadline = time.monotonic() + timeout
            for _ in range(125):
                if host.poll() is not None:
                    raise RuntimeError((target / "host.err").read_text())
                if "Waiting for" in (target / "host.txt").read_text():
                    break
                time.sleep(.2)
            for i in range(n):
                dest = target / f"client-{i+1}"
                executable = dest
                command = [str(executable / "Battlerite.exe"), "-autoConn", "-gameIp", address, "-gamePort", str(client_port),
                           "-gamedatapath", str(dest / "Battlerite"), "-wireResultDir", str(dest), "-logFile", str(dest / "client.log"),
                           "-profileTrainingWire", "-vesperTrainingProfile", "-mixedSeats", str(n), "-screen-fullscreen", "0",
                           "-screen-width", str(960 if i == 0 else 540), "-screen-height", str(540 if i == 0 else 304)]
                if i and headless_guests and not (fireball_camera and i==2):
                    command.extend(["-batchmode","-nographics"])
                if red_comeback:command.append("-mixedRedComeback")
                if fireball_camera:command.append("-mixedFireballCamera")
                if fireball_probe or storm_probe or short_searing or short_searing_fire:command.append("-mixedFireballProof")
                if storm_probe:command.append("-mixedFireStormProof")
                if short_searing or short_searing_fire:command.append("-mixedSearingProof")
                if short_electric:command.append("-mixedElectricProof")
                if short_bash:command.append("-mixedBashProof")
                if short_toxic:command.append("-mixedToxicProof")
                if short_barrier:command.append("-mixedBarrierProof")
                if short_clap:command.append("-mixedClapProof")
                if short_mace:command.append("-mixedMaceProof")
                if short_wind:command.append("-mixedWindProof")
                if short_portal:command.append("-mixedPortalProof")
                if short_sword:command.append("-mixedSwordProof")
                if short_sword and roster and "Invigorate" in roster.split(",")[2].split("+")[1:]:command.append("-mixedParryProof")
                if short_sword and roster and "Riposte" in roster.split(",")[2].split("+")[1:]:command.append("-mixedRiposteProof")
                if short_sword and roster and "BindingLight" in roster.split(",")[1].split("+")[1:]:command.append("-mixedRetributionProof")
                if short_sword and roster and "OverflowingPower" in roster.split(",")[1].split("+")[1:]:command.append("-mixedHeavenlyProof")
                if short_burrow:command.append("-mixedBurrowProof")
                if short_network:command.append("-mixedRootNetworkProof")
                if short_dead_roots:command.append("-mixedDeadRootsProof")
                if short_husk:command.append("-mixedHuskProof")
                if short_vault:command.append("-mixedVaultProof")
                if short_whiplash:command.append("-mixedWhiplashProof")
                if short_grasp:command.append("-mixedGraspProof")
                if short_clutch:command.append("-mixedClutchProof")
                if short_entangle:command.append("-mixedEntangleProof")
                if short_clarity:command.append("-mixedClarityProof")
                if short_grip:command.append("-mixedGripProof")
                if grip_edge:command.append("-mixedGripEdge")
                if short_frost_bolt:command.append("-mixedFrostBolt")
                if short_ice_lance:command.append("-mixedIceLance")
                if short_flash_freeze:command.append("-mixedFlashFreeze")
                if short_prism:command.append("-mixedPrism")
                if kit_cycle:command.append("-mixedKitCycle")
                if drill_plan:command.extend(["-mixedDrillPlan",str(drill_plan)])
                if short_orb:command.append("-mixedOrbProof")
                if short_guide:command.append("-mixedGuideProof")
                if short_realm:command.append("-mixedOtherSideProof")
                if short_pixie:command.append("-mixedPixieProof")
                if short_soul_links:command.append("-mixedSoulLinksProof")
                if short_prestige:command.append("-mixedPrestigeProof")
                if short_intervene:command.append("-mixedInterveneProof")
                if short_intervene and roster and roster.split(",")[2].split("+")[0]=="Sirius":command.append("-mixedSunriseProof")
                if short_intervene and roster and "ArcaneShenanigans" in roster.split(",")[3].split("+")[1:]:command.append("-mixedGrandProof")
                if short_hammer:command.append("-mixedHammerProof")
                if short_molten:command.append("-mixedMoltenProof")
                if short_molten and roster and roster.split(",")[1].split("+")[0]=="Ulric":command.append("-mixedRadiantProof")
                if short_flamestrike:command.append("-mixedFlamestrikeProof")
                if short_searing_fire:command.append("-mixedSearingFireProof")
                if storm_probe and roster and "Heat" in roster.split(",")[2].split("+")[1:]:command.append("-mixedHeatProof")
                if short_fireball:command.append("-mixedShortFireball")
                if projectile_probe:
                    if n != 4:
                        raise ValueError("The two-projectile verification uses four seats.")
                    command.append("-mixedProjectileProof")
                if roster and [s.split("+")[0] for s in roster.split(",")]==["Illaoi","Bakko","Thorn","Bakko","Thorn","Thorn"]:
                    command.append("-mixedThornProof")
                if volley_probe:
                    command.append("-mixedVolleyOnly")
                if defense_probe or wall_probe or leap_probe or charge_probe:
                    command.append("-mixedDefenseProof")
                if leap_probe:
                    command.append("-mixedLeapProof")
                if charge_probe:
                    command.append("-mixedChargeProof")
                if barrage_probe:
                    command.append("-mixedBarrageProof")
                if short_barrage:
                    command.append("-mixedShortBarrage")
                if short_charge:
                    command.append("-mixedShortCharge")
                if wall_probe:
                    command.append("-mixedWallProof")
                if slam_probe:
                    command.append("-mixedSlamProof")
                if owner_probe:
                    command.append("-ownerHudProof")
                if mvp_probe:
                    command.append("-mixedMvpProof")
                clients.append(subprocess.Popen(command, cwd=executable, creationflags=subprocess.CREATE_NO_WINDOW))
                if (fireball_camera and headless_guests) or ordered_seats:
                    # Seat assignment follows arrival. Render the intended owner when
                    # the other local PCs are being represented by headless clients.
                    joined=f"Seat {i+1}/{n} joined"
                    join_deadline=min(deadline,time.monotonic()+40)
                    while joined not in (target/"host.txt").read_text():
                        if clients[-1].poll() is not None or host.poll() is not None or time.monotonic()>join_deadline:
                            raise RuntimeError(f"Client {i+1} did not reach its assigned camera seat")
                        time.sleep(.2)
            while host.poll() is None and time.monotonic() < deadline:
                time.sleep(1)
                if short_charge or short_barrage or short_fireball or short_searing or short_searing_fire:
                    if all((target/f"client-{i+1}/charge-window-end.txt").is_file() for i in range(n)):
                        for i in range(n):
                            (target/f"client-{i+1}/end-charge-probe").touch()
                        for proc in clients:
                            if proc.wait(20)!=0:raise RuntimeError("Client failed to flush and exit")
                        return target
                    for i,proc in enumerate(clients):
                        if proc.poll() is not None and not (target/f"client-{i+1}/charge-window-end.txt").exists():
                            raise RuntimeError("Client exited before the charge recovery window")
                    if all(p.poll() is not None for p in clients):
                        if any(p.returncode for p in clients):
                            raise RuntimeError("A client failed during shutdown")
                        return target
                    continue
                if wall_window_only and "phase=SuddenDeath round=1" in (target/"host.txt").read_text():
                    (target/"probe-complete.txt").write_text("Recorded the first round through its 90-second clock.\n")
                    return target
                if owner_probe:
                    evidence=[p for p in target.glob("client-*/mixed-owner-slots.csv")]
                    cds=set()
                    for path in evidence:
                        with path.open() as f:
                            for row in csv.DictReader(f):
                                if row.get("abilityType") and row.get("end") and float(row["end"])>0:
                                    cds.add(row["abilityType"])
                    if {"1445018825","1546404495"}<=cds:
                        (target/"probe-complete.txt").write_text("Native owner saw both Bulwark and Shield Dash cooldown deadlines.")
                        return target
                if hud_probe and ui_evidence_ready(target, n):
                    (target/"probe-complete.txt").write_text("Stopped after observing eleven seconds of actual round HUD per client.\n")
                    return target
                if volley_probe:
                    paths=[target/f"client-{i+1}/mixed-state.csv" for i in range(n)]
                    if all(p.exists() and ",1422481252,2," in p.read_text()[-6000:] and
                           ",230,1,1597037275," in p.read_text()[-6000:] for p in paths):
                        (target/"probe-complete.txt").write_text("Every guest observed both hits and the full Barbs duration.\n")
                        return target
                if any(p.poll() is not None for p in clients) and "phase=Finished" not in (target/"host.txt").read_text():
                    raise RuntimeError("A client exited before the host finished.")
            if host.poll() is None:
                raise RuntimeError("Mixed match timed out. See " + str(target/"host.txt"))
            if host.returncode:
                raise RuntimeError((target/"host.err").read_text())
            if (fireball_probe or storm_probe) and not short_fireball:
                if "phase=Finished" not in (target/"host.txt").read_text():raise RuntimeError("Match ended early")
                for i in range(n):(target/f"client-{i+1}/end-completed-match").touch()
                for proc in clients:
                    if proc.wait(30)!=0:raise RuntimeError("Native replay failed to flush after match finish")
        finally:
            for p in [*clients, host]:
                if p.poll() is None:
                    p.terminate()
            for p in [*clients, host]:
                try:
                    p.wait(12)
                except subprocess.TimeoutExpired:
                    p.kill()
                    p.wait(12)
    return target


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("seats", type=int, choices=(2, 4, 6))
    parser.add_argument("--timeout", type=int, default=405)
    parser.add_argument("--observer", type=Path, default=OUTPUT / "observer-v2")
    parser.add_argument("--host", type=Path, default=HOST)
    parser.add_argument("--address", default="127.0.0.1")
    parser.add_argument("--roster")
    parser.add_argument("--volley-probe", action="store_true")
    parser.add_argument("--defense-probe", action="store_true")
    parser.add_argument("--slam-probe", action="store_true",help="Earn Bakko energy through normal axe hits, then use the second EX binding against Thorn.")
    parser.add_argument("--wall-probe",action="store_true",help="Use the E binding to pin a target at the original Mount Araz corner.")
    parser.add_argument("--leap-probe",action="store_true",help="Cast Valiant Leap, earn energy and use War Stomp on the same target.")
    parser.add_argument("--charge-probe",action="store_true",help="Earn 100 energy and charge through a primary and secondary target using F.")
    parser.add_argument("--barrage-probe",action="store_true",help="Use Thorn's native first EX binding after earning energy from Root Claw.")
    parser.add_argument("--short-barrage",action="store_true",help="Flush each client replay after the EX channel, Barbs and shared cooldown expire.")
    parser.add_argument("--short-charge",action="store_true",help="Exit clients normally after the first charge recovery and flush their replays.")
    parser.add_argument("--wall-window-only",action="store_true",help="Run the wall drill for the first round up to sudden death.")
    parser.add_argument("--headless-guests", action="store_true", help="Keep the first client rendered and run the other local test clients without a graphics device.")
    parser.add_argument("--mvp-probe", action="store_true")
    parser.add_argument("--owner-probe", action="store_true", help="Read native stock hotbars and stop after both defensive cooldowns appear.")
    parser.add_argument("--hud-probe", action="store_true", help="Stop after 11 seconds of final rendered-HUD samples per client.")
    parser.add_argument("--projectile-probe", action="store_true", help="Include a hit and a miss from native Bakko M2 during the first round.")
    parser.add_argument("--fireball-probe",action="store_true")
    parser.add_argument("--storm-probe",action="store_true",help="Cast Fire Storm and then a Fireball into its Ignite.")
    parser.add_argument("--short-searing-fire",action="store_true",help="Earn energy, cast Searing Fire and fire transformed shots through recovery.")
    parser.add_argument("--short-searing",action="store_true",help="Cast Searing Flight at Bakko and flush the native replays after landing.")
    parser.add_argument("--short-fireball",action="store_true",help="Flush native replays after both Ashka Fireball hits.")
    parser.add_argument("--fireball-camera",action="store_true",help="Render the Ashka seat and sample the native champion model during two casts.")
    parser.add_argument("--generated-opening",action="store_true",help="Start a private room using only the installed definitions.")
    parser.add_argument("--short-flamestrike",action="store_true",help="Cast Ashka Q at Bakko and flush all replays after detonation and recovery.")
    parser.add_argument("--short-molten",action="store_true",help="Cast Molten Fist at Bakko and capture the knockback and rebound.")
    parser.add_argument("--short-hammer", action="store_true", help="Cast the Ulric hammer chain and wait for recharge.")
    parser.add_argument("--short-intervene", action="store_true", help="Dash through a teammate and cast the recharged hammer.")
    parser.add_argument("--red-comeback", action="store_true", help="Use ordinary client controls to test a blue opening win followed by three red wins.")
    parser.add_argument("--short-prestige", action="store_true", help="Earn 100 energy with Zander and capture his ultimate and copied casts.")
    parser.add_argument("--short-soul-links", action="store_true", help="Observe a Soul Bind refresh and shared damage, then two Spirit Link casts.")
    parser.add_argument("--short-pixie", action="store_true", help="Fund Polomaâ€™s Pixie, fire copied bolts and wait for expiry.")
    parser.add_argument("--short-other-side", action="store_true", help="Observe Poloma phasing an ally and herself while enemies fire through the ally.")
    parser.add_argument("--short-portal",action="store_true",help="Cast Portal on an ally and hit the Showdown shield after travel.")
    parser.add_argument("--short-toxic",action="store_true")
    parser.add_argument("--short-barrier",action="store_true")
    parser.add_argument("--short-clap",action="store_true",help="Cast Thunderclap before and after an Electric Shield counter.")
    parser.add_argument("--short-mace",action="store_true",help="Throw Storm Mace at a marked target, then at an unmarked target.")
    parser.add_argument("--short-bash",action="store_true",help="Counter Bakko and Zander, then hold primary attack through Freya's three swings.")
    parser.add_argument("--short-electric",action="store_true",help="Test Freya against a melee swing and two projectiles, then cast an empty guard.")
    parser.add_argument("--short-wind",action="store_true",help="Earn energy with Raigon, cancel an EX cast, activate both EX bindings, then spend the empowered swings.")
    parser.add_argument("--short-sword",action="store_true",help="Cast Raigon's melee chain at Illaoi, recover, and swing into empty space.")
    parser.add_argument("--short-dead-roots",action="store_true",help="Fund and aim Thorn's ultimate in a live private arena.")
    parser.add_argument("--short-network",action="store_true",help="Fund Thorn's EX Space, carry an ally and erupt beneath two opponents.")
    parser.add_argument("--short-burrow",action="store_true",help="Steer Thorn underground, emerge beside two enemies and recast early.")
    parser.add_argument("--short-husk",action="store_true",help="Use Thorn to shield against Freya after both earn energy.")
    parser.add_argument("--short-vault",action="store_true",help="Earn energy through Bash, cast Shock Vault, then strike and try the shared cooldown.")
    parser.add_argument("--short-whiplash",action="store_true",help="Recast Evil Clutch through the owner Q slot after a two-target hit and let the next window expire.")
    parser.add_argument("--short-grasp",action="store_true",help="Root two enemies, exercise movement and casting, then cleanse with Clarity.")
    parser.add_argument("--short-clutch",action="store_true",help="Cast Thorn Q through two champions, then repeat into empty space.")
    parser.add_argument("--short-entangle",action="store_true",help="Exercise Entangle against a cleanse, natural timeout, and incoming attacks.")
    parser.add_argument("--short-clarity",action="store_true",help="Throw Clarity at an empowered Ashka and a teammate affected by Barbs.")
    parser.add_argument("--short-flash-freeze",action="store_true",help="Cast Flash Freeze on a clean target and on an enemy chilled by Ice Lance.")
    parser.add_argument("--short-prism",action="store_true",help="Test Glacial Prism targeting, break and natural expiry.")
    parser.add_argument("--short-ice-lance",action="store_true",help="Apply Chill with Ice Lance, refresh it with Frost Bolt and let it expire.")
    parser.add_argument("--short-frost-bolt",action="store_true",help="Cast both Frost Bolts, interrupt a windup, then let the combo reset.")
    parser.add_argument("--grip-edge",action="store_true",help="Cast Root Grip near the extended range boundary during the short grip drill.")
    parser.add_argument("--short-grip",action="store_true",help="Exercise Thorn's third primary against Lucie or Freya, including an allied Ashka's empowered Fireball with a Blaze or Molten Core loadout.")
    parser.add_argument("--short-orb", action="store_true", help="Cast Spirit Guide at the center orb and recast after its knockback.")
    parser.add_argument("--short-guide", action="store_true", help="Cast and recast Spirit Guide with an enemy in range.")
    parser.add_argument("--kit-cycle", action="store_true", help="Every observer seat walks to its nearest enemy and presses each binding in turn (incl. EX keys); for sim-mode kit bring-up.")
    parser.add_argument("--drill-plan", type=Path, help="Live isolated drills: schedule from drill_schedule.py for the observers (start the sim-mode host with DATAHOST_DRILLS set to the same file).")
    parser.add_argument("--ordered-seats", action="store_true", help="Launch each client only after the previous one joined, so client-N always holds seat N (verifiers read client-1 as the first seat).")
    parser.add_argument("--client-port", type=int, default=54373, help="UDP port the clients connect to (e.g. a UdpImpair.exe relay in front of the host on 54373).")
    args = parser.parse_args()
    result = run(args.seats, args.timeout, args.observer, args.host, args.hud_probe, args.projectile_probe, args.address, args.roster,args.volley_probe,args.defense_probe,args.mvp_probe,args.owner_probe,args.headless_guests,args.slam_probe,args.wall_probe or args.wall_window_only,args.wall_window_only,args.leap_probe,args.charge_probe or args.short_charge,args.short_charge,args.barrage_probe or args.short_barrage,args.short_barrage,args.fireball_probe or args.short_fireball,args.short_fireball,args.fireball_camera,args.storm_probe,args.short_searing,args.short_searing_fire,args.generated_opening,args.short_flamestrike,args.short_molten,args.short_hammer,args.short_intervene,args.red_comeback,args.short_prestige,args.short_soul_links,args.short_pixie,args.short_other_side,args.short_guide,args.short_orb,args.short_sword,args.short_portal,args.short_wind,args.short_electric,args.short_bash,args.short_mace,args.short_clap,args.short_barrier,args.short_toxic,args.short_grip,args.short_clarity,args.short_entangle,args.short_clutch,args.short_grasp,args.short_whiplash,args.short_vault,args.short_husk,args.short_burrow,args.short_network,args.short_dead_roots,args.grip_edge,args.short_frost_bolt,args.short_ice_lance,args.short_prism,args.short_flash_freeze,ordered_seats=args.ordered_seats,kit_cycle=args.kit_cycle,drill_plan=args.drill_plan,client_port=args.client_port)
    print("Completed " + str(result), flush=True)
