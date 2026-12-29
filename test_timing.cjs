const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const url='http://127.0.0.1:18080';
(async()=>{
 let report;
 const live=process.argv.includes('--live');
 const events=[{choices:[{delta:{reasoning_content:'private'}}]},{choices:[{delta:{content:'ok'}}]},
 {choices:[{finish_reason:'stop'}],timings:{prompt_ms:340,predicted_ms:170},usage:{prompt_tokens:40,completion_tokens:20,prompt_tokens_details:{cached_tokens:10}}}];
 const body=events.map(e=>'data: '+JSON.stringify(e)+'\r\n\r\n').join('')+'data: [DONE]\n\n';
 const window={chrome:{webview:{postMessage:x=>{if(x.managerRequest)report=x.managerRequest}}},fetch:async(path,init)=>{
  if(live)return fetch(path,init);
  return new Response(body,{headers:{'content-type':'text/event-stream'}});
 }};
 window.top=window;
 vm.runInNewContext(fs.readFileSync(__dirname+'/ToolRouting.js','utf8').replace('__MODE__','auto').replace('__LIMIT__','65536'),{window,document:{baseURI:url+'/'},location:{origin:url},URL,Request,performance,TextDecoder});
 const response=await window.fetch(url+'/v1/chat/completions',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({messages:[{role:'user',content:'Say OK'}],stream:true,stream_options:{include_usage:true},max_tokens:16,cache_prompt:false})});
 const result=await response.text();
 if(!live)assert.equal(result,body);
 for(let i=0;i<100&&!report;i++)await new Promise(r=>setTimeout(r,10));
 assert.equal(report.length,10);assert.ok(report.every(Number.isInteger));assert.ok(report[0]>=report[1]&&report[1]>=0);
 if(!live)assert.deepEqual(Array.from(report.slice(5)),[40,10,20,65536,170]);
 console.log('Request telemetry passed',report);
})().catch(e=>{console.error(e);process.exitCode=1});
