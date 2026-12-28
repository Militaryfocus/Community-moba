using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;

internal static partial class LiveKitChecks
{
    private static void CheckSkillResources(string balance,IReadOnlyDictionary<string,Kit> kits)
    {
        T Load<T>(string name)=>JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(balance,name+".json")),
            new JsonSerializerOptions{IncludeFields=true})!;
        var roles=new[]{"mage","marksman","fighter","tank","assassin"};
        var lineup=Enumerable.Range(1,10).ToDictionary(j=>j,j=>roles[(j-1)%5]);
        for(int team=0;team<=1;team++)
        {
            var cfg=Load<MatchEconomy.EconomyRules>("economy");
            var rules=cfg.loadout!;
            var config=new MatchEconomy.Config(cfg,Load<MatchEconomy.ProgressionRules>("progression"),
                Load<MatchEconomy.ItemRules>("items"));
            Duel Test(string id,int slot=1)
            {
                var duel=new Duel(balance,kits,id,slot,team);
                duel.Sim.ConfigureEconomy(config,lineup,25,4.5f);
                duel.Sim.ConfigureMapRoles(90,30,3);
                return duel;
            }
            var mage=Test("iskra");
            mage.Check(mage.Sim.ResourceAmount(mage.Me)==rules.mana,"full initial mana");
            mage.Step(1);
            float left=mage.Sim.ResourceAmount(mage.Me);
            mage.Check(left==rules.mana-rules.mana_cost[0]&&mage.Sim.SkillCue(1)==1,"one cost on accepted skill");
            mage.Step(1);
            mage.Check(mage.Sim.ResourceAmount(mage.Me)>left&&mage.Sim.SkillCue(1)==1,"cooldown rejection costs nothing");
            var rogue=Test("mgla");
            rogue.Step(1);
            left=rogue.Sim.ResourceAmount(rogue.Me);
            rogue.Check(left==rules.energy-rules.energy_cost[0],"dash spends energy");
            rogue.Wait(20);
            rogue.Place(rogue.Foe,rogue.Motion.HeroAt(rogue.Me).Position+rogue.Forward);
            left=rogue.Sim.ResourceAmount(rogue.Me);
            rogue.Step(attack:true);
            rogue.Check(rogue.Sim.ResourceAmount(rogue.Me)>=left+rules.energy_on_hit,"successful attack restores energy");
            var fighter=Test("gorn",2);
            for(int use=1;use<=4;use++)
            {
                if(use>1)fighter.Wait((uint)(13*(use-1)*MatchMotion.TickRate));
                fighter.Step(2);
                fighter.Check(fighter.Sim.ResourceAmount(fighter.Me)==use%4,"build and spend skill charges");
                float multiplier=fighter.Sim.SkillPowerFactor(fighter.Me,1,kits["gorn"].skills[1].name_key);
                fighter.Check(Math.Abs(multiplier-(use==3?1+rules.charge_power:1))<.001f,"next cast multiplier");
            }
            rules.mana_cost[0]=rules.mana;
            var dry=Test("iskra");
            dry.Step(1);dry.Wait(150);
            dry.Check(!dry.Sim.CanFundSkill(dry.Me,1)&&dry.Sim.SkillCooldown(1)==0,"ready cooldown with insufficient mana");
            dry.Step(1);
            dry.Check(dry.Sim.SkillCue(1)==1,"insufficient reserve blocks cast");
            dry.Sim.ApplyGuardianDamage(dry.Me,10000);
            dry.Wait(dry.Sim.PlayerAt(dry.Me).RespawnAt);
            dry.Check(dry.Sim.ResourceAmount(dry.Me)==rules.mana,"full mana after respawn");
        }
        Console.WriteLine("PASS both teams: mana, energy on hit, charges, invalid casts, cooldown and respawn.");
    }
}
