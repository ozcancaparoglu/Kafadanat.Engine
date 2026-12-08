exec(open('model.py').read().split("cut=int(len(data)*0.6)")[0])
cut=int(len(data)*0.6); test=data[cut:]
test_ids={r['raceId'] for r,_ in test}
big=[]
for l in open(S+'all.jsonl'):
    r=json.loads(l)
    if r['raceId'] in test_ids or r['date']>=test[0][0]['date']: continue
    hs=[h for h in r['horses'] if not h['scratched']]
    if len(hs)>=4: big.append((r,hs))
print(len(big),'races with AGF to learn from (before',test[0][0]['date'],')')
use=[k for k in keys if k not in MARKET]
Xte,yte,gte,ate=build(test,use)
nm=names(use,data)
def target(a,g):
    t=np.full(len(a),np.nan)
    for gi in np.unique(g):
        m=g==gi; v=a[m]; ok=~np.isnan(v)&(v>0)
        if ok.sum()<3: continue
        lv=np.log(v[ok]); t_=np.full(m.sum(),np.nan); t_[ok]=lv-lv.mean(); t[m]=t_
    return t
tte=target(ate,gte); ok2=~np.isnan(tte)
def evaluate(label,train_sets):
    Xs=[];ts=[]
    for tr in train_sets:
        X,_,g,a=build(tr,use); t=target(a,g); ok=~np.isnan(t); Xs.append(X[ok]); ts.append(t[ok])
    A=np.vstack(Xs); t=np.concatenate(ts)
    w=np.linalg.solve(A.T@A+5.0*np.eye(A.shape[1]),A.T@t)
    pred=Xte@w
    r2=1-((tte[ok2]-pred[ok2])**2).sum()/((tte[ok2])**2).sum()
    hp=[];hr=[];lk=[]
    for gi in np.unique(gte):
        m=np.where(gte==gi)[0]; y=yte[m]
        a=np.where(np.isnan(tte[m]),-9,tte[m])
        hp.append(y[np.argsort(-pred[m],kind='stable')[:3]].sum()/3); hr.append(y[np.argsort(-a,kind='stable')[:3]].sum()/3); lk.append(min(3,len(m))/len(m))
    hp=np.array(hp);hr=np.array(hr);lk=np.array(lk)
    g,lo,hi=boot(hp,lk); g2,lo2,hi2=boot(hp,hr)
    print(f'{label:34s} horses {len(t):6d}  R2 {r2:.2f}  top3 {hp.mean():.1%}  gain vs luck {g:+.1f} ({lo:+.1f}..{hi:+.1f})  vs real AGF {g2:+.1f} ({lo2:+.1f}..{hi2:+.1f})  [real AGF {hr.mean():.1%}]')
evaluate('learned from the 300 early races',[data[:cut]])
evaluate('learned from all races before test',[big])
