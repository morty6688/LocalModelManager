import unittest,tempfile,os,json
from pathlib import Path
from unittest.mock import patch
import runtime as r

class RuntimePolicyTests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.addCleanup(os.chdir,Path.cwd())
        os.chdir(tmp.name)
        row=dict(tag_name='b12345',prerelease=True,assets=[
            dict(id=i,name=n,size=15,digest='sha256:'+'a'*64) for i,n in enumerate(
            ['llama-b12345-bin-win-cuda-13.1-x64.zip','cudart-llama-bin-win-cuda-13.1-x64.zip'])])
        self.row=row
        self.api=self.enterContext(patch.object(r,'api',return_value=[row]))
        self.clock=self.enterContext(patch.object(r.time,'time',return_value=1700000000))
    def check(self,mode='weekly',auto=True):
        return r.work(dict(action='check',mode=mode,automatic=auto))['choices']
    def test_week(self):
        first=self.check()
        self.assertTrue(first)
        self.clock.return_value+=604799
        self.assertEqual(first,self.check())
        self.api.assert_called_once()
        self.clock.return_value+=1
        self.check()
        self.assertEqual(self.api.call_count,2)
    def test_failure(self):
        self.api.side_effect=[OSError(),[],[self.row]]
        with self.assertRaises(OSError):self.check()
        self.assertFalse(self.check())
        self.assertTrue(self.check())
    def test_force_and_latest(self):
        self.check()
        self.check(auto=False)
        self.check('latest')
        self.assertEqual(self.api.call_count,2) # Same feed already refreshed today.
        self.check('manual',False)
        self.assertEqual(self.api.call_count,3)
    def test_calendar_day(self):
        self.clock.return_value=r.time.mktime((2026,12,25,23,59,58,0,0,-1))
        first=self.check('latest')
        self.assertEqual(first,self.check('latest'))
        self.api.assert_called_once()
        self.clock.return_value+=4
        self.check('latest')
        self.assertEqual(self.api.call_count,2)
        self.check('latest',False)
        self.assertEqual(self.api.call_count,3)
    def test_stable_separate(self):
        self.check('latest')
        self.api.return_value=dict(self.row,prerelease=False)
        self.assertTrue(self.check('stable'))
        self.assertTrue(self.check('stable'))
        self.check('latest')
        self.assertEqual(self.api.call_count,2)
    def test_failed_day(self):
        self.api.side_effect=[OSError(),[self.row]]
        with self.assertRaises(OSError):self.check('latest')
        with self.assertRaises(RuntimeError):self.check('latest')
        self.assertTrue(self.check('latest',False))
        self.assertTrue(self.check('latest'))
        self.assertEqual(self.api.call_count,2)
    def test_stable(self):
        self.check()
        self.api.return_value=self.row
        self.assertFalse(self.check('stable'))
        self.api.assert_called_with(stable=True)
        self.row['prerelease']=False
        self.assertTrue(self.check('stable',False))
    def test_bad_cache(self):
        Path('runtime-check.json').write_text('invalid')
        self.assertTrue(self.check())
if __name__=='__main__':unittest.main()
