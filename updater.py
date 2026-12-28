"""Only install digest-verified stable releases of this app, never deployment files."""
import hashlib, json, os, re, shutil, sys, tempfile, urllib.request, zipfile
from pathlib import Path

REPO = 'morty6688/LocalModelManager'
API = 'https://api.github.com/repos/' + REPO + '/releases/'
ASSET = 'LocalModelManager-win-x64.zip'
FILES = ('download.py', 'mcp_store.py', 'runtime.py', 'migrate.py', 'WebView2Loader.dll',
         'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll',
         'updater.py', 'LocalModelManager.exe')
HOME = Path(__file__).resolve().parent
LIMIT = 64 << 20

def version(value):
    if not re.fullmatch(r'v?\d+\.\d+\.\d+', value):
        raise ValueError('invalid release version')
    return tuple(map(int, value.lstrip('v').split('.')))

def fetch(url, prefs, binary=False):
    req = urllib.request.Request(url, headers={'User-Agent':'LocalModelManager',
        'Accept':'application/octet-stream' if binary else 'application/vnd.github+json'})
    for direct in ([True,False] if prefs.get('direct') else [False]):
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({})) if direct else urllib.request.build_opener()
        try:
            with opener.open(req, timeout=15) as response:
                if not response.url.startswith('https://'):
                    raise ValueError('HTTPS required')
                result = response.read(LIMIT+1)
                if len(result)>LIMIT:
                    raise ValueError('unexpected size')
                return result
        except OSError:
            if not direct:
                raise

def validate(data, digest):
    if hashlib.sha256(data).hexdigest()!=digest:
        raise ValueError('SHA-256 mismatch')

def inspect_release(q, home=HOME):
    prefs=q['prefs']
    meta=json.loads(fetch(API+'latest',prefs))
    tag=meta['tag_name']
    if meta['draft'] or meta['prerelease'] or not tag.startswith('v'):
        raise ValueError('not a stable release')
    result={'tag':tag,'newer':version(tag)>version(q['current'])}
    if not result['newer'] or not q['download']:
        return result
    asset=next(a for a in meta['assets'] if a['name']==ASSET)
    digest=asset.get('digest') or ''
    if not re.fullmatch('sha256:[0-9a-f]{64}',digest):
        raise ValueError('release SHA-256 missing')
    digest=digest[7:]
    routes=['https://github.com/'+REPO+'/releases/download/'+tag+'/'+ASSET,
            API+'assets/'+str(int(asset['id']))]
    if prefs.get('github')=='api':
        routes.reverse()
    if not prefs.get('fallback'):
        routes=routes[:1]
    for i,url in enumerate(routes):
        try:
            data=fetch(url,prefs,True)
            validate(data,digest)
            break
        except OSError:
            if i+1==len(routes):
                raise
    with tempfile.NamedTemporaryFile(dir=home,delete=False) as temp:
        temp.write(data)
    os.replace(temp.name,home/'.pending.zip')
    result['digest']=digest
    return result

def install(home,digest):
    package=home/'.pending.zip'
    data=package.read_bytes()
    validate(data,digest)
    import io
    with tempfile.TemporaryDirectory(dir=home) as td:
        stage=Path(td)
        with zipfile.ZipFile(io.BytesIO(data)) as archive:
            if sum(x.file_size for x in archive.infolist())>LIMIT:
                raise ValueError('unpacked size limit')
            for name in FILES:
                content=archive.read(name)
                if not content:
                    raise ValueError('empty file: '+name)
                (stage/name).write_bytes(content)
        backup=home/'.previous'
        if backup.is_symlink() or backup.is_junction():
            raise ValueError('unsafe backup folder')
        backup.mkdir(exist_ok=True)
        saved=[]
        for name in FILES:
            old=home/name
            if old.is_symlink() or (backup/name).is_symlink():
                raise ValueError('unsafe target')
            if old.exists():
                shutil.copy2(old,stage/(name+'.bak'))
                os.replace(stage/(name+'.bak'),backup/name)
                saved.append(name)
        changed=[]
        try:
            for name in FILES:
                os.replace(stage/name,home/name)
                changed.append(name)
        except Exception:
            for name in reversed(changed):
                if name in saved:
                    os.replace(backup/name,home/name)
                else:
                    (home/name).unlink()
            raise
    package.unlink()

def after_exit(pid,digest):
    import ctypes
    kernel=ctypes.WinDLL('kernel32',use_last_error=True)
    kernel.OpenProcess.restype=ctypes.c_void_p
    handle=kernel.OpenProcess(0x100000,0,pid)
    if handle:
        try:
            if kernel.WaitForSingleObject(ctypes.c_void_p(handle),60000)!=0:
                raise TimeoutError('manager still running')
        finally:
            kernel.CloseHandle(ctypes.c_void_p(handle))
    elif ctypes.get_last_error()!=87:
        raise ctypes.WinError(ctypes.get_last_error())
    install(HOME,digest)

if __name__=='__main__':
    if len(sys.argv)==4 and sys.argv[1]=='install':
        try:
            after_exit(int(sys.argv[2]),sys.argv[3])
            message='ok'
        except Exception as ex:
            message=str(ex)
        (HOME/'.update-result').write_text(message,encoding='utf-8')
    else:
        try:
            print(json.dumps(inspect_release(json.loads(sys.stdin.buffer.read().decode('utf-8-sig')))))
        except Exception as ex:
            print(json.dumps({'error':str(ex) or 'release asset unavailable'}))
