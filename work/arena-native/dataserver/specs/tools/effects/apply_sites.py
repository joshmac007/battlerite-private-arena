r"""Histogram of (StackType, priority) at client `#Jcc.Apply` call sites (heuristic IL pattern).
usage: python -I apply_sites.py <DumpIL output of the client #f types>"""
import re,sys,collections
txt=open(sys.argv[1],encoding="utf-8",errors="replace").read().split("\n")
ops=[l.strip().split(" ",2) for l in txt]
c=collections.Counter();n=0
names=["Additive","Multiplicative","MultiplicativeBaseAdd","Set","SetMax","SetMin"]
def small(o):
    m=re.match(r"ldc\.i4\.(\d)$",o[1]) if len(o)>1 else None
    if m:return int(m.group(1))
    if len(o)>2 and o[1]=="ldc.i4.s":return int(o[2])
    if len(o)>2 and o[1]=="ldc.i4":return int(o[2])
    return None
for i,o in enumerate(ops):
    if len(o)>2 and o[1]=="call" and o[2].startswith("#pcc.#Jcc::Apply"):
        n+=1
        # walk back: bool, DataTable (ldloc after initobj), initobj, ldloca, prio, value, stack
        j=i-1
        while j>0 and ops[j][1]!="initobj":j-=1
        if i-j>6:c["?far"]+=1;continue
        k=j-1
        if ops[k][1].startswith("ldloca"):k-=1
        pr=small(ops[k]);
        if pr is None:c["?prio-nonconst"]+=1;continue
        # value push: 1 instruction (ldloc/ldarg) or more; stack type is the const before it, search back 4
        st=None
        for t in range(k-1,k-6,-1):
            s=small(ops[t]);
            if s is not None and 0<=s<=5 and ops[t][1].startswith("ldc.i4.") and ops[t][1]!="ldc.i4.s":st=s;break
        c[(names[st] if st is not None else "?",pr)]+=1
print("sites",n)
for k,v in c.most_common():print(v,k)
