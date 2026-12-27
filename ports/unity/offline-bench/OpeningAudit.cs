using Rubezh.Simulation;

// Opt-in, read-only diagnostics. Keep the 106 s checkpoint fixed across
// versions: in ARENA-13 it was one second before the first rally notice.
internal sealed class OpeningAudit
{
    internal const uint SampleTick = 106 * MatchMotion.TickRate;
    private readonly OfflineSkirmish fight;
    private readonly string key;
    private readonly int[] earned;
    private readonly uint[] firstCast;

    internal OpeningAudit(OfflineSkirmish fight, int seed, int leg, bool picker, bool inverted)
    {
        this.fight = fight;
        key = $"seed={seed} leg={leg} picker={(picker?1:0)} inverted={(inverted?1:0)}";
        earned = Enumerable.Repeat(-1,fight.PlayerCount).ToArray();
        firstCast = new uint[fight.PlayerCount];
        fight.FarmSkillCast += RecordCast;
    }

    private void RecordCast(int hero, uint tick)
    {
        if (firstCast[hero]==0) firstCast[hero]=tick;
    }

    internal void Snapshot()
    {
        for (int i=0;i<earned.Length;i++) earned[i]=fight.Economy!.TotalGold(i);
    }

    internal void Finish()
    {
        fight.FarmSkillCast -= RecordCast;
        for (int i=0;i<earned.Length;i++)
        {
            var actor=fight.PlayerAt(i).Hero.Spec;
            var role=fight.PositionRole(i) ?? throw new InvalidOperationException("Missing role for opening audit");
            Console.Error.WriteLine($"ROLE_AUDIT {key} team={actor.Team} role={role} gold106={earned[i]} farm_skill_tick={firstCast[i]} navigation_stall_ticks={fight.NavigationStalls(i)}");
        }
    }
}
