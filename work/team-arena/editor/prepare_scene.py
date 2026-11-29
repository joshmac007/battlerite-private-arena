from pathlib import Path
from shutil import copy2
from uuid import UUID
import json
import UnityPy
from map_assets import lab, bundles, content, assets

data = lab / "client/Battlerite_Data"
original = lab / "original-ui"
original.mkdir(exist_ok=True)
for filename in ("globalgamemanagers", "globalgamemanagers.assets", "level0"):
    dest = data / filename
    backup = original / filename
    if not backup.exists():
        copy2(dest, backup)
    env = UnityPy.load(str(backup))
    if filename == "level0":
        # The only field of the offline behaviour is its inherited Unity header.
        component = env.file.objects[15]
        assert component.get_raw_data()[16:28] == bytes.fromhex("010000008e01000000000000")
        component.set_raw_data(component.get_raw_data()[:32])
    elif filename.endswith(".assets"):
        script = env.file.objects[398]
        info = script.read_typetree()
        assert info["m_ClassName"] == "NewUITest"
        info.update(m_Name="OfflineTraining", m_ClassName="OfflineTraining", m_Namespace="",
                    m_AssemblyName="OfflineTraining.dll")
        script.save_typetree(info)
    else:
        manager = next(o for o in env.objects if o.type.name == "MonoManager")
        info = manager.read_typetree()
        info["m_AssemblyNames"].append("OfflineTraining.dll")
        manager.save_typetree(info)
        settings = next(o for o in env.objects if o.type.name == "PlayerSettings")
        player = settings.read_typetree()
        player["forceSingleInstance"] = False
        settings.save_typetree(player)
    dest.write_bytes(env.file.save())

by_hash = {r[1][0]: r for r in content}
by_name = {name.decode(): row for row in assets for name in row[4]}
roles = {"scene":"TrialsofMountAras", "dummy":"TargetDummies_Standard_LOD00_rig",
         "hero":"Alchemist_Standard_LOD00_rig", "heroTexture":"Alchemist_Standard_diffuse01",
         "dummyTexture":"TargetDummies_Diffuse01"}
if (lab/"retail-roster.json").is_file():
    roles["select"]="ChampionSelectView"
assert UUID(bytes_le=by_name[roles["scene"]][1][0]).hex == "37bc7bd5353c26b4e93cb844b3c67c12"
seen = set()
lines = []
def visit(record):
    key = record[1][0]
    if key in seen:
        return
    seen.add(key)
    for dep in record[7]:
        visit(by_hash[dep])
    filename = record[9][0].decode().replace("\\","/")
    assert (bundles / filename).is_file()
    lines.append(filename)

parts = {role:content[by_name[name].get(3,[0])[0]] for role,name in roles.items()}
for record in parts.values():
    visit(record)
out = lab / "client"
(out / "training-bundles.txt").write_text("\n".join(lines), encoding="ascii")
for role, record in parts.items():
    print(role, record[9][0].decode())
markers = content[by_name["MapObjects_TrialsOfMountAras_Training"][3][0]]
marker_env = UnityPy.load(str(bundles / markers[9][0].decode()))
for obj in marker_env.objects:
    if obj.type.name != "GameObject":
        continue
    go = obj.read()
    if go.m_Name != "MapObject_TargetDummy":
        continue
    tr = go.m_Component[0][-1].deref().read()
    parent = tr.m_Father.deref().read()
    if parent.m_GameObject.deref().read().m_Name == "Centre":
        assert abs(parent.m_LocalRotation.w-1) < 0.00001
        x = parent.m_LocalPosition.x + tr.m_LocalPosition.x
        z = parent.m_LocalPosition.z + tr.m_LocalPosition.z
        (out / "training-marker.txt").write_text(f"{x:g} {z:g}\n", encoding="ascii")
        break
else:
    raise ValueError("Training centre dummy marker missing")
(out / "training-roles.txt").write_text("\n".join(
    role + "=" + r[9][0].decode().replace("\\", "/") for role,r in parts.items()),encoding="ascii")
print("Required bundles",len(seen))
if "select" in roles:
    lookup={key.lower():key for key in by_name}
    profiles=json.loads((lab/"retail-roster.json").read_text())
    definitions=[]
    for champion,profile in profiles.items():
        seen.clear()
        lines.clear()
        stem=profile["model"].split("_")[0].lower()
        if stem=="ranidassassin":stem="ranid"
        names=[profile["model"],profile["texture"]]
        for suffixes in (("_presentation_idle","_presentationidle_loop","_presentationidle"),("_run_forward",)):
            names.append(next((lookup[stem+s] for s in suffixes if stem+s in lookup),""))
        paths=[]
        for name in names:
            if not name:
                paths.append("")
                continue
            record=content[by_name[name].get(3,[0])[0]]
            visit(record)
            paths.append(record[9][0].decode().replace(chr(92),"/"))
        definitions.append(dict(id=champion,names=names,paths=paths,bundles=list(lines)))
    (out/"arena-models.json").write_text(json.dumps(dict(models=definitions)),encoding="utf-8")
