import json
import unittest
import hub


class HubTests(unittest.TestCase):
    def test_groups(self):
        tasks = hub.catalog()
        self.assertEqual(len({x['code'] for x in tasks}), 26)
        self.assertEqual(len({x['branch'] for x in tasks}), 4)
        self.assertEqual(sum(x['separate'] for x in tasks), 2)
        for task in tasks:
            self.assertIn(task['sha'], task['url'])
            self.assertEqual(len(task['sha']), 40)

    def test_report(self):
        report = hub.payload()
        self.assertEqual(len(report['motion']), 9)
        self.assertTrue(any(v['action']=='STOP' for v in report['signals']))
        self.assertTrue(report['grip']['events'])
        self.assertEqual(hub.build(report), (hub.HERE/hub.TITLE).read_text(encoding='utf8'))

    def test_json_boundary(self):
        raw = {"a": "</script><script>alert(1)</script>"}
        page = hub.build(raw)
        embedded = page.split('type="application/json">',1)[1].split('</script>',1)[0]
        self.assertEqual(json.loads(embedded), raw)

if __name__ == "__main__":
    unittest.main()
