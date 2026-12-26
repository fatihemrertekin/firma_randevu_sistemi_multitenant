"""Stage a reviewed Gmail CRL snapshot for the pinned .NET Linux runtime."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import re
import ssl
import subprocess
import tempfile
from urllib.parse import urlsplit
from urllib.request import (
    build_opener, HTTPSHandler, HTTPRedirectHandler, ProxyHandler, Request,
)

MAX_CRL_BYTES = 16 * 1024 * 1024
GMAIL = "smtp.gmail.com"
CRL_HOST = "c.pki.goog"


class RejectRedirects(HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def required(condition, reason):
    if not condition:
        raise ValueError(reason)


def download(url):
    original = urlsplit(url)
    required(
        original.scheme in ("http", "https") and original.netloc == CRL_HOST
        and not original.query and not original.fragment
        and re.fullmatch(r"/[a-zA-Z0-9_-]{1,20}/[a-zA-Z0-9_-]{1,80}\.crl", original.path),
        "Unreviewed CRL endpoint",
    )
    request = Request(f"https://{CRL_HOST}{original.path}")
    client = build_opener(ProxyHandler({}), HTTPSHandler(context=ssl.create_default_context()), RejectRedirects())
    with client.open(request, timeout=15) as stream:
        required(stream.status == 200, "CRL download response")
        body = stream.read(MAX_CRL_BYTES + 1)
    required(0 < len(body) <= MAX_CRL_BYTES, "CRL size out of bounds")
    return body


def openssl(executable, *args):
    run = subprocess.run([executable, *map(str, args)], check=False, capture_output=True, timeout=20)
    required(run.returncode == 0, f"OpenSSL {args[0]} rejected certificate material")
    return run.stdout


def certificate_records(log):
    certificates = re.findall(
        rb"-----BEGIN CERTIFICATE-----\r?\n.*?-----END CERTIFICATE-----", log, flags=re.DOTALL,
    )
    events = [
        json.loads(line.removeprefix("Event=CrlIdentifiersDetermined "))
        for line in log.decode("utf-8-sig").splitlines()
        if line.startswith("Event=CrlIdentifiersDetermined ")
    ]
    certs = list(dict.fromkeys(certificates))
    records = list(dict.fromkeys(tuple(event) for event in events))
    required(3 <= len(certs) <= 5 and len(records) == len(certs) - 1, "Incomplete or changed Gmail chain")
    required(records[0][0] == "CN=smtp.gmail.com", "Unexpected Gmail leaf")
    required(
        len({record[1] for record in records}) == len(records)
        and all(
            len(record) == 3 and re.fullmatch(r"[a-f0-9]{8}\.[a-f0-9]{8}\.crl", record[2])
            for record in records
        ),
        "Invalid version-specific CRL cache keys",
    )
    return certs, records


def crl_times(data):
    fields = dict(line.split("=", 1) for line in data.decode("ascii").splitlines())
    expected = {"lastUpdate", "nextUpdate", "crlNumber"}
    required(set(fields) == expected, "CRL times or number missing")
    values = {
        key: datetime.fromisoformat(fields[key].removesuffix("Z").replace(" ", "T")).replace(tzinfo=timezone.utc)
        for key in ("lastUpdate", "nextUpdate")
    }
    now = datetime.now(timezone.utc)
    required(values["lastUpdate"] <= now < values["nextUpdate"], "CRL is stale or not yet valid")
    return {k: v.isoformat() for k, v in values.items()} | {"number": int(fields["crlNumber"], 16)}


def stage(options):
    certs, records = certificate_records(options.probe.read_bytes())
    required(not options.output.exists(), "Use a new immutable snapshot directory")
    prepared = []
    with tempfile.TemporaryDirectory(prefix="fir6-crl-", dir=options.output.parent) as private:
        work = Path(private)
        chain = []
        for index, cert in enumerate(certs):
            path = work / f"certificate-{index}.pem"
            path.write_bytes(cert + b"\n")
            chain.append(path)
        intermediates = work / "intermediates.pem"
        intermediates.write_bytes(b"\n".join(certs[1:-1]) + b"\n")
        openssl(options.openssl, "verify", "-CAfile", options.app_trust, "-untrusted", intermediates,
                "-purpose", "sslserver", "-verify_hostname", GMAIL, chain[0])
        for index, (_, url, name) in enumerate(records):
            raw, pem = work / "incoming.der", work / "verified.pem"
            raw.write_bytes(download(url))
            openssl(options.openssl, "crl", "-inform", "DER", "-in", raw, "-CAfile", chain[index + 1],
                    "-verify", "-outform", "PEM", "-out", pem)
            fresh = crl_times(openssl(options.openssl, "crl", "-in", pem, "-noout",
                                      "-dateopt", "iso_8601", "-lastupdate", "-nextupdate", "-crlnumber"))
            data = pem.read_bytes()
            prepared.append((name, data, {"cacheName": name, "url": url, **fresh,
                                          "sha256": hashlib.sha256(data).hexdigest()}))
        if options.previous:
            prior = {e["url"]: e for e in json.loads(options.previous.read_text(encoding="utf8"))["entries"]}
            for _, _, metadata in prepared:
                old = prior.get(metadata["url"])
                if old:
                    required(metadata["number"] > old["number"] or
                             metadata["number"] == old["number"] and metadata["sha256"] == old["sha256"],
                             "CRL rollback or conflicting issuer revision")
        cache = work / "snapshot"
        cache.mkdir(mode=0o755)
        for name, content, _ in prepared:
            target = cache / name
            target.write_bytes(content)
            target.chmod(0o444)
        inventory = {"entries": [metadata for _, _, metadata in prepared]}
        (cache / "snapshot.json").write_text(json.dumps(inventory, indent=2), encoding="utf8")
        (cache / "snapshot.json").chmod(0o444)
        cache.chmod(0o755)
        cache.rename(options.output)
    return inventory


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--probe", type=Path, required=True)
    parser.add_argument("--app-trust", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--previous", type=Path)
    parser.add_argument("--openssl", default="openssl")
    args = parser.parse_args()
    print(json.dumps(stage(args), indent=2))
