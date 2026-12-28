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
            bool hidden = false, bool wave = false, bool bot = false, string allyId = "mgla", string foeId = "mgla",
            bool teamDrill=false, bool riverDrill=false, bool approachCover=false, bool usePlans=true,
            OfflineSkirmish.Exercise? practice=null, bool local=false, bool practiceVisuals=true, uint seed=0)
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
            if(practice.HasValue&&wave)creeps.first_wave_sec=.1f;
            var idle = new LaneCombat.DefenseData { hero_damage_mult_without_creeps = 1f, creep_damage_mult = 1f };
            if(teamDrill && wave){idle.gates=true;creeps.first_wave_sec=1f;}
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
            var neutral=riverDrill?DrillRiver(map,Load<JsonElement>("river_spirit"),options):null;
            Sim = new OfflineSkirmish(Motion, Me + 1, attacks, 6f, 0f, 30f, local?2f:120f, lanes: lanes, kits: loadout,neutrals:neutral);
            Place(Me, Vector2.Zero);
            Place(Ally, 3 * Vector2.UnitX);
            Place(Foe, Forward * Distance);
            var bush = new OfflineSkirmish.Brush(Pos(Foe), new(.8f, .8f));
            if(approachCover)bush=new OfflineSkirmish.Brush(Forward*2.35f,new(.95f,.95f));
            Sim.ConfigureBrush(hidden||approachCover ? new[] { bush } : Array.Empty<OfflineSkirmish.Brush>(),
                Map("brush_reveal_sec"), Map("hero_sight_radius"), Map("creep_sight_radius"), bot ? Map("brush_transition_sec") : 0f);
            Sim.ConfigureHardControl(Load<HardControlChain.Rules>("control"));
            var rules=Load<OfflineSkirmish.TacticsRules>("bot");
            if(teamDrill)
            {
                rules.team_plans=usePlans;
                rules.team_guard_gold=true;
                var lineup=new[]{"tank","mage","fighter","marksman","assassin"};
                if(allyId=="strizh")(lineup[1],lineup[3])=(lineup[3],lineup[1]);
                Sim.ConfigureEconomy(new MatchEconomy.Config(Load<MatchEconomy.EconomyRules>("economy"),
                    Load<MatchEconomy.ProgressionRules>("progression"),Load<MatchEconomy.ItemRules>("items")),
                    roster.ToDictionary(x=>x.Id,x=>lineup[(x.Id-1)%5]),core.Y,4.5f,seed:seed,coreX:core.X);
                Sim.ConfigureMapRoles(90f,wave ? .1f : 30f,3.5f);
            }
            Sim.ConfigureBotTactics(rules,laneCare:teamDrill,waveSiege:teamDrill);
            if (bot) Sim.BotSkillPolicy = Load<OfflineSkirmish.KitBotPolicy>("bot");
            if(practice.HasValue)
            {
                Sim.BeginPractice(practice.Value,6);
                if(practiceVisuals)Sim.EnableSkillVisuals(team);
                return;
            }
            if(local)return;
            Sim.ConfigureAuthoritySeats(Enumerable.Range(0, 10).Where(j => !bot ||
                (j!=Me && (!teamDrill || riverDrill || j!=Ally))).ToArray());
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
        private float Center => Skill.place_frac == 0 ? 0f : Distance - (Skill.map_barrier_sec > 0 || Skill.name_key=="SKILL_ASTERIA_HOLE_NAME" ? 2f : 0f);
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

        public void CheckCooldownLife()
        {
            if(Skill.kind is "heal" or "shield")Sim.ApplyLaneDamage(Ally,400,1-Team);
            if(Skill.kind=="heal")Sim.ApplyLaneDamage(Me,400,1-Team);
            Step(Slot);
            uint cast=Sim.TickIndex,ready=cast+Ticks(Skill.cooldown);
            Check(Sim.SkillCue(Slot)==cast,"first cast before death");
            Sim.ApplyLaneDamage(Me,100000,1-Team);
            uint back=Sim.PlayerAt(Me).RespawnAt;
            Check(back>cast&&!Sim.PlayerAt(Me).Alive,"death fixture");
            Wait(back-1);
            Near(Sim.SkillCooldown(Slot),Math.Max(0L,(long)ready-back+1)/(float)MatchMotion.TickRate,"before respawn");
            Step();
            Check(Sim.PlayerAt(Me).Alive,"missing respawn");
            Near(Sim.SkillCooldown(Slot),Math.Max(0L,(long)ready-back)/(float)MatchMotion.TickRate,"respawn changed readiness");
            if(ready<=back)return;
            Wait(ready-2);
            Place(Me,Vector2.Zero);
            Place(Foe,Forward*Distance);
            if(Skill.kind is "heal" or "shield")Sim.ApplyLaneDamage(Ally,400,1-Team);
            if(Skill.kind=="heal")Sim.ApplyLaneDamage(Me,400,1-Team);
            Step(Slot);
            Check(Sim.SkillCue(Slot)==cast,"early recast after respawn");
            Step(Slot);
            Check(Sim.SkillCue(Slot)==ready,"blocked on exact ready tick after respawn");
            Step(Slot);
            Check(Sim.SkillCue(Slot)==ready,"duplicate recast");
        }

        public void CheckWaveAim(float? angle,bool forceCreep=false)
        {
            var c=Wave()[0];c.Position=Forward*1.35f;
            float a=(angle??1f)*MathF.PI/180;
            Place(Foe,(Forward*MathF.Cos(a)+Vector2.UnitX*MathF.Sin(a))*2.75f);
            var held=forceCreep?new CombatTarget(AttackMode.Creep,c.Id):default;
            Vector2? aim=angle.HasValue?Forward:null;
            var recipient=Sim.AimRecipient(Slot,aim,held);
            if(Skill.map_target_mask!=1&&angle.HasValue&&!forceCreep)
            {
                float creepScore=OfflineSkirmish.AimScore(c.Position,Skill.range+c.BodyRadius,Forward,2,false);
                float abs=MathF.Abs(angle.Value);
                foreach(var (cone,limit) in new[]{(2f,.25f),(.9986294f,3f),(.9961946f,5f)})
                {
                    float heroScore=OfflineSkirmish.AimScore(Pos(Foe),Skill.range,Forward,4,false,cone);
                    Check((heroScore>creepScore)==(abs<=limit),"aim comparison failed "+limit+" at "+angle);
                }
            }
            bool hero=!forceCreep&&(!angle.HasValue||MathF.Abs(angle.Value)<=5f||Skill.map_target_mask==1);
            Check(recipient.Mode==(hero?AttackMode.Hero:AttackMode.Creep),"wrong wave recipient "+angle);
            Check(Sim.TryAimPreview(Slot,aim??Vector2.Zero,out var preview,out _,held),"missing aim preview");
            Near(Vector2.Distance(preview,hero?Pos(Foe):c.Position),0,"preview location");
            float hp=Hp(Foe),minion=c.Health;
            Sim.SetAuthorityInput(Me,new(Vector2.Zero,false,Slot,aim,skillTarget:held));
            Sim.AdvanceAuthoritative();
            Check(hero?Hp(Foe)<hp&&c.Health==minion:Hp(Foe)==hp&&c.Health<minion,"recipient changed on cast");
        }

        public void CheckHeldAttack()
        {
            Place(Foe,Forward*2f);
            float hp=Hp(Foe);
            Step(3,attack:true);
            Check(Hp(Foe)==hp&&Sim.Veil(Me)==36&&!Sim.CanSeeHero(1-Team,Me),"old press broke veil");
            Step(attack:true);
            Check(Hp(Foe)==hp&&Sim.Veil(Me)==35,"repeated held attack");
            Step();
            Step(attack:true);
            Check(Hp(Foe)<hp&&Sim.CanSeeHero(1-Team,Me)&&Sim.Veil(Me)==-2&&
                Sim.VisualStatus(Me).HasFlag(Status.Haste),"fresh press must strike and preserve haste");
        }

        public void CheckVeilExpiry(bool empty=false,bool death=false)
        {
            Place(Foe,Forward*(empty?8f:2f));
            float hp=Hp(Foe);
            Step(3,attack:true);
            if(death)
            {
                Sim.ApplyLaneDamage(Me,100000,1-Team);
                uint back=Sim.PlayerAt(Me).RespawnAt;
                Check(back>Sim.TickIndex&&Sim.Veil(Me)==0,"dead hero retained veil");
                while(Sim.TickIndex<back)Step(attack:true);
                Place(Me,Vector2.Zero);
                Step(attack:true);
                Check(Hp(Foe)==hp,"old press crossed respawn");
                Step();
                Step(attack:true);
                Check(Hp(Foe)<hp,"fresh attack after respawn failed");
                return;
            }
            uint expires=Sim.TickIndex+Ticks(Skill.invisibility_sec);
            while(Sim.TickIndex+1<expires)Step(attack:true);
            Check(Hp(Foe)==hp&&Sim.Veil(Me)==1&&!Sim.CanSeeHero(1-Team,Me),"early held strike");
            Step(attack:true);
            if(empty)
            {
                Check(Hp(Foe)==hp&&Sim.PlayerAt(Me).LastShot==0,"empty veil expiry spent a strike");
                Place(Foe,Forward*2f);
                Step(attack:true);
            }
            Check(Hp(Foe)<hp&&Sim.PlayerAt(Me).LastShot==Sim.TickIndex&&Sim.Veil(Me)<=0,
                "held attack did not resume on first eligible tick");
            while(Sim.TickIndex<150)Step(attack:true);
            Console.WriteLine($"VEIL team={Team} empty={empty} damageAt150={hp-Hp(Foe)}");
        }

        public void CheckTapLock(bool manual=false,bool intercept=false,bool hidden=false,bool local=false)
        {
            int locked=Foe+1;
            var side=Team==0?-Vector2.UnitX:Vector2.UnitX;
            Place(Foe,(intercept?side:Forward)*2f);
            Place(locked,side*5f);
            var pick=new CombatTarget(AttackMode.Hero,locked);
            Check(Sim.TryTapAim(Slot,out var tap,pick)&&Vector2.Dot(Vector2.Normalize(tap),side)>.999f,
                "lock ignored by tap preview");
            Check(Sim.TryAimPreview(Slot,Vector2.Zero,out var preview,out _,pick)&&
                Vector2.Dot(Vector2.Normalize(preview),side)>.999f,"wrong tap projection");
            Vector2? drag=manual?Forward:null;
            var recipient=Sim.AimRecipient(Slot,drag,pick);
            Check(manual?!recipient.Active:recipient.Mode==pick.Mode&&recipient.Id==locked,"wrong buffered lock");
            if(hidden)
            {
                Sim.GrantInvisibility(locked,2f);
                Check(!Sim.TryTapAim(Slot,out _,pick)&&!Sim.TryAimPreview(Slot,Vector2.Zero,out _,out _,pick),
                    "preview followed hidden lock");
            }
            float hp=Hp(Foe), other=Hp(locked);
            if(local)Sim.Advance(Vector2.Zero,false,extraSkill:Slot,extraAim:drag,skillTarget:recipient);
            else
            {
                var cmd=new MapInputCommand(1,Sim.TickIndex,Vector2.Zero,skill:(byte)Slot,aim:drag,skillTarget:recipient);
                Check(MapMatchWire.TryDecodeInput(MapMatchWire.EncodeInput(cmd),out var copy),"lock wire");
                Sim.SetAuthorityInput(Me,new(Vector2.Zero,false,Slot,copy.HasAim?copy.Aim:null,skillTarget:copy.SkillTarget));
                Sim.AdvanceAuthoritative();
            }
            if(hidden)
            {
                Check(Sim.SkillCooldown(Slot)==0&&Sim.KitProjectileCount==0&&Sim.KitFieldCount==0,
                    "hidden lock consumed skill");
                return;
            }
            if(local)
            {
                Check(Sim.KitProjectileCount==1&&Vector2.Dot(Sim.KitProjectileAt(0).Direction,side)>.995f,
                    "local launch ignored the locked hero");
                return;
            }
            Wait(20);
            Check(manual||intercept ? Hp(Foe)<hp&&Hp(locked)==other : Hp(Foe)==hp&&Hp(locked)<other,
                $"lock changed impact manual={manual} intercept={intercept} local={local}");
            Console.WriteLine($"TAP team={Team} skill={Slot} drag={manual} intercept={intercept} local={local} near={hp-Hp(Foe)} side={other-Hp(locked)}");
        }

        public void CheckExplicitCommands()
        {
            var c=Wave()[0];c.Position=Forward*1.35f;
            float hp=Hp(Foe),minion=c.Health;
            void Command(CombatTarget choice)
            {
                var cmd=new MapInputCommand(Sim.TickIndex+1,Sim.TickIndex,Vector2.Zero,true,target:choice);
                byte[] data=MapMatchWire.EncodeInput(cmd);
                Check(MapMatchWire.TryDecodeInput(data,out var copy)&&copy.Target.Mode==choice.Mode&&copy.Target.Id==choice.Id,
                    "attack command did not round-trip");
                data[0]=2;Check(!MapMatchWire.TryDecodeInput(data,out _),"old wire version accepted");
                Sim.SetAuthorityInput(Me,new(Vector2.Zero,true,target:copy.Target));
                Sim.AdvanceAuthoritative();
            }
            Command(new CombatTarget(AttackMode.Building));
            Command(new CombatTarget(AttackMode.Hero,Ally));
            Command(new CombatTarget(AttackMode.Camp));
            Command(new CombatTarget(AttackMode.Guardian));
            Command(new CombatTarget(AttackMode.Spirit));
            Command(new CombatTarget(AttackMode.LastHit));
            Check(Hp(Foe)==hp&&c.Health==minion&&Sim.PlayerAt(Me).LastShot==0,"unavailable choice silently retargeted");
            c.Health=1f;
            var finish=new CombatTarget(AttackMode.LastHit);
            Check(Sim.AttackPreview(Me,finish,out var point,out bool inReach)&&point==c.Position&&inReach,"missing lethal preview");
            Command(finish);
            Check(c.Health==0&&Hp(Foe)==hp,"finish did not hit selected creep");
        }

        public void CheckHeroLock()
        {
            Place(Foe+1,Forward*3.1f);
            float hp=Hp(Foe),other=Hp(Foe+1);
            var pick=new CombatTarget(AttackMode.Hero,Foe+1);
            Check(Sim.AttackPreview(Me,pick,out var p,out bool ready)&&ready&&p==Pos(Foe+1),"visible hero not selectable");
            Sim.GrantInvisibility(Foe+1,1f);
            Check(!Sim.AttackPreview(Me,pick,out _,out _),"lock leaked hidden position");
            Sim.SetAuthorityInput(Me,new(Vector2.Zero,true,Slot,Forward,target:pick,skillTarget:pick));
            Sim.AdvanceAuthoritative();
            Check(Sim.SkillCooldown(Slot)==0&&Hp(Foe)==hp&&Hp(Foe+1)==other,"hidden hero silently replaced");
            Wait(Sim.TickIndex+Ticks(1));
            Sim.SetAuthorityInput(Me,new(Vector2.Zero,true,target:pick));
            Sim.AdvanceAuthoritative();
            Check(Hp(Foe)==hp&&Hp(Foe+1)<other,"auto attack ignored lock");
        }

        public void CheckPractice()
        {
            var d=Sim.Training??throw new InvalidOperationException("Missing practice state");
            Check(d.Me==Me&&d.Enemy==Foe&&Sim.Economy?.Level(Me)==6&&Sim.CanShop(Me),"practice setup");
            Check(Sim.TryBuyItem(Me,1)&&Sim.Economy!.EquipmentAt(Me,0)==1,"practice purchase");
            Check(Sim.TickIndex==0&&Sim.KitFieldCount==0&&Sim.KitProjectileCount==0&&d.Casts==0&&
                Sim.SkillCooldown(1)==0&&!Sim.IsRecordingReplay,"state carried across attempts");
            Sim.PracticeCancel();
            Check(d.Cancels==1,"missing cancellation");
            var start=Pos(Foe);
            var original=Hp(Ally);
            if(d.Mode==OfflineSkirmish.Exercise.Rescue)
                Check(original<Sim.MaxHealth(Ally),"ally must begin wounded");
            if(d.Mode==OfflineSkirmish.Exercise.Cover)Check(!Sim.CanSeeHero(Team,Foe),"brush target already visible");
            if(d.Mode==OfflineSkirmish.Exercise.Siege)Check(Sim.TacticalSignals(Team).Count>0,"missing siege command");
            for(int i=0;i<36;i++)Sim.Advance(Vector2.Zero,false);
            if(d.Mode==OfflineSkirmish.Exercise.Wave)Check(d.WaveReady,"wave not deployed");
            if(d.Mode==OfflineSkirmish.Exercise.Moving)Check(start!=Pos(Foe),"moving drill stationary");
            if(d.Mode==OfflineSkirmish.Exercise.Dummy)Check(start==Pos(Foe),"dummy wandered");
            if(d.Mode==OfflineSkirmish.Exercise.Rescue)Check(Hp(Ally)<original,"rescue partner not under attack");
            if(Skill.kind=="heal")Sim.ApplyLaneDamage(Me,300,1-Team);
            if(Skill.target=="ally")Place(Ally,Vector2.UnitX);
            Sim.Advance(Vector2.Zero,false,extraSkill:Slot,extraAim:Aim);
            Check(d.Casts+d.Rejected==1,"missing attempt log");
            if(d.Mode==OfflineSkirmish.Exercise.Dummy)Check(d.Casts==1,"dummy cast rejected");
            Check(Sim.PracticeRestore()&&Sim.SkillCooldown(Slot)==0&&Hp(Me)==Sim.MaxHealth(Me),"restore failed");
            bool blocked=false;
            try{Sim.BeginPractice(d.Mode);}catch(InvalidOperationException){blocked=true;}
            Check(blocked,"double practice setup");
        }

        public void CheckInputTape(Func<Duel> rebuild)
        {
            var choice=new CombatTarget(AttackMode.Hero,Foe);
            var tape=new ReplayTape(1,0,Enumerable.Range(0,10).ToArray(),"combat-choice-v5",false);
            Sim.EnableReplayRecording(tape);
            Sim.Advance(Vector2.Zero,true,extraSkill:2,extraAim:Forward,target:choice,skillTarget:choice,attackPressed:true);
            while(!Sim.Ended)Sim.Advance(Vector2.Zero,false);
            using var bytes=new MemoryStream();tape.Save(bytes);bytes.Position=0;
            var saved=ReplayTape.Load(bytes);
            var first=saved.FrameAt(0);
            Check(first.Pressed&&first.Target.Id==Foe&&first.SkillTarget.Mode==AttackMode.Hero,"target tape round trip");
            var fresh=rebuild().Sim;
            var player=new ReplayPlayer(saved,fresh);
            while(!player.Complete&&!player.Diverged)player.Step();
            Check(player.Complete&&!player.Diverged&&fresh.ReplayDigest()==Sim.ReplayDigest(),"target replay diverged");
            var old=bytes.ToArray();old[3]=(byte)'1';
            bool rejected=false;
            try{ReplayTape.Load(new MemoryStream(old));}catch(InvalidDataException){rejected=true;}
            Check(rejected,"prior tape protocol version accepted");
        }

        public void CheckHeroProjection(string id)
        {
            var authority=new MapMatchAuthority(Sim,Enumerable.Range(0,10).ToArray());
            Check(authority.TryConnect(authority.InviteCredential(Me),out var session),"missing connection");
            authority.Step();
            Check(authority.TrySnapshot(session,out var view),"missing projection");
            var snapshot=MapMatchWire.DecodeSnapshot(view);
            var me=snapshot.Entities.Single(e=>e.Kind==MapEntityKind.Hero&&e.Id==Me);
            var kind=(MapHeroKind)me.Variant;
            Check(snapshot.Team==Team&&snapshot.Seat==Me&&kind!=MapHeroKind.Unknown&&
                kind==MapMatchWire.HeroKind(id)&&MapMatchWire.HeroId(kind)==id,"hero projection changed identity");
        }

        public void CheckInputTransport()
        {
            var authority=new MapMatchAuthority(Sim,Enumerable.Range(0,10).ToArray());
            string ticket=authority.InviteCredential(Me);
            Check(authority.TryConnect(ticket,out var session),"missing connection");
            var enemy=new CombatTarget(AttackMode.Hero,Foe);
            float hp=Hp(Foe);
            byte[] Packet(uint seq,byte skill=0,bool newPress=false)=>
                MapMatchWire.EncodeInput(new MapInputCommand(seq,authority.Tick,Vector2.Zero,true,skill,target:enemy,pressed:newPress));
            var held=Packet(1,3);
            Check(authority.Submit(session,held)==MapMatchAuthority.SubmitStatus.Accepted,"cloak held input rejected");
            authority.Step();
            Check(authority.Submit(session,held)==MapMatchAuthority.SubmitStatus.Duplicate,"duplicate cloak accepted");
            Check(authority.TrySnapshot(session,out var view)&&MapMatchWire.DecodeSnapshot(view).VeilTicks==36,"missing private cloak status");
            authority.Step();
            Check(Hp(Foe)==hp,"packet gap revealed stealth");
            Check(authority.Submit(session,Packet(2,newPress:true))==MapMatchAuthority.SubmitStatus.Accepted,"new press rejected");
            authority.Step();
            Check(Hp(Foe)<hp&&Sim.Veil(Me)==-2,"fresh press between packets lost");
            authority.Disconnect(session);
            Check(authority.TryConnect(ticket,out var restored)&&authority.TrySnapshot(restored,out var bytes)&&
                MapMatchWire.DecodeSnapshot(bytes).AcknowledgedSequence==2,"reconnect acknowledgement");
            float remaining=Hp(Foe);
            while(!Sim.Ended)authority.Step();
            Check(Hp(Foe)==remaining,"old press survived reconnect");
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

    private static void CheckExpansion(string balance, IReadOnlyDictionary<string, Kit> kits)
    {
        var ids = kits.Keys.ToArray();
        string Role(string hero) => JsonSerializer.Deserialize<JsonElement>(
            File.ReadAllText(Path.Combine(balance, $"hero_{hero}.json"))).GetProperty("role").GetString()!;
        string[] classes = ids.Select(Role).ToArray();
        int[] slots = Enumerable.Range(0,ids.Length).ToArray();
        foreach (int preferred in slots.Append(-1))
        for (int seed=0;seed<48;seed++)
        {
            int[] draft=ArenaRoles.DraftMatch(classes, slots, seed, preferred, 2);
            if (draft.Length!=10 || draft.Distinct().Count()!=10 || (preferred>=0 && draft[2]!=preferred))
                throw new InvalidOperationException("Draft must retain the pick and use ten distinct heroes.");
            for (int side=0;side<2;side++)
                if(draft.Skip(side*5).Take(5).Select(i=>ArenaRoles.ForClass(classes[i])).Distinct().Count()!=5)
                    throw new InvalidOperationException("Missing position");
        }
        foreach(int team in new[]{0,1})
        {
            var a=new Duel(balance,kits,"asteria",3,team,allyId:"granit");
            int second=a.Foe+1, outside=a.Foe+2;
            var center=4*a.Forward;
            a.Place(second,center+new Vector2(3.19f,0));
            a.Place(outside,center-new Vector2(3.30f,0));
            float firstHp=a.Hp(a.Foe), secondHp=a.Hp(second),outsideHp=a.Hp(outside);
            a.Step(3);
            a.Check(a.Sim.KitFieldCount==1 && a.Sim.KitFieldVortex(0),"no black hole warning");
            var field=a.Sim.KitFieldAt(0);
            a.Check(field.Contains(field.Center+Vector2.UnitX*field.Radius),"inclusive radius");
            a.Wait(field.StartsAt-1);
            a.Near(a.Hp(a.Foe),firstHp,"early damage");
            a.Step();
            a.Near(firstHp-a.Hp(a.Foe),50f,"first pulse");
            a.Near(secondHp-a.Hp(second),50f,"second victim");
            a.Near(outsideHp,a.Hp(outside),"outside victim");
            a.Near(Vector2.Distance(a.Pos(second),center),2.65f,"first outer pull");
            a.Wait(field.EndsBefore);
            a.Near(firstHp-a.Hp(a.Foe),300f,"six pulses");
            a.Near(secondHp-a.Hp(second),300f,"six pulses on outer victim");
            a.Check(Vector2.Distance(a.Pos(second),center)<.1f,"continuous inward movement");
            a.Check(a.Sim.KitFieldCount==0 && !a.Sim.HeroCastLocked(a.Me),"lingering vortex");

            var blocked=new Duel(balance,kits,"asteria",3,team,allyId:"omela");
            var wall=new MapMotion.Circle(4.8f*blocked.Forward,.35f);
            blocked.Step(3);
            blocked.Check(blocked.Motion.TryAddTemporaryBarrier(wall,150,blocked.Sim.TickIndex),"barrier setup");
            blocked.Wait(108);
            blocked.Check(Vector2.Dot(blocked.Pos(blocked.Foe),blocked.Forward)>5.67f,"vortex crossed barrier");
            var interrupted=new Duel(balance,kits,"asteria",3,team,allyId:"iskra");
            interrupted.Step(3);interrupted.Wait(19);
            float hp=interrupted.Hp(interrupted.Foe);
            interrupted.Sim.ApplyLaneDamage(interrupted.Me,10000,1-team);
            interrupted.Wait(107);
            interrupted.Near(interrupted.Hp(interrupted.Foe),hp,"vortex continued after death");

            // These are scripted training compositions. Two mages need not
            // occupy the same role in the standard five-position draft.
            void CastDuringVortex(Duel d,int seat,int slot,Vector2 aim,int recipient=-1)
            {
                var pick=recipient<0?default:new CombatTarget(AttackMode.Hero,recipient);
                d.Sim.SetAuthorityInput(seat,new(Vector2.Zero,false,slot,aim,skillTarget:pick));
                d.Sim.AdvanceAuthoritative();
                d.Check(d.Sim.HeroSkillCue(seat,slot)==d.Sim.TickIndex &&
                    d.Sim.SeatSkillCooldown(seat,slot)>0,"partner cast was not accepted");
            }

            // Align Granit's first quake with the second vortex pulse.
            // The pulls point in opposite directions and both are bounded.
            var quake=new Duel(balance,kits,"asteria",3,team,allyId:"granit");
            quake.Place(quake.Ally,quake.Forward*7.5f);
            float quakeHp=quake.Hp(quake.Foe);
            quake.Step(3);quake.Wait(3);
            CastDuringVortex(quake,quake.Ally,3,-quake.Forward);
            quake.Wait(27);
            quake.Near(quakeHp-quake.Hp(quake.Foe),50f,"early quake");
            quake.Near(Vector2.Dot(quake.Pos(quake.Foe),quake.Forward),5.46f,"first vortex pull");
            quake.Step();
            quake.Near(quakeHp-quake.Hp(quake.Foe),190f,"simultaneous quake and vortex damage");
            quake.Near(Vector2.Dot(quake.Pos(quake.Foe),quake.Forward),6.22f,"opposing pulls");
            quake.Check(quake.Sim.VisualStatus(quake.Foe).HasFlag(Status.Root),"quake did not root");
            quake.Wait(103);
            quake.Near(quakeHp-quake.Hp(quake.Foe),570f,"combined quake and vortex damage");
            quake.Near(Vector2.Dot(quake.Pos(quake.Foe),quake.Forward),4.06f,"extra quake pull");

            // The first pull closes a 4 m gap to 2.92 m. Iskra's 3.5 m arc
            // must now reach the secondary victim without transferring stun.
            var chain=new Duel(balance,kits,"asteria",3,team,allyId:"iskra");
            int next=chain.Foe+1;
            chain.Place(next,chain.Forward*2f);
            float primaryHp=chain.Hp(chain.Foe),arcHp=chain.Hp(next);
            float arcRange=kits["iskra"].skills[1].map_chain_radius;
            chain.Check(Vector2.Distance(chain.Pos(chain.Foe),chain.Pos(next))>arcRange,"arc already in range");
            chain.Step(3);chain.Wait(13);
            chain.Check(Vector2.Distance(chain.Pos(chain.Foe),chain.Pos(next))<arcRange,"vortex did not set up arc");
            CastDuringVortex(chain,chain.Ally,2,chain.Forward,chain.Foe);
            chain.Near(primaryHp-chain.Hp(chain.Foe),200f,"vortex and chain primary");
            chain.Near(arcHp-chain.Hp(next),95f,"vortex and chain secondary");
            chain.Check(chain.Sim.VisualStatus(chain.Foe).HasFlag(Status.Stun)&&
                !chain.Sim.VisualStatus(next).HasFlag(Status.Stun),"incorrect chain stun target");
            chain.Wait(103);
            chain.Near(primaryHp-chain.Hp(chain.Foe),450f,"lost vortex pulses during chain stun");
            chain.Near(arcHp-chain.Hp(next),345f,"duplicate arc during later pulls");

            // Omela's trap is armed but still outside the first pull.
            // Only the second pull brings the stationary victim inside.
            var trap=new Duel(balance,kits,"asteria",3,team,allyId:"omela");
            float trapHp=trap.Hp(trap.Foe);
            trap.Step(3);
            var trapPoint=trap.Forward*2.8f;
            CastDuringVortex(trap,trap.Ally,2,(trapPoint-trap.Pos(trap.Ally))/kits["omela"].skills[1].range);
            trap.Wait(27);
            trap.Check(trap.Sim.KitFieldCount==2&&trap.Sim.KitFieldArmed(1)&&
                !trap.Sim.VisualStatus(trap.Foe).HasFlag(Status.Root),"early trap activation");
            trap.Near(trapHp-trap.Hp(trap.Foe),50f,"trap struck outside its radius");
            trap.Step();
            trap.Check(trap.Sim.VisualStatus(trap.Foe).HasFlag(Status.Root)&&!trap.Sim.KitFieldArmed(1),
                "second pull failed to trigger vines");
            trap.Wait(103);
            trap.Near(trapHp-trap.Hp(trap.Foe),400f,"trap triggered more than once or vortex stopped");
            trap.Near(Vector2.Distance(trap.Pos(trap.Foe),center),0f,"root prevented forced motion");

            // Test hostile interruption during the warning and after the
            // first pulse. A separate observer avoids damage from the basic
            // attack forced on Asteria by Ratibor's taunt.
            foreach(var (enemy,slot,status) in new[]{("iskra",2,Status.Stun),("ratibor",3,Status.Taunt)})
            foreach(uint before in new uint[]{3,19})
            {
                var stop=new Duel(balance,kits,"asteria",3,team,foeId:enemy);
                int witness=stop.Foe+1;
                stop.Place(stop.Foe,3f*stop.Forward);
                stop.Place(witness,center+Vector2.UnitX*1.9f);
                float initial=stop.Hp(witness);
                stop.Step(3);stop.Wait(before);
                var prior=stop.Pos(witness);
                float current=stop.Hp(witness);
                stop.Near(initial-current,before==3?0f:50f,"interruption timing");
                stop.Check(stop.Sim.HeroCastLocked(stop.Me),"channel not active before "+status);
                CastDuringVortex(stop,stop.Foe,slot,-stop.Forward,enemy=="iskra"?stop.Me:-1);
                stop.Check(stop.Sim.VisualStatus(stop.Me).HasFlag(status)&&stop.Hp(stop.Me)>0,
                    "missing non-lethal "+status);
                stop.Check(stop.Sim.KitFieldCount==0&&!stop.Sim.HeroCastLocked(stop.Me),
                    status+" failed to cancel vortex");
                stop.Wait(107);
                stop.Near(stop.Hp(witness),current,"post-interruption pulse after "+status);
                stop.Near(Vector2.Distance(stop.Pos(witness),prior),0,"post-interruption pull after "+status);
                stop.Step(3);
                stop.Check(stop.Sim.SkillCue(3)==1&&stop.Sim.SkillCooldown(3)>0&&stop.Sim.KitFieldCount==0,
                    status+" refunded the vortex cooldown");
            }
        }
        Console.WriteLine("PASS 624 drafts, 12 picks and automatic, 10 unique heroes, both sides of the vortex, radius, six pulls, wall and cancellation.");
        Console.WriteLine("PASS vortex on both teams: Granit opposing pulls, Iskra chain, Omela trap, stun and taunt during warning and active channel.");
    }

    private static void CheckPracticeRecovery(string balance,IReadOnlyDictionary<string,Kit> kits)
    {
        for(int team=0;team<=1;team++)
        {
            Duel Make(string id,int slot,bool rescue=false)=>new(balance,kits,id,slot,team,teamDrill:true,
                practice:rescue?OfflineSkirmish.Exercise.Rescue:OfflineSkirmish.Exercise.Dummy);
            void Idle(Duel duel,int count)
            {
                for(int n=0;n<count;n++)duel.Sim.Advance(Vector2.Zero,false);
            }
            foreach(string kit in kits.Keys)
            {
                var game=Make(kit,1);
                var sim=game.Sim;
                int foe=game.Foe;
                var origin=game.Pos(foe);
                Idle(game,1);
                for(int n=0;n<3;n++)
                {
                    sim.ApplySummonDamage(foe,100000,team,game.Me);
                    var at=sim.PlayerAt(foe).RespawnAt;
                    game.Check(game.Hp(foe)==0&&at>sim.TickIndex,"drill knockout");
                    if(n==2)game.Check(sim.PracticeRestore(),"drill immediate restore");
                    else Idle(game,checked((int)(at-sim.TickIndex)));
                    game.Check(game.Hp(foe)>0&&sim.PlayerAt(foe).RespawnAt==0&&game.Pos(foe)==origin&&
                        sim.CanSeeHero(team,foe)&&sim.Training!.LastStrike[foe]==0,"drill respawn "+n);
                }
            }

            var escape=Make("veya",2,true);
            escape.Sim.Advance(Vector2.Zero,false,extraSkill:2,extraAim:Vector2.UnitX);
            Idle(escape,149);
            escape.Check(escape.Sim.Training is {Casts:1,FirstResponse:0,Preventive:0},"dash counted as protection");
            var medic=Make("tikhon",1,true);
            medic.Sim.Advance(Vector2.Zero,false,extraSkill:1);
            medic.Check(medic.Sim.Training is {FirstResponse:0,Preventive:1,HealedAlly:>0},"early heal");
            var shield=Make("tikhon",2,true);
            Idle(shield,31);
            shield.Sim.Advance(Vector2.Zero,false,extraSkill:2,extraAim:Vector2.Normalize(shield.Pos(shield.Ally)));
            shield.Check(shield.Sim.Training!.FirstResponse==0,"unused shield scored");
            Idle(shield,60);
            shield.Check(shield.Sim.Training is {Absorbed:>0,FirstResponse:>32,Preventive:0},"shield absorption");
            foreach(string id in new[]{"veya","asteria"})
            foreach(bool hit in new[]{false,true})
            {
                var game=Make(id,3);
                var aim=hit?game.Forward*(2.75f/game.Skill.range):Vector2.UnitX;
                game.Sim.Advance(Vector2.Zero,false,extraSkill:3,extraAim:aim);
                Idle(game,149);
                var d=game.Sim.Training!;
                game.Check(d.Casts==1&&d.Misses==(hit?0:1)&&d.ConnectedZones==(hit?1:0)&&
                    d.Hits==(hit?game.Skill.map_channel_hits:0),
                    $"volley hit={hit} casts={d.Casts} misses={d.Misses} zones={d.ConnectedZones} hits={d.Hits}");
            }
        }
        Console.WriteLine("Practice recovery: two respawns and immediate restore on both sides, rescue timing and volley scoring passed.");
    }

    private static void CheckBotProgression(IEnumerable<string> ids)
    {
        var rules=new SkillUpgradeState.Rules
        {
            enabled=true,choice_sec=12,tiers=new[]{new SkillUpgradeState.Tier{level=3,skill_slot=0}},
            fallback_role=new SkillUpgradeState.Role{bot_potency_chance=.5f}
        };
        foreach(string id in ids)
        {
            var picks=new HashSet<SkillUpgradeState.Choice>();
            for(uint seed=0;seed<32;seed++)
            {
                var skills=new SkillUpgradeState(rules,10,seed);
                foreach(int seat in new[]{0,7})
                {
                    skills.BindBotKit(seat,id);
                    skills.Advance(seat,3,1,"",true);
                }
                if(skills.Chosen(0,0)!=skills.Chosen(7,0))throw new InvalidOperationException("Seat-dependent upgrade "+id);
                picks.Add(skills.Chosen(0,0));
            }
            if(picks.Count!=2)throw new InvalidOperationException("Missing upgrade variation "+id);
        }
    }

    private static void CheckPracticeScoring(string balance,IReadOnlyDictionary<string, Kit> kits)
    {
        for(int team=0;team<=1;team++)
        {
            Duel Dummy(string id,bool visuals=true)=>new(balance,kits,id,1,team,teamDrill:true,
                practice:OfflineSkirmish.Exercise.Dummy,practiceVisuals:visuals);
            void Fire(Duel game,Vector2 aim)
            {
                game.Sim.Advance(Vector2.Zero,false,extraSkill:1,extraAim:aim);
                for(int n=0;n<45;++n)game.Sim.Advance(Vector2.Zero,false);
            }

            var pair=new Duel(balance,kits,"iskra",1,team,teamDrill:true,practice:OfflineSkirmish.Exercise.Moving);
            pair.Sim.Advance(Vector2.Zero,false);
            var d=pair.Sim.Training!;
            void Hit(int source,int target)=>pair.Sim.ApplySummonDamage(target,20f,team,source);
            Hit(d.Me,d.Enemy);Hit(d.Ally,d.Other);
            bool unrelated=d.FollowUps!=0;
            Hit(d.Me,d.Other);Hit(d.Ally,d.Enemy);Hit(d.Ally,d.Enemy);Hit(d.Ally,d.Other);
            int followed=d.FollowUps;
            Hit(d.Me,d.Enemy);
            for(int n=0;n<61;++n)pair.Sim.Advance(Vector2.Zero,false);
            Hit(d.Ally,d.Enemy);

            var direct=Dummy("iskra",false);
            Fire(direct,direct.Forward);
            var wall=Dummy("granit");
            wall.Place(wall.Foe,wall.Forward*5f);
            var rules=new MapMotion.ObstacleRules {blocks_projectile=true,blocks_vision=false};
            wall.Check(wall.Motion.TryAddTemporaryBarrier(new MapMotion.Circle(wall.Forward*2.5f,.5f,rules),50,0),
                "practice wall setup");
            Fire(wall,wall.Forward);
            var missed=Dummy("iskra",false);
            Fire(missed,Vector2.UnitX);
            var wave=new Duel(balance,kits,"strizh",1,team,wave:true,teamDrill:true,practice:OfflineSkirmish.Exercise.Wave);
            for(int n=0;n<35;n++)wave.Sim.Advance(Vector2.Zero,false);
            wave.Place(wave.Foe,-wave.Forward*5);
            Fire(wave,wave.Forward);
            pair.Check(!unrelated&&followed==2&&d.FollowUps==2&&
                direct.Sim.Training is {Hits:1,Misses:0}&&wall.Sim.Training is {Hits:0,Misses:1}&&
                missed.Sim.Training is {Hits:0,Misses:1}&&wave.Sim.Training is {CreepDamage:>0,Misses:0},
                $"practice scores unrelated={unrelated} follow={followed}/{d.FollowUps} " +
                $"direct={direct.Sim.Training!.Misses} wall={wall.Sim.Training!.Misses} " +
                $"empty={missed.Sim.Training!.Misses} wave={wave.Sim.Training!.Misses}");
        }
        Console.WriteLine("PASS practice scoring on both sides for separate targets, follow-up expiry, headless hits, walls, empty shots and piercing arrows.");
    }

    internal static void Run(string balance, IReadOnlyDictionary<string, Kit> kits)
    {
        var order = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(balance, "heroes.json"))).GetProperty("order");
        RequireRoster(order.EnumerateArray().Select(x => x.GetString()!).ToArray(), kits);
        CheckExpansion(balance,kits);
        CheckPracticeScoring(balance,kits);
        CheckPracticeRecovery(balance,kits);
        CheckBotProgression(kits.Keys);
        CheckAttackPriority(balance,kits);
        CheckFieldVariants(balance,kits);
        CheckSkillResources(balance,kits);
        CheckJungleSpell(balance,kits);
        CheckTeamBots(balance,kits);
        CheckHeroBots(balance,kits);
        CheckLaneBots(balance,kits);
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
                Create(slot).CheckCooldownLife();
                new Duel(balance,kits,id,slot,team,teamDrill:true,practice:OfflineSkirmish.Exercise.Dummy).CheckPractice();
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
            if(id is "iskra" or "lada" or "mgla" or "tikhon")
            {
                int targetSlot=id=="tikhon"?3:2;
                foreach(float? angle in new float?[]{0,.25f,.5f,1,5,null,-.5f,-3,3,-5,5.1f,-5.1f})
                    Create(targetSlot,wave:true).CheckWaveAim(angle);
                if(id!="tikhon")
                    foreach(float angle in new[]{0f,.25f,.5f,1f,3f,5f})Create(targetSlot,wave:true).CheckWaveAim(angle,true);
            }
            if(id=="mgla")
            {
                Create(3).CheckHeldAttack();
                Create(3).CheckVeilExpiry();
                Create(3).CheckVeilExpiry(empty:true);
                Create(3).CheckVeilExpiry(death:true);
                new Duel(balance,kits,id,3,team,local:true).CheckInputTransport();
            }
            Duel FreshTape()=>new Duel(balance,kits,id,2,team,local:true);
            FreshTape().CheckInputTape(FreshTape);
            FreshTape().CheckHeroProjection(id);
            if(id=="iskra")
                foreach(var mode in Enum.GetValues<OfflineSkirmish.Exercise>())
                    new Duel(balance,kits,id,2,team,hidden:mode==OfflineSkirmish.Exercise.Cover,
                        wave:mode is OfflineSkirmish.Exercise.Siege or OfflineSkirmish.Exercise.Wave,
                        teamDrill:true,practice:mode).CheckPractice();
            if(id=="iskra"){Create(2,wave:true).CheckExplicitCommands();Create(2).CheckHeroLock();}
            if (id == "iskra")
            {
                for(int slot=1;slot<=3;slot++)
                {
                    Create(slot).CheckTapLock();
                    Create(slot).CheckTapLock(hidden:true);
                }
                Create(1).CheckTapLock(manual:true);
                Create(1).CheckTapLock(intercept:true);
                new Duel(balance,kits,id,1,team,local:true).CheckTapLock(local:true);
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
        Console.WriteLine("PASS every hero x 2 sides, projected identity, replay controls, end digest and unsupported version rejection.");
        Console.WriteLine("PASS hero selection comparing original and 3/5 degree cones, 36 locked creep casts.");
        Console.WriteLine("PASS practice for every hero and skill, six exercises x two teams, gear, restoration, command and clean start.");
        Console.WriteLine("PASS life cooldowns, wave aim, explicit target / no fallback, held stealth and wire version on both sides.");
        Console.WriteLine("PASS 36 live skills x 2 sides with real stats, cooldown boundaries, effect timing and control.");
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
