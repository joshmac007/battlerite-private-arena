import sys,os,re
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from fx import *
g=gp();pat=re.compile(sys.argv[1]);pp=re.compile(sys.argv[2]) if len(sys.argv)>2 else None
for r in g.rows.values():
    if pp and not pp.search(r["Path"]+"\\"+r["Name"]):continue
    for c in r["Constants"]:
        if pat.search(c["Name"]):print(r["Id"],r["Path"],r["Name"],c["Name"],c["Value"][:50])
