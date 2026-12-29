"""Move one deployment's categorized downloads on Windows. JSON lines over stdio."""
from pathlib import Path
import tempfile, hashlib, json, os, re, shutil, stat, sys, time, uuid, _winapi

def emit(kind,text):
    print(json.dumps(dict(kind=kind,text=text)),flush=True)

def linked(p):
    try:return bool(p.lstat().st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT)
    except FileNotFoundError:return False

def plain(p):
    for part in (p,*p.parents):
        if linked(part):raise ValueError('迁移路径包含链接：'+str(part))

def files(folder):
    if linked(folder):raise ValueError('不迁移链接：'+str(folder))
    if not folder.exists():return
    for child in folder.iterdir():
        if linked(child):raise ValueError('不迁移链接：'+str(child))
        if child.is_dir():yield from files(child)
        elif child.is_file():yield child

def plan(src,dst,dep):
    if not src.is_absolute() or not dst.is_absolute() or src.parent==src or dst.parent==dst:
        raise ValueError('请选择本机文件夹。')
    plain(src);plain(dst)
    if src.is_relative_to(dst) or dst.is_relative_to(src):
        raise ValueError('新旧目录不能相同或互相包含。')
    if not src.is_dir():raise ValueError('原目录不可用，请检查磁盘连接。')
    link=dep/'mcp'
    installed=link.is_junction() and link.resolve(strict=True)==src/'mcp'
    items=[]
    for name in ('models','lora','hub','adapters','runtime','mcp'):
        folder=src/name
        if name=='mcp' and not installed:
            plain(folder)
            folder=folder/'cache'
        for f in files(folder):
            if name=='runtime':
                if not re.fullmatch(r'[a-f0-9]{64}\.(?:zip|joining|\d+\.(?:part|tmp))',f.name,re.I):continue
            elif name!='mcp' and not re.search(r'\.gguf(?:\.[0-9a-f]{64}\.part(?:\.bad-\d+)?)?$',f.name,re.I):continue
            items.append(f)
    if installed and (os.path.lexists(dst/'mcp') or any(dst.is_relative_to(dep/name) for name in ("bin","runtime-data","mcp"))):
        raise ValueError('目标存在 MCP 文件夹或与程序目录冲突，请另选目录。')
    for name in {f.relative_to(src).parts[0] for f in items}:
        plain(dst/name)
    parents=set()
    for f in items:
        target=dst/f.relative_to(src)
        if target.parent not in parents:
            plain(target.parent)
            parents.add(target.parent)
        if os.path.lexists(target):raise ValueError('目标已有同名文件，未覆盖：'+str(target))
    return items,installed

def write_bytes(path,data):
    tmp=path.with_name(uuid.uuid4().hex+'.tmp')
    try:
        with tmp.open('xb') as out:out.write(data)
        tmp.replace(path)
    finally:tmp.unlink(missing_ok=True)

def configs(dep,src,dst,items,folders):
    changes={}
    mapped={p:dst/p.relative_to(src) for p in items if p.suffix.lower()=='.gguf'}
    settings=dep/'manager.json'
    if mapped and settings.exists():
        doc=json.loads(settings.read_bytes())
        for key in ('FileName','AdapterPath'):
            if doc.get(key):
                p=Path(doc[key])
                if p in mapped:doc[key]=str(mapped[p])
        if isinstance(doc.get('Contexts'),dict):
            doc['Contexts']={str(mapped.get(Path(k),Path(k))):v for k,v in doc['Contexts'].items()}
        changes[settings]=json.dumps(doc,ensure_ascii=False).encode()
    metadata=dep/'cache-groups'
    if mapped and metadata.is_dir() and not metadata.is_junction() and not metadata.is_symlink():
        for file in metadata.glob('*.json'):
            plain(file)
            try:
                group=json.loads(file.read_bytes())
            except (ValueError, UnicodeError):
                continue
            if not isinstance(group,dict):continue
            changed=False
            for key in ('Model','Adapter'):
                if isinstance(group.get(key),str) and Path(group[key]) in mapped:
                    group[key]=str(mapped[Path(group[key])])
                    changed=True
            if changed:
                changes[file]=json.dumps(group,ensure_ascii=False).replace('"/Date(',r'"\/Date(').replace(')/"',r')\/"').encode()
    profiles=dep/'presets.json'
    if mapped and profiles.exists():
        rows=json.loads(profiles.read_bytes())
        for row in rows:
            for key in ('FileName','AdapterPath'):
                if row.get(key) and Path(row[key]) in mapped:
                    row[key]=str(mapped[Path(row[key])])
        changes[profiles]=json.dumps(rows,ensure_ascii=False).encode()
    cmd=dep/'launch.cmd'
    if mapped and cmd.exists():
        text=cmd.read_bytes().decode('utf-8-sig')
        before=text
        for p,to in mapped.items():
            old=str(p).replace('%','%%')
            if old in text:
                text=text.replace(old,str(to).replace('%','%%'))
        if text!=before:
            if 'chcp 65001' not in text:text=text.replace('@echo off','@echo off\r\nchcp 65001 >nul',1)
            text=text.replace('set "EXTRA=--lora %ADAPTER%"','set "EXTRA=--lora "%ADAPTER%""')
            changes[cmd]=text.encode()
    changes[dep/'download-folders.json']=json.dumps(folders).encode()
    return changes

def migrate(dep,q):
    src,dst=Path(q['src']),Path(q['dst'])
    emit('progress','正在检查文件、路径冲突和磁盘空间…')
    with_files=q.get('withFiles',True)
    if with_files:
        items,installed=plan(src,dst,dep)
    else:
        items,installed=[],False
        plain(src);plain(dst)
        if not dst.is_absolute() or dst==src or dst.parent==dst:raise ValueError('请选择其他本机目录。')
    shared=(dep/'config').is_junction()
    groups={}
    if shared:
        for name,sub in [('config','config'),('data','data'),('engine','runtime/engine')]:
            link_path=dep/name
            if name=='engine' and not with_files:continue
            if not link_path.is_junction():
                if name=='config':raise ValueError('缺少配置联接。')
                continue
            old_dir=link_path.resolve(strict=True)
            if name=='engine' and old_dir!=src/sub:continue
            new_dir=dst/sub
            plain(old_dir);plain(new_dir)
            if new_dir.is_relative_to(old_dir) or old_dir.is_relative_to(new_dir) or dst.is_relative_to(old_dir):
                raise ValueError('目标与现有配置或数据目录重叠。')
            if os.path.lexists(new_dir):raise ValueError('目标已有同名目录，不会覆盖：'+str(new_dir))
            groups[name]=(old_dir,new_dir,list(files(old_dir)))
        if not (groups['config'][0]/'mcp.json').is_file():raise ValueError('未找到原 MCP 配置。')
        if any(dst.is_relative_to(p) for p in [dep/'mcp',dep/'config',dep/'engine',dep/'data']):
            raise ValueError('目标与程序目录冲突。')
    changes=configs(groups['config'][0] if shared else dep,src,dst,items,q['folders'])
    for p in changes:plain(p)
    original={p:p.read_bytes() if p.exists() else None for p in changes}
    dst.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryFile(dir=dst):pass
    same=src.stat().st_dev==dst.stat().st_dev
    total=sum(p.stat().st_size for p in items)
    extra=sum(f.stat().st_size for old_dir,new_dir,entries in groups.values() for f in entries)
    if shutil.disk_usage(dst).free<extra+(0 if same else total)+64*1024**2:
        raise ValueError('目标磁盘空间不足，迁移需要 %.2f GiB。'%((extra+(0 if same else total))/1024**3))
    link=dep/'mcp'
    pending=dep/('mcp-new-'+uuid.uuid4().hex)
    previous=dep/('mcp-old-'+uuid.uuid4().hex)
    undo=[];copied=[];done=0;last=0;old_links=[]
    if installed and same:
        total-=sum(p.stat().st_size for p in items if p.is_relative_to(src/'mcp'))
    def rename(old,new):
        old.rename(new)
        undo.append(lambda:new.rename(old))
    def update():
        nonlocal last
        if time.monotonic()-last>.25:
            emit('progress','正在迁移  %.1f / %.1f MiB'%(done/1048576,total/1048576))
            last=time.monotonic()
    try:
        # Stage managed directories first. Originals stay intact until all links switch.
        for name,(old_dir,new_dir,entries) in groups.items():
            emit('progress','正在复制并校验 '+name+'…')
            new_dir.mkdir(parents=True)
            undo.append(new_dir.rmdir)
            for p in entries:
                target=new_dir/p.relative_to(old_dir)
                missing=[]
                parent=target.parent
                while not parent.exists():missing.append(parent);parent=parent.parent
                for folder in reversed(missing):
                    folder.mkdir();undo.append(folder.rmdir)
                signature=p.stat()
                h=hashlib.sha256()
                with p.open('rb') as inp,target.open('xb') as out:
                    undo.append(target.unlink)
                    while block:=inp.read(4*1024**2):
                        h.update(block);out.write(block)
                with target.open('rb') as inp:
                    if hashlib.file_digest(inp,'sha256').digest()!=h.digest():raise ValueError('校验失败：'+str(p))
                copied.append((p,signature))
            if name=='config':
                for p,data in changes.items():
                    if (p.read_bytes() if p.exists() else None)!=original[p]:raise ValueError('配置已更改，请重试。')
                    target=new_dir/p.relative_to(old_dir)
                    if not target.exists():undo.append(target.unlink)
                    write_bytes(target,data)
        if installed and same:
            rename(src/'mcp',dst/'mcp')
            # The junction still names the old path until the switch below.
        if installed and not same:
            (dst/'mcp').mkdir()
            undo.append((dst/'mcp').rmdir)
        for p in items:
            if installed and same and p.is_relative_to(src/'mcp'):continue
            target=dst/p.relative_to(src)
            if not target.parent.exists():
                missing=[]
                parent=target.parent
                while not parent.exists():missing.append(parent);parent=parent.parent
                for folder in reversed(missing):
                    folder.mkdir()
                    undo.append(folder.rmdir)
            if same:
                done+=p.stat().st_size
                rename(p,target);update()
            else:
                signature=p.stat()
                h=hashlib.sha256()
                with p.open('rb') as inp,target.open('xb') as out:
                    undo.append(target.unlink)
                    while block:=inp.read(4*1024**2):
                        h.update(block);out.write(block);done+=len(block);update()
                with target.open('rb') as inp:
                    if hashlib.file_digest(inp,'sha256').digest()!=h.digest():
                        raise ValueError('复制校验失败：'+str(p))
                shutil.copystat(p,target)
                copied.append((p,signature))
        if installed:
            _winapi.CreateJunction(str(dst/'mcp'),str(pending))
            undo.append(pending.rmdir)
            rename(link,previous)
            rename(pending,link)
            if not shared and not (link/'available.json').is_file():raise ValueError('无法验证 MCP 配置。')
        for name in reversed(groups):
            old_dir,new_dir,entries=groups[name]
            anchor=dep/name
            temp=dep/(name+'-new-'+uuid.uuid4().hex)
            prev=dep/(name+'-old-'+uuid.uuid4().hex)
            if anchor.resolve(strict=True)!=old_dir:raise ValueError('目录已变化，取消切换。')
            _winapi.CreateJunction(str(new_dir),str(temp))
            undo.append(temp.rmdir)
            rename(anchor,prev);rename(temp,anchor)
            old_links.append(prev)
            if anchor.resolve(strict=True)!=new_dir:raise ValueError('目录联接验证失败。')
        for p,data in ([] if shared else changes.items()):
            old=original[p]
            if (p.read_bytes() if p.exists() else None)!=old:raise ValueError('配置已更改，请重试。')
            write_bytes(p,data)
            undo.append(lambda p=p,old=old:write_bytes(p,old) if old is not None else p.unlink())
    except Exception as error:
        failures=[]
        for action in reversed(undo):
            try:action()
            except Exception as ex:failures.append(str(ex))
        if failures:raise RuntimeError('回滚未完成，请保留两边文件。'+failures[0]) from error
        raise
    leftovers=0
    for prev in old_links:
        try:prev.rmdir()
        except OSError:leftovers+=1
    if installed:
        try:previous.rmdir()
        except OSError:leftovers+=1
    for p,signature in copied:
        try:
            now=p.stat()
            if not os.path.samestat(now,signature) or now.st_size!=signature.st_size or now.st_mtime_ns!=signature.st_mtime_ns:
                leftovers+=1
            else:p.unlink()
        except OSError:leftovers+=1
    for folder in sorted({d for p in items for d in p.parents if d!=src and d.is_relative_to(src)},key=lambda x:-len(x.parts)):
        try:
            if not linked(folder):folder.rmdir()
        except OSError:pass
    for old_dir,new_dir,entries in groups.values():
        for folder in sorted({d for p in entries for d in p.parents if d.is_relative_to(old_dir)}|{old_dir},key=lambda x:-len(x.parts)):
            try:folder.rmdir()
            except OSError:pass
    count=len(items)+sum(len(v[2]) for v in groups.values())
    return '已保存设置，迁移了 %d 个文件。'%count+('原位置有 %d 项未清理。'%leftovers if leftovers else '')

if __name__=='__main__':
    try:emit('complete',migrate(Path.cwd(),json.loads(sys.stdin.buffer.readline())))
    except Exception as error:emit('error',str(error))

