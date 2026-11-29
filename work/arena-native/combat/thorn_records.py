import sqlite3,json,sys
db=sqlite3.connect("outputs/Battlerite-gameplay.sqlite")
rows=db.execute("select id,name,path,definition_json from objects").fetchall()
for i,n,path,r in rows:
 if n not in sys.argv[1:]:continue
 d=json.loads(r)
 print(i,n,path,d["BaseTypes"])
 for g in ("States","Constants"):
  print(g,[(v["Name"],v["Value"]) for v in d[g] if n!="Thorn" or v["Name"] in ("Ability1","Ability2","MaxHealth","MapCollisionRadius","SpellCollisionRadius","Ability1List")])
