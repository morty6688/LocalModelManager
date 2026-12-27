"""Public GGUF catalog and resumable download worker. JSON lines over stdio."""
import os,sys,time,hashlib,shutil,json,http.client,socket,urllib.parse as url
import re,threading,ipaddress,ssl
from pathlib import Path

paused=threading.Event()
def emit(kind,**info):
    print(json.dumps(dict(kind=kind,**info)),flush=True)
def listen():
    if sys.stdin.buffer.readline() is not None:paused.set()
def check():
    if paused.is_set():raise InterruptedError()
def clean_repo(s):
    s=s.strip().strip('/')
    if s.startswith('https://'):
        p=url.urlsplit(s)
        if p.hostname not in ('modelscope.cn','www.modelscope.cn','huggingface.co'):raise ValueError('请粘贴魔搭或 Hugging Face 仓库链接。')
        parts=p.path.strip('/').split('/')
        if p.hostname!='huggingface.co' and parts[:1]==['models']:parts=parts[1:]
        s='/'.join(parts[:2])
    if not re.fullmatch(r'[\w-][\w.-]{0,95}/[\w-][\w.-]{0,130}',s,re.ASCII):raise ValueError('请输入 作者/仓库名 或公开模型链接。')
    return s

class Network:
    def __init__(self,request):
        self.ip=request.get('ip')
        self.index=request.get('index')
        self.dns={'dns.alidns.com':['223.5.5.5']}
    def get(self,address,offset=None,depth=0,body=None):
        check()
        p=url.urlsplit(address)
        if depth>6 or p.scheme!='https' or p.port not in (None,443) or p.username or not (p.hostname in ('dns.alidns.com','modelscope.cn','huggingface.co') or p.hostname.endswith(('.modelscope.cn','.hf.co','.huggingface.co','.xethub.hf.co'))):
            raise ValueError('下载地址或跳转域名不受支持。')
        c=http.client.HTTPSConnection(p.hostname,timeout=22)
        if self.ip and (p.hostname=='dns.alidns.com' or p.hostname=='modelscope.cn' or p.hostname.endswith('.modelscope.cn')):
            if p.hostname not in self.dns:
                with self.get('https://dns.alidns.com/resolve?type=A&name='+p.hostname) as r:
                    addresses=[x['data'] for x in json.load(r).get('Answer',[]) if x['type']==1 and ipaddress.ip_address(x['data']).is_global]
                    if not addresses:raise OSError('无法解析直连域名，请改用默认网络。')
                    self.dns[p.hostname]=addresses
            def connect(*args):
                ips=self.dns[p.hostname]
                ips.append(ips.pop(0))
                s=socket.socket(socket.AF_INET,socket.SOCK_STREAM)
                try:
                    s.settimeout(16)
                    s.setsockopt(socket.IPPROTO_IP,31,self.index.to_bytes(4,'big'))
                    s.bind((self.ip,0));s.connect((ips[0],443))
                    return s
                except Exception:s.close();raise
            c._create_connection=connect
        headers={'User-Agent':'LocalModelManager/1.0','Accept-Encoding':'identity'}
        if offset is not None:headers['Range']='bytes=%d-'%offset
        if body is not None:headers['Content-Type']='application/json'
        c.request('PUT' if body is not None else 'GET',p.path+('?'+p.query if p.query else ''),body=body,headers=headers)
        r=c.getresponse()
        if r.status in (301,302,303,307,308):
            dest=url.urljoin(address,r.getheader('Location',''));r.close()
            return self.get(dest,offset,depth+1,body if r.status in (307,308) else None)
        if r.status not in (200,206):
            r.close()
            raise OSError('HTTP %s · %s'%(r.status,'找不到公开仓库或文件，可切换来源' if r.status==404 else '请检查网络或访问权限'))
        return r
    def data(self,address):
        with self.get(address) as r:return json.loads(r.read(32*1024*1024))
def search(net,text,src):
    if src=='ms':
        body=json.dumps(dict(PageNumber=1,PageSize=50,Name=text.strip()[:120],SortBy="Default",Target="Model")).encode()
        with net.get('https://modelscope.cn/api/v1/models',body=body) as resp:
            models=json.loads(resp.read(12*1024*1024))['Data']['Models']
        return [x['Path']+'/'+x['Name'] for x in models if 'gguf' in x['Name'].lower() and not x.get('Private')]

    data=net.data('https://huggingface.co/api/models?filter=gguf&limit=25&sort=downloads&direction=-1&search='+url.quote(text.strip()[:120]))
    return [m['id'] for m in data if not m.get('private') and not m.get('gated')]
def valid(path):
    return len(path)<400 and all(re.fullmatch(r'[\w-][\w. +()-]*',t) and not t.endswith((' ','.')) and not os.path.isreserved(t) for t in path.split('/'))
split=re.compile(r'-(\d{5})-of-(\d{5})\.gguf$',re.I)
def catalog(net,repo,src,lora=False):
    ms=src=='ms'
    if ms:
        data=net.data('https://modelscope.cn/api/v1/models/'+repo+'/repo/files?Revision=master&Recursive=true')['Data']['Files']
        rows=[(f['Path'],f.get('Size'),f.get('Sha256')) for f in data]
    else:
        data=net.data('https://huggingface.co/api/models/'+repo+'?blobs=true')['siblings']
        rows=[(f['rfilename'],f.get('size'),(f.get('lfs') or {}).get('sha256')) for f in data]
    groups={}
    for path,size,sha in rows:
        if not path.lower().endswith('.gguf') or not valid(path) or not size or not re.fullmatch('[a-fA-F0-9]{64}',sha or ''):continue
        if re.search(r'(^|[/_. -])(mmproj|mtp|projector)([_. /-]|$)',path,re.I):continue
        is_adapter=bool(re.search(r'(^|[/_. -])(lora|adapters?)([_. /-]|$)',path,re.I))
        if lora!=is_adapter:continue
        key=split.sub('.gguf',path)
        groups.setdefault(key,[]).append(dict(path=path,size=size,sha=sha.lower()))
    result=[]
    for key,files in groups.items():
        files.sort(key=lambda x:x['path'])
        m=split.search(files[0]['path'])
        if m:
            if int(m[2])!=len(files) or any(f['path']!=key[:-5]+'-%05d-of-%05d.gguf'%(i,len(files)) for i,f in enumerate(files,1)):continue
        elif len(files)!=1:continue
        result.append(dict(name=key,files=files,lora=lora,size=sum(f['size'] for f in files)))
    return sorted(result,key=lambda g:g['size'])
def safe(root,path):
    if not valid(path):raise ValueError('文件名不受支持。')
    p=root/path
    if not p.resolve().is_relative_to(root.resolve()):raise ValueError('目标超出模型目录。')
    for part in (p,*p.parents):
        if part==root:break
        if part.is_symlink() or part.is_junction():raise ValueError('目标包含链接。')
    return p
def locations(root,repo,group):
    adapter=group.get('lora')
    prefix='lora/' if adapter else 'models/'
    names=[f['path'] for f in group['files']]
    flat=[Path(name).name for name in names]
    def paths(base,items):return [safe(root,base+name) for name in items]
    def present(files):
        return any(p.is_file() or p.with_name(p.name+'.'+f['sha']+'.part').is_file()
                   for p,f in zip(files,group['files']))
    result=paths(prefix+repo+'/',names)
    if adapter and group['files'][0]['sha']=='35a5ae686ce240d640224303de36ca54d1343358c65aa39574553d4e518a1c7c':
        result=paths(prefix,flat)
    if not present(result):
        for candidate in (paths(prefix,flat),paths(('adapters/' if adapter else 'hub/')+repo+'/',names),paths('',flat)):
            if present(candidate):
                result=candidate
                break
    return [(p,p.with_name(p.name+'.'+f['sha']+'.part')) for p,f in zip(result,group['files'])]
def size(p):return p.stat().st_size if p.is_file() else 0
def hash_ok(p,f):
    h=hashlib.sha256()
    with p.open('rb') as data:
        if data.read(4)!=b'GGUF':return False
        data.seek(0)
        while block:=data.read(4*1024**2):check();h.update(block)
    return h.hexdigest()==f['sha']
def download(net,root,repo,src,g):
    paths=locations(root,repo,g)
    total=g['size'];done=0
    counts=[size(p) if p.exists() else size(t) for p,t in paths]
    if shutil.disk_usage(root).free<total-sum(counts)+128*1024**2:raise ValueError('磁盘剩余空间不足。')
    for i,(f,(p,t)) in enumerate(zip(g['files'],paths)):
        check()
        p.parent.mkdir(parents=True,exist_ok=True)
        if t.is_symlink() or t.is_junction() or (t.exists() and t.stat().st_nlink>1):raise ValueError('临时文件路径不安全。')
        label='%d/%d'%(i+1,len(paths))
        if p.exists():
            emit('progress',text='核对已有文件 '+label,done=sum(counts),total=total)
            if size(p)!=f['size'] or not hash_ok(p,f):raise ValueError('同名文件校验不一致，已保留原文件。')
            continue
        address=('https://modelscope.cn/models/'+repo+'/resolve/master/' if src=='ms' else 'https://huggingface.co/'+repo+'/resolve/main/')+url.quote(f['path'])
        for attempt in range(4):
            check()
            start=size(t)
            if start==f['size']:break
            if start>f['size']:raise ValueError('临时文件过大，请检查模型目录。')
            emit('progress',text=('正在续传 ' if start else '正在连接 ')+label,done=sum(counts),total=total)
            try:
                with net.get(address,start) as r:
                    if r.status==206:
                        cr=re.fullmatch(r'bytes (\d+)-(\d+)/(\d+)',r.getheader('Content-Range',''))
                        if not cr or int(cr[1])!=start or int(cr[3])!=f['size']:raise ValueError('服务器分段与文件不符。')
                    elif start:raise ValueError('服务器不支持续传，已保留进度，请切换来源。')
                    now=last=time.monotonic()
                    with t.open('ab') as out:
                        while True:
                            check()
                            block=r.read(256*1024)
                            if not block:break
                            if counts[i]+len(block)>f['size']:raise ValueError('文件长度不符。')
                            out.write(block);counts[i]+=len(block)
                            current=time.monotonic()
                            if current-last>0.28:
                                emit('progress',text='下载分片 '+label+'   ·   %.1f MiB/s'%((counts[i]-start)/(current-now)/1048576),done=sum(counts),total=total)
                                last=current
                if size(t)==f['size']:break
                raise OSError('连接中断')
            except InterruptedError:raise
            except (http.client.HTTPException,OSError) as e:
                if attempt==3 or 'HTTP 40' in str(e):raise
                paused.wait(1+attempt)
        emit('progress',text='校验 SHA-256   '+label,done=sum(counts),total=total)
        if not hash_ok(t,f):
            t.rename(t.with_name(t.name+'.bad-'+str(time.time_ns())))
            raise ValueError('校验失败，问题分片已隔离。请重新下载。')
    check()
    if g.get('lora'):
        p,t=paths[0]
        with (p if p.exists() else t).open('rb') as inp:
            head=inp.read(1048576)
            if b'adapter.type\x08\x00\x00\x00\x04\x00\x00\x00\x00\x00\x00\x00lora' not in head:
                raise ValueError('文件缺少 GGUF LoRA 适配器标记，未加入列表。')
    for p,t in reversed(paths):
        if t.exists() and not p.exists():t.rename(p)
    emit('complete',path=str(paths[0][0]),total=total)
def lookup(q,operation):
    src=q['src']
    order=[src]
    if q.get('fallback'):order.append('hf' if src=='ms' else 'ms')
    errors=[]
    for source in order:
        check()
        try:
            items=operation(source)
            if items:return source,items
            errors.append(source+' 无匹配文件')
        except InterruptedError:raise
        except (OSError,ValueError,KeyError,TypeError,http.client.HTTPException) as exc:
            errors.append(source+' '+str(exc)[:85])
    raise ValueError('；'.join(errors))

def main(q):
    net=Network(q)
    if q['action']=='search':
        src,items=lookup(q,lambda source:search(net,q['repo'],source))
        return emit('repos',items=items,src=src)
    repo=clean_repo(q['repo']);src=q['src']
    root=Path(q.get('folder') or Path.cwd()/'models')
    if not root.is_absolute() or root.is_symlink() or root.is_junction():
        raise ValueError('下载目录不可用，请重新选择。')
    root.mkdir(parents=True,exist_ok=True)
    if q['action']=='list':
        src,groups=lookup(q,lambda source:catalog(net,repo,source,q.get('lora',False)))
        items=[]
        for g in groups:
            loc=locations(root,repo,g)
            state='本地已有' if all(p.exists() for p,t in loc) else '可续传' if any(t.exists() or p.exists() for p,t in loc) else '可下载'
            items.append(dict(name=g['name'],size=g['size'],parts=len(loc),state=state,version=hashlib.sha256(json.dumps(g['files'],sort_keys=True).encode()).hexdigest()))
        emit('list',items=items,repo=repo,src=src,free=shutil.disk_usage(root).free)
    else:
        def matching(source):
            return [g for g in catalog(net,repo,source,q.get('lora',False)) if g['name']==q['name'] and g['size']==q['size']
                    and hashlib.sha256(json.dumps(g['files'],sort_keys=True).encode()).hexdigest()==q['version']]
        src,groups=lookup(q,matching)
        emit('source',src=src)
        try:download(net,root,repo,src,groups[0])
        except InterruptedError:raise
        except (OSError,http.client.HTTPException):
            if not q.get('fallback') or src!=q['src']:raise
            check()
            alt='hf' if src=='ms' else 'ms'
            same=matching(alt)
            if not same:raise ValueError('备用源的分片或 SHA-256 不一致，已保留原下载进度。')
            emit('source',src=alt)
            download(net,root,repo,alt,same[0])
if __name__=='__main__':
    try:
        q=json.loads(sys.stdin.buffer.readline())
        threading.Thread(target=listen,daemon=True).start()
        main(q)
    except InterruptedError:emit('paused')
    except Exception as error:emit('error',text=str(error)[:240])
    sys.stdout.flush()
    os._exit(0)
