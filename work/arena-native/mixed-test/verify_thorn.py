import argparse
import csv
import math
import re
from collections import defaultdict
from pathlib import Path

from verify_mixed import IDS, verify, require


def checks(run, volley_run):
    for line in verify(run):
        print(line)
    require((run/"roster.txt").read_text()=="Illaoi,Bakko,Thorn,Bakko,Thorn,Thorn","Incorrect six-player scenario")
    text=(run/"host.txt").read_text()
    start=int(re.search(r"Arena tick=(\d+) phase=Fighting round=1",text)[1])
    chain=[(int(t),int(phase)) for t,phase in re.findall(r"Thorn tick=(\d+) owner=2 phase=(\d+) hits=1 grip=",text)
           if start+300<int(t)<start+650]
    require([p for _,p in chain]==[0,1,2],f"Opening native three-hit chain: {chain}")
    grip=chain[-1][0]
    require(f"Thorn tick={grip} owner=2 phase=2 hits=1 grip=1" in text,"The third hit did not grip the selected Bakko")
    for dest in sorted(run.glob("client-*")):
        actors=defaultdict(list)
        cached_death_times=set()
        with (dest/"mixed-state.csv").open() as file:
            for r in csv.DictReader(file):
                actors[int(r["actor"])].append(r)
        for actor in IDS[1::2]:
            for rnd in (1,2,3):
                samples=[r for r in actors[actor] if int(r["round"])==rnd]
                dead=[r for r in samples if r["dead"]=="1" and int(r["hp"])==0 and float(r["deathSeconds"])>0]
                require(bool(dead), f"{dest.name} round {rnd} never observed actor {actor}'s native death")
                fresh=[r for r in samples if r["dead"]=="0" and r["killer"]=="0" and int(r["hp"])==260]
                require(bool(fresh),f"{dest.name} missing living round reset for {actor}")
                if any(float(r["deathSeconds"])>0 for r in fresh):
                    cached_death_times.add((rnd,actor))
                if rnd>1:
                    require(any(int(r["killer"]) in IDS[0::2] for r in dead),f"{dest.name}: lost {actor} enemy attribution")
        with (dest/"mixed-thorn.csv").open() as file:
            effects=[r for r in csv.DictReader(file) if int(r["owner"])==212]
        effects.sort(key=lambda r:int(r["id"]))
        types=[int(r["type"]) for r in effects]
        for expected in (1385003140,787831847,899973599):
            require(expected in types,f"{dest.name} missing native Thorn type {expected} in {types}")
        require(all(int(r["target"])==210 for r in effects if int(r["type"])==899973599),"Gripped the wrong target")
        def nearest(actor,t):
            return min(actors[actor],key=lambda r:abs(int(r["tick"])-t))
        # The local predicted pull and interpolated remote views settle after the contact frame.
        caster_before, caster_after=nearest(212,grip-6),nearest(212,grip+33)
        target_before, target_after=nearest(210,grip-6),nearest(210,grip+33)
        recovery=int(caster_after["hp"])-int(caster_before["hp"])
        loss=int(target_before["hp"])-int(target_after["hp"])
        pull=math.dist(tuple(float(target_before[k]) for k in ("x","y")),tuple(float(target_after[k]) for k in ("x","y")))
        require(recovery==6 and loss==16 and .70<pull<1.51,f"{dest.name} grip effects heal={recovery} damage={loss} pull={pull}")
        print(f"{dest.name}: Root Grip damage {loss}, heal {recovery}, settled displacement {pull:.2f}; nine native deaths plus resets.")
        if cached_death_times:
            print(f"  Native TimeOfDeath retains a prior timestamp for {len(cached_death_times)} living round resets.")
    volley_run=volley_run or run
    for dest in sorted(volley_run.glob("client-*")):
        with (dest/"mixed-thorn.csv").open() as file:
            effects=[r for r in csv.DictReader(file) if int(r["owner"])==212]
        bolts=[r for r in effects if int(r["type"])==1613158271]
        channels=[r for r in effects if int(r["type"])==111315539]
        marks=[r for r in effects if int(r["type"])==322727625]
        require(len(bolts)==2 and len(channels)==1 and len(marks)==2,f"{dest.name}: expected 1 channel, 2 bolts and 2 refreshed Barbs: {effects}")
        require(all(int(r["target"])==210 for r in marks) and int(channels[0]["target"])==212,"Native volley targeting")
        require(all(float(r["dirX"])>.95 for r in bolts),"Projectiles did not aim at Bakko")
        with (dest/"mixed-state.csv").open() as file:
            target=[r for r in csv.DictReader(file) if r["actor"]=="210" and r["round"]=="1" and r["phase"]=="1597037275"]
        cast=int(channels[0]["tick"])
        before=int(min(target,key=lambda r:abs(int(r["tick"])-(cast-9)))["hp"])
        lowest=min(int(r["hp"]) for r in target if cast<=int(r["tick"])<=cast+200)
        require(before-lowest==30,f"{dest.name}: expected 24 direct plus six Barbs; {before}->{lowest}")
        print(f"{dest.name}: both native projectiles, owner/target of channel and refreshed Barbs, 30 total health lost.")


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("run",type=Path)
    parser.add_argument("--volley-run",type=Path)
    args=parser.parse_args()
    checks(args.run,args.volley_run)
