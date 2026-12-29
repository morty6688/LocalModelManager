// This hook only narrows the definitions already allowed by Llama Chat.
// No model output or tool result is used as an instruction to enable tools.
(() => {
 'use strict';
 if (window !== window.top || location.origin !== 'http://127.0.0.1:18080') return;
 const send = window.fetch.bind(window);
 let mode = '__MODE__', limit = __LIMIT__;
 window.setManagerToolMode = value => { if (['auto','all','off'].includes(value)) mode = value; };
 const rules = [
  ['web', /联网|搜索引擎|搜索一下|搜一下|网上|查一下新闻|网页搜索|网上搜|新闻|最新消息|上网|网搜|search (the )?web|web search|look up online/i],
  ['fetch', /https?:\/\/|抓取|读取网页|网页正文|打开链接|读取链接|\bfetch\b/i],
  ['time', /几点|时间|日期|星期|周几|时区|几号|几月|今天是|\b(time|date|timezone|clock)\b/i],
  ['git', /\bgit\b|工作区|提交记录|本地分支|暂存区|代码差异|\bdiff\b/i],
  ['github', /\b(github|pull request|issue[s]?|pr|gh)\b|拉取请求|远程仓库|开源仓库/i],
  ['filesystem', /文件夹|目录|本地文件|读.{0,4}文件|列出文件|文件路径|[a-z]:[\\/]|\/[\w.-]+\/|\b(file|files|directory|folder)\b/i],
  ['context7', /库文档|官方文档|技术文档|开发文档|框架用法|api 文档|查文档|\b(docs|documentation|context7)\b/i],
  ['markitdown', /转.{0,6}markdown|文档转|解析文档|\b(pdf|docx?|pptx?|xlsx?)\b/i],
  ['memory', /记住|长期记忆|记忆库|回忆|知识图谱|记得我|\b(remember|recall|memory)\b/i],
  ['playwright', /浏览器|点击|网页测试|网页截图|填表|页面截图|\b(playwright|browser|screenshot)\b/i],
  ['serena', /代码库|代码符号|重构项目|\bserena\b/i],
  ['thinking', /分步推理|逐步思考|深度规划|sequential.?thinking/i]
 ];
 const actions = [
  [/搜索|查找|搜一下|search|find/i,/search|find/],
  [/列出|列表|list/i,/list/], [/状态|status/i,/status/],
  [/日志|历史|提交记录|\blog\b/i,/log|list_commits/],
  [/比较|差异|diff/i,/diff/], [/分支|branch/i,/branch/],
  [/时间|几点|星期|日期|时区|time|date/i,/get_current_time|datetime/],
  [/时区|换算|convert/i,/convert_time/],
  [/截图|screenshot/i,/screenshot/], [/点击|click/i,/click/],
  [/打开|浏览器|navigate/i,/navigate$|snapshot/],
  [/读取|查看|read/i,/read|get_file/], [/记住|remember/i,/create_entities|add_observations/],
  [/记忆|回忆|recall/i,/search_nodes|read_graph/],
  [/issue|问题单/i,/issue/], [/拉取请求|pull request|\bpr\b/i,/pull_request/],
  [/发布|版本|release/i,/release/], [/仓库|repo/i,/repositor/]
 ];
 function rank(messages,tools) {
  const users=messages.filter(m=>m.role==='user');
  const content=m=>typeof m?.content==='string'?m.content:
    Array.isArray(m?.content)?m.content.map(c=>c.type==='text'?c.text:'').join(' '):'';
  let text=content(users.at(-1)).toLowerCase().slice(-12000);
  if (/^(继续|接着|再来|还有呢|下一步|continue|go on)\s*[。.!！?？]*$/i.test(text)) text+=' '+content(users.at(-2)).toLowerCase();
  if (/^(不用工具|不要调用工具|不使用工具|\/notools\b)/.test(text)) return [];
  const groups=rules.filter(([,r])=>r.test(text)).map(([g])=>g);
  const active=actions.filter(([r])=>r.test(text)).map(([,r])=>r);
  const words=new Set(text.match(/[a-z][\w-]{2,}/g)||[]);
  const url=/https?:\/\//.test(text);
  const ranked=tools.map(tool=>{
   const name=(tool.function?.name||'').toLowerCase();
   if(!name)return {tool,score:0};
   const key=name.replace(/^(npm-|pypi-)(mcp-server-)?/,'').split(/[_-]/)[0];
   const explicit=words.has(name)||words.has(key)||text.includes('@'+key);
   let score=words.has(name)?100:explicit?24:groups.includes(key)?10:0;
   if(key==='get'&&name==='get_datetime'&&groups.includes('time'))score=5;
   if(key==='fetch'&&url)score+=6;
   if(key==='web'&&url&&name==='web_read')score+=5;
   if(key==='filesystem'&&url&&!explicit&&!/本地|文件夹|目录/.test(text))score=0;
   if(key==='context7'&&score)score+=5;
   let specific=words.has(name);
   if(score) {
    for(const re of active)if(re.test(name)){score+=4;specific=true;}
    for(const word of name.split(/[_-]/))if(word.length>2&&words.has(word))score+=2;
    if(/unsafe|delete|remove/.test(name)&&!words.has(name)&&!/删除|移除|delete|remove/.test(text))score=0;
   }
   if(key==='web'&&/搜索|搜一下|新闻|search/i.test(text)&&name==='web_search')specific=true;
   if(key==='time'&&/几点|今天|星期|日期|现在/.test(text)&&!(/时区|换算|多久/.test(text)))specific=name.endsWith('get_current_time');
   if(key==='github'&&/issue|问题单/i.test(text))specific=name.includes('issue');
   if(key==='github'&&/pull request|拉取请求|\bpr\b/i.test(text))specific=name.includes('pull_request');
   if(key==='git'&&/状态|status/i.test(text))specific=name.endsWith('_status');
   return {tool,score,key,specific};
  }).filter(x=>x.score>0);
  const precise=new Set(ranked.filter(x=>x.specific).map(x=>x.key));
  return ranked.filter(x=>x.specific||!precise.has(x.key)||['context7','playwright','serena'].includes(x.key)).sort((a,b)=>b.score-a.score).slice(0,10).map(x=>x.tool);
 }
 async function count(messages,tools,signal) {
  const post=async(path,data)=>{
   const res=await send('/'+path,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data),signal});
   if(!res.ok)throw Error('tokenizer unavailable');
   return res.json();
  };
  const {prompt}=await post('apply-template',{messages,tools});
  if(typeof prompt!=='string')throw Error('missing template');
  return (await post('tokenize',{content:prompt,parse_special:true})).tokens.length;
 }
 async function narrow(data,signal){
  const all=data.tools||[], messages=data.messages||[], setting=mode;
  const forced=data.tool_choice?.function?.name;
  let picked=setting==='all'?all:setting==='off'?[]:rank(messages,all);
  if(forced&&setting!=='off')picked=all.filter(t=>t.function?.name===forced);
  let tokens=0,cut=0;
  if(picked.length&&setting==='auto'&&!forced){
   const budget=limit-Math.min(2048,Math.max(512,Math.floor(limit*.2)));
   try {
    const base=await count(messages,[],signal);
    const initial=picked.length;
    let end=picked.length,low=0;
    while(low<end){
     const n=end===initial&&low===0?end:Math.ceil((low+end)/2);
     const size=await count(messages,picked.slice(0,n),signal);
     if(size<=budget){low=n;tokens=Math.max(0,size-base);}
     else end=n-1;
    }
    picked=picked.slice(0,low);
    cut=initial-low;
   }catch(err){
    if(signal?.aborted)throw err;
    // A missing tokenizer must not cause a fallback to the entire catalog.
    tokens=-1;cut=picked.length;picked=[];
   }
  }else if(picked.length)tokens=-1;
  if(picked.length)data.tools=picked;
  else {delete data.tools;delete data.tool_choice;delete data.parallel_tool_calls;}
  if(data.n_predict!==0)window.chrome?.webview?.postMessage({managerToolCounts:[picked.length,all.length,tokens,cut]});
  return data;
 }
 // Observe a separate response branch. Only aggregate numbers cross the WebView bridge.
 async function monitor(response,start,context){
  if(!response?.ok||!response.body)return;
  const reader=response.clone().body.getReader(), decoder=new TextDecoder();
  let line='',first=-1,thought=-1,answer=-1,usage={},timing={},finished=false;
  function event(data){
   const now=performance.now()-start;
   const choice=data.choices?.[0], delta=choice?.delta||choice?.message;
   if(data.usage)usage=data.usage;
   if(data.timings)timing=data.timings;
   if(choice?.finish_reason)finished=true;
   if(delta?.reasoning_content||delta?.reasoning||delta?.content||delta?.tool_calls){
    if(first<0)first=now;
    if((delta.reasoning_content||delta.reasoning)&&thought<0)thought=now;
    if(delta.content&&answer<0)answer=now;
   }
  }
  const streaming=(response.headers.get('content-type')||'').includes('text/event-stream');
  try{
   for(;;){
    const {value,done}=await reader.read();
    line+=decoder.decode(value,{stream:!done});
    if(streaming){
     const parts=line.split('\n');line=done?'':parts.pop();
     for(const part of parts){
      if(!part.startsWith('data:'))continue;
      const body=part.slice(5).trim();
      if(body==='[DONE]'){finished=true;continue;}
      if(body)event(JSON.parse(body));
     }
    }
    if(done)break;
    if(line.length>2097152)return;
   }
   if(!streaming)event(JSON.parse(line));
   if(!finished)return;
   const total=performance.now()-start;
   const cached=usage.prompt_tokens_details?.cached_tokens??timing.cache_n;
   const input=usage.prompt_tokens??(timing.prompt_n==null?-1:timing.prompt_n+(cached??0));
   const values=[total,streaming?first:-1,timing.prompt_ms,streaming&&thought>=0?(answer>=thought?answer:total)-thought:-1,
    streaming&&answer>=0?total-answer:-1,input,cached,usage.completion_tokens??timing.predicted_n,context,timing.predicted_ms];
   window.chrome?.webview?.postMessage({managerRequest:values.map(x=>Number.isFinite(x)?Math.round(x):-1)});
  }finally{reader.releaseLock();}
 }

 window.fetch=async (input,init)=>{
  let started=null;
  if(init?.method?.toUpperCase()==='POST'&&typeof init.body==='string'){
   const addr=new URL(input instanceof Request?input.url:input,document.baseURI);
   if(addr.origin===location.origin&&addr.pathname==='/v1/chat/completions'){
    let data;
    try{data=JSON.parse(init.body);}catch{}
    if(Array.isArray(data?.messages)&&(!data.tools||Array.isArray(data.tools))){
     if(data.n_predict!==0&&data.max_tokens!==0)started=typeof performance==="undefined"?null:performance.now();
     const result=await narrow(data,init.signal);
     init={...init,body:JSON.stringify(result)};
    }
   }
  }
  const response=await send(input,init);
  if(started!=null&&response?.ok)monitor(response,started,limit).catch(()=>{});
  return response;
 };
})();

