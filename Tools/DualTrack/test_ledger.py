from unittest import TestCase
from .ledger import ledger


class OutcomeTests(TestCase):
    def test_do_not_overwrite(self):
        p=('Passed','')
        f=('Failed','mismatch')
        s=('Skipped','no input')
        old={'cup':f,'blocked':s,'once':p}
        current={'cup':f,'blocked':s,'once':f,'new':p}
        rows,delta=ledger(old,old,current,{'alternative':{'cup':p,'blocked':p}},dict(cup='Failed',blocked='Skipped'))
        self.assertEqual((1,1,1),(delta['new_failures'],delta['known_failed'],delta['skip_retested']))
        self.assertEqual('Failed',next(r for r in rows if r['case']=='cup')['latest'])
        self.assertEqual(0,delta['known_recovered'])

    def test_removed_test(self):
        with self.assertRaisesRegex(ValueError,'removed_test'):
            ledger({'old':('Passed','')},{},{},{},{})
