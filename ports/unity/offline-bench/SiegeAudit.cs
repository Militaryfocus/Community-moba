using System.Numerics;
using Rubezh.Simulation;

// One record per attacking team and target lane, over the same match prefix.
// Hits come from settlement, so an expiring shield never counts as damage.
internal sealed class SiegeAudit
{
    private sealed class Tower
    {
        public double HeroHp, CreepHp, HeroShield, CreepShield;
        public long ShieldGoldMilli;
        public uint FirstTick, PressureTicks, UndefendedTicks, RoamTicks, JungleTick, WaveTick;
        public uint FirstPressure, FirstDefender, RoamDefender, JungleDefender;
        public string Source = "none";
        public int Actor;
    }

    private readonly OfflineSkirmish fight;
    private readonly LaneCombat lanes;
    private readonly int seed, leg;
    private readonly Tower?[] towers;
    private uint firstTick;

    public SiegeAudit(OfflineSkirmish fight, LaneCombat lanes, int seed, int leg)
    {
        if (!lanes.HasThreeRoutes) throw new ArgumentException("Siege audit requires three lanes.");
        this.fight = fight;
        this.lanes = lanes;
        this.seed = seed;
        this.leg = leg;
        towers = new Tower?[lanes.Objectives.BuildingCount];
        for (int i = 0; i < towers.Length; i++)
        {
            var building = lanes.Objectives.BuildingAt(i);
            if (!building.IsCore && building.Tier == 0) towers[i] = new Tower();
        }
        lanes.StructureDamaged += Record;
    }

    private void Record(LaneCombat.StructureHit hit)
    {
        if (towers[hit.Index] is not { } tower) return;
        if (hit.CreepId > 0)
        {
            tower.CreepHp += hit.Hp;
            tower.CreepShield += hit.Shield;
        }
        else
        {
            tower.HeroHp += hit.Hp;
            tower.HeroShield += hit.Shield;
            tower.ShieldGoldMilli += hit.ShieldGoldMilli;
        }
        if (lanes.Objectives.BuildingAt(hit.Index).Health > 0f) return;
        firstTick = tower.FirstTick = hit.Tick;
        tower.Source = hit.Lord ? "lord" : hit.CreepId > 0 ? "creep" : "hero";
        tower.Actor = hit.CreepId > 0 ? hit.CreepId :
            (uint)hit.HeroIndex < (uint)fight.PlayerCount ? fight.PlayerAt(hit.HeroIndex).Hero.Spec.Id : 0;
    }

    // Sample after each tick, including all hits in the first destruction tick.
    // Count presence of living heroes and non-summoned attackers in tower range.
    public void Observe()
    {
        uint tick = fight.TickIndex;
        if (firstTick != 0 && tick > firstTick) return;
        for (int i = 0; i < towers.Length; i++)
        {
            if (towers[i] is not { } tower) continue;
            var target = lanes.Objectives.BuildingAt(i);
            bool pressure = false, defended = false, roam = false, jungle = false;
            for (int j = 0; j < fight.PlayerCount; j++)
            {
                var player = fight.PlayerAt(j);
                float reach = lanes.TowerReach + player.Hero.Spec.BodyRadius;
                if (!player.Alive || Vector2.DistanceSquared(player.Hero.Position, target.Position) > reach * reach)
                    continue;
                if (player.Hero.Spec.Team == target.Team)
                {
                    defended = true;
                    roam |= fight.PositionRole(j)==ArenaRole.Roam;
                    jungle |= fight.PositionRole(j)==ArenaRole.Jungle;
                    continue;
                }
                pressure = true;
                var role = fight.PositionRole(j);
                if (role == ArenaRole.Roam) tower.RoamTicks++;
                if (role == ArenaRole.Jungle && tower.JungleTick == 0) tower.JungleTick = tick;
            }
            for (int j = 0; j < lanes.Creeps.Count; j++)
            {
                var creep = lanes.Creeps[j];
                if (creep.IsSummon || creep.Health <= 0f || creep.Team == target.Team || creep.Route != target.Route)
                    continue;
                float reach = lanes.TowerReach + creep.BodyRadius;
                if (Vector2.DistanceSquared(creep.Position, target.Position) > reach * reach) continue;
                pressure = true;
                if (tower.WaveTick == 0) tower.WaveTick = tick;
                break;
            }
            if (!pressure) continue;
            if(tower.FirstPressure==0)tower.FirstPressure=tick;
            if(defended&&tower.FirstDefender==0)tower.FirstDefender=tick;
            if(roam&&tower.RoamDefender==0)tower.RoamDefender=tick;
            if(jungle&&tower.JungleDefender==0)tower.JungleDefender=tick;
            tower.PressureTicks++;
            if (!defended) tower.UndefendedTicks++;
        }
        if (firstTick != 0) lanes.StructureDamaged -= Record;
    }

    public void Finish()
    {
        lanes.StructureDamaged -= Record;
        for (int i = 0; i < towers.Length; i++)
        {
            if (towers[i] is not { } t) continue;
            var b = lanes.Objectives.BuildingAt(i);
            Console.Error.WriteLine(FormattableString.Invariant(
                $"SIEGE_AUDIT seed={seed} leg={leg} team={1-b.Team} route={b.Route} first_tick={t.FirstTick} source={t.Source} actor={t.Actor} hero_hp={t.HeroHp:F3} creep_hp={t.CreepHp:F3} hero_shield={t.HeroShield:F3} creep_shield={t.CreepShield:F3} shield_gold={t.ShieldGoldMilli / 1000m:F3} pressure_ticks={t.PressureTicks} undefended_ticks={t.UndefendedTicks} roam_ticks={t.RoamTicks} jungle_tick={t.JungleTick} wave_tick={t.WaveTick} first_pressure={t.FirstPressure} first_defender={t.FirstDefender} roam_defender={t.RoamDefender} jungle_defender={t.JungleDefender}"));
        }
    }
}
