using Rubezh.Preview;
using System.Numerics;
using static Rubezh.Simulation.ArenaFixture;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    private static MatchEconomy.Config RulesForTest()=>new(
        Read<MatchEconomy.EconomyRules>("economy"),Read<MatchEconomy.ProgressionRules>("progression"),
        Read<MatchEconomy.ItemRules>("items"),Read<MatchEconomy.BountyRules>("bounty"));

    private static MatchEconomy Ledger(int count=10,int opening=160)
    {
        var config=RulesForTest();
        config.Economy.starting_gold=opening;
        var shop=new MatchEconomy(config,count);
        for(int i=0;i<count;i++)
        {
            shop.Open(i,"mage",i/5,"iskra");
            shop.AssignMapRole(i,i==4?ArenaRole.Roam:ArenaRole.Mid);
        }
        return shop;
    }

    private static bool Take(MatchEconomy wallet,int id,int i=0)=>wallet.TryBuy(i,id,true,default,default,1);
    private static OfflineSkirmish Arena(string hero="iskra",int side=0,BattlePlan plan=default)=>
        new ArenaFixture(Array.IndexOf(Order,hero),side,practice:false,plan:plan).Match;

    private void Clock(uint tick)
    {
        var idle=new Dictionary<int,Vector2>();
        while(TickIndex<tick)motion.Advance(idle);
    }
    private int Seat(ArenaRole role,int team=0)=>Enumerable.Range(0,PlayerCount).Single(i=>
        motion.HeroAt(i).Spec.Team==team&&PositionRole(i)==role);
    private void Place(int seat,float x=0,float y=0)=>motion.PracticePlace(seat,new(x,y),Vector2.UnitY);
    private void UpgradeTo(int seat,int level)
    {
        Economy!.GrantXp(seat,Economy.XpForLevel(level)-Economy.Xp(seat));
        SyncEconomyHealth(seat);
    }

    internal static void TestEconomy()
    {
        var failures=new List<Exception>();
        void Run(string name,Action test)
        {
            try{test();Console.WriteLine("OK "+name);}
            catch(Exception e){Console.WriteLine("FAIL "+name+" "+e);failures.Add(e);}
        }
        Run("DRF-01/05/06/07 draft=24 plans=72 mirror=169",DraftChecks);
        Run("DRF-02 ranks=15 offers=3",RankChecks);
        Run("DRF-03/04 mana=47,0,35,0 charge=1,2,2,3,0",ReserveChecks);
        Run("ECO-01 passive=1800",PassiveChecks);
        Run("ECO-02/03 lane",()=>Arena().LaneChecks());
        Run("ECO-04 sole vision",()=>Arena().ScoutChecks());
        Run("ECO-05/06 shutdown, gap",KillChecks);
        Run("ECO-07 forecast",()=>Arena().ForecastXpChecks());
        Run("ITM-01/02 purchase",()=>Arena().StoreChecks());
        Run("ITM-03 threats",ThreatChecks);
        Run("ITM-04 burst, shield",()=>Arena().ArmorChecks());
        Run("ITM-05/06 queue, snapshots",PreviewChecks);
        Run("ECO-08 wave transfer",WaveDeals);
        Run("ITM-07 timed reforge",ForgeDeals);
        Run("SHOP_GEOMETRY screens=8 orientations=4 slots=24",LayoutChecks);
        if(failures.Count>0)throw new AggregateException(failures);
        Console.WriteLine("WALLET_CHECKS_OK");
    }

    private static void DraftChecks()
    {
        var all=Enumerable.Range(0,Classes.Length).ToArray();
        int tikhon=Array.IndexOf(Order,"tikhon");
        void Both(int[] roster)
        {
            Expect(roster.Length==10,"draft seats");
            for(int j=0;j<2;j++)
                Expect(roster.Skip(j*5).Take(5).Select(id=>ArenaRoles.ForClass(Classes[id])).Distinct().Count()==5,"vacant");
        }
        foreach(int a in all.Prepend(-1))
        foreach(int b in all.Prepend(-1))
        {
            var result=BattlePlan.ResolveBans(Classes,all,a,b);
            var inverse=BattlePlan.ResolveBans(Classes,all,b,a);
            Expect(result.Pool.SequenceEqual(inverse.Pool)&&result.Conflict==inverse.Conflict,"ban symmetry");
            int pick=result.Pool.Contains(tikhon)?tikhon:result.Pool[0];
            Expect(a==tikhon||b==tikhon||pick==tikhon,"lost Tikhon");
            var roster=ArenaRoles.DraftMatch(Classes,result.Pool,Seed,pick,2);
            Both(roster);
            Expect(roster.All(result.Pool.Contains),"banned hero returned");
            bool conflict=a>=0&&b>=0&&a!=b&&ArenaRoles.ForClass(Classes[a])==ArenaRoles.ForClass(Classes[b])&&
                Classes.Count(x=>ArenaRoles.ForClass(x)==ArenaRoles.ForClass(Classes[a]))==2;
            Expect(conflict==result.Conflict,"dual ban policy");
        }
        int[] missing=all.Where(i=>Classes[i]!="marksman").ToArray();
        var config=RulesForTest();
        foreach(int pick in all)
        for(int side=0;side<2;side++)
        {
            bool refused=false;
            try{ArenaRoles.DraftMatch(Classes,missing,Seed,pick,2);}
            catch(ArgumentException){refused=true;}
            Expect(refused,"vacant role accepted");
            var plan=side==0?default:default(BattlePlan).With(2,1).With(3,2).With(5,2);
            foreach(int level in new[]{1,4,15})
            {
                var scene=new ArenaFixture(pick,side,false,plan:plan);
                var sim=scene.Match;
                Both(scene.Roster);
                Expect(scene.Roster[2]==pick&&sim.HeroKey(0)==Order[pick],"human choice");
                sim.UpgradeTo(0,level);
                sim.Place(0); // No allies, jungle invasion bonus or active field.
                var q=Forecast(plan,config,sim.Upgrades!,Order[pick],Classes[pick],level,sim.attacks[0].Cooldown,
                    sim.motion.HeroAt(0).Spec.MaxHealth);
                Expect(Rough(2/sim.CombatAttributes(0).Rate,q.Seconds),"cycle "+Order[pick]);
                float hit=sim.IncomingDamage(0,100,1-side,1,out _,basic:true);
                Expect(Rough(hit,q.Hit),$"physical {Order[pick]} hit={hit} vs {q.Hit}");
                int blocked=0;
                for(int button=1;button<=3;button++)
                {
                    if(!sim.SkillUnlocked(0,button)||!sim.CanFundSkill(0,button)){blocked=button;break;}
                    sim.PayCast(0,button-1);
                }
                Expect(blocked==q.Blocked&&sim.ResourceKind(0)==q.Pool&&Rough(sim.ResourceAmount(0),q.Left),"reserve");
            }
        }
        var original=Arena("granit");
        int old=original.Seat(ArenaRole.Exp);
        var swap=Arena("granit",plan:default(BattlePlan).With(0,1));
        Expect(swap.PositionRole(0)==ArenaRole.Exp&&swap.PositionRole(old)==ArenaRole.Roam&&
            swap.BattleSpell(0)==7&&swap.BattleSpell(old)==4,"position exchange");
        swap.Clock(1);
        bool refusedSwap=false;
        try{swap.ConfigureMapRoles(50,20,1);}
        catch(InvalidOperationException){refusedSwap=true;}
        Expect(refusedSwap&&swap.PositionRole(0)==ArenaRole.Exp,"late role change");
    }

    private static void RankChecks()
    {
        var paths=new SkillUpgradeState(Read<SkillUpgradeState.Rules>("upgrades"),2,123,true);
        int[][] levels=[[1,3,6,9,11,14],[2,5,7,10,13,15],[4,8,12]];
        for(int lv=1;lv<=15;lv++)
        for(int seat=0;seat<2;seat++)
        {
            if(seat==1&&lv!=4&&lv!=8&&lv!=15)continue;
            uint tick=(uint)(10*lv);
            paths.Advance(seat,lv,tick,"mage",false);
            for(int j=0;j<3;j++)
                Expect(paths.Rank(seat,j)==levels[j].Count(n=>n<=lv)&&
                    paths.UnlockLevel(j)==levels[j][0],"rank schedule");
            while(paths.Pending(seat) is {} option)
            {
                Expect(option.Level==levels[option.Slot][1]&&option.Until==tick+360,"branch deadline");
                Expect(paths.Choose(seat,option.Level,SkillUpgradeState.Choice.Tempo,tick),"branch choice");
                paths.Advance(seat,lv,++tick,"mage",false);
            }
            if(seat==1)for(int j=0;j<3;j++)
                Expect(paths.Chosen(0,j)==paths.Chosen(1,j)&&paths.Rank(0,j)==paths.Rank(1,j),"dropped rank");
        }
    }

    private static void ReserveChecks()
    {
        foreach(var (amount,purple,allowed) in new[]{(47,false,false),(48,false,true),(35,true,false),(36,true,true)})
        {
            var scene=Arena("asteria");
            scene.UpgradeTo(0,4);
            var field=typeof(NeutralObjectives).GetField("purpleUntil",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
            if(purple)((Dictionary<int,uint>)field.GetValue(scene.Neutrals!)!)[0]=100;
            scene.reserves[0].Amount=amount;
            scene.blockActionUntil[0]=1;
            Expect(!scene.TryKitCast(0,1,Vector2.UnitY,default)&&scene.ResourceAmount(0)==amount&&
                scene.rosterKits[0].Ready[1]==0,"controlled cast");
            scene.blockActionUntil[0]=0;
            Expect(scene.TryKitCast(0,1,Vector2.UnitY,default)==allowed&&scene.ResourceAmount(0)==(allowed?0:amount)&&
                (scene.rosterKits[0].Ready[1]>0)==allowed,"mana threshold");
        }
        var outside=Arena("iskra");
        outside.UpgradeTo(0,4);
        Expect(!outside.TryKitCast(0,1,Vector2.UnitY,default)&&outside.ResourceAmount(0)==300&&
            outside.rosterKits[0].Ready[1]==0,"out-of-range cast");
        foreach(string hero in new[]{"gorn","lada"})
        foreach(bool killed in new[]{false,true})
        {
            var s=Arena(hero);s.UpgradeTo(0,4);s.Place(0);
            Expect(s.ResourceAmount(0)==0,"start charges");
            for(int i=1;i<=3;i++)
            {
                s.Clock((uint)i*500);
                Expect(s.TryKitCast(0,0,Vector2.UnitY*.2f,default)&&s.ResourceAmount(0)==i,"charge gain");
                if(i==2){s.PracticeCancel();Expect(s.ResourceAmount(0)==2,"cancel");}
            }
            Expect(Rough(s.ChargePower(0),1.18f),"power");
            if(killed)s.Damage(0,100000,1,pure:true);
            else{s.Clock(2000);Expect(s.TryKitCast(0,0,Vector2.UnitY,default),"spend");}
            Expect(s.ResourceAmount(0)==0&&s.ChargePower(0)==1,"reset charges");
        }
    }

    private static void PassiveChecks()
    {
        var once=Ledger();once.Advance(1800);
        var steps=Ledger();
        for(uint i=1;i<=1800;i++){steps.Advance(i);steps.Advance(i);}
        foreach(var w in new[]{steps,once})
        {
            Expect(w.GoldMilli(0)==262000&&Math.Abs(w.Xp(0)-48)<.001,"income");
            w.GrantXp(0,772);
            Expect(w.Level(0)==4,"xp thresholds");
            w.Freeze();w.Advance(3600);w.GrantMapGold(0,10);w.GrantXp(0,1000);
            Expect(w.GoldMilli(0)==262000&&Math.Abs(w.Xp(0)-820)<.001,"freeze");
        }
    }

    private void LaneChecks()
    {
        var w=Economy!;
        int exp=Seat(ArenaRole.Exp),gold=Seat(ArenaRole.Gold),roam=Seat(ArenaRole.Roam),jungle=Seat(ArenaRole.Jungle);
        void Creep(int finisher=-1)=>CreditEconomyCreep(1,default,finisher,1,1,.65f,.2f);
        void Verify(int i,long g,double xp)=>Expect(w.GoldMilli(i)==160000+g&&Math.Abs(w.Xp(i)-xp)<.001,
            $"lane {i} expected={g} {xp} actual={w.GoldMilli(i)-160000} {w.Xp(i)}");
        Place(exp);Place(gold,9);
        Creep(exp);Verify(exp,10360,14.4);Verify(gold,5460,14.4);
        Creep();Verify(exp,15820,28.8);Verify(gold,10920,28.8);
        Place(gold,9.01f);
        Creep(exp);Verify(exp,29820,52.8);Verify(gold,10920,28.8);
        motion.ResetHero(exp);
        Creep(exp);Verify(exp,43820,52.8);
        Clock(3000);Place(gold);Place(roam,2);Place(jungle,-2);
        Creep(jungle);Verify(gold,24920,52.8);Verify(roam,3500,6);Verify(jungle,0,0);
        motion.ResetHero(gold);motion.ResetHero(roam);
        Creep(jungle);Verify(jungle,7000,12);
        Clock(9000);Creep(jungle);Verify(jungle,21000,36);
        motion.ResetHero(jungle);Place(roam);
        Clock(14399);Creep(roam);Verify(roam,7700,13.2);
        Clock(14400);Creep(roam);Verify(roam,21700,37.2);
    }

    private void ScoutChecks()
    {
        var w=Economy!;
        int scout=Seat(ArenaRole.Roam),enemy=Seat(ArenaRole.Gold,1);
        Place(scout);Place(enemy,1);Clock(300);CreditRoamVision();
        Expect(w.GoldMilli(scout)==161500,"first sole vision");
        foreach(uint tick in new uint[]{301,450,451}){Clock(tick);CreditRoamDamage(scout,enemy);}
        Clock(480);CreditRoamVision();
        motion.ResetHero(enemy);Clock(510);CreditRoamVision();
        Place(enemy,1);Clock(720);CreditRoamVision();
        motion.ResetHero(enemy);Clock(750);CreditRoamVision();
        Place(enemy,1);Clock(780);CreditRoamVision();
        Expect(w.GoldMilli(scout)==166000&&w.Xp(scout)==13,"independent cooldowns");
        int lane=Seat(ArenaRole.Exp);
        Place(lane,1);w.GrantXp(lane,13.4);CreditRoamEscort(780);
        Expect(Math.Abs(w.Xp(scout)-13.4)<.001,"escort cannot overtake");
        w.GrantXp(lane,300);w.GrantXp(scout,206.2);CreditRoamEscort(3600);
        Expect(w.Xp(scout)==220&&w.Level(scout)==2,"escort level cap");
    }

    private static void KillChecks()
    {
        // Keep both parties at level one by isolating the bounty from prior XP.
        var raw=RulesForTest();
        for(int i=1;i<raw.Progression.xp_to_level.Length;i++)raw.Progression.xp_to_level[i]+=1000;
        var fight=new MatchEconomy(raw,10);
        for(int i=0;i<10;i++){fight.Open(i,"mage",i/5);fight.AssignMapRole(i,ArenaRole.Mid);}
        for(int i=0;i<3;i++)fight.GrantHeroKill(5,i);
        fight.GrantMapGold(4,195);
        Expect(fight.Wanted(5),"wanted threshold");
        fight.GrantHeroKill(0,5,new[]{1,1,2});
        Expect(fight.GoldMilli(0)==233125&&fight.Xp(0)==125,"shutdown bounty");
        foreach(int i in new[]{1,2})Expect(fight.GoldMilli(i)==166500&&fight.Xp(i)==62.5,"assist");
        foreach(int delta in new[]{-1,0,1})
        {
            var threshold=Ledger(10,0);
            for(int i=0;i<5;i++)threshold.GrantMapGold(i,i==4?(820000+delta)/1000f:820f);
            for(int i=5;i<10;i++)threshold.GrantMapGold(i,i==5?1250:937.5f);
            Expect(Enumerable.Range(0,5).Sum(i=>threshold.GoldMilli(i))==4100000+delta&&
                Enumerable.Range(5,5).Sum(i=>threshold.GoldMilli(i))==5000000,"exact threshold totals");
            threshold.GrantHeroKill(0,5);
            threshold.Freeze();
            var row=threshold.Settlement(0,0)!.Value;
            long each=delta<=0?670:0;
            Expect(row.Each==each&&row.Allies==5&&row.Personal==0,"18% threshold "+delta);
            for(int i=0;i<5;i++)Expect(threshold.GoldMilli(i)==820000+(i==4?delta:0)+each+(i==0?65000:0),
                "threshold payout "+delta+" seat "+i);
        }
        foreach(bool spent in new[]{false,true})
        {
            var comeback=Ledger(10,0);
            for(int i=0;i<5;i++)comeback.GrantMapGold(i,800);
            for(int i=5;i<10;i++)comeback.GrantMapGold(i,i==5?1250:937.5f);
            if(spent)Expect(Take(comeback,9,5),"purchase before death");
            comeback.GrantHeroKill(0,5);
            Expect(comeback.SettlementCount(0)==0&&comeback.Settlement(0,0)==null,"no live leak");
            comeback.Freeze();
            var row=comeback.Settlement(0,0)!.Value;
            Expect(row.Allies==5&&row.Each==702&&row.Personal==0&&row.LevelGap==0&&row.TeamLevelGap==0&&
                Math.Abs(row.GoldGap-.2)<1e-8,"rebate snapshot");
            for(int i=0;i<5;i++)Expect(comeback.GoldMilli(i)==800702+(i==0?65000:0),"payout");
        }
    }

    private LaneCombat.Creep AddWave(uint birth=1)
    {
        var spawn=new LaneObjectives.WaveSpawn(1,0,Vector2.UnitY,100,1f,1);
        var creep=new LaneCombat.Creep(999,spawn,Read<LaneCombat.CreepData>("creep"),LaneCombat.CreepKind.Melee,
            null,1,1){ReviewWave=birth};
        ((List<LaneCombat.Creep>)Lanes!.Creeps).Add(creep);
        return creep;
    }
    private void ForecastXpChecks()
    {
        var w=Economy!;Place(0);Clock(30);w.GrantXp(0,196);
        Expect(w.RemainingXp(0)==24&&w.PassiveSeconds(0,TickIndex)==30,"passive forecast");
        var c=AddWave();
        var first=VisibleLaneXp(0,1);
        Expect(first.Count==1&&first.Solo==24&&first.Shared==24,"solo forecast");
        Place(Seat(ArenaRole.Exp),2);
        var second=VisibleLaneXp(0,1);
        Expect(Math.Abs(w.RemainingXp(0)-second.Shared-9.6)<.001,"shared forecast");
        c.Position=motion.HeroAt(1).Position;
        Expect(VisibleLaneXp(0,1).Count==0&&VisibleLaneXp(0,2).Count==0,"hidden creep");
        UpgradeTo(0,15);Expect(double.IsInfinity(w.RemainingXp(0)),"max level");
    }

    private void StoreChecks()
    {
        var w=Economy!;int events=0;
        Purchased+=(seat,item,reason)=>{if(seat==0)events++;};
        w.GrantMapGold(0,239);
        Expect(!TryBuyItem(0,9)&&w.Offer(0,9).Missing==1,"missing gold");
        float speed=MoveSpeedBonus(0);
        w.GrantMapGold(0,1);
        Expect(TryBuyItem(0,9)&&!TryBuyItem(0,9)&&events==1&&w.Gold(0)==0&&
            w.OwnedCount(0)==1&&Rough(MoveSpeedBonus(0)-speed,.03f)&&w.TotalGold(0)==400,"boots");
        w.GrantMapGold(0,4000);
        Expect(!TryBuyItem(0,9)&&!TryBuyItem(0,999)&&events==1,"duplicate and invalid item");
        hp[0]=0;
        Expect(!TryBuyItem(0,6)&&w.Gold(0)==4000,"died before confirmation");
        var smith=Ledger(1,610+570+430+420);
        Expect(Take(smith,6)&&Take(smith,4)&&!Take(smith,262)&&Take(smith,7)&&Take(smith,262)&&
            smith.EquipmentAt(0,0)==262&&smith.Bonus(0).Hp==40&&smith.Gold(0)==0,"forge base stats");
        smith.GrantMapGold(0,500);Expect(!Take(smith,260)&&Rough(smith.Traits(0).anti_heal,.4f)&&
            SkillTiming.Ticks(smith.Traits(0).anti_heal_sec)==60,"forge rank");
        var full=Ledger(1,10000);
        for(int i=1;i<=6;i++)Expect(Take(full,i),"fill slots");
        Expect(!Take(full,7)&&Take(full,262)&&full.OwnedCount(0)==6,"full forge");
    }

    private static void ThreatChecks()
    {
        var baseStyle=Ledger(1,5000);
        Expect(baseStyle.BotItem(0,4,4,4,out _)==4&&Take(baseStyle,4)&&baseStyle.BotItem(0,4,4,4,out _)==6,"standard style");
        var assault=Ledger(1,5000);assault.SetShopStyle(0,1);
        Expect(assault.BotItem(0,4,4,4,out _)==4&&Take(assault,4)&&assault.BotItem(0,4,4,4,out _)==3&&
            Take(assault,3)&&assault.BotItem(0,4,4,4,out _)==6&&Take(assault,6)&&
            assault.BotItem(0,4,4,4,out _)==260,"attack style");
        var sim=Arena(plan:default(BattlePlan).With(7,2));
        int mage=sim.Seat(ArenaRole.Mid,1),marks=sim.Seat(ArenaRole.Gold,1),heal=sim.Seat(ArenaRole.Roam,1);
        sim.Place(0);sim.Place(mage,1);sim.Place(marks,2);
        sim.UpgradeTo(mage,4);sim.UpgradeTo(marks,4);
        Expect(sim.ShopDecision(0,out _)==2,"visible tie");
        sim.motion.ResetHero(mage);
        Expect(sim.ShopDecision(0,out _)==5,"hidden mage");
        sim.Place(heal,-1);sim.UpgradeTo(heal,5);
        if(!sim.CanRestoreHealth(heal)){sim.Economy!.GrantMapGold(heal,480);Expect(Take(sim.Economy!,1,heal),"sustain");}
        Expect(sim.ShopDecision(0,out _)==6,"healer");
        sim.hp[heal]=0;
        Expect(sim.ShopDecision(0,out _)==5,"dead threat");
    }

    private void ArmorChecks()
    {
        var w=Ledger(1,1000);Expect(Take(w,7),"helmet");
        Expect(w.Traits(0).Taken(99,1000,false,default)==99&&w.Traits(0).Taken(100,1000,false,default)==94,"burst");
        var defense=new MatchEconomy.Effects{armor=100};
        Expect(Rough(defense.Taken(130,1000,false,new MatchEconomy.Effects{percent_pierce=.5f,flat_pierce=20}),100),"pierce");
        Economy!.GrantMapGold(0,3000);
        foreach(int item in new[]{3,1,6})Expect(TryBuyItem(0,item),"combat gear");
        shields[1]=105;shieldUntil[1]=100;
        float before=hp[1],attacker=hp[0]-=50;
        Damage(1,100,0,source:0,basic:true,pure:true);
        Expect(shields[1]==0&&hp[1]==before&&hp[0]==attacker&&progress[1].WoundUntil==0,"shield only");
        Damage(1,100,0,source:0,basic:true,pure:true);
        Expect(hp[0]>attacker&&progress[1].WoundUntil==60&&Rough(progress[1].AntiHeal,.2f),"health contact");
    }

    private static void PreviewChecks()
    {
        var scene=new ArenaFixture(0,0,false);
        var match=scene.Match;
        var tape=new ReplayTape(Seed,0,scene.Roster,"QA",false);
        match.EnableReplayRecording(tape);match.Economy!.GrantMapGold(0,5000);
        foreach(int id in new[]{6,4,7})Expect(match.TryBuyItem(0,id),"accepted gear");
        var comparison=match.Economy.Compare(0,6,2);
        Expect(tape.ActionCount==3&&comparison!.Current&&match.TryBuyItem(0,262)&&!match.TryBuyItem(0,260)&&
            tape.ActionCount==4&&tape.ActionAt(3).Arg==262&&!comparison.Current,"projection and reforge action");
        var w=Ledger(1,5000);
        var order=new MatchEconomy.Order(w,0,new[]{4,262,9});
        Expect(order.Next()==4&&Take(w,9)&&order.Next()==4&&Take(w,4)&&order.Next()==6&&Take(w,6)&&order.Next()==262,"queue");
        for(uint i=1;i<=300;i++){w.Advance(i);Expect(order.Next()==262&&w.ReforgedItem(0)==0,"automatic forge");}
        Expect(Take(w,260)&&order.Conflict&&order.Next()==0,"conflict");
        order.SkipForge();Expect(order.Next()==0&&!order.Conflict,"skip");
        var live=Ledger(1,610+570+430+500);
        live.AssignMapRole(0,ArenaRole.Jungle);live.CreditJungleStack(0);live.GrantXp(0,820);
        foreach(int item in new[]{4,6,7})Expect(Take(live,item),"copy gear");
        var q=live.Compare(0,6,2)!;
        Expect(q.Current&&live.Gold(0)==500&&live.Gold(0)-q.ForgeCost==80&&live.Gold(0)-q.AddCost==5&&
            q.Forge.OwnedCount(0)==3&&q.Add.OwnedCount(0)==4&&q.Forge.ReforgedItem(0)==6&&q.Add.ReforgedItem(0)==0&&
            q.Forge.Level(0)==4&&q.Add.Level(0)==4&&q.Add.JungleStacks(0)==1&&q.Forge.JungleStacks(0)==1,"continuations");
        Expect(Take(live,2)&&!q.Current&&q.Add.Frozen&&q.Forge.Frozen,"stale branches");
    }

    private static void WaveDeals()
    {
        foreach(string variant in new[]{"accept","range","wrong birth","cancel","death","one sided","expired","gap"})
        {
            var s=Arena();
            var w=s.Economy!;
            var rules=w.RoleRules.experiments!;
            Expect(!rules.wave_gift&&!rules.mirror_bans&&!rules.move_reforge,"default experiment off");
            s.BeginPractice(Exercise.Wave,8);
            int junior=s.Seat(ArenaRole.Exp);
            s.UpgradeTo(junior,6);s.Place(junior,2);
            var c=s.AddWave(100);
            Expect(!s.OfferWave(0,junior,1,100),"flag");
            rules.wave_gift=true;
            Expect(!s.OfferWave(0,s.Seat(ArenaRole.Roam),1,100)&&
                !s.OfferWave(s.Seat(ArenaRole.Jungle),junior,1,100),"excluded roles");
            Expect(s.OfferWave(0,junior,1,100)&&!s.AcceptWave(0),"proposal needs partner");
            if(variant=="gap")s.UpgradeTo(junior,7);
            if(variant!="one sided")Expect(s.AcceptWave(junior)==(variant!="gap"),"agreement");
            if(variant=="range")s.Place(junior,10);
            if(variant=="wrong birth")c=s.AddWave(200);
            if(variant=="cancel")s.CancelWaveDeal(junior);
            if(variant=="death"){s.hp[junior]=0;s.AdvanceLabDeals();s.hp[junior]=s.MaxHealth(junior);}
            if(variant=="expired"){c.Health=0;s.AdvanceLabDeals();c=s.AddWave(200);}
            long a=w.GoldMilli(0),b=w.GoldMilli(junior);
            double x=w.Xp(0),y=w.Xp(junior);
            s.CreditEconomyCreep(1,c.Position,0,1,1,.65f,.2f,c);
            bool outOfRange=variant=="range",paid=variant=="accept";
            Expect(w.GoldMilli(0)-a==(outOfRange?14000:paid?5460:10360)&&
                w.GoldMilli(junior)-b==(outOfRange?0:paid?10360:5460)&&
                Math.Abs(w.Xp(0)-x-(outOfRange?24:14.4))<.001&&
                Math.Abs(w.Xp(junior)-y-(outOfRange?0:14.4))<.001,"gift "+variant);
        }
    }

    private static void ForgeDeals()
    {
        foreach(int team in new[]{0,1})
        foreach(string variant in new[]{"complete","leave","hit","death","inventory","cancel"})
        {
            var s=Arena(side:team);
            var w=s.Economy!;
            var rules=w.RoleRules.experiments!;
            s.BeginPractice(Exercise.Dummy,8);
            w.GrantMapGold(0,3000);
            foreach(int id in new[]{6,2,7,262})Expect(s.TryBuyItem(0,id),"prepare paid forge");
            s.motion.ResetHero(0);
            s.Clock(26999);
            Expect(!s.StartForgeMove(0,2),"move off");rules.move_reforge=true;
            Expect(!s.StartForgeMove(0,2),"before minute 15");s.Clock(27000);
            Expect(s.StartForgeMove(0,2)&&!s.StartForgeMove(0,2),"single timer");
            long paid=w.GoldMilli(0);
            for(uint tick=27001;tick<=27150;tick++)
            {
                s.Clock(tick);
                if(tick==27149)
                {
                    if(variant=="leave")s.Place(0);
                    if(variant=="hit")s.Damage(0,1,1-team,pure:true);
                    if(variant=="death")s.hp[0]=0;
                    if(variant=="inventory")Expect(s.TryBuyItem(0,9),"inventory change");
                    if(variant=="cancel")s.CancelForgeMove(0);
                    s.OnHeroDamage(0,1,10,true);
                }
                s.AdvanceLabDeals();
                if(tick<27150)Expect(w.ReforgedItem(0)==6,"early transfer");
            }
            bool done=variant=="complete";
            Expect(w.ReforgedItem(0)==(done?2:6)&&s.MovingUntil(0)==0&&
                Rough(w.Traits(0).anti_heal,done?.2f:.4f)&&w.Traits(0).magic_resist==(done?12:6)&&
                w.GoldMilli(0)==paid-(variant=="inventory"?400000:0),"forge "+variant);
            s.motion.ResetHero(0);s.hp[0]=s.MaxHealth(0);
            Expect(s.StartForgeMove(0,done?6:2)!=done,"one successful attempt only");
            if(done)
            {
                s.OnHeroDamage(0,1,10,true);
                Expect(Rough(s.progress[1].AntiHeal,.4f)&&s.progress[1].WoundUntil==27209,"old wound retained");
                s.Clock(27209);s.OnHeroDamage(0,1,10,true);
                Expect(Rough(s.progress[1].AntiHeal,.2f)&&s.progress[1].WoundUntil==27269,"new wound weaker");
            }
        }
    }

    private static void LayoutChecks()
    {
        var screens=new[]{(0,0,800,600),(40,12,712,680),(0,0,1060,720),(54,22,1164,653),
            (0,0,1280,720),(16,8,1528,688),(96,0,2204,1044),(48,8,2380,1580)};
        foreach(var (x,y,w,h) in screens)
        foreach(bool left in new[]{false,true})
        foreach(bool expanded in new[]{false,true})
        {
            var ui=new FightLayout(x,y,w,h,left,expanded);
            float s=ui.Scale;
            var panel=ShopLayout.Panel(ui);
            var xp=ShopLayout.Experience(ui);
            bool Inside(FightLayout.Box b)=>b.X>=x-.01f&&b.Y>=y-.01f&&b.Right<=x+w+.01f&&b.Bottom<=y+h+.01f;
            Expect(Inside(panel)&&Inside(xp)&&panel.Right<ui.Upgrade.X&&xp.Right<ui.Upgrade.X&&
                xp.X>ui.MapTool(0).Right&&xp.Y>ui.Route(0,3).Bottom&&xp.W>=316*s,"viewport "+w);
            var restore=ShopLayout.Cell(panel,s,0,4,529,57);
            var queue=ShopLayout.Cell(panel,s,1,4,529,57);
            var compare=ShopLayout.Cell(panel,s,1,2,529,57);
            Expect(Inside(restore)&&Inside(queue)&&Inside(compare)&&restore.Right<queue.X&&queue.Right<compare.X&&
                queue.W>=150*s&&compare.W>=310*s&&compare.Bottom<=panel.Bottom,"shop controls "+w);
            Expect(1060*s<=w+.01f&&720*s<=h+.01f,"plan panel bounds");
        }
        var shop=Ledger(1,5000);
        var prefs=new Dictionary<string,string>();
        foreach(string hero in Order)
        for(int slot=0;slot<2;slot++)
        {
            int[] ids=slot==0?[4,262,9]:[6,4,7];
            var key=ShopLayout.Key(hero,slot);
            prefs.Add(key,ShopLayout.Encode(ids));
            var copy=ShopLayout.Load(shop,0,prefs[key],out var restored);
            Expect(copy!=null&&copy.Frozen&&ids.SequenceEqual(restored),"slot roundtrip");
            var pinned=new MatchEconomy.Order(shop,0,restored);
            restored.Clear();
            Expect(pinned.Next()==ids[0],"pinned order held reference");
        }
        foreach(string bad in new[]{"","4,4,6","9999","262","9,262,260","0,6","4,6,9,","4,6,9,1,2,3,7",new string('7',50)})
            Expect(ShopLayout.Load(shop,0,bad,out var ids)==null&&ids.Count==0,"invalid build "+bad);
        Expect(prefs.Count==24&&shop.OwnedCount(0)==0&&shop.Gold(0)==5000,"slot isolation");
    }
}
