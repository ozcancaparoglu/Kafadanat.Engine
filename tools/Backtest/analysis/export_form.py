exec(open('ablate.py').read().split("print(len(big)")[0])
groups=set()
Xb,_,gb,ab=build(big,groups); tb=target(ab,gb); ok=~np.isnan(tb)
A=Xb[ok]; w=np.linalg.solve(A.T@A+5.0*np.eye(A.shape[1]),A.T@tb[ok])
print('trained on',len(big),'races,',ok.sum(),'horses,',A.shape[1],'columns')
Xr,yr,gr,ar=build(rich,groups)
pred=Xr@w
out=open(S+'facts_form.jsonl','w'); k=0
for gi,(r,hs) in enumerate(rich):
    m=np.where(gr==gi)[0]; s=pred[m]
    e=np.exp(s-s.max()); share=100*e/e.sum()
    horses=[]
    for h,sv,sh in zip(hs,s,share):
        f=dict(h['facts']); f['kf.form_log']=float(sv); f['kf.form_share']=float(sh)
        horses.append({'id':h['id'],'pos':h['pos'],'scratched':False,'facts':f})
    out.write(json.dumps({'raceId':r['raceId'],'date':r['date'],'horses':horses})+'\n')
out.close(); print('written',len(rich))
np.save(S+'form_w.npy',w)
