using System.Numerics;
using Rubezh.Preview;
using Sample=Rubezh.Preview.ReplayReview.Sample;

internal static class EpochReviewChecks
{
    internal static void Run(Action<bool,string> check)
    {
        Sample At(int t,bool alive=true)=>new(t,new Vector2(t,0),alive?100:0,t*3,t*2,
            t<145?0:1,t<300?0:1,t>=154&&t<=159);
        var review=new ReplayReview(30,At(0));
        for(int i=1;i<=360;i++)
            review.Push(At(i,i<160 || i>190),i==160?7:-1,i<=90?1:-1,i<=150);
        check(review.Events.Count==3 && review.LastDeath==1,"one clip per local event and none per dead tick");
        check(review.EventsThrough(0)==0&&review.EventsThrough(159)==1&&review.EventsThrough(160)==2&&
              review.EventsThrough(360)==3,"REV-07 scrub excludes future events");
        var death=review.Events[1];
        check(death.CanRetry && death.Marker==7 && death.Anchor.Matches(At(10)) &&
              death.End.Tick==160 && death.End.Dealt-death.Anchor.Dealt==450,"exact five seconds across ring wrap");
        check(death.DashBeforeDeath && review.DeathsWithDash==1,"six continuous ticks");
        check(death.Through(55).Matches(At(55))&&death.Through(160).Matches(At(160,false)),"aligned early termination");
        var brief=new ReplayReview(30,At(0));
        for(int i=1;i<=159;i++)brief.Push(At(i,i<159),i==159?7:-1,0,false);
        check(!brief.Events[brief.LastDeath].DashBeforeDeath,"five ticks not a reaction window");
        check(review.ShopRun==5 && review.ShopAt==150 && review.Lanes[1]==3 &&
              review.Lanes[3]==8,"shop streak, lane seconds, exclude respawn");
        check(!review.Events[0].CanRetry && !review.Events[2].CanRetry,"assists and kills are not deaths");
        review.Push(At(362,false),8,0,true);
        check(review.LastTick==360 && review.Events.Count==3,"reject discontinuous input");
        var early=new ReplayReview(30,At(0));
        early.Push(At(1,false),0,1,false);
        early.Push(At(2),-1,1,false);
        early.Push(At(3,false),-1,1,false);
        check(early.Events[0].Anchor.Tick==0 && early.Events[0].CanRetry &&
              !early.Events[1].CanRetry,"clamp early death and reject missing marker");
        check(!At(10).Matches(At(10,false)),"reject divergent baseline");
        var partial=new int[4];
        review.LanesUntil(95,partial);
        check(partial[1]==3 && partial[3]==0,"scrubbing shows lane time only up to the cursor");
        review.LanesUntil(360,partial);
        check(partial.SequenceEqual(review.Lanes),"lane cursor totals ignore respawn");
        review.LanesUntil(0,partial);
        check(partial.Sum()==0,"rewinding resets lane time");
        check(review.NextAdvice(-1,true)==1 && review.NextAdvice(1,true)==1 &&
              review.NextAdvice(1,false)==-1,"coach jumps to a matching death and wraps");
        Sample Wallet(int t,int gold=40,float shield=0,bool dash=false,float cooldown=0)=>
            new(t,Vector2.Zero,100,0,0,0,0,dash,gold,t<16?0:100,t<7?0:t<75?1:3,
                t<6?0:t<=20?t:t<75?20:30,shield,new Vector3(0,cooldown,0));
        check(!Wallet(10).Matches(Wallet(10,41)) && !Wallet(10).Matches(Wallet(10,shield:1)) &&
              !Wallet(10).Matches(Wallet(10,dash:true)) && !Wallet(10).Matches(Wallet(10,cooldown:.1f)),
              "handoff also verifies the wallet, shield and available abilities");
        var coach=new ReplayReview(10,Wallet(0));
        for(int i=1;i<=80;i++)coach.Push(Wallet(i),-1,2,true);
        check(coach.ShopRun==6 && coach.ShopAt==76,"a paid purchase resets a buying window between samples");
        check(coach.Events.Count==3 && coach.Events[0].Neutral && !coach.Events[0].Fight &&
              coach.Events[1].Overlap && coach.Events[2].Overlap && coach.Events[2].Neutral &&
              !coach.Events[2].CanRetry,"merge simultaneous advice, group repeated monster hits and require death to retry");
        check(coach.NextAdvice(-1,false)==1 && coach.NextAdvice(1,false)==2 &&
              coach.NextAdvice(2,false)==1 && coach.NextAdvice(-1,true)==-1,"visit each control episode exactly once per cycle");

        check(coach.Buying.Shop && coach.Buying.CanPractice && coach.Buying.End.Tick==76 &&
            coach.At(ReplayReview.ShopIndex).Anchor.Tick==26 && coach.Events[1].CanPractice,
            "control and shop recommendations offer isolated training");
        check(early.Events[1].Anchor.Tick==2 && !early.Events[1].CanPractice,
            "a missing death marker cannot use an ordinary training clip");
        var respawn=new ReplayReview(30,At(0));
        for(int t=1;t<=76;t++)respawn.Push(At(t,t<20 || t>=60 && t<76),t==20?1:t==76?2:-1,2,false);
        check(respawn.Events[1].CanRetry && respawn.Events[1].Anchor.Tick==60,
            "rapid second death uses the verified respawn frame");
        check(!coach.LostWave(23,3) && !coach.LostWave(24,3) && !coach.LostWave(23,3) &&
            coach.LostWave(23,3) && !coach.LostWave(23,3),"adjacent waves cannot supply one another's missing creep");
        coach.Push(Wallet(81),-1,2,false,true);
        int wave=coach.NextWave(-1);
        check(coach.MissedWaves==1 && wave==3 && coach.NextWave(wave)==wave && coach.At(wave).CanPractice,
            "one recommendation per observed lost wave");

        var strict=new SquadReview(30,new[]{0,0,0,0,0,1,1,1,1,1});
        strict.Record(1,0,5,Vector2.Zero,SquadReview.Event.Hit,30);
        strict.Record(2,1,5,Vector2.Zero,SquadReview.Event.Hit,10);
        check(strict.Fights.Count==0,"two versus one is not a team fight");
        strict.Record(3,1,6,Vector2.Zero,SquadReview.Event.Control,.4f);
        strict.Record(4,0,6,Vector2.Zero,SquadReview.Event.Control,.1f);
        check(strict.Fights.Count==1&&strict.Fights[0].Qualified==3&&strict.Fights[0].Controlled==1,"two per team plus extended CC");
        strict.Record(154,0,5,Vector2.Zero,SquadReview.Event.Hit,1);
        strict.Record(155,1,6,Vector2.Zero,SquadReview.Event.Hit,1);
        check(strict.Fights.Count==2,"150 quiet ticks end a fight");
        var fights=new SquadReview(30);
        var spot=Vector2.Zero;
        var far=new Vector2(30,40);
        fights.Record(4,0,5,spot,SquadReview.Event.Hit,30);
        fights.Record(5,2,7,far,SquadReview.Event.Hit,25);
        fights.Record(6,-1,5,spot,SquadReview.Event.Hit,200);
        fights.Record(7,0,5,spot,SquadReview.Event.Hit,7);
        check(fights.Fights.Count==0,"duels and anonymous effects never qualify as a teamfight");
        fights.Record(8,1,0,spot,SquadReview.Event.Shield,40,true);
        fights.Record(9,8,2,far,SquadReview.Event.Control);
        fights.Record(10,1,5,spot,SquadReview.Event.Break);
        fights.Record(11,1,5,spot,SquadReview.Event.Control);
        fights.Record(12,1,5,spot,SquadReview.Event.Kill,20);
        check(fights.Fights.Count==2,"parallel encounters stay separate");
        var first=fights.Fights[0];
        check(first.First==4 && first.Qualified==8 && first.Opening==0 && first.Finisher==1 &&
            first.Interrupted==1 && first.Controlled==1 && first.Defended==1 && first.Leader==0 &&
            first.Damage[0]==37 && first.Timeline[0].Value==37 && first.Timeline.Count==5 &&
            first.IndexAt(10)==2 && first.IndexAt(0)==0 && first.IndexAt(200)==4,
            "witnessed contact aggregation preserves intervention and kill timestamps");
        check(fights.Highlight(0)==0 && fights.Highlight(2)==1 && fights.Highlight(9)==-1,
            "personal best fight requires actual participation");
        fights.Follow(97,0,true,new Vector2(6,0),new Vector2(10,0));
        check(first.Escorted<0 && fights.Following(0),"no retreat credit before survival check");
        fights.Follow(98,0,true,new Vector2(6,0),new Vector2(10,0));
        check(first.Escorted==1 && first.Last==98 && first.Timeline[5].Action==SquadReview.Event.Retreat,
            "observed retreat toward base after effective protection");
        fights.Record(102,1,0,spot,SquadReview.Event.Heal,32,true);
        fights.Follow(105,0,false,default,default);
        fights.Follow(200,0,true,new Vector2(6,0),new Vector2(10,0));
        check(first.Last==102 && !fights.Following(0),"losing sight or dying invalidates a retreat");
        fights.Record(300,0,5,spot,SquadReview.Event.Hit,10);
        fights.Record(301,1,5,spot,SquadReview.Event.Hit,11);
        check(fights.Fights.Count==3 && fights.Fights[2].First==300,"a later fight in the same lane is a new episode");

        var plans=new ReplayReview(10,Wallet(0));
        for(int t=1;t<=72;t++)plans.Push(Wallet(t),-1,2,true,shopItem:t<40?5:3);
        check(plans.ShopRun==3 && plans.ShopItem==3 && plans.ShopAt==69,
            "different recommended gear cannot share a purchase window");
        foreach(float dx in new[]{-3f,0f,1.49f,1.5f,3f})
        {
            var exits=new ReplayReview(30,At(0));
            for(int t=1;t<=7;t++)exits.Push(new Sample(t,new Vector2(t*4,0),100,0,0,0,0,true,
                cooldowns:new Vector3(t,0,0),exitDirection:Vector2.UnitX,dashDelta:t==7?new Vector2(dx,0):default),-1,2,false);
            check(exits.ExitsOffered==1 && exits.ExitsTaken==(dx>=1.5f?1:0),"dash away with another dash ready");
        }
        var beforeRecall=new Sample(0,new Vector2(5,0),100,0,0,0,0,false);
        var atBase=new Sample(1,Vector2.Zero,100,0,0,0,0,false,teleported:true);
        var afterRecall=new Sample(2,new Vector2(1,0),100,0,0,0,0,false);
        var route=new ReplayReview(30,beforeRecall);
        route.Push(atBase,-1,2,false);
        check(route.Trail[route.Trail.Count-1].Teleported && !ReplayReview.Connect(beforeRecall,atBase,15) &&
            ReplayReview.Connect(atBase,afterRecall,15) && ReplayReview.Connect(beforeRecall,afterRecall,15),
            "a 5m recall breaks the trail once, ordinary short moves resume immediately");
        var interrupted=new ReplayReview(30,At(0));
        for(int t=1;t<=465;t++)interrupted.Push(At(t),-1,2,t!=17,shopItem:2);
        check(interrupted.ShopRun==14,"one invalid frame breaks affordability");
        var tower=new ReplayReview(10,new Sample(0,spot,25,0,0,0,0,false,maximum:100,visibleFoes:2,tower:true));
        tower.Push(new Sample(1,spot,0,0,25,0,0,false,maximum:100),1,0,false);
        check(tower.Events[0].Tower && tower.Events[0].Enemies==2,
            "saved visible tower focus and enemy count precede death");
        var gallery=new SquadReview(30);
        gallery.Record(1,0,5,spot,SquadReview.Event.Hit,55);
        gallery.Record(2,0,6,new Vector2(1,0),SquadReview.Event.Control);
        gallery.Record(2,0,5,new Vector2(2,0),SquadReview.Event.Control);
        gallery.Record(2,0,6,new Vector2(1,0),SquadReview.Event.Control);
        gallery.Record(3,0,1,new Vector2(3,0),SquadReview.Event.Heal,95);
        var best=gallery.PersonalCard(0);
        check(best.Controlled==2 && best.Damage==55 && best.Protected==95 && best.Tick==3 &&
            gallery.PersonalCard(9).Fight<0,"card uses simultaneous distinct CC targets and real support totals");
        var battle=gallery.Fights[0];
        check(!battle.LocationAt(1,out _) && battle.LocationAt(2,out var observed) &&
            observed==new Vector2(1,0) && battle.LocationAt(3,out var end) && end==battle.Position,
            "fight markers never project later positions into an earlier map cursor");
    }
}
