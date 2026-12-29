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
    }
}
