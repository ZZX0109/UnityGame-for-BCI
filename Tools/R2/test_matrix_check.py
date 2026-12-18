import csv
import json
import tempfile
import unittest
from pathlib import Path
from matrix_check import evaluate, TEMPLATE, read


class Matrix(unittest.TestCase):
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
