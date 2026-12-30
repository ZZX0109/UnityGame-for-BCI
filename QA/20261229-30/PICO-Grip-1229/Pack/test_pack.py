"""Local tests. No Unity launch, headset access, git writes, or modification of project files."""
from pathlib import Path
import tempfile,unittest,json,hashlib
from unittest.mock import patch
import verify,snapshot

HERE=Path(__file__).resolve().parent
APK=HERE/"original-1.0.3-7aa0d3a96cd4.apk"

class ExistingPackage(unittest.TestCase):
    def test_correct(self):
        data=json.loads((HERE/"original-adl5.json").read_text(encoding="utf-8"))
        self.assertEqual(verify.inspect(APK,"ADL5","1.0.3",4,data["sha256"],data["certificate_sha256"])["package"],"com.neuralife.dailyhands.adl5")
    def test_wrong_app(self):
        with self.assertRaisesRegex(ValueError,"wrong app"):verify.inspect(APK,"Training","1.0.3",4)
    def test_old_is_not_candidate(self):
        with self.assertRaisesRegex(ValueError,"wrong version"):verify.inspect(APK,"ADL5","1.0.4",5)
    def test_hash(self):
        with self.assertRaisesRegex(ValueError,"digest mismatch"):verify.inspect(APK,"ADL5","1.0.3",4,"0"*64)
    def test_wrong_signer(self):
        with self.assertRaisesRegex(ValueError,"signer differs"):verify.inspect(APK,"ADL5","1.0.3",4,None,"0"*64)

class Snapshot(unittest.TestCase):
    def setUp(self):
        temp=tempfile.TemporaryDirectory(dir=HERE);self.addCleanup(temp.cleanup)
        base=Path(temp.name)
        self.sim=base/"Sim";self.out=base/"out";self.out.mkdir()
        self.scene=self.sim/snapshot.SCENE;self.scene.parent.mkdir(parents=True)
        self.scene.write_text("  recordMetrics: 0\n",encoding="utf8")
        self.editor=self.sim/(snapshot.SCENE_ROOT+"Editor/DailyTaskBuilder.cs")
        self.editor.parent.mkdir();self.editor.write_text("fixture",encoding="utf8")
        version=self.sim/"ProjectSettings/ProjectVersion.txt";version.parent.mkdir()
        version.write_text("m_EditorVersion: 2022.3.62f3c1",encoding="utf8")
        self.sha="1"*40
        self.state=dict(branch=snapshot.BRANCH,sha=self.sha,staged=[],changes=[],untracked={})
        for obj in [patch.object(snapshot,"QA",self.sim),patch.object(snapshot,"git",return_value=b""),
                    patch.object(snapshot,"local_state",side_effect=lambda:dict(self.state)),
                    patch.object(snapshot,"names",return_value=[snapshot.SCENE,snapshot.SCENE_ROOT+"Editor/DailyTaskBuilder.cs"])]:
            obj.start();self.addCleanup(obj.stop)
    def test_dirty_tracked(self):
        self.state["changes"]=[snapshot.SCENE]
        with self.assertRaisesRegex(ValueError,"tracked product"):snapshot.snapshot(self.out,self.sha)
    def test_extra_untracked(self):
        self.state["untracked"]={"Assets/X.cs":"bad"}
        with self.assertRaisesRegex(ValueError,"untracked inputs"):snapshot.snapshot(self.out,self.sha)
    def test_wrong_sha(self):
        with self.assertRaisesRegex(ValueError,"SHA mismatch"):snapshot.snapshot(self.out,"2"*40)
    def test_busy(self):
        lock=self.sim/"Temp/UnityLockfile";lock.parent.mkdir();lock.touch()
        with self.assertRaisesRegex(ValueError,"busy"):snapshot.snapshot(self.out,self.sha)
    def test_after(self):
        snapshot.snapshot(self.out,self.sha)
        self.assertEqual(snapshot.load(self.out/"source.json")["scene_recordMetrics"],"0")
        p="Assets/XR/Settings/Test.asset"
        dst=self.sim/p;dst.parent.mkdir(parents=True);dst.write_text("XR",encoding="utf8")
        self.state["changes"]=[p]
        snapshot.archive(self.out)
        self.assertEqual((self.out/"unity-output"/p).read_bytes(),dst.read_bytes())
    def test_drift(self):
        snapshot.snapshot(self.out,self.sha)
        self.scene.write_text("changed",encoding="utf8");self.state["changes"]=[snapshot.SCENE]
        with self.assertRaisesRegex(ValueError,"inputs changed"):snapshot.archive(self.out)
        self.assertEqual((self.out/"unity-output"/snapshot.SCENE).read_text(),"changed")
if __name__=="__main__":unittest.main(verbosity=2)
