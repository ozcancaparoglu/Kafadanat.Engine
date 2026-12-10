import json, re, os
import numpy as np
import os
S=os.environ.get('BACKTEST_DATA','.')+'/'
MARKET={'agf.percent','gny.odds'}
def load(path):
    out=[]
    for l in open(path):
        r=json.loads(l)
        hs=[h for h in r['horses'] if not h['scratched']]
        if len(hs)>=4: out.append((r,hs))
    return sorted(out,key=lambda x:x[0]['date'])
def has_result(hs):
    fin=sorted([h for h in hs if h['pos'] and h['pos']>=1],key=lambda h:h['pos'])
    return len(fin)>=3 and fin[0]['pos']==1
rich=[(r,hs) for r,hs in load(S+'rich.jsonl') if has_result(hs)]
cut=int(len(rich)*0.6); test=rich[cut:]; train_res=rich[:cut]
test_ids={r['raceId'] for r,_ in test}; t0=test[0][0]['date']
big=[(r,hs) for r,hs in load(S+'all.jsonl') if r['raceId'] not in test_ids and r['date']<t0]

def base_feats(h):
    return {k:v for k,v in h['facts'].items() if k not in MARKET}
def extra(h,n,groups):
    x={}
    if 'gate' in groups and h['startNo'] is not None:
        x['x.gate_rel']=h['startNo']/n
        x['x.gate_abs']=h['startNo']
        x['x.gate_inner']=1.0 if h['startNo']<=3 else 0.0
    if 'equip' in groups:
        eq=(h['equipment'] or '').split()
        x['x.equip_count']=len(eq)
        for k in ('KG','DB','SK','K'): x['x.eq_'+k]=1.0 if k in eq else 0.0
    return x
BASE_KEYS=['agf.percent']  # placeholder
CAT=None
def catalog_keys():
    c={};tot=0
    for r,hs in big:
        for h in hs:
            tot+=1
            for k in h['facts']: c[k]=c.get(k,0)+1
    return sorted(k for k in c if c[k]/tot>0.2 and k not in MARKET and k not in ('training.1000m','training.1200m','training.1400m','training.200m','training.2200m','horse.form_score'))
CATK=catalog_keys()
IND={k for k in CATK}  # missing indicators for all catalog facts

def build(subset,groups):
    X=[];y=[];g=[];a=[]
    inter_keys=['x.gate_rel','horse.weight','horse.win_rate_1','training.400m','horse.last6_6','horse.handicap','jockey.win_rate_1']
    for gi,(r,hs) in enumerate(subset):
        n=len(hs)
        feats=[{**base_feats(h),**extra(h,n,groups)} for h in hs]
        keys=CATK+sorted({k for f in feats for k in f if k.startswith('x.')} | ({'x.gate_rel','x.gate_abs','x.gate_inner'} if 'gate' in groups else set()) | ({'x.equip_count','x.eq_KG','x.eq_DB','x.eq_SK','x.eq_K'} if 'equip' in groups else set()))
        keys=list(dict.fromkeys(keys))
        dd=((r['distance'] or 1400)-1400)/400.0 if r.get('distance') else 0.0
        cols=[];zmap={}
        for k in keys:
            v=np.array([f.get(k,np.nan) for f in feats],float); miss=np.isnan(v)
            ok=~miss&~((v==0)&(k.startswith('horse.last6') or k=='kgs.days'))
            z=np.zeros(n)
            if ok.sum()>=2 and v[ok].std()>1e-9: z[ok]=(v[ok]-v[ok].mean())/v[ok].std()
            zmap[k]=z; cols.append(z)
            if k in IND: cols.append((~ok).astype(float))
        if 'dist' in groups:
            for k in inter_keys:
                if k in zmap: cols.append(zmap[k]*dd)
        X.append(np.array(cols).T)
        y.append(np.array([1.0 if (h['pos'] and 1<=h['pos']<=3) else 0.0 for h in hs]))
        g.append(np.full(n,gi)); a.append(np.array([h['facts'].get('agf.percent',np.nan) for h in hs]))
    return np.vstack(X),np.concatenate(y),np.concatenate(g),np.concatenate(a)

def target(a,g):
    t=np.full(len(a),np.nan)
    for gi in np.unique(g):
        m=g==gi; v=a[m]; ok=~np.isnan(v)&(v>0)
        if ok.sum()<3: continue
        lv=np.log(v[ok]); t_=np.full(m.sum(),np.nan); t_[ok]=lv-lv.mean(); t[m]=t_
    return t
def boot(a,b=None,n=1000):
    rng=np.random.default_rng(1); d=a if b is None else a-b
    bs=[d[rng.integers(0,len(d),len(d))].mean() for _ in range(n)]
    return d.mean()*100,np.percentile(bs,2.5)*100,np.percentile(bs,97.5)*100
def top3(g,y,score):
    out=[];lk=[]
    for gi in np.unique(g):
        m=np.where(g==gi)[0]
        out.append(y[m][np.argsort(-score[m],kind='stable')[:3]].sum()/3); lk.append(min(3,len(m))/len(m))
    return np.array(out),np.array(lk)

def run(groups,label):
    Xb,_,gb,ab=build(big,groups); tb=target(ab,gb); ok=~np.isnan(tb)
    Xt,yt,gt,at=build(test,groups); tt=target(at,gt); ok2=~np.isnan(tt)
    A=Xb[ok]; w=np.linalg.solve(A.T@A+5.0*np.eye(A.shape[1]),A.T@tb[ok])
    pred=Xt@w
    r2=1-((tt[ok2]-pred[ok2])**2).sum()/((tt[ok2])**2).sum()
    hp,lk=top3(gt,yt,pred); hr,_=top3(gt,yt,np.where(np.isnan(tt),-9,tt))
    g1=boot(hp,lk); g2=boot(hp,hr)
    # does it rank the real AGF top 3?
    ov=[]
    for gi in np.unique(gt):
        m=np.where((gt==gi)&ok2)[0]
        if len(m)<4: continue
        ov.append(len(set(np.argsort(-tt[m])[:3])&set(np.argsort(-pred[m])[:3]))/3)
    print(f'{label:26s} cols {Xb.shape[1]:3d}  R2 {r2:.3f}  hits real-AGF-top3 {np.mean(ov):.1%}  results top3 {hp.mean():.1%} (vs real AGF {g2[0]:+.1f} [{g2[1]:+.1f}..{g2[2]:+.1f}])')
    return pred,gt,yt
print(len(big),'AGF races to learn from;',len(test),'later races with results; real AGF top3 =',f'{top3(*[ (lambda X:X)(v) for v in (build(test,set())[2],build(test,set())[1],np.where(np.isnan(target(build(test,set())[3],build(test,set())[2])),-9,target(build(test,set())[3],build(test,set())[2])))])[0].mean():.1%}')
for groups,label in [(set(),'catalog facts only'),({'gate'},'+ start number'),({'equip'},'+ equipment'),({'dist'},'+ distance (interactions)'),({'gate','equip','dist'},'+ all three')]:
    run(groups,label)
