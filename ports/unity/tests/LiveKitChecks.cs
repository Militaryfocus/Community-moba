using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;
using Status = Rubezh.Simulation.OfflineSkirmish.KitVisualStatus;
using static Rubezh.Simulation.SkillTiming;

internal static partial class LiveKitChecks
{
    // Same map combat, control policy and hero stats as the match. All seats
    // are scripted, structures inert, no items or levelling. Creep tests
    // enable the real first wave and isolate its units on the firing line.
    private sealed class Duel
    {
        public readonly OfflineSkirmish Sim;
        public readonly MatchMotion Motion;
        public readonly int Me, Ally, Foe, Team;
        public readonly Vector2 Forward;
        public readonly OfflineSkirmish.KitSkill Skill;
        public readonly int Slot;
        private readonly string label;

        public Duel(string balance, IReadOnlyDictionary<string, Kit> kits, string id, int slot, int team,
            bool hidden = false, bool wave = false, bool bot = false, string allyId = "mgla", string foeId = "mgla")
        {
            label = $"{id}/{slot}";
            Me = team * 5;
            Ally = Me + 1;
            Foe = (1 - team) * 5;
            Team = team;
            Forward = team == 0 ? Vector2.UnitY : -Vector2.UnitY;
            Slot = slot;
            Skill = kits[id].skills[slot - 1];

            var options = new JsonSerializerOptions { IncludeFields = true };
            T Load<T>(string file) => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(balance, file + ".json")), options)!;
            var map = Load<JsonElement>("../../ports/unity/Art/Map/arena_three_lane");
            float Map(string key) => map.GetProperty(key).GetSingle();
            var routes = map.GetProperty("routes").Deserialize<ArenaRoute[]>(options)!;
            var towers = map.GetProperty("towers").EnumerateArray().Select(t =>
            {
                var p = t.GetProperty("pos");
                return new LaneObjectives.Building(t.GetProperty("team").GetInt32(), new(p[0].GetSingle(), p[1].GetSingle()),
                    100f, false, t.GetProperty("inner").GetBoolean(), t.GetProperty("route").GetInt32(), t.GetProperty("tier").GetInt32());
            }).ToList();
            var core = new Vector2(Map("core_x"), Map("core_z"));
            towers.Add(new(0, -core, 100f, true, false));
            towers.Add(new(1, core, 100f, true, false));
            var creeps = Load<LaneCombat.CreepData>("creep");
            creeps.enabled = wave;
            var idle = new LaneCombat.DefenseData { hero_damage_mult_without_creeps = 1f, creep_damage_mult = 1f };
            var lanes = new LaneCombat(towers, Enumerable.Repeat(.5f, towers.Count).ToArray(), creeps, idle, idle, core.Y, routes);
            var hero = Load<JsonElement>("hero_" + id);
            var other = Load<JsonElement>("hero_mgla");
            var allyHero = allyId == "mgla" ? other : Load<JsonElement>("hero_" + allyId);
            var foeHero = foeId == "mgla" ? other : Load<JsonElement>("hero_" + foeId);
            var roster = new List<MatchMotion.HeroSpec>();
            var attacks = new Dictionary<int, OfflineSkirmish.BasicAttack>();
            var loadout = new Dictionary<int, Kit>();
            for (int i = 0; i < 10; ++i)
            {
                float Read(string key) => (i == Me ? hero : i == Ally ? allyHero : i == Foe ? foeHero : other).GetProperty(key).GetSingle();
                roster.Add(new(i + 1, i / 5, i % 5 - 2, Read("hp_max"), Read("move_speed"), Read("body_radius")));
                attacks[i + 1] = new(Read("attack_range"), Read("attack_damage"), Read("attack_cooldown"));
                loadout[i + 1] = kits[i == Me ? id : i == Ally ? allyId : i == Foe ? foeId : "mgla"];
            }
            Motion = new MatchMotion(roster, Array.Empty<MapMotion.Circle>(), new(Map("half_width"), Map("half_length")),
                Map("move_margin"), 20f, 4f);
            Motion.EnableConstrainedMap();
            Sim = new OfflineSkirmish(Motion, Me + 1, attacks, 6f, 0f, 30f, 120f, lanes: lanes, kits: loadout);
            Place(Me, Vector2.Zero);
            Place(Ally, 3 * Vector2.UnitX);
            Place(Foe, Forward * Distance);
            var bush = new OfflineSkirmish.Brush(Pos(Foe), new(.8f, .8f));
            Sim.ConfigureBrush(hidden ? new[] { bush } : Array.Empty<OfflineSkirmish.Brush>(),
                Map("brush_reveal_sec"), Map("hero_sight_radius"), Map("creep_sight_radius"), bot ? Map("brush_transition_sec") : 0f);
            Sim.ConfigureHardControl(Load<HardControlChain.Rules>("control"));
            Sim.ConfigureBotTactics(Load<OfflineSkirmish.TacticsRules>("bot"));
            if (bot) Sim.BotSkillPolicy = Load<OfflineSkirmish.KitBotPolicy>("bot");
            Sim.ConfigureAuthoritySeats(Enumerable.Range(0, 10).Where(j => !bot || j != Me).ToArray());
        }

        public float Distance => Skill.kind switch
        {
            "projectile" => 5.34f,
            "dash" when !Skill.map_dash_stop_on_hero => Skill.range,
            "dash" or "warcry" => 4f,
            "aoe" when Skill.place_frac > 0 => 6f,
            _ => 2.25f
        };
        // Offset the anvil to leave room for a legal barrier beside its victim.
        private float Center => Skill.place_frac == 0 ? 0f : Distance - (Skill.map_barrier_sec > 0 ? 2f : 0f);
        private Vector2 Aim => Skill.target == "ally" ? Vector2.UnitX : Skill.kind == "aoe" ? Forward * (Center / Skill.range) : Forward;
        public void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException($"{label} team {Team} tick {Sim.TickIndex} {detail}");
        }
        public void Near(float actual, float expected, string detail) =>
            Check(MathF.Abs(actual - expected) < .01f, $"{detail} expected {expected} got {actual}");
        public float Hp(int seat) => Sim.PlayerAt(seat).Health;
        public Vector2 Pos(int seat) => Motion.HeroAt(seat).Position;
        public void Place(int seat, Vector2 to)
        {
            var step = to - Pos(seat);
            if (step != Vector2.Zero) Motion.DashHero(seat, Vector2.Normalize(step), step.Length());
            // Correct submillimetre accumulation from the stepped dash before testing inclusive radii.
            var residue = to - Pos(seat);
            if (residue != Vector2.Zero && residue.Length() < .001f) Motion.DashHero(seat, residue, 1f);
            Near(Vector2.Distance(Pos(seat), to), 0, "fixture location");
        }
        public void Step(int slot = 0, Vector2 move = default, bool attack = false, Vector2 foeMove = default, int reply = 0)
        {
            Sim.SetAuthorityInput(Me, new(move, attack, slot, Aim));
            Sim.SetAuthorityInput(Foe, new(foeMove, false, reply, Vector2.UnitX));
            Sim.AdvanceAuthoritative();
        }
        private void WireCast(Vector2? aim)
        {
            var input = new MapInputCommand(Sim.TickIndex + 1, Sim.TickIndex, Vector2.Zero, skill: (byte)Slot, aim: aim);
            Check(MapMatchWire.TryDecodeInput(MapMatchWire.EncodeInput(input), out var command), "input round trip");
            Sim.SetAuthorityInput(Me, new(command.Move, command.Attack, command.Skill, command.HasAim ? command.Aim : null));
            Sim.AdvanceAuthoritative();
        }
        public void Wait(uint until)
        {
            while (Sim.TickIndex < until && !Sim.Ended) Step();
            Check(Sim.TickIndex == until, $"did not reach tick {until}");
        }

        public void Exercise()
        {
            var s = Skill;
            bool directional = (Sim.SeatAimMask(Me) & (1 << (Slot - 1))) != 0;
            Check(directional == Sim.SkillNeedsDirection(Slot), "server and local aim disagree");
            if (s.kind == "shield") Check(directional == (s.target == "ally"), "shield targeting mask");
            if (s.kind is "shield" or "heal") Sim.ApplyLaneDamage(Ally, 400, 1-Team);
            if (s.kind == "heal") Sim.ApplyLaneDamage(Me, 400, 1-Team);
            float self = Hp(Me), ally = Hp(Ally), enemy = Hp(Foe);
            var target = Motion.HeroAt(Foe).Spec;
            Step(Slot);
            uint cast = Sim.TickIndex;
            Check(Sim.SkillCue(Slot) == cast, "cast rejected");
            uint ready = cast + Ticks(s.cooldown);
            uint first = cast + Ticks(s.windup_sec);
            if (s.kind == "projectile")
            {
                // First flight step happens on release, including a delayed hook.
                float travel = Distance - s.spawn_offset - s.radius - target.BodyRadius;
                first += (uint)Math.Max(0, Math.Ceiling(travel * MatchMotion.TickRate / s.speed) - 1);
            }
            uint pulses = s.kind != "aoe" ? 1 : s.map_channel_hits > 0 ? (uint)s.map_channel_hits : Ticks(s.dot_sec);
            uint stride = s.map_channel_hits > 0 ? Ticks(s.dot_sec) / pulses : 1;
            uint last = first + stride * (pulses - 1);
            float movement = Pos(Me).Length();
            if (s.kind == "dash")
                Near(movement, s.map_dash_stop_on_hero ? Distance - target.BodyRadius - Motion.HeroAt(Me).Spec.BodyRadius : s.range,
                    "dash endpoint");
            float healed = Hp(Me) - self + Hp(Ally) - ally;
            if (s.kind == "heal")
            {
                float each = s.amount * (s.map_heal_budget > 0 ? Math.Min(1, s.map_heal_budget / 2) : 1);
                Near(Hp(Me) - self, each, "self heal");
                Near(Hp(Ally) - ally, each, "ally heal");
            }
            float shield = Sim.PlayerAt(Me).Shield + Sim.PlayerAt(Ally).Shield;
            int ward = s.target == "ally" ? Ally : Me;
            if (s.kind == "shield")
            {
                Near(Sim.PlayerAt(ward).Shield, s.amount, "shield recipient");
                Near(shield, s.amount * (1f + s.map_guard_ally_fraction), "shield total");
                Sim.ApplyLaneDamage(ward, 40f, 1-Team);
                Near(Hp(ward), ward == Me ? self : ally, "shield leaked damage");
                Near(Sim.PlayerAt(ward).Shield, s.amount - 40, "shield spent");
            }
            if (s.kind == "warcry")
            {
                Sim.ApplyLaneDamage(Me, 100, 1-Team);
                Near(self - Hp(Me), 100 * (1 - s.damage_reduction), "warcry mitigation");
            }

            uint hits = 0, contact = 0;
            float prior = enemy;
            int stun = 0, root = 0, slow = 0, taunt = 0, haste = 0, invisible = 0, lockTicks = 0;
            while (Sim.TickIndex + 1 < ready)
            {
                uint now = Sim.TickIndex;
                Near(Sim.SkillCooldown(Slot), (ready - now) / (float)MatchMotion.TickRate, "cooldown drift");
                Check(Sim.SkillCue(Slot) == cast, "early recast");
                if (Hp(Foe) < prior)
                {
                    if (hits == 0) contact = now;
                    if (s.map_summon_sec == 0)
                    {
                        Check(now == first + hits * stride, $"impact timing {first}+{hits}*{stride}");
                        Near(prior - Hp(Foe), s.damage / pulses, "damage per hit");
                    }
                    else Near(prior - Hp(Foe), s.map_summon_damage, "summoned attack");
                    hits++;
                }
                prior = Hp(Foe);
                var state = Sim.VisualStatus(Foe);
                void StatusAt(Status flag, uint start, uint span, ref int observed)
                {
                    bool active = state.HasFlag(flag);
                    Check(active == (now >= start && now < start + span), $"unexpected {flag} state");
                    if (active) observed++;
                }
                StatusAt(Status.Stun, first, s.stun_sec > 0 ? Ticks(s.stun_sec) + 1 : 0, ref stun);
                StatusAt(Status.Root, first, Ticks(s.root_sec), ref root);
                StatusAt(Status.Slow, first, s.slow_sec > 0 ? last - first + Ticks(s.slow_sec) : 0, ref slow);
                StatusAt(Status.Taunt, first, Ticks(s.taunt_sec), ref taunt);
                Check(Sim.HeroCastLocked(Me) == (now < cast + Ticks(s.cast_lock_sec)), "cast lock");
                if (Sim.HeroCastLocked(Me)) lockTicks++;
                if (s.kind == "haste")
                {
                    Check(Sim.VisualStatus(Me).HasFlag(Status.Haste) == (now < cast + Ticks(s.duration_sec)), "haste state");
                    Check(Sim.CanSeeHero(1-Team, Me) == (now >= cast + Ticks(s.invisibility_sec)), "enemy visibility");
                    if (Sim.VisualStatus(Me).HasFlag(Status.Haste)) haste++;
                    if (!Sim.CanSeeHero(1-Team, Me)) invisible++;
                }
                if (s.kind == "shield")
                    Check((Sim.PlayerAt(ward).Shield > 0) == (now < cast + Ticks(s.duration_sec)), "ward expiry");
                if (s.kind == "warcry" && now == cast + Ticks(s.duration_sec))
                {
                    float hp = Hp(Me);
                    Sim.ApplyLaneDamage(Me, 100, 1-Team);
                    Near(hp - Hp(Me), 100, "warcry retained mitigation");
                }
                if (s.map_summon_sec > 0)
                    Check(Sim.Lanes!.Creeps.Count(c => c.IsSummon && c.SummonOwner == Me) ==
                        (now < cast + Ticks(s.map_summon_sec) ? 1 : 0), "summon lifetime");
                if (s.map_barrier_sec > 0)
                    Check(Sim.MapBarrierCount == (now >= first && now < first + Ticks(s.map_barrier_sec) ? 1 : 0), "barrier lifetime");
                if (now == first && s.map_forced_distance != 0)
                    Near(Vector2.Dot(Pos(Foe), Forward) - Distance, s.map_forced_distance, "signed displacement");
                if (now == first + Ticks(s.map_hook_pull_sec) && s.map_hook_pull_sec > 0)
                    Near(Vector2.Distance(Pos(Me), Pos(Foe)), Motion.HeroAt(Me).Spec.BodyRadius + target.BodyRadius + .12f, "hook pull");

                var here = Pos(Me);
                var there = Pos(Foe);
                bool run = s.kind == "haste" && (now == cast || now + 1 == cast + Ticks(s.duration_sec));
                bool slowed = now == last && s.slow_sec > 0 && s.root_sec == 0;
                bool blocked = now == first && (s.stun_sec > 0 || s.root_sec > 0 || s.taunt_sec > 0);
                Step(now + 2 == ready ? Slot : 0, run ? Vector2.UnitX : default,
                    foeMove: blocked || slowed ? Vector2.UnitX : default, reply: blocked ? 1 : 0);
                if (run)
                    Near(Pos(Me).X - here.X, Motion.HeroAt(Me).Spec.MoveSpeed * (now == cast ? s.mult : 1) / MatchMotion.TickRate, "haste speed");
                if (slowed) Near(Pos(Foe).X - there.X, target.MoveSpeed * s.slow_mult / MatchMotion.TickRate, "slow speed");
                if (blocked)
                {
                    Check(Sim.HeroSkillCue(Foe, 1) == 0, "control allowed counter-dash");
                    Near(Pos(Foe).X, there.X, "control allowed strafing");
                    if (s.taunt_sec > 0) Check(Vector2.Distance(Pos(Me), Pos(Foe)) < Distance, "taunt failed to force approach");
                }
            }

            float damage = enemy - Hp(Foe);
            if (s.map_summon_sec > 0)
                Check(hits > 0 && damage > 0, "summon never attacked");
            else
            {
                Near(damage, s.damage, "total damage");
                Check(hits == (s.damage > 0 ? pulses : 0), "missing or extra damage ticks");
            }
            if (s.kind != "heal") Near(Hp(Ally), ally, "friendly fire");
            Check(Sim.KitFieldCount == 0 && Sim.KitProjectileCount == 0 && Sim.HookVisualCount == 0,
                "lingering projectile, hook or field before next cast");
            Check(Sim.SkillCue(Slot) == cast && Sim.SkillCooldown(Slot) > 0, "accepted one tick early");
            Step(Slot);
            Check(Sim.SkillCue(Slot) == ready && Sim.SkillCooldown(Slot) > 0, "first ready tick did not recast");
            if (Team == 0)
                Console.WriteLine(FormattableString.Invariant(
                    $"KIT_EFFECT\t{label}\t{s.kind}\t{damage:F2}\t{hits}\t{(contact == 0 ? -1 : (int)(contact-cast))}\t{movement:F2}\t{healed:F2}\t{shield:F2}\t{stun}\t{root}\t{slow}\t{taunt}\t{haste}\t{invisible}\t{lockTicks}\t{ready-cast}"));
        }

        public void CheckInterrupt()
        {
            float hp = Hp(Foe);
            Step(Slot);
            Check(Sim.HeroCastLocked(Me), "missing windup before interruption");
            Sim.ApplyLaneDamage(Me, 10000, 1-Team);
            Step(Slot);
            Check(Sim.SkillCue(Slot) == 1, "dead caster accepted another cast");
            Wait(1 + Ticks(Skill.windup_sec + Skill.dot_sec + 1));
            Near(Hp(Foe), hp, "interrupted cast still dealt damage");
            Check(Sim.KitFieldCount == 0 && Sim.KitProjectileCount == 0, "interrupted cast still active");
        }

        public void CheckTap()
        {
            Check(!Sim.CanSeeHero(Team, Foe) && !Sim.TryTapAim(Slot, out _), "tap fixture should have no target");
            WireCast(null);
            Check(Sim.SkillCue(Slot) == 0 && Sim.SkillCooldown(Slot) == 0 && Sim.KitFieldCount == 0 &&
                Sim.KitProjectileCount == 0 && !Sim.HeroCastLocked(Me), "empty tap spent a cast");

            // A visible hero farther away and off-axis must win over the hidden one.
            int visible = Foe + 1;
            Place(visible, -Vector2.UnitX * 6.5f);
            Check(Sim.TryTapAim(Slot, out var tap) && Sim.CanSeeHero(Team, visible), "missing visible tap");
            float hp = Hp(visible), hidden = Hp(Foe);
            WireCast(null);
            Check(Sim.SkillCue(Slot) == Sim.TickIndex, "valid tap rejected");
            if (Skill.kind == "aoe")
            {
                Near(Vector2.Distance(Sim.KitFieldAt(0).Center, Pos(visible)), 0, "field missed tap target");
                Near(Vector2.Distance(tap * Skill.range, Pos(visible)), 0, "local field target");
            }
            else Near(Vector2.Distance(tap, Pos(visible)), 0, "local projectile target");
            Wait(Sim.TickIndex + MatchMotion.TickRate);
            Check(Hp(visible) < hp && Hp(Foe) == hidden, "tap hit the wrong target");
        }

        public void CheckShortDash()
        {
            var aim = Vector2.Normalize(Forward - Vector2.UnitX) * .5f;
            var expected = Pos(Me) + aim * Skill.range;
            WireCast(aim);
            Near(Vector2.Distance(Pos(Me), expected), 0, "wire changed dash direction or distance");
        }

        public void CheckDirectedWard()
        {
            Sim.ApplyLaneDamage(Me, 400, 1-Team);
            WireCast(-Vector2.UnitX);
            Check(Sim.SkillCooldown(Slot) == 0 && Sim.SkillCue(Slot) == 0, "missed ward consumed cooldown");
            WireCast(Vector2.UnitX);
            Near(Sim.PlayerAt(Ally).Shield, Skill.amount, "directed ward ignored ally");
            Near(Sim.PlayerAt(Me).Shield, 0, "directed ward defaulted to weakest");
        }

        public void CheckConcealment()
        {
            float before = Hp(Foe);
            Check(!Sim.CanSeeHero(Team, Foe), "brush fixture visible");
            WireCast(Aim);
            if (Skill.kind == "target")
            {
                Check(Sim.SkillCue(Slot) == 0 && Sim.SkillCooldown(Slot) == 0 && Hp(Foe) == before,
                    "targeted cast acquired a concealed enemy");
                Sim.RevealToTeam(Team, Foe, 1);
                Step(Slot);
                Near(before - Hp(Foe), Skill.damage, "visible target still rejected");
                return;
            }
            if (Skill.map_trap_lifetime_sec > 0)
            {
                Wait(1 + Ticks(Skill.windup_sec) - 1);
                Check(!Sim.CanSeeHero(Team, Foe) && Hp(Foe) == before, "trap leaked sight during windup");
                Step();
                Check(Sim.CanSeeHero(Team, Foe) && Hp(Foe) < before, "concealed entry did not trigger scouting trap");
                Wait(Sim.TickIndex + Ticks(Skill.dot_sec));
                Check(!Sim.CanSeeHero(Team, Foe) && Sim.KitFieldCount == 0, "expired trap still scouts");
                return;
            }
            while (Hp(Foe) == before && Sim.TickIndex < MatchMotion.TickRate)
            {
                Check(!Sim.CanSeeHero(Team, Foe), "projectile revealed before hitting");
                Step();
            }
            Near(before - Hp(Foe), Skill.damage, "blind projectile missed");
            if (Skill.vision_reveal_sec == 0)
                Check(!Sim.CanSeeHero(Team, Foe), "ordinary projectile granted sight");
            else
            {
                uint until = Sim.TickIndex + Ticks(Skill.vision_reveal_sec);
                while (Sim.TickIndex < until)
                {
                    Check(Sim.HeroVisibility(Team, Foe) == OfflineSkirmish.VisibilityState.Revealed,
                        "detection missing before expiry");
                    Step();
                }
                Check(Sim.HeroVisibility(Team, Foe) != OfflineSkirmish.VisibilityState.Revealed, "detection never ended");
            }
        }

        public void CheckGuard(Kit kit)
        {
            foreach (float offset in new[] { -.01f, 0, .01f })
            {
                float radius = kit.map_group_guard_radius + offset;
                Place(Ally, Vector2.UnitX * radius);
                bool active = offset <= 0;
                Check(Sim.TeamGuardActive(Me) == active, $"guard distance {radius} vs {Vector2.Distance(Pos(Ally), Pos(Me))}");
                float hp = Hp(Me);
                Sim.ApplySummonDamage(Me, 100f, 1-Team, Foe);
                Near(hp - Hp(Me), active ? 100 * (1 - kit.map_group_guard_reduction) : 100, "guard mitigation");
                hp = Hp(Me);
                Sim.ApplyLaneDamage(Me, 20, 1-Team);
                Near(hp - Hp(Me), 20, "guard mitigated lane damage");
            }
            Place(Ally, Vector2.UnitX * 3);
            Sim.ApplyLaneDamage(Ally, 10000, 1-Team);
            Check(!Sim.TeamGuardActive(Me), "dead ally granted guard");
        }

        public void CheckChain(float sideDistance, bool competing = false)
        {
            // Leave the closest enemy concealed at the original brush. Only
            // the visible primary is in line with the player's aim.
            Vector2 primary = Forward * (Distance + 1.25f);
            Place(Foe + 1, Pos(Foe));
            Place(Foe, primary);
            Place(Foe + 2, primary + Vector2.UnitX * sideDistance);
            if (competing) Place(Foe + 3, primary - Vector2.UnitX * (sideDistance + .75f));
            Check(!Sim.CanSeeHero(Team, Foe + 1) && Sim.CanSeeHero(Team, Foe + 2), "chain visibility fixture");
            float hp = Hp(Foe);
            Step(Slot);
            Near(hp - Hp(Foe), Skill.damage, "primary chain hit");
            Check(Sim.VisualStatus(Foe).HasFlag(Status.Stun), "primary missed stun");
            float expected = sideDistance <= Skill.map_chain_radius ? Skill.damage * Skill.map_chain_fraction : 0;
            Near(hp - Hp(Foe + 2), expected, "secondary chain damage");
            Near(hp - Hp(Foe + 1), 0, "chain pierced brush");
            Near(hp - Hp(Foe + 3), 0, "chain bounced more than once");
            Check(!Sim.VisualStatus(Foe + 2).HasFlag(Status.Stun), "chain propagated stun");
        }

        private LaneCombat.Creep[] Wave()
        {
            Wait(Ticks(Sim.Lanes!.FirstWaveSeconds));
            var pair = Sim.Lanes.Creeps.Where(c => c.Team != Team).Take(2).ToArray();
            Check(pair.Length == 2, "missing first wave");
            foreach (var c in pair) c.StunnedUntil = Sim.TickIndex + 2 * MatchMotion.TickRate;
            return pair;
        }

        public void CheckCreepChain()
        {
            var first = Wave()[0];
            first.Position = Pos(Foe);
            Place(Foe, first.Position + Vector2.UnitX * 1.5f);
            float health = Hp(Foe), creep = first.Health;
            Step(Slot);
            Near(creep - first.Health, Skill.damage, "creep primary");
            Near(health - Hp(Foe), 0, "chain from creep to hero");
        }

        public void CheckPointBlank()
        {
            Place(Foe, Forward * .8f);
            float hp = Hp(Foe);
            Step(Slot);
            Wait(1 + Ticks(Skill.windup_sec));
            Near(hp - Hp(Foe), Skill.damage, "point-blank hit on release");
            Check(Sim.KitProjectileCount == 0, "projectile survived hero contact");
        }

        public void CheckArrow(float firstAt, float secondAt, float heroAt, float secondScale, float heroScale)
        {
            var pair = Wave();
            pair[0].Position = Forward * firstAt;
            pair[1].Position = Forward * secondAt;
            Place(Foe, Forward * heroAt);
            float primary = pair[0].Health, secondary = pair[1].Health, hero = Hp(Foe);
            Step(Slot);
            if (firstAt == .8f) Near(primary - pair[0].Health, Skill.damage, "point-blank creep hit");
            if (heroAt == .8f) Near(hero - Hp(Foe), Skill.damage, "point-blank hero hit");
            if (secondAt == 1.8f) Near(secondary - pair[1].Health, Skill.damage * secondScale, "second impact on same tick");
            Wait(Sim.TickIndex + MatchMotion.TickRate);
            Near(primary - pair[0].Health, firstAt < heroAt ? Skill.damage : 0, "first creep hit count");
            Near(secondary - pair[1].Health, Skill.damage * secondScale, "second creep damage");
            Near(hero - Hp(Foe), Skill.damage * heroScale, "hero damage after pierce");
            Check(Sim.KitProjectileCount == 0, "piercing arrow never expired");
        }

        public void CheckPassive(OfflineSkirmish.KitPassive passive)
        {
            Check(passive.kind == "low_hp_shield", "uncovered passive");
            float max = Hp(Me);
            Step();
            Sim.ApplyLaneDamage(Me, max - max * passive.threshold, 1-Team);
            Near(Sim.PlayerAt(Me).Shield, 0, "passive triggered at threshold");
            Sim.ApplyLaneDamage(Me, 1, 1-Team);
            uint cast = Sim.TickIndex;
            float ward = max * passive.shield_frac;
            Near(Sim.PlayerAt(Me).Shield, ward, "low health shield");
            Sim.ApplyLaneDamage(Me, 10, 1-Team);
            Wait(cast + Ticks(passive.duration_sec) - 1);
            Near(Sim.PlayerAt(Me).Shield, ward - 10, "shield not consumed correctly");
            Step();
            Near(Sim.PlayerAt(Me).Shield, 0, "shield stayed active");
            Wait(cast + Ticks(passive.icd_sec) - 1);
            Sim.ApplyLaneDamage(Me, 1, 1-Team);
            Near(Sim.PlayerAt(Me).Shield, 0, "passive ready early");
            Step();
            Sim.ApplyLaneDamage(Me, 1, 1-Team);
            Near(Sim.PlayerAt(Me).Shield, ward, "passive failed to recover");
        }

        public void CheckCleave(OfflineSkirmish.KitEnhance enhance, float basic)
        {
            Place(Foe, Forward * 1.6f);
            Place(Foe + 1, Forward * 1.7f + Vector2.UnitX);
            Place(Foe + 2, -Forward * 2f);
            for (int i = 1; i <= enhance.every + 1; i++)
            {
                float primary = Hp(Foe), second = Hp(Foe + 1), behind = Hp(Foe + 2);
                uint deadline = Sim.TickIndex + 3 * MatchMotion.TickRate;
                while (Hp(Foe) == primary && Sim.TickIndex < deadline) Step(attack: true);
                bool boosted = i == enhance.every;
                Near(primary - Hp(Foe), boosted ? basic * enhance.mult : basic, "primary attack cycle");
                Near(second - Hp(Foe + 1), boosted ? basic * enhance.mult : 0, "cleave attack cycle");
                Near(behind - Hp(Foe + 2), 0, "cleave hit behind caster");
            }
        }
    }

    internal static void Run(string balance, IReadOnlyDictionary<string, Kit> kits)
    {
        var order = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(balance, "heroes.json"))).GetProperty("order");
        RequireRoster(order.EnumerateArray().Select(x => x.GetString()!).ToArray(), kits);
        CheckFrontlineBots(balance, kits);
        CheckSkirmishBots(balance, kits);
        CheckRescueBots(balance, kits);
        foreach (var (id, kit) in kits)
        for (int team = 0; team <= 1; team++)
        {
            Duel Create(int slot = 1, bool hidden = false, bool wave = false) => new(balance, kits, id, slot, team, hidden, wave);
            for (int slot = 1; slot <= kit.skills.Length; slot++)
            {
                Create(slot).Exercise();
                var s = kit.skills[slot - 1];
                if (s.kind == "projectile" || s.kind == "aoe" && s.place_frac > 0)
                    Create(slot, hidden: true).CheckTap();
                if (s.kind == "shield" && s.target == "ally") Create(slot).CheckDirectedWard();
                if (s.kind == "dash" && s.damage > 0 && !s.map_dash_stop_on_hero) Create(slot).CheckShortDash();
                if (s.kind is "target" or "projectile" || s.map_trap_lifetime_sec > 0)
                    Create(slot, hidden: true).CheckConcealment();
                if (s.kind == "projectile") Create(slot).CheckPointBlank();
                if (s.cast_lock_sec > 0 && s.windup_sec > 0)
                    Create(slot).CheckInterrupt();
            }
            if (kit.map_group_guard_reduction > 0) Create().CheckGuard(kit);
            if (id == "iskra")
            {
                var radius = kit.skills[1].map_chain_radius;
                Create(2, hidden: true).CheckChain(2f, competing: true);
                Create(2, hidden: true).CheckChain(radius);
                Create(2, hidden: true).CheckChain(radius + .01f);
                Create(2, wave: true).CheckCreepChain();
            }
            if (id == "strizh")
            {
                var scale = kit.skills[0].map_pierce_fraction;
                Create(wave: true).CheckArrow(.8f, 9f, 5f, 0, scale);
                Create(wave: true).CheckArrow(.8f, 1.8f, 5f, scale, 0);
                Create(wave: true).CheckArrow(3f, 6f, 9f, scale, 0);
                Create(wave: true).CheckArrow(3f, 6f, .8f, 0, 1);
                Create(wave: true).CheckArrow(3f, 18f, 20f, 0, 0);
            }
            if (kit.passive != null) Create().CheckPassive(kit.passive);
            if (kit.basic_enhance != null)
            {
                var data = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(balance, $"hero_{id}.json")));
                Create().CheckCleave(kit.basic_enhance, data.GetProperty("attack_damage").GetSingle());
            }
        }
        Console.WriteLine("PASS 27 live skills x 2 sides with real stats, cooldown boundaries, effect timing and control.");
        Console.WriteLine("PASS both teams: aim masks, directed wards, half-range dashes, empty taps, visible auto-aim and manual blind shots.");
        Console.WriteLine("PASS brush targeting, blind projectiles, trap vision, interrupts, group guards, passive shield ICD and cleave cycle.");
        Console.WriteLine("PASS Iskra chain and Strizh single pierce on both teams, including live wave and point-blank impacts.");
    }
    private static void RequireRoster(string[] ids, IReadOnlyDictionary<string, Kit> kits)
    {
        if (ids.Length != kits.Count || !ids.ToHashSet().SetEquals(kits.Keys))
            throw new InvalidOperationException("Hero roster changed. Extend the effect checks.");
        // Pin identity independently of magnitude. Missing JSON fields default
        // to zero, which would otherwise silently turn their scenarios off.
        if (kits["granit"].map_group_guard_reduction <= 0 || kits["ratibor"].map_group_guard_reduction <= 0 ||
            kits["ratibor"].passive?.kind != "low_hp_shield" || kits["ratibor"].basic_enhance is not { every: > 1, mult: > 1 } ||
            kits["granit"].skills[0].map_hook_pull_sec <= 0 || kits["granit"].skills[2].map_channel_hits != 3 ||
            kits["omela"].skills[1].map_trap_lifetime_sec <= 0 || kits["gorn"].skills[2].map_barrier_sec <= 0 ||
            kits["strizh"].skills[2].map_summon_sec <= 0 || kits["mgla"].skills[2].invisibility_sec <= 0 ||
            kits["iskra"].skills[1].map_chain_fraction <= 0 || kits["strizh"].skills[0].map_pierce_fraction <= 0 ||
            kits["iskra"].skills[0].vision_reveal_sec <= 0 || kits["tikhon"].skills[0].map_heal_budget <= 0)
            throw new InvalidOperationException("Missing kit mechanic. Review the authored roster and tests.");
    }
}
