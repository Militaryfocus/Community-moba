"""Run from a staged release root with the simulation files present."""
import os, resource, sys, tempfile, unittest
from pathlib import Path
from unittest.mock import patch
import runner as r

class CycleTests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.state=Path(tmp.name)
        self.out=self.state/'cross-715023'

    def test_file_limits(self):
        with patch.dict(os.environ, ARENA_CORECLR_FSIZE='1'), patch.object(resource,'getrlimit') as limits:
            limits.return_value=(16<<20,16<<20)
            with self.assertRaises(ValueError):r.check_file_limits()
            limits.return_value=(16<<20,resource.RLIM_INFINITY)
            r.check_file_limits()

    def test_file_limits_are_per_process(self):
        # Exercise the actual command launcher with a small stand-in for dotnet.
        probe=self.state/'probe.py'
        probe.write_text('import resource; print(resource.getrlimit(resource.RLIMIT_FSIZE)[0])')
        low,high=resource.getrlimit(resource.RLIMIT_FSIZE)
        if high!=resource.RLIM_INFINITY:self.skipTest('finite hard cap on builder')
        try:
            resource.setrlimit(resource.RLIMIT_FSIZE,(16<<20,high))
            with patch.object(r.sp,'BENCH',probe), patch.dict(os.environ,DOTNET=sys.executable):
                for flag,expected in [('0',16<<20),('1',resource.RLIM_INFINITY)]:
                    with patch.dict(os.environ,ARENA_CORECLR_FSIZE=flag):
                        result=r.sp.bench(self.state,42,1,True)
                    self.assertEqual(int(result.stdout),expected)
                    self.assertEqual(resource.getrlimit(resource.RLIMIT_FSIZE)[0],16<<20)
        finally:
            resource.setrlimit(resource.RLIMIT_FSIZE,(low,high))

    def test_limit_and_resume(self):
        self.out.mkdir()
        (self.out/'checkpoint.json').write_text('{}')
        for n in (1,17,18,19,20):
            end=min(n+2,20)
            with patch.object(r,'audit',side_effect=[(n,None),(end,{} if end==20 else None)]),patch.object(r.subprocess,'run') as run:
                r.batch(self.state)
                cmd=run.call_args.args[0]
                self.assertIn('--resume',cmd)
                self.assertIn('--from-combat',cmd)
                self.assertEqual(cmd[cmd.index('--generations')+1],str(end))
                self.assertEqual(cmd[cmd.index('--holdout-pairs')+1],'80' if end==20 else '0')

    def test_first_start(self):
        with patch.object(r,'audit',side_effect=[(0,None),(2,None)]),patch.object(r.subprocess,'run') as run:
            r.batch(self.state)
            self.assertNotIn('--resume',run.call_args.args[0])
            self.assertEqual(r.get(self.state/'progress.json')['training_matches'],200)

    def test_interruption(self):
        with patch.object(r.subprocess,'run',side_effect=TimeoutError):
            with self.assertRaises(TimeoutError):r.batch(self.state)
        self.assertFalse((self.state/'DONE.json').exists())
        self.out.mkdir()
        (self.out/'holdout.json').write_text('{}')
        with self.assertRaises(ValueError):r.batch(self.state)

    def test_complete_run_does_not_restart(self):
        with patch.object(r,'audit',return_value=(20,{'wins':76})),patch.object(r.subprocess,'run') as run:
            r.batch(self.state)
            run.assert_not_called()
            self.assertFalse(r.get(self.state/'DONE.json')['publication'])

    def test_frozen_early(self):
        self.out.mkdir()
        r.sp.write(self.out/'checkpoint.json',dict(history=[],config=r.sp.configuration(r.config())))
        r.sp.write(self.out/'frozen.json',80)
        with self.assertRaises(ValueError):r.audit(self.out)

    def test_mismatch(self):
        self.out.mkdir()
        r.sp.write(self.out/'checkpoint.json',dict(history=[],config={}))
        with self.assertRaises(ValueError):r.audit(self.out)

if __name__=='__main__':unittest.main()
