"""Negative controls for the XML reader, not Unity results."""
import unittest
from xml.etree import ElementTree as ET
if __package__:
    from .unity_evidence import SUITES, inventory, check_xml
else:
    from unity_evidence import SUITES, inventory, check_xml


def fixture(suite):
    root=ET.Element("test-run",result="Passed")
    for method,count in inventory(suite).items():
        for i in range(count):
            ET.SubElement(root,"test-case",result="Passed",fullname=method+(f"({i})" if count>1 else ""))
    return root


class Evidence(unittest.TestCase):
    def test_inventory_and_matching(self):
        for suite in SUITES:
            tree=fixture(suite)
            self.assertEqual(check_xml(suite,ET.tostring(tree))["cases"],len(tree))

    def test_reject_incomplete_results(self):
        for suite in SUITES:
            for issue in ("duplicate","skip","missing","other","failed","none","wrong_suite","root"):
                tree=fixture(suite)
                if issue=="duplicate": tree.append(tree[0])
                if issue=="skip": tree[0].set("result","Skipped")
                if issue=="missing": tree.remove(tree[0])
                if issue=="other": tree[0].set("fullname","Different.Test")
                if issue=="failed": tree[0].set("result","Failed")
                if issue=="none": tree=ET.Element("test-run",result="Passed")
                if issue=="wrong_suite": tree=fixture(SUITES[1-SUITES.index(suite)])
                if issue=="root": tree.set("result","Failed")
                with self.assertRaises(ValueError,msg=issue):
                    check_xml(suite,ET.tostring(tree))


if __name__=="__main__":
    unittest.main()
