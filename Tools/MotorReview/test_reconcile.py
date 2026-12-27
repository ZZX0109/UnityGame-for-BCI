import unittest
from reconcile import META, TICK, FIELDS, LANES, validate


def fixture():
    summary=dict.fromkeys(META)
    summary.update(version="neuralife.motor.results/1",session="test-only",decisions=0,rejects=0,
                   drops=[None]*3,successes=[0]*3,attempts=[0]*3,graspRate=[None]*3,hardwareFeedback=None)
    frame=dict.fromkeys(TICK)
    frame.update(command="STOP",decision=False,ms=0,lanes=None)
    rows=[]
    for name in LANES:
        row=dict.fromkeys(META+TICK+FIELDS,"")
        row.update(lane=name,command="STOP",request="",hardware="",decision="False",ms="0",
                   session="test-only",graspRate="",dropCount="",rejects="0")
        rows.append(row)
    html="test-only<b>0</b><b>0</b><b>—</b><table><tr>"
    for name in LANES:
        html+="<tr><td>"+name+"<td>—"*4
    html+="</table><table><tr><tr><td>0<td>—<td>—<td>STOP"+"<td>—"*7+"</table>"
    return dict(summary=summary,frames=[frame]),rows,html


class Reconcile(unittest.TestCase):
    def test_no_targets(self):
        result=validate(*fixture())
        self.assertIsNone(result["falseTriggers"])
        self.assertEqual(result["csvRows"],3)

    def test_stop_output(self):
        doc,rows,html=fixture()
        doc["frames"][0]["wristRequestMm"]=0
        with self.assertRaisesRegex(ValueError,"STOP"):
            validate(doc,rows,html)

    def test_csv_mismatch(self):
        doc,rows,html=fixture()
        rows[2]["dropCount"]="0"
        with self.assertRaisesRegex(ValueError,"dropCount"):
            validate(doc,rows,html)

    def test_drift(self):
        doc,rows,html=fixture()
        for target in [html.replace("<b>0","<b>1"),html.replace("STOP","REST")]:
            with self.assertRaisesRegex(ValueError,"HTML"):
                validate(doc,rows,target)
