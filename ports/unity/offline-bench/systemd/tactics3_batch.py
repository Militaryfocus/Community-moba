"""One isolated pilot batch. Install beside /app/ports, outside the mutable state."""
from pathlib import Path
import os
import resource
import sys
from types import SimpleNamespace

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT / "ports/unity/offline-bench"))
import tactics3 as t


def check_limits():
    t.require(os.geteuid() != 0 and not os.access(ROOT, os.W_OK), "Unsafe user")
    for d in ("/var/lib/arena150-train", "/var/www", "/var/lib/moba-agent", "/srv/ci",
              "/home/mlbbapp", "/run/docker.sock", "/srv/arena-qa-updates", "/etc/shadow"):
        t.require(not os.path.lexists(d), "Host path exposed")
    t.require({p.name for p in Path("/sys/class/net").iterdir()} <= {"lo"}, "Network visible")
    t.require(resource.getrlimit(resource.RLIMIT_FSIZE) == (16 << 20, resource.RLIM_INFINITY)
              and os.environ.get("ARENA_CORECLR_FSIZE") == "1", "File limits")
    relative = next(s[3:] for s in Path("/proc/self/cgroup").read_text().splitlines() if s.startswith("0::"))
    group = Path("/sys/fs/cgroup") / relative.lstrip("/")
    quota, period = map(int, (group / "cpu.max").read_text().split())
    t.require(0 < quota <= period, "CPU quota")
    for name, limit in [("memory.max", 1 << 30), ("memory.swap.max", 0), ("pids.max", 96)]:
        t.require(0 <= int((group / name).read_text()) <= limit, name)
    expected = (ROOT / "bench.sha256").read_text().strip()
    t.require(t.digest(t.sp.BENCH.read_bytes()) == expected, "Unexpected OfflineBench build")


if __name__ == "__main__":
    check_limits()
    state = Path(os.environ["STATE_DIRECTORY"]) / "pilot"
    t.run(SimpleNamespace(out=state, matches=10_000, rounds=2, seed=831011,
                          workers=1, history=None, resume=state.exists()))
