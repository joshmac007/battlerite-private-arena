import sqlite3,sys,json
d=sqlite3.connect('file:outputs/Battlerite-gameplay.sqlite?mode=ro',uri=True)
for i in map(int,sys.argv[1:]):
 n,j=d.execute('select name,definition_json from objects where id=?',(i,)).fetchone(); j=json.loads(j); print(n,j['BaseTypes'])
 for c in j['Constants']:
  print(c['Name'],c.get('Value'))
