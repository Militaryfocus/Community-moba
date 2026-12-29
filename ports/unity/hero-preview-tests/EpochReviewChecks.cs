using System.Numerics;
using Rubezh.Preview;
using Sample=Rubezh.Preview.ReplayReview.Sample;

internal static class EpochReviewChecks
{
    internal static void Run(Action<bool,string> check)
    {
        Sample At(int t,bool alive=true)=>new(t,new Vector2(t,0),alive?100:0,t*3,t*2,
            t<145?0:1,t<300?0:1,t==159);
        var review=new ReplayReview(30,At(0));
        for(int i=1;i<=360;i++)
            review.Push(At(i,i<160 || i>190),i==160?7:-1,i<=90?1:-1,i<=150);
        check(review.Events.Count==3 && review.LastDeath==1,"one clip per local event and none per dead tick");
        var death=review.Events[1];
        check(death.CanRetry && death.Marker==7 && death.Anchor.Matches(At(10)) &&
              death.End.Tick==160 && death.End.Dealt-death.Anchor.Dealt==450,"exact five seconds across ring wrap");
        check(death.DashBeforeDeath && review.DeathsWithDash==1,"availability on previous tick only");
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
        check(coach.ShopRun==7 && coach.ShopAt==80,"a paid purchase resets a buying window between samples");
        check(coach.Events.Count==3 && coach.Events[0].Neutral && !coach.Events[0].Fight &&
              coach.Events[1].Overlap && coach.Events[2].Overlap && coach.Events[2].Neutral &&
              !coach.Events[2].CanRetry,"merge simultaneous advice, group repeated monster hits and require death to retry");
        check(coach.NextAdvice(-1,false)==1 && coach.NextAdvice(1,false)==2 &&
              coach.NextAdvice(2,false)==1 && coach.NextAdvice(-1,true)==-1,"visit each control episode exactly once per cycle");
    }
}
