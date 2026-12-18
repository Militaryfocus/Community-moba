using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;
using N2 = System.Numerics.Vector2;

namespace Rubezh.Preview
{
    // Deliberately isolated QA scene; no game-service, network or authentication dependency.
    public sealed class SkirmishView : MonoBehaviour
    {
        public TextAsset mapJson, progressionJson, creepJson, towerJson, coreJson, textsCsv, guardianJson, recallJson;
        public TextAsset[] heroJson;
        public GameObject[] avatars;
        public Camera battleCamera;
        public GameObject boltOrb, fieldMarker, guardianModel;
        public GameObject[] creepPrefabs;
        public GameObject[] structureMarkers;

        [Serializable] public sealed class Obstacle { public float[] pos; public float radius, lair_radius; public int team; public bool inner; public string kind; }
        [Serializable] public sealed class BrushZone { public float[] pos, radii; }
        [Serializable] public sealed class TrailRoute { public string id; }
        [Serializable] public sealed class Map
        {
            public float half_width, half_length, move_margin, hero_spawn_z, core_z, core_radius, max_match_sec;
            public float fountain_regen_hp, fountain_radius;
            public float hero_spawn_spacing = 1.7f;
            public Obstacle[] towers, stones;
            public BrushZone[] brushes;
            public TrailRoute[] side_paths;
            public Obstacle strazh;
        }
        [Serializable] public sealed class Skill
        {
            public string kind, short_key;
            public float range, speed, radius, damage, spawn_offset, cooldown, stun_sec, place_frac, windup_sec, dot_sec;
            public float amount, duration_sec, slow_sec, slow_mult;
        }
        [Serializable] public sealed class Hero
        {
            public string name_key;
            public float hp_max, move_speed, body_radius, attack_range, attack_damage, attack_cooldown;
            public Skill[] skills;
        }
        [Serializable] public sealed class Progression
        {
            public float respawn_base_sec, respawn_per_minute_sec, respawn_max_sec;
        }

        private OfflineSkirmish sim;
        private LaneCombat lanes;
        private int blessingRouteCount;
        private Transform guardianArm, guardianChest;
        private Quaternion restArm, restChest;
        private float guardianFloor;
        private int? queuedBlessingRoute;
        private sealed class CreepActor
        {
            public GameObject Root;
            public Animation Animation;
            public uint SeenTick;
            public uint PlayedAttack;
            public Vector3 Position, BaseScale;
            public float RecycleAt;
        }

        private readonly Dictionary<int, CreepActor> creepActors = new Dictionary<int, CreepActor>();
        private readonly Stack<CreepActor>[] creepPool = { new Stack<CreepActor>(), new Stack<CreepActor>() };
        private readonly List<int> expiredCreeps = new List<int>();
        private readonly Dictionary<int, int> creepTeams = new Dictionary<int, int>();
        private const float CreepArtScale = 0.78f;
        private GameObject[] proxies;
        private Animation[] legacy;
        private Vector3[] previous;
        private float[] previousHealth;
        private float[] deathUntil;
        private double timeBank;
        private int requestedSkill;
        private N2? requestedAim;
        private int aimingFinger = -1, aimingSkill;
        private Vector2 aimOrigin, aimTouch;
        private int playerIndex;
        private Vector2 touchOrigin;
        private int stick = -1;
        private const int IskraRosterSlot = 2, GranitRosterSlot = 0;
        private int humanId;
        private string[] playerClips;
        private string[] skillLabels;
        private bool attackPressed, recallPressed;
        private readonly Dictionary<string, string> shortText = new Dictionary<string, string>();
        private static readonly int[] Ids = { 130, 131, 1, 132, 133, 134, 135, 2, 136, 137 };
        private static readonly Color Blue = new Color(.22f, .62f, .97f);
        private static readonly Color Red = new Color(.98f, .28f, .26f);

        private void Start()
        {
            Application.targetFrameRate = 60;
            QualitySettings.shadows = ShadowQuality.All;
            var language = Application.systemLanguage;
            var column = language == SystemLanguage.Russian ? 1 :
                language == SystemLanguage.Indonesian ? 3 :
                language == SystemLanguage.Chinese || language == SystemLanguage.ChineseSimplified ||
                language == SystemLanguage.ChineseTraditional ? 5 : 2;
            foreach (var line in textsCsv.text.Split('\n'))
            {
                if (!line.StartsWith("BATTLE_RECALL,", StringComparison.Ordinal) && !line.StartsWith("HERO_", StringComparison.Ordinal) && !line.StartsWith("SKILL_", StringComparison.Ordinal) && !line.StartsWith("BATTLE_GUARDIAN_", StringComparison.Ordinal))
                    continue;
                // The selected *_SHORT and hero *_NAME records are simple unquoted labels.
                var values = line.TrimEnd('\r').Split(',');
                if (values.Length == 6 && (values[0] == "BATTLE_RECALL" || values[0].StartsWith("HERO_", StringComparison.Ordinal) || values[0].StartsWith("BATTLE_GUARDIAN_", StringComparison.Ordinal) ||
                    values[0].EndsWith("_SHORT", StringComparison.Ordinal)))
                    shortText[values[0]] = values[column];
            }
        }

        private string RosterName(int slot) => Label(JsonUtility.FromJson<Hero>(heroJson[slot].text).name_key);
        private string Label(string key) => shortText.TryGetValue(key, out var value) ? value : key;

        private void BeginMatch(int slot)
        {
            if (sim != null) return;
            humanId = Ids[slot];
            var useGranit = slot == GranitRosterSlot;
            playerClips = useGranit ? new[] { "ram", "stone_skin", "quake" } : new[] { "bolt", "chain", "field" };
            var map = JsonUtility.FromJson<Map>(mapJson.text);
            var progression = JsonUtility.FromJson<Progression>(progressionJson.text);
            var roster = new List<MatchMotion.HeroSpec>();
            var weapons = new Dictionary<int, OfflineSkirmish.BasicAttack>();
            var circles = new List<MapMotion.Circle>();
            BoltMotion.Config? bolt = null;
            SkillTiming.TargetSpec? chain = null;
            SkillTiming.FieldSpec? field = null;
            OfflineSkirmish.GranitSpec? granit = null;
            foreach (var t in map.towers) AddObstacle(t, circles);
            AddObstacle(map.strazh, circles);
            foreach (var s in map.stones) AddObstacle(s, circles);
            circles.Add(new MapMotion.Circle(new N2(0f, -map.core_z), map.core_radius));
            circles.Add(new MapMotion.Circle(new N2(0f, map.core_z), map.core_radius));

            for (var i = 0; i < Ids.Length; i++)
            {
                var h = JsonUtility.FromJson<Hero>(heroJson[i].text);
                roster.Add(new MatchMotion.HeroSpec(Ids[i], i / 5, i % 5 - 2, h.hp_max, h.move_speed, h.body_radius));
                weapons.Add(Ids[i], new OfflineSkirmish.BasicAttack(h.attack_range, h.attack_damage, h.attack_cooldown));
                if (Ids[i] != humanId) continue;
                if (h.skills.Length != 3 || h.skills[2].kind != "aoe") throw new InvalidOperationException("Invalid QA loadout.");
                skillLabels = Array.ConvertAll(h.skills, skill => Label(skill.short_key));
                var first = h.skills[0];
                var second = h.skills[1];
                var zone = h.skills[2];
                var fieldSpec = new SkillTiming.FieldSpec(zone.range, zone.place_frac, zone.radius, zone.damage,
                    zone.windup_sec, zone.dot_sec, zone.cooldown);
                if (useGranit)
                {
                    if (first.kind != "dash" || second.kind != "shield") throw new InvalidOperationException("Invalid Granit loadout.");
                    granit = new OfflineSkirmish.GranitSpec(new SkillTiming.TargetSpec(first.range, first.damage,
                        first.stun_sec, first.cooldown), first.radius, second.amount, second.duration_sec, second.cooldown,
                        fieldSpec, zone.slow_sec, zone.slow_mult);
                }
                else
                {
                    if (first.kind != "projectile" || second.kind != "target") throw new InvalidOperationException("Invalid Iskra loadout.");
                    bolt = new BoltMotion.Config(first.range, first.speed, first.radius, first.damage, first.spawn_offset, first.cooldown);
                    chain = new SkillTiming.TargetSpec(second.range, second.damage, second.stun_sec, second.cooldown);
                    field = fieldSpec;
                }
            }

            var motion = new MatchMotion(roster, circles, new N2(map.half_width, map.half_length),
                map.move_margin, map.hero_spawn_z, map.hero_spawn_spacing);
            var creep = JsonUtility.FromJson<LaneCombat.CreepData>(creepJson.text);
            var tower = JsonUtility.FromJson<LaneCombat.DefenseData>(towerJson.text);
            var core = JsonUtility.FromJson<LaneCombat.DefenseData>(coreJson.text);
            var structures = new List<LaneObjectives.Building>();
            var radii = new List<float>();
            foreach (var t in map.towers)
            {
                structures.Add(new LaneObjectives.Building(t.team, new N2(t.pos[0], t.pos[1]), tower.hp_max, false, t.inner));
                radii.Add(t.radius);
            }
            structures.Add(new LaneObjectives.Building(0, new N2(0f, -map.core_z), core.hp_max, true, false));
            structures.Add(new LaneObjectives.Building(1, new N2(0f, map.core_z), core.hp_max, true, false));
            radii.Add(map.core_radius);
            radii.Add(map.core_radius);
            lanes = new LaneCombat(structures, radii, creep, tower, core, map.core_z);
            var bossData = JsonUtility.FromJson<GuardianEncounter.Data>(guardianJson.text);
            var guardian = new GuardianEncounter(bossData, new N2(map.strazh.pos[0], map.strazh.pos[1]), map.strazh.radius, map.strazh.lair_radius);
            blessingRouteCount = Mathf.Max(1, creep.lanes.Length);
            var recall = JsonUtility.FromJson<OfflineSkirmish.RecallData>(recallJson.text);
            recall.FountainZ = map.core_z;
            recall.FountainRadius = map.fountain_radius;
            recall.FountainRegen = map.fountain_regen_hp;
            sim = new OfflineSkirmish(motion, humanId, weapons, progression.respawn_base_sec,
                progression.respawn_per_minute_sec, progression.respawn_max_sec, map.max_match_sec, bolt, chain, field, lanes, granit, guardian, recall);
            guardianFloor = guardianModel.transform.position.y;
            foreach (var bone in guardianModel.GetComponentsInChildren<Transform>(true))
            {
                if (bone.name == "ArmR") { guardianArm = bone; restArm = bone.localRotation; }
                if (bone.name == "Chest") { guardianChest = bone; restChest = bone.localRotation; }
            }
            proxies = new GameObject[Ids.Length];
            legacy = new Animation[Ids.Length];
            previous = new Vector3[Ids.Length];
            previousHealth = new float[Ids.Length];
            deathUntil = new float[Ids.Length];
            for (var i = 0; i < proxies.Length; i++)
            {
                var idx = Array.IndexOf(Ids, sim.PlayerAt(i).Hero.Spec.Id);
                if (Ids[idx] == humanId) playerIndex = i;
                proxies[i] = Instantiate(avatars[idx], transform);
                legacy[i] = proxies[i].GetComponentInChildren<Animation>(true);
                legacy[i].Stop();
                foreach (AnimationState clip in legacy[i])
                    clip.wrapMode = clip.name == "idle" || clip.name == "run" ? WrapMode.Loop : WrapMode.Once;
            }
            RenderActors();
        }

        private static void AddObstacle(Obstacle value, List<MapMotion.Circle> circles) =>
            circles.Add(new MapMotion.Circle(new N2(value.pos[0], value.pos[1]), value.radius));

        private Rect AttackButton => new Rect(Screen.width - 128 * Scale, Screen.height - 132 * Scale, 96 * Scale, 96 * Scale);
        private Rect BoltButton => new Rect(Screen.width - 112 * Scale, Screen.height - 230 * Scale, 72 * Scale, 72 * Scale);
        private Rect ChainButton => new Rect(Screen.width - 200 * Scale, Screen.height - 185 * Scale, 72 * Scale, 72 * Scale);
        private Rect FieldButton => new Rect(Screen.width - 208 * Scale, Screen.height - 99 * Scale, 72 * Scale, 72 * Scale);
        private Rect CancelAimButton => new Rect(Screen.width - 126 * Scale, Screen.height - 350 * Scale, 84 * Scale, 64 * Scale);
        private Rect BlessingButton(int route) => new Rect(Screen.width / 2f + (route - blessingRouteCount / 2f) * 62 * Scale,
            105 * Scale, 57 * Scale, 49 * Scale);
        private Rect RecallButton => new Rect((Screen.width - 128 * Scale) / 2f, Screen.height - 65 * Scale,
            128 * Scale, 43 * Scale);
        private float Scale => Mathf.Max(.65f, Screen.height / 720f);

        private void Update()
        {
            if (sim == null) return;
            var dir = new Vector2((Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f),
                (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f));
            var attack = Input.GetKey(KeyCode.Space);
            attackPressed |= Input.GetKeyDown(KeyCode.Space);
            recallPressed |= Input.GetKeyDown(KeyCode.B);
            if (Input.GetKeyDown(KeyCode.Q)) QueueSkill(1, null);
            if (Input.GetKeyDown(KeyCode.E)) QueueSkill(2, null);
            if (Input.GetKeyDown(KeyCode.R)) QueueSkill(3, null);
            var stickSeen = false;
            var aimSeen = false;
            for (var i = 0; i < Input.touchCount; i++)
            {
                var touch = Input.GetTouch(i);
                var screen = new Vector2(touch.position.x, Screen.height - touch.position.y);
                if (touch.fingerId == aimingFinger)
                {
                    aimSeen = true;
                    aimTouch = touch.position;
                    if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled)
                    {
                        if (touch.phase == TouchPhase.Ended && !CancelAimButton.Contains(screen))
                        {
                            var aim = AimVector();
                            if (aim.LengthSquared() > 0f)
                                QueueSkill(aimingSkill, aim);
                            else if (sim.TryTapAim(aimingSkill, out var tap))
                                QueueSkill(aimingSkill, aimingSkill == 2 ? (N2?)null : tap);
                        }
                        aimingFinger = -1;
                    }
                    continue;
                }
                if (sim.RecallEnabled && stick != touch.fingerId && RecallButton.Contains(screen))
                {
                    if (touch.phase == TouchPhase.Began) recallPressed = true;
                    continue;
                }
                if (sim.Guardian.Reward(sim.LocalTeam).Selecting && touch.phase != TouchPhase.Canceled)
                {
                    var picked = false;
                    for (int route = 0; route < blessingRouteCount; route++)
                        if (BlessingButton(route).Contains(screen))
                        {
                            if (touch.phase == TouchPhase.Ended) queuedBlessingRoute = route;
                            picked = true;
                            break;
                        }
                    if (picked) continue;
                }
                if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled) continue;
                if (stick < 0 && touch.phase == TouchPhase.Began && touch.position.x < Screen.width / 2f)
                {
                    touchOrigin = touch.position;
                    stick = touch.fingerId;
                }
                if (stick == touch.fingerId)
                {
                    stickSeen = true;
                    dir = Vector2.ClampMagnitude((touch.position - touchOrigin) / (75 * Scale), 1f);
                }
                else
                {
                    if (AttackButton.Contains(screen))
                    {
                        attack = true;
                        attackPressed |= touch.phase == TouchPhase.Began;
                    }
                    if (aimingFinger >= 0 || touch.phase != TouchPhase.Began || sim.Ended || !sim.PlayerAt(playerIndex).Alive) continue;
                    var slot = BoltButton.Contains(screen) && sim.SkillCooldown(1) <= 0f ? 1 :
                        ChainButton.Contains(screen) && sim.SkillCooldown(2) <= 0f ? 2 :
                        FieldButton.Contains(screen) && sim.SkillCooldown(3) <= 0f ? 3 : 0;
                    if (slot == 0) continue;
                    aimSeen = true;
                    aimingFinger = touch.fingerId;
                    aimingSkill = slot;
                    aimOrigin = aimTouch = touch.position;
                }
            }
            if (!stickSeen) stick = -1;
            if (!aimSeen) aimingFinger = -1;

            const double step = 1.0 / MatchMotion.TickRate;
            timeBank = Math.Min(.25, timeBank + Time.unscaledDeltaTime);
            var oldTick = sim.TickIndex;
            while (timeBank >= step)
            {
                if (queuedBlessingRoute.HasValue)
                {
                    sim.ChooseBlessingRoute(queuedBlessingRoute.Value);
                    queuedBlessingRoute = null;
                }
                sim.Advance(new N2(dir.x, dir.y), attack || attackPressed, requestedSkill == 1, requestedAim.GetValueOrDefault(),
                    requestedSkill == 1 ? 0 : requestedSkill, requestedAim, recallPressed);
                recallPressed = false;
                attackPressed = false;
                requestedSkill = 0;
                requestedAim = null;
                timeBank -= step;
            }

            if (sim.TickIndex != oldTick) RenderActors(oldTick);
            else if (sim.Ended) RenderCreeps();
        }

        private void QueueSkill(int slot, N2? aim)
        {
            if (requestedSkill != 0) return;
            requestedSkill = slot;
            requestedAim = aim;
        }

        private N2 AimVector()
        {
            var delta = aimTouch - aimOrigin;
            if (delta.sqrMagnitude < 64f * Scale * Scale) return N2.Zero;
            var drag = Vector2.ClampMagnitude(delta / (95f * Scale), 1f);
            var right = battleCamera.transform.right;
            var forward = battleCamera.transform.forward;
            var flat = new Vector2(forward.x, forward.z).normalized;
            return new N2(right.x * drag.x + flat.x * drag.y, right.z * drag.x + flat.y * drag.y);
        }

        private Vector2 AimScreen(N2 world)
        {
            var p = battleCamera.WorldToScreenPoint(new Vector3(world.X, .06f, world.Y));
            return new Vector2(p.x, Screen.height - p.y);
        }

        private void DrawAimLine(Vector2 from, Vector2 to)
        {
            var delta = to - from;
            if (delta.sqrMagnitude < .01f) return;
            var matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, from);
            GUI.DrawTexture(new Rect(from.x, from.y - Scale, delta.magnitude, 2 * Scale), Texture2D.whiteTexture);
            GUI.matrix = matrix;
        }

        private void DrawSkillAim()
        {
            if (aimingFinger < 0) return;
            GUI.Box(CancelAimButton, "×");
            var aim = AimVector();
            if (Event.current.type != EventType.Repaint || (aim.LengthSquared() == 0f && sim.SkillNeedsDirection(aimingSkill)) ||
                !sim.TryAimPreview(aimingSkill, aim, out var end, out var radius)) return;
            var old = GUI.color;
            GUI.color = new Color(.35f, .8f, 1f, .9f);
            if (radius <= 0f)
                DrawAimLine(AimScreen(sim.PlayerAt(playerIndex).Hero.Position), AimScreen(end));
            else
            {
                const int segments = 32;
                var previousPoint = AimScreen(end + new N2(radius, 0));
                for (var i = 1; i <= segments; i++)
                {
                    var angle = i * 2f * Mathf.PI / segments;
                    var point = AimScreen(end + radius * new N2(Mathf.Cos(angle), Mathf.Sin(angle)));
                    DrawAimLine(previousPoint, point);
                    previousPoint = point;
                }
            }
            GUI.color = old;
        }

        private void RenderActors(uint since = 0)
        {
            for (int i = 0; i < structureMarkers.Length; i++)
            {
                bool active = lanes.Objectives.BuildingAt(i).Health > 0;
                if (structureMarkers[i].activeSelf != active) structureMarkers[i].SetActive(active);
            }
            RenderCreeps();
            RenderGuardian();

            if (boltOrb != null)
            {
                var visible = sim.BoltCount > 0;
                if (boltOrb.activeSelf != visible) boltOrb.SetActive(visible);
                if (visible)
                {
                    var bolt = sim.BoltAt(0).Position;
                    boltOrb.transform.position = new Vector3(bolt.X, .9f, bolt.Y);
                }
            }

            if (fieldMarker != null)
            {
                var visible = sim.FieldCount > 0;
                if (fieldMarker.activeSelf != visible) fieldMarker.SetActive(visible);
                if (visible)
                {
                    var field = sim.FieldAt(0);
                    var active = field.Active(sim.TickIndex);
                    fieldMarker.transform.position = new Vector3(field.Center.X, .04f, field.Center.Y);
                    fieldMarker.transform.localScale = new Vector3(field.Radius * 2f, active ? .06f : .012f, field.Radius * 2f);
                }
            }

            for (var i = 0; i < proxies.Length; i++)
            {
                var frame = sim.PlayerAt(i);
                var entity = frame.Hero;
                var point = new Vector3(entity.Position.X, .02f, entity.Position.Y);
                var isMoving = (point - previous[i]).sqrMagnitude > .000001f;
                previous[i] = point;
                // Original GLBs face +Z. Unity LookRotation maps +Z onto the simulation heading;
                // Godot's extra pi corrected its -Z convention and must not be copied here.
                var forward = new Vector3(Mathf.Cos(entity.Facing), 0f, Mathf.Sin(entity.Facing));
                proxies[i].transform.SetPositionAndRotation(point, Quaternion.LookRotation(forward));
                var anim = legacy[i];
                var wasAlive = previousHealth[i] > 0;
                var hit = wasAlive && frame.Health < previousHealth[i];
                var now = Time.unscaledTime;
                previousHealth[i] = frame.Health;
                if (!frame.Alive && wasAlive)
                {
                    anim.Play("death");
                    deathUntil[i] = now + anim["death"].length;
                }
                var visible = frame.Alive || now < deathUntil[i];
                if (proxies[i].activeSelf != visible) proxies[i].SetActive(visible);
                if (frame.Alive)
                {
                    if (!wasAlive)
                    {
                        deathUntil[i] = 0;
                        anim.Stop();
                    }
                    var local = entity.Spec.Id == humanId;
                    var cast = local && sim.SkillCue(3) > since ? playerClips[2] :
                        local && sim.SkillCue(2) > since ? playerClips[1] : local && sim.SkillCue(1) > since ? playerClips[0] : null;
                    var casting = local && (anim.IsPlaying(playerClips[0]) || anim.IsPlaying(playerClips[1]) || anim.IsPlaying(playerClips[2]));
                    if (cast != null && anim.GetClip(cast) != null)
                        anim.Play(cast);
                    else if (frame.LastShot > since && !casting && anim.GetClip("attack") != null)
                        anim.Play("attack");
                    else if (hit && !casting && !anim.IsPlaying("attack"))
                        anim.Play("hit");
                    else if (!anim.IsPlaying("attack") && !anim.IsPlaying("hit") && !casting)
                    {
                        var clip = isMoving ? "run" : "idle";
                        if (anim.GetClip(clip) != null && !anim.IsPlaying(clip))
                        {
                            anim[clip].wrapMode = WrapMode.Loop;
                            anim.CrossFade(clip, .1f);
                        }
                    }
                }
                if (entity.Spec.Id != humanId) continue;
                battleCamera.transform.position = point + new Vector3(0, 15, -11);
                battleCamera.transform.LookAt(point + new Vector3(0, 0, 2));
            }
        }

        private void RenderCreeps()
        {
            foreach (var creep in lanes.Creeps)
            {
                var point = new Vector3(creep.Position.X, .02f, creep.Position.Y);
                if (!creepActors.TryGetValue(creep.Id, out var actor))
                {
                    var pool = creepPool[creep.Team];
                    if (pool.Count > 0) actor = pool.Pop();
                    else
                    {
                        var root = Instantiate(creepPrefabs[creep.Team], transform);
                        root.transform.localScale *= CreepArtScale;
                        actor = new CreepActor { Root = root, Animation = root.GetComponentInChildren<Animation>(true), BaseScale = root.transform.localScale };
                        actor.Animation["idle"].wrapMode = WrapMode.Loop;
                        actor.Animation["run"].wrapMode = WrapMode.Loop;
                        actor.Animation["attack"].wrapMode = WrapMode.Once;
                        actor.Animation["death"].wrapMode = WrapMode.Once;
                    }
                    actor.Root.SetActive(true);
                    actor.Animation.Stop();
                    actor.Animation.Play("idle");
                    actor.Position = point;
                    actor.PlayedAttack = 0;
                    actor.RecycleAt = 0f;
                    creepActors.Add(creep.Id, actor);
                    creepTeams.Add(creep.Id, creep.Team);
                }
                bool moving = (actor.Position - point).sqrMagnitude > .000001f;
                actor.Position = point;
                actor.SeenTick = sim.TickIndex;
                var forward = new Vector3(creep.Facing.X, 0f, creep.Facing.Y);
                actor.Root.transform.SetPositionAndRotation(point, Quaternion.LookRotation(forward));
                actor.Root.transform.localScale = actor.BaseScale * (creep.Banner ? 1.28f : 1f);
                if (creep.AttackTick > actor.PlayedAttack)
                {
                    actor.PlayedAttack = creep.AttackTick;
                    actor.Animation.Play("attack");
                }
                else if (!actor.Animation.IsPlaying("attack"))
                {
                    var clip = moving ? "run" : "idle";
                    if (!actor.Animation.IsPlaying(clip)) actor.Animation.CrossFade(clip, .08f);
                }
            }

            expiredCreeps.Clear();
            float now = Time.unscaledTime;
            foreach (var entry in creepActors)
            {
                var actor = entry.Value;
                if (actor.SeenTick == sim.TickIndex) continue;
                if (actor.RecycleAt == 0f)
                {
                    actor.Animation.Play("death");
                    actor.RecycleAt = now + actor.Animation["death"].length;
                }
                else if (now >= actor.RecycleAt) expiredCreeps.Add(entry.Key);
            }
            foreach (int id in expiredCreeps)
            {
                var actor = creepActors[id];
                actor.Root.SetActive(false);
                creepPool[creepTeams[id]].Push(actor);
                creepActors.Remove(id);
                creepTeams.Remove(id);
            }
        }

        private string SkillLabel(int slot) => sim.SkillCooldown(slot) > 0f
            ? Mathf.CeilToInt(sim.SkillCooldown(slot)).ToString() : skillLabels[slot - 1];

        private void RenderGuardian()
        {
            var boss = sim.Guardian;
            var phase = boss.Phase;
            var tick = sim.TickIndex;
            var progress = boss.PhaseEnd > boss.PhaseStart && tick >= boss.PhaseStart
                ? Mathf.Clamp01((tick - boss.PhaseStart) / (float)(boss.PhaseEnd - boss.PhaseStart)) : 0f;
            float swing = phase == GuardianEncounter.Stance.Windup ? progress :
                phase == GuardianEncounter.Stance.Impact ? -1f + progress : 0f;
            var awake = phase == GuardianEncounter.Stance.Ready || phase == GuardianEncounter.Stance.Windup || phase == GuardianEncounter.Stance.Impact;
            float bob = awake ? Mathf.Sin(tick * .1f) * .035f : 0f;
            if (guardianArm != null) guardianArm.localRotation = restArm * Quaternion.Euler(swing * -48f, 0, swing * 11f);
            if (guardianChest != null) guardianChest.localRotation = restChest * Quaternion.Euler(swing * -9f, swing * 7f, 0);
            if (boss.Alive)
            {
                var f = new Vector3(Mathf.Cos(boss.Facing), 0, Mathf.Sin(boss.Facing));
                guardianModel.transform.SetPositionAndRotation(new Vector3(boss.Position.X, guardianFloor + bob, boss.Position.Y), Quaternion.LookRotation(f));
            }
            bool show = boss.Alive || boss.LastWinningTeam < 0;
            if (guardianModel.activeSelf != show) guardianModel.SetActive(show);
        }

        private void DrawGuardian(GUIStyle style)
        {
            var boss = sim.Guardian;
            if (Event.current.type == EventType.Repaint)
            {
                var c = GUI.color;
                if (boss.Alive)
                {
                    var anchor = battleCamera.WorldToScreenPoint(new Vector3(boss.Position.X, 3.9f, boss.Position.Y));
                    if (anchor.z > 0)
                    {
                        var bar = new Rect(anchor.x - 56 * Scale, Screen.height - anchor.y, 112 * Scale, 8 * Scale);
                        GUI.color = Color.black;
                        GUI.DrawTexture(bar, Texture2D.whiteTexture);
                        GUI.color = new Color(.93f, .73f, .32f);
                        bar.width *= boss.Health / boss.MaxHealth;
                        GUI.DrawTexture(bar, Texture2D.whiteTexture);
                    }
                }
                if (boss.Phase == GuardianEncounter.Stance.Windup || boss.Phase == GuardianEncounter.Stance.Impact)
                {
                    var angle = boss.Balance.attack_half_angle_deg * Mathf.Deg2Rad;
                    var reach = boss.Balance.attack_range;
                    var center = AimScreen(boss.Position);
                    const int steps = 30;
                    var previousPoint = center;
                    GUI.color = boss.Phase == GuardianEncounter.Stance.Windup
                        ? new Color(1f, .32f, .15f, .85f) : new Color(1f, .67f, .29f, .8f);
                    for (int i = 0; i <= steps; i++)
                    {
                        float a = boss.Facing - angle + (2f * angle * i / steps);
                        var point = AimScreen(boss.Position + new N2(Mathf.Cos(a), Mathf.Sin(a)) * reach);
                        DrawAimLine(previousPoint, point);
                        previousPoint = point;
                    }
                    DrawAimLine(previousPoint, center);
                }
                GUI.color = c;
            }
            if (!boss.Alive)
            {
                int remaining = Mathf.CeilToInt(Mathf.Max(0f, (float)boss.NextSpawn - sim.TickIndex) / MatchMotion.TickRate);
                var time = $"{remaining / 60:00}:{remaining % 60:00}";
                GUI.Label(new Rect(Screen.width / 2f - 115 * Scale, 55 * Scale, 230 * Scale, 36 * Scale),
                    Label("BATTLE_GUARDIAN_CLOCK").Replace("%s", time), style);
            }
            if (!sim.Ended && boss.Reward(sim.LocalTeam).Selecting)
            {
                for (int i = 0; i < blessingRouteCount; i++)
                    if (GUI.Button(BlessingButton(i), i == 0 ? "←" : i == blessingRouteCount - 1 ? "→" : "↑"))
                        queuedBlessingRoute = i;
            }
        }

        private void OnGUI()
        {
            if (sim == null)
            {
                var width = 168 * Scale;
                var top = (Screen.height - 70 * Scale) * .5f;
                if (GUI.Button(new Rect(Screen.width / 2f - width - 8 * Scale, top, width, 70 * Scale), RosterName(IskraRosterSlot)))
                    BeginMatch(IskraRosterSlot);
                if (GUI.Button(new Rect(Screen.width / 2f + 8 * Scale, top, width, 70 * Scale), RosterName(GranitRosterSlot)))
                    BeginMatch(GranitRosterSlot);
                return;
            }
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(24 * Scale), alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold
            };
            var team = Color.white;
            var seconds = (int)sim.TickIndex / MatchMotion.TickRate;
            GUI.Box(new Rect(Screen.width * .5f - 115 * Scale, 16 * Scale, 230 * Scale, 40 * Scale), GUIContent.none);
            GUI.Label(new Rect(Screen.width * .5f - 115 * Scale, 16 * Scale, 230 * Scale, 40 * Scale),
                $"{sim.Score(0)}   {seconds / 60:00}:{seconds % 60:00}   {sim.Score(1)}", style);
            if (sim.RecallEnabled && !sim.Ended && sim.PlayerAt(playerIndex).Alive)
            {
                var state = sim.RecallStatus(playerIndex);
                var timer = state.End > sim.TickIndex ? state.End : state.Ready;
                var label = Label("BATTLE_RECALL");
                if (timer > sim.TickIndex)
                    label += $"  {(timer - sim.TickIndex) / (float)MatchMotion.TickRate:0.0}";
                GUI.Box(RecallButton, label);
                if (state.End > sim.TickIndex)
                {
                    var r = RecallButton;
                    r.y += r.height - 3 * Scale;
                    r.height = 3 * Scale;
                    r.width *= 1f - (state.End - sim.TickIndex) / (float)state.Duration;
                    GUI.DrawTexture(r, Texture2D.whiteTexture);
                }
            }
            GUI.Box(AttackButton, "ATK");
            GUI.Box(BoltButton, SkillLabel(1));
            GUI.Box(ChainButton, SkillLabel(2));
            GUI.Box(FieldButton, SkillLabel(3));
            DrawSkillAim();
            DrawGuardian(style);
            if (stick >= 0)
                GUI.Box(new Rect(touchOrigin.x - 42 * Scale, Screen.height - touchOrigin.y - 42 * Scale, 84 * Scale, 84 * Scale), GUIContent.none);
            if (boltOrb != null)
            {
                var visible = sim.BoltCount > 0;
                if (boltOrb.activeSelf != visible) boltOrb.SetActive(visible);
                if (visible)
                {
                    var bolt = sim.BoltAt(0).Position;
                    boltOrb.transform.position = new Vector3(bolt.X, .9f, bolt.Y);
                }
            }

            if (fieldMarker != null)
            {
                var visible = sim.FieldCount > 0;
                if (fieldMarker.activeSelf != visible) fieldMarker.SetActive(visible);
                if (visible)
                {
                    var field = sim.FieldAt(0);
                    var active = field.Active(sim.TickIndex);
                    fieldMarker.transform.position = new Vector3(field.Center.X, .04f, field.Center.Y);
                    fieldMarker.transform.localScale = new Vector3(field.Radius * 2f, active ? .06f : .012f, field.Radius * 2f);
                }
            }

            for (var i = 0; i < proxies.Length; i++)
            {
                var frame = sim.PlayerAt(i);
                if (!frame.Alive)
                {
                    if (frame.Hero.Spec.Id == humanId)
                        GUI.Label(new Rect(0, Screen.height * .64f, Screen.width, 40 * Scale),
                            $"↻ {Mathf.CeilToInt((frame.RespawnAt - sim.TickIndex) / (float)MatchMotion.TickRate)}", style);
                    continue;
                }
                var above = battleCamera.WorldToScreenPoint(proxies[i].transform.position + Vector3.up * 2.1f);
                if (above.z <= 0) continue;
                var hp = new Rect(above.x - 28 * Scale, Screen.height - above.y, 56 * Scale, 6 * Scale);
                GUI.color = Color.black;
                GUI.DrawTexture(hp, Texture2D.whiteTexture);
                GUI.color = frame.Hero.Spec.Team == 0 ? Blue : Red;
                hp.width *= frame.Health / frame.Hero.Spec.MaxHealth;
                GUI.DrawTexture(hp, Texture2D.whiteTexture);
                if (frame.Shield > 0)
                {
                    GUI.color = new Color(.75f, .9f, 1f);
                    GUI.DrawTexture(new Rect(hp.x, hp.y - 4 * Scale,
                        56 * Scale * Mathf.Clamp01(frame.Shield / frame.Hero.Spec.MaxHealth), 3 * Scale), Texture2D.whiteTexture);
                }
                GUI.color = team;
            }
            if (sim.Ended)
                GUI.Label(new Rect(0, Screen.height * .3f, Screen.width, 40 * Scale), (sim.WinningTeam == 0 ? "QA: Blue wins" : sim.WinningTeam == 1 ? "QA: Red wins" : "QA: Draw"), style);
        }
    }
}
