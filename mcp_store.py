"""Search public registries, stage a local stdio package. Never run the downloaded server."""
import sys, os, json, re, hashlib, shutil, time, subprocess, urllib.request, urllib.parse
from pathlib import Path
from importlib.metadata import distributions

def emit(**data):
    print(json.dumps(data,ensure_ascii=True),flush=True)

def fetch(url,params):
    req=urllib.request.Request(url+'?'+urllib.parse.urlencode(params),headers={'User-Agent':'LocalModelManager/1.0','Accept':'application/json'})
    with urllib.request.urlopen(req, timeout=20) as response:
        return json.loads(response.read(8*1024*1024))

def valid(kind,name,version):
    pattern=r'(?:@[a-z0-9][\w.-]*/)?[a-z0-9][\w.-]*' if kind=='npm' else r'[a-zA-Z0-9][\w.-]*'
    return (kind in ('npm','pypi') and len(name)<=180 and re.fullmatch(pattern,name,re.ASCII)
            and re.fullmatch(r'[0-9][a-zA-Z0-9.+_-]{0,63}',version))

def key_for(kind,name):
    canonical=re.sub('[-_.]+','-',name.lower()) if kind=='pypi' else name
    slug=re.sub('[^a-z0-9]+','-',canonical.lower()).strip('-')[:38]
    return kind+'-'+slug+'-'+hashlib.sha256(canonical.encode()).hexdigest()[:8]

def search(q):
    term=q['term'].strip()
    if not term:raise ValueError('请输入关键词。')
    found={}
    def add(kind,name,version,description,publisher,requires=''):
        if not valid(kind,name,version):return
        key=key_for(kind,name)
        found.setdefault(key,dict(key=key,kind=kind,name=name,version=version,
            description=' '.join((description or '').split())[:420],publisher=publisher[:180],requires=requires[:240]))
    if q['source']=='pypi':
        if not valid('pypi',term,'1'):raise ValueError('请输入完整的 PyPI 包名。')
        info=fetch('https://pypi.org/pypi/'+term+'/json',{})['info']
        add('pypi',info['name'],info['version'],info['summary'],info.get('author') or 'PyPI')
    elif q['source']=='npm':
        data=fetch('https://registry.npmjs.org/-/v1/search',dict(text=term if 'mcp' in term.lower() or term.startswith('@') else term+' mcp',size=60))
        for row in data['objects']:
            pkg=row['package']
            if 'mcp' not in (pkg['name']+' '+str(pkg.get('description'))+' '+str(pkg.get('keywords'))).lower() and 'modelcontextprotocol' not in pkg['name']:continue
            add('npm',pkg['name'],pkg['version'],pkg.get('description'),(pkg.get('publisher') or {}).get('username') or 'npm')
    else:
        params=dict(search=term,version='latest',limit=100)
        for _ in range(3):
            data=fetch('https://registry.modelcontextprotocol.io/v0.1/servers',params)
            for row in data['servers']:
                if row.get('_meta',{}).get('io.modelcontextprotocol.registry/official',{}).get('status','active')!='active':continue
                s=row['server']
                for pkg in s.get('packages') or []:
                    if (pkg.get('transport') or {}).get('type')!='stdio':continue
                    kind=pkg.get('registryType')
                    if kind not in ('npm','pypi'):continue
                    hosts={'npm':['https://registry.npmjs.org'],'pypi':['https://pypi.org','https://pypi.org/simple']}
                    url=(pkg.get('registryBaseUrl') or '').rstrip('/')
                    if url and url not in hosts[kind]:continue
                    needs=[v.get('name','环境变量') for v in pkg.get('environmentVariables') or [] if v.get('isRequired') and not v.get('default')]
                    if pkg.get('packageArguments'):needs.append('启动参数')
                    add(kind,pkg.get('identifier',''),pkg.get('version') or s['version'],s.get('description'),s['name'],'、'.join(needs))
            cursor=data.get('metadata',{}).get('nextCursor')
            if not cursor or len(found)>=35:break
            params['cursor']=cursor
    items=list(found.values())
    items.sort(key=lambda x:(x['name'].lower()!=term.lower(),term.lower() not in x['name'].lower()))
    emit(items=items)

def run(cmd,cwd,env):
    r=subprocess.run(cmd,cwd=cwd,env=env,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,timeout=300,creationflags=subprocess.CREATE_NO_WINDOW)
    if r.returncode:
        output=r.stdout.decode('utf-8','replace')
        codes=re.findall(r'\b(?:E[A-Z0-9_]{3,}|[45]\d\d)\b',output)
        raise ValueError('安装失败。请检查网络、版本和 Windows 兼容性。'+(' / '.join(codes[:3])))

# Each worker handles exactly one request. Only allow known package indexes.
sources={}
def indexes(kind):
    urls={'npm':{'official':'https://registry.npmjs.org/','npmmirror':'https://registry.npmmirror.com/'},
          'pypi':{'official':'https://pypi.org/simple','ustc':'https://mirrors.ustc.edu.cn/pypi/simple/','tuna':'https://pypi.tuna.tsinghua.edu.cn/simple/'}}[kind]
    first=urls.get(sources.get(kind),urls['official'])
    return [first,urls['official']] if first!=urls['official'] and sources.get('fallback',True) else [first]

def with_index(kind,operation):
    order=indexes(kind)
    for i,index in enumerate(order):
        try:return operation(index)
        except (subprocess.TimeoutExpired,ValueError,OSError):
            if i+1==len(order):raise
            emit(progress='镜像不可用，正在尝试官方源…')

def node_install(stage,cache,name,version):
    node=shutil.which('node.exe')
    npm=shutil.which('npm.exe')
    if not node:raise ValueError('请先安装 Node.js 和 npm。')
    cli=Path(node).parent/'node_modules/npm/bin/npm-cli.js'
    if not cli.exists() and not npm:raise ValueError('未找到 npm。')
    (stage/'package.json').write_text('{"private":true}',encoding='utf8')
    args=[node,str(cli)] if cli.exists() else [npm]
    with_index('npm',lambda index:run(args+['install','--ignore-scripts','--prefer-offline','--no-bin-links','--no-audit','--no-fund','--fetch-retries=1',
        '--registry='+index,'--cache',str(cache/'npm'),'--save-exact',name+'@'+version],stage,os.environ.copy()))
    pkg=stage/'node_modules'/name
    meta=json.loads((pkg/'package.json').read_bytes())
    if meta['name']!=name or meta['version']!=version:raise ValueError('安装包信息不匹配。')
    entry=meta.get('bin')
    if isinstance(entry,dict):
        entry=entry.get(name.split('/')[-1]) or (next(iter(entry.values())) if len(entry)==1 else None)
    if not isinstance(entry,str):raise ValueError('该包没有唯一的命令行入口，无法自动配置。')
    path=(pkg/entry).resolve()
    if not path.is_relative_to(pkg.resolve()) or not path.is_file() or path.suffix.lower() not in ('.js','.cjs','.mjs',''):
        raise ValueError('该包没有可用的 Node.js 入口。')
    return node,[],path.relative_to(stage.resolve())

# The engine may stop tool discovery after 10s, before ONNX Runtime loads.
MARKITDOWN_STDIO = '''"""Fast stdio handshake for the local MarkItDown MCP. Load converters on demand."""
import asyncio
from mcp.server.mcpserver import MCPServer

server = MCPServer("markitdown")

def load_converter():
    from markitdown_mcp.__main__ import convert_to_markdown
    return convert_to_markdown

@server.tool()
async def convert_to_markdown(uri: str) -> str:
    """Convert a resource described by an http:, https:, file: or data: URI to markdown"""
    convert = await asyncio.to_thread(load_converter)
    return await convert(uri)

if __name__ == "__main__":
    server.run()
'''

# Isolated -I -S skips pywin32.pth. Load only the private win32 paths, not arbitrary .pth hooks.
PYTHON_BOOTSTRAP="""import sys,pathlib,importlib.metadata,os
libs=pathlib.Path(__file__).resolve().parent/'packages'
sys.path.insert(0,str(libs))
if os.name=='nt' and (libs/'pywin32_system32').is_dir():
    sys.path.extend(str(libs/sub) for sub in ('win32','win32/lib','pythonwin'))
    _win_dll=os.add_dll_directory(str(libs/'pywin32_system32'))
"""

def python_install(stage,cache,name,version):
    libs=stage/'packages'
    uv=shutil.which('uv.exe')
    env={k:v for k,v in os.environ.items() if not k.upper().startswith(('PIP_','UV_'))}
    if uv:
        args=[uv,'pip','install','--no-config','--python',sys.executable,'--link-mode','copy','--only-binary',':all:','--cache-dir',str(cache/'uv')]
    else:
        args=[sys.executable,'-I','-m','pip','--isolated','install','--disable-pip-version-check','--no-input','--no-compile','--only-binary=:all:','--cache-dir',str(cache/'pip')]
    with_index('pypi',lambda index:run(args+['--index-url',index,'--target',str(libs),name+'=='+version],stage,env))
    targets=[d for d in distributions(path=[str(libs)]) if key_for('pypi',d.name)==key_for('pypi',name)]
    if len(targets)!=1:raise ValueError('未找到安装包。')
    scripts=[e.name for e in targets[0].entry_points if e.group=='console_scripts']
    if not scripts or (len(scripts)>1 and name not in scripts):raise ValueError('该 Python 包没有唯一的命令行入口。')
    script=name if name in scripts else scripts[0]
    launch=MARKITDOWN_STDIO if key_for('pypi',name)==key_for('pypi','markitdown-mcp') else f"sys.exit(next(e for e in importlib.metadata.distribution({name!r}).entry_points if e.group=='console_scripts' and e.name=={script!r}).load()())\n"
    (stage/'serve.py').write_text(PYTHON_BOOTSTRAP+launch,encoding='utf8')
    return sys.executable,['-I','-S','-u'],Path('serve.py')

def install(q):
    item=q['item']
    name,kind,version=item['name'],item['kind'],item['version']
    if not valid(kind,name,version) or key_for(kind,name)!=item['key']:raise ValueError('包名或版本无效。')
    shared=Path(q['folder'])
    mcp=shared/'mcp'
    link=Path.cwd()/'mcp'
    relative='mcp' if link.resolve()==mcp.resolve() else 'data'
    base=shared/relative/('servers' if relative=='mcp' else 'mcp-servers')
    dest=base/item['key']
    if dest.exists():raise ValueError('目录已存在，未覆盖已有文件。')
    base.mkdir(exist_ok=True,parents=True)
    if not base.resolve().is_relative_to(shared.resolve()):raise ValueError('安装目录指向共享目录外部。')
    # uv and Windows scanners can briefly lock newly written DLLs.
    # Reserve the final directory exclusively and publish only a validated entry.
    dest.mkdir()
    stage=dest
    complete=False
    try:
        emit(progress='正在下载 '+name+' 及其依赖…')
        params=(stage,mcp/'cache',name,version)
        if kind=='npm':command,args,entry=node_install(*params)
        else:command,args,entry=python_install(*params)
        executable=dest/entry
        if (Path.cwd()/relative).resolve()==(shared/relative).resolve():executable=executable.relative_to(shared)
        args.append(executable.as_posix())
        emit(progress='正在检查命令行入口…')
        if not executable.is_file():raise ValueError('未找到启动文件。')
        complete=True
        emit(config=dict(command=command,args=args,timeout_ms=60000))
    finally:
        if not complete:
            for attempt in range(8):
                try:
                    shutil.rmtree(stage)
                    break
                except FileNotFoundError:break
                except PermissionError:time.sleep(.35)

# Local inventory and transactional maintenance.
import concurrent.futures, uuid, zipfile, stat

BUILTIN={
 'context7':('npm','@upstash/context7-mcp','Context7'),
 'filesystem':('npm','@modelcontextprotocol/server-filesystem','Filesystem'),
 'git':('pypi','mcp-server-git','Git'),
 'memory':('npm','@modelcontextprotocol/server-memory','Memory'),
 'web':('local','web.py','Web Search'),
 'serena':('pypi','serena-agent','Serena'),
 'github':('github','github/github-mcp-server','GitHub'),
 'playwright':('npm','@playwright/mcp','Playwright'),
 'markitdown':('pypi','markitdown-mcp','MarkItDown'),
 'thinking':('npm','@modelcontextprotocol/server-sequential-thinking','Sequential Thinking')
}
def read(p):
    return json.loads(p.read_bytes())
def output(p,data):
    tmp=p.with_name('.mcp-'+uuid.uuid4().hex+'.tmp')
    try:
        tmp.write_bytes(data)
        os.replace(tmp,p)
    finally:tmp.unlink(missing_ok=True)

def newer(current,latest):
    try:from packaging.version import Version
    except ImportError:from pip._vendor.packaging.version import Version
    return Version(latest)>Version(current)

def release():
    path='repos/github/github-mcp-server/releases/latest'
    if shutil.which('gh'):
        try:
            r=subprocess.run(['gh','api','--hostname','github.com',path],capture_output=True,timeout=20,creationflags=subprocess.CREATE_NO_WINDOW)
            if not r.returncode:return json.loads(r.stdout)
        except (OSError,ValueError,subprocess.TimeoutExpired):pass
    return fetch('https://api.github.com/'+path,{})

def latest_for(kind,name):
    if kind=='npm':return fetch('https://registry.npmjs.org/'+urllib.parse.quote(name,safe='@')+'/latest',{})['version']
    if kind=='pypi':return fetch('https://pypi.org/pypi/'+name+'/json',{})['info']['version']
    if kind=='github':return release()['tag_name'].lstrip('v')

def resolve_package(item):
    kind,name=item['kind'],item['name']
    if not valid(kind,name,'1'):raise ValueError('包名无效。')
    version=latest_for(kind,name)
    if not valid(kind,name,version):raise ValueError('版本无效。')
    return dict(kind=kind,name=name,version=version,key=key_for(kind,name))

def github_install(stage,version):
    rel=release()
    asset='github-mcp-server_Windows_x86_64.zip'
    spec=next(a for a in rel['assets'] if a['name']==asset)
    if rel['tag_name']!='v'+version or not re.fullmatch('sha256:[0-9a-f]{64}',spec.get('digest') or ''):
        raise ValueError('GitHub 发布版本已变化或缺少校验信息，请重新检查。')
    archive=stage/asset
    order=['release','api']
    if sources.get('github')=='api':order.reverse()
    if not sources.get('fallback',True):order=order[:1]
    for pos,mode in enumerate(order):
        try:
            if mode=='release' and shutil.which('gh'):
                try:
                    run(['gh','release','download','v'+version,'-R','github/github-mcp-server','-p',asset,'-O',str(archive)],stage,os.environ.copy())
                except (ValueError,OSError,subprocess.TimeoutExpired):archive.unlink(missing_ok=True)
            if not archive.exists():
                address=('https://api.github.com/repos/github/github-mcp-server/releases/assets/'+str(int(spec['id'])) if mode=='api'
                         else 'https://github.com/github/github-mcp-server/releases/download/v'+version+'/'+asset)
                req=urllib.request.Request(address,headers={'Accept':'application/octet-stream'})
                with urllib.request.urlopen(req,timeout=60) as r,archive.open('wb') as f:shutil.copyfileobj(r,f)
            break
        except OSError:
            archive.unlink(missing_ok=True)
            if pos==len(order)-1:raise
    with archive.open('rb') as f:
        if 'sha256:'+hashlib.file_digest(f,'sha256').hexdigest()!=spec['digest']:raise ValueError('GitHub 安装包校验失败。')
    exe=stage/'github-mcp-server.exe'
    with zipfile.ZipFile(archive) as z:
        member,=[x for x in z.namelist() if Path(x).name==exe.name]
        with z.open(member) as r,exe.open('wb') as f:shutil.copyfileobj(r,f)
    archive.unlink()
    return exe

def venv_install(stage,old,name,version,cache,entry):
    uv=shutil.which('uv.exe')
    if not uv:raise ValueError('此服务更新需要 uv。')
    env={k:v for k,v in os.environ.items() if not k.upper().startswith(('UV_','PIP_'))}
    python=old/'Scripts/python.exe'
    args=[uv,'venv','--no-config','--relocatable','--no-project','--python',str(python) if python.exists() else sys.executable,str(stage)]
    run(args,stage.parent,env)
    with_index('pypi',lambda index:run([uv,'pip','install','--no-config','--python',str(stage/'Scripts/python.exe'),'--only-binary',':all:','--cache-dir',str(cache/'uv'),'--link-mode','copy','--index-url',index,name+'=='+version],stage,env))
    return stage/'Scripts'/entry

def extended(path):
    # Relative Win32 paths still have a MAX_PATH limit even with long paths enabled.
    full=str(path.absolute())
    if os.name=='nt' and not full.startswith('\\\\'):
        return Path('\\\\?\\'+full)
    return Path(full)

def clean_tree(path):
    def retry(fn,filename,error):
        if isinstance(error,PermissionError) and os.stat(filename).st_file_attributes & stat.FILE_ATTRIBUTE_READONLY:
            os.chmod(filename,stat.S_IWRITE)
            fn(filename)
        else:raise error
    for attempt in range(5):
        try:
            shutil.rmtree(extended(path),onexc=retry)
            return
        except FileNotFoundError:
            if not path.exists():return
            raise
        except PermissionError:
            if attempt==4:raise
            time.sleep(.4)

def guarded_tree(root):
    root=extended(root)
    if root.is_symlink() or root.is_junction():raise ValueError('安装目录是链接，已取消操作。')
    if root.is_dir():
        def abort(e):raise e
        for base,dirs,files in os.walk(root,onerror=abort):
            for n in dirs+files:
                child=Path(base)/n
                if child.is_junction() or child.is_symlink():raise ValueError('目录内含链接，无法自动移除。')

def legacy_version(key,kind,name):
    if kind=='npm':return read(Path('mcp/node_modules')/name/'package.json')['version']
    if kind=='pypi':
        libs=Path('mcp')/key/'Lib/site-packages'
        return next(d.version for d in distributions(path=[str(libs)]) if key_for(kind,d.name)==key_for(kind,name))
    if kind=='github':
        exe=Path('mcp/github/github-mcp-server.exe').absolute()
        r=subprocess.run([str(exe),'--version'],capture_output=True,timeout=6,creationflags=subprocess.CREATE_NO_WINDOW)
        return re.search(r'Version:\s*v?([^\s]+)',(r.stdout+r.stderr).decode(errors='ignore'))[1]
    return '本地脚本'

def describe(key,meta,enabled):
    builtin=BUILTIN.get(key)
    if builtin:kind,name,title=builtin
    elif meta and meta.get('kind') in ('npm','pypi') and valid(meta['kind'],meta['name'],meta['version']) and key==key_for(meta['kind'],meta['name']):
        kind,name,title=meta['kind'],meta['name'],meta['name']
    else:kind,name,title='local',key,key
    owned=bool(meta.get('directory')) or (not builtin and kind!='local')
    try:version=meta.get('version') or legacy_version(key,kind,name)
    except Exception:version='未知'
    scope='卸载将移除登记和独立安装目录。'
    if not owned and (kind=='local' or kind=='npm'):
        scope='卸载仅移除登记，保留共用依赖或本地脚本。'
    if key in ('filesystem','git'):scope+=' 更新保留只读限制。'
    return dict(key=key,kind=kind,name=name,title=title,version=version,enabled=enabled,latest='',scope=scope,
        update=False,status='本地维护' if kind=='local' else '未检查')

def check_row(row,versions=None):
    if row['kind']=='local':return
    try:
        if versions is not None:
            if row['key'] not in versions:return
            version=versions[row['key']]
        else:version=latest_for(row['kind'],row['name'])
        if not valid('pypi','pkg',version):raise ValueError()
        row['latest']=version
        if row['version']=='未知':row['status']='版本未知';return
        row['update']=newer(row['version'],version)
        row['status']='可更新' if row['update'] else ('已最新' if version==row['version'] else '本地较新')
    except Exception:row['status']='检查失败'

def commit(changes,originals):
    if any(p.read_bytes()!=b for p,b in originals.items()):raise ValueError('配置已变化，请重新打开管理器。')
    written=[]
    try:
        for p,doc in changes.items():
            data=json.dumps(doc,ensure_ascii=False,indent=2).encode()
            if json.loads(originals[p])==doc:continue
            output(p,data);written.append(p)
    except Exception:
        for p in reversed(written):output(p,originals[p])
        raise

def manage(q):
    cfg=Path('config') if Path('config/mcp.json').exists() else Path('.')
    path=cfg/'mcp/available.json';active=cfg/'mcp.json';first=cfg/'mcp/first.json'
    originals={p:p.read_bytes() for p in (path,active)}
    docs={p:json.loads(v) for p,v in originals.items()}
    if any(not isinstance(d.get('mcpServers'),dict) for d in docs.values()):raise ValueError('MCP 配置格式错误。')
    catalog=docs[path]['mcpServers'];selected=docs[active]['mcpServers']
    metadata=docs[path].get('managerPackages',{})
    op=q['action']
    if op in ('inventory','updates'):
        rows=[describe(k,metadata.get(k,{}),k in selected) for k in dict.fromkeys([*catalog,*selected])]
        cache=cfg/'mcp-check.json'
        try:mode=json.loads((cfg/'mcp-policy.json').read_bytes())
        except (OSError,ValueError):mode='daily'
        manual=mode=='manual' and q.get('automatic')
        versions=None
        if op=='inventory' or q.get('automatic'):
            try:
                saved=json.loads(cache.read_bytes())
                stamp=saved['time']
                now=time.time()
                today=time.localtime(now)[:3]==time.localtime(stamp)[:3]
                fresh=mode=='manual' or (now-stamp<7*86400 if mode=='weekly' else today)
                if stamp<=now and fresh and isinstance(saved['versions'],dict):
                    versions=saved['versions']
            except (OSError,ValueError,KeyError,TypeError,OverflowError):pass
        note=''
        if versions is not None:
            # Always re-read installed versions and enabled flags. Cache no commands or credentials.
            for row in rows:check_row(row,versions)
            when=time.strftime('今日 %H:%M' if today else '%Y-%m-%d %H:%M',time.localtime(stamp))
            note=('手动检查 · ' if manual else '')+when+' 的检查结果，'
        elif manual:
            emit(rows=rows,unchecked=True,note='已启用手动检查。点击「检查更新」查询最新版本。')
            return
        elif op=='updates':
            with concurrent.futures.ThreadPoolExecutor(5) as pool:list(pool.map(check_row,rows))
            versions={r['key']:r['latest'] for r in rows if r['kind']!='local'}
            note='检查完成，'
            try:output(cache,json.dumps(dict(time=time.time(),versions=versions)).encode())
            except OSError:note='检查完成，未能保存记录，'
        emit(rows=rows,note=note);return
    key=q['key']
    if key not in catalog and key not in selected:raise ValueError('条目已变更，请刷新。')
    if any(hashlib.sha256(b.decode('utf-8-sig').encode()).hexdigest()!=q[n] for n,b in [('catalogHash',originals[path]),('activeHash',originals[active])]):
        raise ValueError('配置已被其他程序修改，请重新打开管理器。')
    meta=metadata.get(key,{})
    row=describe(key,meta,key in selected)
    kind,name=row['kind'],row['name']
    base=Path.cwd()
    shared=Path(q['folder'])
    public=Path('mcp') if (base/'mcp').resolve()==(shared/'mcp').resolve() else Path('data')
    container=public/('servers' if public.name=='mcp' else 'mcp-servers')
    old=None
    if kind!='local' and (meta.get('directory') or key not in BUILTIN):
        old=Path(meta.get('directory') or ('mcp/servers/'+key))
        if not meta.get('directory') and not old.exists():old=Path('data/mcp-servers')/key
        if old.parent not in (Path('mcp/servers'),Path('data/mcp-servers')) or not re.fullmatch(re.escape(key)+r'(?:-[a-f0-9]{12})?',old.name):
            raise ValueError('无法确认安装目录归属。')
        if old.parent.is_symlink() or old.parent.is_junction():raise ValueError('安装目录异常。')
    elif key in ('serena','markitdown','git','github'):old=Path('mcp')/key
    if old and (old.is_symlink() or old.is_junction()):raise ValueError('安装目录不能为链接。')
    if old and old.exists():
        guarded_tree(old)
        if old.parent==Path('mcp'):
            allowed={'github-mcp-server.exe','LICENSE','README.md'} if kind=='github' else {'Lib','Scripts','pyvenv.cfg','.gitignore','.lock','CACHEDIR.TAG','Include','share','etc'}
            if any(p.name not in allowed for p in old.iterdir()):raise ValueError('目录含其他文件，已取消自动移除。')
        for other,entry in {**catalog,**selected}.items():
            if other!=key and old.as_posix().lower()+'/' in json.dumps(entry).replace('\\\\','/').lower():raise ValueError('此目录仍被其他服务使用。')
    stage=None
    try:
        if op=='remove':
            catalog.pop(key,None);selected.pop(key,None);metadata.pop(key,None)
        elif op=='upgrade':
            version=q['version']
            if kind=='local' or not valid('pypi','pkg',version) or not newer(row['version'],version):raise ValueError('版本信息已变化，请重新检查。')
            if latest_for(kind,name)!=version:raise ValueError('最新版本已变化，请重新检查。')
            if container.is_symlink() or container.is_junction():raise ValueError('安装目录异常。')
            container.mkdir(exist_ok=True,parents=True)
            dest=container/(key+'-'+uuid.uuid4().hex[:12])
            dest.mkdir();stage=dest
            cache=shared/'mcp/cache'
            emit(progress='正在下载和验证 '+name+' '+version+'…')
            if key in ('filesystem','git'):
                originals[first]=first.read_bytes()
                docs[first]=json.loads(originals[first])
                targets=[docs[first]['mcpServers'][key]]
            else:targets=[d[key] for d in (catalog,selected) if key in d]
            if kind=='npm':
                command,_,entry=node_install(stage.absolute(),cache,name,version)
                exe=stage/entry
                for conf in targets:
                    conf['command']=command
                    conf['args'][0]=exe.as_posix()
            elif kind=='github':
                exe=github_install(stage.absolute(),version)
                for conf in targets:conf['command']=str(exe)
            elif key in BUILTIN:
                command={'git':'mcp-server-git.exe','serena':'serena.exe','markitdown':'markitdown-mcp.exe'}[key]
                exe=venv_install(stage.absolute(),old.absolute(),name,version,cache,command)
                if key=='markitdown':
                    if not exe.is_file():raise ValueError('未找到 MarkItDown MCP 入口。')
                    launcher=stage/'Scripts/markitdown_stdio.py'
                    launcher.write_text(MARKITDOWN_STDIO,encoding='utf8')
                    exe=stage.absolute()/'Scripts/python.exe'
                    for conf in targets:
                        conf.update(command=str(exe),args=['-I','-u',launcher.as_posix()])
                else:
                    for conf in targets:conf['command']=str(exe)
            else:
                command,args,entry=python_install(stage.absolute(),cache,name,version)
                exe=stage/entry
                for conf in targets:
                    conf['command']=command
                    conf['args']=args+[exe.as_posix()]+conf.get('args',[])[4:]
            if not exe.is_file():raise ValueError('新版本缺少可用入口。')
            docs[path].setdefault('managerPackages',{})[key]=dict(kind=kind,name=name,version=version,directory=dest.as_posix())
        else:raise ValueError('未知操作。')
        commit(docs,originals);stage=None
    finally:
        if stage:shutil.rmtree(stage,ignore_errors=True)
    notice=''
    if old and old.exists():
        try:clean_tree(old)
        except OSError as e:notice=str(e)[:70]+'旧安装目录仍被占用，部分文件保留在 '+str(old)
    emit(done=True,notice=notice,scope=('卸载将移除登记和独立安装目录。'+(' 更新保留只读限制。' if key in ('filesystem','git') else '')))

if __name__=='__main__':
    try:
        q=json.loads(sys.stdin.buffer.readline())
        sources=q.get('sources',{})
        if q['action']=='search':search(q)
        elif q['action']=='resolve':emit(item=resolve_package(q['item']))
        elif q['action']=='install':install(q)
        elif q['action'] in ('inventory','updates','upgrade','remove'):manage(q)
        else:raise ValueError('未知请求。')
    except subprocess.TimeoutExpired:emit(error='下载超过 5 分钟，请检查网络后重试。')
    except Exception as e:emit(error=str(e)[:260])


