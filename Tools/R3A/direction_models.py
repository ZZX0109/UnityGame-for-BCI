"""Movement direction specialists. No references, clocks or trial IDs at inference."""
from pathlib import Path

import numpy as np
from sklearn.discriminant_analysis import LinearDiscriminantAnalysis
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
from scipy.linalg import eigh
from scipy.special import softmax
from sklearn.svm import SVC

from .contract import sha, obj
from .diagnose import verify
from .experiment import TRAIN, VAL, TEST
from .personal import LABELS

FEATURES = ("erp", "spatial", "power")
BASES = ("tangent", "short", "slow", "multi", "joint")
CUE_MODELS = ("tangent", "slow", "short", "multi", "power", "spatial", "ridge",
              "direction", "blend", "transfer", "adapted", "csp", "svm", "expert")
TRACE_MODELS = ("tangent", "multi", "direction", "blend", "adapted")


def read_cache(folder, subject, split):
    verify(split in (TRAIN, VAL, TEST), "unexpected split")
    src = Path(folder)/f"S{subject:02}"
    manifest = obj(src/("test.json" if split == TEST else "development.json"))
    verify(manifest["subject"] == subject and manifest["code"] == sha(
        Path(__file__).with_name("direction_features.py")), "cache provenance")
    result = []
    for k in split:
        file = src/f"{k}.npz"
        verify(sha(file) == manifest["artifacts"][str(k)], "cache integrity")
        with np.load(file, allow_pickle=False) as data:
            run = dict(data)
        verify(len(run["target"]) == 18 and all(str(i).startswith(f"{k:03}-") for i in run["ids"]),
               "unexpected trial IDs")
        result.append(run)
    return result


def train_arrays(folder, subjects):
    runs = [r for s in subjects for r in read_cache(folder, s, TRAIN)]
    return ({k: np.concatenate([r[k] for r in runs]) for k in FEATURES},
            np.concatenate([r["target"] for r in runs]))


def invariant(x):
    # Within-example normalization for uncalibrated users. No target-subject statistics.
    low = x["erp"]
    z = low/np.maximum(np.std(low, axis=1, keepdims=True), 1e-15)
    band = x["power"].reshape(len(low), 2, -1)
    return np.column_stack((z, (band-band.mean(-1, keepdims=True)).reshape(len(low), -1)))


def logistic(x, y, strength=.02):
    return make_pipeline(StandardScaler(), LogisticRegression(C=strength, class_weight="balanced",
                         random_state=42, max_iter=1000)).fit(x, y)


def lda(x, y):
    return make_pipeline(StandardScaler(), LinearDiscriminantAnalysis(
        solver="lsqr", shrinkage="auto", priors=[1/3]*3)).fit(x,y)


def fit_transfer(folder, sources):
    x, y = train_arrays(folder, sources)
    return logistic(invariant(x), y)


def covariance(x):
    # Undo the sqrt(2)-weighted upper triangle and matrix log for each band.
    n = 21
    i,j = np.triu_indices(n)
    a = np.zeros((len(x), 2, n, n))
    a[:,:,i,j] = a[:,:,j,i] = x.reshape(len(x),2,-1)/np.where(i == j, 1., np.sqrt(2))
    vals, vecs = np.linalg.eigh(a)
    return (vecs*np.exp(vals)[:,:,None,:]) @ vecs.swapaxes(-1,-2)


def projection(cov, label):
    output = []
    for band in cov.transpose(1,0,2,3):
        filters = []
        for target in LABELS:
            pos = band[label == target].mean(0)
            neg = band[label != target].mean(0)
            _, axes = eigh(pos, pos+neg)
            filters.append(axes[:, [0,1,-2,-1]])
        output.append(np.column_stack(filters))
    return np.stack(output)


def project(cov, filters):
    return np.log(np.sum((cov @ filters)*filters, axis=2)).reshape(len(cov),-1)


class Local:
    def __init__(self, folder, subject):
        x, y = train_arrays(folder, (subject,))
        self.power = lda(x["power"], y)
        self.spatial = logistic(x["spatial"], y)
        self.ridge = logistic(invariant(x), y)
        active = y != "REST"
        # Direction fit sees only labelled movement trials; gate sees all three.
        self.gate = logistic(np.column_stack((x["power"], x["spatial"])), active, .01)
        self.direction = logistic(invariant(x)[active], (y[active] == "OPEN"))
        cov = covariance(x["spatial"])
        self.filters = projection(cov, y)
        self.csp = lda(project(cov, self.filters), y)
        z = np.column_stack((invariant(x), x["spatial"]))
        self.svm = make_pipeline(StandardScaler(), SVC(C=2., kernel="rbf", decision_function_shape="ovo"))
        self.svm.fit(z, y)
        self.pair = logistic(np.column_stack((z,project(cov,self.filters)))[active],
                             (y[active] == "OPEN"), .01)
        verify(tuple(self.power.classes_) == LABELS and tuple(self.direction.classes_) == (False, True),
               "class order")

    def predict(self, x, donor):
        result = {k:x[k] for k in BASES}
        features = invariant(x)
        movement = self.gate.predict_proba(np.column_stack((x["power"], x["spatial"])))[:,1]
        opening = self.direction.predict_proba(features)[:,1]
        result.update(power=self.power.predict_proba(x["power"]),
                      spatial=self.spatial.predict_proba(x["spatial"]),
                      ridge=self.ridge.predict_proba(features),
                      direction=np.column_stack((movement*(1-opening), movement*opening, 1-movement)),
                      transfer=donor.predict_proba(features))
        result["blend"] = (result["spatial"]+result["ridge"]+result["slow"]+result["tangent"])/4
        result["adapted"] = (result["blend"]*2+result["transfer"])/3
        spatial = project(covariance(x["spatial"]), self.filters)
        result["csp"] = self.csp.predict_proba(spatial)
        z = np.column_stack((features, x["spatial"]))
        co, cr, op = self.svm.decision_function(z).T
        result["svm"] = softmax(np.column_stack((co+cr, op-co, -cr-op)),axis=1)
        opening = self.pair.predict_proba(np.column_stack((z,spatial)))[:,1]
        # A separate two-class expert cannot raise total movement evidence.
        prob = (result["svm"]+result["csp"]+result["blend"])/3
        act = 1-prob[:,2]
        result["expert"] = np.column_stack((act*(1-opening), act*opening, 1-act))
        for mat in result.values():
            verify(np.isfinite(mat).all() and np.allclose(mat.sum(1),1), "invalid scores")
        return result


def decide(scores, minimum=.6, policy="single"):
    """Integer outputs 0 close, 1 open, 2 rest, 3 reject. No state crosses runs."""
    verify(policy in ("single", "support", "double", "weak","open_only","close_only"), "unknown confirmation")
    raw = scores.argmax(1)
    high = scores.max(1)
    verify(np.isfinite(scores).all(), "nonfinite scores")
    accepted = high >= minimum
    if policy != "single":
        floor = minimum if policy == "double" else .45
        supported = np.r_[False, (raw[:-1] == raw[1:]) & (high[:-1] >= floor)]
        if policy in ("support", "open_only", "close_only"):
            supported |= high >= .8
        if policy == "open_only":
            supported |= raw == 0
        if policy == "close_only":
            supported |= raw == 1
        if policy == "weak":
            supported |= high >= .7
        accepted &= (raw == 2) | supported
    return np.where(accepted, raw, 3)
