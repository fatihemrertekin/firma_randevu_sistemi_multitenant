import { screens,navigation,planned,services,appointments,staff,escape as e,money } from './fixtures.js';
import { icon,button,notice,serviceList,serviceForm,agenda,appointmentForm,auth,booking } from './views.js';

const root=document.querySelector('#app'),menu=document.querySelector('#navigation-dialog'),dialog=document.querySelector('#detail-dialog');
const screenSelect=document.querySelector('#review-screen'),stateSelect=document.querySelector('#review-state'),densitySelect=document.querySelector('#review-density');
screenSelect.innerHTML=screens.map(([id,label])=>`<option value="${id}">${label}</option>`).join('');
let ctx,opener=null;
const bookingDraft={name:"",phone:""};
const number=(q,key,low,high,fallback)=>{const n=Number(q.get(key)??fallback);return Number.isInteger(n)?Math.max(low,Math.min(high,n)):fallback};
function context() {
  const q=new URLSearchParams(location.search),id=q.get('screen');
  const date=q.get('date')||'2026-11-07',validDate=/^\d{4}-\d{2}-\d{2}$/.test(date)&&Number.isFinite(Date.parse(date+'T12:00:00Z'));
  return { screen:screens.some(([s])=>s===id)?id:'services',state:['empty','loading','error'].includes(q.get('state'))?q.get('state'):'normal',density:['0','1','20','long','many'].includes(q.get('density'))?q.get('density'):'normal',page:number(q,'page',1,5,1),pageSize:[10,20,50].includes(Number(q.get('size')))?Number(q.get('size')):20,date:validDate?date:'2026-11-07',weekDay:number(q,'day',0,6,5),bookingStep:number(q,'step',1,5,1),bookingService:number(q,'choice',0,49,0),draft:bookingDraft };
}
function go(changes) {
  const url=new URL(location.href);
  for(const [key,value] of Object.entries(changes))url.searchParams.set(key,String(value));
  const focused=document.activeElement?.id;history.pushState(null,'',url);render();if(focused)document.getElementById(focused)?.focus();
}
function active(id) { return id==='services'&&ctx.screen.startsWith('service-')||id==='day'&&['week','appointment-new'].includes(ctx.screen)||id===ctx.screen; }
function navItems() {
  return navigation.map(group=>`<div class="nav-group"><p class="nav-label">${group.title}</p>${group.items.map(([id,label,name])=>`<a class="nav-link" href="index.html?screen=${id}" ${planned[id]?`data-planned="${id}"`:''} ${active(id)?'aria-current="page"':''}>${icon(name)}<span>${label}</span></a>`).join('')}</div>`).join('');
}
function sidebar(mobile=false) {
  return `<aside class="sidebar ui-dark"><div class="${mobile?'dialog-header':''}"><a class="wordmark" href="index.html?screen=services">FirmaRandevu</a>${mobile?button('',{kind:'ghost',iconName:'close',label:'Menüyü kapat',attrs:'data-close-menu'}):''}</div><nav aria-label="${mobile?'Mobil ana navigasyon':'Ana navigasyon'}">${navItems()}</nav><footer class="sidebar-footer"><a class="nav-link" href="#" data-planned="audit">${icon('audit')}<span>Değişiklik kayıtları</span></a><p>İşletme sahibi görünümü</p></footer></aside>`;
}
function shell(content) {
  const email=ctx.density==='long'?'cok.uzun.yonetici.hesabi.adi@ornek-isletme.example.test':'yonetici@ornek.test';
  return `<div class="shell">${sidebar()}<div class="workspace"><header class="topbar"><p class="breadcrumb">Çalışma alanı / ${ctx.screen.startsWith('service')?'Hizmetler':'Randevular'}</p><div class="mobile-tools">${button('',{kind:'ghost',iconName:'menu',label:'Menüyü aç',attrs:'data-open-menu aria-haspopup="dialog"'})}<a class="wordmark" href="index.html?screen=services">FirmaRandevu</a></div><div class="account"><div><strong>${ctx.density==='long'?'Uzun Örnek İşletme Adı ve Kişisel Bakım Salonu':'Örnek işletme'}</strong><small>${e(email)}</small></div>${button('İşletme sahibi',{kind:'ghost',iconName:'shield',label:'Hesabı aç',attrs:'data-account aria-haspopup="dialog"'})}</div></header><main id="content" class="page">${content}</main></div></div>`;
}
function render() {
  ctx=context();screenSelect.value=ctx.screen;stateSelect.value=ctx.state;densitySelect.value=ctx.density;
  const view=ctx.screen==='services'?serviceList(ctx):ctx.screen.startsWith('service-')?serviceForm(ctx):['day','week'].includes(ctx.screen)?agenda(ctx):ctx.screen==='appointment-new'?appointmentForm(ctx):null;
  root.innerHTML=view?shell(view):['login','mfa'].includes(ctx.screen)?auth(ctx):booking(ctx);
  root.querySelectorAll('.responsive-details').forEach(el=>{el.open=window.innerWidth>900});
  menu.innerHTML=sidebar(true);
  document.title=(screens.find(([id])=>id===ctx.screen)?.[1]||'Prototip')+' · FirmaRandevu V2';
  if(ctx.state==='loading')root.querySelectorAll('form input,form select,form textarea,[data-password-toggle],[data-confirm]').forEach(el=>{el.disabled=true});
  root.querySelectorAll('a[href*="screen="]').forEach(a=>a.dataset.localNavigation='true');
}
function openDialog(title,html,trigger) {
  opener=trigger;
  dialog.innerHTML=`<header class="dialog-header"><h2 id="dialog-title">${e(title)}</h2>${button('',{kind:'ghost',iconName:'close',label:'Pencereyi kapat',attrs:'data-close-dialog'})}</header>${html}`;
  dialog.showModal();
}
dialog.addEventListener('close',()=>opener?.focus());
menu.addEventListener('close',()=>document.querySelector('[data-open-menu]')?.focus());
window.addEventListener('popstate',render);
for(const [element,key] of [[screenSelect,'screen'],[stateSelect,'state'],[densitySelect,'density']])element.addEventListener('change',()=>go({[key]:element.value,page:1}));

document.addEventListener('click',event=>{
  const target=event.target.closest('a,button');if(!target)return;
  if(target.matches(':disabled'))return;
  if(target.hasAttribute('data-open-menu'))menu.showModal();
  else if(target.hasAttribute('data-close-menu'))menu.close();
  else if(target.hasAttribute('data-close-dialog'))dialog.close();
  else if(target.dataset.planned){
    event.preventDefault();const [title,phase,source]=planned[target.dataset.planned];
    if(menu.open)menu.close();
    openDialog(title,`<p>Bu ekran mevcut üründe var. Öncelikli görsel onay setinde henüz çizilmedi; ${phase} kapsamında aynı tasarım ailesine taşınacak.</p><p class="small muted status-message">Gerçek kaynak: ${e(source)}</p><p class="small muted">Bu pencere bir uygulama ekranı veya tamamlanmış V2 tasarımı değildir.</p>`,target);
  }
  else if(target.dataset.detail){
    const a=appointments(ctx.density).find(a=>a.id===target.dataset.detail);if(!a)return;
    openDialog('Randevu ayrıntısı',`<dl class="summary"><div><dt>Müşteri</dt><dd>${e(a.name)}</dd></div><div><dt>Hizmet</dt><dd>${e(a.service)}</dd></div><div><dt>Saat ve durum</dt><dd>${a.start}–${a.end} · ${a.status}</dd></div></dl><p class="status-message muted small">Yalnız ayrıntı yerleşimi örneği. İşlem ve API bağlantısı yoktur.</p>`,target);
  }
  else if(target.dataset.confirm){
    openDialog(target.dataset.confirm==='delete'?'Hizmet silme onayı':'Hizmet durum değişikliği',`<p>Bu işlem düzenleme formundan ayrı onaylanır. Mevcut randevuların geçmişi korunur.</p>${notice('Bu prototipte kayıt silinmez veya değiştirilmez.')}<div class="actions">${button('Vazgeç',{attrs:'data-close-dialog'})}${button('Onay görünümünü kapat',{kind:target.dataset.confirm==='delete'?'danger':'primary',attrs:'data-close-dialog'})}</div>`,target);
  }
  else if(target.hasAttribute('data-account'))openDialog('Hesap',`<dl class="summary"><div><dt>İşletme</dt><dd>Örnek işletme</dd></div><div><dt>Rol</dt><dd>İşletme sahibi</dd></div><div><dt>E-posta</dt><dd>${ctx.density==='long'?'cok.uzun.yonetici.hesabi.adi@ornek-isletme.example.test':'yonetici@ornek.test'}</dd></div></dl><p class="status-message muted small">Rol alanı mevcut hesap verisinden, işletme adı onaylı profilden gelir. Çıkış işlemi bu taslaktan yapılmaz.</p>`,target);
  else if(target.hasAttribute('data-existing-action')){
    event.preventDefault();openDialog(target.dataset.existingAction,`<p>Mevcut ürünün bu işlemi korunacak. Bu prototip yalnız işlem bağlantısının yerleşimini gösterir; API çağrısı veya kayıt değişikliği yapmaz.</p>`,target);
  }
  else if(target.hasAttribute('data-password-toggle')){
    const input=document.querySelector('#login-password');input.type=input.type==='password'?'text':'password';target.setAttribute('aria-label',input.type==='password'?'Parolayı göster':'Parolayı gizle');
  }
  else if(target.hasAttribute('data-forgot')){
    event.preventDefault();openDialog('Parola yenileme',`<p>Parola yenileme ailesi aynı form ölçülerini kullanacak. Mevcut e-posta kullanılabilirliği ve manuel kod akışı korunacak.</p>${notice('Bu taslak e-posta veya sıfırlama bağlantısı göndermez.')}`,target);
  }
  else if(target.hasAttribute('data-recovery')){
    event.preventDefault();const input=document.querySelector('#mfa-code'),label=document.querySelector('label[for="mfa-code"]');
    const recovery=target.dataset.mode!=='recovery';target.dataset.mode=recovery?'recovery':'code';input.value='';
    if(recovery){input.removeAttribute('pattern');input.removeAttribute('maxlength');input.removeAttribute('inputmode')}else{input.setAttribute('pattern','[0-9]{6}');input.setAttribute('maxlength','6');input.setAttribute('inputmode','numeric')}
    label.textContent=recovery?'Tek kullanımlık kurtarma kodu':'Doğrulama kodu';target.textContent=recovery?'Doğrulama kodu kullan':'Kurtarma kodu kullan';root.querySelector('.auth-form>header p').textContent=recovery?'Kaydettiğiniz tek kullanımlık kurtarma kodunu yazın.':'Doğrulayıcı uygulamanızdaki altı haneli kodu yazın.';input.focus();
  }
  else if(target.hasAttribute('data-auth-next')){
    const form=target.closest('form');if(!form.reportValidity())return;
    if(ctx.screen==='login')go({screen:'mfa',state:'normal'});else localNotice(form);
  }
  else if(target.hasAttribute('data-local-submit')){const form=target.closest('form');if(form.reportValidity())localNotice(form);}
  else if(target.dataset.page)go({page:target.dataset.page});
  else if(target.hasAttribute('data-reset-state'))go({state:'normal'});
  else if(target.hasAttribute('data-date-today'))go({date:'2026-11-07',day:5});
  else if(target.dataset.dateChange){const date=new Date(ctx.date+'T12:00:00Z');date.setUTCDate(date.getUTCDate()+Number(target.dataset.dateChange));go({date:date.toISOString().slice(0,10)});}
  else if(target.dataset.weekDay!==undefined){go({day:target.dataset.weekDay});document.querySelector(`[data-week-day="${target.dataset.weekDay}"]`)?.focus()}
  else if(target.dataset.bookingStep){if(ctx.bookingStep===4&&Number(target.dataset.bookingStep)>4){const fields=[...root.querySelectorAll('.booking input[required]')];if(!fields.every(el=>el.reportValidity()))return}go({step:target.dataset.bookingStep})}
  else if(target.dataset.localNavigation){event.preventDefault();if(menu.open)menu.close();const next=new URL(target.href);history.pushState(null,'',next);render();document.querySelector('h1')?.focus();}
});
function localNotice(form){const p=form.querySelector('.status-message');p.hidden=false;p.textContent='Tasarım ön izlemesi tamamlandı. API çağrısı yapılmadı; kayıt gönderilmedi.';}
document.addEventListener('submit',event=>{event.preventDefault();localNotice(event.target)});
document.addEventListener('change',event=>{
  const target=event.target;
  if(target.id==='page-size')go({size:target.value,page:1});
  if(target.id==='agenda-date')go({date:target.value});
  if(target.id==='worker-filter'){
    root.querySelectorAll('.agenda-group[data-member],.week-list .agenda-row[data-member]').forEach(el=>{el.hidden=target.value!=='all'&&el.dataset.member!==target.value});
  }
  if(target.name==='booking-service'){ctx.bookingService=Number(target.value);const url=new URL(location.href);url.searchParams.set('choice',ctx.bookingService);history.replaceState(null,'',url);const choice=services(ctx.density).filter(s=>s.active)[ctx.bookingService];document.querySelector('#booking-summary-service').textContent=choice.name;document.querySelector('#booking-summary-duration').textContent=choice.duration+' dk';document.querySelector('#booking-summary-price').textContent=money(choice.price)}
  if(target.id==='appointment-service')document.querySelector('#summary-service').textContent=target.selectedOptions[0].textContent;
  if(target.id==='appointment-worker')document.querySelector('#summary-worker').textContent=target.selectedOptions[0].textContent;
  if(target.name==='time')document.querySelector('#appointment-summary').textContent=`${ctx.date} · ${target.value}`;
});
document.addEventListener('input',event=>{if(event.target.id==='booking-name')bookingDraft.name=event.target.value;if(event.target.id==='booking-phone')bookingDraft.phone=event.target.value});
render();
