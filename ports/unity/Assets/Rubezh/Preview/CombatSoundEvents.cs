using System;
using System.Numerics;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    // Reads only confirmed events after each simulation tick. No Input or animation callbacks.
    internal sealed class CombatSoundEvents
    {
        private readonly OfflineSkirmish match;
        private int listener;
        private readonly int team;
        private readonly float hitMinimum;
        private readonly float radiusSquared;
        private readonly string[,] skillClips;
        private readonly uint[,] lastSkill;
        private readonly uint[] lastShot;
        private readonly bool[] wasAlive, wasVisible, towerAlive;
        private readonly int[] kills, streak, deaths;
        private uint observedTick, bossPhaseStart;
        private int currentLevel, totalKills, blessingRoute = -1;
        private bool bossAlive, choosing;
        private GuardianEncounter.Stance bossPhase;

        internal CombatSoundEvents(OfflineSkirmish match, int listenerIndex, string[] heroes,
            float hitMinimum, float audibleRadius)
        {
            this.match = match;
            listener = listenerIndex;
            team = match.PlayerAt(listener).Hero.Spec.Team;
            this.hitMinimum = hitMinimum;
            radiusSquared = audibleRadius * audibleRadius;
            int n = match.PlayerCount;
            if (heroes.Length != n) throw new ArgumentException("Hero audio roster size does not match the match.");
            skillClips = new string[n, 3];
            lastSkill = new uint[n, 3];
            lastShot = new uint[n];
            wasAlive = new bool[n];
            wasVisible = new bool[n];
            kills = new int[n];
            deaths = new int[n];
            streak = new int[n];
            var structures = match.Lanes?.Objectives;
            towerAlive = new bool[structures?.BuildingCount ?? 0];
            observedTick = match.TickIndex;
            totalKills = match.Score(0) + match.Score(1);
            currentLevel = match.Economy?.Level(listener) ?? 1;
            for (int i = 0; i < n; i++)
            {
                var current = match.PlayerAt(i);
                wasAlive[i] = current.Alive;
                wasVisible[i] = match.CanSeeHero(team, i);
                lastShot[i] = current.LastShot;
                kills[i] = match.ResultRow(i).Kills;
                deaths[i] = match.ResultRow(i).Deaths;
                for (int slot = 0; slot < 3; slot++)
                {
                    skillClips[i, slot] = heroes[i] + "_skill_" + (slot + 1);
                    lastSkill[i, slot] = match.HeroSkillCue(i, slot + 1);
                }
            }
            if (structures != null)
                for (int i = 0; i < towerAlive.Length; i++)
                    towerAlive[i] = structures.BuildingAt(i).Health > 0f;
            if (match.Guardian is { } boss)
            {
                bossAlive = boss.Alive;
                bossPhaseStart = boss.PhaseStart;
                bossPhase = boss.Phase;
                var reward = boss.Reward(team);
                choosing = reward.Selecting;
                if (!choosing && reward.Remaining > 0) blessingRoute = reward.Route;
            }
        }

        internal void SetListener(int index)
        {
            if(index==listener || (uint)index>=(uint)match.PlayerCount ||
                match.PlayerAt(index).Hero.Spec.Team!=team)return;
            listener=index;
            currentLevel=match.Economy?.Level(listener)??1;
        }

        internal void AfterTick(Action<string, bool> cue)
        {
            uint tick = match.TickIndex;
            if (tick <= observedTick) return;
            observedTick = tick;
            if (match.Ended)
            {
                cue(match.WinningTeam == team ? "RESULT_WIN" :
                    match.WinningTeam.HasValue ? "RESULT_LOSE" : "", true);
                return;
            }
            var listenerAt = match.PlayerAt(listener).Hero.Position;
            int score = match.Score(0) + match.Score(1);
            bool first = totalKills == 0 && score > 0;
            if (first) cue("BATTLE_FIRST_BLOOD", true);
            totalKills = score;
            if (match.BountyEndedTick == tick) cue("BATTLE_BOUNTY_ENDED", true);

            for (int i = 0; i < match.PlayerCount; i++)
            {
                var p = match.PlayerAt(i);
                var stats = match.ResultRow(i);
                if (stats.Deaths > deaths[i]) streak[i] = 0;
                if (stats.Kills > kills[i])
                {
                    streak[i] += stats.Kills - kills[i];
                    if (streak[i] is >= 2 and <= 5 && !first) cue("BATTLE_KILL_STREAK_" + streak[i], true);
                }
                deaths[i] = stats.Deaths;
                kills[i] = stats.Kills;
                bool audible = i == listener || Vector2.DistanceSquared(p.Hero.Position, listenerAt) <= radiusSquared;
                bool visible = p.Alive ? match.CanSeeHero(team, i) :
                    match.UsesTeamVision ? match.CanSeeCorpse(team,i) : wasVisible[i];
                if (audible && visible)
                {
                    if (wasAlive[i] && !p.Alive) cue("death", false);
                    else
                    {
                        if (lastShot[i] != p.LastShot && p.LastShot != 0) cue("attack", false);
                        var hit = match.CombatHitAt(i);
                        if (hit.Tick == tick && hit.Damage >= hitMinimum) cue("hit", false);
                    }
                }
                for (int slot = 0; slot < 3; slot++)
                {
                    uint skill = match.HeroSkillCue(i, slot + 1);
                    if (skill != 0 && skill != lastSkill[i, slot] && audible && visible) cue(skillClips[i, slot], false);
                    lastSkill[i, slot] = skill;
                }
                lastShot[i] = p.LastShot;
                wasAlive[i] = p.Alive;
                wasVisible[i] = p.Alive && visible;
            }

            int level = match.Economy?.Level(listener) ?? currentLevel;
            if (level > currentLevel) cue("level_up", false);
            currentLevel = level;
            if (match.Lanes is { } lanes)
                for (int i = 0; i < towerAlive.Length; i++)
                {
                    var b = lanes.Objectives.BuildingAt(i);
                    if (!b.IsCore && towerAlive[i] && b.Health <= 0f) cue("BATTLE_TOWER_FALL", true);
                    towerAlive[i] = b.Health > 0f;
                }
            if (match.Guardian is { } boss)
            {
                if (bossAlive && !boss.Alive && boss.LastWinningTeam >= 0) cue("BATTLE_GUARDIAN_FALL", true);
                if (boss.PhaseStart != bossPhaseStart || boss.Phase != bossPhase)
                {
                    if (Vector2.DistanceSquared(boss.Position, listenerAt) <= radiusSquared &&
                        match.CanSeeGuardian(team))
                    {
                        if (boss.Phase == GuardianEncounter.Stance.Windup) cue("guardian_windup", false);
                        if (boss.Phase == GuardianEncounter.Stance.Impact) cue("guardian_impact", false);
                    }
                    bossPhaseStart = boss.PhaseStart;
                    bossPhase = boss.Phase;
                }
                bossAlive = boss.Alive;
                var reward = boss.Reward(team);
                if (!reward.Selecting && reward.Remaining > 0 && (choosing || blessingRoute != reward.Route))
                    cue(reward.Route == 0 ? "BATTLE_GUARDIAN_BLESS_LEFT" : "BATTLE_GUARDIAN_BLESS_RIGHT", true);
                blessingRoute = reward.Selecting || reward.Remaining == 0 ? -1 : reward.Route;
                choosing = reward.Selecting;
            }
        }
    }
}
