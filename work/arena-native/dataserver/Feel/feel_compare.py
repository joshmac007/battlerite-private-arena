"""Side-by-side table of FeelProbe reports (specs/feel.md).
Usage: python -I feel_compare.py reports/feel-*.json  [> reports/feel-compare.txt]"""
import json, sys
sets = {}
for p in sys.argv[1:]:
    r = json.load(open(p))
    for k, v in r['sets'].items(): sets[k] = v
names = list(sets)
def fmt(x):
    if isinstance(x, dict) and 'n' in x:
        if x['n'] == 0: return 'n=0'
        return 'n=%d p5=%s p25=%s p50=%s p75=%s p95=%s mean=%s' % (x['n'], x.get('p5'), x.get('p25'), x.get('p50'), x.get('p75'), x.get('p95'), x.get('mean'))
    if isinstance(x, dict):
        tot = sum(v for v in x.values() if isinstance(v, (int, float))) or 1
        items = sorted(x.items(), key=lambda kv: -kv[1] if isinstance(kv[1], (int, float)) else 0)[:9]
        return ' '.join('%s:%d(%.0f%%)' % (k, v, 100.0 * v / tot) for k, v in items if isinstance(v, (int, float)))
    return str(x)
print('sets: ' + ', '.join('%s (files %d, envelopes %d, frames %d)' % (n, sets[n]['files'], sets[n]['envelopes'], sets[n]['inputFrames']) for n in names))
for sec in ['cadence', 'clock', 'movement', 'casts']:
    print('\n## ' + sec)
    keys = []
    for n in names:
        for k in sets[n][sec]:
            if k not in keys: keys.append(k)
    for k in keys:
        print('- ' + k)
        for n in names:
            print('    %-16s %s' % (n, fmt(sets[n][sec].get(k))))
