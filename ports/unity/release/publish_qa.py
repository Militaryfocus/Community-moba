#!/usr/bin/env python3
"""Publish a previously accepted Arena QA APK to its dedicated unlisted feed.

Run under a restricted publishing account. Never reads or writes production
MOBLG APK locations. Nginx is configured separately by the server owner.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import tempfile

PACKAGE = "ru.moblg.arena.unityqa"
ORIGIN = "https://moblg.ru/arena-updates/"
HEX32 = re.compile(r"[0-9a-f]{32}\Z")
HEX40 = re.compile(r"[0-9a-f]{40}\Z")
HEX64 = re.compile(r"[0-9a-f]{64}\Z")
VERSION = re.compile(r"[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,10}\Z")
MAX_BYTES = 512 * 1024 * 1024


def digest(path):
    h = hashlib.sha256()
    size = 0
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b""):
            size += len(chunk)
            if size > MAX_BYTES:
                raise ValueError("APK exceeds allowed size")
            h.update(chunk)
    return size, h.hexdigest()


def verified_meta(apk, aapt, apksigner, expected_cert, download_only=False):
    badging = subprocess.run([str(aapt), "dump", "badging", str(apk)],
                             check=True, capture_output=True, text=True, timeout=60).stdout
    package = re.search(r"^package: name='([^']+)' versionCode='([0-9]+)' versionName='([^']+)'",
                        badging, re.M)
    arch = re.search(r"^native-code:\s*(.+)$", badging, re.M)
    if not package or package.group(1) != PACKAGE or not arch or arch.group(1).strip() != "'arm64-v8a'":
        raise ValueError("Expected standalone ARM64 Arena QA package")
    version_code = int(package.group(2))
    version_name = package.group(3)
    valid_name = VERSION.fullmatch(version_name) or (
        download_only and re.fullmatch(r"[A-Za-z0-9._+-]{1,48}", version_name))
    if not 1 <= version_code <= 2100000000 or not valid_name:
        raise ValueError("Invalid version; requires an updater-capable versioned APK")
    result = subprocess.run([str(apksigner), "verify", "--print-certs", str(apk)],
                            check=True, capture_output=True, text=True, timeout=120).stdout
    certs = re.findall(r"^Signer #[0-9]+ certificate SHA-256 digest:\s*([0-9a-fA-F]+)\s*$",
                       result, re.M)
    if [v.lower() for v in certs] != [expected_cert]:
        raise ValueError("APK signing certificate differs from trusted QA signer")
    return version_code, version_name


def replace_manifest(directory, data):
    fd, filename = tempfile.mkstemp(prefix=".manifest-", dir=directory)
    try:
        with os.fdopen(fd, "wb") as stream:
            stream.write((json.dumps(data, ensure_ascii=False, sort_keys=True) + "\n").encode())
            stream.flush()
            os.fsync(stream.fileno())
        os.chmod(filename, 0o640)
        os.replace(filename, directory / "manifest.json")
        fd = os.open(directory, os.O_RDONLY | os.O_DIRECTORY)
        try:
            os.fsync(fd)
        finally:
            os.close(fd)
    finally:
        if os.path.exists(filename):
            os.unlink(filename)


def publish(source_dir, output_root, token, commit, expected_hash, expected_cert, aapt, apksigner,
            download_only=False):
    if (not HEX32.fullmatch(token) or not HEX40.fullmatch(commit) or
            not HEX64.fullmatch(expected_hash) or not HEX64.fullmatch(expected_cert)):
        raise ValueError("Invalid channel, commit or pinned checksum")
    source_dir = source_dir.resolve(strict=True)
    output_root = output_root.resolve(strict=True)
    # Exact filename from the administrator's Arena Unity QA build worker.
    source = source_dir / ("Arena-Rubezha-Unity-Skirmish-QA-" + commit[:12] + ".apk")
    if source.is_symlink() or not stat.S_ISREG(source.stat().st_mode):
        raise ValueError("Invalid QA source APK")
    directory = output_root / token
    if directory.is_symlink() or not directory.is_dir():
        raise ValueError("Channel directory must be pre-created by administrator")
    # Copy to a temporary regular file, then verify the exact bytes that will
    # be exposed. Nothing can change the live manifest until all checks pass.
    fd, tmp_name = tempfile.mkstemp(prefix=".arena-", suffix=".apk", dir=directory)
    staged = Path(tmp_name)
    try:
        with os.fdopen(fd, "wb") as target, source.open("rb") as original:
            total = 0
            for chunk in iter(lambda: original.read(1024 * 1024), b""):
                total += len(chunk)
                if total > MAX_BYTES:
                    raise ValueError("QA APK exceeds allowed size")
                target.write(chunk)
            target.flush()
            os.fsync(target.fileno())
        size, checksum = digest(staged)
        if size == 0 or checksum != expected_hash:
            raise ValueError("QA APK checksum differs from accepted build")
        version_code, version_name = verified_meta(staged, aapt, apksigner, expected_cert, download_only)
        name = f"arena-qa-{version_code}-{commit[:12]}.apk"
        metadata = dict(schema=1, packageId=PACKAGE, versionCode=version_code,
                        versionName=version_name, commit=commit, size=size,
                        sha256=checksum, apk=name)
        current_path = directory / "manifest.json"
        if current_path.is_symlink():
            raise ValueError("Unexpected manifest symlink")
        if not download_only and current_path.exists():
            current = json.loads(current_path.read_text(encoding="utf-8"))
            if current.get("packageId") != PACKAGE or current.get("schema") != 1:
                raise ValueError("Existing manifest is not Arena QA")
            if version_code < current["versionCode"] or (
                    version_code == current["versionCode"] and current != metadata):
                raise ValueError("Refusing non-monotonic or conflicting versionCode")
        destination = directory / name
        if destination.is_symlink():
            raise ValueError("Unexpected destination symlink")
        if destination.exists():
            if digest(destination) != (size, checksum):
                raise ValueError("Refusing to overwrite an immutable version")
        else:
            os.chmod(staged, 0o640)
            # Link atomically; unlike replace, cannot obscure an existing APK.
            os.link(staged, destination)
        if not download_only:
            replace_manifest(directory, metadata)
        return metadata
    finally:
        staged.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-dir", type=Path, required=True)
    parser.add_argument("--output-root", type=Path, required=True)
    parser.add_argument("--channel-token-file", type=Path, required=True,
                        help="read-only administrator-configured unlisted token; never printed")
    parser.add_argument("--trusted-cert-file", type=Path, required=True,
                        help="trusted SHA-256 signing certificate digest, not a private key")
    parser.add_argument("--commit", required=True)
    parser.add_argument("--sha256", required=True, help="accepted build's full APK hash")
    parser.add_argument("--download-only", action="store_true",
                        help="Expose a verified older QA APK, without touching the live update manifest.")
    parser.add_argument("--aapt", type=Path, required=True)
    parser.add_argument("--apksigner", type=Path, required=True)
    args = parser.parse_args()
    # Protect the manifest from concurrent publications; lock is separate
    # from files served by Nginx and held through the complete transaction.
    import fcntl
    root = args.output_root.resolve(strict=True)
    lock = os.open(root / ".publish.lock", os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    try:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        result = publish(args.source_dir, root, args.channel_token_file.read_text().strip(),
                         args.commit, args.sha256, args.trusted_cert_file.read_text().strip().lower(),
                         args.aapt.resolve(strict=True), args.apksigner.resolve(strict=True), args.download_only)
        # Never log the token itself. The private URL can be formed by the
        # authorized owner from the token and the returned immutable APK name.
        print("ARENA_QA_PUBLISHED " + json.dumps(result, sort_keys=True))
    finally:
        os.close(lock)


if __name__ == "__main__":
    main()
