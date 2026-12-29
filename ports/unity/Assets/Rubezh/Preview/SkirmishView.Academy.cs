using System;
using System.Collections.Generic;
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
        private Material academyWood;
        private Mesh academyStand, academyBust;
        private Transform academyPivot;
        private Color32[] academyDyes, academyFlash;
        private bool academyFlashing;
        private Scene academyScene;
        private int academyMove = -1, academyCast = -1, academyAttack = -1;
        private Vector2 academyStick, academyStickNub, academyAimStart;
        private N2? academyCastPending;
        private N2 academyAimVector;
        private bool academyCancelling;
        private bool academyAttackPending, academyLeft, academyHolding;
        private const string LeftHandedKey = "rubezh.controls.left_handed";
        private void SetLeftHanded(bool enabled)
        {
            academyLeft = enabled; LoadEpochControls();
            PlayerPrefs.SetInt(LeftHandedKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
        }
        private double academyTime;
        private float academyRange, academyHitAt = -1f;
        private uint academySeenHit;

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


            BuildAcademyTarget();
            academyOrb = prologue ? MakePrologueSpear() : Instantiate(boltOrb, transform);
            RenderAcademy(false);
            return true;
        }

        // Two shared-material draws: a fixed foot and a spring-mounted wicker bust.
        // All bands, bindings and ornaments are baked into these two meshes once.
        private void BuildAcademyTarget()
        {
            academyScene = gameObject.scene;
            SceneManager.sceneUnloaded += ReleaseAcademyArt;
            academyDummy = new GameObject("Academy dummy");
            academyDummy.transform.SetParent(transform, false);
            var bust = new GameObject("Woven archery target");
            academyPivot = bust.transform;
            academyPivot.SetParent(academyDummy.transform, false);
            academyPivot.localPosition = Vector3.up * .80f;
            // The lane infantry already references the vertex-colour Vanguard material.
            var dye = creepPrefabs[0].GetComponentInChildren<SkinnedMeshRenderer>(true).sharedMaterial;
            var vertices = new List<Vector3>(5400);
            var colors = new List<Color32>(5400);
            var triangles = new List<int>(8100);
            var pivot = Vector3.zero;
            Mesh Bake(GameObject part)
            {
                var mesh = new Mesh { name = part.name };
                mesh.SetVertices(vertices);
                mesh.SetColors(colors);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateNormals();
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                part.AddComponent<MeshRenderer>().sharedMaterial = dye;
                return mesh;
            }

            // Revolve a profile around an arbitrary axis. Closed ends use a
            // triangle fan. Each strip has its own normals for bevel highlights.
            void Turn(Vector3 origin, Vector3 axis, int sides,
                params (float h, float radius, Color32 tint)[] profile)
            {
                axis.Normalize();
                Vector3 u = Mathf.Abs(axis.x) < .9f ? Vector3.right : Vector3.up;
                Vector3 v = Vector3.Cross(axis, u).normalized;
                u = Vector3.Cross(v, axis);
                Vector3 previous = u;
                for (int j = 1; j <= sides; ++j)
                {
                    float angle = 2f * Mathf.PI * j / sides;
                    Vector3 next = Mathf.Cos(angle) * u + Mathf.Sin(angle) * v;
                    for (int k = 1; k < profile.Length; ++k)
                    {
                        var a = profile[k-1];
                        var b = profile[k];
                        Vector3 bottom = origin - pivot + axis * a.h;
                        Vector3 top = origin - pivot + axis * b.h;
                        int start = vertices.Count;
                        vertices.Add(bottom + previous * a.radius);
                        vertices.Add(bottom + next * a.radius);
                        vertices.Add(top + next * b.radius);
                        colors.Add(a.tint); colors.Add(a.tint); colors.Add(b.tint);
                        triangles.Add(start); triangles.Add(start+1); triangles.Add(start+2);
                        if (b.radius > 0)
                        {
                            vertices.Add(top + previous * b.radius);
                            colors.Add(b.tint);
                            triangles.Add(start); triangles.Add(start+2); triangles.Add(start+3);
                        }
                    }
                    previous = next;
                }
            }

            var oak = new Color32(101, 57, 34, 24);
            var bark = new Color32(53, 34, 33, 22);
            var cane = new Color32(203, 140, 62, 18);
            var straw = new Color32(251, 207, 121, 21);
            var rope = new Color32(132, 72, 39, 18);
            var gold = new Color32(246, 170, 61, 147);
            var jade = new Color32(33, 147, 142, 43);
            var ink = new Color32(23, 45, 54, 41);
            var cotton = new Color32(255, 232, 183, 15);
            var red = new Color32(210, 45, 34, 15);
            Vector3 foot = Vector3.zero, up = Vector3.up;
            Turn(foot, up, 20, (0,.485f,bark),(.04f,.525f,oak),(.12f,.525f,oak),
                (.14f,.516f,gold),(.18f,.465f,cane),(.18f,.20f,oak),(.24f,.16f,bark),
                (.31f,.16f,gold),(.32f,.107f,ink),(.94f,.107f,oak),(.95f,0,oak));
            for (int i=0; i<3; ++i)
            {
                float y = .64f + .062f*i;
                Turn(foot,up,12,(y,.11f,rope),(y+.029f,.141f,straw),(y+.061f,.11f,rope));
            }
            academyStand = Bake(academyDummy);
            academyStand.UploadMeshData(true);
            vertices.Clear(); colors.Clear(); triangles.Clear();
            pivot = academyPivot.localPosition;

            // Straw sheaves spread towards the shoulders. Alternating binding
            // rings cinch over the individual stalks and hide their joins.
            Turn(foot,up,18,(.84f,.12f,rope),(.95f,.265f,cane),(1.17f,.31f,rope),
                (1.66f,.377f,cane),(1.87f,.323f,straw),(2.03f,.14f,rope),
                (2.12f,.214f,cane),(2.32f,.249f,straw),(2.45f,.18f,cane),(2.50f,0,straw));
            for (int i=0; i<18; ++i)
            {
                float a = i * Mathf.PI / 9;
                Vector3 spoke = new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                var fiber = i%3==0 ? straw : cane;
                Turn(spoke*.275f + up*.99f, up + spoke*.10f, 5,
                    (-.08f,.021f,rope),(.06f,.054f,fiber),(.66f,.073f,fiber),
                    (.83f,.052f,straw),(.91f,0,cane));
            }
            void Binding(float y, float r, Color32 tint)
            {
                Turn(foot,up,20,(y-.041f,r-.032f,rope),(y,r,tint),(y+.04f,r-.032f,rope));
            }
            Binding(1.07f,.355f,straw); Binding(1.14f,.36f,gold);
            Binding(1.76f,.437f,straw); Binding(2.035f,.206f,jade);
            Binding(2.33f,.277f,red);
            for (int side=-1; side<=1; side+=2)
            {
                Vector3 arm = Vector3.right * side;
                Turn(up*1.7f,arm,10,(.27f,.088f,bark),(.47f,.096f,oak),(.50f,.12f,jade),
                    (.58f,.12f,ink),(.61f,.125f,gold),(.63f,.085f,oak),(.78f,.085f,cane),(.80f,0,oak));
                for (int i=0; i<3; ++i)
                {
                    float x=.64f+.04f*i;
                    Turn(up*1.70f,arm,8,(x,.085f,rope),(x+.02f,.102f,straw),(x+.04f,.085f,rope));
                }
                Turn(arm*.55f+up*1.62f,-up+arm*.14f,7,
                    (0,.022f,gold),(.08f,.041f,ink),(.22f,.072f,jade),(.24f,0,gold));
            }

            // Incline the bullseye towards the fixed academy camera.
            Turn(new Vector3(0,1.51f,-.41f),new Vector3(0,.52f,-.85f),28,
                (-.16f,.25f,bark),(-.035f,.358f,oak),(0,.369f,ink),(.022f,.349f,gold),
                (.025f,.311f,ink),(.026f,.297f,cotton),(.028f,.23f,cotton),(.030f,.22f,red),
                (.031f,.155f,red),(.034f,.144f,cotton),(.035f,.087f,cotton),(.042f,.08f,red),(.064f,0,red));
            academyBust = Bake(bust);
            academyDyes = colors.ToArray();
            academyFlash = new Color32[colors.Count];
            for (int i=0; i<colors.Count; ++i)
                academyFlash[i] = Color32.Lerp(colors[i], new Color32(255,241,179,255), .78f);
        }

        private void PresentAcademyHit()
        {
            float age = Time.unscaledTime - academyHitAt;
            bool flash = age < .11f;
            if (flash != academyFlashing)
            {
                academyFlashing = flash;
                academyBust.colors32 = flash ? academyFlash : academyDyes;
            }
            float t = Mathf.Clamp01(age / .46f);
            float recoil = Mathf.Sin(2.4f * Mathf.PI * t) * (1f-t) * (1f-t);
            academyPivot.localRotation = Quaternion.Euler(17f * recoil, -6f * recoil, 4f * recoil);
        }

        // Exit normally or unload the lesson from outside its own menu.
        private void ReleaseAcademyArt(Scene scene)
        {
            if (scene != academyScene) return;
            SceneManager.sceneUnloaded -= ReleaseAcademyArt;
            if (academyWood != null) Destroy(academyWood);
            if (academyStand != null) Destroy(academyStand);
            if (academyBust != null) Destroy(academyBust);
            academyDyes = academyFlash = null;
        }

        private GameObject MakePrologueSpear()
        {
            academyWood = new Material(boltOrb.GetComponent<MeshRenderer>().sharedMaterial.shader)
                { color = new Color(.36f, .24f, .14f) };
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

        private void ResetAcademyInput()
        {
            academyMove = academyCast = academyAttack = -1;
            academyStick = academyStickNub = Vector2.zero;
            academyAimVector = N2.Zero;
            academyCancelling = false;
            academyCastPending = null;
            academyAttackPending = false;
            academyHolding = false;
        }

        private void UpdateAcademy()
        {
            if (Input.GetKeyDown(KeyCode.Escape)) { ExitAcademy(); return; }
            if (academy.Current == Lesson.Summary) { PresentAcademyHit(); return; }
            var key = new Vector2((Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f),
                (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f));
            var layout = Fight;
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
                if (down && academyCast >= 0 && BattleHud.SafeArea.Contains(point) && layout.CancelAt(point.x,point.y))
                {
                    // A second finger can also tap the cancel target, as in combat.
                    academyCast = -1;
                    academyCastPending = null;
                    aimHeld = false;
                }
                else if (finger == academyCast)
                {
                    // Same safe-area scaling, dead zone and camera axes as a live cast.
                    academyAimVector = AimVector(t.position - academyAimStart,academyAimStart);
                    academyCancelling = layout.CancelAt(point.x,point.y);
                    aimHeld = live;
                    if (ended && !academyCancelling)
                    {
                        var target = academy.Dummy - academy.Position;
                        if (academyAimVector.LengthSquared() > 0) academyCastPending = academyAimVector;
                        else if (target.LengthSquared() <= academyRange*academyRange) academyCastPending = target;
                    }
                }
                else if (finger == academyMove || (down && academyMove < 0 &&
                    layout.Move.Contains(point.x,point.y)))
                {
                    if (down) { academyMove = finger; academyStick = t.position; }
                    moveHeld |= live;
                    if (live)
                    {
                        key = academyStickNub = BattleHud.StickInput(t.position - academyStick);
                    }
                }
                else if (finger == academyAttack || (down && academyAttack < 0 && academy.Current == Lesson.Attack &&
                    BattleHud.Hits(BattleHud.Bounds(layout.Attack), point)))
                {
                    if (down) { academyAttack = finger; academyAttackPending = true; }
                    attackHeld |= live && BattleHud.Hits(BattleHud.Bounds(layout.Attack), point);
                    if (!live) academyAttack = -1;
                }
                else if (down && academyCast < 0 && academy.Current == Lesson.Bolt &&
                    BattleHud.Hits(BattleHud.Bounds(layout.First), point))
                {
                    academyAimStart = t.position;
                    academyAimVector = N2.Zero;
                    academyCancelling = false;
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
            PresentAcademyHit();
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
            ReleaseAcademyArt(academyScene);
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        private string LessonGoal()
        {
            if (academyPrologue && academy.Current == Lesson.Move) return Label("PROLOGUE_WALK");
            if (academy.Current == Lesson.Return) return Label("PROLOGUE_RETURN");
            if (Application.isMobilePlatform && academy.Current == Lesson.Bolt)
                return Label(academyCast<0 ? "UX_NAV_AIM" : academyCancelling ? "UX_NAV_CANCEL" : "UX_NAV_RELEASE");
            if (academyPrologue && !Application.isMobilePlatform)
                return Label(academy.Current == Lesson.Attack ? "PROLOGUE_ATTACK" : "PROLOGUE_SPEAR");
            string key = academy.Current == Lesson.Move ? "UNITY_LEARN_MOVE" :
                academy.Current == Lesson.Attack ? "UNITY_LEARN_ATTACK" :
                academyPrologue ? "UNITY_LEARN_SPEAR" : "UNITY_LEARN_BOLT";
            string keys = Application.isMobilePlatform ? "" : academy.Current == Lesson.Move ? "   [WASD]" :
                academy.Current == Lesson.Attack ? "   [Space]" : "   [Q]";
            return Label(key) + keys;
        }

        private void RetryLesson()
        {
            academy.Repeat();
            ResetAcademyInput();
            academyHitAt = -1f;
            RenderAcademy(false);
        }

        private void LessonSummary(Rect safe, float s)
        {
            float height = academyPrologue ? 204 : 350;
            var frame = new Rect(safe.center.x-366*s, safe.center.y-height*s*.5f, 732*s, height*s);
            Rect R(float x,float y,float w,float h) => new Rect(frame.x+x*s,frame.y+y*s,w*s,h*s);
            BattleHud.Fill(safe,new Color(.01f,.025f,.045f,.74f));
            if (homeArt != null) HomeImage(frame,512,256,512,256);
            else BattleHud.Fill(frame,new Color(.025f,.055f,.08f,.98f));
            PickerText(R(40,23,652,59),Label(academyPrologue ? "PROLOGUE_COMPLETE" : "ACADEMY_SUMMARY"),
                28,s,Sunlight,TextAnchor.MiddleCenter);
            if (!academyPrologue)
            {
                for (int i=0;i<3;i++)
                {
                    bool done = academy.Result((Lesson)i) == AcademySession.Outcome.Completed;
                    string key = i == 0 ? "ACADEMY_MOVE_RESULT" : i == 1 ? "ACADEMY_ATTACK_RESULT" : "ACADEMY_BOLT_RESULT";
                    float y = 85+i*53;
                    BattleHud.Fill(R(38,y,656,49),new Color(.01f,.04f,.07f,.72f));
                    PickerText(R(55,y,333,49),(i+1)+"   "+Label(key),20,s,LobbyCream);
                    PickerText(R(395,y,279,49),Label(done ? "ACADEMY_DONE" : "ACADEMY_SKIPPED"),
                        19,s,done ? SeaGlass : LobbyQuiet,TextAnchor.MiddleRight);
                }
            }
            if (HomeButton(R(38,height-90,321,58),Label("UNITY_LEARN_RESTART"),20,s))
            { RetryLesson(); return; }
            if (HomeButton(R(373,height-90,321,58),Label("ACADEMY_MENU"),20,s,HomeIcon.None,true))
                ExitAcademy();
        }

        private void DrawAcademy()
        {
            float s = Scale;
            var safe = BattleHud.SafeArea;
            if (academy.Current == Lesson.Summary) { LessonSummary(safe,s); return; }

            int count = academyPrologue ? 4 : 3;
            int current = (int)academy.Current;
            float y = academyPrologue ? 85 : 65;
            var frame = new Rect(safe.center.x-450*s,safe.y+10*s,900*s,(y+59)*s);
            Rect R(float x,float top,float w,float h) => new Rect(frame.x+x*s,frame.y+top*s,w*s,h*s);
            BattleHud.Fill(frame,new Color(.013f,.047f,.074f,.92f));
            float segment = 900f/count;
            for (int i=0;i<count;i++)
                BattleHud.Fill(R(i*segment,0,segment-2,4),i<current ? SeaGlass : i==current ? Sunlight : new Color(.15f,.28f,.33f));
            PickerText(R(12,9,142,y-12),Label("UNITY_LEARN_STEP")+"  "+(current+1)+" / "+count,
                20,s,Sunlight,TextAnchor.MiddleCenter);
            if (academyPrologue)
            {
                string quote = academy.Current == Lesson.Move ? "PROLOGUE_TIKHON" :
                    academy.Current == Lesson.Return ? "PROLOGUE_ISKRA" : "PROLOGUE_RATIBOR";
                PickerText(R(162,8,720,32),Label(quote),17,s,SeaGlass);
            }
            PickerText(R(162,academyPrologue?40:8,720,academyPrologue?40:54),LessonGoal(),21,s,LobbyCream);
            float step = 874f/(academyPrologue ? 3 : 4);
            Rect Control(int i) => R(16+i*step,y,step-6,48);
            if (HomeButton(Control(0),Label(academyLeft?"UNITY_LEARN_LEFT":"UNITY_LEARN_RIGHT"),17,s))
            { SetLeftHanded(!academyLeft); ResetAcademyInput(); return; }
            if (HomeButton(Control(1),Label(academyPrologue?"UNITY_LEARN_RESTART":"ACADEMY_REPEAT"),17,s))
            { RetryLesson(); return; }
            if (!academyPrologue && HomeButton(Control(2),Label("ACADEMY_SKIP"),17,s))
            { academy.Skip(); ResetAcademyInput(); RenderAcademy(false); return; }
            if (HomeButton(Control(academyPrologue?2:3),Label(academyPrologue?"PROLOGUE_SKIP":"ACADEMY_EXIT"),17,s))
            { ResetAcademyInput(); ExitAcademy(); return; }

            if (Event.current.type != EventType.Repaint) return;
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
                var cancel = BattleHud.Bounds(Fight.Cancel);
                BattleHud.Dial(cancel, "×", academyCancelling ? Red : BattleHud.Amber, academyCancelling);
                var aim = academyAimVector.LengthSquared()>0 ? academyAimVector : academy.Dummy-academy.Position;
                if (!academyCancelling && aim.LengthSquared()>.000001f &&
                    (academyAimVector.LengthSquared()>0 || aim.LengthSquared()<=academyRange*academyRange))
                {
                    GUI.color = BattleHud.Cyan;
                    DrawAimLine(AimScreen(academy.Position),
                        AimScreen(academy.Position + N2.Normalize(aim) * academyRange));
                }
            }
            GUI.color = previous;
            BattleHud.Stick(academyStick, academyStickNub, academyMove >= 0, academyLeft);
            if (academy.Current == Lesson.Attack)
            {
                var r = BattleHud.Bounds(Fight.Attack);
                BattleHud.Dial(r, "", BattleHud.Cyan, academyHolding);
                BattleHud.Symbol(r, "attack", Color.white);
            }
            else if (academy.Current == Lesson.Bolt)
            {
                var r = BattleHud.Bounds(Fight.First);
                BattleHud.Dial(r, "", BattleHud.Cyan, academyCast >= 0);
                BattleHud.Symbol(r, "projectile", Color.white);
            }
        }
    }
}
