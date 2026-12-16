"""Run the socket, real dockerd and firewall acceptance in a disposable offline QEMU guest."""

import argparse
import json
import os
from pathlib import Path
import re
import subprocess
from uuid import uuid4

from verify_mt12_smtp_operations import CONTEXT, ROOT

LABEL = 'tr.firmarandevu.fir61-vm'
RUN = uuid4().hex
TOOL_IMAGE = 'fr-fir61-offline-lab:local'
UNIT = 'firma-randevu-mt-smtp-relay'

BOOT = r"""
set -eu
root=$(mktemp -d /tmp/fir61-root-XXXX)
disk=/tmp/fir61-guest.raw
for dir in usr etc; do cp -a "/$dir" "$root/"; done
for path in bin sbin lib lib64; do if [ -L "/$path" ]; then cp -a "/$path" "$root/"; fi; done
mkdir -p "$root"/{proc,sys,dev,run,tmp,var/tmp,var/lib/docker,var/lib/containerd,fixture}
chmod 1777 "$root/tmp" "$root/var/tmp"
: > "$root/etc/machine-id"
: > "$root/etc/fstab"
ln -sf /proc/mounts "$root/etc/mtab"
ln -sf /lib/systemd/system/multi-user.target "$root/etc/systemd/system/default.target"
mkdir -p "$root/etc/systemd/system/multi-user.target.wants" "$root/etc/docker"
printf '{"storage-driver":"vfs","ip6tables":true}\n' > "$root/etc/docker/daemon.json"
install -m 0644 /tmp/fir61-guest.service "$root/etc/systemd/system/fir61-guest.service"
ln -s ../fir61-guest.service "$root/etc/systemd/system/multi-user.target.wants/fir61-guest.service"
for name in firma-randevu-mt-smtp-relay.socket firma-randevu-mt-smtp-relay.service; do
    install -m 0644 "/tmp/$name" "$root/etc/systemd/system/$name"
done
site="$root/var/lib/firma-randevu-mt-production"
helper="$root/usr/local/libexec/firma-randevu-mt"
install -d -m 0755 "$helper"
install -d -m 0750 -o 0 -g 1654 "$site/smtp-relay"
install -m 0644 /tmp/mt12_smtp_egress.py "$helper/"
install -m 0644 /tmp/verify_mt12_smtp_guest.py "$root/fixture/"
printf 'nameserver 127.0.0.1\n' > "$root/etc/resolv.conf"
printf 'isolated-qemu-no-nic\n' > "$root/fixture/offline-fir61-marker"
if [ "$1" = shutdown ]; then touch "$root/fixture/skip-firewall-rehearsal"; fi
kernel=$(find /boot -type f -name 'vmlinuz-*' -print -quit)
version=${kernel##*/vmlinuz-}
size=$(( $(du -sm "$root" | cut -f1) + 450 ))
truncate -s "${size}M" "$disk"
mke2fs -q -F -t ext4 -d "$root" "$disk"
exec timeout 445 qemu-system-x86_64 -accel tcg,thread=multi -m 1408 -smp 2 -nodefaults -display none -serial stdio -no-reboot -nic none \
  -kernel "$kernel" -initrd "/boot/initrd.img-$version" \
  -append 'root=/dev/vda rw noresume console=ttyS0 systemd.unit=multi-user.target systemd.log_level=warning' \
  -drive "if=virtio,format=raw,file=$disk,cache=unsafe,aio=threads"
"""

GUEST_UNIT = """[Unit]
After=docker.service
Wants=docker.service
[Service]
Type=oneshot
ExecStart=/usr/bin/python3 /fixture/verify_mt12_smtp_guest.py
ExecStopPost=/usr/bin/systemctl --no-block poweroff
StandardOutput=journal+console
StandardError=journal+console
"""

def engine(*args, **kwargs):
    return subprocess.run((*CONTEXT, *args), check=kwargs.pop('check', True), timeout=kwargs.pop('timeout', 45), **kwargs)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--shutdown-only', action='store_true')
    args = parser.parse_args()
    assert not any(os.getenv(key) for key in ('DOCKER_HOST', 'DOCKER_CONTEXT', 'DOCKER_CONFIG'))
    if os.name == 'nt':
        endpoint = engine('context', 'inspect', 'desktop-linux', '--format', '{{.Endpoints.docker.Host}}',
                          capture_output=True).stdout.strip()
        assert endpoint == b'npipe:////./pipe/dockerDesktopLinuxEngine'
    info = engine('image', 'inspect', '--format', '{{.Id}}|{{index .Config.Labels "tr.firmarandevu.purpose"}}',
                  TOOL_IMAGE, capture_output=True).stdout.decode().strip()
    assert re.fullmatch(r'sha256:[a-f0-9]{64}\|fir61-mt-offline-boot', info)
    container = engine('run', '-d', '--rm', '--pull=never', '--network=none', '--cap-drop=ALL', '--cap-add=CHOWN',
                       '--security-opt=no-new-privileges', '--memory', '2304m', '--cpus', '2',
                       '--label', f'{LABEL}={RUN}', '--name', f'fr-fir61-qemu-{RUN}',
                       info.split('|')[0], 'sleep', '560', capture_output=True).stdout.decode().strip()
    assert re.fullmatch(r'[a-f0-9]{64}', container)
    try:
        item, = json.loads(engine('inspect', container, capture_output=True).stdout)
        assert item['Config']['Labels'][LABEL] == RUN and item['HostConfig']['NetworkMode'] == 'none'
        assert not item['Mounts'] and not item['HostConfig']['Privileged']
        (ROOT / '.local').mkdir(exist_ok=True)
        files = {unit: (ROOT / 'deploy/systemd' / unit).read_bytes() for unit in (UNIT + '.socket', UNIT + '.service')}
        for path in ('deploy/mt12_smtp_egress.py', 'tests/Deployment/verify_mt12_smtp_guest.py'):
            files[Path(path).name] = (ROOT / path).read_bytes()
        files['fir61-guest.service'] = GUEST_UNIT.encode()
        for name, data in files.items():
            engine('exec', '-i', container, 'sh', '-ec', 'cat > "/tmp/$1"', 'fixture', name,
                   input=data.replace(b'\r\n', b'\n'))
        mode = 'shutdown' if args.shutdown_only else 'full'
        vm = engine('exec', '-i', container, 'bash', '-s', '--', mode,
                    input=BOOT.encode(), capture_output=True, check=False, timeout=500)
        output = (vm.stdout + vm.stderr).decode(errors='replace').replace('\r', '')
        (ROOT / '.local' / f'fir61-qemu-{mode}-console.txt').write_text(output, encoding='utf-8')
        print('\n'.join(line for line in output.splitlines() if 'FIR61' in line))
        if vm.returncode or 'FIR61 PASS' not in output:
            raise RuntimeError(f'QEMU SMTP kabulü tamamlanmadı. .local/fir61-qemu-{mode}-console.txt kaydına bakın.')
    finally:
        owner = engine('inspect', '--format', '{{index .Config.Labels "' + LABEL + '"}}', container,
                       check=False, capture_output=True).stdout.decode().strip()
        if owner == RUN:
            engine('stop', '-t', '3', container)


if __name__ == '__main__':
    main()
