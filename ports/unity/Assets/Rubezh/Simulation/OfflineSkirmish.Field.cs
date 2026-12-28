#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    [Serializable] public sealed class FieldRules
    {
        public float wisp_offset, wisp_pickup, wisp_reach, wisp_duration, wisp_respawn, wisp_reveal;
        public float cloud_gate, cloud_duration, cloud_speed;
        public float tower_armor, tower_fade, tower_bonus;
        public float escort_hp, escort_speed, escort_radius, escort_heal, escort_period, escort_life, escort_progress, escort_body;
        public float satellite_interval, satellite_hp, satellite_speed, satellite_strike;

        internal void Validate()
        {
            foreach (float n in new[] { wisp_offset, wisp_pickup, wisp_reach, wisp_duration, wisp_respawn,
                wisp_reveal, cloud_gate, cloud_duration, cloud_speed, tower_armor, tower_fade, tower_bonus,
                escort_hp, escort_speed, escort_radius, escort_heal, escort_period, escort_life, escort_progress, escort_body,
                satellite_interval, satellite_hp, satellite_speed, satellite_strike })
                if (!(n > 0f && n <= 10000f)) throw new ArgumentException("Invalid field balance.");
            if (cloud_speed > 1f || escort_heal > 1f || tower_armor > 1f || wisp_respawn < wisp_duration ||
                escort_period < 1f || satellite_interval < 1f || escort_life > 120f || escort_progress > .5f)
                throw new ArgumentException("Invalid field timing or multiplier.");
        }
    }

    public sealed partial class OfflineSkirmish
    {
        public int FieldVariant { get; private set; }
        internal FieldRules FieldBalance { get; private set; } = null!;
        private uint[] fieldUntil = Array.Empty<uint>(), wispReady = Array.Empty<uint>();
        private void SetupField(int field)
        {
            if ((uint)field > 4) throw new ArgumentOutOfRangeException(nameof(field));
            if (field == 0) return;
            FieldBalance = Economy?.RoleRules.field ?? throw new InvalidOperationException("Missing field balance.");
            FieldBalance.Validate();
            FieldVariant = field;
            if (field is 1 or 2) fieldUntil = new uint[PlayerCount];
            if (field == 1) wispReady = new uint[2];
        }

        public Vector2 WispSite(int slot)
        {
            if ((uint)slot >= (uint)wispReady.Length) throw new ArgumentOutOfRangeException(nameof(slot));
            float offset = slot == 0 ? FieldBalance.wisp_offset : -FieldBalance.wisp_offset;
            return new Vector2(-offset, offset);
        }

        public bool WispVisible(int team, int slot) => (uint)slot < (uint)wispReady.Length &&
            TickIndex >= wispReady[slot] && CanSeePoint(team, WispSite(slot), 0f);

        public bool FieldActive(int seat) => (uint)seat < (uint)fieldUntil.Length &&
            hp[seat] > 0f && TickIndex < fieldUntil[seat] && (FieldVariant != 2 || !CloudBlocked(seat));

        private bool CloudBlocked(int seat)
        {
            uint contact = Math.Max(lastShot[seat], combatHitTick[seat]);
            return TickIndex < heroCombatUntil[seat] ||
                (contact > 0 && contact + SecondsToTicks(FieldBalance.cloud_duration) > TickIndex);
        }
        private float FieldHaste(int seat) => FieldVariant == 2 && FieldActive(seat) ? 1f + FieldBalance.cloud_speed : 1f;
        internal float FieldTowerFactor => FieldVariant == 3
            ? 1f / (1f + FieldBalance.tower_armor * Math.Max(0f, 1f - TickIndex /
                (FieldBalance.tower_fade * MatchMotion.TickRate))) : 1f;

        private void UpdateField()
        {
            if (FieldVariant is not (1 or 2)) return;
            var cfg = FieldBalance;
            for (int i = 0; i < PlayerCount; i++)
            {
                if (hp[i] <= 0f) { fieldUntil[i] = 0; continue; }
                if (FieldVariant != 2) continue;
                var actor = motion.HeroAt(i);
                var home = recallData?.Fountain(actor.Spec.Team) ?? EconomyCore(actor.Spec.Team);
                if (CloudBlocked(i)) fieldUntil[i] = 0;
                else if (Vector2.DistanceSquared(actor.Position, home) <= cfg.cloud_gate * cfg.cloud_gate)
                    fieldUntil[i] = TickIndex + SecondsToTicks(cfg.cloud_duration);
            }
            if (FieldVariant != 1) return;
            for (int slot = 0; slot < wispReady.Length; slot++)
            {
                if (TickIndex < wispReady[slot]) continue;
                var site = WispSite(slot);
                int winner = -1;
                float best = float.PositiveInfinity;
                for (int order = 0; order < PlayerCount; order++)
                {
                    int i = CombatActor(order);
                    if (hp[i] <= 0f || FieldActive(i)) continue;
                    var hero = motion.HeroAt(i);
                    float distance = Vector2.DistanceSquared(site, hero.Position);
                    if (distance > cfg.wisp_pickup * cfg.wisp_pickup || distance >= best ||
                        !motion.ClearSight(hero.Position, site)) continue;
                    best = distance;
                    winner = i;
                }
                if (winner < 0) continue;
                fieldUntil[winner] = TickIndex + SecondsToTicks(cfg.wisp_duration);
                wispReady[slot] = TickIndex + SecondsToTicks(cfg.wisp_respawn);
            }
            for (int i = 0; i < PlayerCount; i++)
            {
                if (!FieldActive(i)) continue;
                var carrier = motion.HeroAt(i);
                for (int j = 0; j < PlayerCount; j++)
                {
                    var enemy = motion.HeroAt(j);
                    if (hp[j] <= 0f || enemy.Spec.Team == carrier.Spec.Team ||
                        Vector2.DistanceSquared(carrier.Position, enemy.Position) > cfg.wisp_reach * cfg.wisp_reach ||
                        !motion.ClearSight(carrier.Position, enemy.Position)) continue;
                    RevealToTeam(carrier.Spec.Team, j, cfg.wisp_reveal);
                }
            }
        }

        internal bool AccompanyEscort(int team, Vector2 center, bool heal)
        {
            float radius = FieldBalance.escort_radius;
            bool accompanied = false;
            for (int i = 0; i < PlayerCount; i++)
            {
                var hero = motion.HeroAt(i);
                if (hp[i] <= 0f || hero.Spec.Team != team ||
                    Vector2.DistanceSquared(center, hero.Position) > radius * radius) continue;
                accompanied = true;
                if (!heal) break;
                float max = MaxHealth(i);
                hp[i] = Math.Min(max, hp[i] + max * FieldBalance.escort_heal * HealRate(i));
            }
            return accompanied;
        }

        // A single eligible bot can make the short detour. Its teammates
        // continue their lanes, and any visible fight or team order wins.
        private bool TryFieldMove(int seat, TacticsRules policy, out Vector2 move)
        {
            move = Vector2.Zero;
            if (FieldVariant is not (1 or 4) || Lanes == null) return false;
            var actor = motion.HeroAt(seat);
            int team = actor.Spec.Team;
            bool Eligible(int j) => CanJoin(j, team) && !orders[team].Includes(j) &&
                (FieldVariant == 1 ? !FieldActive(j) && mapRoles[j] is ArenaRole.Jungle or ArenaRole.Roam :
                    mapRoles[j] != ArenaRole.Jungle);
            if (!Eligible(seat)) return false;
            float best = policy.tactical_group_radius * policy.tactical_group_radius;
            Vector2? destination = null;
            void Offer(Vector2 point)
            {
                float d = Vector2.DistanceSquared(actor.Position, point);
                if (d >= best || !motion.ClearSight(actor.Position, point)) return;
                for (int j = 0; j < PlayerCount; j++)
                {
                    if (j == seat || !Eligible(j)) continue;
                    var ally = motion.HeroAt(j);
                    float other = Vector2.DistanceSquared(ally.Position, point);
                    if ((other < d || (other == d && j < seat)) && motion.ClearSight(ally.Position, point)) return;
                }
                best = d;
                destination = point;
            }
            if (FieldVariant == 1)
            {
                for (int i = 0; i < wispReady.Length; i++)
                    if (WispVisible(team, i)) Offer(WispSite(i));
            }
            else
            {
                var units = Lanes.Creeps;
                for (int j = 0; j < units.Count; j++)
                {
                    var unit = units[j];
                    if (unit.Kind == LaneCombat.CreepKind.Escort && unit.Health > 0f && unit.Team == team)
                        Offer(unit.Position);
                }
            }
            if (!destination.HasValue) return false;
            intentions[seat] = BotIntent.Escort;
            float stop = FieldVariant == 1 ? FieldBalance.wisp_pickup : Math.Min(roamFollow, FieldBalance.escort_radius);
            move = SafeApproach(actor, StopNear(actor.Position, destination.Value, stop), policy);
            return true;
        }

        private void WriteFieldState(System.IO.BinaryWriter w)
        {
            w.Write(FieldVariant);
            foreach (uint value in fieldUntil) w.Write(value);
            foreach (uint value in wispReady) w.Write(value);
            if (FieldVariant == 4) Lanes?.WriteEscortState(w);
        }
    }
}
