import os,sys,hashlib,fcntl,json,subprocess,shutil,tempfile
from pathlib import Path as P
from types import SimpleNamespace
ROOT=P(__file__).resolve().parent
B=ROOT/'ports/unity/offline-bench'
sys.path.insert(0,str(B))
import train_selfplay as sp
check=sp.require
SEED=715023
END=20
PAIRS=5
HOLD=80
STEP=2
II='35314c4dd1cfbb65c9674d8889a4204fe0a76370ebf5cf564accbcf0808f8a0a'
def get(p):return json.loads(p.read_bytes())
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()

def check_file_limits():
    import resource
    soft,hard=resource.getrlimit(resource.RLIMIT_FSIZE)
    check(soft==16*1024**2 and hard==resource.RLIM_INFINITY,'expected LimitFSIZE=16M:infinity')
    check(os.environ.get('ARENA_CORECLR_FSIZE')=='1' and os.access('/usr/bin/prlimit',os.X_OK),
          'missing child file limit configuration')
    print('FSIZE OK: trainer 16 MiB, CoreCLR separate',flush=True)

def safety():
    check_file_limits()
    check(os.geteuid()!=0 and not os.access(ROOT,os.W_OK),'unsafe user')
    for d in ('/home/mlbbapp','/var/www','/run/docker.sock','/var/lib/moba-agent','/srv/arena-qa-updates','/srv/ci','/etc/shadow'):
        check(not os.path.lexists(d), 'unexpected host mount '+d)
    check(set(p.name for p in P('/sys/class/net').iterdir())<={'lo'},'network visible')
    cg=P('/sys/fs/cgroup')/next(x[3:].lstrip('/') for x in P('/proc/self/cgroup').read_text().splitlines() if x.startswith('0::'))
    quota,period=map(int,(cg/'cpu.max').read_text().split())
    check(0<quota<=period,'CPU quota missing')
    for name,lim in [('memory.max',2**30),('memory.swap.max',0),('pids.max',96)]:
        check(0<=int((cg/name).read_text())<=lim,name)
    check(sha(sp.BENCH)=='c824b5de0e742ee09aadf893a0aac5f1b94f05c7356820936485788cb9bcd9af','unexpected simulator')
    print('ISOLATION OK, CPU <= 100%, RAM <= 1 GiB, swap disabled',flush=True)

def pressure(state):
    ram=int(next(x.split()[1] for x in P('/proc/meminfo').read_text().splitlines() if x.startswith('MemAvailable:')))
    load=os.getloadavg()
    disk=shutil.disk_usage(state).free
    print('load=%.2f/%.2f freeRAM=%dMiB freeDisk=%dMiB'%(load[0],load[1],ram//1024,disk//2**20),flush=True)
    return max(load[:2])>=5 or ram<6*1024**2 or disk<15*2**30 or os.statvfs(state).f_favail<50000

def config():
    return SimpleNamespace(seed=SEED,pairs=PAIRS,population=4,picker=True,combat=True,from_combat=True,
                           seen_drafts=B/'combat-history.csv',holdout_pairs=HOLD)
def runtime_check():
    dotnet=os.environ['DOTNET']
    listing=subprocess.run([dotnet,'--list-runtimes'],capture_output=True,text=True,timeout=20)
    check(listing.returncode==0, f'dotnet exit={listing.returncode}: {listing.stderr[-500:]}')
    versions=[row.split() for row in listing.stdout.splitlines()
              if row.startswith('Microsoft.NETCore.App 8.0.')]
    check(versions,'Missing Microsoft.NETCore.App 8')
    _,version,folder=versions[-1]
    core=P(folder.strip('[]'))/version
    print('RUNTIME',version,flush=True)
    for path in [P(dotnet),core/'libcoreclr.so',core/'libhostpolicy.so',
                 core.parents[2]/'host/fxr'/version/'libhostfxr.so']:
        # A later hostfxr can serve a slightly older runtime.
        if path.name=='libhostfxr.so' and not path.is_file():
            candidates=sorted((core.parents[2]/'host/fxr').glob('*/libhostfxr.so'))
            check(candidates,'Missing libhostfxr')
            path=candidates[-1]
        detail=subprocess.run(['/usr/bin/ldd',path],text=True,capture_output=True,timeout=20)
        missing=[s.strip() for s in detail.stdout.splitlines() if 'not found' in s]
        check(detail.returncode==0 and not missing,
              f'ldd {path.name} exit={detail.returncode} missing={missing} {detail.stderr[-300:]}')
    print('NATIVE LINKS OK',flush=True)

def smoke():
    runtime_check()
    with tempfile.TemporaryDirectory() as d:
        a=config()
        a.out=P(d)
        subprocess.run([sys.executable,'-IB',sp.UNITY/'adapt_upgrades.py',sp.DATA/'upgrades.json',a.out/'upgrades.json'],check=True)
        # Trace host loading only during smoke. Never print game data or environment.
        trace=a.out/'host.log'
        env=dict(os.environ)
        try:
            os.environ.update(COREHOST_TRACE='1',COREHOST_TRACEFILE=str(trace),COREHOST_TRACE_VERBOSITY='4')
            sp.prepare_combat(a,{'config':sp.configuration(a),'history':[]})
        except Exception:
            if trace.exists():
                lines=trace.read_text(errors='replace').splitlines()
                for line in lines[-10:]:
                    print('HOST',line[:200],flush=True)
            raise
        finally:
            for k in ('COREHOST_TRACE','COREHOST_TRACEFILE','COREHOST_TRACE_VERBOSITY'):
                if k in env:os.environ[k]=env[k]
                else:os.environ.pop(k,None)
        ref=a.out/'reference.json'
        check(sha(ref)==II,'wrong baseline')
        seed=a.training[0][1]
        rows=sp.run_batch(a.out,('test',ref,ref,[seed],1),True)
        check(all(sp.matchup(r)==a.training[0][0] for r in rows),'wrong drafts')
        print('SMOKE PASS: two mirrored games, training=%s available_holdout=%s'%(len(a.training),len(a.held)),flush=True)

def audit(out):
    cp=out/'checkpoint.json'
    if not cp.is_file():
        check(not out.exists() or not any(out.iterdir()),'missing checkpoint')
        return 0,None
    state=get(cp)
    check(state['config']==sp.configuration(config()),'checkpoint configuration changed')
    history=state['history']
    check(len(history)<=END,'too many generations')
    center=state['config']['initial']
    for g,rec in enumerate(history):
        ids=rec['start']
        scores=[]
        for i in range(5):
            direct,reverse=[sp.parse((out/f'g{g:05d}-{i}{s}.csv').read_text(),ids,PAIRS) for s in ('','-reverse')]
            scores.append(sp.crossed_score(direct,reverse))
            check([list(sp.matchup(r)) for r in direct[::2]]==rec['matchups'],'draft mismatch')
        pick=max(range(5),key=scores.__getitem__)
        center=[center,*sp.mutations(center,4,SEED,g)][pick]
        opp=None if g%3==0 else (g-1 if g%3==1 else g//2-1)
        check(rec['generation']==g and rec['opponent']==opp and rec['weights']==center and
              rec['scores']==list(map(list,scores)) and rec['selected']==pick,'invalid checkpoint')
    frozen=out/'frozen.json'
    if frozen.exists():
        check(len(history)==END and get(frozen)==HOLD,'invalid freeze')
    report=out/'holdout.json'
    if not report.exists():return len(history),None
    check(frozen.is_file() and get(out/'model.json')==sp.model(center) and sha(out/'reference.json')==II,'final model drift')
    result=get(report)
    args=config()
    args.out=out
    sp.prepare_combat(args,state)
    plan=args.held[:HOLD//2]
    ids=[s for _,s in plan]
    check(result['seeds']==ids and len(set(ids))==40,'invalid holdout')
    direct,reverse=[sp.parse((out/f'eval-{ids[0]}-{i}.csv').read_text(),ids,40) for i in (0,1)]
    sp.crossed_score(direct,reverse)
    check([sp.matchup(r) for r in direct[::2]]==[k for k,_ in plan],'holdout draft mismatch')
    computed=sp.evaluate([(direct[i:i+2],reverse[i:i+2]) for i in range(0,80,2)])
    check(all(result[k]==v for k,v in computed.items()) and result['reference_sha256']==II and
          result['model_sha256']==sha(out/'model.json') and result['training_matches']==END*100,'invalid final score')
    return END,computed

def batch(state):
    out=state/'cross-715023'
    n,final=audit(out)
    if final is None:
        target=min(n+STEP,END)
        cmd=[sys.executable,'-B',str(B/'train_selfplay.py'),'--from-combat','--seed',str(SEED),'--population','4',
             '--workers','1','--pairs',str(PAIRS),'--out',str(out),'--generations',str(target),
             '--holdout-pairs',str(HOLD if target==END else 0)]
        if (out/'checkpoint.json').is_file():cmd.append('--resume')
        print('START generation',n,'to',target,flush=True)
        subprocess.run(cmd,check=True)
        n,final=audit(out)
        check(n==target and (final is not None)==(target==END),'incomplete batch')
    status=dict(generations=n,training_matches=100*n,evaluation=final,publication=False)
    sp.write(state/'progress.json',status)
    if final:sp.write(state/'DONE.json',status)
    print('BATCH OK',status,flush=True)

def main(mode):
    check(mode in ('check','train'),'invalid mode')
    state=P(os.environ['STATE_DIRECTORY'])
    with (state/'run.lock').open('a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
        safety()
        if pressure(state):
            check(mode!='check','host busy, retry installation when load falls')
            print('DEFER high load or low RAM/disk',flush=True)
            return
        if mode=='check':
            smoke()
        elif not (state/'DONE.json').exists():
            batch(state)
if __name__=='__main__':main(sys.argv[1])
