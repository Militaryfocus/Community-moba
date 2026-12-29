using System.Numerics;

namespace Rubezh.Simulation;

public sealed partial class OfflineSkirmish
{
    // Both arms replay the same player command on the first real middle wave.
    // This measures accuracy and side effects, not a human learning effect.
    static void PairedLastHits()
    {
        int marks=0,falsePositives=0,withMark=0,withoutMark=0;
        (uint Shot,int Id,float Hp,long Gold,double Xp,double Timer) Attempt(int row,bool enabled)
        {
            var sim=Live(row%12,row/12%2,ArenaFixture.Seed+row);
            sim.BeginPractice(Exercise.Wave,row%MatchEconomy.LevelCap+1);
            int i=sim.humanIndex;
            var drill=sim.Training!;
            Check(!drill.LastHitMarks,"AIM-07 disabled by default");
            drill.LastHitMarks=enabled;
            sim.Tick(299);
            sim.Advance(default,false);
            var wave=sim.Lanes!.Creeps.Where(c=>c.Team!=sim.LocalTeam&&c.Route==1&&c.ReviewWave==300).ToArray();
            Check(drill.WaveReady&&wave.Length==4,"AIM-07 normal wave");
            var creep=wave[row%wave.Length];
            // Keep the candidate in the practice formation. The rest of the wave
            // is outside basic range and all subjects stay still until the shot.
            foreach(var other in wave)if(other!=creep)other.Position+=Vector2.UnitX*12;
            float guaranteed=sim.BasicPreview(i);
            creep.Health=guaranteed+.01f;
            Check(!sim.LastHitHint(i,out _),"AIM-07 above threshold");
            creep.Health=Math.Min(creep.MaxHealth,guaranteed*(row%2==0?1f:.25f+row%7*.1f));
            sim.cooldown[i]=13d/MatchMotion.TickRate;
            Check(!sim.LastHitHint(i,out _),"AIM-07 too early");
            sim.Advance(default,false);
            var point=creep.Position;
            float hp=creep.Health;
            var economy=sim.Economy!;
            long gold=economy.GoldMilli(i);
            double timer=sim.cooldown[i];
            bool shown=sim.LastHitHint(i,out var mark);
            Check(shown==enabled&&(!shown||mark==point),"AIM-07 candidate "+row);
            Check(economy.GoldMilli(i)==gold&&sim.cooldown[i]==timer&&sim.lastShot[i]==0,"AIM-07 pure preview");
            if(shown)marks++;
            for(int t=1;t<12;t++)sim.Advance(default,false);
            Check(creep.Health==hp&&creep.Position==point&&sim.BasicPreview(i)==guaranteed&&sim.lastShot[i]==0,
                "AIM-07 isolated attempt");
            var attack=new CombatTarget(AttackMode.Creep,creep.Id);
            sim.Advance(default,true,target:attack,attackPressed:true);
            bool killed=creep.Health==0&&creep.LastHitHero==i&&sim.lastShot[i]==313;
            if(shown&&!killed)falsePositives++;
            if(killed){if(enabled)withMark++;else withoutMark++;}
            Check(!sim.LastHitHint(i,out _),"AIM-07 marker expires");
            return (sim.lastShot[i],creep.Id,creep.Health,economy.GoldMilli(i),economy.Xp(i),sim.cooldown[i]);
        }
        for(int row=0;row<100;row++)
            Check(Attempt(row,false)==Attempt(row,true),"AIM-07 paired state "+row);
        Console.WriteLine($"AIM-07 marks={marks} falsePositives={falsePositives} lastHitsOn={withMark}/100 lastHitsOff={withoutMark}/100");
        Check(marks==100&&falsePositives<=2&&withMark==withoutMark,"AIM-07 threshold");
    }
}
