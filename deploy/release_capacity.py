"""Read-only Linux capacity sampling. Writes JSON lines only to stdout."""
import argparse
from datetime import datetime, timezone
import json
from pathlib import Path
import os
import shutil
import time


def snapshot():
    proc = Path("/proc")
    mem = {key: int(value.split()[0]) for key, value in
           (line.split(":", 1) for line in (proc / "meminfo").read_text().splitlines())}
    result = {
        "at": datetime.now(timezone.utc).isoformat(),
        "cpu_count": len(os.sched_getaffinity(0)),
        "load": os.getloadavg(),
        "mem_available_mib": mem["MemAvailable"] // 1024,
        "swap_used_mib": (mem["SwapTotal"] - mem["SwapFree"]) // 1024,
        "root_free_mib": shutil.disk_usage("/").free // 1024**2,
    }
    for resource in ("cpu", "memory", "io"):
        path = proc / "pressure" / resource
        if path.is_file():
            result[f"{resource}_pressure"] = path.read_text().splitlines()
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--samples", type=int, default=1, choices=range(1, 2881), metavar="1..2880")
    parser.add_argument("--interval", type=int, default=30, choices=range(5, 3601), metavar="5..3600")
    args = parser.parse_args()
    for sample in range(args.samples):
        print(json.dumps(snapshot()), flush=True)
        if sample + 1 < args.samples:
            time.sleep(args.interval)
