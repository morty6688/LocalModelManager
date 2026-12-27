from test_move import setup
from pathlib import Path
import tempfile,json,_winapi,sys
import migrate as m
def attach(dep,src):
 for k,sub in [('config','config'),('data','data'),('engine','runtime/engine')]:
  (src/sub).mkdir(parents=True)
  _winapi.CreateJunction(str(src/sub),str(dep/k))
 for f in ('manager.json','launch.cmd','mcp.json','download-folders.json'):
  (dep/f).rename(dep/'config'/f)
 (dep/'config/mcp').mkdir()
 (src/'mcp/available.json').rename(dep/'config/mcp/available.json')
 (dep/'data/memory.jsonl').write_bytes(b'memory')
 (dep/'engine/bin').mkdir()
 (dep/'engine/bin/a.dll').write_bytes(b'binary')
 (dep/'engine/runtime-data/previous').mkdir(parents=True)
 (dep/'engine/runtime-data/previous/b.dll').write_bytes(b'backup')
def test(dep,base):
 src,paths=setup(dep)
 attach(dep,src)
 (dep/'config/presets.json').write_text(json.dumps([dict(FileName=str(src/paths[0]),AdapterPath=str(src/paths[1]))]))
 (dep/'config/disk-cache.json').write_bytes(b'{"Enabled":true,"LimitGiB":4}')
 (dep/'data/prompt-cache/group').mkdir(parents=True)
 (dep/'data/prompt-cache/group/test.cache').write_bytes(b'cache')
 dst=base/'新 目录'
 def go(a,b,full):return m.migrate(dep,dict(src=str(a),dst=str(b),withFiles=full,folders=[str(a),str(b)]))
 def check(config,assets):
  assert (dep/'data/prompt-cache/group/test.cache').read_bytes()==b'cache'
  assert json.loads((dep/'config/disk-cache.json').read_bytes())==dict(Enabled=True,LimitGiB=4)
  assert (dep/'config').resolve()==config/'config'
  assert (dep/'data').resolve()==config/'data'
  assert (dep/'mcp').resolve()==assets/'mcp'
  assert (dep/'engine').resolve()==assets/'runtime/engine'
  assert (dep/'engine/bin/a.dll').read_bytes()==b'binary'
  assert (dep/'engine/runtime-data/previous/b.dll').read_bytes()==b'backup'
  assert (dep/'data/memory.jsonl').read_bytes()==b'memory'
  preset=json.loads((dep/'config/presets.json').read_bytes())[0]
  assert Path(preset['FileName'])==assets/paths[0] and Path(preset['AdapterPath'])==assets/paths[1]
  assert Path(json.loads((dep/'config/manager.json').read_bytes())['FileName'])==assets/paths[0]
  assert Path(json.loads((dep/'config/download-folders.json').read_bytes())[-1])==config
  assert (dep/'config/mcp/available.json').is_file()
  assert (assets/paths[0]).is_file()
 check(src,src)
 (dst/'config').mkdir(parents=True)
 try:go(src,dst,False)
 except ValueError:pass
 else:raise AssertionError('conflict')
 (dst/'config').rmdir()
 go(src,dst,False)
 check(dst,src)
 go(dst,src,False)
 check(src,src)
 real=_winapi.CreateJunction
 def fail(a,b):
  if 'config-new-' in b:raise RuntimeError('injected')
  real(a,b)
 _winapi.CreateJunction=fail
 try:go(src,dst,True)
 except RuntimeError as e:assert str(e)=='injected',str(e)
 else:raise AssertionError('not failed')
 finally:_winapi.CreateJunction=real
 check(src,src)
 go(src,dst,True)
 check(dst,dst)
 go(dst,src,True)
 check(src,src)
 print('PASS',base.drive)
if __name__=='__main__':
 for base in sys.argv[1:]:
  with tempfile.TemporaryDirectory(dir=Path.cwd()) as dep,tempfile.TemporaryDirectory(dir=Path(base).resolve()) as dst:
   test(Path(dep),Path(dst))

