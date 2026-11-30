"""Observed MovementSpeed ratio when >=2 non-neutral buffs are active on a non-casting, non-mounted character.
Usage: python -I combos.py"""
import sys,collections,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
AMBIENT={"ArenaInventoryManagerBuff","RoundFinishedCC","HideCharacterBuff","SpawnSummonBuff","MountBuff"}
NEUTRAL={"HealingPotionBuff","FireWardBuff","HeartsBuff","ToxicBoltDebuff","Barbs","LunarStrikePetrify","Static","Lightbringer","Weaken","BlazeNewBuff","ElectricShieldSecondary","MirrorImage","SearingDisplacement","AstralBeamBuff","PortalBuff","CardShieldBuff","SunriseTrance","ExtendedCelestialSplit","ArcaneCatalyst","EntanglingRootsBuff","SheepTrickDebuff","Stun","Immobilize","SpiritLink","Knockback","SoulBind","Frozen"}
out=collections.defaultdict(collections.Counter);ex={}
for rep in REPLAYS:
    ents,ms=load(rep)
    chars=[en for en in ents if "MovementSpeed" in en.hist and "Health" in en.last]
    bytgt=collections.defaultdict(list)
    for b in ents:
        if is_buff(b.ty) and "Target" in b.last:bytgt[b.last["Target"]].append(b)
    for c in chars:
        evs=bytgt.get((c.e,c.g),[]);t_end=c.end or max(ms)
        msh=c.hist["MovementSpeed"];cast=c.hist.get("IsCasting",[]);post=c.hist.get("IsPostCasting",[])
        # base from ticks with no non-ambient buff
        mi=ci=pi=0;cur=3.75;casting=0;pcast=0;clean=collections.Counter();rows=[]
        for t in range(c.spawn,t_end):
            while mi<len(msh) and msh[mi][0]<=t:cur=msh[mi][1];mi+=1
            while ci<len(cast) and cast[ci][0]<=t:casting=cast[ci][1];ci+=1
            while pi<len(post) and post[pi][0]<=t:pcast=post[pi][1];pi+=1
            act=[b for b in evs if b.spawn<=t and (b.end is None or b.end>t)]
            names=[b.ty for b in act if b.ty not in AMBIENT and b.ty not in NEUTRAL]
            mounted=any(b.ty=="MountBuff" for b in act)
            if not names and not casting and not pcast and not mounted:clean[cur]+=1
            rows.append((t,cur,casting,pcast,mounted,names,act))
        cl=[(v,n) for v,n in clean.most_common() if v!=3.75 or len(clean)==1]
        if not cl:continue
        base=cl[0][0]
        for t,cur,casting,pcast,mounted,names,act in rows:
            if casting or pcast or mounted or len(names)<2:continue
            key="+".join(sorted(names))
            out[key][round(cur/base,2)]+=1
            ex.setdefault(key,(rep,c.ty,t,base,cur,[(b.ty,b.last.get("SlowFactor")) for b in act if b.ty in names]))
for k,v in sorted(out.items(),key=lambda kv:-sum(kv[1].values()))[:30]:
    print("%-55s ticks=%4d %s"%(k,sum(v.values()),v.most_common(4)))
    print("      e.g.",ex[k])
