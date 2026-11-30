"""Loader for EffectsDump.jsonl: per-entity lifetimes with field histories.
Python: work/team-arena/editor/.venv/Scripts/python.exe -I
"""
import json,re,os,collections
HERE=os.path.dirname(os.path.abspath(__file__))
SCRATCH=os.environ.get("FX_SCRATCH") or r"C:\Users\joshm\AppData\Local\Temp\claude\2e47f53e005704c4\daa15bf4-aec6-4e65-a477-86c4c49c9729\scratchpad\effects"
REPLAYS=["261124-053721","261124-055058","261124-060238","261126-032744"]
TICK=1/30.0

def parse_val(s):
    try: return float(s)
    except: pass
    m=re.match(r"\{ Id: (\d+) Gen: (\d+)\}",s)
    if m: return (int(m.group(1)),int(m.group(2)))
    m=re.match(r"\{X:(-?[\d.]+) Y:(-?[\d.]+)\}",s)
    if m: return (float(m.group(1)),float(m.group(2)))
    return s

class Ent:
    __slots__=("rep","e","g","ty","spawn","end","hist","xy","last")
    def __init__(s,rep,e,g,ty,t):
        s.rep=rep;s.e=e;s.g=g;s.ty=ty;s.spawn=t;s.end=None;s.hist=collections.defaultdict(list);s.xy=[];s.last={}
    def set(s,t,k,v):
        if s.last.get(k)!=v:
            s.hist[k].append((t,v));s.last[k]=v
    def val(s,k,t):
        """value of k at tick t (forward fill), None if unseen"""
        r=None
        for tt,v in s.hist.get(k,()):
            if tt<=t:r=v
            else:break
        return r

def load(rep):
    """-> list[Ent], dict ms_by_tick"""
    live={};out=[];ms={}
    with open(os.path.join(SCRATCH,rep+".jsonl"),encoding="utf-8") as f:
        for line in f:
            d=json.loads(line);t=d["t"];ms[t]=d["ms"];e=d["e"]
            if d["k"]=="r":
                en=live.pop(e,None)
                if en is not None: en.end=t
                continue
            en=live.get(e)
            if d["k"]=="s" and (en is None or en.g!=d["g"]):
                en=Ent(rep,e,d["g"],d["ty"],t);live[e]=en;out.append(en)
            if en is None: continue
            for k,v in d["f"].items(): en.set(t,k,parse_val(v))
            if "x" in d: en.xy.append((t,d["x"],d["y"]))
    return out,ms

import sys
sys.path.insert(0,os.path.join(HERE,"..","cast"))
from gp_model import Gp
GAMEPLAY_JSON=os.path.join(SCRATCH,"gameplay.json") if os.path.exists(os.path.join(SCRATCH,"gameplay.json")) else os.path.join(SCRATCH,"..","gameplay.json")
_gp=None
def gp():
    global _gp
    if _gp is None:_gp=Gp(GAMEPLAY_JSON)
    return _gp
def ids_of(name):
    return gp().byname.get(name,[])
def is_buff(name,anc=40):
    g=gp()
    return any(i==anc or anc in g.ancestors(i) for i in ids_of(name))
