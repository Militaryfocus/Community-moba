using System.Numerics;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    internal void ContactBoundaries(string key)
    {
        var d=Training!;
        int me=d.Me,enemy=d.Enemy,second=d.Other;
        var f=Vector2.UnitY;
        var x=Vector2.UnitX;
        void Require(bool condition)=>Expect(condition,$"{key} contacts {TickIndex}, hit={d.Hits}:{d.SecondHits}");
        void Place(int seat,Vector2 point)=>motion.PracticePlace(seat,point,-f);
        var state=rosterKits[enemy];
        switch(key)
        {
            case "granit":
                Place(enemy,f*2.99f);Place(second,-f*3.01f);
                StepLab(2);ToTick(15);Require(d.Hits==0);ToTick(16);Require(d.Hits==1&&d.SecondHits==0);
                ToTick(30);Place(enemy,f*2);Place(second,x*6);
                StepLab(3);ToTick(55);Require(d.Hits==2);Place(second,x*2);ToTick(64);
                Require(d.Hits==3&&d.SecondHits==1&&rosterKits[second].Rooted>TickIndex);
                blockActionUntil[me]=TickIndex+6;ToTick(75);Require(d.Hits==3&&d.SecondHits==1);
                break;
            case "asteria":
                StepLab(2,5f/9*f);ToTick(18);Require(d.Hits==6&&state.Rooted>18);
                uint initial=state.Rooted;
                Place(enemy,9*f);ToTick(24);Place(enemy,5*f);ToTick(30);
                Require(d.Hits==12&&state.Rooted==initial);
                int hits=d.Hits;StepLab(3,f*(5f/8.5f));
                for(uint wave=0;wave<6;wave++)
                {
                    ToTick(42+wave*15);Require(d.Hits==hits+wave);StepLab();Require(d.Hits==hits+wave+1);
                    if(wave==1)rosterKits[me].Rooted=TickIndex+24;
                }
                Require(rosterKits[me].CastingUntil==133);
                break;
            case "mgla":
                Place(enemy,f*3);StepLab(2,f,enemy);Require(state.Rooted==31&&blockActionUntil[enemy]==0);
                GrantInvisibility(me,1);RevealToTeam(1,me,1);Require(OnHeroStrike(me,enemy,100,true,out _)==100);
                break;
            case "iskra":
                Place(second,x*3+f*5);StepLab(3,.5f*f);ToTick(30);
                Require(d.Hits==15&&d.SecondHits==15&&progress[me].Stacks==0);
                Require(Rough(kitZones[0].Field.DamagePerTick*15,20));
                Place(second,x*3.01f+f*5);ToTick(75);Require(d.Hits==60&&d.SecondHits==15);
                GrantInvisibility(enemy,6);StepLab(1,f);ToTick(84);
                uint reveal=forcedRevealThrough[enemy];Require(reveal>TickIndex);ToTick(reveal-1);Require(CanSeeHero(0,enemy));
                StepLab();Require(!CanSeeHero(0,enemy));
                break;
            case "ratibor":
                Place(enemy,f*3);Place(second,f*5);
                StepLab(2,f);Require(d.Hits==1&&d.SecondHits==0&&Rough(motion.HeroAt(me).Position.Y,
                    3-motion.HeroAt(me).Spec.BodyRadius-motion.HeroAt(enemy).Spec.BodyRadius));
                StepLab(3);Require(rosterKits[me].Reducing==122&&state.Taunted==2+SkillTiming.Ticks(1.25f*.7f));
                break;
            case "strizh":
                StepLab(1,f);ToTick(10);Require(d.CreepDamage>0&&d.Hits==1&&d.Damage<110);
                break;
            case "omela":
                state.SlowUntil(100,.6f,145);state.SlowUntil(140,.7f,155);
                Require(state.MovementFactor(144)==.6f&&state.MovementFactor(145)==.7f&&state.MovementFactor(155)==1f);
                StepLab(2,.32f*f);ToTick(160);Place(enemy,f*3);StepLab();
                Require(d.Hits==1&&state.Rooted>TickIndex&&kitZones[0].TrapTriggered);
                break;
            case "gorn":
                StepLab(3,.6f*f);ToTick(41);Require(d.Hits==30&&motion.TemporaryBarriers.Count==0);
                progress[me].BarrierAt=f*2.8f;progress[me].BarrierUntil=100;
                Place(enemy,f*4.81f);Require(Rough(OnHeroStrike(me,enemy,100,false,out _),100));
                Place(enemy,f*4.8f);progress[me].BarrierAt=motion.HeroAt(enemy).Position-2*f;
                Require(Rough(OnHeroStrike(me,enemy,100,false,out _),112)&&progress[me].BarrierUntil==0);
                break;
            case "lada":
                StepLab(2,f);Require(state.MovementFactor(1)==.5f);
                state.SlowUntil(31,.6f,76);
                Require(state.MovementFactor(46)==.5f&&state.MovementFactor(61)==.6f&&state.MovementFactor(76)==1);
                break;
            case "tikhon":
                ProtectAlly(me,d.Ally);ToTick(30);TimelyProtection(d.Ally,1);TimelyProtection(d.Ally,1);
                Require(CombatAuditAt(me).TimelyShields==1);
                ProtectAlly(me,d.Ally);ToTick(61);TimelyProtection(d.Ally,1);Require(CombatAuditAt(me).TimelyShields==1);
                hp[me]=.2f*MaxHealth(me);Require(ShieldTarget(me,8,null)==me&&ShieldTarget(me,8,f)==d.Ally&&ShieldTarget(me,8,-f)==-1);
                break;
            case "veya":
                StepLab(3,5f/9*f);ToTick(13);blockActionUntil[me]=30;ToTick(22);
                Place(second,9*f);ToTick(49);Require(d.Hits==5&&d.SecondHits==2);
                rosterKits[me].Rooted=TickIndex+3;StepLab(2,x);Require(SkillCue(2)==0);
                ToTick(53);StepLab(2,.4f*x);Require(Rough(motion.HeroAt(me).Position.X,3.8f));
                break;
            case "klin":
                Place(enemy,6*f);Place(second,2*f);StepLab(1,f);
                Require(d.Hits==1&&d.SecondHits==0);break;
        }
    }
}
