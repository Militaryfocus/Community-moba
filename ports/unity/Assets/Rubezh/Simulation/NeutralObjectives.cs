#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Rubezh.Simulation
{
    // One deterministic host for both neutral encounters. No renderer or transport dependencies.
    public sealed class NeutralObjectives
    {
        public enum CampPhase { Guard, Chase, Windup, Return }
        [Serializable] public sealed class RiverBot
        {
            public float min_hp_frac = 0f, join_radius = 0f, approach_notice_sec = 0f, rally_radius = 0f;
            public int join_limit = 0;
        }
        [Serializable] public sealed class RiverData
        {
#pragma warning disable CS0649
            public float first_sec, interval_sec, last_sec, body_radius, hp, attack_range, damage, cooldown_sec, blink_sec;
            public float reward_xp, shield, shield_sec, reward_radius, contest_radius;
            public int contest_min_team;
            public RiverBot? bot;
#pragma warning restore CS0649
        }
        [Serializable] public sealed class CampData
        {
#pragma warning disable CS0649
            public float body_radius, hp, damage, bite_range, engage_radius, leash_radius, chase_speed, return_speed;
            public float windup_sec, recovery_sec, attack_half_deg, respawn_sec, heal_ratio, haste_mult, haste_sec, return_max_sec;
            public float minor_hp_mult, minor_damage_mult, minor_respawn_sec;
#pragma warning restore CS0649
        }
        public readonly struct CampSite
        {
            public readonly Vector2 Center;
            public readonly Vector2[] Members;
            public readonly bool Haste, Minor;
            public CampSite(Vector2 center, Vector2[] members, bool haste, bool minor = false)
            {
                if (haste && minor) throw new ArgumentException("Minor camp cannot grant haste.");
                Center = center; Members = members; Haste = haste; Minor = minor;
            }
        }
        public sealed class Monster
        {
            public Vector2 Position { get; internal set; }
            public Vector2 Home { get; }
            public float Radius { get; }
            public float Health { get; internal set; }
            public float MaxHealth { get; }
            public bool Alive => Health > 0;
            public CampPhase Phase { get; internal set; }
            public float Facing { get; internal set; }
            public uint ImpactAt { get; internal set; }
            public uint RespawnAt { get; internal set; }
            internal uint ReturnAt, CooldownAt;
            internal int TargetId = -1;
            internal Monster(Vector2 p, float radius, float health)
            {
                Position = Home = p; Radius = radius; Health = MaxHealth = health;
            }
        }

        private readonly RiverData river;
        private readonly CampData camps;
        private readonly List<uint> spawnTicks = new List<uint>();
        private readonly Vector2[] riverSites;
        private readonly CampSite[] sites;
        private readonly List<Monster> monsters = new List<Monster>();
        private readonly List<int> siteOf = new List<int>();
        private readonly Dictionary<int, uint> hasteUntil = new Dictionary<int, uint>();
        private readonly int[] kills = new int[2];
        private readonly int firstSite;
        private readonly float campXp;
        private int next;
        private bool contested;
        private Monster? spirit;
        public Monster? Spirit => spirit;
        public uint SpiritBlinkUntil { get; private set; }
        public int SpiritSpawns => next;
        public int SpiritContests { get; private set; }
        public int SpiritKills(int team) => kills[team];
        public int CampKills { get; private set; }
        public int CampSiteCount => sites.Length;
        public Vector2 CampSitePosition(int index) => sites[index].Center;
        public bool IsHasteCamp(int monsterIndex) => sites[siteOf[monsterIndex]].Haste;
        public bool IsMinorCamp(int monsterIndex) => sites[siteOf[monsterIndex]].Minor;
        // A single camp label avoids overlapping two labels for the paired monsters.
        public int ClosestActiveCamp(Vector2 observer, float radius,OfflineSkirmish? match=null,int team=0)
        {
            if (!(radius > 0) || float.IsInfinity(radius)) return -1;
            float best = radius * radius;
            int index = -1;
            for (int i = 0; i < monsters.Count; i++)
            {
                var m = monsters[i];
                if (!m.Alive || m.Phase == CampPhase.Return) continue;
                if(match?.UsesTeamVision==true && !match.CanSeePoint(team,m.Position,m.Radius))continue;
                float distance = Vector2.DistanceSquared(observer, m.Position);
                if (distance > best || (index >= 0 && distance == best) || float.IsNaN(distance)) continue;
                best = distance;
                index = i;
            }
            return index;
        }
        public float CampBiteRange => camps.bite_range;
        public float CampAttackHalfAngle => camps.attack_half_deg;
        public IReadOnlyList<Monster> Monsters => monsters;
        internal RiverBot? RiverTactics { get; set; }
        public Action<int, float>? AwardXp { get; set; }
        public Action<int, string>? AwardGold { get; set; }
        public Func<Vector2, Vector2, float, Vector2>? MoveMonster { get; set; }
        private Func<Vector2,Vector2,float,Vector2,float,Vector2>? moveLeashed;

        internal void ConfigureMotion(MatchMotion motion,bool constrained)
        {
            MoveMonster=motion.MoveOtherBody;
            if(!constrained)return;
            // Homes are also the return/respawn endpoints. Validate once
            // against all currently present solids, including the boss.
            for(int i=0;i<monsters.Count;i++)
            {
                var m=monsters[i];
                if(!motion.IsBodyLegal(m.Home,m.Radius)||!InRange(m.Home,sites[siteOf[i]].Center,camps.leash_radius))
                    throw new ArgumentException("Illegal neutral camp home.");
            }
            foreach(var site in riverSites)
                if(!motion.IsBodyLegal(site,river.body_radius))
                    throw new ArgumentException("Illegal spirit spawn.");
            moveLeashed=motion.MoveOtherBodyWithinLeash;
        }
        public Func<int, bool>? CanSeeHero { get; set; }

        public NeutralObjectives(RiverData river, Vector2[] riverSites, CampData camps, CampSite[] sites,
            int seed, float campXp)
        {
            if (riverSites.Length != 2 || !(river.hp > 0 && river.body_radius > 0 &&
                river.first_sec > 0 && river.interval_sec > 0 && river.last_sec >= river.first_sec &&
                river.attack_range > 0 && river.damage > 0 && river.cooldown_sec > 0 && river.contest_min_team > 0))
                throw new ArgumentException("Missing River Spirit balance or sites.");
            if (!(camps.hp > 0 && camps.body_radius > 0 && camps.chase_speed > 0 &&
                camps.return_speed > 0 && camps.leash_radius > 0 && camps.respawn_sec > 0) || sites.Length == 0)
                throw new ArgumentException("Missing neutral camp balance or sites.");
            this.river = river; this.riverSites = riverSites; this.camps = camps;
            this.sites = sites; this.campXp = campXp;
            firstSite = (seed % riverSites.Length + riverSites.Length) % riverSites.Length;
            var first = SkillTiming.Ticks(river.first_sec);
            var interval = Math.Max(1u, SkillTiming.Ticks(river.interval_sec));
            var last = SkillTiming.Ticks(river.last_sec);
            for (var when = first; when < last; when += interval) spawnTicks.Add(when);
            spawnTicks.Add(last);
            for (int site = 0; site < sites.Length; site++)
            {
                if (sites[site].Members.Length == 0) throw new ArgumentException("Empty neutral camp.");
                if (sites[site].Minor && (!(camps.minor_hp_mult > 0f && camps.minor_hp_mult <= 1f) ||
                    !(camps.minor_damage_mult > 0f && camps.minor_damage_mult <= 1f) ||
                    !(camps.minor_respawn_sec > 0f) || float.IsInfinity(camps.minor_respawn_sec)))
                    throw new ArgumentException("Invalid minor camp balance.");
                foreach (var member in sites[site].Members)
                {
                    monsters.Add(new Monster(member, camps.body_radius, camps.hp * (sites[site].Minor ? camps.minor_hp_mult : 1f)));
                    siteOf.Add(site);
                }
            }
        }

        private static uint Duration(float seconds) => Math.Max(1u, SkillTiming.Ticks(seconds));
        private static float Distance(Vector2 a, Vector2 b) => Vector2.Distance(a, b);
        private static bool InRange(Vector2 a, Vector2 b, float radius) =>
            Vector2.DistanceSquared(a, b) <= radius * radius;
        private static float ToMonsterEdge(Monster creature, MatchMotion.HeroState hero) =>
            Math.Max(0f, Distance(creature.Position, hero.Position) - creature.Radius);
        private static float ToHeroEdge(Monster creature, MatchMotion.HeroState hero) =>
            Math.Max(0f, Distance(creature.Position, hero.Position) - hero.Spec.BodyRadius);
        private static bool ValidDamage(float damage) => damage > 0 && !float.IsInfinity(damage);
        public float MovementMultiplier(int playerIndex, uint tick) =>
            hasteUntil.TryGetValue(playerIndex, out var end) && tick < end ? camps.haste_mult : 1f;
        public void ClearHaste(int playerIndex) => hasteUntil.Remove(playerIndex);
        public Vector2? NextSpiritPosition(uint tick, float notice)
        {
            if (next >= spawnTicks.Count || spawnTicks[next] > (ulong)tick + SkillTiming.Ticks(notice)) return null;
            return riverSites[(firstSite + next) % riverSites.Length];
        }

        internal void BeginTick(OfflineSkirmish match)
        {
            uint tick = match.TickIndex;
            if (next < spawnTicks.Count && tick == spawnTicks[next])
            {
                spirit = new Monster(riverSites[(firstSite + next) % riverSites.Length], river.body_radius, river.hp);
                next++;
                contested = false;
                SpiritBlinkUntil = 0;
            }
            foreach (var monster in monsters)
            {
                if (monster.Alive || monster.RespawnAt == 0 || tick < monster.RespawnAt) continue;
                monster.Health = monster.MaxHealth;
                monster.Position = monster.Home;
                monster.Phase = CampPhase.Guard;
                monster.RespawnAt = monster.CooldownAt = monster.ImpactAt = 0;
                monster.TargetId = -1;
            }
        }

        internal bool TryAttackObjective(OfflineSkirmish match, MatchMotion.HeroState hero, Monster target, float reach, float damage)
        {
            if (!target.Alive || ToMonsterEdge(target, hero) > reach ||
                (match.UsesTeamVision && !match.CanSeePoint(hero.Spec.Team, target.Position, target.Radius))) return false;
            if (target == spirit) return HitSpirit(match, hero, damage);
            int i = monsters.IndexOf(target);
            return i >= 0 && HitCamp(match, i, hero, damage);
        }

        internal bool TryAutoAttack(OfflineSkirmish match, MatchMotion.HeroState hero, float reach, float damage)
        {
            if (spirit is { Alive: true } target && ToMonsterEdge(target, hero) <= reach &&
                (!match.UsesTeamVision || match.CanSeePoint(hero.Spec.Team, target.Position, target.Radius)))
                return HitSpirit(match, hero, damage);
            int best = -1;
            float closest = reach + 0.0001f;
            for (int i = 0; i < monsters.Count; i++)
            {
                float edge = ToMonsterEdge(monsters[i], hero);
                if (edge >= closest || !CanHitCamp(i, hero) || (match.UsesTeamVision &&
                    !match.CanSeePoint(hero.Spec.Team, monsters[i].Position, monsters[i].Radius))) continue;
                best = i; closest = edge;
            }
            return best >= 0 && HitCamp(match, best, hero, damage);
        }

        internal bool TryBoltHit(OfflineSkirmish match, MatchMotion.HeroState hero, BoltMotion.State bolt,
            BoltMotion.Config config, float maxCenterDistance = float.PositiveInfinity,
            Vector2? segmentStart=null,float wallEntry=float.PositiveInfinity)
        {
            int best = -2;
            if (spirit is { Alive: true } target)
            {
                float distance = BoltMotion.ImpactScore(bolt,config,target.Position,target.Radius,segmentStart,wallEntry);
                if (distance < maxCenterDistance)
                {
                    best = -1;
                    maxCenterDistance = distance;
                }
            }
            for (int i = 0; i < monsters.Count; i++)
            {
                var monster = monsters[i];
                float distance = BoltMotion.ImpactScore(bolt,config,monster.Position,monster.Radius,segmentStart,wallEntry);
                if (distance >= maxCenterDistance || !CanHitCamp(i, hero)) continue;
                best = i; maxCenterDistance = distance;
            }
            return best == -1 ? HitSpirit(match, hero, config.Damage) :
                best >= 0 && HitCamp(match, best, hero, config.Damage);
        }

        internal void TryAreaDamage(OfflineSkirmish match, MatchMotion.HeroState hero, Vector2 center, float radius, float damage)
        {
            if (spirit is { Alive: true } target && InRange(center, target.Position, radius + target.Radius))
                HitSpirit(match, hero, damage);
            for (int i = 0; i < monsters.Count; i++)
            {
                var monster = monsters[i];
                if (InRange(center, monster.Position, radius + monster.Radius)) HitCamp(match, i, hero, damage);
            }
        }

        internal Vector2? AimTarget(OfflineSkirmish match,MatchMotion.HeroState hero)
        {
            if (spirit is { Alive: true } target && ToMonsterEdge(target, hero) <= river.attack_range &&
                (!match.UsesTeamVision || match.CanSeePoint(hero.Spec.Team,target.Position,target.Radius)))
                return target.Position;
            int best = -1;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < monsters.Count; i++)
            {
                float edge = ToMonsterEdge(monsters[i], hero);
                if (!CanHitCamp(i, hero) || edge >= nearest ||
                    (match.UsesTeamVision && !match.CanSeePoint(hero.Spec.Team,monsters[i].Position,monsters[i].Radius))) continue;
                best = i; nearest = edge;
            }
            return best < 0 ? null : monsters[best].Position;
        }

        private bool CanHitCamp(int i, MatchMotion.HeroState hero) => monsters[i].Alive &&
            monsters[i].Phase != CampPhase.Return && InRange(hero.Position, sites[siteOf[i]].Center, camps.leash_radius);

        private bool HitSpirit(OfflineSkirmish match, MatchMotion.HeroState hero, float damage)
        {
            if (spirit is not { Alive: true } target || !ValidDamage(damage)) return false;
            target.TargetId = hero.Spec.Id;
            SpiritBlinkUntil = match.TickIndex + Duration(river.blink_sec);
            target.Health = Math.Max(0, target.Health - damage);
            if (target.Alive) return true;
            CountContest(match, target.Position);
            SpiritBlinkUntil = 0;
            int team = hero.Spec.Team;
            kills[team]++;
            match.CreditEconomyRiver(team, river.reward_xp);
            AwardGold?.Invoke(team, "river_spirit_team_gold");
            for (int i = 0; i < match.PlayerCount; i++)
            {
                var member = match.PlayerAt(i);
                if (!member.Alive || member.Hero.Spec.Team != team) continue;
                AwardXp?.Invoke(i, river.reward_xp);
                if (InRange(member.Hero.Position, target.Position, river.reward_radius))
                    match.GrantNeutralShield(i, river.shield, match.TickIndex + Duration(river.shield_sec));
            }
            return true;
        }

        private bool HitCamp(OfflineSkirmish match, int i, MatchMotion.HeroState hero, float damage)
        {
            if (!CanHitCamp(i, hero) || !ValidDamage(damage)) return false;
            var monster = monsters[i];
            if (monster.Phase != CampPhase.Windup)
            {
                monster.TargetId = hero.Spec.Id;
                monster.Phase = CampPhase.Chase;
            }
            monster.Health = Math.Max(0, monster.Health - damage);
            if (monster.Alive) return true;
            monster.Position = monster.Home;
            monster.Phase = CampPhase.Guard;
            monster.TargetId = -1;
            CampKills++;
            int attacker = Find(match, hero.Spec.Id, false);
            if (attacker >= 0)
            {
                match.CreditEconomyCamp(attacker);
                AwardXp?.Invoke(attacker, campXp);
                AwardGold?.Invoke(attacker, "camp_last_hit_gold");
                var player = match.PlayerAt(attacker);
                if (player.Alive && sites[siteOf[i]].Haste)
                    hasteUntil[attacker] = match.TickIndex + Duration(camps.haste_sec);
                else if (player.Alive && !sites[siteOf[i]].Minor)
                    match.GrantNeutralHeal(attacker, match.MaxHealth(attacker) * camps.heal_ratio);
            }
            int site = siteOf[i];
            for (int j = 0; j < monsters.Count; j++)
                if (siteOf[j] == site && monsters[j].Alive) return true;
            uint respawn = match.TickIndex + Duration(sites[site].Minor ? camps.minor_respawn_sec : camps.respawn_sec);
            for (int j = 0; j < monsters.Count; j++)
                if (siteOf[j] == site) monsters[j].RespawnAt = respawn;
            return true;
        }

        private static int Find(OfflineSkirmish match, int id, bool living = true)
        {
            if (id < 0) return -1;
            for (int index = 0; index < match.PlayerCount; index++)
            {
                var p = match.PlayerAt(index);
                if (p.Hero.Spec.Id == id && (!living || p.Alive)) return index;
            }
            return -1;
        }

        private void CountContest(OfflineSkirmish match, Vector2 center)
        {
            if (contested) return;
            int blue = 0, red = 0;
            for (int i = 0; i < match.PlayerCount; i++)
            {
                var p = match.PlayerAt(i);
                if (!p.Alive || !InRange(p.Hero.Position, center, river.contest_radius)) continue;
                if (p.Hero.Spec.Team == 0) blue++; else red++;
            }
            if (blue >= river.contest_min_team && red >= river.contest_min_team)
            {
                contested = true;
                SpiritContests++;
            }
        }

        internal void Fight(OfflineSkirmish match)
        {
            if (spirit is { Alive: true } target)
            {
                uint tick = match.TickIndex;
                CountContest(match, target.Position);
                int victim = Find(match, target.TargetId);
                if (victim >= 0 && tick >= target.CooldownAt && ToHeroEdge(target, match.PlayerAt(victim).Hero) <= river.attack_range)
                {
                    match.ApplyGuardianDamage(victim, river.damage);
                    target.CooldownAt = tick + Duration(river.cooldown_sec);
                }
            }
            for (int i = 0; i < monsters.Count; i++) if (monsters[i].Alive) FightCamp(match, i);
        }

        private Vector2 Step(Vector2 from, Vector2 delta, float speed, float radius,Vector2? leashCenter=null)
        {
            float squared = delta.LengthSquared();
            if (squared <= 0.0000001f) return from;
            float distance = speed / MatchMotion.TickRate;
            if (squared > distance * distance) delta *= distance / MathF.Sqrt(squared);
            if(leashCenter.HasValue&&moveLeashed!=null)
                return moveLeashed(from,delta,radius,leashCenter.Value,camps.leash_radius);
            return MoveMonster?.Invoke(from, delta, radius) ?? (from + delta);
        }

        private void FightCamp(OfflineSkirmish match, int idx)
        {
            var m = monsters[idx];
            var center = sites[siteOf[idx]].Center;
            uint now = match.TickIndex;
            if (m.Phase == CampPhase.Return)
            {
                Vector2 back = m.Home - m.Position;
                float margin = Math.Max(camps.return_speed / MatchMotion.TickRate, .15f);
                if (back.LengthSquared() <= margin * margin || now >= m.ReturnAt + Duration(camps.return_max_sec))
                {
                    m.Position = m.Home; m.Health = m.MaxHealth;
                    m.Phase = CampPhase.Guard; m.CooldownAt = 0; m.TargetId = -1;
                    return;
                }
                var dest = Step(m.Position, back, camps.return_speed, m.Radius);
                if (Vector2.DistanceSquared(dest, m.Position) < .000025f)
                {
                    float rotation = (idx % 2 == 0 ? 1f : -1f) * MathF.PI * .57f;
                    var turned = new Vector2(back.X * MathF.Cos(rotation) - back.Y * MathF.Sin(rotation),
                        back.X * MathF.Sin(rotation) + back.Y * MathF.Cos(rotation));
                    dest = Step(m.Position, turned, camps.return_speed, m.Radius);
                }
                var direction = dest - m.Position;
                m.Facing = MathF.Atan2(direction.Y, direction.X);
                m.Position = dest;
                return;
            }
            int victim = Find(match, m.TargetId);
            if (m.Phase == CampPhase.Windup)
            {
                if (now < m.ImpactAt) return;
                m.ImpactAt = 0; m.Phase = CampPhase.Chase; m.CooldownAt = now + Duration(camps.recovery_sec);
                if (victim < 0) return;
                var h = match.PlayerAt(victim).Hero;
                var ray = h.Position - m.Position;
                float length = ray.Length();
                var facing = new Vector2(MathF.Cos(m.Facing), MathF.Sin(m.Facing));
                if (length - h.Spec.BodyRadius <= camps.bite_range && (length < .001f ||
                    Vector2.Dot(ray, facing) >= length * MathF.Cos(camps.attack_half_deg * (MathF.PI / 180f))))
                    match.ApplyGuardianDamage(victim, camps.damage * (sites[siteOf[idx]].Minor ? camps.minor_damage_mult : 1f));
                return;
            }
            if (victim < 0 || !InRange(match.PlayerAt(victim).Hero.Position, center, camps.leash_radius))
            {
                victim = -1;
                float nearest = m.Phase == CampPhase.Guard ? camps.engage_radius : camps.leash_radius;
                for (int i = 0; i < match.PlayerCount; i++)
                {
                    var p = match.PlayerAt(i);
                    if (!p.Alive || CanSeeHero?.Invoke(i) == false) continue;
                    float distance = Distance(p.Hero.Position, center);
                    if (distance >= nearest) continue;
                    victim = i; nearest = distance;
                }
            }
            if (victim < 0 || !InRange(m.Position, center, camps.leash_radius))
            {
                if (m.Phase != CampPhase.Guard)
                {
                    m.Phase = CampPhase.Return; m.ReturnAt = now; m.TargetId = -1;
                }
                return;
            }
            var hTarget = match.PlayerAt(victim).Hero;
            m.Phase = CampPhase.Chase; m.TargetId = hTarget.Spec.Id;
            var towards = hTarget.Position - m.Position;
            if (towards.LengthSquared() > .00001f) m.Facing = MathF.Atan2(towards.Y, towards.X);
            if (ToHeroEdge(m, hTarget) <= camps.bite_range)
            {
                if (now >= m.CooldownAt)
                {
                    m.Phase = CampPhase.Windup;
                    m.ImpactAt = now + Duration(camps.windup_sec);
                }
            }
            else
            {
                if(moveLeashed!=null)
                    m.Position=Step(m.Position,towards,camps.chase_speed,m.Radius,center);
                else
                {
                    var dest=Step(m.Position,towards,camps.chase_speed,m.Radius)-center;
                    float length=dest.Length();
                    m.Position=center+(length>camps.leash_radius?dest*(camps.leash_radius/length):dest);
                }
            }
        }
    }
}
