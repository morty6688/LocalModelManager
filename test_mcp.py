"""Run in temporary directories only. No network or installed MCP is used."""
import json,hashlib,os,tempfile,unittest
from pathlib import Path
from unittest import mock
import mcp_store as store

class LauncherTests(unittest.TestCase):
 @unittest.skipUnless(os.name=='nt','Windows only')
 def test_private_win32(self):
    import subprocess,sys
    with tempfile.TemporaryDirectory() as tmp:
        base=Path(tmp)
        for folder in ('win32/lib','pywin32_system32','pythonwin'):
            (base/'packages'/folder).mkdir(parents=True)
        (base/'packages/win32/lib/pywintypes.py').write_text('test_value=42')
        (base/'packages/unsafe.pth').write_text('import sys;sys.exit(7)')
        script=base/'serve.py'
        script.write_text(store.PYTHON_BOOTSTRAP+'import pywintypes;assert pywintypes.test_value==42 and sys.flags.no_site and sys.flags.isolated')
        subprocess.run([sys.executable,'-I','-S',str(script)],check=True)

class Recommendation(unittest.TestCase):
 def test_resolve(self):
    for kind,name in [('npm','@playwright/mcp'),('pypi','mcp-server-fetch')]:
        with mock.patch.object(store,'latest_for',return_value='1.2.3') as latest:
            self.assertEqual(store.resolve_package(dict(kind=kind,name=name)),dict(kind=kind,name=name,key=store.key_for(kind,name),version='1.2.3'))
            latest.assert_called_once_with(kind,name)
 def test_reject(self):
    with mock.patch.object(store,'latest_for',return_value='bad version') as latest:
        with self.assertRaises(ValueError):store.resolve_package(dict(kind='npm',name='../abc'))
        latest.assert_not_called()
        with self.assertRaises(ValueError):store.resolve_package(dict(kind='npm',name='abc'))

class Lifecycle(unittest.TestCase):
 def setUp(self):
    tmp=tempfile.TemporaryDirectory()
    self.addCleanup(tmp.cleanup)
    self.addCleanup(os.chdir,Path.cwd())
    os.chdir(tmp.name)
    Path('config/mcp').mkdir(parents=True)
    Path('mcp').mkdir()
    self.catalog=Path('config/mcp/available.json')
    self.active=Path('config/mcp.json')
    self.first=Path('config/mcp/first.json')
    entries={'filesystem':{'command':'python','args':['-I','-u','mcp/readonly.py','filesystem']},'web':{'command':'python','args':['mcp/web.py']}}
    for p in [self.catalog,self.active]:store.output(p,json.dumps({'mcpServers':entries}).encode())
    self.root='D:/projects'
    self.fs=Path('mcp/node_modules/@modelcontextprotocol/server-filesystem')
    self.fs.mkdir(parents=True)
    (self.fs/'package.json').write_text('{"version":"1.0.0"}')
    self.first.write_text(json.dumps({'mcpServers':{'filesystem':{'command':'node','args':['mcp/node_modules/@modelcontextprotocol/server-filesystem/dist/index.js',self.root]}}}))
    self.emit=mock.patch.object(store,'emit').start()
    self.addCleanup(mock.patch.stopall)
    mock.patch.object(store,'latest_for',return_value='1.1.0').start()
 def request(self,op,key='filesystem'):
    digest=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
    return dict(key=key,action=op,version='1.1.0',folder=str(Path.cwd()),catalogHash=digest(self.catalog),activeHash=digest(self.active))
 def test_manual_policy(self):
    Path('config/mcp-policy.json').write_text('"manual"')
    auto=dict(action='updates',automatic=True)
    store.manage(auto)
    self.assertTrue(self.emit.call_args.kwargs['unchecked'])
    store.manage(dict(action='inventory'))
    store.latest_for.assert_not_called()
    store.manage(dict(action='updates'))
    store.manage(auto)
    store.latest_for.assert_called_once()
    self.assertTrue(self.emit.call_args.kwargs['rows'][0]['update'])
 def test_weekly_policy(self):
    policy=Path('config/mcp-policy.json')
    policy.write_text('"weekly"')
    auto=dict(action='updates',automatic=True)
    with mock.patch.object(store.time,'time',return_value=1700000000) as clock:
        store.manage(auto)
        clock.return_value+=604799
        store.manage(auto)
        store.latest_for.assert_called_once()
        clock.return_value+=1
        store.manage(auto)
        self.assertEqual(store.latest_for.call_count,2)
        store.manage(dict(action='updates'))
        self.assertEqual(store.latest_for.call_count,3)
        clock.return_value+=86400
        policy.write_text('"daily"')
        store.manage(auto)
        self.assertEqual(store.latest_for.call_count,4)
 def test_daily_versions(self):
    auto=dict(action='updates',automatic=True)
    with mock.patch.object(store.time,'time',return_value=store.time.mktime((2026,12,25,23,59,58,0,0,-1))) as clock:
        store.manage(auto)
        store.latest_for.assert_called_once()
        self.assertTrue(self.emit.call_args.kwargs['rows'][0]['update'])
        self.active.write_text('{"mcpServers":{}}')
        (self.fs/'package.json').write_text('{"version":"1.1.0"}')
        store.manage(auto)
        row=self.emit.call_args.kwargs['rows'][0]
        self.assertFalse(row['enabled'] or row['update'])
        self.assertEqual(row['status'],'已最新')
        store.manage(dict(action='inventory'))
        store.latest_for.assert_called_once()
        clock.return_value+=4
        store.manage(auto)
        self.assertEqual(store.latest_for.call_count,2)
        store.manage(dict(action='updates'))
        self.assertEqual(store.latest_for.call_count,3)
 def test_failed_cache_and_manual_retry(self):
    auto=dict(action='updates',automatic=True)
    store.latest_for.side_effect=[OSError(),'1.3.0']
    store.manage(auto)
    store.manage(auto)
    self.assertEqual(self.emit.call_args.kwargs['rows'][0]['status'],'检查失败')
    store.latest_for.assert_called_once()
    store.manage(dict(action='updates'))
    store.manage(auto)
    self.assertEqual(self.emit.call_args.kwargs['rows'][0]['latest'],'1.3.0')
    self.assertEqual(store.latest_for.call_count,2)
 def test_update_then_remove(self):
    def fake(stage,*args):
        (stage/'index.js').write_text('test')
        return 'node',[],Path('index.js')
    with mock.patch.object(store,'node_install',fake):
        store.manage(self.request('upgrade'))
    entry=store.read(self.first)['mcpServers']['filesystem']['args']
    self.assertEqual(entry[1],self.root)
    self.assertIn('mcp/readonly.py',store.read(self.active)['mcpServers']['filesystem']['args'])
    self.assertTrue(Path(entry[0]).exists())
    store.manage(self.request('remove'))
    self.assertTrue(self.fs.exists())
    self.assertFalse(Path(entry[0]).exists())
    for p in (self.catalog,self.active):self.assertEqual(list(store.read(p)['mcpServers']),['web'])
 def test_stale(self):
    request=self.request('remove')
    self.active.write_text('{"mcpServers":{}}')
    with self.assertRaises(ValueError):store.manage(request)
    self.assertIn('filesystem',store.read(self.catalog)['mcpServers'])
 def test_rollback(self):
    before=self.catalog.read_bytes()
    def fail(p,data):
        if p==self.active:raise PermissionError()
        p.write_bytes(data)
    with mock.patch.object(store,'output',fail):
        with self.assertRaises(PermissionError):store.manage(self.request('remove'))
    self.assertEqual(before,self.catalog.read_bytes())
 def test_bad_directory(self):
    data=store.read(self.catalog)
    data['managerPackages']={'filesystem':dict(directory='../project',version='1.0.0')}
    self.catalog.write_text(json.dumps(data))
    with self.assertRaises(ValueError):store.manage(self.request('remove'))
 def test_failed_update(self):
    with mock.patch.object(store,'node_install',side_effect=ValueError('timeout')):
        with self.assertRaises(ValueError):store.manage(self.request('upgrade'))
    self.assertTrue(self.fs.exists())
    self.assertFalse(list(Path('mcp/servers').iterdir()))
    self.assertIn('filesystem',store.read(self.active)['mcpServers'])
if __name__=='__main__':unittest.main()

