import csv
import json
import tempfile
import unittest
from pathlib import Path
from matrix_check import evaluate, TEMPLATE, read


class Matrix(unittest.TestCase):
    def test_ab_and_ba_use_version_and_separate_unknown(self):
        # Temporary schema fixtures only. No actual headset recordings.
        with tempfile.TemporaryDirectory() as directory:
            folder=Path(directory)
            rows=read(TEMPLATE)
            (folder/'video').write_bytes(b'fixture')
            with (folder/'log').open('w',encoding='utf8') as log:
                for i,r in enumerate(rows[:4],1):
                    b=r['版本']=='B'
                    r.update(构建SHA='bbbbbbb' if b else 'aaaaaaa',匿名测试员='fixture',
                             硬件及环境='unittest',attempt=str(i),视频='video',日志='log',
                             观察结果='通过' if b else '失败',是否穿模='是' if b else '否',
                             是否意外脱手='不确定' if i==3 else '否')
                    print(json.dumps(dict(schema='tracked-training/1',source='XRHands/inferred',
                                          step=1,attempt=i,mode=0)),file=log)
            with (folder/'input.csv').open('w',newline='',encoding='utf8') as f:
                writer=csv.DictWriter(f,fieldnames=rows[0])
                writer.writeheader()
                writer.writerows(rows)
            result=evaluate(folder/'input.csv')
            self.assertEqual(result['paired'],2)
            changes=result['paired_changes'][0]['outcomes']
            self.assertEqual(changes['观察结果'],{'improved':2})
            self.assertEqual(changes['是否穿模'],{'regressed':2})
            self.assertEqual(changes['是否意外脱手'],{'uncertain':1,'both_good':1})

    def test_preserve_unrun(self):
        result=evaluate(TEMPLATE)
        self.assertEqual(result['paired'],0)
        self.assertEqual(result['counts']['unrun'],200)

    def test_protocol_mismatch(self):
        with tempfile.TemporaryDirectory() as tmp:
            test=Path(tmp)/'copy.csv'
            test.write_text(TEMPLATE.read_text(encoding='utf8').replace('P001','P003',1),encoding='utf8')
            with self.assertRaises(ValueError): evaluate(test)

    def test_reject_simulated_session(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder=Path(tmp)
            (folder/'v').write_text('test placeholder')
            (folder/'fake').write_text(json.dumps(dict(schema='tracked-training/1',source='Unity/batch-simulation')))
            rows=read(TEMPLATE)
            rows[0].update(dict(构建SHA='0000000',匿名测试员='test',硬件及环境='fixture',
                         attempt='1',观察结果='失败',是否意外脱手='否',是否穿模='否',视频='v',日志='fake'))
            with (folder/'input.csv').open('w',newline='',encoding='utf8') as f:
                writer=csv.DictWriter(f,fieldnames=rows[0])
                writer.writeheader()
                writer.writerows(rows)
            result=evaluate(folder/'input.csv')
            self.assertEqual(result['counts']['incomplete'],1)
            self.assertIn('not an XR Hands session',result['issues'][0][2])
