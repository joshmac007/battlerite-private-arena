from pathlib import Path
import sys
base=Path(__file__).parent
sys.path.insert(0,str(base/'inspect'))
import dnfile
from dncil.cil.body.reader import read_method_body_from_bytes
pe=dnfile.dnPE(str(base/'client/Battlerite_Data/Managed/MergedUnity.dll'),clr_lazy_load=True)
t=pe.net.mdtables
def show(m,around):
 if not m.Rva:return
 body=read_method_body_from_bytes(pe.get_data(m.Rva,65536))
 out=[]
 for i in body.instructions:
  v=i.operand
  if hasattr(v,'value'):
   idx=v.value & 0xffffff;table=v.value>>24
   if table==0x70:v=str(pe.net.user_strings.get(idx))
   elif table in (4,6,10):v=str(t.tables[table].rows[idx-1].Name)
  out.append(f'{i.offset:x} {i.opcode} {v}')
 for index,line in enumerate(out):
  if around.lower() in line.lower():print('\n'.join(out[max(0,index-3):index+22]))
for ty in t.TypeDef:
 name=str(ty.TypeName)
 if 'CommandLine' in name or 'ClientReplay' in name or 'LogicReplay' in name:
  ms=[el.row for el in ty.MethodList]
  print(name,','.join(str(m.Name) for m in ms)[:500])
  if 'CommandLine' in name:
   for m in ms:show(m,'-playreplay')
