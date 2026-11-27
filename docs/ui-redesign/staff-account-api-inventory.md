# Çalışan Hesapları Paket 6 — API rota envanteri

ASP.NET Core tarafından kaydedilen API ve sağlık rotalarının yetki metadatası. Ürün tabanı `761018a6d0b9956bbf6fdee52174b5f631c94df8`. Bir işleyicinin imza, CSRF, davet kodu ve randevu nesnesi denetimleri ayrıca kaynakta incelendi.

Toplam kayıtlı rota/işleyici sayısı **112**. Ayrı operatör uygulaması bu döküme dahil değildir.

- **Owner** politikası rol ve MFA doğrulamasını birlikte uygular.
- **ReadAppointments, ReadPersonnel, ReadServices ve CreateAppointment** Owner veya MFA ve ilgili izinleri taşıyan Staff içindir.
- **Satır içi politika** randevu durum ve taşıma işlemlerinde ilgili izinleri denetler. `move-staff` atama izni gerektirir. `/api/auth/me` yalnız Owner veya Staff rollerini kabul eder.
- **Kimlik/halka açık giriş** satırları işleyiciye özgü sınırları kullanır. Davet ve özel rezervasyon bağlantıları süreli kanıta, WhatsApp webhook geçerli imzaya tabidir.

| Yöntem | Rota | Kayıtlı yetki |
| --- | --- | --- |
| — | `/api/{**path}` | İşleyiciye özgü veya halka açık |
| GET | `/api/appointments/` | ReadAppointments |
| POST | `/api/appointments/` | CreateAppointment |
| GET | `/api/appointments/{id:guid}` | ReadAppointments |
| POST | `/api/appointments/{id:guid}/cancel` | Varsayılan kimlik doğrulaması, Satır içi politika |
| POST | `/api/appointments/{id:guid}/complete` | Varsayılan kimlik doğrulaması, Satır içi politika |
| POST | `/api/appointments/{id:guid}/confirm` | Varsayılan kimlik doğrulaması, Satır içi politika |
| POST | `/api/appointments/{id:guid}/move` | Varsayılan kimlik doğrulaması, Satır içi politika |
| GET | `/api/appointments/{id:guid}/move-availability` | Varsayılan kimlik doğrulaması, Satır içi politika |
| GET | `/api/appointments/{id:guid}/move-staff` | Varsayılan kimlik doğrulaması, Satır içi politika |
| POST | `/api/appointments/{id:guid}/no-show` | Varsayılan kimlik doğrulaması, Satır içi politika |
| GET | `/api/appointments/{id:guid}/reminder` | Owner |
| POST | `/api/appointments/{id:guid}/reminder/disable` | Owner |
| GET | `/api/appointments/availability` | CreateAppointment |
| GET | `/api/appointments/creation-services` | CreateAppointment |
| GET | `/api/appointments/creation-services/{id:guid}` | CreateAppointment |
| GET | `/api/appointments/creation-staff` | CreateAppointment |
| GET | `/api/appointments/export` | Owner |
| POST | `/api/appointments/pending` | Owner |
| GET | `/api/appointments/staff-filter` | ReadAppointments |
| GET | `/api/appointments/week` | ReadAppointments |
| GET | `/api/audit-log/` | Owner |
| POST | `/api/auth/change-password` | PasswordChange |
| GET | `/api/auth/csrf` | İşleyiciye özgü veya halka açık |
| POST | `/api/auth/login` | İşleyiciye özgü veya halka açık |
| POST | `/api/auth/logout` | Anonim giriş |
| GET | `/api/auth/me` | Varsayılan kimlik doğrulaması, Satır içi politika |
| POST | `/api/auth/mfa/enable` | OwnMfaSetup |
| POST | `/api/auth/mfa/login` | İşleyiciye özgü veya halka açık |
| GET | `/api/auth/mfa/recovery-codes` | OwnMfaRecoveryCodes |
| POST | `/api/auth/mfa/recovery-codes` | OwnMfaRecoveryCodes |
| POST | `/api/auth/mfa/recovery-login` | İşleyiciye özgü veya halka açık |
| POST | `/api/auth/mfa/setup` | OwnMfaSetup |
| GET | `/api/auth/password-reset-options` | Anonim giriş |
| POST | `/api/auth/password-reset-request` | Anonim giriş |
| GET | `/api/auth/recovery-email/` | Owner |
| POST | `/api/auth/recovery-email/confirm` | Anonim giriş |
| POST | `/api/auth/recovery-email/request` | Owner |
| POST | `/api/auth/reset-password` | Anonim giriş |
| GET | `/api/booking-policy/` | Owner |
| POST | `/api/booking-policy/` | Owner |
| GET | `/api/business-hours/` | Owner |
| POST | `/api/business-hours/` | Owner |
| GET | `/api/business-hours/breaks` | Owner |
| POST | `/api/business-hours/breaks` | Owner |
| GET | `/api/business-hours/exceptions/{date}` | Owner |
| POST | `/api/business-hours/exceptions/{date}` | Owner |
| POST | `/api/business-hours/exceptions/{date}/remove` | Owner |
| GET | `/api/business-profile/` | Owner |
| POST | `/api/business-profile/` | Owner |
| POST | `/api/public-booking/appointments` | Anonim giriş |
| GET | `/api/public-booking/appointments/{id:guid}` | Anonim giriş |
| POST | `/api/public-booking/appointments/{id:guid}/access` | Anonim giriş |
| POST | `/api/public-booking/appointments/{id:guid}/cancel` | Anonim giriş |
| GET | `/api/public-booking/appointments/{id:guid}/whatsapp-consent/` | Anonim giriş |
| POST | `/api/public-booking/appointments/{id:guid}/whatsapp-consent/` | Anonim giriş |
| POST | `/api/public-booking/appointments/{id:guid}/whatsapp-consent/start` | Anonim giriş |
| GET | `/api/public-booking/availability` | Anonim giriş |
| GET | `/api/public-booking/catalog` | Anonim giriş |
| GET | `/api/public-booking/staff` | Anonim giriş |
| GET | `/api/services/` | ReadServices |
| POST | `/api/services/` | Owner |
| GET | `/api/services/{id:guid}` | ReadServices |
| POST | `/api/services/{id:guid}` | Owner |
| GET | `/api/services/{id:guid}/buffers` | Owner |
| POST | `/api/services/{id:guid}/buffers` | Owner |
| POST | `/api/services/{id:guid}/delete` | Owner |
| POST | `/api/services/{id:guid}/status` | Owner |
| GET | `/api/staff-accounts/` | Owner |
| POST | `/api/staff-accounts/{id:guid}/activate` | Owner |
| POST | `/api/staff-accounts/{id:guid}/deactivate` | Owner |
| POST | `/api/staff-accounts/{id:guid}/permissions` | Owner |
| GET | `/api/staff-invitations/` | Owner |
| POST | `/api/staff-invitations/` | Owner |
| POST | `/api/staff-invitations/{id:guid}/revoke` | Owner |
| POST | `/api/staff-invitations/accept` | Anonim giriş |
| GET | `/api/staff-members/` | ReadPersonnel |
| POST | `/api/staff-members/` | Owner |
| GET | `/api/staff-members/{id:guid}` | ReadPersonnel |
| POST | `/api/staff-members/{id:guid}` | Owner |
| GET | `/api/staff-members/{id:guid}/assigned-services` | ReadPersonnel |
| GET | `/api/staff-members/{id:guid}/breaks` | Owner |
| POST | `/api/staff-members/{id:guid}/breaks` | Owner |
| POST | `/api/staff-members/{id:guid}/delete` | Owner |
| GET | `/api/staff-members/{id:guid}/exceptions/{date}` | Owner |
| POST | `/api/staff-members/{id:guid}/exceptions/{date}` | Owner |
| POST | `/api/staff-members/{id:guid}/exceptions/{date}/remove` | Owner |
| GET | `/api/staff-members/{id:guid}/hours` | ReadPersonnel |
| POST | `/api/staff-members/{id:guid}/hours` | Owner |
| GET | `/api/staff-members/{id:guid}/leave` | Owner |
| POST | `/api/staff-members/{id:guid}/leave` | Owner |
| POST | `/api/staff-members/{id:guid}/leave/{leaveId:guid}` | Owner |
| POST | `/api/staff-members/{id:guid}/leave/{leaveId:guid}/remove` | Owner |
| GET | `/api/staff-members/{id:guid}/services` | Owner |
| POST | `/api/staff-members/{id:guid}/services` | Owner |
| POST | `/api/staff-members/{id:guid}/status` | Owner |
| POST | `/api/staff-password-resets/` | Owner |
| POST | `/api/staff-password-resets/complete` | Anonim giriş |
| GET | `/api/subscription` | Owner |
| GET | `/api/subscription/access` | PasswordChange |
| GET | `/api/whatsapp-reminders/` | Owner |
| POST | `/api/whatsapp-reminders/connect/complete` | Owner |
| POST | `/api/whatsapp-reminders/connect/start` | Owner |
| POST | `/api/whatsapp-reminders/disconnect` | Owner |
| GET | `/api/whatsapp-reminders/history` | Owner |
| POST | `/api/whatsapp-reminders/settings` | Owner |
| GET | `/api/whatsapp-reminders/view/{id:guid}` | Anonim giriş |
| POST | `/api/whatsapp-reminders/view/{id:guid}/revoke` | Anonim giriş |
| GET | `/api/whatsapp-reminders/webhook` | Anonim giriş |
| POST | `/api/whatsapp-reminders/webhook` | Anonim giriş |
| GET | `/health/live` | İşleyiciye özgü veya halka açık |
| GET | `/health/ready` | İşleyiciye özgü veya halka açık |
