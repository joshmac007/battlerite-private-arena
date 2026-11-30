import gzip, collections, pickle, os
def load(path=os.path.join(os.path.dirname(os.path.abspath(__file__)),'all.tsv.gz')):
    pk = path + '.pkl'
    if os.path.exists(pk): return pickle.load(open(pk,'rb'))
    recs = {}
    cur = None
    for line in gzip.open(path,'rt',encoding='utf-8'):
        p = line.rstrip('\n').split('\t')
        k = p[0]
        if k == 'REC':
            cur = {'ms':{}, 'spawns':[], 'ents':{}, 'upd':collections.defaultdict(list)}
            recs[p[1]] = cur
        elif k == 'T': cur['ms'][int(p[1])] = int(p[2])
        elif k == 'X':
            key=(int(p[2]),int(p[3]))
            e = cur['ents'].get(key)
            if e and 'rm' not in e: e['rm']=int(p[1])
        else:
            t=int(p[1]); key=(int(p[2]),int(p[3]))
            f = dict(x.split('=',1) for x in p[5].split('\x1f') if '=' in x) if len(p)>5 and p[5] else {}
            if k=='S' and (key not in cur['ents'] or 'rm' in cur['ents'][key]):
                e={'t':t,'idx':key[0],'gen':key[1],'type':p[4],'f':dict(f)}
                cur['ents'][key]=e; cur['spawns'].append(e)
            cur['upd'][key].append((t,f))
    for r in recs.values(): r['upd']=dict(r['upd'])
    pickle.dump(recs, open(pk,'wb'))
    return recs
