
// Standalone review artifact: no app imports, network requests or business mutations.
const query=new URLSearchParams(location.search);
const requested=query.get('screen')||'M13';
const selected=document.getElementById('tpl-'+requested)?requested:'M13';
const state=query.get('state')||'normal';
if(query.get('embed')==='1')document.body.classList.add('embed');
const preview=document.getElementById('preview');
preview.append(document.getElementById('tpl-'+selected).content.cloneNode(true));
const meta=JSON.parse(document.getElementById('screen-metadata').textContent)[selected];
document.getElementById('screen-picker').value=selected;
document.getElementById('state-picker').value=state;
document.title=selected+' · '+meta.title+' · TASLAK';
document.getElementById('screen-meta').textContent=meta.role+' · '+meta.route+' · '+meta.purpose;
document.getElementById('screen-states').textContent=meta.states;
const navigate=()=>{const params=new URLSearchParams();params.set('screen',document.getElementById('screen-picker').value);const s=document.getElementById('state-picker').value;if(s!=='normal')params.set('state',s);location.search=params.toString();};
document.getElementById('screen-picker').addEventListener('change',navigate);
document.getElementById('state-picker').addEventListener('change',navigate);
preview.addEventListener('submit',event=>event.preventDefault());

if(selected==='S01'){
 const workspace=preview.querySelector('.workspace');workspace.querySelector('.panel')?.remove();workspace.querySelector('.two-panels .panel')?.remove();
 preview.querySelectorAll('.nav-link').forEach(link=>{if(!link.href.includes('screen=M22'))link.remove();});
 preview.querySelectorAll('.nav-group').forEach(group=>{if(group.querySelector('h2').textContent!=='Hesap')group.remove();});
 preview.querySelectorAll('.account,.mobile-nav-account').forEach(account=>{const exit=account.querySelector('button');account.innerHTML='<strong>Çalışan hesabı</strong><p>calisan@example.test</p>';if(exit)account.append(exit);});
}
if(selected==='A02R'){
 const task=preview.querySelector('.auth-task');task.querySelector('h1').textContent='Kurtarma kodunu girin';
 const field=task.querySelector('.field');field.querySelector('label').textContent='MFA kurtarma kodu';field.querySelector('.helper').textContent='Daha önce sakladığınız kullanılmamış kodlardan biri.';
 task.querySelectorAll('p').forEach(node=>{if(node.textContent.includes('Doğrulayıcı uygulamanızdaki'))node.textContent='Sakladığınız tek kullanımlık MFA kurtarma kodlarından birini girin.';});
 task.querySelector('.btn.tertiary').textContent='Uygulama kodu kullan';
}
if(selected==='A03E'){
 const task=preview.querySelector('.auth-task');task.querySelector('h1').textContent='İki aşamalı girişi açın';
 const note=document.createElement('p');note.className='alert info';note.textContent='Doğrulayıcı uygulamanızda anahtar gir seçeneğini kullanın. Anahtar bu taslakta maskelidir: •••• •••• ••••';task.querySelector('.field').before(note);
 const code=document.createElement('div');code.className='field';code.innerHTML='<label for="setup-verify-code">Uygulamadaki altı haneli kod</label><input id="setup-verify-code" readonly inputmode="numeric" autocomplete="one-time-code">';task.querySelector('.actions').before(code);
 task.querySelector('.actions button').textContent='İki aşamalı girişi aç';
}
if(['O04P','O04R','O04C'].includes(selected)){
 const form=preview.querySelector('.form-fields');const title={O04P:'Ödeme kaydet',O04R:'Ödeme kaydını geri al',O04C:'Ödeme kaydını düzelt'}[selected];
 form.parentElement.querySelector('h2').textContent=title;form.innerHTML='<p class="target-id"><strong>Örnek Firma A · demo-a</strong></p>';
 const field=(label,value,type='text')=>{const id='variant-'+form.childElementCount;const wrap=document.createElement('div');wrap.className='field';const l=document.createElement('label');l.htmlFor=id;l.textContent=label;const control=document.createElement(type==='textarea'?'textarea':'input');control.id=id;if(type!=='textarea')control.type=type;control.value=value;control.readOnly=true;wrap.append(l,control);form.append(wrap);};
 field('Dönem','Kasım 2026');if(selected!=='O04R'){field('Ödeme tarihi','2026-11-06','date');field('Tutar (TL)','750,00');}
 if(selected==='O04P')field('Doğrulama referansı','SYNTHETIC-REF');else field('Düzeltme gerekçesi','','textarea');
 const note=preview.querySelector('.form-panel>.alert p');if(note)note.textContent=selected==='O04P'?'Yalnız bankadan doğruladığınız ödemeyi kaydedin. Bu işlem para tahsil etmez.':'Önceki kayıt silinmez; gerekçeli ters hareket oluşturulur. Bankadan para iadesi yapılmaz.';
}
if(selected==='P05V'){
 preview.querySelector('.otp-input-block').hidden=true;const note=preview.querySelector('.verification-note');note.textContent='Telefon doğrulandı. Talebiniz henüz gönderilmedi. Bilgilerinizi kontrol edip randevu talebinizi gönderin.';
 preview.querySelector('[data-final-create]').disabled=false;
}
if(selected==='P06P'){
 const badge=preview.querySelector('.booking-form>.badge');badge.className='badge warning';badge.textContent='İşletme onayı bekleniyor';
 preview.querySelector('.booking-form').prepend(Object.assign(document.createElement('p'),{textContent:'Talebiniz kaydedildi. Henüz onaylanmadı. Onay son anı güncel sonuçtan gösterilir.'}));
}

const toggle=preview.querySelector('.menu-toggle');
if(toggle){toggle.addEventListener('click',()=>{const open=preview.querySelector('.management').classList.toggle('menu-open');toggle.setAttribute('aria-expanded',String(open));});preview.addEventListener('keydown',event=>{if(event.key==='Escape'){preview.querySelector('.management').classList.remove('menu-open');toggle.setAttribute('aria-expanded','false');toggle.focus();}});}
const messages={loading:['info','Yükleniyor durum taslağı: veri henüz okunmadı; sıfır kayıt veya başarı anlamına gelmez.'],empty:['info','Boş durum taslağı: ilgili veri/filtre için kayıt yok. Formlarda bu, başlangıç alan durumudur.'],error:['error','Hata durum taslağı: işlem doğrulanamadı. Mevcut taslağı koruyup ilgili gerçek toparlama yolunu kullanın.'],success:['success','Başarı durumu taslağı: uygulamada yalnız sunucu onayından sonra gösterilir. Bu galeri işlem yapmadı.'],conflict:['warning','409 durum taslağı: kayıt/uygunluk değişti. Taslağınız korunur; güncel sürümü yükleyin.'],unknown:['warning','Belirsiz sonuç taslağı: önceki işlem kaydedilmiş olabilir. Yeni anahtar üretmeden aynı talebi çözün.'],readonly:['warning','Salt okunur durum taslağı: okuma ve izinli Excel açık; yeni kayıt ve diğer yasak mutation işlemleri kapalı.'],forbidden:['error','403 durum taslağı: erişim izni yok. Yetkisiz veri gizlenir; boş liste gibi gösterilmez.'],offline:['error','503 durum taslağı: hizmet veya gönderim bu anda kullanılamıyor. Başarı ya da SMS teslimi gösterilmez.']};
if(messages[state]){
 const host=preview.querySelector('.workspace,.booking-form,.auth-task,.op-main')||preview;
 const box=document.createElement('section');box.className='alert state-panel '+messages[state][0];box.setAttribute('role','status');const p=document.createElement('p');p.textContent=messages[state][1];box.append(p);host.prepend(box);
 if(state==='loading'){const sk=document.createElement('div');sk.className='skeletons';sk.setAttribute('aria-hidden','true');for(let i=0;i<3;i++)sk.append(document.createElement('i'));box.append(sk);}
 if(['loading','empty','forbidden'].includes(state)){host.querySelectorAll('.data,.agenda,.weekdays,.choices,.slots').forEach(node=>node.hidden=true);}
 if(['loading','readonly','unknown','forbidden'].includes(state)){host.querySelectorAll('button').forEach(b=>b.disabled=true);}
}
document.documentElement.dataset.previewReady='true';
