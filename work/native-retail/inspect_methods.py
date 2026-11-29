from pathlib import Path
import sys
source = Path(__file__).with_name("read_replay.py")
exec(source.read_text().split("for ty in t.TypeDef:")[0])
for ty in t.TypeDef:
    name = str(ty.TypeName)
    if name not in sys.argv[1:]:
        continue
    print(name)
    for el in ty.MethodList:
        m = el.row
        print(m.Name, m.Signature.value.hex(), [str(p.row.Name) for p in m.ParamList])
        if str(m.Name) in ("PlayReplay","PlayReplayFile","InitializePlayReplayParams","EditReplay","Load"):
            if name != "CommandLineSettings":
                body = read_method_body_from_bytes(pe.get_data(m.Rva,65536))
                for ins in body.instructions:
                    v = ins.operand
                    if hasattr(v,'value'):
                        idx=v.value & 0xffffff
                        tab=v.value>>24
                        if tab==0x70: v = str(pe.net.user_strings.get(idx))
                        elif tab in (4,6,10): v = str(t.tables[tab].rows[idx-1].Name)
                    print(' ', ins.opcode,v)
