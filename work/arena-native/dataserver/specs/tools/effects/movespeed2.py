"""Per-buff effect on the character's synced MovementSpeed while the character is not casting.
For each buff type T: ticks where active buffs (minus 'ambient' ones) == {T}; ratio = MovementSpeed/base;
reports mode ratio and purity.  Then pair tests for Slow+Slow / Slow+Ignite etc.
Usage: python -I movespeed2.py"""
import sys,collections,os,json
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
NEUTRAL={"HealingPotionBuff","FireWardBuff","HeartsBuff","ToxicBoltDebuff","Barbs","LunarStrikePetrify","Static","Lightbringer","Weaken","BlazeNewBuff","ElectricShieldSecondary","MirrorImage","SearingDisplacement","AstralBeamBuff","PortalBuff","CardShieldBuff","SunriseTrance","ExtendedCelestialSplit","ArcaneCatalyst","EntanglingRootsBuff","SheepTrickDebuff","Stun","Immobilize","SpiritLink"}
AMBIENT={"ArenaInventoryManagerBuff","RoundFinishedCC","HideCharacterBuff","SpawnSummonBuff","MountBuff"}
single=collections.defaultdict(collections.Counter)
pairs=collections.defaultdict(collections.Counter)
def r2(x):return round(x,3)
samples=[]
for rep in REPLAYS:
    ents,ms=load(rep)
    chars=[en for en in ents if "MovementSpeed" in en.hist and "Health" in en.last]
    bytgt=collections.defaultdict(list)
    for b in ents:
        if is_buff(b.ty) and "Target" in b.last:bytgt[b.last["Target"]].append(b)
    for c in chars:
        evs=bytgt.get((c.e,c.g),[])
        t_end=c.end or max(ms)
        msh=c.hist["MovementSpeed"];cast=c.hist.get("IsCasting",[]);post=c.hist.get("IsPostCasting",[])
        # base: mode of ms over ticks with no non-ambient buffs and not mounted
        mi=ci=pi=0;cur=3.75;casting=0;pcast=0;clean=collections.Counter();rows=[]
        for t in range(c.spawn,t_end):
            while mi<len(msh) and msh[mi][0]<=t:cur=msh[mi][1];mi+=1
            while ci<len(cast) and cast[ci][0]<=t:casting=cast[ci][1];ci+=1
            while pi<len(post) and post[pi][0]<=t:pcast=post[pi][1];pi+=1
            act=[b for b in evs if b.spawn<=t and (b.end is None or b.end>t)]
            names=tuple(sorted(b.ty for b in act if b.ty not in AMBIENT))
            mounted=any(b.ty=="MountBuff" for b in act)
            if not names and not casting and not pcast and not mounted:clean[cur]+=1
            rows.append((t,cur,casting,pcast,mounted,act))
        # base = most common clean value excluding the engine default 3.75 unless it is the only one
        cl=[(v,n) for v,n in clean.most_common() if v!=3.75 or len(clean)==1]
        if not cl:continue
        base=cl[0][0]
        for t,cur,casting,pcast,mounted,act in rows:
            if casting or pcast or mounted:continue
            names=tuple(sorted(b.ty for b in act if b.ty not in AMBIENT))
            if len(names)==1:single[names[0]][round(cur/base,2)]+=1
            if len(act)>0:
                sl=[b for b in act if b.ty=="Slow"]
                key=tuple(sorted(b.ty for b in act if b.ty not in AMBIENT))
                if any(k in("Slow","Ignite") for k in key) and all(k in NEUTRAL|{"Slow","Ignite"} for k in key):
                    samples.append((rep,c.ty,t,base,cur,[(b.ty,b.last.get("SlowFactor")) for b in act if b.ty in("Slow","Ignite")]))
print("single-buff ratio ms/base (ticks, not casting):")
for ty,c in sorted(single.items(),key=lambda kv:-sum(kv[1].values()))[:40]:
    tot=sum(c.values());m=c.most_common(3)
    print("  %-30s ticks=%5d top=%s"%(ty,tot,[(k,round(v/tot,2)) for k,v in m]))
json.dump(samples,open(os.path.join(SCRATCH,"ms_pair_samples.json"),"w"))
print(len(samples),"pair samples")
