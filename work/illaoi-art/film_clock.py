"""Map a host tick into the native MP4 using optional decoded-frame measurements."""
from bisect import bisect_right
import json

def interp(samples,tick):
    index=max(1,min(len(samples)-1,bisect_right(samples,(tick,float('inf')))))
    (a,ta),(b,tb)=samples[index-1:index+1]
    return ta+(tb-ta)*(tick-a)/(b-a)

def clock(folder):
    sync=json.loads((folder/'sync.json').read_text(encoding='utf-8-sig'))
    samples=sorted(dict(sync['samples']).items())
    measured=folder/'film-clock.json'
    if not measured.is_file():
        return lambda tick: interp(samples,tick)
    saved=json.loads(measured.read_text())
    anchors=sorted((int(x['tick']),float(x['seconds'])) for x in saved['anchors'])
    if len(anchors)<2 or any(a[1]>=b[1] for a,b in zip(anchors,anchors[1:])):
        raise ValueError('Decoded film clock anchors must increase')
    def at(tick):
        if anchors[0][0]<=tick<=anchors[-1][0]:
            return interp(anchors,tick)
        # Outside the visually measured plays retain the encoder clock's
        # slope and carry only the nearest measured offset.
        edge=anchors[0] if tick<anchors[0][0] else anchors[-1]
        return interp(samples,tick)+edge[1]-interp(samples,edge[0])
    return at
