using System.Numerics;
using System.Text.Json;
using Rubezh.Simulation;
using Kit = Rubezh.Simulation.OfflineSkirmish.KitSpec;
using Status = Rubezh.Simulation.OfflineSkirmish.KitVisualStatus;

internal static partial class LiveKitChecks
{
    private static void CheckAttackPriority(string balance, IReadOnlyDictionary<string, Kit> kits)
    {
        var options = new JsonSerializerOptions { IncludeFields = true };
        T Read<T>(string file) => JsonSerializer.Deserialize<T>(
            File.ReadAllText(Path.Combine(balance, file + ".json")), options)!;
        for (int team = 0; team <= 1; team++)
        {
            Duel ThreeTargets(bool bot = false)
            {
                var match = new Duel(balance, kits, "strizh", 1, team, bot:bot, foeId:"granit");
                match.Sim.BotSkillPolicy = null;
                match.Place(match.Foe + 1, -Vector2.UnitX * 4f);
                match.Place(match.Foe + 2, -match.Forward * 2f);
                // 40% of Granit's 1500 vs 500 of Mgla's 900. A third
                // opponent is closer than either, at full health.
                match.Sim.ApplyLaneDamage(match.Foe, match.Hp(match.Foe) - 600f, team);
                match.Sim.ApplyLaneDamage(match.Foe + 1, match.Hp(match.Foe + 1) - 500f, team);
                return match;
            }
            foreach (TargetPriority priority in Enum.GetValues<TargetPriority>())
            {
                var d = ThreeTargets();
                int wanted = d.Foe + (priority == TargetPriority.Nearest ? 2 :
                    priority == TargetPriority.Effective ? 1 : 0);
                d.Check(d.Sim.GetTargetPriority(d.Me) == TargetPriority.Effective, "default attack priority");
                d.Sim.SetTargetPriority(d.Me, priority);
                string before = d.Sim.ReplayDigest();
                d.Check(d.Sim.AutoAttackTarget(d.Me) == wanted && d.Sim.ReplayDigest() == before &&
                    d.Sim.GetTargetPriority(d.Ally) == TargetPriority.Effective, "pure per-seat preview " + priority);
                d.Step(attack:true);
                d.Check(d.Sim.PlayerAt(d.Me).ShotTarget == wanted + 1, "authoritative shot " + priority);
            }
            var bot = ThreeTargets(true);
            bot.Sim.AdvanceAuthoritative();
            bot.Check(bot.Sim.PlayerAt(bot.Me).ShotTarget == bot.Foe + 2, "bot fallback ignored effective priority");

            var locked = ThreeTargets();
            locked.Sim.SetAuthorityInput(locked.Me, new(Vector2.Zero, true,
                target:new CombatTarget(AttackMode.Hero, locked.Foe)));
            locked.Sim.AdvanceAuthoritative();
            locked.Check(locked.Sim.PlayerAt(locked.Me).ShotTarget == locked.Foe + 1, "explicit lock overridden");
            var hidden = ThreeTargets();
            hidden.Sim.GrantInvisibility(hidden.Foe + 1, 2f);
            hidden.Check(hidden.Sim.AutoAttackTarget(hidden.Me) == hidden.Foe, "automatic shot used unseen target");
            hidden.Sim.SetAuthorityInput(hidden.Me, new(Vector2.Zero, true,
                target:new CombatTarget(AttackMode.Hero, hidden.Foe + 1)));
            hidden.Sim.AdvanceAuthoritative();
            hidden.Check(hidden.Sim.PlayerAt(hidden.Me).LastShot == 0, "invalid explicit lock fell back to automatic");
            bool rejected = false;
            try { hidden.Sim.SetTargetPriority(hidden.Me, (TargetPriority)255); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            hidden.Check(rejected && hidden.Sim.GetTargetPriority(hidden.Me) == TargetPriority.Effective, "invalid priority");

            var guard = ThreeTargets();
            guard.Sim.ApplyLaneDamage(guard.Foe, 200f, team);
            guard.Place(guard.Foe + 2, guard.Pos(guard.Foe) + Vector2.UnitX * 3f);
            guard.Check(guard.Sim.AutoAttackTarget(guard.Me) == guard.Foe + 1, "ignored visible guard reduction");
            guard.Sim.GrantInvisibility(guard.Foe + 2, 2f);
            guard.Check(guard.Sim.TeamGuardActive(guard.Foe) && guard.Sim.AutoAttackTarget(guard.Me) == guard.Foe,
                "target selection exposed an unseen guard partner");
            guard.Step(attack:true);
            guard.Near(guard.Hp(guard.Foe), 400f - guard.Sim.BasicPreview(guard.Me) *
                (1f - kits["granit"].map_group_guard_reduction), "concealed partner still protects target");

            var shield = new Duel(balance, kits, "strizh", 1, team, foeId:"gorn");
            shield.Place(shield.Foe + 1, -Vector2.UnitX * 4f);
            shield.Sim.ApplyLaneDamage(shield.Foe, shield.Hp(shield.Foe) - 400f, team);
            shield.Sim.ApplyLaneDamage(shield.Foe + 1, shield.Hp(shield.Foe + 1) - 500f, team);
            shield.Check(shield.Sim.AutoAttackTarget(shield.Me) == shield.Foe, "unshielded target");
            shield.Step(reply:2);
            shield.Check(shield.Sim.PlayerAt(shield.Foe).Shield > 100f &&
                shield.Sim.AutoAttackTarget(shield.Me) == shield.Foe + 1, "personal shield ignored");

            var rolling = new Duel(balance, kits, "granit", 1, team, bot:true, allyId:"strizh",
                teamDrill:true, usePlans:false);
            rolling.Sim.BotSkillPolicy = null;
            rolling.Place(rolling.Me, -rolling.Forward * 16f);
            rolling.Place(rolling.Ally, Vector2.Zero);
            rolling.Place(rolling.Foe, rolling.Forward * 3f);
            rolling.Sim.AdvanceAuthoritative();
            var fired = rolling.Pos(rolling.Ally);
            rolling.Sim.AdvanceAuthoritative();
            rolling.Check(rolling.Sim.PlayerAt(rolling.Ally).LastShot == 1 &&
                Vector2.Dot(rolling.Pos(rolling.Ally) - fired, rolling.Forward) < 0f &&
                rolling.Sim.AutoAttackTarget(rolling.Ally) == rolling.Foe,
                "marksman did not create space while reloading");

            var crossing = new Duel(balance, kits, "granit", 1, team, bot:true);
            crossing.Sim.SetAuthorityInput(crossing.Foe, new(Vector2.UnitX, false));
            float start = crossing.Hp(crossing.Foe);
            for (int tick = 0; tick < 20 && crossing.Hp(crossing.Foe) == start; tick++)
                crossing.Sim.AdvanceAuthoritative();
            crossing.Check(crossing.Hp(crossing.Foe) < start && crossing.Sim.IsSuppressed(crossing.Foe),
                "hook failed to lead a continuously visible target");
            while (crossing.Sim.TickIndex < MatchMotion.TickRate * 2) crossing.Sim.AdvanceAuthoritative();
            crossing.Check(!crossing.Sim.IsSuppressed(crossing.Foe), "suppression outlived the pull");

            // Repeat with the same lateral motion but reverse during wind-up.
            // The fixed direction must not follow the victim after launch.
            var dodge = new Duel(balance, kits, "granit", 1, team, bot:true);
            dodge.Sim.SetAuthorityInput(dodge.Foe, new(Vector2.UnitX, false));
            dodge.Sim.AdvanceAuthoritative();
            dodge.Check(dodge.Sim.HeroSkillCue(dodge.Me, 1) == 1, "no hook wind-up");
            dodge.Sim.SetAuthorityInput(dodge.Foe, new(-Vector2.UnitX, false));
            for (int tick = 1; tick < 20; tick++) dodge.Sim.AdvanceAuthoritative();
            dodge.Check(dodge.Hp(dodge.Foe) == start && !dodge.Sim.IsSuppressed(dodge.Foe),
                "a committed hook changed direction after cast");
            foreach (bool hiddenStep in new[] { false, true })
            {
                var sample = new Duel(balance, kits, "veya", 1, team, bot:true);
                sample.Sim.BotSkillPolicy!.skill_order = new[] { 1, 2, 3 };
                if (hiddenStep) sample.Sim.GrantInvisibility(sample.Foe, 1f / MatchMotion.TickRate);
                sample.Sim.SetAuthorityInput(sample.Foe, new(Vector2.UnitX, false));
                sample.Sim.AdvanceAuthoritative();
                var direct = Vector2.Normalize(sample.Pos(sample.Foe) - sample.Pos(sample.Me));
                sample.Check(sample.Sim.KitProjectileCount == 1, $"no arrow for hiddenStep={hiddenStep}");
                var ray = sample.Sim.KitProjectileAt(0).Direction;
                sample.Check(hiddenStep ? Vector2.Distance(ray, direct) < .001f : ray.X > direct.X + .1f,
                    "lead must use two visible positions");
            }

            var interrupted = new Duel(balance, kits, "granit", 1, team, foeId:"ratibor");
            interrupted.Place(interrupted.Foe, 4f * interrupted.Forward);
            interrupted.Step(slot:1);
            interrupted.Step(reply:3);
            interrupted.Check(interrupted.Sim.VisualStatus(interrupted.Me).HasFlag(Status.Taunt), "taunt fixture");
            for (int tick = 2; tick < 20; tick++) interrupted.Step();
            interrupted.Check(!interrupted.Sim.IsSuppressed(interrupted.Foe) &&
                interrupted.Hp(interrupted.Foe) == interrupted.Sim.MaxHealth(interrupted.Foe),
                "taunt failed to interrupt a winding hook");

            Duel SpellDuel(string enemy, int spell)
            {
                var d = new Duel(balance, kits, "strizh", 1, team, foeId:enemy);
                var roles = new[] { "marksman", "tank", "fighter", "mage", "assassin" };
                d.Sim.ConfigureEconomy(new MatchEconomy.Config(Read<MatchEconomy.EconomyRules>("economy"),
                    Read<MatchEconomy.ProgressionRules>("progression"), Read<MatchEconomy.ItemRules>("items")),
                    Enumerable.Range(1, 10).ToDictionary(j => j, j => roles[(j - 1) % 5]), 25f, 4.5f);
                d.Sim.ConfigureMapRoles(90f, 30f, 3.5f, new BattlePlan().With(1, spell));
                d.Place(d.Foe, 3f * d.Forward);
                return d;
            }
            void EnemyCast(Duel d, int slot)
            {
                d.Sim.SetAuthorityInput(d.Foe, new(Vector2.Zero, false, slot, -d.Forward));
                d.Sim.AdvanceAuthoritative();
                d.Check(d.Sim.HeroSkillCue(d.Foe, slot) == d.Sim.TickIndex, "enemy spell setup");
            }

            var cleanse = SpellDuel("tikhon", 10);
            EnemyCast(cleanse, 3);
            cleanse.Check(cleanse.Sim.VisualStatus(cleanse.Me).HasFlag(Status.Stun) &&
                cleanse.Sim.TryBattleSpell(cleanse.Me) && !cleanse.Sim.VisualStatus(cleanse.Me).HasFlag(Status.Stun),
                "cleanse did not remove a stun");
            var immune = SpellDuel("ratibor", 10);
            immune.Check(immune.Sim.TryBattleSpell(immune.Me), "immunity unavailable");
            EnemyCast(immune, 3);
            immune.Check(!immune.Sim.VisualStatus(immune.Me).HasFlag(Status.Taunt), "immune hero was taunted");
            EnemyCast(immune, 2);
            immune.Check(!immune.Sim.VisualStatus(immune.Me).HasFlag(Status.Stun) &&
                immune.Hp(immune.Me) < immune.Sim.MaxHealth(immune.Me) && immune.Pos(immune.Me) == Vector2.Zero,
                "immunity must preserve damage while blocking charge control");
            var sprint = SpellDuel("ratibor", 3);
            sprint.Check(sprint.Sim.TryBattleSpell(sprint.Me), "sprint unavailable");
            EnemyCast(sprint, 1);
            for (int t = 0; t < 6; t++) sprint.Step();
            sprint.Check(sprint.Hp(sprint.Me) < sprint.Sim.MaxHealth(sprint.Me) &&
                !sprint.Sim.VisualStatus(sprint.Me).HasFlag(Status.Slow), "sprint failed to reject slow");
            foreach (bool preemptive in new[] { false, true })
            {
                var pull = SpellDuel("granit", 10);
                if (preemptive) pull.Check(pull.Sim.TryBattleSpell(pull.Me), "preemptive cleanse");
                EnemyCast(pull, 1);
                for (int t = 0; t < 18 && !pull.Sim.IsSuppressed(pull.Me); t++) pull.Step();
                pull.Check(pull.Sim.IsSuppressed(pull.Me) && !pull.Sim.TryBattleSpell(pull.Me),
                    "suppression was prevented or cleansed during pull");
            }
        }
        Console.WriteLine("PASS both teams: automatic priorities, explicit lock, hidden guard, shield, ranged spacing, lead and suppression.");
        Console.WriteLine("PASS both teams: taunt interrupt, cleansing, immunity, sprint and forced pull.");
    }
}
