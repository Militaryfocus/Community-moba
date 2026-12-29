using System;
using Rubezh.Simulation;
using UnityEngine;
using N2 = System.Numerics.Vector2;

namespace Rubezh.Preview
{
    // Match simulation remains authoritative. This component only adapts source data and draws it.
    public sealed class NeutralObjectiveView : MonoBehaviour
    {
        public TextAsset neutralLayout;
        public GameObject healingCamp, hasteCamp;
        public GameObject purpleCamp,orangeCamp,smallCamp,specialCamp,turtleModel;
        public Material spiritMaterial, spiritRingMaterial;

        [Serializable] private struct Point
        {
#pragma warning disable CS0649
            public float x, y;
#pragma warning restore CS0649
            public N2 Numerics => new N2(x, y);
        }
        [Serializable] private sealed class Site
        {
#pragma warning disable CS0649
            public Point center;
            public Point[] members;
            public bool haste, minor;
            public string reward;
#pragma warning restore CS0649
        }
        [Serializable] private sealed class Layout
        {
#pragma warning disable CS0649
            public NeutralObjectives.RiverData river;
            public NeutralObjectives.CampData camp;
            public Point[] river_sites;
            public Site[] camp_sites;
#pragma warning restore CS0649
        }
        [Serializable] private sealed class Progression
        {
#pragma warning disable CS0649
            public float xp_camp;
#pragma warning restore CS0649
        }
        private GameObject spirit, crystal;
        private GameObject[] members;
        private float[] memberGroundOffset;
        private sealed class Mantle
        {
            private static readonly int Vital=Shader.PropertyToID("_BeastVital");
            private readonly SkinnedMeshRenderer skin;
            private readonly MaterialPropertyBlock paint=new MaterialPropertyBlock();
            private readonly Vector3 rest;
            private readonly Transform root;
            private float previous;
            private uint hitAt;
            private bool hit;
            public Mantle(GameObject actor)
            {
                root=actor.transform;
                rest=root.localScale;
                skin=actor.GetComponentInChildren<SkinnedMeshRenderer>(true);
            }
            public void Pose(float health,float max,NeutralObjectives.CampPhase phase,uint tick,bool reset,int seed)
            {
                if(reset || tick<hitAt)hit=false;
                else if(previous>health){hit=true;hitAt=tick;}
                previous=health;
                float pain=hit?Mathf.Clamp01(1f-(tick-hitAt)/6f):0f;
                float fury=Mathf.Clamp01((.4f-health/Mathf.Max(1f,max))*2.5f);
                float lift=phase==NeutralObjectives.CampPhase.Windup?1f:0f;
                float breath=Mathf.Sin(tick*.115f+seed*3.1f);
                if(SkirmishView.ArtMotion)
                {
                    float expand=breath*(.012f+.016f*fury)+lift*.032f-pain*.048f;
                    root.localScale=new Vector3(rest.x*(1f-expand*.44f),rest.y*(1f+expand),rest.z);
                    root.localRotation*=Quaternion.Euler(-5f*pain,0f,pain*((seed&1)==0?4f:-4f));
                }
                else root.localScale=rest;
                if(skin==null)return;
                paint.SetVector(Vital,new Vector4(pain,lift,fury,.5f+breath*.5f));
                skin.SetPropertyBlock(paint);
            }
            public void Release()
            {
                root.localScale=rest;
                if(skin!=null)skin.SetPropertyBlock(null);
            }
        }
        private Mantle[] mantles;
        private Mantle shell;
        private Animation[] memberAnimations;
        private NeutralObjectives.CampPhase[] memberPhase;
        private bool[] memberWasAlive;
        private float[] memberDeathUntil;
        private Animation turtleAnimation;
        private NeutralObjectives.CampPhase turtlePhase;
        private bool turtleWasAlive;
        private float turtleDeathUntil;
        private N2 turtleLastVisible;
        private bool turtleArtActive;
        private uint turtleSpawn,turtleDue,turtleDeath,turtleTick;
        private int turtleTeam,blueClaims,redClaims;
        internal float TurtleRise {get;private set;}
        internal float TurtleDive {get;private set;}
        internal bool TurtleMoving {get;private set;}
        internal bool TurtleSinking {get;private set;}
        internal int TurtleVictor {get;private set;}
        private uint campWindup;
        private const float FloorHeight = 0.1f;
        // Jade ground is at -.055 m. Animated paws are grounded by the
        // exported rig, independently of the conservative skinning bounds.
        internal const float CreatureFloor=-.041f;
        internal int MemberCount=>members?.Length??0;
        internal GameObject MemberAt(int i)=>members[i];
        internal GameObject Turtle=>turtleArtActive?spirit:null;

        public NeutralObjectives Create(TextAsset progressionJson, int seed, bool enableBotTactics = false)
        {
            var data = JsonUtility.FromJson<Layout>(neutralLayout.text);
            var progression = JsonUtility.FromJson<Progression>(progressionJson.text);
            var sites=Array.ConvertAll(data.camp_sites,s=>string.IsNullOrEmpty(s.reward)?
                new NeutralObjectives.CampSite(s.center.Numerics,Array.ConvertAll(s.members,m=>m.Numerics),s.haste,s.minor):
                NeutralObjectives.CampSite.FromReward(s.center.Numerics,Array.ConvertAll(s.members,m=>m.Numerics),s.reward));
            var positions = Array.ConvertAll(data.river_sites, v => v.Numerics);
            var neutrals = new NeutralObjectives(data.river, positions, data.camp, sites, seed, progression.xp_camp);
            if (enableBotTactics) neutrals.RiverTactics = data.river.bot;
            campWindup = SkillTiming.Ticks(data.camp.windup_sec);
            ResetActors(neutrals);
            return neutrals;
        }

        private void ResetActors(NeutralObjectives neutrals)
        {
            if (members != null)
                foreach (var member in members) Destroy(member);
            members = new GameObject[neutrals.Monsters.Count];
            memberGroundOffset = new float[members.Length];
            memberAnimations=new Animation[members.Length];
            mantles=new Mantle[members.Length];
            memberPhase=new NeutralObjectives.CampPhase[members.Length];
            memberWasAlive=new bool[members.Length];memberDeathUntil=new float[members.Length];
            for (int i = 0; i < members.Length; i++)
            {
                var prefab=PrefabForCamp(neutrals.KindAt(i));
                var member=Instantiate(prefab,transform);
                member.name="Camp "+neutrals.KindAt(i);
                // New low-poly creatures use the authored neutral-body scale.
                if((prefab==healingCamp||prefab==hasteCamp)&&
                    (neutrals.IsMinorCamp(i)||neutrals.KindAt(i)==NeutralObjectives.CampKind.Special))member.transform.localScale*=.78f;
                members[i]=member;memberAnimations[i]=PrepareCreatureAnimation(member);
                if(memberAnimations[i]!=null)mantles[i]=new Mantle(member);
                if(memberAnimations[i]==null)
                    foreach (var skin in member.GetComponentsInChildren<Renderer>(true))
                        memberGroundOffset[i] = Mathf.Max(memberGroundOffset[i], -skin.bounds.min.y);
                member.SetActive(false);
            }
            if(spirit!=null)Destroy(spirit);
            turtleWasAlive=false;turtleDeathUntil=0;turtlePhase=NeutralObjectives.CampPhase.SpawnPending;
            turtleTick=turtleSpawn=turtleDeath=0;
            turtleDue=neutrals.TurtleNextSpawn;
            TurtleVictor=-1;
            turtleTeam=-1;
            TurtleSinking=false;
            turtleArtActive=neutrals.CoordinatedTurtle&&turtleModel!=null;
            if(turtleArtActive)
            {
                spirit=Instantiate(turtleModel,transform);spirit.name="Turtle";
                shell=new Mantle(spirit);turtleAnimation=PrepareCreatureAnimation(spirit);spirit.SetActive(false);return;
            }
            turtleAnimation=null;
            spirit = new GameObject("River Spirit");
            spirit.transform.SetParent(transform, false);
            crystal = MeshObject(spirit.transform, "Spirit prism", sharedSpiritMesh??=SpiritMesh(), spiritMaterial);
            MeshObject(spirit.transform, "Spirit halo", sharedHaloMesh??=HaloMesh(), spiritRingMaterial).transform.localPosition = Vector3.up * .1f;
            spirit.SetActive(false);
        }

        internal GameObject PrefabForCamp(NeutralObjectives.CampKind kind)=>kind switch
        {
            NeutralObjectives.CampKind.Purple=>purpleCamp!=null?purpleCamp:healingCamp,
            NeutralObjectives.CampKind.Orange=>orangeCamp!=null?orangeCamp:hasteCamp,
            NeutralObjectives.CampKind.Small=>smallCamp!=null?smallCamp:healingCamp,
            NeutralObjectives.CampKind.Special=>specialCamp!=null?specialCamp:healingCamp,
            NeutralObjectives.CampKind.LegacyHaste=>hasteCamp,
            _=>healingCamp
        };
        internal static Animation PrepareCreatureAnimation(GameObject actor)
        {
            var a=actor.GetComponentInChildren<Animation>(true);
            if(a!=null)
            {
                a.cullingType=AnimationCullingType.BasedOnRenderers;
                foreach(AnimationState clip in a)clip.wrapMode=clip.name=="idle"||clip.name=="run"?WrapMode.Loop:WrapMode.Once;
                a.Stop();
            }
            foreach(var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>(true))skin.updateWhenOffscreen=false;
            return a;
        }
        internal static void ConfirmCreaturePose(Animation a,NeutralObjectives.CampPhase phase,
            NeutralObjectives.CampPhase previous,float windupSeconds)
        {
            if(a==null)return;
            if(phase==NeutralObjectives.CampPhase.Windup)
            {
                if(previous!=phase||!a.IsPlaying("attack"))
                {
                    if(a.GetClip("attack")!=null)
                    {
                        a["attack"].speed=Mathf.Clamp(a["attack"].length*.50f/Mathf.Max(.08f,windupSeconds),.25f,3.0f);
                        a.Play("attack");
                    }
                }
            }
            else if(phase==NeutralObjectives.CampPhase.Dead)
            {if(previous!=phase&&a.GetClip("death")!=null)a.Play("death");}
            else if(phase==NeutralObjectives.CampPhase.Return || !a.IsPlaying("attack"))
            {
                string clip=phase==NeutralObjectives.CampPhase.Chase||phase==NeutralObjectives.CampPhase.Return?"run":"idle";
                if(a.GetClip(clip)!=null&&!a.IsPlaying(clip))a.CrossFade(clip,.08f);
            }
        }

        private static GameObject MeshObject(Transform root, string title, Mesh mesh, Material material)
        {
            var go = new GameObject(title);
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        private Mesh sharedSpiritMesh,sharedHaloMesh;
        private void OnDestroy()
        {
            if(sharedSpiritMesh!=null)Destroy(sharedSpiritMesh);
            if(sharedHaloMesh!=null)Destroy(sharedHaloMesh);
        }
        internal GameObject CreateProjectedSpirit()
        {
            if(turtleModel!=null)
            {
                var actor=Instantiate(turtleModel,transform);PrepareCreatureAnimation(actor);return actor;
            }
            var root=new GameObject("Network-visible River Spirit");
            root.transform.SetParent(transform,false);
            MeshObject(root.transform,"Spirit prism",sharedSpiritMesh??=SpiritMesh(),spiritMaterial);
            MeshObject(root.transform,"Spirit halo",sharedHaloMesh??=HaloMesh(),spiritRingMaterial).transform.localPosition=Vector3.up*.1f;
            return root;
        }

        private static Mesh SpiritMesh()
        {
            var result = new Mesh { name = "River Spirit crystal" };
            // Cut two crowns around a tapered waist. Duplicate facet
            // vertices for hard normals so it reads as crystal at 540p.
            const int sides=8;
            var verts = new Vector3[sides*12];
            var indices = new int[verts.Length];
            Vector3 Corner(int k,bool high)
            {
                float angle=(k+(high?.34f:0))*Mathf.PI*2/sides;
                float r=high?.27f:k%2==0?.38f:.32f;
                return new Vector3(r*Mathf.Cos(angle),high?.23f:-.06f,r*Mathf.Sin(angle));
            }
            int next=0;
            void Face(Vector3 a,Vector3 b,Vector3 c)
            {
                verts[next++]=a;verts[next++]=b;verts[next++]=c;
            }
            for(int k=0;k<sides;k++)
            {
                var a=Corner(k,false);var b=Corner(k+1,false);
                var c=Corner(k,true);var d=Corner(k+1,true);
                Face(Vector3.down*.58f,a,b);
                Face(a,c,b);Face(c,d,b);
                Face(Vector3.up*.58f,d,c);
            }
            for(int i=0;i<indices.Length;i++)indices[i]=i;
            result.vertices=verts;result.triangles=indices;
            result.RecalculateNormals();
            result.RecalculateBounds();
            return result;
        }

        // A lotus corolla replaces the continuous torus so that it cannot
        // be mistaken for an area attack. A single opaque mesh remains.
        private static Mesh HaloMesh()
        {
            const int count=8;
            var vertices=new Vector3[count*6];
            var indices=new int[count*24];
            int next=0;
            for(int k=0;k<count;k++)
            {
                float a=k*2f*Mathf.PI/count;
                var axis=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                var side=Vector3.Cross(Vector3.up,axis);
                int at=6*k;
                vertices[at]=axis*.15f;
                vertices[at+1]=axis*.39f+side*.135f+Vector3.up*.05f;
                vertices[at+2]=axis*.61f+Vector3.up*(k%2==0?.25f:.14f);
                vertices[at+3]=axis*.39f-side*.135f+Vector3.up*.05f;
                vertices[at+4]=axis*.42f+Vector3.up*.14f;
                vertices[at+5]=axis*.42f-Vector3.up*.055f;
                for(int j=0;j<4;j++)
                {
                    var p=at+j;var q=at+(j+1)%4;
                    indices[next++]=at+4;indices[next++]=q;indices[next++]=p;
                    indices[next++]=at+5;indices[next++]=p;indices[next++]=q;
                }
            }
            var result=new Mesh {name="Spirit lotus",vertices=vertices,triangles=indices};
            result.RecalculateNormals();
            result.RecalculateBounds();
            return result;
        }

        public void Render(OfflineSkirmish match)
        {
            var neutrals = match.Neutrals;
            if (neutrals == null || members == null) return;
            var target = neutrals.Spirit;
            uint tick=match.TickIndex;
            if(turtleTeam!=match.LocalTeam || tick<turtleTick || tick-turtleTick>MatchMotion.TickRate)
            {
                turtleTeam=match.LocalTeam;
                turtleWasAlive=false;
                turtleDeathUntil=0;
                turtleSpawn=turtleDeath=turtleDue=0;
                TurtleVictor=-1;
            }
            turtleTick=tick;
            TurtleSinking=false;
            TurtleMoving=false;
            bool spiritAlive=target!=null&&target.Alive&&
                (!match.UsesTeamVision||match.CanSeePoint(match.LocalTeam,target.Position,target.Radius));
            if(spiritAlive)
            {
                bool reappear=!spirit.activeSelf;
                if(reappear)spirit.SetActive(true);
                if(turtleArtActive)
                {
                    var forward=new Vector3(Mathf.Cos(target.Facing),0,Mathf.Sin(target.Facing));
                    // A real scheduled emergence may breach the water.
                    // Discovering an existing turtle never fakes a spawn.
                    if(!turtleWasAlive || reappear)
                        turtleSpawn=turtleDue>0 && tick>=turtleDue && tick-turtleDue<=4?turtleDue:0;
                    TurtleRise=turtleSpawn==0?1:Mathf.Clamp01((tick-turtleSpawn)/(.76f*MatchMotion.TickRate));
                    TurtleMoving=turtleWasAlive && (target.Position-turtleLastVisible).LengthSquared()>.0001f;
                    float dive=SkirmishView.ArtMotion?1f-Mathf.SmoothStep(0f,1f,TurtleRise):0f;
                    float roll=SkirmishView.ArtMotion && TurtleMoving?Mathf.Sin(tick*.33f):0f;
                    float crest=.107f*Mathf.Sin(Mathf.PI*dive);
                    spirit.transform.SetPositionAndRotation(P(target.Position,
                        CreatureFloor-.417f*dive+crest+.022f*roll),
                        Quaternion.LookRotation(forward)*Quaternion.Euler(-14f*dive,0,5.4f*roll));
                    shell.Pose(target.Health,target.MaxHealth,target.Phase,match.TickIndex,reappear||!turtleWasAlive,17);
                    ConfirmCreaturePose(turtleAnimation,target.Phase,reappear?NeutralObjectives.CampPhase.SpawnPending:turtlePhase,
                        target.ImpactAt>match.TickIndex?(target.ImpactAt-match.TickIndex)/(float)MatchMotion.TickRate:.62f);
                    turtlePhase=target.Phase;turtleWasAlive=true;turtleDeathUntil=0;turtleLastVisible=target.Position;
                }
                else
                {
                    spirit.transform.position=P(target.Position,FloorHeight);
                    spirit.transform.localScale=Vector3.one;
                    crystal.transform.localPosition=Vector3.up*(.85f+Mathf.Sin(match.TickIndex*.12f)*.09f);
                    crystal.transform.localRotation=Quaternion.Euler(0,45f+match.TickIndex*1.9f,0);
                }
            }
            else
            {
                // A death is shown only when the last visible spot remains in
                // team vision and the objective actually died; no hidden pose.
                bool witnessed=turtleArtActive&&(target==null||!target.Alive)&&
                    (!match.UsesTeamVision||match.CanSeePoint(match.LocalTeam,turtleLastVisible,.58f));
                if(witnessed&&turtleWasAlive&&turtleAnimation!=null)
                {
                    shell.Release();
                    turtleAnimation.Play("death");
                    turtleDeathUntil=Time.unscaledTime+turtleAnimation["death"].length;
                    turtleWasAlive=false;
                    turtleDeath=tick;
                    TurtleVictor=blueClaims<neutrals.SpiritKills(0)?0:
                        redClaims<neutrals.SpiritKills(1)?1:-1;
                }
                else if(!witnessed)turtleWasAlive=false;
                bool deathVisible=witnessed&&Time.unscaledTime<turtleDeathUntil;
                if(spirit.activeSelf!=deathVisible)spirit.SetActive(deathVisible);
                if(!deathVisible)turtleDeathUntil=0;
                else if(SkirmishView.ArtMotion)
                {
                    TurtleSinking=true;
                    TurtleDive=Mathf.Clamp01((tick-turtleDeath)/(.72f*MatchMotion.TickRate));
                    spirit.transform.position=P(turtleLastVisible,CreatureFloor-.48f*TurtleDive*TurtleDive);
                }
            }
            turtleDue=neutrals.TurtleNextSpawn;
            blueClaims=neutrals.SpiritKills(0);
            redClaims=neutrals.SpiritKills(1);
            for(int i=0;i<members.Length;i++)
            {
                var state=neutrals.Monsters[i];var actor=members[i];var animation=memberAnimations[i];
                bool inVision=!match.UsesTeamVision||match.CanSeePoint(match.LocalTeam,state.Position,state.Radius);
                if(!state.Alive)
                {
                    if(inVision&&memberWasAlive[i]&&actor.activeSelf&&animation!=null)
                    {mantles[i]?.Release();animation.Play("death");memberDeathUntil[i]=Time.unscaledTime+animation["death"].length;}
                    memberWasAlive[i]=false;
                    bool show=inVision&&Time.unscaledTime<memberDeathUntil[i];
                    if(actor.activeSelf!=show)actor.SetActive(show);
                    if(!show)memberDeathUntil[i]=0;
                    continue;
                }
                if(!inVision)
                {
                    if(actor.activeSelf)actor.SetActive(false);
                    memberWasAlive[i]=false;memberDeathUntil[i]=0;continue;
                }
                bool reappear=!actor.activeSelf;
                if(reappear)actor.SetActive(true);
                bool fresh=reappear||!memberWasAlive[i];
                memberWasAlive[i]=true;memberDeathUntil[i]=0;
                float bob=animation==null&&(state.Phase==NeutralObjectives.CampPhase.Chase||state.Phase==NeutralObjectives.CampPhase.Return)?
                    Mathf.Abs(Mathf.Sin(match.TickIndex*.29f))*.055f:0;
                var forward=new Vector3(Mathf.Cos(state.Facing),0,Mathf.Sin(state.Facing));
                var rotation=Quaternion.LookRotation(forward);
                if(animation==null&&state.Phase==NeutralObjectives.CampPhase.Windup)
                {
                    float windup=1f-Mathf.Clamp01((state.ImpactAt-match.TickIndex)/(float)Mathf.Max(1f,campWindup));
                    rotation*=Quaternion.Euler(-14f*windup,0,0);
                }
                float y=animation==null?FloorHeight+memberGroundOffset[i]+bob:CreatureFloor;
                actor.transform.SetPositionAndRotation(P(state.Position,y),rotation);
                mantles[i]?.Pose(state.Health,state.MaxHealth,state.Phase,match.TickIndex,fresh,i);
                ConfirmCreaturePose(animation,state.Phase,reappear?NeutralObjectives.CampPhase.SpawnPending:memberPhase[i],
                    state.ImpactAt>match.TickIndex?(state.ImpactAt-match.TickIndex)/(float)MatchMotion.TickRate:
                        campWindup/(float)MatchMotion.TickRate);
                memberPhase[i]=state.Phase;
            }
        }

        public void Draw(OfflineSkirmish match, Camera camera, float scale, int playerIndex, Func<string, string> label)
        {
            if (Event.current.type != EventType.Repaint || match.Neutrals == null) return;
            var neutrals = match.Neutrals;
            var color = GUI.color;
            var observer = match.PlayerAt(playerIndex);
            const float noticeRadius = 9f;
            int nearbyCamp = observer.Alive ? neutrals.ClosestActiveCamp(observer.Hero.Position,noticeRadius,match,match.LocalTeam) : -1;
            var spiritTarget = neutrals.Spirit;
            if (spiritTarget != null && spiritTarget.Alive && (!match.UsesTeamVision || match.CanSeePoint(match.LocalTeam, spiritTarget.Position, spiritTarget.Radius)))
            {
                var tint = match.TickIndex < neutrals.SpiritBlinkUntil && (match.TickIndex / 3) % 2 == 0
                    ? Color.white : new Color(.32f, .94f, .91f);
                var p = camera.WorldToScreenPoint(P(spiritTarget.Position, neutrals.CoordinatedTurtle?1.32f:1.82f));
                DrawBar(p, 46 * scale, 5 * scale, spiritTarget.Health / spiritTarget.MaxHealth, tint);
                bool nearby = observer.Alive &&
                    N2.DistanceSquared(observer.Hero.Position, spiritTarget.Position) <= noticeRadius * noticeRadius;
                DrawCaption(p,scale,label(neutrals.CoordinatedTurtle?(nearby?"UNITY_TURTLE_REWARD":"UNITY_TURTLE_NAME"):
                    (nearby?"UNITY_SPIRIT_REWARD":"BATTLE_RIVER_SPIRIT")),tint);
                if(neutrals.CoordinatedTurtle&&spiritTarget.Phase==NeutralObjectives.CampPhase.Windup)
                {
                    GUI.color=WindupInk(spiritTarget.ImpactAt,match.TickIndex);
                    Vector2 prior=Project(camera,spiritTarget.Position+N2.UnitX*neutrals.TurtleAttackRange);
                    for(int step=1;step<=32;step++)
                    {
                        float a=step*Mathf.PI*2f/32;
                        Vector2 point=Project(camera,spiritTarget.Position+new N2(Mathf.Cos(a),Mathf.Sin(a))*neutrals.TurtleAttackRange);
                        DrawLine(prior,point,2*scale);
                        if(step%4==0)
                        {
                            var tooth=Project(camera,spiritTarget.Position+new N2(Mathf.Cos(a),Mathf.Sin(a))*
                                (neutrals.TurtleAttackRange*.90f));
                            DrawLine(point,tooth,3*scale);
                        }
                        prior=point;
                    }
                    GUI.color=color;
                }
            }
            for (var index = 0; index < neutrals.Monsters.Count; index++)
            {
                var m = neutrals.Monsters[index];
                if (!m.Alive || (match.UsesTeamVision && !match.CanSeePoint(match.LocalTeam, m.Position, m.Radius))) continue;
                var anchor = camera.WorldToScreenPoint(P(m.Position, 1.35f));
                var tint=neutrals.KindAt(index) switch
                {NeutralObjectives.CampKind.Purple=>new Color(.72f,.45f,1f),
                    NeutralObjectives.CampKind.Orange=>new Color(1f,.45f,.17f),
                    NeutralObjectives.CampKind.Small=>new Color(.69f,.88f,.37f),
                    NeutralObjectives.CampKind.Special=>new Color(.28f,.91f,.86f),
                    _=>new Color(.95f,.76f,.4f)};
                DrawBar(anchor, 32 * scale, 4 * scale, m.Health / m.MaxHealth, tint);
                if (index == nearbyCamp)
                    DrawCaption(anchor, scale, label(neutrals.KindAt(index) switch
                    {NeutralObjectives.CampKind.Purple=>"UNITY_CAMP_PURPLE",NeutralObjectives.CampKind.Orange=>"UNITY_CAMP_ORANGE",
                        NeutralObjectives.CampKind.Special=>"UNITY_CAMP_SPECIAL",NeutralObjectives.CampKind.Small or NeutralObjectives.CampKind.Minor=>"UNITY_CAMP_MINOR",
                        NeutralObjectives.CampKind.LegacyHaste=>"UNITY_CAMP_HASTE",_=>"UNITY_CAMP_HEAL"}), tint);
                if (m.Phase != NeutralObjectives.CampPhase.Windup) continue;
                GUI.color = WindupInk(m.ImpactAt,match.TickIndex);
                var center = Project(camera, m.Position);
                var previous = center;
                float half = neutrals.CampAttackHalfAngle * Mathf.Deg2Rad;
                const int strokes = 20;
                for (int i = 0; i <= strokes; i++)
                {
                    float a = m.Facing - half + i * (2 * half / strokes);
                    var next = Project(camera, m.Position + neutrals.CampBiteRange * new N2(Mathf.Cos(a), Mathf.Sin(a)));
                    DrawLine(previous, next, 2 * scale);
                    if (i==strokes/2)
                    {
                        // A fork on the true centreline identifies the facing
                        // direction even against the ochre trail.
                        for(int sign=-1;sign<=1;sign+=2)
                        {
                            float side=a+sign*.16f;
                            var stem=Project(camera,m.Position+neutrals.CampBiteRange*.74f*
                                new N2(Mathf.Cos(side),Mathf.Sin(side)));
                            DrawLine(stem,next,2*scale);
                        }
                    }
                    previous = next;
                }
                DrawLine(previous, center, 2 * scale);
            }
            GUI.color = color;
        }

        private static Color WindupInk(uint impact,uint tick)
        {
            // Brighten only the final 0.2 s, keyed to the simulated impact.
            float danger=impact<=tick?1f:1f-Mathf.Clamp01((impact-tick)/(.2f*MatchMotion.TickRate));
            return Color.Lerp(new Color(1f,.33f,.14f,.88f),new Color(1f,.88f,.48f),danger);
        }

        private static void DrawCaption(Vector3 anchor, float scale, string title, Color tint)
        {
            if (anchor.z <= 0) return;
            var safe = BattleHud.SafeArea;
            var y = Screen.height - anchor.y;
            if (!safe.Contains(new Vector2(anchor.x, y))) return;
            float w = Mathf.Min(safe.width, 290 * scale);
            var box = new Rect(Mathf.Clamp(anchor.x - w * .5f, safe.x, safe.xMax - w),
                y - 22 * scale, w, 20 * scale);
            if (box.y < safe.y) return;
            var previous = GUI.color;
            GUI.color = Color.white;
            BattleHud.Text(box, title, Mathf.RoundToInt(14 * scale), tint);
            GUI.color = previous;
        }

        private static void DrawBar(Vector3 anchor, float w, float h, float fraction, Color tint)
        {
            if (anchor.z <= 0) return;
            var box = new Rect(anchor.x - w * .5f, Screen.height - anchor.y, w, h);
            GUI.color = Color.black;
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = tint;
            box.width *= fraction;
            GUI.DrawTexture(box, Texture2D.whiteTexture);
        }
        private static void DrawLine(Vector2 a, Vector2 b, float thickness)
        {
            var delta = b - a;
            if (delta.sqrMagnitude < .01f) return;
            var prior = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - thickness * .5f, delta.magnitude, thickness), Texture2D.whiteTexture);
            GUI.matrix = prior;
        }
        private static Vector2 Project(Camera camera, N2 xy)
        {
            var p = camera.WorldToScreenPoint(P(xy, .13f));
            return new Vector2(p.x, Screen.height - p.y);
        }
        private static Vector3 P(N2 xy, float height) => new Vector3(xy.X, height, xy.Y);
    }
}
