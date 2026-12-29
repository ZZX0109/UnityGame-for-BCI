"""Use real temporary Git refs so detached HEAD cannot pass an ancestry-only test."""
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
import check


class BranchTest(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        def run(*args):
            return subprocess.check_output(["git", "-c", "user.name=fixture",
                "-c", "user.email=fixture@localhost", *args], cwd=self.root, text=True).strip()
        self.git = run
        run("init", "-q", "-b", check.DUAL)
        run("commit", "--allow-empty", "-qm", "base")
        self.base = run("rev-parse", "HEAD")
        run("commit", "--allow-empty", "-qm", "candidate")
        mock = patch.multiple(check, ROOT=self.root, VERIFIED=run("rev-parse", "HEAD"))
        mock.start()
        self.addCleanup(mock.stop)

    def test_branch(self):
        with patch.object(check, "git", wraps=check.git) as git:
            with self.assertRaises(subprocess.CalledProcessError):
                check.verify_branch(True)  # this fixture has no R6 ancestor
            self.assertEqual(git.call_args_list[1].args[2], check.VERIFIED)
            self.assertTrue(git.call_args_list[2].args[2].startswith("b7ca171d"))

    def test_wrong_name(self):
        self.git("branch", "-m", check.DUAL + "-extra")
        with self.assertRaises(ValueError):
            check.verify_branch(True)

    def test_wrong_ancestor(self):
        self.git("switch", "-q", "-c", "other", self.base)
        self.git("branch", "-m", check.DUAL, "candidate")
        self.git("branch", "-m", check.DUAL)
        with self.assertRaises(subprocess.CalledProcessError) as caught:
            check.verify_branch(True)
        self.assertIn(check.VERIFIED, caught.exception.cmd)

    def test_opt_guards(self):
        self.git("branch", "-m", check.CANDIDATE)
        with patch.object(check, "OPT_BASE", self.base):
            # Both local roots are present, original R6 history still required.
            with self.assertRaises(subprocess.CalledProcessError) as caught:
                check.verify_branch(True)
            self.assertTrue(caught.exception.cmd[-2].startswith("b7ca171d"))
        self.git("branch", "-m", check.CANDIDATE + "-copy")
        with self.assertRaises(ValueError):
            check.verify_branch(True)

    def test_opt_wrong_ancestor(self):
        self.git("branch", "-m", check.CANDIDATE)
        with self.assertRaises(subprocess.CalledProcessError) as caught:
            check.verify_branch(True)
        self.assertIn(check.OPT_BASE, caught.exception.cmd)

    def test_detached(self):
        self.git("switch", "-q", "--detach")
        with self.assertRaises(ValueError):
            check.verify_branch(True)
