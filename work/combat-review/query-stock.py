import sqlite3,sys,re,json
db=sqlite3.connect('file:outputs/Battlerite-gameplay.sqlite?mode=ro',uri=True)
print(db.execute('select * from sources').fetchall())
def query():
 for i,n,path,raw in db.execute('select id,name,path,definition_json from objects'):
  if not re.search(sys.argv[1], n+' '+path,re.I):continue
  d=json.loads(raw)
  if 'Battlerite' in path or 'Outfit' in path:continue
  c={x['Name']:x.get('Value') for x in d.get('Constants',[])}
  print(n,path,i,' '.join(f'{k}={v}' for k,v in c.items() if re.search('casttime|damage|cooldown|duration|knockback|projectile|castobject|weaponcharge|healing|speed|input',k,re.I) and len(str(v))<30))
query()
