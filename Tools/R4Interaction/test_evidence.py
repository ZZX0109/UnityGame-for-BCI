"""Negative controls for the XML reader, not Unity results."""
import unittest
from xml.etree import ElementTree as ET
if __package__:
    from .unity_evidence import SUITES, inventory, check_xml
else:
    from unity_evidence import SUITES, inventory, check_xml


def fixture(suite):
    root=ET.Element("test-run",result="Passed")
    for name in inventory(suite):
        ET.SubElement(root,"test-case",result="Passed",fullname=name)
    return root


class Evidence(unittest.TestCase):
    def test_inventory_and_matching(self):
        for suite in SUITES:
            tree=fixture(suite)
            self.assertEqual(check_xml(suite,ET.tostring(tree))["cases"],len(tree))

    def test_argument_values_and_display_formats(self):
        tree=fixture("EditMode")
        def rename(suffix,replacement):
            item=next(c for c in tree if c.get("fullname").endswith(suffix))
            item.set("fullname",item.get("fullname")[:-len(suffix)]+replacement)
        rename("(0.00025f,1f)","(0.00025f, 1.0f)")
        rename("(False,1)","(false, 1)")
        rename("(Block)","(Form.Block)")
        self.assertEqual(check_xml("EditMode",ET.tostring(tree))["cases"],53)
        for original,replacement in (("(1)","(99)"),("(310)","(311)"),("(2,17)","(2,18)"),
                                     ("(False,2)","(True,2)"),("(Eraser)","(Block)"),
                                     ("(0f,-1f)","(0f,1.0f)"),("(True)",""),("(1)","(1)trailing")):
            tree=fixture("EditMode")
            rename(original,replacement)
            with self.assertRaises(ValueError,msg=replacement):
                check_xml("EditMode",ET.tostring(tree))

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
