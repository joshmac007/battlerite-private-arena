"""Shield / Health / Damage-stat rules on Character entities (v410 replays).
S1 shield absorbs before health; S2 Damage stat (scoreboard) vs victim loss; S3 Energy deltas. Usage: python -I health_shield.py"""
import sys,collections,os
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
tot=collections.Counter();ex=[]
dmgmatch=collections.Counter()
for rep in REPLAYS:
    ents,ms=load(rep)
    chars=[en for en in ents if "Health" in en.last and "MaxHealth" not in en.last and "Energy" in en.hist or ("Shield" in en.hist and "Health" in en.last)]
    chars=[en for en in ents if "Health" in en.last and ("Shield" in en.hist or "Energy" in en.hist or "Damage" in en.hist)]
    # per tick deltas
    loss=collections.defaultdict(float);dmg=collections.defaultdict(float)
    for c in chars:
        sh=dict(c.hist.get("Shield",[]));hh=c.hist.get("Health",[])
        ticks=sorted(set(t for t,_ in hh)|set(sh))
        h_prev=None;s_prev=0.0
        for t in ticks:
            h=c.val("Health",t);s=sh.get(t,s_prev) if t in sh else c.val("Shield",t) or 0.0
            if h_prev is not None:
                dh=h_prev-h;ds=s_prev-s
                if dh>1e-6 or ds>1e-6:
                    loss[t]+=max(dh,0)+max(ds,0)
                    if dh>1e-6:
                        tot["health_drop_events"]+=1
                        if s_prev>1e-6:
                            tot["health_drop_with_shield_before"]+=1
                            if s>1e-6:tot["VIOLATION health dropped but shield remains"]+=1
                            else:tot["shield fully consumed in same tick as health drop"]+=1
                    if ds>1e-6:
                        tot["shield_drop_events"]+=1
                        if s<1e-6 or dh>1e-6:tot["shield drop ends at 0 (or health also dropped)"]+=1
                        else:tot["shield drop partial (health untouched)"]+=1
            h_prev=h;s_prev=s
        dd=c.hist.get("Damage",[]);dp=0.0
        for t,v in dd:
            if v>dp+1e-6:dmg[t]+=v-dp
            dp=v
    for t in set(loss)|set(dmg):
        if dmg.get(t,0)>0:
            a,b=dmg[t],loss.get(t,0)
            dmgmatch["equal(<0.05)" if abs(a-b)<0.05 else ("stat<loss" if a<b else "stat>loss")]+=1
print("shield/health:",dict(tot))
print("ticks where some character's Damage stat rose: victim loss (health+shield, all characters, same tick) vs sum of Damage-stat gains:",dict(dmgmatch))
