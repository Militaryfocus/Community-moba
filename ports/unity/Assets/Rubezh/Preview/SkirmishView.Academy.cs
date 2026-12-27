using System;
using Rubezh.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;
using N2 = System.Numerics.Vector2;
using Lesson = Rubezh.Simulation.AcademySession.Lesson;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public TextAsset trainingJson, prologueTextsCsv;
        private bool academyPrologue;
        private AcademySession academy;
        private GameObject academyHero, academyDummy, academyOrb;
        private Animation academyAnim;
        private Material academyWood, academyStraw;
        private int academyMove = -1, academyCast = -1, academyAttack = -1;
        private Vector2 academyStick, academyStickNub, academyAimStart, academyAimVector;
        private N2? academyCastPending;
        private bool academyAttackPending, academyLeft, academyHolding;
        private double academyTime;
        private float academyRange, academyHitAt = -1f;
        private uint academySeenHit;
        private readonly Color straw = new Color(.78f, .62f, .32f);

        private bool BeginAcademy(bool prologue = false)
        {
            if (trainingJson == null) return false;
            EndLobbyPreview();
            var slot = Array.FindIndex(heroKits, k => k.id == (prologue ? "ratibor" : "iskra"));
            if (slot < 0) return false;
            var h = heroStats[slot];
            var map = JsonUtility.FromJson<Map>(mapJson.text);
            var ball = heroKits[slot].skills[0].Bolt;
            academyRange = ball.Range;
            academyPrologue = prologue;
            var trainingObstacles = new System.Collections.Generic.List<MapMotion.Circle>();
            foreach (var o in map.stones)
                trainingObstacles.Add(new MapMotion.Circle(new N2(o.pos[0],o.pos[1]),o.radius));
            if (map.obstacles!=null)
                foreach(var o in map.obstacles)trainingObstacles.Add(new MapMotion.Circle(new N2(o.pos[0],o.pos[1]),o.radius));
            academy = new AcademySession(JsonUtility.FromJson<AcademySession.Layout>(trainingJson.text),
                new MatchMotion.HeroSpec(1, 0, 0, h.hp_max, h.move_speed, h.body_radius),
                new OfflineSkirmish.BasicAttack(h.attack_range, h.attack_damage, h.attack_cooldown),
                ball, trainingObstacles,
                new N2(map.half_width, map.half_length), map.move_margin, prologue);
            foreach (var marker in structureMarkers) marker.SetActive(false);
            guardianModel.SetActive(false);
            academyHero = Instantiate(avatars[slot], transform);
            academyHero.transform.localScale *= HeroArtScale;
            academyAnim = academyHero.GetComponentInChildren<Animation>(true);
            HeroChoreography.Attach(academyHero, academyAnim, heroKits[slot].id);


            // Match the authored straw dummy silhouette/dimensions used by Godot DummyView.
            academyDummy = new GameObject("Academy dummy");
            academyDummy.transform.SetParent(transform, false);
            var shader = boltOrb.GetComponent<MeshRenderer>().sharedMaterial.shader;
            academyWood = new Material(shader) { color = new Color(.36f, .24f, .14f) };
            academyStraw = new Material(shader) { color = straw };
            DummyPart(PrimitiveType.Cylinder, new Vector3(0, .09f, 0), new Vector3(1.05f, .09f, 1.05f), academyWood);
            DummyPart(PrimitiveType.Cylinder, new Vector3(0, .6f, 0), new Vector3(.16f, .5f, .16f), academyWood);
            DummyPart(PrimitiveType.Capsule, new Vector3(0, 1.45f, 0), new Vector3(.84f, .6f, .84f), academyStraw);
            DummyPart(PrimitiveType.Sphere, new Vector3(0, 2.25f, 0), Vector3.one * .52f, academyStraw);
            DummyPart(PrimitiveType.Cube, new Vector3(0, 1.7f, 0), new Vector3(1.6f, .12f, .12f), academyWood);
            academyOrb = prologue ? MakePrologueSpear() : Instantiate(boltOrb, transform);
            RenderAcademy(false);
            return true;
        }

        private void DummyPart(PrimitiveType shape, Vector3 at, Vector3 scale, Material material)
        {
            var part = GameObject.CreatePrimitive(shape);
            Destroy(part.GetComponent<Collider>());
            part.transform.SetParent(academyDummy.transform, false);
            part.transform.localPosition = at;
            part.transform.localScale = scale;
            part.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private GameObject MakePrologueSpear()
        {
            var root = new GameObject("Prologue spear effect");
            root.transform.SetParent(transform, false);
            var shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(shaft.GetComponent<Collider>());
            shaft.transform.SetParent(root.transform, false);
            shaft.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            shaft.transform.localScale = new Vector3(.07f, .9f, .07f);
            shaft.GetComponent<MeshRenderer>().sharedMaterial = academyWood;

            var point = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(point.GetComponent<Collider>());
            point.transform.SetParent(root.transform, false);
            point.transform.localPosition = Vector3.forward * 1.05f;
            point.transform.localScale = new Vector3(.15f, .15f, .38f);
            point.GetComponent<MeshRenderer>().sharedMaterial = boltOrb.GetComponent<MeshRenderer>().sharedMaterial;
            return root;
        }

        private Rect AcademyAction(float fromRight, float fromBottom, float diameter)
        {
            var rect = BattleHud.Action(fromRight, fromBottom, diameter);
            var safe = BattleHud.SafeArea;
            if (academyLeft) rect.x = 2 * safe.center.x - rect.xMax;
            return rect;
        }

        private Vector2 AcademyStickCenter()
        {
            var center = BattleHud.StickCenter();
            if (academyLeft) center.x = 2 * BattleHud.SafeArea.center.x - center.x;
            return center;
        }

        private void ResetAcademyInput()
        {
            academyMove = academyCast = academyAttack = -1;
            academyStick = academyStickNub = academyAimVector = Vector2.zero;
            academyCastPending = null;
            academyAttackPending = false;
            academyHolding = false;
        }

        private void UpdateAcademy()
        {
            if (Input.GetKeyDown(KeyCode.Escape)) { ExitAcademy(); return; }
            if (academy.Current == Lesson.Summary) return;
            var key = new Vector2((Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f),
                (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f));
            var safe = BattleHud.SafeArea;
            var moveHeld = false;
            bool attackHeld = false, aimHeld = false;
            if ((Input.GetKeyDown(KeyCode.Q) || (academyPrologue && Input.GetKeyDown(KeyCode.Alpha1))) && academy.Current == Lesson.Bolt)
                academyCastPending = academy.Dummy - academy.Position;
            for (int i = 0; i < Input.touchCount; i++)
            {
                var t = Input.GetTouch(i);
                int finger = t.fingerId;
                var point = new Vector2(t.position.x, Screen.height - t.position.y);
                bool down = t.phase == TouchPhase.Began;
                bool ended = t.phase == TouchPhase.Ended;
                bool live = !ended && t.phase != TouchPhase.Canceled;
                if (finger == academyCast)
                {
                    academyAimVector = (t.position - academyAimStart) / Scale;
                    aimHeld = live;
                    if (ended && academyAimVector.sqrMagnitude >= 100 &&
                        !BattleHud.Hits(AcademyAction(77, 410, 74), point))
                        academyCastPending = new N2(academyAimVector.x, academyAimVector.y);
                }
                else if (finger == academyMove || (down && academyMove < 0 &&
                    point.y > safe.center.y && (point.x > safe.center.x) == academyLeft))
                {
                    if (down) { academyMove = finger; academyStick = t.position; }
                    moveHeld |= live;
                    if (live)
                    {
                        key = Vector2.ClampMagnitude((t.position - academyStick) / (75 * Scale), 1f);
                        academyStickNub = new Vector2(key.x, -key.y) * 75 * Scale;
                    }
                }
                else if (finger == academyAttack || (down && academyAttack < 0 && academy.Current == Lesson.Attack &&
                    BattleHud.Hits(AcademyAction(144, 101, 126), point)))
                {
                    if (down) { academyAttack = finger; academyAttackPending = true; }
                    attackHeld |= live && BattleHud.Hits(AcademyAction(144, 101, 126), point);
                    if (!live) academyAttack = -1;
                }
                else if (down && academyCast < 0 && academy.Current == Lesson.Bolt &&
                    BattleHud.Hits(AcademyAction(278, 87, 81), point))
                {
                    academyAimStart = t.position;
                    academyAimVector = Vector2.zero;
                    academyCast = finger;
                    aimHeld = true;
                }
            }
            if (!moveHeld) { academyMove = -1; academyStickNub = Vector2.zero; }
            if (!aimHeld) academyCast = -1;
            if (!attackHeld) academyAttack = -1;
            academyHolding = attackHeld || Input.GetKey(KeyCode.Space) || (academyPrologue && Input.GetKey(KeyCode.J));
            academyAttackPending |= Input.GetKeyDown(KeyCode.Space) || (academyPrologue && Input.GetKeyDown(KeyCode.J));
            const double step = 1.0 / MatchMotion.TickRate;
            academyTime = Math.Min(.25, academyTime + Time.unscaledDeltaTime);
            var before = academy.Position;
            while (academyTime >= step)
            {
                var lesson = academy.Current;
                bool projectileWasActive = academy.Projectile.HasValue;
                academy.Advance(new N2(key.x, key.y), academyHolding || academyAttackPending, academyCastPending);
                if (!projectileWasActive && academyCastPending.HasValue && (academy.Projectile.HasValue ||
                    (academy.LastHitTick == academy.Tick && academy.LastImpact == AcademySession.Impact.Bolt)))
                    AcademyPlay(academyPrologue ? "spear_throw" : "bolt");
                if (academy.LastHitTick > academySeenHit)
                {
                    academySeenHit = academy.LastHitTick;
                    academyHitAt = Time.unscaledTime;
                    if (academy.LastImpact == AcademySession.Impact.Attack) AcademyPlay("attack");
                }
                academyCastPending = null;
                academyAttackPending = false;
                academyTime -= step;
                if (academy.Current != lesson) ResetAcademyInput();
            }
            RenderAcademy(academy.Position != before);
        }

        private void AcademyPlay(string clip)
        {
            if (academyAnim != null && academyAnim.GetClip(clip) != null) academyAnim.Play(clip);
        }

        private static Vector3 AcademyPoint(N2 at, float y = .02f) => new Vector3(at.X, y, at.Y);

        private void RenderAcademy(bool moving)
        {
            var p = AcademyPoint(academy.Position);
            var delta = p - academyHero.transform.position;
            delta.y = 0f;
            if (moving && delta.sqrMagnitude > .000001f) academyHero.transform.rotation = Quaternion.LookRotation(delta);
            academyHero.transform.position = p;
            if (academyAnim != null && !academyAnim.IsPlaying("bolt") && !academyAnim.IsPlaying("spear_throw") && !academyAnim.IsPlaying("attack"))
            {
                var clip = moving ? "run" : "idle";
                if (academyAnim.GetClip(clip) != null && !academyAnim.IsPlaying(clip))
                {
                    academyAnim[clip].wrapMode = WrapMode.Loop;
                    academyAnim.CrossFade(clip, .1f);
                }
            }
            academyDummy.transform.position = AcademyPoint(academy.Dummy);
            academyStraw.color = Color.Lerp(straw, Color.white, Mathf.Clamp01(1f - (Time.unscaledTime - academyHitAt) / .18f));
            academyOrb.SetActive(academy.Projectile.HasValue);
            if (academy.Projectile is N2 ball)
            {
                academyOrb.transform.position = AcademyPoint(ball, 1.05f);
                if (academyPrologue) academyOrb.transform.rotation = Quaternion.LookRotation(AcademyPoint(academy.ProjectileDirection, 0f));
            }
            var focus = p + Vector3.forward * 1.38f;
            battleCamera.transform.SetPositionAndRotation(focus + new Vector3(0, 14.5f, -13.7f),
                Quaternion.LookRotation(new Vector3(0, -14.5f, 13.7f)));
        }

        private void ExitAcademy()
        {
            Destroy(academyWood);
            Destroy(academyStraw);
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        private void DrawAcademy()
        {
            float s = Scale;
            var safe = BattleHud.SafeArea;
            float w = Mathf.Min(safe.width - 24 * s, 690 * s);
            bool prologue = academyPrologue;
            bool summary = academy.Current == Lesson.Summary;
            float height = prologue ? (summary ? 130 : 193) : (summary ? 230 : 147);
            var frame = new Rect(safe.center.x - w / 2, summary ? safe.center.y - height * s / 2 : safe.y + 12 * s,
                w, height * s);
            var lesson = academy.Current == Lesson.Move ? "ACADEMY_MOVE" :
                academy.Current == Lesson.Attack ? "ACADEMY_ATTACK" : "ACADEMY_BOLT";
            GUI.Box(frame, GUIContent.none);
            var label = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(12, Mathf.RoundToInt(19 * s)),
                alignment = TextAnchor.MiddleCenter, wordWrap = true, padding = new RectOffset(8, 8, 0, 0)
            };
            if (prologue)
            {
                string quote = academy.Current == Lesson.Move ? "PROLOGUE_TIKHON" :
                    academy.Current == Lesson.Return ? "PROLOGUE_ISKRA" :
                    summary ? "PROLOGUE_COMPLETE" : "PROLOGUE_RATIBOR";
                string goal = academy.Current == Lesson.Move ? "PROLOGUE_WALK" :
                    academy.Current == Lesson.Attack ? "PROLOGUE_ATTACK" :
                    academy.Current == Lesson.Return ? "PROLOGUE_RETURN" : "PROLOGUE_SPEAR";
                GUI.Label(new Rect(frame.x, frame.y + 4 * s, w, 58 * s), Label(quote), label);
                if (!summary)
                {
                    string instruction = Label(goal);
                    if (Application.isMobilePlatform) instruction = instruction.Replace(" (J)", "").Replace(" (1)", "")
                        .Replace("（J）", "").Replace("（1）", "");
                    GUI.Label(new Rect(frame.x, frame.y + 62 * s, w, 44 * s), instruction, StoryCopy(17f, true));
                }
            }
            else GUI.Label(new Rect(frame.x, frame.y, w, 59 * s), Label(summary ? "ACADEMY_SUMMARY" : lesson), label);
            if (summary && !prologue)
            {
                string[] titles = { "ACADEMY_MOVE_RESULT", "ACADEMY_ATTACK_RESULT", "ACADEMY_BOLT_RESULT" };
                for (int i = 0; i < titles.Length; i++)
                    GUI.Label(new Rect(frame.x, frame.y + (58 + 34 * i) * s, w, 31 * s),
                        Label(titles[i]) + ": " + Label(academy.Result((Lesson)i) == AcademySession.Outcome.Completed ?
                            "ACADEMY_DONE" : "ACADEMY_SKIPPED"), label);
            }
            if (!summary)
            {
                // Keep the entire translated label on its own row, instead of giving it one quarter of the panel.
                var toggle = new Rect(frame.x + 10 * s, frame.yMax - 80 * s, w - 20 * s, 34 * s);
                var toggleStyle = new GUIStyle(GUI.skin.toggle)
                {
                    wordWrap = true, fontSize = Mathf.Max(11, Mathf.RoundToInt(17 * s)),
                };
                var chosen = GUI.Toggle(toggle, academyLeft, Label("MENU_LEFT_HANDED"), toggleStyle);
                if (chosen != academyLeft) { academyLeft = chosen; ResetAcademyInput(); }
            }
            float buttonW = (w - 20 * s) / (summary || prologue ? 2 : 3);
            var controls = new Rect(frame.x + 10 * s, frame.yMax - 42 * s, buttonW - 4 * s, 34 * s);
            if (GUI.Button(controls, Label(prologue ? "PROLOGUE_REPLAY" : summary ? "ACADEMY_AGAIN" : "ACADEMY_REPEAT")))
            {
                academy.Repeat(); ResetAcademyInput(); academyHitAt = -1f; RenderAcademy(false); return;
            }
            controls.x += buttonW;
            if (!summary)
            {
                if (!prologue)
                {
                    if (GUI.Button(controls, Label("ACADEMY_SKIP")))
                    {
                        academy.Skip(); ResetAcademyInput(); RenderAcademy(false); return;
                    }
                    controls.x += buttonW;
                }
            }
            if (GUI.Button(controls, Label(summary ? "ACADEMY_MENU" : prologue ? "PROLOGUE_SKIP" : "ACADEMY_EXIT"))) { ExitAcademy(); return; }

            if (summary || Event.current.type != EventType.Repaint) return;
            var previous = GUI.color;
            if (academy.Current == Lesson.Move || academy.Current == Lesson.Return)
            {
                GUI.color = BattleHud.Amber;
                var last = AimScreen(academy.Marker + N2.UnitX * academy.MarkerRadius);
                for (int i = 1; i <= 48; i++)
                {
                    float angle = i * (2 * Mathf.PI / 48);
                    var next = AimScreen(academy.Marker + new N2(Mathf.Cos(angle), Mathf.Sin(angle)) * academy.MarkerRadius);
                    DrawAimLine(last, next);
                    last = next;
                }
            }
            else if (academy.Current == Lesson.Bolt && academyCast >= 0)
            {
                var cancel = AcademyAction(77, 410, 74);
                BattleHud.Dial(cancel, "×", BattleHud.Amber, false);
                if (academyAimVector.sqrMagnitude >= 100)
                {
                    GUI.color = BattleHud.Cyan;
                    var aim = Vector2.ClampMagnitude(academyAimVector, 100).normalized;
                    DrawAimLine(AimScreen(academy.Position),
                        AimScreen(academy.Position + new N2(aim.x, aim.y) * academyRange));
                }
            }
            GUI.color = previous;
            BattleHud.Stick(AcademyStickCenter(), academyStickNub, academyMove >= 0);
            if (academy.Current == Lesson.Attack)
            {
                var r = AcademyAction(144, 101, 126);
                BattleHud.Dial(r, "", BattleHud.Cyan, academyHolding);
                BattleHud.Symbol(r, "attack", Color.white);
            }
            else if (academy.Current == Lesson.Bolt)
            {
                var r = AcademyAction(278, 87, 81);
                BattleHud.Dial(r, "", BattleHud.Cyan, academyCast >= 0);
                BattleHud.Symbol(r, "projectile", Color.white);
            }
        }
    }
}
