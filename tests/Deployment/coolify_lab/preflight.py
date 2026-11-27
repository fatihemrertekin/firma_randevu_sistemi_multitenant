"""Capacity and compatibility checks for a disposable GitHub-hosted Ubuntu runner."""

import hashlib
import json
import os
import platform
import re
import shutil
import socket
import stat
import subprocess
import sys
from pathlib import Path
from urllib.parse import urlencode
from urllib.request import Request, urlopen

VERSION = '4.7.6'
REPOSITORY = 'coollabsio/coolify'
INDEX = 'sha256:95d25ed900d0f0cb6e621c3bade63efdf1df85ba5c63e76ae3c92beba1debb90'
MANIFEST = 'sha256:8af5e005f8d46b50bba8270f770eb4ef11eb2c1cb2d10284a0e1b01aaf6e927f'
CONFIG = 'sha256:f45557f4d552385f548fb0e20599cda09a71f83ecf985d7155a1d77ff149fcff'
COOLIFY = f'docker.io/{REPOSITORY}@{MANIFEST}'
MANAGEMENT_DB = 'postgres:15-alpine@sha256:36dd0a523ce9ab5d4be69d79c116bbfe3af83ed1f708233d491d2884ca7d8a02'
REDIS = 'redis:7-alpine@sha256:e4ee3e03ce8f75471f40937a7c6b2b0e500390b6812fcdf5cb32c01295ded446'
HELPER = 'coollabsio/coolify-helper:1.0.19@sha256:11a52f8341ba02cafbd1e590e1e6064c9825dcced3c2338ebb70459514086aff'
FIRM_DB = 'postgres:18.6-trixie@sha256:e923a22ac074261dd73970c57edf659475bf0497cb9456f17d98ed7cdd3ca913'
PYTHON = 'python:3.12.14-slim-bookworm@sha256:1aaa65a85fda306ffb8b910824d4e93bdce61e212c7e87168123ea3073b41a1a'
TRAEFIK = 'traefik:v3.7.16@sha256:abb2b9c1b132b5b0be40d09c85bf8d3dab2a59fa0eb3aa955ab8be5efbb73de6'
PORTS = (18451, 18452, 18453)
MIN_DISK_MIB = 13 * 1024
ANDROID_SDK = Path('/usr/local/lib/android/sdk')
ANDROID_CLEANUP_TIMEOUT = 300


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def execute(args, *, data=None, timeout=30, env=None):
    result = subprocess.run(args, input=data, capture_output=True, timeout=timeout, env=env)
    if result.returncode:
        # Command arguments, stderr and Docker inspect output may contain fixture secrets.
        raise RuntimeError(f'{Path(args[0]).name} işlemi başarısız ({result.returncode}).')
    return result.stdout


def registry_evidence():
    query = urlencode({'service': 'registry.docker.io', 'scope': f'repository:{REPOSITORY}:pull'})
    with urlopen(f'https://auth.docker.io/token?{query}', timeout=15) as reply:
        token = json.load(reply)['token']

    def get(ref, expected, media):
        url = f'https://registry-1.docker.io/v2/{REPOSITORY}/manifests/{ref}'
        with urlopen(Request(url, headers={'Authorization': f'Bearer {token}', 'Accept': media}), timeout=20) as reply:
            body = reply.read(1024 * 1024)
        require(f'sha256:{hashlib.sha256(body).hexdigest()}' == expected, 'Coolify registry özeti uyuşmuyor.')
        return json.loads(body)

    index = get(VERSION, INDEX, 'application/vnd.oci.image.index.v1+json')
    matches = [row['digest'] for row in index['manifests'] if
               row.get('platform', {}).get('os') == 'linux' and row['platform'].get('architecture') == 'amd64']
    require(matches == [MANIFEST], 'Beklenen linux/amd64 Coolify manifesti yok.')
    manifest = get(MANIFEST, MANIFEST, 'application/vnd.oci.image.manifest.v1+json')
    require(manifest['config']['digest'] == CONFIG, 'Coolify imaj config özeti uyuşmuyor.')
    return dict(version=VERSION, index=INDEX, manifest=MANIFEST, config=CONFIG, platform='linux/amd64')


def hosted_guard():
    require(os.environ.get('GITHUB_ACTIONS') == 'true' and os.environ.get('RUNNER_ENVIRONMENT') == 'github-hosted'
            and os.environ.get('GITHUB_EVENT_NAME') == 'workflow_dispatch' and os.environ.get('GITHUB_REF') == 'refs/heads/main',
            'Yalnız main üzerindeki manuel GitHub-hosted çalışma yetkilidir.')
    require(platform.system() == 'Linux' and platform.machine() == 'x86_64', 'Ubuntu 24.04 x64 gerekli.')
    release = platform.freedesktop_os_release()
    require(release.get('ID') == 'ubuntu' and release.get('VERSION_ID') == '24.04', 'Ubuntu 24.04 x64 gerekli.')
    require(not os.environ.get('DOCKER_HOST') and not os.environ.get('DOCKER_CONTEXT')
            and execute(['docker', 'context', 'show']).strip() == b'default'
            and execute(['docker', 'context', 'inspect', 'default', '--format', '{{.Endpoints.docker.Host}}']).strip()
            == b'unix:///var/run/docker.sock', 'Yerel runner Docker context gerekli.')


def _fresh_runner_guard():
    hosted_guard()
    require(os.environ.get('LAB_MODE') in {'preflight', 'targeted', 'full'}, 'Geçersiz laboratuvar modu.')
    require(not execute(['docker', 'ps', '-aq']).strip(), 'Temiz ve bağımsız Docker motoru gerekli.')
    require(not Path('/data/coolify').exists(), 'Runner üzerinde önceki Coolify kurulumu var.')


def measure():
    memo = dict((key.rstrip(':'), int(value)) for key, value, *_ in
                (line.split() for line in Path('/proc/meminfo').read_text().splitlines()))
    docker_root = Path(execute(['docker', 'info', '--format', '{{.DockerRootDir}}']).decode().strip())
    return dict(cpu=len(os.sched_getaffinity(0)), total_mib=memo['MemTotal'] // 1024,
                available_mib=memo['MemAvailable'] // 1024,
                docker_free_mib=int(execute(['df', '-Pm', str(docker_root)]).splitlines()[-1].split()[3]),
                work_free_mib=shutil.disk_usage(Path.cwd()).free // 2**20)


def enough_compute(report):
    return report['cpu'] >= 2 and report['total_mib'] >= 7000 and report['available_mib'] >= 5120


def disk_mib(report):
    return {key: report[key] for key in ('docker_free_mib', 'work_free_mib')}


def enough(report):
    return enough_compute(report) and min(disk_mib(report).values()) >= MIN_DISK_MIB


def _remove_android_sdk():
    _fresh_runner_guard()
    try:
        sdk = ANDROID_SDK.lstat()
    except FileNotFoundError:
        return 'not_present'
    require(stat.S_ISDIR(sdk.st_mode) and ANDROID_SDK.resolve(strict=True) == ANDROID_SDK,
            'Android SDK sabit gerçek dizin değil. Temizlik durduruldu.')
    for parent in ANDROID_SDK.parents:
        info = parent.lstat()
        require(stat.S_ISDIR(info.st_mode) and info.st_uid == 0 and (info.st_mode & 0o022) == 0,
                'Android SDK üst dizini yazma veya bağlantı sınırını karşılamıyor. Temizlik durduruldu.')

    # Mountinfo also identifies bind mounts that share the same device number.
    mounts = set()
    for line in Path('/proc/self/mountinfo').read_text(encoding='utf-8', errors='surrogateescape').splitlines():
        fields = line.split()
        require(len(fields) >= 10 and '-' in fields[6:], 'Runner dosya sistemi bağları doğrulanamadı.')
        mounts.add(Path(re.sub(r'\\([0-7]{3})', lambda match: chr(int(match[1], 8)), fields[4])))
    root = Path('/')
    sdk_mounts = {path for path in mounts - {root}
                  if path.is_relative_to(ANDROID_SDK) or ANDROID_SDK.is_relative_to(path)}
    require(root in mounts and not sdk_mounts,
            'Android SDK ayrı veya bağlı bir dosya sistemi üzerinde. Temizlik durduruldu.')
    # The privileged watchdog kills and waits for rm itself before Python measures the disk again.
    result = subprocess.run(
        ['sudo', '-n', '/usr/bin/timeout', '--foreground', '--signal=KILL', f'{ANDROID_CLEANUP_TIMEOUT}s',
         '/usr/bin/rm', '-rf', '--one-file-system', '--preserve-root=all', '--', str(ANDROID_SDK)],
        capture_output=True,
    )
    if result.returncode in (124, 137):
        raise RuntimeError(f'Android SDK temizliği zaman aşımı veya zorla sonlandırma nedeniyle durdu '
                           f'({ANDROID_CLEANUP_TIMEOUT} saniye sınırı).')
    require(result.returncode == 0, f'Android SDK temizliği başarısız oldu (çıkış kodu {result.returncode}).')
    require(not os.path.lexists(ANDROID_SDK), 'Android SDK temizliği tamamlanamadı.')
    return 'removed'


def reclaim_disk(report):
    before = disk_mib(report['resources'])
    cleanup = dict(target=str(ANDROID_SDK), status='not_needed', before_mib=before, after_mib=before,
                   gained_mib=dict.fromkeys(before, 0))
    report['disk_cleanup'] = cleanup
    if min(before.values()) >= MIN_DISK_MIB:
        return
    if not enough_compute(report['resources']):
        cleanup['status'] = 'skipped_compute'
        return

    cleanup.update(status='failed', after_mib=None, gained_mib=None)
    try:
        cleanup['status'] = _remove_android_sdk()
    finally:
        report['resources'] = measure()
        after = disk_mib(report['resources'])
        cleanup.update(after_mib=after, gained_mib={key: after[key] - before[key] for key in before})


def main():
    from report import Evidence

    output = Path(os.environ['LAB_EVIDENCE'])
    output.mkdir(mode=0o700, parents=True, exist_ok=True)
    report = dict(mode=os.environ.get('LAB_MODE'), status='Failed')
    Evidence(output, report['mode'])
    try:
        _fresh_runner_guard()
        binaries = ('docker', 'sudo', 'ssh', 'ssh-keygen', 'sshd', 'systemctl', 'openssl', 'df', 'ss')
        if report['mode'] != 'targeted':
            binaries += ('pwsh', 'npm')
        for binary in binaries:
            require(shutil.which(binary), f'Runner aracı eksik ({binary}).')
        execute(['sudo', '-n', 'true'])
        execute(['systemctl', 'is-active', 'docker'])
        execute(['docker', 'compose', 'version'])
        engine = execute(['docker', 'info', '--format', '{{.OSType}}/{{.Architecture}} {{.ServerVersion}}']).decode().split()
        require(len(engine) == 2 and engine[0] == 'linux/x86_64' and re.match(r'\d+\.', engine[1])
                and int(engine[1].split('.')[0]) >= 28,
                'Linux x64 Docker Engine 28 veya sonrası gerekli.')
        report['docker_engine'] = engine[1]
        require(not execute(['ss', '-Hlnt', 'sport = :18422']).strip(), 'Laboratuvar SSH portu kullanımda.')
        if report['mode'] != 'targeted':
            for port in PORTS:
                with socket.socket() as probe:
                    probe.bind(('127.0.0.1', port))
        report['resources'] = measure()
        report['image'] = registry_evidence()
        reclaim_disk(report)
        require(enough(report['resources']), 'Runner için 2 CPU, 7000 MiB toplam RAM, 5120 MiB boş RAM ve 13 GiB boş disk gerekli.')
        report['status'] = 'Passed'
    except (RuntimeError, OSError, ValueError, subprocess.SubprocessError) as error:
        report['reason'] = str(error) if type(error) is RuntimeError else type(error).__name__
    finally:
        (output / 'preflight.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
        (output / 'preflight.md').write_text(f"# Coolify laboratuvar fizibilitesi\n\n{report['status']}\n\n"
                                             f"{report.get('reason', 'Runner ve registry geçerli.')}\n", encoding='utf-8')
    reason = report.get('reason')
    print(f"Preflight: {report['status']}" + (f". {reason}" if reason else ''), flush=True)
    return 0 if report['status'] == 'Passed' else 1


if __name__ == '__main__':
    sys.exit(main())
