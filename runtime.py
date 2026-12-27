"""Install matching official llama.cpp and CUDA redistributables, scoped to this deployment."""
from pathlib import Path
import urllib.parse
import hashlib,json,os,sys,shutil,re,zipfile,subprocess,urllib.request,threading,time,uuid,tempfile,concurrent.futures as cf
root=Path.cwd()
if (root/'engine').is_junction():root=(root/'engine').resolve(strict=True)
area=root/'runtime-data'
legacy_cache=area/'cache'
bin_dir=root/'bin'
stage=area/'ready'
backup=area/'previous'
repo='ggml-org/llama.cpp'
cancel=threading.Event()
silent=dict(creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
def report(text,percent=0):
    print(json.dumps(dict(kind='progress',text=text,percent=percent)),flush=True)
def check():
    if cancel.is_set():raise InterruptedError()
def listen():
    if sys.stdin.buffer.readline():cancel.set()
def digest(path):
    h=hashlib.sha256()
    with path.open('rb') as r:
        while block:=r.read(4*1024**2):check();h.update(block)
    return h.hexdigest()
def api(tag='',stable=False):
    if tag and not re.fullmatch('b[0-9]{3,9}',tag):raise ValueError('无效构建号')
    path='repos/'+repo+'/releases'+('/tags/'+tag if tag else '?per_page=12')
    if stable:path='repos/'+repo+'/releases/latest'
    if shutil.which('gh'):
        try:
            res=subprocess.run(['gh','api','--hostname','github.com',path],capture_output=True,timeout=24,**silent)
            if res.returncode==0:return json.loads(res.stdout)
        except (OSError,subprocess.TimeoutExpired,ValueError):pass
    req=urllib.request.Request('https://api.github.com/'+path,headers={'User-Agent':'LocalModelManager'})
    with urllib.request.urlopen(req,timeout=24) as r:return json.load(r)
def releases(rows):
    pairs=[]
    for row in rows:
        tag=row.get('tag_name','')
        if not re.fullmatch('b[0-9]{3,9}',tag) or row.get('draft'):continue
        files={a['name']:a for a in row['assets'] if re.fullmatch('sha256:[0-9a-f]{64}',a.get('digest') or '') and 0<a.get('size',0)<2**31}
        for filename,engine in files.items():
            m=re.fullmatch('llama-'+tag+r'-bin-win-cuda-(\d+\.\d+)-x64\.zip',filename)
            if not m:continue
            cuda=m[1]
            runtime=files.get('cudart-llama-bin-win-cuda-'+cuda+'-x64.zip')
            if not runtime:continue
            pair=[dict(id=f.get('id'),name=f['name'],size=f['size'],sha=f['digest'][7:]) for f in (engine,runtime)]
            pairs.append(dict(tag=tag,cuda=cuda,packages=pair,size=sum(f['size'] for f in pair)))
    return sorted(pairs,key=lambda r:(int(r['tag'][1:]),tuple(map(int,r['cuda'].split('.')))),reverse=True)
def asset_url(asset_id):
    # Resolve once per archive so parallel ranges do not consume the GitHub API quota.
    api_url='https://api.github.com/repos/'+repo+'/releases/assets/'+str(int(asset_id))
    req=urllib.request.Request(api_url,headers={'Accept':'application/octet-stream','Range':'bytes=0-0'})
    with urllib.request.urlopen(req,timeout=20) as res:
        dest=urllib.parse.urlsplit(res.url)
        if dest.scheme!='https' or not (dest.hostname or '').endswith('.githubusercontent.com'):
            raise OSError('未获取 GitHub 官方下载链接。')
        return res.url

def fetch(tag,a,base,total,cache,previous,sources):
    sha,size=a['sha'],a['size']
    target=cache/(sha+'.zip')
    check()
    for directory in dict.fromkeys([cache,*previous,legacy_cache]):
        p=directory/target.name
        try:
            if not p.is_symlink() and p.is_file() and p.stat().st_size==size and digest(p)==sha:
                report('复用已校验的 '+a['name'],int(85*(base+size)/total));return p
        except OSError:
            if directory==cache:raise
    if shutil.disk_usage(cache).free<2*size+64*1024**2:
        raise ValueError('共享下载目录空间不足，无法下载和合并安装包。')
    for p in cache.glob(sha+'.*'):
        if p.is_symlink() or p.is_junction() or not p.is_file() or p.stat().st_nlink!=1:
            raise ValueError('安装包缓存中含不安全的链接或目录。')
    addr='https://github.com/'+repo+'/releases/download/'+tag+'/'+a['name']
    urls=[addr]
    if isinstance(a.get('id'),int):
        urls.append('api')
        if sources.get('github')=='api':urls.reverse()
        if not sources.get('fallback',True):urls=urls[:1]
    resolved={}
    resolve_lock=threading.Lock()
    def address_for(mode):
        if mode!='api':return mode
        with resolve_lock:
            if 'api' not in resolved:
                try:resolved['api']=asset_url(a['id'])
                except OSError:
                    if len(urls)==1:raise
                    resolved['api']=addr
            return resolved['api']
    step=4*1024**2
    pieces=[cache/(sha+'.'+str(n)+'.part') for n in range(0,size,step)]
    started=time.monotonic()
    stopped=threading.Event()
    def one(i):
        path=pieces[i];start=i*step;end=min(size,start+step)
        for n in range(5):
            check()
            if stopped.is_set():return
            pos=path.stat().st_size if path.exists() else 0
            if pos==end-start:return
            if pos>end-start:raise ValueError('分段长度异常')
            tmp=path.with_suffix('.tmp')
            address=address_for(urls[min(n,len(urls)-1)])
            args=['curl.exe','-q','--proto','=https','--proto-redir','=https','-fsSL','--connect-timeout','12','--max-time','110','--max-filesize',str(end-start-pos),'-r',f'{start+pos}-{end-1}','-o',str(tmp),'-w','%{http_code}','-H','Accept: application/octet-stream',address]
            with subprocess.Popen(args,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,**silent) as proc:
                while proc.poll() is None:
                    if cancel.wait(.2) or stopped.is_set():proc.terminate();proc.wait();check();return
                code=proc.stdout.read()
            if code==b'206' and tmp.exists() and tmp.stat().st_size<=end-start-pos:
                with path.open('ab') as out,tmp.open('rb') as inp:shutil.copyfileobj(inp,out)
                tmp.unlink()
                if path.stat().st_size==end-start:return
            cancel.wait(n+1)
        raise OSError('GitHub 下载中断，已保留分段。请检查网络后重试。')
    with cf.ThreadPoolExecutor(6) as pool:
        jobs=[pool.submit(one,i) for i in range(len(pieces))]
        try:
            while jobs:
                check()
                done,jobs=cf.wait(jobs,timeout=.6,return_when=cf.FIRST_COMPLETED)
                for job in done:job.result()
                amount=sum(p.stat().st_size for p in pieces if p.exists())
                report('%s  ·  %.1f / %.1f MiB'%('推理引擎' if base==0 else 'CUDA 运行库',amount/1048576,size/1048576),int(85*(base+amount)/total))
        finally:stopped.set()
    temp=target.with_suffix('.joining')
    with temp.open('wb') as out:
        for p in pieces:
            check()
            with p.open('rb') as inp:shutil.copyfileobj(inp,out)
    ok=temp.stat().st_size==size and digest(temp)==sha
    for p in pieces:p.unlink()
    if not ok:
        temp.unlink();raise ValueError('安装包 SHA-256 校验失败，未安装。请重试。')
    temp.replace(target);return target
def run(folder,flag):
    cmd=[str(folder/'llama-server.exe'),flag]
    r=subprocess.run(cmd,cwd=folder,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,timeout=35,**silent)
    if r.returncode:raise ValueError('引擎启动失败，返回码 '+str(r.returncode))
    return r.stdout.decode('utf-8','replace')
def info(folder,test=False):
    manifest=folder/'runtime.json'
    current=json.loads(manifest.read_text('utf8')) if manifest.is_file() else {}
    tag='未安装';cuda=current.get('cuda','未安装')
    if not manifest.exists():
        for f in folder.glob('cudart64_*.dll'):
            # CUDA Windows file version ends in e.g. 13050.
            import ctypes as ct
            ver=ct.windll.version;data=ct.create_string_buffer(ver.GetFileVersionInfoSizeW(str(f),None))
            ptr=ct.c_void_p();length=ct.c_uint()
            if ver.GetFileVersionInfoW(str(f),0,len(data),data) and ver.VerQueryValueW(data,'\\',ct.byref(ptr),ct.byref(length)):
                number=ct.cast(ptr,ct.POINTER(ct.c_uint32))[3]&65535
                cuda=str(number//1000)+'.'+str(number%1000//10)
            else:cuda=f.stem.split('_')[-1]+'.x'
    if (folder/'llama-server.exe').is_file():
        try:
            text=run(folder,'--version')
            m=re.search(r'build\s+(\d+)',text,re.I) or re.search(r'version:\s*(\d+)\s+\(',text)
            tag='b'+m[1] if m else '未知构建'
        except Exception:
            if test:raise
            tag='需修复'
    if not all(any(folder.glob(p)) for p in ('cudart64_*.dll','cublas64_*.dll','cublasLt64_*.dll')):cuda='未安装或不完整'
    if test:
        if tag in ('未安装','需修复') or not re.search(r'CUDA\d+:',run(folder,'--list-devices')):raise ValueError('引擎没有识别到 CUDA 显卡，请检查驱动。')
        if current and tag!=current['tag']:raise ValueError('引擎版本校验失败。')
    return dict(tag=tag,cuda=cuda)
def prepare(pair,folder,history,sources):
    cache=folder/'runtime'
    if not folder.is_absolute() or any(p.is_symlink() or p.is_junction() for p in (folder,cache)):
        raise ValueError('共享下载目录不可用，请选择实际文件夹。')
    previous=[Path(p)/'runtime' for p in history if Path(p).is_absolute()]
    area.mkdir(exist_ok=True)
    cache.mkdir(parents=True,exist_ok=True)
    if shutil.disk_usage(area).free<4*1024**3:raise ValueError('请在管理器部署盘保留至少 4 GiB 可用空间。')
    packages=[];base=0
    for a in pair['packages']:
        report('核对 '+a['name'],int(85*base/pair['size']))
        kind='cuda' if a['name'].startswith('cudart-') else 'llama.cpp'
        sub=cache/kind
        if sub.is_symlink() or sub.is_junction():raise ValueError('不支持链接缓存目录。')
        sub.mkdir(exist_ok=True)
        older=[cache,*previous,*(p/kind for p in previous)]
        packages.append(fetch(pair['tag'],a,base,pair['size'],sub,older,sources));base+=a['size']
    report('展开已校验的安装包…',87)
    with tempfile.TemporaryDirectory(dir=area) as td:
        folder=Path(td)/'bin';folder.mkdir()
        for archive in packages:
            with zipfile.ZipFile(archive) as z:
                for item in z.infolist():
                    check()
                    name=Path(item.filename).name
                    if item.is_dir() or not re.fullmatch(r'(?i)(?:[a-z0-9_.+-]+\.dll|llama-server\.exe|license[a-z0-9_.-]*)',name):continue
                    with z.open(item) as src,(folder/name).open('xb') as dst:shutil.copyfileobj(src,dst)
        (folder/'runtime.json').write_text(json.dumps(pair),encoding='utf8')
        report('检测引擎构建号和 CUDA 设备…',96)
        info(folder,True);check()
        if stage.exists():stage.rename(Path(td)/'old')
        folder.rename(stage)
    return pair
def swap(restore):
    candidate=backup if restore else stage
    if not candidate.is_dir():raise ValueError('没有可用的待安装版本或备份。')
    for p in (candidate,bin_dir,area,backup):
        if p.is_junction() or p.is_symlink():raise ValueError('不支持链接目录。')
    chosen=info(candidate,True)
    old=area/('switch-'+uuid.uuid4().hex)
    if bin_dir.exists():bin_dir.rename(old)
    try:
        candidate.rename(bin_dir)
        if old.exists():
            if backup.exists():backup.rename(area/('saved-'+uuid.uuid4().hex))
            old.rename(backup)
    except BaseException:
        if bin_dir.exists():bin_dir.rename(candidate)
        if old.exists():old.rename(bin_dir)
        raise
    return chosen
def check_versions(q):
    mode=q.get('mode','weekly')
    folder=Path('config') if Path('config/mcp.json').is_file() else Path('.')
    stable=mode=='stable'
    weekly=mode=='weekly'
    cache=folder/('runtime-stable-check.json' if stable else 'runtime-check.json')
    def remember(data):
        tmp=cache.with_suffix('.'+uuid.uuid4().hex+'.tmp')
        try:
            tmp.write_text(json.dumps(data),encoding='utf8')
            tmp.replace(cache)
        finally:
            try:tmp.unlink(missing_ok=True)
            except OSError:pass
    if q.get('automatic'):
        try:
            saved=json.loads(cache.read_bytes())
            stamp=saved['time']
            now=time.time()
            fresh=now-stamp<7*86400 if weekly else time.localtime(now)[:3]==time.localtime(stamp)[:3]
            if stamp<=now and fresh:
                if saved.get('failed') and not weekly:raise RuntimeError('今日自动检查未成功，请点击「检查更新」重试。')
                choices=releases(saved['rows'])
                if choices or (not weekly and saved.get('empty')):
                    title='每周更新' if weekly else '今日检查'
                    channel='仅正式版' if stable else '含预发布'
                    return dict(choices=choices,note=time.strftime(title+' · %m-%d %H:%M（'+channel+'）。',time.localtime(stamp)))
        except (OSError,ValueError,TypeError,KeyError,AttributeError,OverflowError):pass
    try:
        if stable:
            row=api(stable=True)
            rows=[row] if row.get('prerelease') is False else []
        else:rows=api()
        choices=releases(rows)
    except Exception:
        if not weekly and q.get('automatic'):
            try:remember(dict(time=time.time(),failed=True))
            except OSError:pass
        raise
    note='仅显示最新正式版。' if stable else '已检查最新构建（含预发布）。'
    if choices or not weekly:
        try:
            compact=[dict(tag_name=r['tag_name'],assets=[{k:a.get(k) for k in ('name','digest','size','id')}
                     for a in r['assets'] if 'win-cuda-' in a['name']]) for r in rows if not r.get('draft')]
            remember(dict(time=time.time(),rows=compact,empty=not choices))
        except OSError:note='已检查，未能保存检查记录。'
    return dict(choices=choices,note=note)
def work(q):
    op=q['action']
    if op=='inspect':return dict(current=info(bin_dir),previous=info(backup) if backup.exists() else None)
    if op=='check':return check_versions(q)
    if op=='prepare':
        report('核对 GitHub 官方发布清单…')
        pairs=releases([api(q['tag'])])
        pair=next((p for p in pairs if p['tag']==q['tag'] and p['cuda']==q['cuda']),None)
        if not pair:raise ValueError('没有找到匹配的安装包，请刷新版本。')
        if [p['sha'] for p in pair['packages']]!=q['hashes']:raise ValueError('发布文件已更改，请重新检查。')
        return prepare(pair,Path(q.get('folder') or root/'models'),q.get('history',[]),q.get('sources',{}))
    if op in ('activate','restore'):return swap(op=='restore')
    raise ValueError('未知操作')
if __name__=='__main__':
    try:
        req=json.loads(sys.stdin.buffer.readline())
        threading.Thread(target=listen,daemon=True).start()
        result=work(req);print(json.dumps(dict(kind='complete',result=result)),flush=True)
    except InterruptedError:print(json.dumps(dict(kind='error',text='已取消，保留已下载的分段。')),flush=True)
    except Exception as e:print(json.dumps(dict(kind='error',text=str(e)[:400])),flush=True)
    os._exit(0)
