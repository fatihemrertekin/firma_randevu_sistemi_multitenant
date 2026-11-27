#!/usr/bin/python3 -I
"""Read the IPv4 route of the root-configured PostgreSQL container."""
import ipaddress
import json
from pathlib import Path
import re
import stat
import subprocess
import sys


CONFIG = Path("/etc/firma-randevu/postgres-route.json")
DOCKER = ["/usr/bin/docker", "--host", "unix:///var/run/docker.sock"]
NAME = r"[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}"
CONTAINER_ID = r"[0-9a-f]{64}"


def resolve(config, docker=DOCKER):
    if set(config) != {"container", "network"} or not all(re.fullmatch(NAME, name) for name in config.values()):
        raise ValueError("Invalid Docker target")
    container, network = config["container"], config["network"]
    template = ('{"id":{{json .Id}},"name":{{json .Name}},"running":{{json .State.Running}},'
                '"endpoint":{{json (index .NetworkSettings.Networks ' + json.dumps(network) + ')}}}')
    data = json.loads(subprocess.check_output(
        docker + ["inspect", "--type", "container", "--format", template, "--", container],
        stdin=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=4,
        env={"PATH": "/usr/bin:/bin", "HOME": "/root"}))
    endpoint = data["endpoint"]
    if (data["name"] != "/" + container or data["running"] is not True
            or not re.fullmatch(CONTAINER_ID, data["id"]) or not endpoint
            or not endpoint.get("NetworkID") or not endpoint.get("EndpointID")):
        raise ValueError("Container or network endpoint unavailable")
    address = ipaddress.IPv4Address(endpoint["IPAddress"])
    if not address.is_private or address.is_loopback or address.is_link_local or address.is_reserved or address.is_unspecified:
        raise ValueError("Invalid private Docker address")
    return {"host": container, "address": str(address), "container_id": data["id"]}


if __name__ == "__main__":
    try:
        metadata = CONFIG.lstat()
        if len(sys.argv) != 1 or metadata.st_uid != 0 or not stat.S_ISREG(metadata.st_mode) or metadata.st_mode & 0o077:
            raise ValueError("Root-owned configuration required")
        print(json.dumps(resolve(json.loads(CONFIG.read_bytes()))))
    except (KeyError, OSError, TypeError, ValueError, subprocess.SubprocessError):
        print("PostgreSQL Docker hedefi doğrulanamadı.", file=sys.stderr)
        sys.exit(1)
