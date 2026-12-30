"""Pure synthetic diagnostics. No Opt or git operations."""
import unittest
from audit import asset, scope, suffix, content, ids, inventory

class PolicyParity(unittest.TestCase):
    def test_prefix_collision_is_not_an_allowed_R6_path(self):
        self.assertEqual(scope(asset+'.meta'),('R6',[]))
        self.assertEqual(scope(asset+'/Shared/A.cs'),('R6',[]))
        self.assertEqual(scope(asset+'Copy/A.cs'),('R6',['R6_path']))
    def test_unsupported_paths_are_not_hidden(self):
        for p in ('Replays/one.json','ProjectSettings/ProjectSettings.asset',
                    'Docs/Wheelchair/E50/Guide.md','Design/Wheelchair/E50/bake.py',
                    'evidence/HOI/one/input.ndjson','ArtSource/UnifiedHuman/README.md'):
            self.assertEqual(scope(p)[1],['outside_whitelist'])
        self.assertEqual(scope('ProjectSettings/EditorBuildSettings.asset')[1],[])
        self.assertEqual(scope('Assets/Game02/fixture')[1],['Game01-03'])
    def test_routes_are_exact(self):
        prefix='evidence/Wheelchair/Docking/'+'7'*32+'/'
        self.assertEqual(scope(prefix+'drive.csv')[0],'route')
        self.assertEqual(scope(prefix+'raw.csv')[1],['outside_whitelist'])
    def test_size_thresholds_are_strict(self):
        for mode,limit in [('R6',2000000),('unified',104857600)]:
            self.assertFalse(suffix('A.cs',mode,limit-1))
            self.assertTrue(suffix('A.cs',mode,limit))
    def test_suffix_scope_matches_original(self):
        self.assertFalse(suffix('raw.apk','R6',100))
        self.assertTrue(suffix('raw.APK','unified',100))
        self.assertTrue(suffix('raw.zip','R6',100))
        self.assertFalse(suffix('raw.zip','unified',100))
        self.assertTrue(suffix('raw.dll','R6',100))
        self.assertTrue(suffix('raw.dll','unified',100))
    def test_payload_flags_do_not_return_sensitive_input(self):
        self.assertEqual(content(b'version https://git-lfs'),['LFS'])
        self.assertEqual(content(b'example -----BEGIN PRIVATE KEY----- marker'),['restricted_content'])
        self.assertEqual(content(b'example ghp_'+b'x'*32),['restricted_content'])
        self.assertEqual(content(b'example'),[])
    def test_meta_and_inventory(self):
        key=b'a'*32
        self.assertEqual(ids(b'guid: '+key+b'\r\n'),[key.decode()])
        self.assertEqual(len(ids(b'guid: '+key+b'\nguid: '+key+b'\n')),2)
        self.assertFalse(inventory(b'ID\nP00\n')['exact'])

if __name__=='__main__':unittest.main(verbosity=2)

