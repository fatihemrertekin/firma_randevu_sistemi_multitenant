"""Sanitized acceptance plan and result artifacts."""

import http.client
import json
import re
import subprocess
import time

from preflight import MANIFEST, VERSION

SAFE_ID = re.compile(r"[a-zA-Z0-9][a-zA-Z0-9-]{0,79}\Z")

class Evidence:
    def __init__(self, output, mode='full'):
        self.output = output
        self.mode = mode
        self.rows = {key: dict(id=key, expected=expected, actual='Çalıştırılmadı', status='Not Run',
                               coolify=VERSION, digest=MANIFEST, resources=[], seconds=0)
                     for key, expected in TESTS.items()}
        self.metrics = {}
        self.save()

    def save(self):
        results = list(self.rows.values())
        (self.output / 'results.json').write_text(json.dumps(dict(mode=self.mode, tests=results, resources=self.metrics),
                                                             ensure_ascii=False, indent=2), encoding='utf-8')
        rows = [f"| {r['id']} | {r['expected']} | {r['actual']} | {r['status']} | {r['seconds']} |" for r in results]
        (self.output / 'summary.md').write_text('# Gerçek Coolify laboratuvarı\n\n'
            f'Mod `{self.mode}` · Coolify {VERSION}, `{MANIFEST}`\n\n| Test | Beklenen | Gözlenen | Durum | Saniye |\n'
            '| --- | --- | --- | --- | --- |\n' + '\n'.join(rows) + '\n', encoding='utf-8')

    def test(self, name, action, *resources):
        row = self.rows[name]
        start = time.monotonic()
        row['resources'] = [value for value in resources if SAFE_ID.fullmatch(value)]
        try:
            actual = action()
            row.update(status='Passed', actual=actual if isinstance(actual, str) else row['expected'])
        except (RuntimeError, KeyError, ValueError, OSError, http.client.HTTPException, subprocess.SubprocessError) as error:
            row.update(status='Failed', actual=str(error) if type(error) is RuntimeError else type(error).__name__)
            raise RuntimeError(f'{name} başarısız. Kanıt dosyasını inceleyin.') from None
        finally:
            row['seconds'] = round(time.monotonic() - start, 3)
            self.save()


TESTS = {
    'C01': 'Sentetik Operator PostgreSQL ve Docker imajları hazır',
    'C02': 'Gerçek Coolify, PostgreSQL, Redis ve özel TLS geçidi hazır',
    'D01': 'API kapalı 403', 'D02': 'API açık 200', 'D03': 'Team read sürüm ve sunucu 200',
    'D04': 'Geçersiz token 401', 'D05': 'İptal edilen token 401', 'D06': 'Dar token sürüm 200 ve sunucu 403',
    'D07': 'Yanlış team 404', 'D08': 'Doğru UUID 200', 'D09': 'Bilinmeyen UUID 404',
    'D10': 'Aynı isimli iki sunucuda UUID ayrımı', 'D11': 'Boş resources dizisi',
    'D12': 'Application ve PostgreSQL envanter türleri', 'D13': 'Ham sürüm metni 4.7.6',
    'D14': 'Gerçek JSON alanları, tipleri ve kimlikleri geçerli', 'D15': 'Hassas alanlar Operatör yanıtında yok',
    'D16': 'Güvenilmeyen CA reddedilir', 'D17': 'Yanlış hostname reddedilir',
    'D18': 'Özel güvenilir TLS ile iki okuma üç saniyeden kısa', 'D19': 'Firma ağından API TCP erişimi kapalı',
    'D20': 'Read token yazma, deploy ve silme 403. Durum aynı',
    'E01': 'Her app kendi DB ve ayrı özel ağında', 'E02': 'Çapraz DNS ve IP bağlantıları engelli',
    'E03': 'DB portu yayınlanmamış, yönetim ve proxy ağları ayrık',
    'E04': 'Yanlış DB parolası ve kalıcı marker reddedilir',
    'E05': 'TLS verify-full doğru CA ve DNS ile çalışır, yanlış CA ve hostname reddedilir',
    'E06': 'Runtime DDL reddedilir, migration rolü yalnız kendi DB’sinde DDL yapabilir',
    'E07': 'Coolify restart ve redeploy sonrası ağ, veri ve Data Protection kalıcı',
    'E08': 'Konteyner yeniden oluşturma sonrası ağ, veri ve Data Protection kalıcı',
    'F01': 'MFA, gerçek Operatör düğmesi, doğru UUID ve 4.7.6 ekran kanıtı',
    'F02': 'Operatör yanlış UUID ve TLS hatası gösterir',
    'F03': 'Coolify kapalıyken readiness, dönem, ödeme ve taslak akışı devam eder',
}
