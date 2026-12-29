import tempfile
import unittest
from pathlib import Path

from .batch_review import inspect, compare


class BatchReviewTests(unittest.TestCase):
    def setUp(self):
        root = tempfile.TemporaryDirectory()
        self.addCleanup(root.cleanup)
        self.base = Path(root.name)
        self.log = self.base / 'checks.txt'

    def add(self, name, xml=None, filtered=False):
        path = self.base/name
        path.mkdir()
        with self.log.open('a') as log:
            log.write(f'2026-12-29T09:27:00+08:00 {name} 2 {"f"*40}\n')
        command = '-runTests -testPlatform PlayMode' + (' -testFilter A' if filtered else '')
        (path/'command.txt').write_text(command)
        if xml:
            (path/'results.xml').write_text(xml)

    def test_failed_attempt_is_not_replaced_by_retry_or_missing_xml(self):
        failed = '<run total="1"><test-case fullname="A" result="Failed"/></run>'
        self.add('initial', failed)
        self.add('retry', failed.replace('Failed','Passed'), True)
        self.add('compile')
        self.add('broken', '<run')
        self.add('partial', failed.replace('total="1"', 'total="2"'))
        entries, attempts = inspect(self.base)
        self.assertEqual(['Failed','Passed'], [row['result'] for row in attempts])
        self.assertEqual(['complete','complete','not_run','invalid_xml','invalid_xml'],
                         [info['status'] for info,_ in entries.values()])
        with self.assertRaisesRegex(ValueError, 'invalid_primary'):
            compare(entries, 'retry', None, None)
        with self.assertRaisesRegex(ValueError, 'missing_or_modified_source'):
            compare(entries, 'initial', None, None)

    def test_repeated_identifier_rejected(self):
        self.add('initial')
        self.log.write_text(self.log.read_text()*2)
        with self.assertRaisesRegex(ValueError, 'bad_batch_id'):
            inspect(self.base)
