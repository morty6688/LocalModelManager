import unittest,tempfile
from unittest.mock import patch
import download as models
import mcp_store as packages

class Priorities(unittest.TestCase):
    def test_empty_catalog(self):
        seen=[]
        def get(src):
            seen.append(src)
            return [] if src=='ms' else [1]
        self.assertEqual(models.lookup(dict(src='ms',fallback=True),get),('hf',[1]))
        self.assertEqual(seen,['ms','hf'])
        seen.clear()
        with self.assertRaises(ValueError):models.lookup(dict(src='ms',fallback=False),get)
        self.assertEqual(seen,['ms'])

    def test_interrupt(self):
        with patch.object(models,'catalog',side_effect=InterruptedError) as get:
            with self.assertRaises(InterruptedError):models.lookup(dict(src='hf',fallback=True),get)
            self.assertEqual(get.call_count,1)

    def test_shard_mismatch(self):
        group=dict(name='test.gguf',size=2,files=[dict(path='a',size=1,sha='1'),dict(path='b',size=1,sha='2')])
        alt=dict(group,files=[group['files'][0],dict(path='b',size=1,sha='3')])
        with tempfile.TemporaryDirectory() as folder,patch.object(models,'emit') as emit,patch.object(models,'catalog',side_effect=[[group],[group],[alt]]),patch.object(models,'download',side_effect=OSError) as transfer:
            q=dict(src='ms',repo='test/repo',folder=folder,action='list',fallback=True)
            models.main(q)
            item=emit.call_args.kwargs['items'][0]
            with self.assertRaisesRegex(ValueError,'SHA-256'):models.main(dict(q,action='download',**item))
            self.assertEqual(transfer.call_count,1)

    def test_mirrors(self):
        with patch.object(packages,'sources',dict(pypi='ustc',npm='npmmirror',fallback=True)),patch.object(packages,'emit'):
            seen=[]
            def attempt(index):
                seen.append(index)
                if len(seen)==1:raise OSError('unavailable')
                return 7
            self.assertEqual(packages.with_index('pypi',attempt),7)
            self.assertEqual(seen,['https://mirrors.ustc.edu.cn/pypi/simple/','https://pypi.org/simple'])
            self.assertEqual(packages.indexes('npm'),['https://registry.npmmirror.com/','https://registry.npmjs.org/'])
            packages.sources.update(pypi='tuna',fallback=False)
            self.assertEqual(packages.indexes('pypi'),['https://pypi.tuna.tsinghua.edu.cn/simple/'])
            self.assertEqual(len(packages.indexes('npm')),1)

if __name__=='__main__':unittest.main()

