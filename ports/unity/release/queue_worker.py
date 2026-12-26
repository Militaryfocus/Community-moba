#!/usr/bin/env python3
"""Administrator-installed bounded QA file exporter.

The request is data only: download|publish FULL_COMMIT_SHA APK_SHA256.
All executable paths, trusted signer and output roots are fixed by root-owned
configuration. No shell is run; no root/production access or network required.
"""
import argparse
import fcntl
import json
import os
from pathlib import Path
import re
import stat
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parent))
import publish_qa as pub

REQUEST = re.compile(r"(download|publish) ([0-9a-f]{40}) ([0-9a-f]{64})\n?\Z")


def trusted_file(path):
    if path.is_symlink():
        raise ValueError("Administrator config may not be a symlink")
    info = path.stat()
    if not stat.S_ISREG(info.st_mode) or info.st_uid != 0 or info.st_mode & 0o022:
        raise ValueError("Config must be a root-owned regular file")
    return path.read_text(encoding="utf-8").strip()


def write_result(queue, commit, result):
    fd, filename = tempfile.mkstemp(prefix=".publish-result-", dir=queue)
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as stream:
            json.dump(result, stream, ensure_ascii=False, sort_keys=True)
            stream.write("\n")
            stream.flush()
            os.fsync(stream.fileno())
        os.chmod(filename, 0o640)
        os.replace(filename, queue / ("publish-result-" + commit[:16] + ".json"))
    finally:
        if os.path.exists(filename):
            os.unlink(filename)


def confirmed_build(queue, source_dir, commit, checksum):
    nonce = commit[:16]
    result = (queue / ("result-" + nonce + ".txt")).read_text(encoding="utf-8")
    log = (queue / ("log-" + nonce + ".txt")).read_text(encoding="utf-8")
    if len(result) > 1024 or len(log) > 128 * 1024:
        raise ValueError("Unexpected QA evidence size")
    expected = str(source_dir / ("Arena-Rubezha-Unity-Skirmish-QA-" + commit[:12] + ".apk"))
    records = set(line.strip() for line in result.splitlines())
    if not {"STATE DONE", "ACTION build", "EXIT 0"} <= records:
        raise ValueError("No successful exact QA build")
    lines = set(line.strip() for line in log.splitlines())
    if checksum + "  " + expected not in lines or "APK READY: " + expected not in lines:
        raise ValueError("QA result does not identify this exact file and checksum")


def run(config_path):
    cfg = json.loads(trusted_file(config_path))
    queue = Path(cfg["queue_dir"]).resolve(strict=True)
    source_dir = Path(cfg["source_dir"]).resolve(strict=True)
    root = Path(cfg["output_root"]).resolve(strict=True)
    token = trusted_file(Path(cfg["channel_token_file"]))
    cert = trusted_file(Path(cfg["trusted_cert_file"])).lower()
    if not pub.HEX32.fullmatch(token) or not pub.HEX64.fullmatch(cert):
        raise ValueError("Invalid administrator channel/signer")
    request = queue / "publish.txt"
    lock = os.open(root / ".publish.lock", os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    pending = None
    try:
        try:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            return
        if not request.exists():
            return
        fd, pending_name = tempfile.mkstemp(prefix=".publish-pending-", dir=queue)
        os.close(fd)
        pending = Path(pending_name)
        os.replace(request, pending)
        fd = os.open(pending, os.O_RDONLY | os.O_NOFOLLOW)
        with os.fdopen(fd, "r", encoding="ascii") as stream:
            if not stat.S_ISREG(os.fstat(stream.fileno()).st_mode):
                raise ValueError("Request is not a regular file")
            data = stream.read(200)
        match = REQUEST.fullmatch(data)
        if not match:
            raise ValueError("Malformed publish request")
        mode, commit, checksum = match.groups()
        try:
            confirmed_build(queue, source_dir, commit, checksum)
            meta = pub.publish(source_dir, root, token, commit, checksum, cert,
                               Path(cfg["aapt"]).resolve(strict=True),
                               Path(cfg["apksigner"]).resolve(strict=True),
                               download_only=(mode == "download"))
            origin = pub.ORIGIN + token + "/"
            value = {"status": "ready", "mode": mode, "metadata": meta,
                     "apk_url": origin + meta["apk"]}
            if mode == "publish":
                value["manifest_url"] = origin + "manifest.json"
            write_result(queue, commit, value)
            # Do not log the unlisted token.
            print("ARENA_EXPORT_READY", commit, mode)
        except Exception as error:
            write_result(queue, commit, {"status": "failed", "error": type(error).__name__})
            raise
    finally:
        if pending is not None:
            pending.unlink(missing_ok=True)
        os.close(lock)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", type=Path, required=True)
    arguments = parser.parse_args()
    run(arguments.config)
