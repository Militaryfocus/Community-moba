#!/usr/bin/env python3
"""One-time owner/admin installation of the bounded, unlisted Arena QA feed.

No production APK is changed. Refuse ambiguous nginx configuration and
untrusted inputs. Run only on the MOBLG server with an explicit --apply.
"""
import argparse
import grp
import json
import os
from pathlib import Path
import pwd
import re
import secrets
import time
import stat
import subprocess
import tempfile
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import publish_qa as pub

ASSETS = Path("/var/lib/moba-agent/workspace/assets")
UNITY = Path("/var/lib/moba-agent/.local/share/rubezh-unity/editor/6000.3.31f1/Editor/Data/PlaybackEngines/AndroidPlayer")
OPT = Path("/opt/arena-qa-publisher")
CONFIG = Path("/etc/arena-qa-publisher")
OUTPUT = Path("/srv/arena-qa-updates")
SNIPPET = Path("/etc/nginx/snippets/arena-qa-updates.conf")
UNITS = Path("/etc/systemd/system")
DROPIN = UNITS / "arena-unity-qa.service.d" / "60-arena-update-channel.conf"
ORIGINAL = Path(__file__).resolve().parent


def run(argv, timeout=90, env=None):
    return subprocess.run([str(x) for x in argv], check=True, capture_output=True,
                          text=True, timeout=timeout, env=env, cwd="/").stdout


def root_regular(path):
    if path.is_symlink():
        raise ValueError(f"Unexpected symlink: {path.name}")
    info = path.stat()
    if not stat.S_ISREG(info.st_mode) or info.st_uid != 0 or info.st_mode & 0o022:
        raise ValueError(f"Expected immutable administrator file: {path.name}")


def atomic_write(path, data, mode, uid=0, gid=0):
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, filename = tempfile.mkstemp(prefix=".arena-", dir=path.parent)
    try:
        with os.fdopen(fd, "wb") as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        os.chown(filename, uid, gid)
        os.chmod(filename, mode)
        os.replace(filename, path)
    finally:
        if os.path.exists(filename):
            os.unlink(filename)


def install_new(path, data, mode, uid=0, gid=0):
    # Existing setup belongs to the owner; never overwrite a changed service.
    if path.exists() or path.is_symlink():
        root_regular(path)
        if path.read_bytes() != data:
            raise ValueError(f"Refusing to overwrite existing {path.name}")
    else:
        atomic_write(path, data, mode, uid, gid)


# Nginx tokens cover strings, escapes, comments and syntax outside quotes.
# Offsets permit inserting one include without rewriting the rest of the file.
def tokens(text):
    i = 0
    while i < len(text):
        c = text[i]
        if c.isspace():
            i += 1
            continue
        if c == "#":
            end = text.find("\n", i)
            i = len(text) if end < 0 else end + 1
            continue
        start = i
        if c in "{};":
            i += 1
            yield c, start, i, True
            continue
        if c in ("'", '"'):
            quote = c
            i += 1
            while i < len(text) and text[i] != quote:
                i += 2 if text[i] == "\\" else 1
            if i >= len(text):
                raise ValueError("Unterminated nginx quoted value")
            i += 1
            yield text[start + 1:i - 1], start, i, False
            continue
        while i < len(text) and not text[i].isspace() and text[i] not in "{};#'\"":
            i += 2 if text[i] == "\\" else 1
        if i == start or i > len(text):
            raise ValueError("Unrecognised nginx config syntax")
        yield text[start:i], start, i, False


def https_blocks(text):
    values = list(tokens(text))
    found = []
    for i, (token, _, _, syntax) in enumerate(values[:-1]):
        if syntax or token != "server" or values[i + 1][0] != "{" or not values[i + 1][3]:
            continue
        level = 1
        direct = []
        close = None
        for j in range(i + 2, len(values)):
            v, _, _, syntax = values[j]
            if syntax and v == "{":
                if level == 1:
                    direct.append(("{", True))
                level += 1
            elif syntax and v == "}":
                level -= 1
                if level == 0:
                    close = values[j][1]
                    break
                if level == 1:
                    direct.append(("}", True))
            elif level == 1:
                direct.append((v, syntax))
        if close is None:
            raise ValueError("Unbalanced nginx server block")
        # Clear any location/block declaration tokens; examine direct statements.
        directives, words = [], []
        for v, syntax in direct:
            if syntax and v in ("{", "}"):
                words = []
            elif syntax and v == ";":
                directives.append(words)
                words = []
            else:
                words.append(v)
        names = [name for d in directives if d[:1] == ["server_name"] for name in d[1:]]
        listen = [d[1] for d in directives if d[:1] == ["listen"] and len(d) >= 2]
        ports443 = any(x == "443" or x.endswith(":443") for x in listen)
        if "moblg.ru" in names and ports443:
            if any(d == ["include", str(SNIPPET)] for d in directives):
                found.append((close, True))
            else:
                found.append((close, False))
    return found


def nginx_worker_group(dump):
    # The host can run the packaged nginx account rather than Debian's
    # www-data; use the explicit effective configuration, not an assumption.
    matches = re.findall(r"^\s*user\s+([A-Za-z0-9_-]+)(?:\s+([A-Za-z0-9_-]+))?\s*;", dump, re.M)
    if len(matches) != 1:
        raise ValueError("Expected one explicit nginx worker user")
    user, group = matches[0]
    account = pwd.getpwnam(user)
    gid = grp.getgrnam(group).gr_gid if group else account.pw_gid
    if account.pw_uid == 0 or gid == 0:
        raise ValueError("Refusing root nginx worker identity")
    return gid


def find_nginx_target(dump):
    matches = []
    seen = set()
    for raw in re.findall(r"^# configuration file (/[^\n]+):\s*$", dump, re.M):
        path = Path(raw).resolve(strict=True)
        if path in seen:
            continue
        seen.add(path)
        root_regular(path)
        text = path.read_text(encoding="utf-8")
        for offset, configured in https_blocks(text):
            matches.append((path, text, offset, configured))
    if len(matches) != 1:
        raise ValueError(f"Expected exactly one moblg.ru HTTPS server block, found {len(matches)}")
    return matches[0]


def verify_initial(commit, checksum):
    if not pub.HEX40.fullmatch(commit) or not pub.HEX64.fullmatch(checksum):
        raise ValueError("Invalid initial QA commit/hash")
    source = ASSETS / "unity-qa" / ("Arena-Rubezha-Unity-Skirmish-QA-" + commit[:12] + ".apk")
    if source.is_symlink() or not stat.S_ISREG(source.stat().st_mode):
        raise ValueError("Initial QA APK must be a regular file")
    java = UNITY / "OpenJDK"
    tools = sorted((UNITY / "SDK/build-tools").glob("*/apksigner"),
                   key=lambda p: tuple(int(n) for n in re.findall(r"\d+", p.parent.name)))
    if not tools or not (java / "bin/java").is_file():
        raise ValueError("Unity's installed signing tools not found")
    signer = tools[-1]
    aapt = signer.parent / "aapt"
    if not aapt.is_file():
        raise ValueError("Unity aapt not found")
    env = dict(os.environ, JAVA_HOME=str(java))
    owner = pwd.getpwnam("moba-agent")
    agent = ["/usr/sbin/runuser", "-u", owner.pw_name, "--"]
    # Trust is derived from the exact previously accepted bytes, not a mutable
    # moba-agent file between hash verification and signing verification.
    with tempfile.TemporaryDirectory(prefix="arena-initial-") as directory:
        staged = Path(directory) / "accepted.apk"
        # Read agent-owned content as that user, before checking the pinned bytes.
        with staged.open("wb") as dst:
            with subprocess.Popen(agent + ["/bin/cat", str(source)], stdout=subprocess.PIPE) as proc:
                total = 0
                try:
                    for chunk in iter(lambda: proc.stdout.read(1024 * 1024), b""):
                        total += len(chunk)
                        if total > pub.MAX_BYTES:
                            raise ValueError("Initial QA file exceeds allowed size")
                        dst.write(chunk)
                finally:
                    proc.stdout.close()
                if proc.wait(timeout=30):
                    raise ValueError("Unable to read initial QA file")
        if pub.digest(staged)[1] != checksum:
            raise ValueError("Initial QA APK does not match previously accepted checksum")
        os.chown(directory, 0, owner.pw_gid)
        os.chmod(directory, 0o750)
        os.chown(staged, 0, owner.pw_gid)
        os.chmod(staged, 0o640)
        info = run(agent + ["/usr/bin/env", "JAVA_HOME=" + str(java),
                            str(signer), "verify", "--print-certs", str(staged)], 120, env)
        cert = re.findall(r"^Signer #[0-9]+ certificate SHA-256 digest:\s*([0-9a-fA-F]{64})\s*$", info, re.M)
        if len(cert) != 1:
            raise ValueError("Initial QA APK must have one verified signer")
        badging = run(agent + [str(aapt), "dump", "badging", str(staged)])
        if not re.search(r"^package: name='ru\.moblg\.arena\.unityqa' versionCode='[0-9]+' versionName='[^']+'", badging, re.M):
            raise ValueError("Initial QA APK is not Arena QA")
    return java, aapt, signer, cert[0].lower()


def setup(args):
    if os.geteuid() != 0:
        raise ValueError("Administrator must run this one-time setup")
    owner = pwd.getpwnam("moba-agent").pw_uid
    group = grp.getgrnam("moba-agent").gr_gid
    java, aapt, signer, cert = verify_initial(args.commit, args.sha256)
    # No production modifications are allowed if nginx is currently unhealthy,
    # ambiguous, or the exact site release marker cannot be verified.
    dump = run(["nginx", "-T"])
    webgroup = nginx_worker_group(dump)
    target, old_text, offset, already = find_nginx_target(dump)
    marker_args = ["curl", "--fail", "--silent", "--show-error", "--max-time", "10",
                   "--resolve", "moblg.ru:443:127.0.0.1", "https://moblg.ru/.release-sha"]
    before = run(marker_args).strip()
    if not pub.HEX40.fullmatch(before):
        raise ValueError("Existing HTTPS release marker did not verify")
    if not args.apply:
        print("ARENA_EXPORT_PREFLIGHT_OK (no server changes)")
        return

    for directory in (OPT, CONFIG):
        if directory.is_symlink() or (directory.exists() and not directory.is_dir()):
            raise ValueError("Unsafe existing exporter directory")
        directory.mkdir(parents=True, exist_ok=True)
        if directory.stat().st_uid != 0 or directory.stat().st_mode & 0o022:
            raise ValueError("Exporter files must be administrator-owned")
    # The installer uses a private umask; the unprivileged service must
    # nevertheless be able to traverse the root-owned code directory.
    os.chmod(OPT, 0o755)
    os.chown(CONFIG, 0, group)
    os.chmod(CONFIG, 0o750)
    tokenfile = CONFIG / "channel-token"
    signerfile = CONFIG / "trusted-qa-signer-sha256"
    if tokenfile.exists():
        root_regular(tokenfile)
        if tokenfile.stat().st_mode & 0o007:
            raise ValueError("Existing channel token is world-readable")
        token = tokenfile.read_text().strip()
        if not pub.HEX32.fullmatch(token):
            raise ValueError("Existing channel token invalid")
    else:
        token = secrets.token_hex(16)
        atomic_write(tokenfile, (token + "\n").encode(), 0o640, 0, group)
    install_new(signerfile, (cert + "\n").encode(), 0o640, 0, group)
    envfile = CONFIG / "unity.env"
    install_new(envfile, ("RUBEZH_QA_CHANNEL_TOKEN=" + token + "\n").encode(), 0o640, 0, group)

    if OUTPUT.is_symlink() or (OUTPUT.exists() and not OUTPUT.is_dir()):
        raise ValueError("Invalid export directory")
    OUTPUT.mkdir(parents=True, exist_ok=True)
    if OUTPUT.stat().st_uid != 0 or OUTPUT.stat().st_mode & 0o022:
        raise ValueError("Export root must be protected by administrator")
    os.chown(OUTPUT, 0, webgroup)
    os.chmod(OUTPUT, 0o751)
    channel = OUTPUT / token
    if channel.is_symlink() or (channel.exists() and not channel.is_dir()):
        raise ValueError("Invalid export channel")
    channel.mkdir(exist_ok=True)
    os.chown(channel, owner, webgroup)
    os.chmod(channel, 0o2750)
    lock = OUTPUT / ".publish.lock"
    if not lock.exists() and not lock.is_symlink():
        atomic_write(lock, b"", 0o600, owner, group)
    if lock.is_symlink() or not stat.S_ISREG(lock.stat().st_mode) or lock.stat().st_uid != owner:
        raise ValueError("Refusing unexpected lock file")

    for name in ("publish_qa.py", "queue_worker.py"):
        install_new(OPT / name, (ORIGINAL / name).read_bytes(), 0o755)
    cfg = {
        "queue_dir": str(ASSETS / "unity-qa-control"),
        "source_dir": str(ASSETS / "unity-qa"),
        "output_root": str(OUTPUT),
        "channel_token_file": str(tokenfile),
        "trusted_cert_file": str(signerfile),
        "aapt": str(aapt),
        "apksigner": str(signer),
    }
    install_new(CONFIG / "config.json", (json.dumps(cfg, indent=2) + "\n").encode(), 0o640, 0, group)
    service = (ORIGINAL / "arena-qa-publisher.service.example").read_text().replace(
        "# Set JAVA_HOME to the actual installed Unity AndroidPlayer/OpenJDK.",
        "Environment=JAVA_HOME=" + str(java))
    install_new(UNITS / "arena-qa-publisher.service", service.encode(), 0o644)
    install_new(UNITS / "arena-qa-publisher.timer", (ORIGINAL / "arena-qa-publisher.timer.example").read_bytes(), 0o644)
    install_new(DROPIN, ("[Service]\nEnvironmentFile=" + str(envfile) + "\n").encode(), 0o644)
    install_new(SNIPPET, (ORIGINAL / "arena-updates.nginx.conf.example").read_bytes(), 0o644)

    # Backup the exact active server block before making the one include change.
    if not already:
        original_bytes = old_text.encode()
        info = target.stat()
        if target.read_bytes() != original_bytes:
            raise ValueError("Nginx configuration changed since preflight")
        backup = CONFIG / "nginx-before.conf"
        install_new(backup, original_bytes, 0o600)
        new_text = old_text[:offset] + "    include " + str(SNIPPET) + ";\n" + old_text[offset:]
        atomic_write(target, new_text.encode(), stat.S_IMODE(info.st_mode), info.st_uid, info.st_gid)
        try:
            run(["nginx", "-t"])
            run(["systemctl", "reload", "nginx"])
            if run(marker_args).strip() != before:
                raise ValueError("MOBLG site marker changed during nginx reload")
        except Exception:
            atomic_write(target, original_bytes, stat.S_IMODE(info.st_mode), info.st_uid, info.st_gid)
            run(["nginx", "-t"])
            run(["systemctl", "reload", "nginx"])
            raise
    else:
        run(["nginx", "-t"])
    run(["systemctl", "daemon-reload"])
    run(["systemctl", "enable", "--now", "arena-qa-publisher.timer"])
    # The next Unity QA build receives the token through its existing service;
    # explicitly do not restart an in-progress build service.
    request = ASSETS / "unity-qa-control/publish.txt"
    data = f"download {args.commit} {args.sha256}\n".encode()
    # Queue directory belongs to moba-agent. Write as that user, not root.
    queue_code = """import os,sys,tempfile
from pathlib import Path
p=Path(sys.argv[1])
fd,n=tempfile.mkstemp(prefix=".publish-request-",dir=p.parent)
try:
    with os.fdopen(fd,"wb") as f:
        f.write(sys.argv[2].encode()); f.flush(); os.fsync(f.fileno())
    os.link(n,p)
finally:
    os.unlink(n)
"""
    agent = ["/usr/sbin/runuser", "-u", "moba-agent", "--"]
    run(agent + ["/usr/bin/python3", "-I", "-c", queue_code, str(request), data.decode()])
    run(["systemctl", "start", "arena-qa-publisher.service"], 240)
    path = ASSETS / "unity-qa-control" / ("publish-result-" + args.commit[:16] + ".json")
    for _ in range(60):
        if path.is_file():
            break
        time.sleep(1)
    result = json.loads(run(agent + ["/bin/cat", str(path)]))
    if result.get("status") != "ready" or result.get("metadata", {}).get("sha256") != args.sha256:
        raise ValueError("Download publication not verified")
    # Verify the HTTPS route from this server before returning a link to owner.
    name = result["metadata"]["apk"]
    if not re.fullmatch(r"arena-qa-[0-9]{1,10}-" + args.commit[:12] + r"\.apk", name):
        raise ValueError("Unexpected export filename")
    url = pub.ORIGIN + token + "/" + name
    if result.get("apk_url") != url:
        raise ValueError("Unexpected export URL")
    head = run(["curl", "--fail", "--silent", "--show-error", "--head", "--max-time", "10",
                "--resolve", "moblg.ru:443:127.0.0.1", url])
    size = re.search(r"^content-length:\s*([0-9]+)\s*$", head, re.I | re.M)
    if not size or int(size.group(1)) != result["metadata"]["size"]:
        raise ValueError("HTTPS download size did not verify")
    print("ARENA_EXPORT_READY")
    print(url)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--sha256", required=True)
    parser.add_argument("--apply", action="store_true")
    setup(parser.parse_args())
