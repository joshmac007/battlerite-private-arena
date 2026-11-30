import sys, collections; sys.path.insert(0,'.')
from load import load
R=load()
CFG={'Astronomer':('SunlightAbility',5.5,0.8),'Paladin':('HolyLightAbility',5.5,0.5),'Alchemist':('HealingPotionAbility',6.0,0.8)}
MELEE1={'CrescentStrike','CrescentStrikeSecond','CrescentStrikeCharged','HammerOfJustice','HammerOfJusticeSecond','HammerOfJusticeCharged'}
def lives():
    for rn,r in R.items():
        team={}
        for e in r['spawns']:
            if 'Team' in e['f'] and 'Health' in e['f']: team['#%d'%e['idx']]=e['f']['Team']
        for c in r['spawns']:
            if c['type'] not in CFG: continue
            cid='#%d'%c['idx']; ab,cd,boost=CFG[c['type']]
            end=c.get('rm') or 10**9
            mine=[e for e in r['spawns'] if e['f'].get('Owner')==cid and c['t']<=e['t']<end]
            rel=sorted(set(e['t'] for e in mine if e['f'].get('AbilityType')==ab and e['type']!='EffectEventSpell' and 'Buff' not in e['type']))
            hits=[]
            for e in mine:
                th=e['f'].get('TargetsHit')
                if th and th.startswith('['):
                    ids=[x for x in th[1:-1].split(';') if x]
                    en=[x for x in ids if team.get(x) and team.get(x)!=c['f'].get('Team')]
                    hits.append((e['t'],e['type'],len(en),e['f'].get('AbilityType')))
            yield rn,c,ab,cd,boost,rel,hits,r['ms']
def sim(rel,hits,ms,cd,boost,mode,seq=True,maxc=3, spend='rel', hitfilter=None):
    # event list in ms; returns slack list (ms of remaining recharge when a cast happens with 0 charges -> violation)
    ev=[(ms[t],0,t) for t in rel]+[(ms[t],1,(n,ty)) for t,ty,n,a in hits]
    ev.sort(key=lambda x:(x[0],x[1]))
    charges=maxc; timers=[]  # remaining ms per recharging charge (seq: only first runs)
    last=None; viol=[]; margins=[]
    for now,k,x in ev:
        if last is not None:
            dt=now-last
            if seq:
                while timers and dt>0:
                    if timers[0]<=dt: dt-=timers[0]; timers.pop(0); charges+=1
                    else: timers[0]-=dt; dt=0
            else:
                nt=[]
                for tm in timers:
                    if tm<=dt: charges+=1
                    else: nt.append(tm-dt)
                timers=nt
        last=now
        if k==0:
            if charges<=0:
                viol.append(min(timers) if timers else 0); 
                # force: take soonest charge
                if timers: timers.pop(0 if seq else timers.index(min(timers)))
                charges+=1
            margins.append(charges)
            charges-=1; timers.append(cd*1000)
        else:
            n,ty=x
            if hitfilter and not hitfilter(ty): continue
            red = boost*1000*(n if mode=='target' else (1 if n>0 else 0)) if mode else 0
            if red and timers:
                if seq: 
                    timers[0]-=red
                    while timers and timers[0]<=0:
                        carry=-timers[0]; timers.pop(0); charges+=1
                        if timers: timers[0]-=carry  # carry over
                else:
                    timers=[t-red for t in timers]
    return viol,margins
if __name__=='__main__':
    L=list(lives())
    for name,mode,seq,filt in [('none',None,True,None),('none-par',None,False,None),('cast-any',  'cast',True,None),('target-any','target',True,None),('target-M1','target',True,lambda ty: ty in MELEE1),('cast-M1','cast',True,lambda ty: ty in MELEE1),('target-any-par','target',False,None)]:
        tot=collections.Counter(); vs=[]
        for rn,c,ab,cd,boost,rel,hits,ms in L:
            v,m=sim(rel,hits,ms,cd,boost,mode,seq,hitfilter=filt)
            tot[c['type']+' casts']+=len(rel); tot[c['type']+' viol']+=len(v); vs+=v
            tot[c['type']+' at1']+=sum(1 for x in m if x==1)
        print(name, dict(tot), 'viol ms', sorted(int(x) for x in vs)[-8:])
