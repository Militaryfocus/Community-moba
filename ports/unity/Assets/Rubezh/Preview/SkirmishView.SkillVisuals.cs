using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;
using N2 = System.Numerics.Vector2;
using Contact = Rubezh.Simulation.OfflineSkirmish.ContactAccent;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private struct SkillFlash
        {
            public OfflineSkirmish.SkillVisualCue Cue;
            public uint Tick;
        }
        private readonly List<SkillFlash> skillFlashes = new List<SkillFlash>(FlashCapacity);
        private readonly List<int> comboSlots = new List<int>(3);
        private uint comboTick;
        private Color[] skillColors;
        private MaterialPropertyBlock skillPaint;
        private uint[] impactTicks, impactStart;
        private uint[] hookWindups;
        private float[] impactAmounts;
        private N2[] contactPoints;
        private float[] contactForce;
        private Contact[] contactAccents;
        private readonly List<GameObject> hookVisualActors=new List<GameObject>(4);
        private Transform[] hookHands;
        private Mesh hookChainMesh,hookTipMesh;
        private Material hookMetal;

        // Shared by every seat and recycled projectile. Author along +Z in metres.
        // Art is selected only after the simulation has projected the owner into
        // team vision. Unknown shots revert to the anonymous sphere on checkout.
        private OfflineSkirmish.KitSpec[] actorArtKits;
        private readonly Dictionary<string,Mesh> shotShapes=new Dictionary<string,Mesh>(8);
        private Mesh anonymousOrb,alliedField,hostileField,seedBud;
        private string ArtClip(int owner,int slot)
        {
            if(actorSkillClips==null || owner<0 || owner>=actorSkillClips.Length)return null;
            var clips=actorSkillClips[owner];
            return clips!=null && slot>0 && slot<=clips.Length?clips[slot-1]:null;
        }

        // Two chamfered sections with a separate point and butt. The same
        // primitive makes blades, pinions, petals and the facets of a jewel.
        private sealed class ShotSculpt
        {
            private readonly List<Vector3> vertices=new List<Vector3>(192);
            private readonly List<int> indices=new List<int>(960);
            public void Blade(Vector3 a,Vector3 b,float width,float depth,
                float crest=.68f,float heel=.25f)
            {
                var axis=(b-a).normalized;
                var side=Vector3.Cross(Mathf.Abs(axis.y)>.95f?Vector3.forward:Vector3.up,axis).normalized;
                var up=Vector3.Cross(axis,side);
                int start=vertices.Count;
                vertices.Add(a);vertices.Add(b);
                const int sides=8;
                for(int j=0;j<sides;j++)
                {
                    float angle=j*(2*Mathf.PI/sides);
                    var rim=side*(width*Mathf.Cos(angle))+up*(depth*Mathf.Sin(angle));
                    vertices.Add(Vector3.Lerp(a,b,.12f)+rim*heel);
                    vertices.Add(Vector3.Lerp(a,b,crest)+rim);
                    int k=start+2+j*2,l=start+2+((j+1)%sides)*2;
                    Triangle(start,l,k);Triangle(k,l,l+1);
                    Triangle(k,l+1,k+1);Triangle(k+1,l+1,start+1);
                }
            }
            private void Triangle(int a,int b,int c)
            {
                indices.Add(a);indices.Add(b);indices.Add(c);
            }
            public Mesh Finish(string title)
            {
                var mesh=new Mesh{name=title};
                mesh.SetVertices(vertices);mesh.SetTriangles(indices,0);
                mesh.RecalculateNormals();mesh.RecalculateBounds();
                vertices.Clear();indices.Clear();
                return mesh;
            }
        }

        private void BuildShotArt()
        {
            if(boltOrb!=null && anonymousOrb==null)
            {
                anonymousOrb=boltOrb.GetComponent<MeshFilter>().sharedMesh;
                var m=new ShotSculpt();
                var f=Vector3.forward;var x=Vector3.right;var y=Vector3.up;
                m.Blade(-f*.82f,f*.22f,.048f,.048f,.9f,.93f);
                m.Blade(-f*.17f,f*.46f,.185f,.077f,.35f);
                for(int j=-1;j<=1;j+=2)m.Blade(f*.13f,-f*.17f+x*(j*.235f),.058f,.044f,.53f);
                shotShapes["spear_throw"]=m.Finish("Falcon lance");
                m.Blade(-f*.85f,f*.46f,.082f,.056f,.74f,.06f);
                m.Blade(-x*.175f,x*.175f,.059f,.066f,.5f);
                shotShapes["sun_dart"]=m.Finish("Solar needle");
                m.Blade(-f*.68f,f*.13f,.043f,.043f,.94f,.95f);
                m.Blade(-f*.15f,f*.42f,.155f,.067f,.28f);
                for(int j=-1;j<=1;j+=2)m.Blade(-f*.32f,-f*.69f+x*(j*.14f),.076f,.04f,.6f);
                shotShapes["piercing_arrow"]=m.Finish("Swift pinion");
                m.Blade(-f*.34f,f*.39f,.154f,.112f,.34f);
                for(int j=-1;j<=1;j+=2)m.Blade(f*.03f,-f*.29f+x*(j*.24f),.087f,.053f,.38f);
                shotShapes["poison_thorn"]=m.Finish("Barbed thorn");
                m.Blade(-f*.54f,f*.23f,.053f,.055f,.91f,.92f);
                m.Blade(f*.17f-x*.37f,f*.17f+x*.37f,.165f,.153f,.88f,.99f);
                shotShapes["hammer"]=m.Finish("Ember hammer");
                m.Blade(-f*.44f,f*.44f,.14f,.155f,.5f);
                m.Blade(-x*.32f,x*.32f,.11f,.144f,.5f);
                m.Blade(-y*.35f,y*.35f,.13f,.105f,.5f);
                shotShapes["star"]=m.Finish("Thread star");
                m.Blade(-f*.255f,f*.255f,.208f,.208f,.52f,.73f);
                for(int j=0;j<3;j++)
                {
                    var q=Quaternion.AngleAxis(j*120f,f);
                    m.Blade(q*x*.27f-f*.10f,q*(x*.21f+y*.19f)+f*.10f,.066f,.05f);
                }
                shotShapes["bolt"]=m.Finish("Stormglass");
                for(int j=0;j<5;j++)
                    m.Blade(-y*.20f,y*.21f+Heading17(1.256637f*j)*.24f,.105f,.085f,.6f);
                seedBud=m.Finish("Armed briar");
            }
            if(fieldMarker==null || hostileField!=null)return;
            alliedField=fieldMarker.GetComponent<MeshFilter>().sharedMesh;
            var layout=SkillFieldRingLayout.Create();
            var points=new Vector3[layout.Vertices.Length];
            for(int i=0;i<points.Length;i++)
            {
                var p=layout.Vertices[i];
                // Twelve teeth point IN. Keep every outer vertex exactly on
                // the simulation boundary, even under the low-quality tier.
                points[i]=new Vector3(p.X,0,p.Y)*(i%8==1?.85f:1f);
            }
            hostileField=new Mesh{name="Inward danger teeth",vertices=points,triangles=layout.Indices};
            hostileField.RecalculateBounds();
        }

        private void DisposeShotArt()
        {
            foreach(var shape in shotShapes.Values)if(shape!=null)Destroy(shape);
            shotShapes.Clear();
            if(hostileField!=null)Destroy(hostileField);
            if(seedBud!=null)Destroy(seedBud);
        }

        private void PoseShot(GameObject obj,N2 position,N2 direction,int visibleOwner)
        {
            var clip=ArtClip(visibleOwner,1);
            var filter=obj.GetComponent<MeshFilter>();
            var tip=Raised(position,.9f);
            if(clip==null || !shotShapes.TryGetValue(clip,out var mesh))
            {
                if(filter.sharedMesh!=anonymousOrb)filter.sharedMesh=anonymousOrb;
                obj.transform.SetPositionAndRotation(tip,Quaternion.identity);
                obj.transform.localScale=boltOrb.transform.localScale;
                return;
            }
            if(filter.sharedMesh!=mesh)filter.sharedMesh=mesh;
            obj.transform.localScale=Vector3.one;
            var facing=direction.LengthSquared()>.00001f?
                Quaternion.LookRotation(Raised(direction,0)):Quaternion.identity;
            float t=sim.TickIndex%360u;
            if(clip=="hammer")facing*=Quaternion.AngleAxis(t*32f,Vector3.right);
            else if(clip=="star" || clip=="bolt")facing*=Quaternion.AngleAxis(t*18f,Vector3.forward);
            obj.transform.SetPositionAndRotation(tip,facing);
        }

        private static Mesh MakeChainMesh(bool singleHook)
        {
            var vertices=new List<Vector3>();var indices=new List<int>();
            int links=singleHook?1:24,segments=singleHook?18:8,sides=singleHook?6:4;
            for(int l=0;l<links;l++)
            {
                int start=vertices.Count;
                for(int s=0;s<=segments;s++)
                {
                    float f=s/(float)segments;
                    float angle=singleHook?Mathf.Lerp(-2.2f,2.1f,f):f*Mathf.PI*2;
                    float across=Mathf.Cos(angle),along=Mathf.Sin(angle);
                    float radius=singleHook?Mathf.Lerp(.060f,.011f,Mathf.SmoothStep(0f,1f,(f-.68f)/.32f)):.02f;
                    for(int t=0;t<sides;t++)
                    {
                        float a=t*Mathf.PI*2/sides;
                        float c=Mathf.Cos(a);
                        var v=new Vector3(across*((singleHook?.18f:.055f)+c*radius),
                            Mathf.Sin(a)*radius,
                            singleHook?along*(.27f+c*radius):(l+.5f)/links+along*(.029f+c*.003f));
                        // Rotate alternating links by 90 degrees. A raw XY swap
                        // mirrors normals and loses the outward faces to culling.
                        if((l&1)!=0)v=new Vector3(-v.y,v.x,v.z);
                        vertices.Add(v);
                        if(s==0)continue;
                        int k=start+s*sides+t,n=start+s*sides+(t+1)%sides;
                        indices.Add(k-sides);indices.Add(n-sides);indices.Add(k);
                        indices.Add(k);indices.Add(n-sides);indices.Add(n);
                    }
                }
                if(singleHook)
                {
                    int end=start+segments*sides;
                    for(int i=1;i<sides-1;i++)
                    {
                        indices.Add(start);indices.Add(start+i+1);indices.Add(start+i);
                        indices.Add(end);indices.Add(end+i);indices.Add(end+i+1);
                    }
                }
            }
            var mesh=new Mesh{name=singleHook?"Gromhard hook head":"Gromhard chain links"};mesh.SetVertices(vertices);mesh.SetTriangles(indices,0);mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }
        private GameObject HookVisualActor(int index)
        {
            if(index<hookVisualActors.Count)return hookVisualActors[index];
            if(hookChainMesh==null)
            {
                hookChainMesh=MakeChainMesh(false);hookTipMesh=MakeChainMesh(true);
                var source=boltOrb.GetComponent<Renderer>();
                hookMetal=new Material(source.sharedMaterial){name="Gromhard chain steel"};
                if(hookMetal.HasProperty("_Color"))hookMetal.SetColor("_Color",new Color(.72f,.68f,.53f));
                if(hookMetal.HasProperty("_BaseColor"))hookMetal.SetColor("_BaseColor",new Color(.72f,.68f,.53f));
                if(hookMetal.HasProperty("_EmissionColor"))hookMetal.SetColor("_EmissionColor",new Color(.12f,.072f,.033f));
                if(hookMetal.HasProperty("_Metallic"))hookMetal.SetFloat("_Metallic",.57f);
                if(hookMetal.HasProperty("_Glossiness"))hookMetal.SetFloat("_Glossiness",.70f);
            }
            var o=new GameObject("Gromhard hook VFX");o.transform.SetParent(transform,false);
            var chain=new GameObject("Chain");chain.transform.SetParent(o.transform,false);chain.AddComponent<MeshFilter>().sharedMesh=hookChainMesh;var chainSkin=chain.AddComponent<MeshRenderer>();
            chainSkin.sharedMaterial=hookMetal;
            chainSkin.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            var hook=new GameObject("Hook");hook.transform.SetParent(o.transform,false);hook.AddComponent<MeshFilter>().sharedMesh=hookTipMesh;var headSkin=hook.AddComponent<MeshRenderer>();
            headSkin.sharedMaterial=hookMetal;
            headSkin.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            hookVisualActors.Add(o);return o;
        }
        private void RenderGromhardHooks()
        {
            int used=0;
            if(boltOrb!=null)
            for(int i=0;i<sim.HookVisualCount;i++)
            {
                if(!sim.TryHookVisual(i,sim.LocalTeam,out int owner,out var tip))continue;
                if(hookHands==null||hookHands.Length!=proxies.Length)hookHands=new Transform[proxies.Length];
                if(hookHands[owner]==null)
                {
                    foreach(var bone in proxies[owner].GetComponentsInChildren<Transform>(true))
                        if(bone.name=="Hand.R"||bone.name=="Hand_R"){hookHands[owner]=bone;break;}
                    if(hookHands[owner]==null)hookHands[owner]=proxies[owner].transform;
                }
                var from=hookHands[owner].position;
                if(hookHands[owner]==proxies[owner].transform)from.y+=.9f;
                var to=new Vector3(tip.X,.9f,tip.Y);var delta=to-from;
                if(delta.sqrMagnitude<.02f)continue;
                var root=HookVisualActor(used++);root.SetActive(true);root.transform.SetPositionAndRotation(from,Quaternion.LookRotation(delta));
                root.transform.GetChild(0).localScale=new Vector3(1f,1f,delta.magnitude);
                root.transform.GetChild(1).localPosition=new Vector3(0,0,delta.magnitude);
            }
            for(int i=used;i<hookVisualActors.Count;i++)hookVisualActors[i].SetActive(false);
        }
        private void DisposeGromhardHooks()
        {if(hookChainMesh!=null)Destroy(hookChainMesh);if(hookTipMesh!=null)Destroy(hookTipMesh);if(hookMetal!=null)Destroy(hookMetal);}


        private void BeginSkillVisuals(string[] colors)
        {
            BuildShotArt();
            skillFlashes.Clear();
            launchFlashes=new SkillFlash[colors.Length*3];
            hasKicked=false;
            hookHands=null;foreach(var o in hookVisualActors)o.SetActive(false);
            comboSlots.Clear();
            comboTick=0;
            skillColors=new Color[colors.Length];
            impactTicks=new uint[colors.Length];
            impactStart=new uint[colors.Length];
            hookWindups=new uint[colors.Length];
            impactAmounts=new float[colors.Length];
            contactPoints=new N2[colors.Length];
            contactForce=new float[colors.Length];
            contactAccents=new Contact[colors.Length];
            creatureWitnesses=sim.Neutrals==null?null:new CreatureWitness[sim.Neutrals.Monsters.Count+1];
            for(int i=0;i<colors.Length;i++)
                skillColors[i]=ColorUtility.TryParseHtmlString(colors[i],out var color) ? color : BattleHud.Cyan;
            skillPaint=new MaterialPropertyBlock();
            sim.EnableSkillVisuals(sim.LocalTeam);
        }

        private Color SkillColor(int owner)
        {
            if(!ReadOnlyView && owner>=0 && owner==playerIndex && epochBattleArt!=null)
                return MasterworkTint(epochBattleArt);
            return owner>=0 && owner<skillColors.Length ? skillColors[owner] : Color.white;
        }

        private float AllyFieldAlpha(int owner,bool hostile)=>
            hostile || owner==playerIndex || fineLevels[3]==2?1f:fineLevels[3]==1?.6f:.3f;

        private void PaintSkill(GameObject obj,int owner,bool hostile,float? fieldOpacity=null)
        {
            var renderer=obj.GetComponent<Renderer>();
            if(renderer==null)return;
            var tint=owner<0 ? (hostile ? Red : Blue) : Color.Lerp(SkillColor(owner),hostile ? Red : Blue,.24f);
            skillPaint.Clear();
            if(fieldOpacity.HasValue)
            {
                // Make hostile telegraphs unmistakable without exposing a
                // concealed caster's identity. No emission on ground rings.
                tint=fineLevels[4]==0?Color.Lerp(tint,hostile?Red:Blue,.45f):WarningDye(hostile);
                tint.a=fieldOpacity.Value*AllyFieldAlpha(owner,hostile);
                if(hostileField==null)BuildShotArt();
                if(hostileField!=null)
                {
                    var filter=obj.GetComponent<MeshFilter>();
                    var mesh=hostile?hostileField:alliedField;
                    if(filter.sharedMesh!=mesh)filter.sharedMesh=mesh;
                }
            }
            skillPaint.SetColor("_Color",tint);
            if(!fieldOpacity.HasValue)
            {
                // Keep shaded facets visible instead of blowing out the metal.
                skillPaint.SetColor("_EmissionColor",tint*.77f);
                skillPaint.SetFloat("_Glossiness",.63f);
                skillPaint.SetFloat("_Metallic",.23f);
            }
            renderer.SetPropertyBlock(skillPaint);
        }

        // Only a real affected area can mark the ground. A self-buff,
        // single-target hit or plain movement never gets a proxy radius.
        private static bool MarksArea(OfflineSkirmish.SkillVisualCue cue) =>
            cue.Radius>0f && (cue.Kind==OfflineSkirmish.SkillVisualKind.Zone ||
                cue.Kind==OfflineSkirmish.SkillVisualKind.Dash || cue.Kind==OfflineSkirmish.SkillVisualKind.Cast);

        private readonly uint[] comboImpacts=new uint[4],comboControls=new uint[4];
        // Slot zero is the river guardian. Keep no hidden position, target
        // or attacker. A missed tick or a view change resets the baseline.
        private struct CreatureWitness
        {
            public float Health;
            public uint Seen,Hit,Windup,Release;
        }
        private CreatureWitness[] creatureWitnesses;
        private void ObserveCreature(NeutralObjectives.Monster monster,int index,uint tick)
        {
            if(index>=creatureWitnesses.Length)return;
            ref var last=ref creatureWitnesses[index];
            if(monster==null || !monster.Alive || battleCamera==null ||
                !InShot(Raised(monster.Position,monster.Radius)) ||
                (sim.UsesTeamVision && !sim.CanSeePoint(sim.LocalTeam,monster.Position,monster.Radius)))
            {
                last=default;
                return;
            }
            if(last.Seen==0 || tick!=last.Seen+1)last=default;
            else
            {
                if(monster.Health<last.Health)last.Hit=tick;
                // Animate the visible end of the windup, including a miss.
                // Neither the target nor a hit position is inferred here.
                if(last.Windup==tick && monster.Phase==NeutralObjectives.CampPhase.Chase)
                    last.Release=tick;
            }
            last.Windup=monster.Phase==NeutralObjectives.CampPhase.Windup?monster.ImpactAt:0u;
            last.Seen=tick;
            last.Health=monster.Health;
        }

        private void ReadSkillVisualTick()
        {
            uint tick=sim.TickIndex;
            RefreshLaunches(tick);
            RefreshRelics(tick);
            if(creatureWitnesses!=null && sim.Neutrals is {} neutrals)
            {
                if(neutrals.CoordinatedTurtle)ObserveCreature(neutrals.Spirit,0,tick);
                for(int i=0;i<neutrals.Monsters.Count;i++)
                    ObserveCreature(neutrals.Monsters[i],i+1,tick);
            }
            for(int i=skillFlashes.Count-1;i>=0;i--)
            {
                var old=skillFlashes[i];
                if(tick-old.Tick>24 || !TeamView.Refresh(sim,sim.LocalTeam,ref old.Cue))
                    skillFlashes.RemoveAt(i);
                else skillFlashes[i]=old;
            }

            if(!sim.PlayerAt(playerIndex).Alive || tick-comboTick>120)comboSlots.Clear();
            // The projected stream is an IReadOnlyList. Index it to avoid
            // boxing its enumerator on every simulation step.
            var confirmed=sim.SkillVisuals;
            for(int index=0;index<confirmed.Count;index++)
            {
                var cue=confirmed[index];
                if(!TeamView.Refresh(sim,sim.LocalTeam,ref cue))continue;
                if(ArtMotion)RememberAction(cue,tick);
                if(cue.Kind==OfflineSkirmish.SkillVisualKind.Cast)RememberLaunch(cue,tick);
                if((cue.Kind is OfflineSkirmish.SkillVisualKind.Impact or OfflineSkirmish.SkillVisualKind.Zone) &&
                    cue.HasOrigin && cue.Owner>=0 && sim.CanSeeHero(sim.LocalTeam,cue.Owner) &&
                    sim.CanSeePoint(sim.LocalTeam,cue.Origin) && sim.CanSeePoint(sim.LocalTeam,cue.Point) &&
                    ArtClip(cue.Owner,cue.Slot) is string landed)
                    RememberSpellMark(Raised(cue.Point,0f),landed,tick,cue.Radius);
                if(cue.Owner==playerIndex&&cue.Slot>=1&&cue.Slot<=3)
                {
                    if(cue.Kind==OfflineSkirmish.SkillVisualKind.Control)comboControls[cue.Slot]=tick;
                    if(cue.Kind==OfflineSkirmish.SkillVisualKind.Impact||cue.Kind==OfflineSkirmish.SkillVisualKind.Link)
                        comboImpacts[cue.Slot]=tick;
                }
                if(cue.Kind==OfflineSkirmish.SkillVisualKind.Cast && cue.Owner==playerIndex)
                {
                    if(comboSlots.Count==3 || comboSlots.Contains(cue.Slot))comboSlots.Clear();
                    comboSlots.Add(cue.Slot); comboTick=tick;
                    if(comboControls[cue.Slot]!=tick)comboControls[cue.Slot]=0;
                    if(comboImpacts[cue.Slot]!=tick)comboImpacts[cue.Slot]=0;
                }
                // Keep the brief hook anticipation separate from the area
                // ledger. It has neither a target nor an aim direction.
                if(cue.Kind==OfflineSkirmish.SkillVisualKind.Cast && cue.HasOrigin &&
                    ArtClip(cue.Owner,cue.Slot)=="ram")hookWindups[cue.Owner]=tick;
                if(cue.Kind==OfflineSkirmish.SkillVisualKind.Cast && !MarksArea(cue) &&
                    ArtClip(cue.Owner,cue.Slot) is not ("tailwind" or "dissolve"))continue;
                if(skillFlashes.Count>=FlashCapacity)skillFlashes.RemoveAt(0);
                skillFlashes.Add(new SkillFlash{Cue=cue,Tick=tick});
            }
            if(ArtMotion)ReadDuets(tick);
            else ForgetPairs();
            for(int i=0;i<impactTicks.Length;i++)
            {
                var p=sim.PlayerAt(i);
                bool witnessed=p.Alive?sim.CanSeeHero(sim.LocalTeam,i):sim.CanSeeCorpse(sim.LocalTeam,i);
                if(!p.Alive || !witnessed)
                {
                    hookWindups[i]=0;
                    strikePoses[i].Clear();
                    if(i<slashTicks.Length)slashTicks[i]=0;
                }
                else if(sim.TryContactFacing(i,out float angle,out bool skill))
                {
                    strikePoses[i].Start(tick,angle,skill);
                    if(i<slashTicks.Length)
                    {
                        slashTicks[i]=tick;slashYaw[i]=angle;slashHeavy[i]=skill;
                    }
                }
                // Clear every tick, including visibility transitions that
                // occur between two rendered frames on a slow phone.
                if(!witnessed)
                {
                    impactTicks[i]=impactStart[i]=0;
                    impactAmounts[i]=contactForce[i]=0f;
                    contactPoints[i]=default;
                    contactAccents[i]=Contact.None;
                    // Rendering can span several ticks. Losing vision between
                    // two frames must break the pose and wound history too.
                    previousHealth[i]=0;
                    heroMotion[i].Clear();
                    wounds[i]=default;
                    deathUntil[i]=0;
                    continue;
                }
                var hit=sim.CombatHitAt(i);
                if(hit.Tick!=tick || hit.Damage<1f)continue;
                contactPoints[i]=p.Hero.Position;
                contactForce[i]=Mathf.Clamp01(5f*hit.Damage/Mathf.Max(1f,sim.MaxHealth(i)));
                var accent=sim.AccentAt(i);
                if(i==playerIndex && (accent&(Contact.Critical|Contact.Shatter))!=0)
                    performanceRigs?[i]?.React(0,HitPause);
                // Keep critical numbers separate from adjacent ordinary hits.
                if(tick-impactTicks[i]>10 || tick-impactStart[i]>20 ||
                    ((accent|contactAccents[i])&Contact.Critical)!=0)
                {impactAmounts[i]=0;impactStart[i]=tick;}
                contactAccents[i]=accent;
                impactTicks[i]=tick;
                impactAmounts[i]+=hit.Damage;
            }
        }

        private static Texture2D skillRingMask;
        private static Texture2D SkillRingMask
        {
            get
            {
                if(skillRingMask!=null)return skillRingMask;
                const int size=256;
                var pixels=new Color32[size*size];
                for(int y=0;y<size;y++)
                for(int x=0;x<size;x++)
                {
                    float d=new Vector2(x+.5f-size*.5f,y+.5f-size*.5f).magnitude;
                    float alpha=Mathf.Clamp01((size*.5f-d)*.6f)*Mathf.Clamp01((d-size*.46f)*.6f);
                    pixels[y*size+x]=new Color32(255,255,255,(byte)Mathf.RoundToInt(alpha*255));
                }
                skillRingMask=new Texture2D(size,size,TextureFormat.RGBA32,false);
                skillRingMask.name="Skill feedback ring";
                skillRingMask.hideFlags=HideFlags.HideAndDontSave;
                skillRingMask.wrapMode=TextureWrapMode.Clamp;
                skillRingMask.SetPixels32(pixels);
                skillRingMask.Apply(false,true);
                return skillRingMask;
            }
        }

        private void SkillRing(N2 center,float radius,Color tint)
        {
            if(radius<=0)return;
            // Fixed world-north camera: project the ground circle to an ellipse.
            // One cached texture draw instead of 16 individual lines per effect.
            var left=AimScreen(center-new N2(radius,0));
            var right=AimScreen(center+new N2(radius,0));
            var top=AimScreen(center+new N2(0,radius));
            var bottom=AimScreen(center-new N2(0,radius));
            var bounds=Rect.MinMaxRect(Mathf.Min(left.x,right.x),Mathf.Min(top.y,bottom.y),
                Mathf.Max(left.x,right.x),Mathf.Max(top.y,bottom.y));
            GUI.color=tint;
            GUI.DrawTexture(bounds,SkillRingMask);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private bool visionDebug;
        // Development-only overlay. Nominal source rings are not an
        // assertion of unobstructed visibility; point markers query the
        // exact resolver. No hidden enemy coordinates or labels are drawn.
        private void DrawVisionDebug()
        {
            if(!visionDebug || !sim.UsesTeamVision || Event.current.type!=EventType.Repaint)return;
            var old=GUI.color;int team=sim.LocalTeam;
            for(int i=0;i<sim.PlayerCount;i++)
            {
                var state=sim.HeroVisibility(team,i);
                if(state!=OfflineSkirmish.VisibilityState.Visible && state!=OfflineSkirmish.VisibilityState.Revealed)continue;
                var frame=sim.PlayerAt(i);if(!frame.Alive)continue;
                var pos=frame.Hero.Position;
                if(frame.Hero.Spec.Team==team)
                    SkillRing(pos,sim.HeroSightRadius,new Color(.2f,.8f,1f,.32f));
                var at=AimScreen(pos);
                GUI.color=Color.white;
                GUI.Label(new Rect(at.x-46*Scale,at.y+10*Scale,92*Scale,22*Scale),state.ToString());
            }
            foreach(var creep in lanes.Creeps)
                if(creep.Team==team&&creep.Health>0f)
                    SkillRing(creep.Position,sim.CreepSightRadius,new Color(.28f,.8f,.4f,.15f));
            for(int i=0;i<lanes.Objectives.BuildingCount;i++)
            {
                var b=lanes.Objectives.BuildingAt(i);
                if(b.Team==team&&b.Health>0f)
                    SkillRing(b.Position,lanes.StructureSightRadius(i),new Color(.4f,.6f,1f,.25f));
            }
            // Small fixed sampling grid makes regions with actual team
            // visibility legible regardless of camera position.
            for(int y=-24;y<=24;y+=4)
            for(int x=-24;x<=24;x+=4)
            {
                var p=new N2(x,y);
                if(!sim.CanSeePoint(team,p))continue;
                var at=AimScreen(p);GUI.color=Color.white;
                BattleHud.Fill(new Rect(at.x-2,at.y-2,4,4),new Color(.2f,1f,.7f,.45f));
            }
            GUI.color=old;
        }
#endif

        private void DrawVortex(N2 center,float radius,uint now,uint start,uint end)
        {
            if(Event.current.type!=EventType.Repaint || now>=end || end<=start)return;
            var saved=GUI.color;
            if(start==0 || now<start)SkillRing(center,radius,new Color(1,.61f,.22f,.9f));
            else
            {
                float phase=(now-start)*6f/(end-start);
                float fade=Mathf.Clamp01((end-now)/6f);
                SkillRing(center,radius*(.94f-.78f*Mathf.Repeat(phase,1f)),new Color(.65f,.4f,1,.78f*fade));
                SkillRing(center,radius*(.94f-.78f*Mathf.Repeat(phase+.5f,1f)),new Color(.33f,.84f,1,.6f*fade));
                SkillRing(center,radius*.14f,new Color(.09f,.04f,.19f,.94f*fade));
            }
            GUI.color=saved;
        }

        private void DrawFieldFeedback(uint now)
        {
            if(sim.FieldVariant==0||sim.Lanes==null)return;
            int team=sim.LocalTeam;
            float phase=(now%MatchMotion.TickRate)/(float)MatchMotion.TickRate;
            float angle=phase*2f*Mathf.PI;
            var orbit=new N2(Mathf.Cos(angle),Mathf.Sin(angle));
            if(sim.FieldVariant is 1 or 2)
            {
                var glow=new Color(.65f,.96f,1f,.88f);
                if(sim.FieldVariant==1)
                    for(int i=0;i<2;i++)
                    {
                        if(!sim.WispVisible(team,i))continue;
                        var center=sim.WispSite(i);
                        SkillRing(center,sim.FieldBalance.wisp_pickup,new Color(.42f,.87f,1f,.55f));
                        SkillRing(center,.42f+.08f*orbit.Y,glow);
                        SkillRing(center+orbit*.74f,.16f,glow);
                    }
                for(int seat=0;seat<sim.PlayerCount;seat++)
                {
                    if(!sim.CanSeeHero(team,seat)||!sim.FieldActive(seat))continue;
                    var center=sim.PlayerAt(seat).Hero.Position;
                    if(sim.FieldVariant==2)
                        SkillRing(center,.55f+.68f*phase,new Color(.72f,.96f,1f,.72f*(1f-phase)));
                    else
                    {
                        SkillRing(center+orbit*.94f,.22f,glow);
                        if(seat==playerIndex)
                            SkillRing(center,sim.FieldBalance.wisp_reach,new Color(.52f,.87f,1f,.29f));
                    }
                }
            }
            else if(sim.FieldVariant==3)
            {
                var board=sim.Lanes.Objectives;
                for(int i=0;i<board.BuildingCount;i++)
                {
                    var tower=board.BuildingAt(i);
                    if(tower.IsCore||tower.Health<=0f||!sim.CanSeePoint(team,tower.Position))continue;
                    SkillRing(tower.Position,sim.Lanes.KitBuildingRadius(i)+.34f,
                        new Color(1f,.79f,.25f,.40f+1.6f*(1f-sim.FieldTowerFactor)));
                }
            }
            else if(sim.FieldVariant==4)
            {
                var units=sim.Lanes.Creeps;
                for(int i=0;i<units.Count;i++)
                {
                    var escort=units[i];
                    if(escort.Kind!=LaneCombat.CreepKind.Escort||escort.Health<=0f||
                        (escort.Team!=team&&!sim.CanSeePoint(team,escort.Position,escort.BodyRadius)))continue;
                    SkillRing(escort.Position,sim.FieldBalance.escort_radius,
                        new Color(.32f,1f,.77f,.35f+.1f*orbit.Y));
                }
            }
        }

        private void DrawSkillFeedback()
        {
            if(skillColors==null || Event.current.type!=EventType.Repaint)return;
            uint now=sim.TickIndex;
            var original=GUI.color;
            DrawFieldFeedback(now);
            GUI.color=original;
            if(!attackRangeOnGround && !ReadOnlyView && sim.PlayerAt(playerIndex).Alive && heroMotion[playerIndex].Valid)
            {
                // Capacity or missing world marker: keep the original HUD fallback.
                var here=proxies[playerIndex].transform.position;
                var center=new N2(here.x,here.z);
                if(attackHeld && aimingFinger<0)
                    SkillRing(center,basicAttackReach,new Color(.84f,1f,.87f,.32f));
                GUI.color=original;
            }
            // The simulation owns visibility, windup and cancellation. The outer
            // ground marker never shrinks. Inner rings follow the six damage pulses.
            for(int k=0;k<sim.KitFieldCount;k++)
            {
                if(!sim.KitFieldVortex(k)||!sim.KitFieldVisible(k,sim.LocalTeam))continue;
                var field=sim.KitFieldAt(k);
                DrawVortex(field.Center,field.Radius,now,field.StartsAt,field.EndsBefore);
            }
            GUI.color=original;
            // Bounded camera-projected bursts; persistent fields and projectiles are 3D.
            int drawn=0;
            for(int i=skillFlashes.Count-1;i>=0 && drawn<12;i--)
            {
                var flash=skillFlashes[i];
                var cue=flash.Cue;
                float age=(now-flash.Tick)/24f;
                if(age>=1f)continue;
                bool visible=cue.Target>=0
                    ? (sim.PlayerAt(cue.Target).Alive ? sim.CanSeeHero(sim.LocalTeam,cue.Target) :
                        sim.CanSeeCorpse(sim.LocalTeam,cue.Target) && sim.CanSeePoint(sim.LocalTeam,cue.Point))
                    : sim.CanSeePoint(sim.LocalTeam,cue.Point);
                if(!visible)continue;
                var tint=SkillColor(cue.Owner);
                var kind=cue.Kind;
                if(kind==OfflineSkirmish.SkillVisualKind.Heal)tint=new Color(.32f,1f,.42f);
                if(kind==OfflineSkirmish.SkillVisualKind.Shield)tint=new Color(.42f,.83f,1f);
                tint.a=(1f-age)*.95f;
                if(jadeRadiance==null && cue.HasOrigin && (kind==OfflineSkirmish.SkillVisualKind.Link || kind==OfflineSkirmish.SkillVisualKind.Dash ||
                    kind==OfflineSkirmish.SkillVisualKind.Heal || kind==OfflineSkirmish.SkillVisualKind.Shield) &&
                    cue.Owner>=0 && sim.CanSeeHero(sim.LocalTeam,cue.Owner) && sim.CanSeePoint(sim.LocalTeam,cue.Origin))
                {
                    GUI.color=tint;
                    DrawAimLine(AimScreen(cue.Origin),AimScreen(cue.Point));
                }
                // Never replay a stale area boundary after a channel is
                // cancelled. Its world-space mesh exists only while visible.
                if(kind!=OfflineSkirmish.SkillVisualKind.Zone || fieldMarker==null)
                {
                    // Field preferences affect only the tint of a known caster.
                    // Ground coverage always follows the simulation, even in fog.
                    if(MarksArea(cue) && cue.Owner>=0 && cue.HasOrigin && sim.CanSeeHero(sim.LocalTeam,cue.Owner))
                    {
                        bool hostile=sim.PlayerAt(cue.Owner).Hero.Spec.Team!=sim.LocalTeam;
                        var fill=fineLevels[4]==0?tint:WarningDye(hostile);
                        fill.a=tint.a*AllyFieldAlpha(cue.Owner,hostile);
                        tint=fill;
                    }
                    if(MarksArea(cue))SkillRing(cue.Point,cue.Radius,tint);
                }
                if(cue.Amount>0f && (kind==OfflineSkirmish.SkillVisualKind.Heal || kind==OfflineSkirmish.SkillVisualKind.Shield))
                {
                    var screen=AimScreen(cue.Point);
                    var rect=new Rect(screen.x-42*Scale,screen.y-(42+age*38)*Scale,84*Scale,24*Scale);
                    BattleHud.Text(rect,(kind==OfflineSkirmish.SkillVisualKind.Heal?"+":"◇")+Mathf.RoundToInt(cue.Amount),
                        Mathf.RoundToInt(19*Scale),tint);
                }
                drawn++;
            }
            for(int i=0;i<impactTicks.Length;i++)
            {
                if(impactTicks[i]==0 || now-impactTicks[i]>24)continue;
                var p=sim.PlayerAt(i);
                if(!(p.Alive ? sim.CanSeeHero(sim.LocalTeam,i) : sim.CanSeeCorpse(sim.LocalTeam,i)))continue;
                var screen=AimScreen(p.Hero.Position);
                float age=Mathf.Clamp01((now-impactTicks[i]+(float)timeBank*MatchMotion.TickRate)/24f);
                bool hostile=p.Hero.Spec.Team!=sim.LocalTeam;
                float side=hostile?1f:-1f;
                var tint=hostile ? new Color(1f,.87f,.54f) : new Color(1f,.58f,.51f);
                tint.a=Mathf.Clamp01((1f-age)*3f);
                bool critical=(contactAccents[i]&Contact.Critical)!=0;
                if(critical)tint=hostile?new Color(1f,.77f,.18f,tint.a):new Color(1f,.35f,.29f,tint.a);
                float amountSize=(critical?21f:18f)+5f*Mathf.Clamp01(1f-age*5f);
                BattleHud.Text(new Rect(screen.x+(side*(28f+age*16f)-41f)*Scale,screen.y-(44f+age*42f)*Scale,82*Scale,27*Scale),
                    "−"+Mathf.RoundToInt(impactAmounts[i])+(critical?"!":""),Mathf.RoundToInt(amountSize*Scale),tint);
            }
            // Pings are intentional team commands at selected map points,
            // not inferred enemy markers. They remain visible in fog.
            foreach(var ping in sim.TacticalSignals(sim.LocalTeam))
            {
                var projected=battleCamera.WorldToScreenPoint(new Vector3(ping.Point.X,.06f,ping.Point.Y));
                var pos=new Vector2(projected.x,Screen.height-projected.y);
                if(projected.z<=0||pos.x<0||pos.y<0||pos.x>Screen.width||pos.y>Screen.height)continue;
                var color=BattleMinimap.SignalColor(ping.Kind);
                float age=(now-ping.Tick)/(float)OfflineSkirmish.TacticalSignalLifetimeTicks;
                color.a=1f-age*.55f;
                SkillRing(ping.Point,.9f+.25f*Mathf.PingPong((now-ping.Tick)/8f,1f),color);
                BattleHud.Text(BattleHud.Centered(pos+new Vector2(0,-24*Scale),26*Scale),
                    BattleMinimap.SignalGlyph(ping.Kind),Mathf.RoundToInt(19*Scale),color);
            }
            GUI.color=original;
            DrawConfirmedCombo(now);
        }

        private void DrawConfirmedCombo(uint now)
        {
            // Show the actual confirmed sequence, never a fake successful hit.
            if(ReadOnlyView||comboSlots.Count<2 || now-comboTick>120 || !sim.PlayerAt(playerIndex).Alive)return;
            var safe=BattleHud.SafeArea;
            float size=33*Scale, gap=7*Scale;
            float x=(academyLeft?safe.xMin+250*Scale:safe.xMax-250*Scale)-(comboSlots.Count*(size+gap))*.5f;
            float y=safe.yMax-365*Scale;
            for(int i=0;i<comboSlots.Count;i++)
            {
                var rect=new Rect(x+i*(size+gap),y,size,size);
                int slot=comboSlots[i];
                DrawSigil(rect,ArenaPresentation.SkillIcon(localKit.id,slot),
                    slot==3?BattleHud.Amber:SkillColor(playerIndex),fallback:localKit.skills[slot-1].kind);
                var strip=new Rect(rect.x,rect.yMax+Scale,rect.width,3f*Scale);
                BattleHud.Fill(strip,comboControls[slot]>0?BattleHud.Amber:comboImpacts[slot]>0?BattleHud.Cyan:Color.gray);
            }
        }
    }
}
