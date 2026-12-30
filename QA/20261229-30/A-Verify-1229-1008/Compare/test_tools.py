"""Local synthetic test fixtures, no Unity launch or workspace modifications."""
import json
import tempfile
from pathlib import Path
import unittest
import xml.etree.ElementTree as ET

import compare
import pour_window

HERE=Path(__file__).resolve().parent

class OfflineFixtures(unittest.TestCase):
    def setUp(self):
        temp=tempfile.TemporaryDirectory(dir=HERE)
        self.addCleanup(temp.cleanup)
        self.folder=Path(temp.name)

    def xml(self,name,rows,total=None,mode="PlayMode"):
        folder=self.folder/name
        folder.mkdir()
        root=ET.Element("test-run",total=str(len(rows) if total is None else total))
        for test,status in rows:
            key=status.lower()
            root.set(key,str(int(root.get(key,0))+1))
            case=ET.SubElement(root,"test-case",fullname=test,result=status,seed="441")
            if status=="Failed":
                ET.SubElement(ET.SubElement(case,"failure"),"message").text="失追"
        (folder/"args.txt").write_text("-testPlatform\n"+mode)
        (folder/"base.txt").write_text("f"*40)
        (folder/"tests.xml").write_bytes(ET.tostring(root,encoding="utf-8"))
        return folder

    def test_fullname_parameters(self):
        a=self.xml("base",[("Foo(1)","Passed"),("Foo(2)","Failed"),("Foo(3)","Skipped"),("Foo(4)","Failed"),("Foo(5)","Passed")])
        b=self.xml("new",[("Foo(2)","Passed"),("Foo(1)","Failed"),("Foo(3)","Skipped"),("Foo(4)","Failed"),("Foo(6)","Passed")])
        rows,meta=compare.compare(a,b)
        self.assertEqual([r[1]for r in rows],["新增失败","恢复","候选跳过","仍失败","候选未列入","仅候选通过"])
        self.assertEqual(meta["种子"],{"相同":4,"未配对":2})
        self.assertIn("失追",rows[0])
        self.assertIn("f"*40,rows[0])

    def test_duplicate_never_repaired(self):
        a=self.xml("base",[("Foo","Passed"),("Foo","Failed")])
        b=self.xml("new",[("Foo","Passed")])
        rows,meta=compare.compare(a,b)
        self.assertEqual(meta["差异"],{"重复全名未配对":3})

    def test_invalid_or_mixed(self):
        with self.assertRaises(ValueError):
            compare.load(self.xml("blank",[]))
        with self.assertRaises(ValueError):
            compare.load(self.xml("invalid",[("Foo","Passed")],2))
        with self.assertRaises(ValueError):
            compare.compare(self.xml("edit",[("Foo","Passed")],mode="EditMode"),self.xml("play",[("Foo","Passed")]))

    def trace(self,last=60,fault=True):
        with (self.folder/"events.ndjson").open("w",encoding="utf-8") as f:
            for i in range(1,last+1):
                row={"kind":"input","step":i,"fixedS":i*.019999999552965,"receivedS":i*.02+.32*(i>=30)}
                print(json.dumps(row),file=f)
                if i==29:
                    print(json.dumps({"kind":"capture_cost","step":i,"begin":.58,"end":.90,"key":"both"}),file=f)
                if fault and i==30:
                    print(json.dumps({"RecordKind":"grasp_transition","ObjectId":601,"FixedStepIndex":i,"GraspTransition":"GraspCancelled","PreviewCommand":"Release"}),file=f)
        if fault:
            (self.folder/"index.ndjson").write_text(json.dumps({"phase":"cancel","reason":"binding_ended","kind":"grasp","physicsStep":30,"objectId":601}))
        return self.folder

    def test_capture_and_clipped_end(self):
        summary,_,rows=pour_window.snapshot(self.trace(46),None)
        self.assertEqual(summary["中心步"],30)
        self.assertEqual(summary["固定时钟窗口"],[5,46])
        self.assertEqual(summary["固定时间覆盖"]["后有记录秒"],.32)
        self.assertTrue(summary["固定时间覆盖"]["后窗不足"])
        self.assertFalse(summary["固定时间覆盖"]["前窗不足"])
        self.assertAlmostEqual(summary["采集开销"][0]["nextReceivedGapMs"],340)
        self.assertEqual(len(summary["首次判据"]),2)

    def test_no_fault_requires_step(self):
        data=self.trace(fault=False)
        with self.assertRaises(ValueError):
            pour_window.snapshot(data,None)
        summary,_,rows=pour_window.snapshot(data,30)
        self.assertEqual(len(rows),51)
        self.assertIsNone(summary["首次异常步"])
        self.assertFalse(summary["索引存在"])

if __name__=="__main__":
    unittest.main()
