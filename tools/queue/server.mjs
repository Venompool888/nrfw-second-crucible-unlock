// Local desktop service. No package installation or network beyond loopback.
import {createServer} from 'node:http';
import {randomBytes} from 'node:crypto';
import {execFileSync,spawn} from 'node:child_process';
import {readFileSync,writeFileSync,renameSync,createWriteStream,mkdirSync} from 'node:fs';
import {join,resolve} from 'node:path';
import {createInterface} from 'node:readline';
import {fileURLToPath} from 'node:url';

const dir=fileURLToPath(new URL('.',import.meta.url)), repo=resolve(dir,'../..');
const home=join(process.env.LOCALAPPDATA,'NRFW'), data=join(home,'queue');
const config=process.env.NRFW_LINES_CONFIG || join(home,'nrfw-lines.json');
const secret=()=>randomBytes(32).toString('hex');
const token=secret(), lines=['public','excavation'];
const json=(file,empty)=>{
  try { return JSON.parse(readFileSync(file,'utf8').replace(/^\uFEFF/,'')); }
  catch(e){ if(e.code==='ENOENT' && empty!==undefined)return empty; throw e; }
};
function store(file,value){
  const tmp=file+'.'+process.pid+'.tmp';
  writeFileSync(tmp,JSON.stringify(value));
  renameSync(tmp,file);
}
const stateFile=join(data,'last.json');
mkdirSync(data,{recursive:true});
let last=json(stateFile,null), pending, active, origin, touched=Date.now();
function snapshot(){
  const settings=json(config), slots={};
  for(const line of lines){
    const state=json(join(settings[line].gameRoot,'Mods','NRFW-INSTALLED.json'),null);
    if(state && (state.line!==line || !state.current))throw Error('安装记录异常，请检查线路');
    const c=state?.current;
    const legacy=json(join(data,line+'-notes.json'),{});
    slots[line]=c?{commit:c.commit,ref:c.ref,session:c.session,installedUtc:c.installedUtc,
      playtested:!!c.playtested,tickets:c.tickets||[],notes:c.queueNotes || (legacy.commit===c.commit?legacy.notes:[]) }:null;
  }
  const items=json(join(data,'requests.json'),{items:[]}).items;
  return {slots,items,job:active?.job||last};
}
function planFor(line,ids){
  if(!lines.includes(line)||!Array.isArray(ids)||!ids.length)throw Error('请选择同一条线的工单');
  const state=snapshot();
  const items=state.items.filter(r=>r.line===line && ids.includes(r.id));
  if(items.length!==ids.length)throw Error('申请已更新，请重新选择');
  const trunk=line==='public'?'main':line;
  const base=execFileSync('git',['rev-parse','--verify','refs/heads/'+trunk],
    {cwd:repo,windowsHide:true,encoding:'utf8'}).trim();
  const previous=state.slots[line];
  for(const row of state.items){
    if(row.line===line && row.source===trunk && !ids.includes(row.id) && row.commit===base &&
        (previous?.playtested||previous?.commit!==base)){
      throw Error(row.ticket+' 已在同一主干，无法单独去掉，请一起勾选。');
    }
  }
  return {line,items,base,previous,settings:json(config)};
}
function install(plan){
  const session='queue-'+secret().slice(0,16), key=secret();
  const job={session,line:plan.line,stage:'检查游戏与版本',running:true,tail:[],items:plan.items};
  const log=createWriteStream(join(data,session+'.log'));
  const child=spawn('pwsh',['-NoProfile','-NonInteractive','-File',join(dir,'worker.ps1')],
    {cwd:repo,windowsHide:true,stdio:['pipe','pipe','pipe']});
  active={job,key,plan};
  let problem='';
  log.on('error',e=>{problem=e.message});
  child.on('error',e=>{problem=e.message});
  child.stdin.on('error',e=>{problem=e.message});
  child.stdin.end(JSON.stringify({session,key,origin})+'\n');
  for(const stream of [child.stdout,child.stderr]){
    createInterface({input:stream}).on('line',line=>{
      log.write(line+'\n');
      if(line.startsWith('QUEUE: ')) job.stage=line.slice(7);
      if(line.startsWith('FAIL: ')) problem=line.slice(6);
      job.tail.push(line);
      if(job.tail.length>35)job.tail.shift();
    });
  }
  child.on('close',code=>{
    log.end();
    job.running=false;
    job.success=code===0;
    job.stage=job.success?'安装成功':(problem||'安装中止，请查看执行记录');
    last=job;active=null;touched=Date.now();
    store(stateFile,job);
  });
}
async function body(req){
  let text='';
  req.setEncoding('utf8');
  for await(const part of req){
    text+=part;
    if(text.length>16384)throw Error('请求过大');
  }
  return JSON.parse(text);
}
const files=new Map([['/',['index.html','text/html']],['/app.js',['app.js','text/javascript']],['/style.css',['style.css','text/css']]]);
const server=createServer(async(req,res)=>{
  res.setHeader('Cache-Control','no-store');
  res.setHeader('X-Content-Type-Options','nosniff');
  res.setHeader('Referrer-Policy','no-referrer');
  res.setHeader('Content-Security-Policy',"default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'; object-src 'none'");
  const reply=(value,status=200)=>{res.writeHead(status,{'Content-Type':'application/json; charset=utf-8'});res.end(JSON.stringify(value))};
  try{
    if('http://'+req.headers.host!==origin)return reply({},403);
    if(req.method==='GET' && files.has(req.url)){
      const [name,type]=files.get(req.url);
      const contents=readFileSync(join(dir,name));
      res.writeHead(200,{'Content-Type':type+'; charset=utf-8'});res.end(contents);return;
    }
    // Separate, single-use receipt passed only to the approved child on its stdin.
    if(req.url==='/claim' && req.method==='POST'){
      const {key,session}=await body(req);
      if(!active?.key || active.key!==key || active.job.session!==session)return reply({},403);
      active.key=null;return reply({ok:true,plan:active.plan});
    }
    if(req.headers.authorization!=='Bearer '+token)return reply({error:'请从桌面重新打开试玩中心'},403);
    touched=Date.now();
    if(req.method==='GET' && req.url==='/state')return reply(snapshot());
    if(req.method!=='POST'||req.headers.origin!==origin||req.headers['content-type']!=='application/json')return reply({},403);
    const input=await body(req);
    if(active)throw Error('已有一轮正在执行，请稍候。');
    if(req.url==='/preview'){
      const plan=planFor(input.line,input.ids);
      pending={id:secret(),plan,until:Date.now()+120000};
      return reply({id:pending.id,line:plan.line,items:plan.items,base:plan.base,previous:plan.previous});
    }
    if(req.url==='/confirm'){
      const batch=pending;
      if(!batch||batch.id!==input.id||batch.until<Date.now())throw Error('预览已过期，请重新选择。');
      pending=null;
      const p=batch.plan;
      if(JSON.stringify(planFor(p.line,p.items.map(i=>i.id)))!==JSON.stringify(p))throw Error('内容已变化，请重新确认。');
      install(p);return reply({ok:true});
    }
    reply({},404);
  }catch(e){reply({error:e.message},409)}
});
server.listen(0,'127.0.0.1',()=>{
  origin='http://127.0.0.1:'+server.address().port;
  store(join(data,'desktop.json'),{pid:process.pid,url:origin+'/#'+token});
});
setInterval(()=>{if(!active && Date.now()-touched>30*60*1000)server.close()},60000).unref();
