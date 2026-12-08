exec(open('model.py').read().split("cut=int(len(data)*0.6)")[0])
cut=int(len(data)*0.6); train=data[:cut]; test=data[cut:]
use=[k for k in keys if k not in MARKET]
Xtr,ytr,gtr,atr=build(train,use); Xte,yte,gte,ate=build(test,use)
nm=names(use,data)
def target(a,g):
    # within-race AGF share, log, centered per race
    t=np.full(len(a),np.nan)
    for gi in np.unique(g):
        m=g==gi; v=a[m]
        ok=~np.isnan(v)&(v>0)
        if ok.sum()<3: continue
        lv=np.log(v[ok]); t_=np.full(m.sum(),np.nan); t_[ok]=lv-lv.mean(); t[m]=t_
    return t
ttr=target(atr,gtr); tte=target(ate,gte)
ok=~np.isnan(ttr); 
l2=5.0
A=Xtr[ok]; w=np.linalg.solve(A.T@A+l2*np.eye(A.shape[1]),A.T@ttr[ok])
ok2=~np.isnan(tte); pred=Xte@w
r2=1-((tte[ok2]-pred[ok2])**2).sum()/((tte[ok2])**2).sum()
print(f'AGF explained by non-market facts (log share, within race): R2 on later races = {r2:.2f}')
# rank agreement and top-3 overlap with the real AGF top 3
sp=[];ov=[];ovl=[]
for gi in np.unique(gte):
    m=np.where((gte==gi)&ok2)[0]
    if len(m)<4: continue
    a=tte[m]; p=pred[m]
    ra=np.argsort(np.argsort(-a)); rp=np.argsort(np.argsort(-p))
    sp.append(np.corrcoef(ra,rp)[0,1])
    ov.append(len(set(np.argsort(-a)[:3])&set(np.argsort(-p)[:3]))/3); ovl.append(3/len(m))
print(f'rank correlation with real AGF: {np.nanmean(sp):.2f};  predicted top 3 contains {np.mean(ov):.1%} of the real AGF top 3 (luck {np.mean(ovl):.1%})')
idx=np.argsort(-np.abs(w))[:15]
print('what drives AGF (standardised, + = more played):')
for i in idx: print(f'   {nm[i]:32s} {w[i]:+.3f}')
# does predicted-AGF rank the real finish as well as real AGF does?
h_pred=[];h_real=[]
for gi in np.unique(gte):
    m=np.where(gte==gi)[0]
    y=yte[m]
    p=pred[m]; a=np.where(np.isnan(tte[m]),-9,tte[m])
    h_pred.append(y[np.argsort(-p,kind='stable')[:3]].sum()/3); h_real.append(y[np.argsort(-a,kind='stable')[:3]].sum()/3)
print(f'top-3 hits on later races: real AGF {np.mean(h_real):.1%}, AGF rebuilt from non-market facts {np.mean(h_pred):.1%}')
