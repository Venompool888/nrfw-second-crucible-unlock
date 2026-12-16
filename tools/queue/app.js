'use strict';
const $=s=>document.querySelector(s);
const tabs=[...document.querySelectorAll('[data-line]')];
const lines=['excavation','public'], labels={public:'公开版',excavation:'挖掘版'};
const selected={excavation:new Set(),public:new Set()};
const token=location.hash.slice(1)||sessionStorage.getItem('key');
if(location.hash){sessionStorage.setItem('key',token);history.replaceState(null,'','/')}
const rows=$('#w-rows'),all=$('#w-all'),review=$('#w-review'),submit=$('#w-submit');
const hint='排队不会安装。只有你确认后才会更换版本。';
let line='excavation',state,preview,busy=false,offline=true,fetching=false,stamp='';
function el(name,text,cls){
  const node=document.createElement(name);
  if(cls)node.className=cls;
  if(text!=null)node.textContent=text;
  return node;
}
async function api(path,data){
  const headers={Authorization:'Bearer '+token};
  if(data)headers['Content-Type']='application/json';
  const res=await fetch('/'+path,{method:data?'POST':'GET',headers,body:JSON.stringify(data),signal:AbortSignal.timeout(10000)});
  const value=await res.json();
  if(!res.ok)throw Error(value.error||'请求被拒绝，请从桌面重新打开。');
  return value;
}
function age(s){
  const minutes=Math.floor((Date.now()-Date.parse(s))/60000);
  return minutes<1?'刚刚':minutes<60?minutes+' 分钟':minutes<1440?Math.floor(minutes/60)+' 小时':Math.floor(minutes/1440)+' 天';
}
function notify(text=hint,error=false){
  $('.note span').textContent=text;
  $('.note').classList.toggle('error',error);
}
function visible(){return state?.items.filter(r=>r.line===line)||[]}
function syncButtons(){
  const n=selected[line].size,total=visible().length;
  const locked=busy||offline||state?.job?.running;
  const freeze=locked||!!preview;
  tabs.forEach(t=>t.disabled=busy);
  all.checked=n>0&&n===total;
  all.indeterminate=n>0&&n<total;
  all.disabled=freeze||!total;
  for(const box of rows.querySelectorAll('input')){
    box.checked=selected[line].has(box.value);
    box.disabled=freeze;
  }
  $('#w-choice').textContent=n?'已选 '+n+' 项 · '+(total-n)+' 项留在队列':'尚未选择工单';
  review.hidden=!preview;
  $('#w-back').hidden=!preview;
  $('#w-back').disabled=busy;
  submit.disabled=!n||locked;
  submit.querySelector('span').textContent=state?.job?.running?'正在处理':preview?'确认安装到'+labels[line]:'安装所选工单';
}
function render(){
  if(!state)return;
  const slot=state.slots[line],items=visible(),job=state.job;
  tabs.forEach((t,i)=>{
    t.setAttribute('aria-pressed',String(line===lines[i]));
    t.querySelector('.count').textContent=state.items.filter(x=>x.line===lines[i]).length;
  });
  const build=slot?.ref?.match(/^combo\/\w+-\d+-(\d+)$/);
  $('#w-build').textContent=labels[line]+' · '+(!slot?'暂无安装记录':build?'合测包 #'+build[1]:slot.ref==='main'||slot.ref==='excavation'?'主干':slot.ref);
  $('#locked').textContent=!slot?'待安装':slot.playtested?'已试玩':'本轮已锁定';
  $('#w-list span').textContent=slot?'查看本轮清单 · '+String(slot.commit).slice(0,8):'查看本轮清单';
  const tasks=$('#w-tasks');
  tasks.replaceChildren();
  if(slot){
    tasks.append(el('div',slot.ref+' · '+new Date(slot.installedUtc).toLocaleString('zh-CN'),'code'));
    for(const r of slot.notes||[]){
      const item=el('div',null,'detail');
      item.append(el('strong',r.ticket),el('span',r.note));
      tasks.append(item);
    }
    if(!slot.notes?.length)tasks.append(el('p','旧版安装未记录试玩说明。'));
    if(slot.tickets.length)tasks.append(el('div','安装记录中的工单 · '+slot.tickets.join('、'),'code'));
  }else tasks.append(el('p','当前没有安装记录。'));
  $('#job').hidden=!job||(!job.running&&job.line!==line);
  if(job){
    $('#stage').textContent=labels[job.line]+' · '+job.stage;
    $('#stage').classList.toggle('error',!job.running&&!job.success);
    const log=$('#job pre');
    const end=log.scrollTop+log.clientHeight>=log.scrollHeight-16;
    if(log.textContent!==job.tail.join('\n')) log.textContent=job.tail.join('\n');
    if(end)log.scrollTop=log.scrollHeight;
  }
  $('#w-total').textContent=items.length;
  const current=JSON.stringify([line,items]);
  if(stamp!==current){
    stamp=current;
    rows.replaceChildren();
    for(const item of items){
      const row=el('label',null,'request'),box=el('input'),body=el('span');
      box.type='checkbox';box.value=item.id;
      const title=el('span',item.ticket,'title');
      title.append(el('span',item.source+' · '+item.commit.slice(0,8),'code'));
      body.append(title,el('span',item.note,'desc'));
      const time=el('time',age(item.created));time.dateTime=item.created;
      row.append(box,body,time);rows.append(row);
    }
    if(!items.length)rows.append(el('p','暂无申请。开发会话提交后会自动显示在这里。','empty'));
  }
  for(const time of rows.querySelectorAll('time'))time.textContent=age(time.dateTime);
  syncButtons();
}
async function refresh(){
  if(fetching||busy)return;
  fetching=true;
  try{
    const fresh=await api('state');
    if(busy)return;
    state=fresh;
    if(offline)notify();
    offline=false;
    $('#sync').textContent='已连接 · '+new Date().toLocaleTimeString('zh-CN');
    for(const key of lines)for(const id of selected[key]){
      if(!state.items.some(item=>item.id===id&&item.line===key)){
        selected[key].delete(id);
        if(key===line){preview=null;notify('申请已更新或撤回，请核对后再选。')}
      }
    }
    render();
  }catch(e){
    offline=true;preview=null;$('#sync').textContent='已断开';
    notify('无法更新，请从桌面重新打开。'+e.message,true);syncButtons();
  }finally{fetching=false}
}
tabs.forEach((t,i)=>t.onclick=()=>{
  if(line===lines[i])return;
  line=lines[i];preview=null;$('#w-tasks').hidden=true;$('#w-list').setAttribute('aria-expanded','false');
  if(!offline)notify();render();
});
$('#w-list').onclick=()=>{
  const tasks=$('#w-tasks');
  tasks.hidden=!tasks.hidden;$('#w-list').setAttribute('aria-expanded',String(!tasks.hidden));
};
all.onchange=()=>{selected[line]=new Set(all.checked?visible().map(r=>r.id):[]);syncButtons()};
rows.onchange=e=>{
  const box=e.target;
  if(box.checked)selected[line].add(box.value);else selected[line].delete(box.value);
  syncButtons();
};
$('#w-back').onclick=()=>{preview=null;syncButtons();submit.focus()};
submit.onclick=async()=>{
  if(busy||offline||!selected[line].size)return;
  busy=true;syncButtons();notify();
  try{
    if(preview){
      await api('confirm',{id:preview.id});
      preview=null;selected[line].clear();notify('已提交本轮，关闭网页也会继续执行。');
    }else{
      preview=await api('preview',{line,ids:[...selected[line]]});
      const prev=preview.previous;
      review.replaceChildren(el('strong','核对本轮 · '+labels[line]+'主干 '+preview.base.slice(0,8)));
      for(const r of preview.items)review.append(el('p',r.ticket+' · '+r.note));
      if(prev&&!prev.playtested){
        review.append(el('p','将保留未试玩版本 '+prev.ref+' 的全部提交，并合入本次选择。'));
        if(prev.notes?.length)review.append(el('p','上轮清单 · '+prev.notes.map(r=>r.ticket).join('、')));
      }
      review.append(el('p','包含本线主干全部已合入内容。确认后自动验证、备份并替换插件，不会启动游戏。'));
      $('#w-back').textContent='返回修改';
    }
  }catch(e){preview=null;notify(e.message,true)}
  finally{busy=false;syncButtons();refresh();if(preview)$('#w-back').focus()}
};
refresh();
setInterval(refresh,2500);
