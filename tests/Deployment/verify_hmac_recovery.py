"""Historical encrypted SMS archives are accepted only by their pinned original tooling.

The current runtime never needs the legacy tables or HMAC configuration.
"""
import io
from pathlib import Path, PurePosixPath
import re
import stat
import subprocess
import sys
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'deploy'))
import initialize_synthetic as fixture
from verify_update import PRE_SMS_CLEANUP_REVISION, build

INPUTS = ('deploy', 'tests/Deployment', 'src/Server', 'global.json', 'Directory.Build.props', 'dotnet-tools.json')


def verify(options):
    fixture.require(re.fullmatch(r'fr-synthetic-mt-[a-z0-9][a-z0-9-]{0,24}', options.instance), 'Geçersiz tarihsel kabul kimliği.')
    root = fixture.ROOT / '.local/sms-cleanup/legacy' / options.instance
    fixture.no_links(root)
    fixture.require(not root.exists(), 'Tarihsel kabul dizini dolu; üzerine yazılmaz.')
    result = subprocess.run(['git', 'archive', '--format=zip', PRE_SMS_CLEANUP_REVISION, '--', *INPUTS],
                            cwd=fixture.ROOT, capture_output=True, timeout=60)
    fixture.require(result.returncode == 0 and len(result.stdout) <= 16 * 1024**2, 'Sabit tarihsel kaynak arşivi alınamadı.')
    with zipfile.ZipFile(io.BytesIO(result.stdout)) as archive:
        entries = archive.infolist()
        for entry in entries:
            name = PurePosixPath(entry.filename)
            fixture.require(not name.is_absolute() and '\\' not in entry.filename and '..' not in name.parts and
                            not stat.S_ISLNK(entry.external_attr >> 16) and
                            any(entry.filename == prefix or entry.filename.startswith(prefix + '/') or
                                entry.is_dir() and prefix.startswith(entry.filename) for prefix in INPUTS),
                            'Tarihsel kaynak yolu güvenli değil.')
        fixture.require(sum(entry.file_size for entry in entries) <= 32 * 1024**2, 'Tarihsel kaynak boyutu fazla.')
        fixture.private_directory(root)
        for entry in entries:
            target = root / entry.filename
            if entry.is_dir():
                target.mkdir(parents=True, exist_ok=True)
            else:
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(archive.read(entry))
    # Main history keeps the original archive tooling available after a squash merge.
    legacy_image = build(PRE_SMS_CLEANUP_REVISION, root / 'app-image', 'firma-randevu-legacy-archive:' + options.instance)
    commands = [
        ['dotnet', 'restore', 'src/Server/Server.csproj', '--locked-mode'],
        ['dotnet', 'build', 'src/Server/Server.csproj', '--no-restore', '--verbosity', 'quiet'],
        ['dotnet', 'tool', 'restore'],
        [sys.executable, 'tests/Deployment/verify_hmac_recovery.py', '--instance', options.instance,
         '--ports', *map(str, options.ports), '--app-image', legacy_image,
         '--operator-image', options.operator_image, '--postgres-image', options.postgres_image]
    ]
    for index, command in enumerate(commands):
        with (root / ('step-' + str(index) + '.log')).open('wb') as log:
            completed = subprocess.run(command, cwd=root, stdout=log, stderr=subprocess.STDOUT, timeout=1800)
        fixture.require(completed.returncode == 0, 'Sabit tarihsel yedek kabulü başarısız; ayrıntılar yalnız özel fixture logunda.')
    print('Legacy encrypted archive/HMAC/restore acceptance passed with pinned tooling; current runtime and main8080 untouched.', flush=True)


if __name__ == '__main__':
    try:
        verify(fixture.arguments())
    except (RuntimeError, ValueError, OSError, subprocess.TimeoutExpired, zipfile.BadZipFile):
        print('Tarihsel arşiv kabulü başarısız; kaynaklar korunuyor.', file=sys.stderr)
        sys.exit(1)
