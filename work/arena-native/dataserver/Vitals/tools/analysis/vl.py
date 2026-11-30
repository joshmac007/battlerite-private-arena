import json,collections,os
SC=os.environ.get('FX_SCRATCH') or os.path.join(os.path.dirname(os.path.abspath(__file__)),'..','effects')  # EffectsDump JSONL (specs/tools/effects/run_all.ps1)
REPS=["261124-053721","261124-055058","261124-060238","261126-032744"]
def load(rep):
    ents={};ms={};gen={}
    for line in open(os.path.join(SC,rep+'.jsonl'),encoding='utf-8'):
        d=json.loads(line);t=d['t'];ms[t]=d['ms'];key=d['e']
        if d['k']=='r':
            if key in gen: ents[gen[key]]['end']=t; del gen[key]
            continue
        if d['k']=='s' and (key not in gen or ents[gen[key]]['g']!=d['g']):
            k2=(d['e'],d['g'],t);gen[key]=k2;ents[k2]={'ty':d['ty'],'g':d['g'],'spawn':t,'end':None,'ev':[]}
        if key not in gen: continue
        ents[gen[key]]['ev'].append((t,d['f']))
    return ents,ms
def champs(ents):
    out={}
    for k,v in ents.items():
        keys=set()
        for _,f in v['ev'][:5]: keys|=set(f)
        if 'ControlledBy' in keys and 'AbilityStateSystem' in keys: out[k]=v
    return out
def series(v,field):
    return [(t,f[field]) for t,f in v['ev'] if field in f]
DEF={'Health':None,'MaxRecoveryHealth':None,'Shield':0.0,'Energy':0.0,'Rage':0.0,'IsDead':0.0,'RageTickTimer':0.0,'Damage':0.0,'ImmuneToHeals':0.0,'IsUnHitable':0.0,'IsImmaterial':0.0,'DisablePickUps':0.0,'TimeOfDeath':0.0,'IsReady':0.0}
def timeline(v,fields):
    """dict tick->{field:value} forward filled from spawn to last event"""
    cur={f:DEF.get(f) for f in fields};out={};evs=v['ev'];i=0
    last=v['end'] if v['end'] is not None else evs[-1][0]
    for t in range(v['spawn'],last+1):
        while i<len(evs) and evs[i][0]==t:
            for f in fields:
                if f in evs[i][1]:
                    x=evs[i][1][f]
                    try:x=float(x)
                    except:pass
                    cur[f]=x
            i+=1
        out[t]=dict(cur)
    return out
