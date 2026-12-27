const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const url='http://127.0.0.1:18080';
(async()=>{
const live=process.argv.includes('--live');
const defs=live?(await (await fetch(url+'/tools')).json()).map(t=>t.definition):
 ['web_search','web_read','pypi-mcp-server-time-xxxx_get_current_time','git_git_status','github_list_issues','filesystem_search_files'].map(name=>({type:'function',function:{name}}));
let sent,report;
const window={chrome:{webview:{postMessage:x=>report=x.managerToolCounts}},fetch:async(path,init)=>{
 if(String(path).endsWith('/v1/chat/completions')){sent=JSON.parse(init.body);return;}
 if(live)return fetch(url+path,init);
 return {ok:true,json:async()=>path==='/apply-template'?{prompt:String(JSON.parse(init.body).tools.length)}:{tokens:Array(JSON.parse(init.body).content*1200+100)}};
}};
window.top=window;
vm.runInNewContext(fs.readFileSync(__dirname+'/ToolRouting.js','utf8').replace('__MODE__','auto').replace('__LIMIT__','4096'),{window,document:{baseURI:url+'/'},location:{origin:url},URL,Request});
async function run(text,tools=defs){
 const body={messages:[{role:'user',content:text}],tools,stream:true};
 await window.fetch('./v1/chat/completions',{method:'POST',body:JSON.stringify(body)});
 assert.deepEqual(sent.messages,body.messages);
 let names=(sent.tools||[]).map(x=>x.function.name);
 console.log(text,report,names.slice(0,5));return names;
}
assert.equal((await run('hello')).length,0);
assert.ok((await run('现在几点了')).some(n=>n.endsWith('get_current_time')));
assert.ok((await run('搜索一下最新新闻')).includes('web_search'));
assert.deepEqual(await run('查看 git 状态'),['git_git_status']);
assert.ok((await run('列出 GitHub issues')).includes('github_list_issues'));
assert.ok(report[2]<3300);
await run('github git web time memory');assert.ok(report[2]<3300);if(!live)assert.ok(report[3]>0);
assert.equal((await run('查看 git 状态',defs.filter(t=>!t.function.name.startsWith('git_')))).length,0);
window.setManagerToolMode('off');assert.equal((await run('现在几点')).length,0);
window.setManagerToolMode('all');assert.equal((await run('hello')).length,defs.length);
console.log('PASS');
})().catch(err=>{console.error(err);process.exitCode=1});
