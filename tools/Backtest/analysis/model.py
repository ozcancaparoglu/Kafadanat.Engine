import json, re, sys
import numpy as np
import os
S=os.environ.get('BACKTEST_DATA','.')+'/'
races=[json.loads(l) for l in open(S+'rich.jsonl')]
races.sort(key=lambda r:r['date'])
MARKET={'agf.percent','gny.odds'}

def parse(h):
    f=dict(h['facts']); x={}
    if h['startNo'] is not None: x['x.start_no']=h['startNo']
    eq=(h['equipment'] or '').split()
    for k in ('KG','DB','SK','K','GKR','SGKR','KKR'):
        pass
    x['x.equip_count']=len(eq)
    for k in ('KG','DB','SK','K'):
        x['x.eq_'+k]=1.0 if k in eq else 0.0
    m=re.match(r'(\d+)y\s+(\w)\s+(\w)',h['ageRaw'] or '')
    if m:
        x['x.age']=int(m.group(1)); x['x.sex_f']=1.0 if m.group(3)=='d' else 0.0; x['x.sex_gelding']=1.0 if m.group(3)=='a' else 0.0
    return {**f,**x}

data=[]
for r in races:
    hs=[h for h in r['horses'] if not h['scratched']]
    fin=sorted([h for h in hs if h['pos'] and h['pos']>=1],key=lambda h:h['pos'])
    if len(hs)<4 or len(fin)<3 or fin[0]['pos']!=1: continue
    data.append((r,hs))
print(len(data),'races')
keys=sorted({k for r,hs in data for h in hs for k in parse(h)})
cnt={k:0 for k in keys}; tot=0
for r,hs in data:
    for h in hs:
        tot+=1
        for k in parse(h): cnt[k]+=1
IND={k for k in keys if cnt[k]/tot<0.95 or k.startswith('horse.last6')}
keys=[k for k in keys if cnt[k]/tot>0.2 and not k.startswith('training.1') and k!='training.200m' and k!='training.2200m' and k!='horse.form_score']

def build(subset, use):
    X=[];y=[];g=[];agf=[]
    for gi,(r,hs) in enumerate(subset):
        feats=[parse(h) for h in hs]
        n=len(hs)
        cols=[]
        for k in use:
            v=np.array([f.get(k,np.nan) for f in feats],float)
            miss=np.isnan(v)
            if k=='x.start_no': v=v/ max(1,n)
            ok=~miss & ~((v==0)&(k.startswith('horse.last6') or k=='kgs.days'))
            z=np.zeros(n)
            if ok.sum()>=2 and v[ok].std()>1e-9:
                z[ok]=(v[ok]-v[ok].mean())/v[ok].std()
            cols.append(z)
            if k in IND: cols.append((~ok).astype(float))
        X.append(np.array(cols).T)
        y.append(np.array([1.0 if (h['pos'] and 1<=h['pos']<=3) else 0.0 for h in hs]))
        g.append(np.full(n,gi))
        agf.append(np.array([h['facts'].get('agf.percent',np.nan) for h in hs]))
    return np.vstack(X),np.concatenate(y),np.concatenate(g),np.concatenate(agf)

def names(use,subset):
    out=[]
    r,hs=subset[0]
    # recompute which columns exist: replicate logic using all data
    for k in use:
        out.append(k)
        # indicator presence depends on missing share; recompute globally
        if k in IND: out.append(k+'[missing]')
    return out

def logistic(X,y,l2=3.0,it=60):
    w=np.zeros(X.shape[1]); b=np.log(y.mean()/(1-y.mean()))
    for _ in range(it):
        z=X@w+b; p=1/(1+np.exp(-z)); W=p*(1-p)
        H=(X.T*W)@X+l2*np.eye(X.shape[1]); gr=X.T@(p-y)+l2*w
        Hb=np.vstack([np.hstack([H,((X.T*W).sum(1))[:,None]]),np.hstack([((X.T*W).sum(1)),[W.sum()]])[None,:]])
        step=np.linalg.solve(Hb,np.append(gr,(p-y).sum()))
        w-=step[:-1]; b-=step[-1]
    return w,b

def hits(subset,X,g,y,score):
    h=[];lk=[]
    for gi in range(len(subset)):
        m=g==gi; s=score[m]; yy=y[m]
        order=np.argsort(-s,kind='stable')[:3]
        h.append(yy[order].sum()/3); lk.append(min(3,m.sum())/m.sum())
    return np.array(h),np.array(lk)

def boot(a,b=None,n=1000):
    rng=np.random.default_rng(1)
    d=a if b is None else a-b
    bs=[d[rng.integers(0,len(d),len(d))].mean() for _ in range(n)]
    return d.mean()*100,np.percentile(bs,2.5)*100,np.percentile(bs,97.5)*100

cut=int(len(data)*0.6); train=data[:cut]; test=data[cut:]
for label,use in [('AGF-free',[k for k in keys if k not in MARKET]),('with market',keys)]:
    Xtr,ytr,gtr,_=build(train,use); Xte,yte,gte,_=build(test,use)
    w,b=logistic(Xtr,ytr)
    htr,_=hits(train,Xtr,gtr,ytr,Xtr@w); hte,lk=hits(test,Xte,gte,yte,Xte@w)
    g,lo,hi=boot(hte,lk)
    print(f'\n== {label}: logistic on within-race features ({Xtr.shape[1]} columns) train {htr.mean():.1%}  test {hte.mean():.1%}  luck {lk.mean():.1%}  gain {g:+.1f} ({lo:+.1f}..{hi:+.1f})')
    nm=names(use,data)
    idx=np.argsort(-np.abs(w))[:14]
    for i in idx: print(f'   {nm[i] if i<len(nm) else i:32s} {w[i]:+.3f}')
