"""Character state flags while a CC buff is active on it: fraction of ticks with IsMovementImpaired / IsInterrupted / IsRotationImpaired = 1.
Usage: python -I cc_flags_state.py"""
import sys,os,collections
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
CC=["Stun","Immobilize","Slow","GradualSlow","Knockback","Panic","LunarStrikePetrify","FlyingStun","Weaken","Frozen","BlindDebuff","BlindingLightBlind","SheepTrickDebuff","Ignite"]
tab=collections.defaultdict(collections.Counter);base=collections.Counter()
for rep in REPLAYS:
    ents,ms=load(rep)
    bytgt=collections.defaultdict(list)
    for b in ents:
        if b.ty in CC and "Target" in b.last:bytgt[b.last["Target"]].append(b)
    for c in ents:
        if not("Health" in c.last and ("IsMovementImpaired" in c.hist or "IsInterrupted" in c.hist)):continue
        lst=bytgt.get((c.e,c.g),[]);end=c.end or max(ms)
        for t in range(c.spawn+30,end):
            if c.val("IsDead",t):continue
            mi=int(c.val("IsMovementImpaired",t) or 0);it=int(c.val("IsInterrupted",t) or 0);ro=int(c.val("IsRotationImpaired",t) or 0)
            act=[b.ty for b in lst if b.spawn<=t<(b.end or 10**9)]
            if not act:
                base["n"]+=1;base["MI"]+=mi;base["INT"]+=it;base["ROT"]+=ro
            for ty in set(act):
                x=tab[ty];x["n"]+=1;x["MI"]+=mi;x["INT"]+=it;x["ROT"]+=ro
print("no CC buff active: ticks %d  MovementImpaired %.2f Interrupted %.2f RotationImpaired %.2f"%(base["n"],base["MI"]/base["n"],base["INT"]/base["n"],base["ROT"]/base["n"]))
for ty in CC:
    x=tab.get(ty)
    if x and x["n"]:print("%-20s ticks %5d  MovementImpaired %.2f Interrupted %.2f RotationImpaired %.2f"%(ty,x["n"],x["MI"]/x["n"],x["INT"]/x["n"],x["ROT"]/x["n"]))
