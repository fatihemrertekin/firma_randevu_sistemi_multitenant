FROM ubuntu:24.04
ENV DEBIAN_FRONTEND=noninteractive
RUN apt-get update && apt-get install -y --no-install-recommends qemu-system-x86 linux-image-virtual initramfs-tools e2fsprogs systemd systemd-sysv docker.io ufw iproute2 iptables nftables python3 openssl dnsutils
LABEL tr.firmarandevu.purpose="fir61-mt-offline-boot"
