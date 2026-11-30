"""Render reports/ability_constants.json as the markdown constants table used in specs/cast-pipeline.md."""
import json, sys
d = json.load(open(sys.argv[1]))
skip = {"CCBarShowOnlyOwner","CCBarInvertDirection","CCBarShowOwnerAndTarget","CCBarType","CCBarShowOnlyLocal","CCBarPriority","CCBarName","CCBarPriorityLocal","ShowCCBar"}
rows = [c for c in d["constants"] if c["constant"] not in skip]
pres = [c for c in rows if c["rule"] == "presentation" and c["constant"] != "HideCastBar"]
rows = [c for c in rows if c not in pres]
def short(v):
    return v if len(v) <= 14 else v[:12] + ".."
rows.sort(key=lambda c: (c["rule"], -c["nonDefault"], c["constant"]))
out = ["| constant | type | default | non-default / %d | rule | common non-default values (count) |" % d["abilityCount"], "|---|---|---|---:|---|---|"]
for c in rows:
    tv = ", ".join("%s (%d)" % (short(v), n) for v, n in c["topValues"][:4])
    out.append("| %s | %s | %s | %d | %s | %s |" % (c["constant"], c["type"], short(str(c["default"])) if c["default"] is not None else "(none)", c["nonDefault"], c["rule"], tv))
out.append("")
out.append("Presentation-only constants (assets, voice, SCT, preview ids): " + ", ".join("%s %d" % (c["constant"], c["nonDefault"]) for c in pres) + ".")
print("\n".join(out))
