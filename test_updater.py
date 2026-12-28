import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile
import updater as u


class ReleaseTest(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.home = Path(tmp.name)
        self.zip = self.home / '.pending.zip'
        with zipfile.ZipFile(self.zip, 'w') as archive:
            for name in u.FILES:
                archive.writestr(name, b'new')
                (self.home/name).write_bytes(b'old')
            archive.writestr('deployment/mcp.json', b'blank')
            archive.writestr('Qwen.path', b'blank')
            archive.writestr('../unexpected', b'bad')
        self.digest = hashlib.sha256(self.zip.read_bytes()).hexdigest()
        (self.home/'Qwen.path').write_bytes(b'mine')
        (self.home/'deployment').mkdir()
        (self.home/'deployment/mcp.json').write_bytes(b'mine')

    def test_allowlist(self):
        u.install(self.home, self.digest)
        self.assertEqual((self.home/'Qwen.path').read_bytes(), b'mine')
        self.assertEqual((self.home/'deployment/mcp.json').read_bytes(), b'mine')
        for name in u.FILES:
            self.assertEqual((self.home/name).read_bytes(), b'new')
            self.assertEqual((self.home/'.previous'/name).read_bytes(), b'old')

    def test_digest(self):
        with self.assertRaises(ValueError):
            u.install(self.home, '0'*64)
        self.assertFalse((self.home/'.previous').exists())

    def test_rollback(self):
        replace = u.os.replace
        def fail(src, dst):
            if dst == self.home/'WebView2Loader.dll':
                raise PermissionError('locked')
            replace(src, dst)
        with patch.object(u.os, 'replace', side_effect=fail), self.assertRaises(PermissionError):
            u.install(self.home, self.digest)
        for name in u.FILES:
            self.assertEqual((self.home/name).read_bytes(), b'old')

    def test_release(self):
        meta = dict(tag_name='v0.10.0',draft=False,prerelease=False,
                    assets=[dict(name=u.ASSET,id=12,digest='sha256:'+self.digest)])
        q = dict(current='0.9.9',download=True,prefs={'github':'api'})
        with patch.object(u,'fetch',side_effect=[json.dumps(meta), self.zip.read_bytes()]) as get:
            self.assertEqual(u.inspect_release(q,self.home)['digest'],self.digest)
            self.assertEqual(get.call_args.args[0],u.API+'assets/12')
        q['current']='0.10.1'
        with patch.object(u,'fetch',return_value=json.dumps(meta)) as get:
            self.assertFalse(u.inspect_release(q,self.home)['newer'])
            self.assertEqual(get.call_count,1)
        meta['prerelease']=True
        with patch.object(u,'fetch',return_value=json.dumps(meta)), self.assertRaises(ValueError):
            u.inspect_release(q,self.home)
