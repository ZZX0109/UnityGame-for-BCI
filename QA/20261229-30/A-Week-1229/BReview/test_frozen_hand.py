"""Run after frozen_hand.py --example. Checks the historical positive and negative cases."""
import sys
import unittest
from unittest.mock import patch
from pathlib import Path

sys.dont_write_bytecode=True
import frozen_hand as h

class AuditTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.d=h.ARCH/'playFinal5'
        cls.r=h.Run(cls.d,'历史样例')
        cls.example=max((p for p in h.HERE.glob('示例-playFinal5*') if (p/'手部复核.md').is_file()),
                        key=lambda p:(p/'手部复核.md').stat().st_mtime)

    def table(self,file,source='playFinal5'):
        return [x for x in h.csvrows(self.example/(file+'.csv')) if x['批次']==source]

    def test_complete_counts(self):
        self.assertEqual(dict(self.r.count),dict(Passed=530,Failed=19,Skipped=16))
        self.assertEqual(len(self.table('首异常')),19)
        self.assertEqual(len(self.table('手指触碰')),32)
        self.assertEqual(self.r.count['Passed']+self.r.count['Failed']+self.r.count['Skipped'],565)

    def test_reject_targeted(self):
        with self.assertRaisesRegex(ValueError,'筛选'):
            h.Run(h.WEEK/'trayFix','冒充全量')

    def test_reject_patch_and_wrong_exit(self):
        sha,_,code,args=h.metadata(self.d)
        for size,c,reason in [(1,code,'补丁|tracked.patch'),(0,0,'退出码')]:
            with patch.object(h,'metadata',return_value=(sha,size,c,args)):
                with self.assertRaisesRegex(ValueError,reason):
                    h.Run(self.d,'完整性反例')

    def test_reject_duplicate_and_truncated_xml(self):
        for duplicate in (False,True):
            xml=h.ET.parse(self.d/'tests.xml')
            tests=list(xml.iter('test-case'))
            if duplicate:tests[1].set('fullname',tests[0].get('fullname'))
            else:xml.getroot().set('total','564')
            with patch.object(h.ET,'parse',return_value=xml):
                with self.assertRaisesRegex(ValueError,'总数不符或同名冲突'):
                    h.Run(self.d,'证据反例')

    def test_failures_preserved(self):
        cases={x['全名'].split('.')[-1]:x for x in self.table('首异常')}
        self.assertIn('geometry_changed',cases['CapturePourControlReplay']['首条相关日志'])
        self.assertIn('outside=45',cases['C_CutRenderedHullCoverage']['首条相关日志'])
        self.assertIn('1776',cases['C_CutRenderedHullCoverage']['原始断言'])
        self.assertIn('0.15 mm',cases['IndependentLoadPosePauseLandingAndReturn']['判据或核对项'])
        self.assertIn('0.013986',cases['IndependentLoadPosePauseLandingAndReturn']['原始断言'])
        self.assertIn('0.3 mm',cases['CupInputOnlyAdl']['判据或核对项'])
        self.assertEqual(sum(x['异常分类']=='腕部命令拒绝' for x in cases.values()),8)

    def test_exchange_negative_and_positive(self):
        self.assertEqual(len(self.table('交接逐场','playFull')),10)
        self.assertTrue(all('event order, object or side' in x['异常'] for x in self.table('交接逐场','playFull')))
        rows=self.table('交接逐场')
        self.assertEqual(len(rows),10)
        self.assertTrue(all(x['连续物权']=='通过' and x['释放后_negative_steps']==x['释放后_missing_steps']=='0' for x in rows))

    def test_rebind_and_loss(self):
        p=self.table('捏持重抓')
        self.assertEqual([x['代次'] for x in p],['1','0','2','0'])
        self.assertEqual([x['抓握请求'] for x in p],['True','True','True','False'])
        self.assertEqual([int(x['物理步']) for x in p],[297,338,468,476])
        finger=next(x for x in self.table('手指触碰') if x['用例'].endswith('CupInputOnlyAdl'))
        self.assertEqual(finger['有效持有步'],'0')
        self.assertGreater(float(finger['次近最小mm']),float(finger['进入间距mm']))

    def test_release_and_slices(self):
        rows=self.table('预设与性能')
        self.assertEqual(next(x['求解后负距'] for x in rows if x['用例']=='C_Cut'),'0/0')
        self.assertEqual(next(x['求解后样本'] for x in rows if x['用例']=='A1_Lid'),'588')
        trial=self.table('专项对照')
        self.assertIn('minMm=0.15688',next(x['观测'] for x in trial if x['项目']=='切片静置'))
        self.assertIn('exposed=0',next(x['观测'] for x in self.table('专项对照','convexPlay') if x['项目']=='凸包弦距'))

    def test_survey_separates_regrasp(self):
        continuous=next(x for x in self.table('掌内逐段') if x['区段']=='持续换指')
        self.assertEqual(continuous['持有步'],continuous['总步'])
        self.assertEqual(int(continuous['总步']),584)
        self.assertEqual(continuous['终止事件'],'无')

    def test_small_batches_and_g2(self):
        for b,word in [('weekPlay1','jumpMm=0.104469'),('trayFix','jumpMm=0.000091'),
                       ('badSurfaceBase','peakMm=4.985097'),('badSurfaceFix','proposals=84 peakMm=0.000000')]:
            self.assertTrue(any(word in x['观测'] for x in self.table('专项对照',b)))
        original=next(x for x in self.table('专项对照','weekPlay1') if x['项目']=='G2 原固定腕')
        self.assertEqual(original['判定'],'Failed')
        self.assertTrue(any(x['项目']=='G2 重复落点' and x['判定']=='Passed' for x in self.table('专项对照','weekPlay1')))

if __name__=='__main__':unittest.main(verbosity=2)
