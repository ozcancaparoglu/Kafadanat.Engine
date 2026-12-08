exec(open('ablate.py').read().split("print(len(big)")[0])
# 1) each new feature alone: share of the real top 3 found (ties = expected value), all races with results
def single(feature, higher):
    res=[];lk=[]
    for r,hs in rich:
        n=len(hs); v=[]
        for h in hs:
            f=extra(h,n,{'gate','equip'}); x=f.get(feature); v.append(np.nan if x is None else x)
        v=np.array(v,float); s=np.where(np.isnan(v),-np.inf,v if higher else -v)
        inn=np.array([1.0 if (h['pos'] and 1<=h['pos']<=3) else 0.0 for h in hs])
        order=np.argsort(-s,kind='stable'); 
        # expected hits with ties
        hits=0;taken=0;i=0;srt=s[order];idx=order
        while i<n and taken<3:
            j=i
            while j<n and srt[j]==srt[i]: j+=1
            grp=idx[i:j]; room=3-taken
            hits+= inn[grp].sum() if len(grp)<=room else inn[grp].sum()*room/len(grp)
            taken+=min(room,len(grp)); i=j
        res.append(hits/3); lk.append(min(3,n)/n)
    return boot(np.array(res),np.array(lk))
print('each new field alone, all',len(rich),'races with a result (gain over luck, 95% range):')
for f in ['x.gate_rel','x.gate_inner','x.equip_count','x.eq_KG','x.eq_DB','x.eq_SK','x.eq_K']:
    for hi in (True,False):
        g=single(f,hi); print(f'   {f:15s} {"high" if hi else "low":5s} {g[0]:+5.1f} ({g[1]:+5.1f}..{g[2]:+5.1f})')
# distance: does a criterion's usefulness change with distance? (handicap, last race, jockey, weight) short vs long
def by_distance(key,higher,lo,hi_):
    res=[];lk=[]
    for r,hs in rich:
        d=r.get('distance')
        if not d or not (lo<=d<hi_): continue
        n=len(hs); v=np.array([h['facts'].get(key,np.nan) for h in hs],float)
        if key.startswith('horse.last6') or key=='kgs.days': v=np.where(v==0,np.nan,v)  # 0 = did not finish = missing
        s=np.where(np.isnan(v),-np.inf,v if higher else -v)
        inn=np.array([1.0 if (h['pos'] and 1<=h['pos']<=3) else 0.0 for h in hs])
        order=np.argsort(-s,kind='stable'); hits=0;taken=0;i=0;srt=s[order]
        while i<n and taken<3:
            j=i
            while j<n and srt[j]==srt[i]: j+=1
            grp=order[i:j]; room=3-taken
            hits+= inn[grp].sum() if len(grp)<=room else inn[grp].sum()*room/len(grp); taken+=min(room,len(grp)); i=j
        res.append(hits/3); lk.append(min(3,n)/n)
    if len(res)<15: return None
    g=boot(np.array(res),np.array(lk)); return len(res),g
print('\ndoes a criterion work differently by distance? (gain over luck; races with a known distance only)')
for key,hi in [('horse.handicap',True),('horse.last6_6',False),('jockey.win_rate_1',True),('horse.weight',True),('training.400m',False),('horse.win_rate_1',True)]:
    row=[]
    for lo,hi_,name in [(0,1300,'<1300'),(1300,1700,'1300-1699'),(1700,9999,'1700+')]:
        r=by_distance(key,hi,lo,hi_)
        row.append(f'{name}: '+('n/a' if r is None else f'{r[1][0]:+5.1f} (n={r[0]})'))
    print(f'   {key:20s} '+'   '.join(row))
