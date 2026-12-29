using System.Numerics;
namespace Rubezh.Simulation
{
    public sealed partial class OfflineSkirmish
    {
        internal AuthorityInput NextExample(Drill d,Trial lesson)=>TrialDemo(d,lesson);

        // These isolated event fixtures run only after the actual replay
        // comparison. Never feed their modified HP or cooldowns into a match.
        internal void AssertMerits()
        {
            void Check(bool success,string msg){if(!success)throw new Exception(HeroKey(0)+" "+msg);}
            Check(Honors!=null,"missing observer");
            var m=honors=new Merits();
            int i=humanIndex,ally1=2,ally2=3,foe=1;
            Check(motion.HeroAt(ally1).Spec.Team==LocalTeam&&motion.HeroAt(foe).Spec.Team!=LocalTeam,"index or missing tracker");
            // The previous run may have ended with a participant awaiting respawn.
            for(int hero=0;hero<PlayerCount;hero++)hp[hero]=MaxHealth(hero);
            var idle=new Dictionary<int,Vector2>();
            void Tick(){motion.Advance(idle);ObserveHonors();}
            Tick();
            float max=MaxHealth(ally1);
            hp[ally1]=max*.6f;
            heroCombatUntil[ally1]=TickIndex+80;
            ObserveMeritSave(i,ally1);Check(m.RescueDue[ally1]==0,"false positive save");
            ObserveMeritSave(i,ally1,.36f*max);Check(m.RescueDue[ally1]>0,"failed real heal");
            heroCombatUntil[ally2]=0;hp[ally2]=.39f*MaxHealth(ally2);
            ObserveMeritSave(i,ally2);Check(m.RescueDue[ally2]==0,"outside combat");
            heroCombatUntil[ally2]=TickIndex+80;
            ObserveMeritSave(i,ally2);Check(m.RescueDue[ally2]>0,"shield");
            hp[ally2]=0f;
            ObserveMeritHit(foe,i,null,hp[i]*.96f);
            Check(!m.LowSurvived,"instant low");
            for(int t=0;t<MatchMotion.TickRate*3;t++)Tick();
            Check(m.LowSurvived&&m.Saved==(1<<ally1),"3s survivor");
            var cfg=new BoltMotion.Config(9f,10f,.5f,20,.75f,1);
            Vector2 pos=motion.HeroAt(foe).Position;
            ObserveMeritProjectile(i,foe,new BoltMotion.State(pos,Vector2.UnitX,.65),cfg);
            Check(!m.LongShot,"false positive close hit");
            ObserveMeritProjectile(i,foe,new BoltMotion.State(pos,Vector2.UnitX,.08),cfg);
            Check(m.LongShot,"95% distance");
            for(int c=0;c<8;c++){ObserveMeritCamp(i);ObserveMeritCamp(foe);}
            Check(m.Claims==8,"camp kills");
            if(HeroKey(i)=="granit")
            {
                for(int c=0;c<6;c++)
                {
                    rosterKits[i].Cue[0]=TickIndex+1;Tick();
                    if(c==2)continue;
                    Tick();
                    ObserveMeritDecision(TeamEvent.HookHit,i,foe);
                    ObserveMeritDecision(TeamEvent.HookHit,i,foe);
                }
                Check(m.HookBest==3&&m.HookHits==5,"hook streak");
            }
            if(HeroKey(i)=="asteria")
            {
                var spell=rosterKits[i].Spec!.skills[2];
                rosterKits[i].Cue[2]=TickIndex;
                foreach(int v in new[]{1,1,6,7,8})ObserveMeritPull(i,v,spell);
                Check(m.Bunched==4,"pull count");
                rosterKits[i].Cue[2]++;
                ObserveMeritPull(i,9,spell);Check(m.Bunched==4,"pull reset");
            }
            for(int j=0;j<3;j++)
            for(int slot=0;slot<3;slot++)
            {
                Tick();
                rosterKits[i].Cue[slot]=TickIndex;
                ObserveMeritHit(i,foe,rosterKits[i].Spec!.skills[slot],1);
                ObserveMeritHit(i,foe,rosterKits[i].Spec!.skills[slot],1);
            }
            Check(m.Solutions==3,"combo counter");
        }
    }
}
