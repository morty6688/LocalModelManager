from pathlib import Path
import os,sys,json,_winapi,tempfile
import migrate as m
def setup(dep):
 src=dep/'原目录'
 paths=['models/sample.gguf','lora/demo-LoRA.gguf','models/test.gguf.'+'1'*64+'.part','runtime/cuda/'+'0'*64+'.zip','mcp/available.json','mcp/cache/example','mcp/example.py']
 for item in paths:
  p=src/item;p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(b'GGUF')
 (src/'mcp/available.json').write_text('{"mcpServers":{}}')
 (src/'models/stay.txt').write_text('keep')
 (src/'leave.doc').write_text('keep')
 _winapi.CreateJunction(str(src/'mcp'),str(dep/'mcp'))
 (dep/'cache-groups').mkdir()
 (dep/'cache-groups/a.json').write_text(json.dumps(dict(Model=str(src/paths[0]),Adapter=str(src/paths[1]))))
 (dep/'manager.json').write_text(json.dumps(dict(FileName=str(src/paths[0]),AdapterPath=str(src/paths[1]),Context=32768)))
 (dep/'launch.cmd').write_bytes(('@echo off\r\nset "MODEL='+str(src/paths[0])+'"\r\nset "ADAPTER='+str(src/paths[1])+'"\r\n').encode())
 (dep/'mcp.json').write_text('{"mcpServers":{}}')
 (dep/'download-folders.json').write_text(json.dumps([str(src)]))
 return src,paths
def run(dep,target):
 src,paths=setup(dep)
 def check(root):
  assert all((root/p).is_file() for p in paths)
  cache=json.loads((dep/'cache-groups/a.json').read_bytes())
  assert Path(cache['Model'])==root/paths[0] and Path(cache['Adapter'])==root/paths[1]
  assert (dep/'mcp').resolve()==root/'mcp'
  assert (src/'models/stay.txt').exists() and (src/'leave.doc').exists()
  assert str(root) in (dep/'launch.cmd').read_text(encoding='utf8')
  assert Path(json.loads((dep/'manager.json').read_bytes())['FileName'])==root/paths[0]
  assert json.loads((dep/'download-folders.json').read_bytes())[-1]==str(root)
 def perform(dst):return m.migrate(dep,dict(src=str(src),dst=str(dst),folders=[str(src),str(dst)]))
 check(src)
 for path in [src/'nested',dep]:
  try:perform(path)
  except ValueError:pass
  else:raise AssertionError('nested')
 conflict=target/'models/sample.gguf';conflict.parent.mkdir(parents=True);conflict.write_bytes(b'conflict')
 try:perform(target)
 except ValueError:pass
 else:raise AssertionError('collision')
 assert conflict.read_bytes()==b'conflict';conflict.unlink()
 check(src)
 real=m.write_bytes
 def fail(p,data):
  if p.name=='download-folders.json':raise RuntimeError('test rollback')
  real(p,data)
 m.write_bytes=fail
 try:perform(target)
 except RuntimeError as e:assert str(e)=='test rollback',str(e)
 else:raise AssertionError('not failed')
 finally:m.write_bytes=real
 check(src)
 print(perform(target));check(target)
 assert all(not (src/p).exists() for p in paths)
 print('PASS',target.drive)
if __name__=='__main__':
 for base in sys.argv[1:]:
  with tempfile.TemporaryDirectory(dir=Path.cwd()) as dep,tempfile.TemporaryDirectory(dir=Path(base).resolve()) as dst:
   run(Path(dep),Path(dst)/'迁移 测试')


