// Deterministic, synthetic design fixtures. No customer data or API calls.
export const screens = [
  ['services','Hizmetler · liste'],['service-edit','Hizmet · düzenleme'],['service-new','Hizmet · oluşturma'],
  ['day','Randevular · günlük'],['week','Randevular · haftalık'],['appointment-new','Yeni randevu'],
  ['login','Giriş'],['mfa','MFA doğrulama'],['booking','Müşteri rezervasyonu'],
];
export const navigation = [
  { title:'Günlük iş', items:[['day','Randevular','calendar'],['services','Hizmetler','list'],['personnel','Personel','people']] },
  { title:'İşletme', items:[['business','İşletme bilgileri','store'],['hours','İşletme saatleri','clock'],['policy','Rezervasyon ayarları','settings']] },
  { title:'Erişim ve hesap', items:[['access','Çalışan erişimleri','shield'],['account','Hesap ve güvenlik','lock'],['subscription','Aboneliğiniz','card']] },
];
export const planned = {
  personnel:['Personel','Faz 5','src/Web/src/features/staff/StaffMembers.tsx'],
  business:['İşletme bilgileri','Faz 4','src/Web/src/features/business/BusinessProfile.tsx'],
  hours:['İşletme saatleri','Faz 4','src/Web/src/components/WeeklyHoursEditor.tsx'],
  policy:['Rezervasyon ayarları','Faz 4','src/Web/src/features/booking-policy/BookingPolicy.tsx'],
  access:['Çalışan erişimleri','Faz 6','src/Web/src/features/staff/StaffAccounts.tsx'],
  account:['Hesap ve güvenlik','Faz 6','src/Web/src/features/auth/PasswordChangeForm.tsx'],
  subscription:['Aboneliğiniz','Faz 7','src/Web/src/features/subscriptions/Subscription.tsx'],
  audit:['Değişiklik kayıtları','Faz 7','src/Web/src/features/audit/AuditLog.tsx'],
};
const serviceNames=['Saç kesimi','Saç ve sakal','Saç bakımı','Sakal tıraşı','Saç boyama'];
export function services(density='normal') {
  const count=density==='0'?0:density==='1'?1:density==='20'?20:density==='many'?50:5;
  return Array.from({length:count},(_,i)=>({id:`example-${i+1}`,name:density==='long'&&i===0?'Uzun hizmet adı örneği: kişiye özel kesim, bakım ve şekillendirme uygulaması':`${serviceNames[i%5]}${i>=5?' · '+(i+1):''}`,duration:[30,45,45,15,90][i%5],price:density==='long'&&i===0?999999.99:[350,500,600,250,1200][i%5],active:i%5!==3}));
}
export function staff(density='normal') {
  const count=density==='many'?20:2;
  return Array.from({length:count},(_,i)=>({id:`staff-${i}`,name:density==='long'&&i===0?'Şehrazat Gökçen Yıldırımoğlu Uzun İsim Örneği':['Seda Yılmaz','Emre Kaya'][i%2]+(i>=2?' '+(i+1):'')}));
}
export function appointments(density='normal') {
  const count=density==='0'?0:density==='1'?1:density==='20'||density==='many'?20:6;
  return Array.from({length:count},(_,i)=>({id:`appointment-${i}`,name:density==='long'&&i===0?'Abdülkadir Şehmuz Yıldırımoğlu Uzun Müşteri Adı Örneği':['Elif Demir','Mehmet Arslan','Zeynep Kaya','Can Yılmaz','Selin Aydın','Deniz Aksoy'][i%6],service:serviceNames[i%5],start:`${String(9+Math.floor(i/2)).padStart(2,'0')}.${i%2?'30':'00'}`,end:`${String(9+Math.floor(i/2)).padStart(2,'0')}.${i%2?'55':'25'}`,member:i%2,status:i%3===0?'Onay bekliyor':'Onaylı'}));
}
export const money = value => new Intl.NumberFormat('tr-TR',{style:'currency',currency:'TRY'}).format(value).replace(/ /g,'\u00a0');
export const escape = value => String(value).replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
export function dayLabel(value='2026-11-07') { return new Intl.DateTimeFormat('tr-TR',{weekday:'long',day:'numeric',month:'long',year:'numeric',timeZone:'Europe/Istanbul'}).format(new Date(value+'T12:00:00Z')); }
