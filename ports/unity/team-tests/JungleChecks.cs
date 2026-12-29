using System.Numerics;
using Kind=Rubezh.Simulation.NeutralObjectives.CampKind;
using Phase=Rubezh.Simulation.NeutralObjectives.CampPhase;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    void Nature(uint t)
    {
        Tick(t);Neutrals!.BeginTick(this);Guardian?.BeginTick(this);
    }
    int[] Site(Kind kind,bool far=false)
    {
        var n=Neutrals!;
        int site=Enumerable.Range(0,n.CampSiteCount).First(s=>n.CampSiteKind(s)==kind&&
            (!far||Vector2.Dot(n.CampSitePosition(s),EconomyCore(1))>0));
        return Enumerable.Range(0,n.Monsters.Count).Where(i=>n.MonsterSite(i)==site).ToArray();
    }
    void KillMob(int i,int who)
    {
        var n=Neutrals!;var m=n.Monsters[i];At(who,m.Position);
        Check(n.TryAttackObjective(this,motion.HeroAt(who),m,2,1e5f),"mob "+i);
    }
    void CampPairs()
    {
        Nature(25*30);
        var n=Neutrals!;var pair=Site(Kind.Purple);
        Check(pair.Length==2,"purple pair");
        KillMob(pair[0],0);
        Check(n.Monsters[pair[0]].RespawnAt==0&&n.SeenCampReturn(this,n.MonsterSite(pair[0]))==0,"pair incomplete");
        Nature(40*30);KillMob(pair[1],0);
        int site=n.MonsterSite(pair[0]);
        Check(n.SeenCampReturn(this,site)==140*30,"witnessed");
        foreach(int i in Site(Kind.Small))KillMob(i,0);
        int special=Site(Kind.Special)[0];int before=Economy!.Gold(0);KillMob(special,0);
        Check(Economy.Gold(0)>=before+30,"special gold");
        int small=Site(Kind.Small)[0];
        Check(n.Monsters[small].RespawnAt==88*30&&n.Monsters[special].RespawnAt==115*30,"other respawns");
        motion.ResetHero(0);Nature(45*30);
        var hidden=Site(Kind.Orange,true);
        foreach(int i in hidden)KillMob(i,1);
        Nature(90*30);
        Check(n.SeenCampReturn(this,site)-TickIndex==50*30&&n.SeenCampReturn(this,n.MonsterSite(hidden[0]))==0,"camp memory visibility");
        Nature(125*30);Check(pair.All(i=>!n.Monsters[i].Alive),"dead pair");
        Nature(140*30);Check(pair.All(i=>n.Monsters[i].Phase==Phase.Guard&&n.Monsters[i].Health==n.Monsters[i].MaxHealth&&
            n.Monsters[i].ImpactAt==0&&n.Monsters[i].Position==n.Monsters[i].Home),"full reset");
    }
    void Bite(float degrees)
    {
        Nature(40*30);var n=Neutrals!;
        var m=n.Monsters[Site(Kind.Special)[0]];
        At(0,m.Position+Vector2.UnitX*1.5f);
        Check(n.TryAttackObjective(this,motion.HeroAt(0),m,2,1),"engage");
        n.Fight(this);Check(m.Phase==Phase.Windup,"windup");
        var before=hp[0];var dir=degrees*MathF.PI/180;
        At(0,m.Position+new Vector2(MathF.Cos(dir),MathF.Sin(dir))*(1.4f+motion.HeroAt(0).Spec.BodyRadius));
        Tick(m.ImpactAt);n.Fight(this);
        Check((hp[0]<before)==(degrees<42),"angle "+degrees);
        motion.ResetHero(0);Tick(TickIndex+1);n.Fight(this);Check(m.Phase==Phase.Return,"leash");
        Tick(TickIndex+120);n.Fight(this);Check(m.Phase==Phase.Guard&&m.Health==m.MaxHealth,"restored");
    }
    void Territory()
    {
        var n=Neutrals!;var cfg=n.RetributionRules;
        Vector2? point=null;
        for(int x=2;x<24;x++)for(int y=2;y<24;y++)
        {
            var p=new Vector2(x,y);
            if(Lanes!.InEnemyJungle(0,p,26,2,.5f)&&Lanes.InEnemyJungle(1,-p,26,2,.5f))point=p;
        }
        Check(point.HasValue,"territory");
        At(0,point!.Value);At(1,-point.Value);
        Check(Near(n.InvasionDamageFactor(this,0,8999),1.2)&&Near(n.InvasionDamageFactor(this,1,8999),1.2)&&
            n.InvasionDamageFactor(this,0,9000)==1,"invasion boundary");
        float Lost(int target,bool pure)
        {
            float before=hp[target];
            Damage(target,100,1-motion.HeroAt(target).Spec.Team,source:-1,pure:pure);
            float loss=before-hp[target];hp[target]=before;return loss;
        }
        Tick(8999);
        foreach(int target in new[]{0,1})
            Check(Near(Lost(target,false),120)&&Near(Lost(target,true),100),"invasion regular and pure");
        At(0,new(12,12));Check(n.InvasionDamageFactor(this,0,8999)==1,"lane exclusion");
        Check(Near(Lost(0,false),100),"position at impact");
        At(0,point.Value);Tick(9000);
        foreach(int target in new[]{0,1})
            Check(Near(Lost(target,false),100)&&Near(Lost(target,true),100),"invasion expired");
    }
    void JungleSpell()
    {
        Nature(1800);var n=Neutrals!;int j=Seat(ArenaRole.Jungle);
        Check(Near(n.RetributionDamage(1799),350)&&Near(n.RetributionDamage(1800),420)&&Near(n.RetributionDamage(3600),490),"spell minutes");
        var camp=n.Monsters[Site(Kind.Purple)[0]];At(j,camp.Position);At(1,camp.Position);
        var selection=new CombatTarget(AttackMode.Hero,1);
        for(int i=0;i<4;i++)Economy!.CreditJungleStack(j);
        Check(!TryBattleSpell(j,selection)&&camp.Health==camp.MaxHealth&&SpellReady(j)==0,"four events");
        Economy!.CreditJungleStack(j);var prior=hp[1];
        Check(TryBattleSpell(j,selection)&&SpellReady(j)==TickIndex+1050&&Near(prior-hp[1],20),"five events "+(prior-hp[1]));
    }
    void BuffOwner(bool offer=false,bool interrupted=false)
    {
        if(offer)EnableTeamTrial(TeamTrial.Buff);
        Nature(45*30);var n=Neutrals!;var pair=Site(Kind.Purple);
        int roam=Seat(ArenaRole.Roam),j=Seat(ArenaRole.Jungle);
        KillMob(pair[0],roam);
        var m=n.Monsters[pair[1]];At(j,m.Position);At(roam,m.Position);
        Check(n.LastVisibleBuffMember(this,pair[1]),"last member");
        int gold=Economy!.Gold(j);double xp=Economy.Xp(roam);
        KillMob(pair[1],roam);
        Check(n.PurpleUntil(roam)==120*30&&n.PurpleUntil(j)==0&&Economy.Gold(j)-gold==26&&Near(Economy.Xp(roam)-xp,12.5),"split reward");
        Check(n.RecentSplitAward(this)==(roam,j),"display actual recipients");
        if(!offer)return;
        Check(n.TransferBuff(this,roam,j,Kind.Purple,false),"offer");
        if(interrupted){Tick(45*30+59);Damage(j,10,1,source:1);}
        Tick(45*30+60);
        Check(n.TransferBuff(this,roam,j,Kind.Purple,true)!=interrupted,"accept");
        int owner=interrupted?roam:j;
        Check(n.PurpleUntil(owner)-TickIndex==2190&&n.PurpleUntil(interrupted?j:roam)==0&&
            !n.TransferBuff(this,owner,interrupted?j:roam,Kind.Purple,false),"one transfer");
    }
    void HitRiver(float damage,int hero=0)
    {
        var n=Neutrals!;var target=n.Spirit!;
        At(hero,target.Position);
        Check(n.TryAttackObjective(this,motion.HeroAt(hero),target,4,damage),"hit river");
    }
    void Schedule(bool legacy)
    {
        var n=Neutrals!;
        if(legacy)
        {
            int count=0;
            foreach(uint seconds in new uint[]{120,270,420,480})
            {
                Nature(seconds*30);Check(!n.CoordinatedTurtle&&n.SpiritSpawns==++count&&n.Spirit!.Alive,"legacy date");
                HitRiver(9999);Check(ActiveNeutralShield(0)==120,"legacy shield");
            }
            return;
        }
        foreach(uint seconds in new uint[]{120,250,380})
        {
            Nature(seconds*30-1);Check(n.Spirit?.Alive!=true,"early");
            Nature(seconds*30);Check(n.CoordinatedTurtle&&n.Spirit!.Alive&&Near(n.Spirit.Health,1782),"spawn "+seconds);
            Nature((seconds+10)*30);HitRiver(9999);
        }
        Check(n.SpiritSpawns==3&&n.TurtleFinished,"limit");
    }
    void Deadline(uint hit,bool lethal)
    {
        Nature(3600);Nature(hit*30);HitRiver(5);
        var n=Neutrals!;
        if(lethal)
        {
            Nature(480*30);Nature(483*30);HitRiver(10);
            Nature(485*30);HitRiver(1e5f);
            Check(n.LordForecastAt==605*30&&n.SpiritKills(0)==1,"extended kill");
        }
        else
        {
            uint result=Math.Max(480,hit+5)*30;
            for(uint t=480*30;t<=result;t++)Nature(t);
            Check(n.LordForecastAt==result&&n.TurtleFinished&&n.SpiritKills(0)==0&&Guardian!.Alive,"quiet period "+hit);
        }
    }
    void Trophy(bool escort)
    {
        if(escort)SetupField(4);
        Nature(3600);var n=Neutrals!;
        int dead=Seat(ArenaRole.Gold);hp[dead]=0;
        var team=Enumerable.Range(0,10).Where(i=>motion.HeroAt(i).Spec.Team==0).ToArray();
        int gold=team.Sum(i=>Economy!.Gold(i));double xp=team.Sum(i=>Economy!.Xp(i));
        HitRiver(1e5f);
        Check(team.Sum(i=>Economy!.Gold(i))-gold==140&&Near(team.Sum(i=>Economy!.Xp(i))-xp,144),"team economy");
        if(escort)
        {
            Lanes!.Tick(this,motion);
            Check(Lanes.Creeps.Count(c=>c.Kind==LaneCombat.CreepKind.Escort)==1&&team.All(i=>ActiveNeutralShield(i)==0),"escort");
            return;
        }
        Check(team.All(i=>ActiveNeutralShield(i)==(i==dead?0:i==0?180:90)),"shield allocation");
        neutralShield[0]=0;Nature(3749);Check(ActiveNeutralShield(0)==0,"quiet");
        Nature(3750);Check(ActiveNeutralShield(0)==180,"recovery");
        Economy!.GrantXp(0,Economy.XpForLevel(5)-Economy.Xp(0));Check(Near(n.TurtleAdaptiveAttack(this,0),24),"bonus");
    }
    void Execute()
    {
        Nature(130*30);int j=Seat(ArenaRole.Jungle);var target=Neutrals!.Spirit!;
        At(j,target.Position);target.Health=515;
        var choice=new CombatTarget(AttackMode.Spirit);
        Check(PreviewExecute(j,choice,out var first)&&first.Gap==25&&first.InRange&&!first.Lethal,"preview 515");
        target.Health-=30;Tick(TickIndex+15);
        Check(PreviewExecute(j,choice,out var next)&&next.Lethal&&target.Health==485&&SpellReady(j)==0,"preview 485");
        target.Phase=Phase.Return;Check(!PreviewExecute(j,choice,out _)&&!TryBattleSpell(j,choice)&&SpellReady(j)==0,"no hidden fallback");
        target.Phase=Phase.Guard;Check(TryBattleSpell(j,choice)&&!target.Alive&&SpellReady(j)==TickIndex+1050,"released");
    }
    void TurtleArea()
    {
        Nature(3600);HitRiver(5);var n=Neutrals!;var t=n.Spirit!;
        n.Fight(this);Check(t.Phase==Phase.Windup,"turtle cast");
        At(0,t.Position+Vector2.UnitX*(2.69f+motion.HeroAt(0).Spec.BodyRadius));
        At(1,t.Position+Vector2.UnitX*(2.71f+motion.HeroAt(1).Spec.BodyRadius));
        float a=hp[0],b=hp[1];
        Tick(t.ImpactAt);n.Fight(this);Check(hp[0]<a&&hp[1]==b,"turtle radius");
    }
    void LordCone()
    {
        Nature(480*30);var g=Guardian!;Check(g.LordMode&&g.Alive&&Near(g.Health,2880),"lord power");
        At(0,g.Position+Vector2.UnitX*2);g.ReceiveHit(this,motion.HeroAt(0),1);g.Fight(this);
        Check(g.PhaseEnd-TickIndex==20,"windup");
        for(int i=0;i<2;i++)
        {
            float angle=(37+2*i)*MathF.PI/180;
            At(i,g.Position+new Vector2(MathF.Cos(angle),MathF.Sin(angle))*4);
        }
        float a=hp[0],b=hp[1];Tick(g.PhaseEnd-1);g.Fight(this);Check(hp[0]==a&&hp[1]==b,"tick 19");
        Tick(g.PhaseEnd);g.Fight(this);Check(hp[0]<a&&hp[1]==b,"37/39");
    }
    void March(bool split=false,bool late=false)
    {
        if(split)EnableTeamTrial(TeamTrial.Split);
        Nature(480*30);Nature(500*30);var g=Guardian!;var lanes=Lanes!;var o=lanes.Objectives;
        for(int route=0;route<3;route++)
        {
            o.Hit(Building(1,route),0,1e5f,false,true,TickIndex);
            if(route==0)continue;
            o.Hit(Building(1,route,1),0,1e5f,false,true,TickIndex);
            o.Hit(Building(1,route,2),0,route==1?1100:1300,false,true,TickIndex);
        }
        At(0,g.Position+Vector2.One);
        int gold=Economy!.Gold(0);double xp=Economy.Xp(0);
        Check(g.ReceiveHit(this,motion.HeroAt(0),1e5f)&&g.Reward(0).Route==2,"capture route");
        Check(Economy.Gold(0)-gold==60&&Near(Economy.Xp(0)-xp,150),"lord economy");
        Check(g.FirstMarch==520*30&&g.SecondMarch==550*30,"march dates");
        if(split)
        {
            Nature((late?506u:503u)*30);
            Check(g.SplitMarch(this,0,0)!=late,"split window");
        }
        int[] team=Enumerable.Range(0,10).Where(i=>motion.HeroAt(i).Spec.Team==0).ToArray();
        for(int n=0;n<5;n++)Check(g.Indicate(this,team[n],n<3?2:1),"mark");
        Check(g.Indicate(this,team[3],2)&&team.Count(i=>g.Indicated(this,i)==2)==4&&g.Indicated(this,1)==-1,"change");
        o.Hit(Building(1,1,2),0,9999,false,true,TickIndex);
        foreach(uint seconds in new uint[]{520,550,580})
        {
            Nature(seconds*30);lanes.Tick(this,motion);
            int count=lanes.Creeps.Count(c=>c.Team==0&&c.ReviewWave==TickIndex&&c.Empowered);
            Check(count==(seconds<580?9:split&&!late?3:0),"empowered "+seconds+" count "+count);
            var boss=lanes.Creeps.Single(c=>c.IsLord);
            Check(boss.Route==2&&boss.LordChargeUsed==(split&&!late),"lord route and charge");
            if(seconds>=550)Check(team.All(i=>g.Indicated(this,i)==-1),"marks expire");
        }
    }
    void Evolved()
    {
        Nature(480*30);Nature(1079*30);
        var g=Guardian!;At(0,g.Position+Vector2.One);g.ReceiveHit(this,motion.HeroAt(0),1e6f);
        Check(g.NextSpawn==1259*30&&g.RespawnDelay(1080*30)==150*30,"kill vs spawn");
        Nature(1090*30);var lanes=Lanes!;lanes.Tick(this,motion);
        var lord=lanes.Creeps.Single(c=>c.IsLord);
        Check(lord.LordEvolved,"evolved at birth");
        int b=Building(1,lord.Route);var tower=lanes.Objectives.BuildingAt(b);
        lord.Position=tower.Position-Vector2.One;
        At(0,lord.Position);At(Seat(ArenaRole.Gold),lord.Position);
        Check(Near(lanes.ExpectedCreepDamage(lord,100,this),77),"lord armor");
        Tick(TickIndex+1);lanes.Tick(this,motion);
        Check(lord.LordChargeUsed&&Near(tower.Health-lanes.Objectives.BuildingAt(b).Health,1000),"charge");
    }
    void EvolvedVision()
    {
        Nature(480*30);Nature(1079*30);
        var g=Guardian!;At(0,g.Position+Vector2.One);g.ReceiveHit(this,motion.HeroAt(0),1e6f);
        Nature(1090*30);var lanes=Lanes!;lanes.Tick(this,motion);
        var lord=lanes.Creeps.Single(c=>c.IsLord);
        lord.Position=Vector2.Zero;At(1,Vector2.Zero);
        float attack=BasicPreview(1);
        lord.Health=attack*.83f;
        var choice=new CombatTarget(AttackMode.LastHit);
        GrantInvisibility(0,10);
        At(0,Vector2.UnitX*6);
        Check(AttackPreview(1,choice,out var point,out var near)&&near&&point==lord.Position,"unescorted preview");
        At(0,Vector2.One);
        Check(!CanSeeHero(1,0)&&AttackPreview(1,choice,out var same,out near)&&near&&same==point,"hidden escort preview");
        Check(Near(lanes.ExpectedCreepDamage(lord,100,this,0),81)&&
            Near(lanes.ExpectedCreepDamage(lord,100,this,1),85),"own and rival views");
        Check(!TryManualAttack(1,choice,attack,true,out _,out _,out _,out _),"actual lethal check");
        RevealToTeam(1,0,1);
        Check(!AttackPreview(1,choice,out _,out _),"visible escort changes preview");
        lanes.DamageCreep(lord,attack,1,this);
        Check(Near(lord.Health,attack*.02f),"actual escort defence");
    }
    static void JungleAndRiver()
    {
        Scene().CampPairs();Scene().Bite(41);Scene().Bite(43);Scene().Territory();
        Scene().JungleSpell();Scene().BuffOwner();Live(spectate:true).BuffOwner(true);Live(spectate:true).BuffOwner(true,true);
        Console.WriteLine("JNG-01..07 paired respawns, sector, territory, spell, memory, reward, transfer");
        Live().Schedule(false);new ArenaFixture(0,0,spirit:true).Match.Schedule(true);
        Live().Deadline(475,false);Live().Deadline(479,false);Live().Deadline(479,true);
        Live().Trophy(false);Live().Trophy(true);Live().Execute();Live().TurtleArea();Live().LordCone();
        Live().March();Live().Evolved();Live().EvolvedVision();Live(spectate:true).March(true);Live(spectate:true).March(true,true);
        Console.WriteLine("OBJ-01..09 schedules, rewards, area, cone, marches, execute, split");
    }
}
