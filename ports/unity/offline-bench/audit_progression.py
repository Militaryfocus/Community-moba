"""Reproducible position, tower, and equipment comparisons. No Unity rendering."""
import argparse
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
import csv
import hashlib
import json
import os
from pathlib import Path
import statistics
import subprocess
import sys
import time

STARTS=(77900,83000,88100,93200,98300,103400)

def require(condition,reason):
    if not condition: raise ValueError(reason)

def experiments(section):
    if section in ("release","tower"):
        for seed in STARTS:
            for guard in (0,1):
                for outer in (100,90):
                    yield f"gold-{guard}-{outer}",seed,36,dict(PICKER_DRAFT=1,GOLD_GUARD=guard,OUTER=outer)
    if section in ("release","matchup","baseline"):
        for seed,n in ((117227,96),(159727,48),(175551,48)):
            for pair in ("granit:tikhon","ratibor:tikhon","granit:ratibor","iskra:omela","lada:gorn"):
                support=pair.endswith(":tikhon")
                if not support and seed!=117227: continue
                for ward in ([9,10] if support and section!="baseline" else [9]):
                    yield pair.replace(":","-")+f"-{ward}",seed,n,dict(MATCHUP=pair,WARD=ward,HISTORIC_MATCHUP=1,SIDE_AUDIT=1)
    if section=="shop":
        # Pin every switch. Production now enables all effects, so relying
        # on defaults here would silently make the last three arms identical.
        for name,slots,gear,reforge,adaptive in (
                ("slot3",3,0,0,0), ("slot4",4,0,0,0), ("slot6",6,0,0,0),
                ("gear",3,1,0,0), ("reforge",3,1,1,0), ("adaptive",3,1,1,1),
                ("adaptive6",6,1,1,1)):
            yield name,117227,36,dict(PICKER_DRAFT=1,SLOTS=slots,GEAR=gear,
                                       REFORGE=reforge,ADAPT_SHOP=adaptive,TRAITS="all")
    if section=="probes":
        # Additional observational counters. These overlap earlier samples.
        for pair in ("granit:tikhon","ratibor:tikhon"):
            for ward in (9,10):
                yield pair.replace(":","-")+f"-{ward}",117227,12,dict(MATCHUP=pair,WARD=ward,HISTORIC_MATCHUP=1)
        for guard in (0,1):
            for outer in (100,90):
                yield f"gold-{guard}-{outer}",77900,12,dict(PICKER_DRAFT=1,GOLD_GUARD=guard,OUTER=outer)
        for hero in ("mgla","iskra","omela","strizh","lada","gorn"):
            yield "trait-"+hero,117227,8,dict(PICKER_DRAFT=1,TRAITS=hero)

def run(args,case):
    kind,seed,n,options=case
    stem=args.output/f"{kind}-{seed}"
    log,raw,heroes,shop,done=(stem.with_suffix('.'+ext) for ext in ("log","csv","heroes","shop","done"))
    if done.exists() and done.read_text()==args.fingerprint:return
    settings=dict(BOT_PILOT="opening",PAIRED_ROSTERS=1,LEGACY_ROSTER=1,
                  MAP_LAYOUT=args.root/"ports/unity/Art/Map/arena_three_lane.json",
                  HERO_TELEMETRY=heroes,SHOP_LOG=shop,SIEGE_AUDIT=1,**options)
    env={k:v for k,v in os.environ.items() if not k.startswith("RUBEZH_")}
    env.update({"RUBEZH_"+k:str(v) for k,v in settings.items()})
    start=time.monotonic()
    with raw.open("w") as out,log.open("w") as err:
        subprocess.run(["dotnet",args.dll,args.root/"data/balance",str(n),args.output/"upgrades.json",str(seed)],
                       stdout=out,stderr=err,env=env,cwd=args.root,check=True)
    require(len(list(csv.DictReader(raw.open())))==n,"Incomplete CSV "+str(stem))
    done.write_text(args.fingerprint)
    print(kind,seed,n,round(time.monotonic()-start,1),flush=True)

def mean(values):
    numbers=list(values)
    return round(statistics.mean(numbers),3) if numbers else None

def median(values):
    numbers=list(values)
    return round(statistics.median(numbers),3) if numbers else None

def details(rows):
    # One row per *match*, never impute a minute-15 zero for a shorter game.
    heroes=defaultdict(list)
    bought=defaultdict(list)
    moments=defaultdict(list)
    reasons=Counter()
    siege=defaultdict(list)
    per_seed=defaultdict(Counter)
    for r in rows:
        for hero in r['heroes']:
            heroes[hero['hero']].append(hero)
            if hero['hero']=='tikhon':
                allies=r['blue_roster' if hero['team']=='0' else 'red_roster'].split('|')
                heroes['tikhon+lada' if 'lada' in allies else 'tikhon-lada'].append(hero)
        for tower in r.get('towers_audit',[]):
            siege[tower['team'],tower['route']].append(tower)
        for event in r.get('shop',[]):
            if event['event']=='purchase':
                bought[r['seed'],r['pair_leg'],event['team'],event['hero']].append(event)
                reasons[event['reason']]+=1
            else:
                moments[int(event['tick'])//1800].append(event)
        outcome='timeout' if r['timeout']=='1' else 'first' if r['winner']==r['pair_leg'] else 'second'
        per_seed[r['start']][outcome]+=1
    result={'seeds':per_seed,'per_appearance':{},'towers':{},'purchases':dict(reasons),'minutes':{}}
    for name,samples in heroes.items():
        metrics="kills deaths assists alive_s win hero_damage level total_gold gold building_damage healing shield_absorbed damage_taken control_extension_s guard_prevented heal_self heal_ally self_wards ally_wards timely_wards trait_procs"
        # Older bench builds recorded unreconciled demand, not unused pool.
        if 'ward_outcomes' in samples[0]:metrics+=' unrestored_heal ward_outcomes ward_survivors interrupted_casts'
        output=dict(n=len(samples))
        for field in metrics.split():
            if field in samples[0]:output[field]=mean(float(h[field]) for h in samples)
        result['per_appearance'][name]=output
    for (team,route),samples in siege.items():
        line=dict(n=len(samples),first=sum(int(t['first_tick'])>0 for t in samples))
        for k in ('hero_hp','creep_hp','hero_shield','creep_shield','shield_gold'):
            line[k]=mean(float(s[k]) for s in samples)
        for k in ('jungle_tick','wave_tick'):
            arrivals=[int(s[k])/30 for s in samples if int(s[k])>0]
            line[k+'_observed']=len(arrivals)
            line[k+'_median_s']=median(arrivals)
        for k in ('pressure_ticks','roam_ticks','undefended_ticks'):
            line[k+'_mean_s']=mean(int(s[k])/30 for s in samples)
        if 'first_pressure' in samples[0]:
            line['pressure_observed']=sum(int(t['first_pressure'])>0 for t in samples)
            for k in ('first_defender','roam_defender','jungle_defender'):
                arrived=[(int(t[k])-int(t['first_pressure']))/30 for t in samples if int(t[k])>0]
                line[k+'_observed']=len(arrived)
                line[k+'_median_delay_s']=median(arrived)
        result['towers'][f'attacking_{team}_route_{route}']=line
    for minute,events in moments.items():
        by_match=defaultdict(lambda:[0,0])
        for event in events:
            by_match[event['seed'],event['leg']][int(event['team'])]+=int(event['earned'])
        require(len(events)==10*len(by_match),'Incomplete economy sample')
        outcome={(r['seed'],r['pair_leg']):r for r in rows}
        games=[(scores,outcome[key]) for key,scores in by_match.items()]
        leads=[(scores,r) for scores,r in games if scores[0]!=scores[1] and r['timeout']=='0']
        record=dict(matches=len(games),with_lead_and_core=len(leads),
                    gold_gap=median(abs(a-b) for (a,b),r in games),
                    comebacks=sum(scores[int(r['winner'])]==min(scores) for scores,r in leads),
                    spent=mean(int(e['earned'])-int(e['gold']) for e in events))
        for field in ('owned','available','base_auto','max_hp','speed_bonus','skill_cd_factor'):
            record[field]=mean(float(e[field]) for e in events)
        result['minutes'][minute]=record
    if bought:
        last=[events[-1] for events in bought.values()]
        result['purchase_timing']=dict(heroes=len(last),eligible_heroes=len(rows)*10,
            full=sum(e['owned']==e['slots'] for e in last),
            last_median_s=median(int(e['tick'])/30 for e in last),
            last_after_7min=sum(int(e['tick'])>7*1800 for e in last),
            upgrades_after_7min=sum(int(e['tick'])>7*1800 and int(e['item'])>256 for events in bought.values() for e in events))
    return result

def summarize(args,cases):
    groups=defaultdict(list)
    for kind,seed,n,options in cases:
        stem=args.output/f"{kind}-{seed}"
        done=stem.with_suffix(".done")
        if not done.exists() or done.read_text()!=args.fingerprint:
            if args.partial:continue
            raise ValueError("Missing complete run "+str(stem))
        rows=list(csv.DictReader(stem.with_suffix(".csv").open()))
        require(len(rows)==n and len(rows)%2==0,"Invalid number of paired matches")
        by_key={(r["seed"],r["pair_leg"]):r for r in rows}
        require(len(by_key)==n,"Repeated seed/leg")
        for row in rows:
            row['start']=seed
            row['heroes']=[]
        for line in stem.with_suffix(".log").read_text().splitlines():
            if line.startswith("SIEGE_AUDIT "):
                values=dict(kv.split("=",1) for kv in line.split()[1:])
                row=by_key[values["seed"],values["leg"]]
                row.setdefault("towers_audit",[]).append(values)
                if int(values["first_tick"])>0:row.setdefault("routes",[]).append(int(values["route"]))
                row["shield_gold"]=row.get("shield_gold",0)+float(values["shield_gold"])
        for r in csv.DictReader(stem.with_suffix(".heroes").open()):
            row=by_key[r["seed"],r["pair_leg"]]
            row['heroes'].append(r)
            row["earned"]=row.get("earned",0)+int(r["total_gold"])
            row["cash"]=row.get("cash",0)+int(r["gold"])
        require(all(len(r['heroes'])==10 for r in rows),"Missing hero rows")
        if stem.with_suffix(".shop").exists():
            for event in csv.DictReader(stem.with_suffix(".shop").open()):
                by_key[event['seed'],event['leg']].setdefault('shop',[]).append(event)
        for a,b in zip(rows[::2],rows[1::2]):
            require((a["seed"],a["pair_leg"],a["blue_roster"],a["red_roster"])==
                    (b["seed"],"0",b["red_roster"],b["blue_roster"]) and b["pair_leg"]=="1","Broken mirror")
            if "MATCHUP" in options:
                first,second=options["MATCHUP"].split(":")
                one,two=set(a["blue_roster"].split("|")),set(a["red_roster"].split("|"))
                require(one-two=={first} and two-one=={second} and len(one&two)==4,"Position mismatch")
        groups[kind]+=rows
    results={}
    for kind,rows in groups.items():
        durations=[float(r["duration_s"]) for r in rows]
        first=[float(r["first_tower_s"]) for r in rows if float(r["first_tower_s"])>=0]
        lanes=Counter(tuple(r.get("routes",())) for r in rows)
        pairs=Counter()
        for a,b in zip(rows[::2],rows[1::2]):
            if a["timeout"]=="1" or b["timeout"]=="1":pairs["timeout"]+=1
            elif a["winner"]==b["winner"]:pairs["blue_twice" if a["winner"]=="0" else "red_twice"]+=1
            else:pairs["first_roster_twice" if a["winner"]=="0" else "second_roster_twice"]+=1
        cores=[r for r in rows if r["timeout"]=="0"]
        results[kind]=dict(n=len(rows),timeout=len(rows)-len(cores),
            first_roster_wins=sum(r["winner"]==r["pair_leg"] for r in cores),
            second_roster_wins=sum(r["winner"]!=r["pair_leg"] for r in cores),
            blue_core_wins=sum(r["winner"]=="0" for r in cores),
            median_sec=round(statistics.median(durations),2),under_12m=sum(t<720 for t in durations),
            in_12_18m=sum(720<=t<=1080 for t in durations),first_exp=lanes[0,],first_mid=lanes[1,],first_gold=lanes[2,],
            simultaneous=sum(v for k,v in lanes.items() if len(k)>1),missing=lanes[()],
            mean_first=round(statistics.mean(first),2) if first else None,
            mean_shield_gold=round(statistics.mean(r.get('shield_gold',0) for r in rows),2),
            unspent_pct=round(100*sum(r["cash"] for r in rows)/sum(r["earned"] for r in rows),2),pairs=dict(pairs))
    (args.output/"summary.json").write_text(json.dumps(results,indent=2)+"\n")
    (args.output/"details.json").write_text(json.dumps({kind:details(rows) for kind,rows in groups.items()},indent=2)+"\n")
    print(json.dumps(results,indent=2))

if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("section",choices=("release","tower","matchup","baseline","shop","probes"))
    p.add_argument("output",type=Path)
    p.add_argument("--root",type=Path,default=Path(__file__).resolve().parents[3])
    p.add_argument("--jobs",type=int,default=4)
    p.add_argument("--read",action="store_true")
    p.add_argument("--partial",action="store_true")
    args=p.parse_args()
    args.root=args.root.resolve()
    args.output=args.output.resolve()
    args.output.mkdir(parents=True,exist_ok=True)
    unity=args.root/"ports/unity"
    args.dll=unity/"offline-bench/bin/Release/net8.0/OfflineBench.dll"
    cases=list(experiments(args.section))
    digest=hashlib.sha256()
    for path in [Path(__file__),args.dll,unity/"Art/Map/arena_three_lane.json",unity/"adapt_upgrades.py",*sorted((args.root/"data/balance").glob("*.json"))]:
        digest.update(path.read_bytes())
    args.fingerprint=digest.hexdigest()
    if not args.read:
        subprocess.run([sys.executable,unity/"adapt_upgrades.py",args.root/"data/balance/upgrades.json",
                        args.output/"upgrades.json"],check=True)
        with ThreadPoolExecutor(max_workers=args.jobs) as pool:list(pool.map(lambda case:run(args,case),cases))
    summarize(args,cases)
