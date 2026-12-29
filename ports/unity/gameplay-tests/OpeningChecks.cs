using Rubezh.Preview;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    internal static void OpeningChecks()
    {
        // Earlier down beats pointer id. Same millisecond falls back to id.
        // Cancellation/release always precedes new touches regardless of time.
        var touches=new (int Phase,int Finger,long Time)[]{(4,1,100),(4,9,98),(4,2,100),(2,6,102)};
        int total=0;
        void Permute(int at)
        {
            if(at==touches.Length)
            {
                var copy=touches.ToArray();
                for(int i=1;i<copy.Length;i++)
                for(int j=i;j>0;j--)
                {
                    var x=copy[j];var y=copy[j-1];
                    if(!ArenaPresentation.TouchBefore(x.Phase,x.Finger,y.Phase,y.Finger,x.Time,y.Time))break;
                    (copy[j],copy[j-1])=(y,x);
                }
                if(!copy.Select(x=>x.Finger).SequenceEqual(new[]{6,9,1,2}))
                    throw new Exception("INP-02 event time precedence");
                total++;return;
            }
            for(int i=at;i<touches.Length;i++)
            {
                (touches[at],touches[i])=(touches[i],touches[at]);
                Permute(at+1);
                (touches[at],touches[i])=(touches[i],touches[at]);
            }
        }
        Permute(0);
        if(total!=24)throw new Exception("INP-02 missing permutation");

        var timing=new TouchTiming();timing.NewMatch();
        for(int i=1;i<=100;i++)
        {
            timing.Begin(0,i,(uint)i,5,60);timing.Finish(0,i+1,(uint)i+1,i);
        }
        for(int step=0;step<TouchTiming.WarmTicks;step++)timing.Step();
        timing.NewMatch();
        timing.Begin(0,200,0,-1,60);timing.Finish(0,201,1,1);
        timing.Begin(0,204,2,12,60);timing.Pause(true);timing.Pause(true);
        timing.Pause(false);timing.Pause(false);timing.Finish(0,205,3,5);
        if(timing.Summary(0).P95!=100f||timing.Returns!=1||timing.Summary(3)!=(2,1,1,60,(float?)null))
            throw new Exception("MOB-03 warmed samples, missing events and cancellation");
        for(int i=1;i<=100;i++)
        {
            timing.Begin(1,i,(uint)i,5,i==80?45:60);timing.Finish(1,i+1,(uint)i+1,7);
        }
        if(timing.Summary(4).P95.HasValue)throw new Exception("MOB-03 mixed cadence");

        timing.Pause(true,false);timing.Pause(false,false);
        timing.Pause(true);timing.Pause(false,false);
        timing.Pause(true);timing.NewMatch();timing.Pause(false);
        if(timing.Returns!=1)throw new Exception("MOB-03 counted results screen or another match");
        timing.Pause(true);timing.Pause(false);
        if(timing.Returns!=2)throw new Exception("MOB-03 missed return after next match");

        // Optional hardware-independent real delay. CI samples are driven
        // synchronously and never advance by elapsed wall clock time.
        int[] lineup=Matrix.Seats(0,false);
        OfflineSkirmish Create()=>new ArenaFixture(lineup[2],0,false,lineup,51000,spectate:false).Match;
        static void Rejected(Action operation)
        {
            try{operation();}catch(InvalidOperationException){return;}
            throw new Exception("Experimental, replay and authoritative seats cannot overlap");
        }
        foreach(bool trial in new[]{true,false})
        {
            var bots=new ArenaFixture(lineup[2],0,false,lineup,51000,spectate:true).Match;
            if(trial)bots.EnableTeamTrial(TeamTrial.Wave);
            else bots.AssessChases(true);
            Rejected(()=>bots.ConfigureAuthoritySeats(new[]{0}));
        }
        var remote=Create();
        remote.ConfigureAuthoritySeats(new[]{remote.humanIndex});
        Rejected(()=>remote.EnableReplayRecording(new ReplayTape(51000,lineup[2],lineup,"isolated",false)));
        if(remote.IsRecordingReplay)throw new Exception("NET-04 failed recording left a live tape");
        var probe=Create();
        int hero=probe.humanIndex;
        probe.blockActionUntil[hero]=2;
        probe.Advance(System.Numerics.Vector2.UnitX,false);
        if(probe.LocalWalkStep)throw new Exception("MOB-03 blocked manual walk");
        probe.Advance(System.Numerics.Vector2.Normalize(-probe.PlayerAt(hero).Hero.Position),false);
        if(!probe.LocalWalkStep)throw new Exception("MOB-03 actual manual walk");
        probe.Advance(default,false);
        if(probe.LocalWalkStep)throw new Exception("MOB-03 stale manual walk");
        var a=Create();var b=Create();
        if(Environment.GetEnvironmentVariable("ARENA_LONG_OPENING")=="1")Thread.Sleep(20000);
        if(a.TickIndex!=0||b.TickIndex!=0||a.ReplayDigest()!=b.ReplayDigest()||
            Enumerable.Range(0,10).Select(i=>a.PlayerAt(i).Hero.Spec.Id).Distinct().Count()!=10)
            throw new Exception("MAT-01 before control");
        for(int tick=1;tick<=1200;tick++)
        {
            var move=tick<=100?System.Numerics.Vector2.UnitX:default;
            a.Advance(move,tick%5==0);
            b.Advance(move,tick%5==0);
            if(tick>10 && tick is not (299 or 300 or 1199 or 1200))continue;
            if(a.TickIndex!=tick||b.TickIndex!=tick||a.ReplayDigest()!=b.ReplayDigest())
                throw new Exception("MAT-01 initial input "+tick);
            var active=a.Lanes!;
            bool due=tick is 300 or 1200;
            for(int team=0;team<2;team++)
            for(int route=0;route<3;route++)
            {
                int n=active.Creeps.Count(c=>c.Team==team&&c.Route==route&&c.ReviewWave==tick);
                if(n!=(due?active.WaveSize(route,(uint)tick):0) ||
                    tick==299&&active.Creeps.Count!=0 || tick==1199&&active.Creeps.Any(c=>c.ReviewWave>300))
                    throw new Exception($"MAT-01 unexpected wave at {tick}/{team}/{route}: {n}");
            }
        }
    }
}
