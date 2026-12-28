"""EEG direction specialists. Stacking fits only run-held-out predictions of training runs."""
import numpy as np
from scipy.linalg import solve
from sklearn.svm import SVC
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
from .experiment import TRAIN
from .pair_signals import read,PEOPLE

BASE=("erp","white","rbf","cov","energy","kernel","svm","transfer","onset")
N=len(BASE)
# onset includes the first 500 ms of a prompted trial. Diagnostic only.
PRIMARY=tuple(range(N-1))


def unit(x):
    x=x.reshape(len(x),-1)
    return x/np.maximum(np.linalg.norm(x,axis=1,keepdims=True),1e-12)


def root_inv(x,alpha):
    values,vec=np.linalg.eigh(x)
    return (vec*(alpha*values.mean()+(1-alpha)*np.maximum(values,0)+1e-14)**-.5)@vec.T


def stack(runs):
    y=np.concatenate([r["y"] for r in runs])
    data=[]
    for key in ("wave","power"):
        data.append(np.concatenate([r[key][:18] for r in runs]+[r[key][18:] for r in runs]))
    return *data,y


def basic(wave):
    x=wave.astype(float)
    x-=x.mean(2,keepdims=True)
    return unit(x).reshape(x.shape)


def templates(root):
    # Sufficient statistics for a leave-person-out model, trained on R01–06 only.
    out={}
    for s in PEOPLE:
        out[s]=[]
        for r in read(root,s,TRAIN):
            x=basic(r["wave"][:,:,-64:])
            y=np.r_[r["y"],np.repeat(r["y"],8)]
            def sums(x,y):
                return np.stack([x[y==i].sum(0) for i in range(3)])
            out[s].append((sums(x[:18],y[:18]),sums(x[18:],y[18:]),
                           np.einsum("nct,ndt->cd",x,x,optimize=True)))
    return out


class Donor:
    def __init__(self,stats,s):
        arrays=[r for person in stats if person!=s for r in stats[person]]
        cue,stream,cov=[sum(v) for v in zip(*arrays)]
        W=root_inv(cov,.015)
        self.models=[]
        for t in (cue,stream):
            centered=t-t.mean(0)
            a=W@centered
            self.models.append((W@a/np.linalg.norm(a)).reshape(3,-1).T)

    def scores(self,x):
        return [unit(x)@m for m in self.models]


def second_order(x):
    c=x@x.transpose(0,2,1)
    c=c/np.maximum(np.trace(c,axis1=1,axis2=2)[:,None,None],1e-15)
    val,vec=np.linalg.eigh(c)
    z=(vec*np.log(np.maximum(val,0)[:,None,:]+.15/c.shape[1]))@vec.transpose(0,2,1)
    i,j=np.triu_indices(c.shape[1])
    return z[:,i,j]*np.where(i==j,1,np.sqrt(2))


def fit_map(wave):
    x=basic(wave[:,:,-64:])
    space=root_inv(np.einsum("nct,ndt->cd",x,x,optimize=True),.025)
    time=root_inv(np.einsum("nct,ncu->tu",x,x,optimize=True),.25)
    return space,time


def maps(wave,power,projection):
    space,time=projection
    x=basic(wave[:,:,-64:])
    # The primary feature bank is restricted to the most recent 2 s.
    z=space@x@time
    local=second_order(z[:,[12,13,14,15,16,20,21,22,23,26,27,28,29,30,31,32,35,36,37,38,42,43,44,45,46]])
    b=power[:,:,:,-8:].astype(float)
    band=np.log(np.maximum(1e-28,np.exp(b).reshape(len(x),2,61,4,2).mean(-1)))
    return [unit(x),unit(z),local,band.reshape(len(b),-1),unit(basic(wave))]


def centered(train,test,zscore=False):
    avg=train.mean(0)
    scale=train.std(0).clip(1e-6) if zscore else 1.
    return unit((train-avg)/scale),unit((test-avg)/scale)


def classifier(features,training,labels,donor,mode):
    # Dual ridge, binary SVM and multiple-kernel ridge, each with independent
    # OPEN vs CLOSE and movement vs rest scores. A REST trial never trains direction.
    n=len(labels)
    active=np.flatnonzero(labels!=2)
    y=np.where(labels[active]==1,1.,-1.)
    gate=np.where(labels==2,-1.,.5)
    grams=[]
    for i,x in enumerate(features):
        tr,te=centered(x[training],x,i in (2,3))
        grams.append(te@tr.T)
    a,b,c,d,onset=grams
    r=np.exp(2*(b-1))
    combo=(b+c+d)/3
    def kernel(k):
        square=k[training]
        action=solve(square+.6*np.eye(n),gate,assume_a="pos")
        direct=solve(square[np.ix_(active,active)]+.6*np.eye(len(active)),y,assume_a="pos")
        return np.column_stack((k@action,k[:,active]@direct))
    def svm(k):
        mask=np.arange(n)
        def binary(idx,truth):
            fit=SVC(C=1.,kernel="precomputed",class_weight="balanced").fit(
                k[training][np.ix_(idx,idx)],truth)
            return fit.decision_function(k[:,idx])
        return np.column_stack((binary(mask,gate>0),binary(active,y>0)))
    u=donor[mode]
    cross=np.column_stack(((u[:,0]+u[:,1])*.5-u[:,2],u[:,1]-u[:,0]))
    return np.stack([kernel(a),kernel(b),kernel(r),kernel(c),kernel(d),kernel(combo),
                     svm(combo),cross,kernel(onset)],axis=1)


def outputs(training,test,donor):
    wave,power,y=stack(training)
    n=len(y)
    tw,tp,_=stack(test)
    ntest=18*len(test)
    spaces=fit_map(wave)
    tr=maps(wave,power,spaces)
    te=maps(tw,tp,spaces)
    result=[]
    for mode in (0,1):
        ids=np.arange(n) if mode==0 else np.arange(n,len(wave))
        labels=y if mode==0 else np.repeat(y,8)
        end=ntest if mode==0 else len(tw)
        start=0 if mode==0 else ntest
        # No prediction from this subject's held-out run can enter its fit.
        features=[np.concatenate((a[ids],b[start:end])) for a,b in zip(tr,te)]
        scores=donor.scores(features[0])
        result.append(classifier(features,np.arange(len(ids)),labels,scores,mode)[len(ids):])
    return result


def crossfit(root,s,stats):
    runs=list(read(root,s,TRAIN))
    donor=Donor(stats,s)
    cue,stream=[],[]
    for i,held in enumerate(runs):
        x,z=outputs(runs[:i]+runs[i+1:],[held],donor)
        cue.append(x)
        stream.append(z)
    return np.concatenate(cue),np.concatenate(stream),np.concatenate([r["y"] for r in runs])


def logistic(x,y):
    return make_pipeline(StandardScaler(),LogisticRegression(C=.05,class_weight="balanced",
                         max_iter=500,random_state=7)).fit(x,y)


class Stack:
    def __init__(self,scores,y):
        self.pairs=[]
        self.sets=[(k,) for k in range(N)]+[PRIMARY]
        self.methods=BASE+("stack",)
        move=y!=2
        for keys in self.sets:
            gate=logistic(scores[:,keys,0],move)
            direction=logistic(scores[move][:,keys,1],y[move]==1)
            self.pairs.append((gate,direction))

    def predict(self,scores):
        result={}
        for name,keys,(gate,pair) in zip(self.methods,self.sets,self.pairs,strict=True):
            a=gate.predict_proba(scores[:,keys,0])[:,1]
            b=pair.predict_proba(scores[:,keys,1])[:,1]
            result[name]=np.column_stack((a*(1-b),a*b,1-a))
        return result
