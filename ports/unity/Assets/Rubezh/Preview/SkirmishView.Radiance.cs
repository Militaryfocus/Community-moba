using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
using N2=System.Numerics.Vector2;
using FlashKind=Rubezh.Simulation.OfflineSkirmish.SkillVisualKind;

namespace Rubezh.Preview
{
    // One dynamic batch, no GameObject per spark. Geometry is rebuilt from the
    // current visible state; pooled projectiles never inherit a previous tail.
    public sealed partial class SkirmishView
    {
        public Material jadeRadiance;
        private Mesh raysMesh;
        private const int MaxQuads=384;
        private readonly List<Vector3> rayVertices=new List<Vector3>(4*MaxQuads);
        private readonly List<Vector3> rayCoords=new List<Vector3>(4*MaxQuads);
        private readonly List<Color32> rayColors=new List<Color32>(4*MaxQuads);
        private readonly List<int> rayIndices=new List<int>(6*MaxQuads);
        private BrushZone[] lightGroves;
        private readonly uint[] slashTicks=new uint[10];
        private readonly float[] slashYaw=new float[10];
        private readonly bool[] slashHeavy=new bool[10];
        private Vector3 rayRight,rayUp,rayEye;
        private int quadLimit;
        private bool roomForLight=>rayVertices.Count<quadLimit*4;

        private static Vector3 Raised(N2 p,float y)=>new Vector3(p.X,y,p.Y);
        private static Vector3 Heading17(float angle)=>new Vector3(Mathf.Cos(angle),0f,Mathf.Sin(angle));
        private bool InShot(Vector3 p)
        {
            var v=battleCamera.WorldToViewportPoint(p);
            return v.z>0f && v.x>-.14f && v.x<1.14f && v.y>-.24f && v.y<1.24f;
        }
        private void LightQuad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color32 start,Color32 end,
            int shape=0,float u=-1f,float v=1f)
        {
            if(!roomForLight)return;
            int k=rayVertices.Count;
            rayVertices.Add(a);rayVertices.Add(b);rayVertices.Add(c);rayVertices.Add(d);
            rayCoords.Add(new Vector3(u,-1,shape));rayCoords.Add(new Vector3(u,1,shape));
            rayCoords.Add(new Vector3(v,1,shape));rayCoords.Add(new Vector3(v,-1,shape));
            rayColors.Add(start);rayColors.Add(start);rayColors.Add(end);rayColors.Add(end);
            rayIndices.Add(k);rayIndices.Add(k+1);rayIndices.Add(k+2);
            rayIndices.Add(k);rayIndices.Add(k+2);rayIndices.Add(k+3);
        }
        private void Spark(Vector3 p,Color color,float radius,float height=1f)
        {
            var x=rayRight*radius;var y=rayUp*(radius*height);
            LightQuad(p-x-y,p-x+y,p+x+y,p+x-y,color,color);
        }
        private void Filament(Vector3 from,Vector3 to,Color color,float r,float end)
        {
            var side=Vector3.Cross(to-from,rayEye);
            if(side.sqrMagnitude<.000001f)return;
            side.Normalize();
            LightQuad(from-side*r,from+side*r,to+side*end,to-side*end,color,color,1,0f,1f);
        }
        private void Comet(Vector3 center,Vector3 direction,Color color,float span)
        {
            if(!InShot(center))return;
            color.a=.68f;
            Filament(center-direction*span,center+direction*.10f,color,.016f,.21f);
            Spark(center,color,.44f);
            if(!RichLight)return;
            var flank=Vector3.Cross(direction,rayEye).normalized;
            color.a=.52f;
            for(int j=-1;j<=1;j+=2)
            {
                var off=flank*(.14f*j);
                Filament(center-direction*(span*.84f)+off,center+off*.4f,color,.012f,.056f);
                Spark(center+off-direction*(span*(.61f+.17f*j)),color,.079f);
            }
        }

        // Strike orientation comes from a witnessed contact or a received
        // attack time. It does not contain a target ID or a hidden endpoint.
        private void Sweep(Vector3 center,float angle,float t,bool heavy,Color shade,int parity)
        {
            if(t<0 || t>=1 || !InShot(center))return;
            int steps=RichLight?10:5;
            float sign=parity%2==0?1f:-1f;
            float phase=t*(2-t);
            float reach=(heavy?1.37f:1.04f)*(.76f+.24f*phase);
            Vector3 a=default,b=default;
            Color previous=default;
            for(int j=0;j<=steps && roomForLight;j++)
            {
                float f=(float)j/steps;
                float w=phase*1.52f+f*.95f-1.42f;
                var forward=Heading17(angle+sign*w*(heavy?1.86f:1.52f));
                var axis=forward*.83f+Vector3.up*(heavy?.57f:.37f);
                var p=center+forward*reach+Vector3.up*(1.02f-.38f*w);
                var breadth=axis*((.025f+.23f*f)*(.76f+.24f*(1-t)));
                var color=Color.Lerp(shade,Color.white,f*f*.65f);
                color.a=(1-t)*(.11f+.76f*f);
                if(j>0)LightQuad(a,b,p+breadth,p-breadth,previous,color,1,(j-1f)/steps,f);
                a=p-breadth;b=p+breadth;previous=color;
                if(j==steps)Spark(p,color,.13f+.09f*(1-t));
            }
        }

        private void Scatter(Vector3 center,Color shade,float t,bool ascending,int seed)
        {
            if(t<0f||t>=1f||!InShot(center))return;
            float fade=(1f-t)*(1f-t);
            shade.a=.73f*fade;
            Spark(center,shade,.24f+.52f*fade);
            int count=RichLight?9:4;
            for(int k=0;k<count && roomForLight;k++)
            {
                float phase=seed*.61f+k*2.39996f;
                float strength=.63f+.14f*(k%4);
                var radial=Heading17(phase);
                var speed=radial*strength+Vector3.up*(1.3f+.47f*(k%3));
                Vector3 p;
                if(ascending)
                {
                    p=center+radial*(strength*(.68f-.43f*t))+Vector3.up*(strength*1.66f*t);
                    speed=Vector3.up;
                }
                else
                {
                    p=center+speed*t-Vector3.up*(2.14f*t*t);
                    speed-=Vector3.up*(4.28f*t);
                }
                if(p.y<.03f)continue;
                var c=Color.Lerp(shade,Color.white,.16f*(k%4));c.a=fade;
                Filament(p-speed*.13f,p,c,.012f,.062f*strength);
                if(RichLight)Spark(p,c,.072f);
            }
        }

        private void ArcLink(Vector3 a,Vector3 b,Color tint,float t,bool dash)
        {
            var line=b-a;
            if(t<0f||t>=1f||line.sqrMagnitude<.015f)return;
            var side=Vector3.Cross(line,rayEye).normalized;
            int n=RichLight?9:5;
            var last=a;
            for(int k=1;k<=n;k++)
            {
                float f=(float)k/n;
                float jitter=dash?.08f:Mathf.Sin(k*73.65f+Mathf.Floor(t*6f))*.23f;
                var p=a+line*f+(side*jitter+Vector3.up*(dash?.11f:.32f))*(4*f*(1f-f));
                tint.a=(1-t)*.87f;
                Filament(last,p,tint,dash?.16f:.067f,dash?.15f:.072f);
                if(!dash && RichLight && k%2==0)Spark(p,tint,.085f);
                last=p;
            }
        }

        // A cut gemstone in the same dynamic batch as the older motes.
        private void Shard(Vector3 point,Vector3 tip,float width,Color tint)
        {
            var flank=Vector3.Cross(tip,rayEye);
            if(flank.sqrMagnitude<.000001f)return;
            flank=flank.normalized*width;
            LightQuad(point-tip-flank,point-tip+flank,point+tip+flank,point+tip-flank,tint,tint,4);
        }

        // A projectile body remains visible even if the optional trail budget
        // has been spent. Identity cannot be reconstructed from anonymous shots.
        private void ShotTrail(Vector3 at,Vector3 dir,Color tint,float span,string clip,float time)
        {
            if(!InShot(at))return;
            if(clip==null || span<.3f || !RichLight)
            {
                Comet(at,dir,tint,span);
                return;
            }
            var side=Vector3.Cross(dir,rayEye).normalized;
            var back=at-dir*span;
            tint.a=.74f;
            switch(clip)
            {
                case "bolt":
                    var arc=side*Mathf.Sin(time*12f)*.3f+Vector3.up*Mathf.Cos(time*12f)*.26f;
                    Filament(back,at,tint,.015f,.22f);
                    Shard(at+arc,dir*.14f,.069f,Color.white);
                    Spark(at-arc,tint,.14f);
                    break;
                case "spear_throw":
                case "piercing_arrow":
                    // Split white pinions for the archer, one broad lance wake.
                    Filament(back,at,tint,.012f,clip=="spear_throw"?.15f:.066f);
                    for(int i=-1;i<=1;i+=2)
                    {
                        var wing=side*i;
                        if(clip=="piercing_arrow")
                            Filament(back+wing*.16f,at-dir*.32f+wing*.05f,tint,.013f,.058f);
                        else Shard(at-dir*.04f+wing*.14f,dir*.16f,.053f,Color.white);
                    }
                    break;
                case "sun_dart":
                    Filament(back,at,Color.white,.013f,.086f);
                    Spark(at,tint,.28f);
                    break;
                case "hammer":
                    for(int i=0;i<3;i++)
                    {
                        var c=new Color(1f,.42f+.18f*i,.08f,.77f);
                        float f=Mathf.Repeat(i*.33f+time*3f,1f);
                        Shard(at-dir*(span*f)+side*((i-1)*f*.28f),dir*(.2f-.12f*f),.052f,c);
                    }
                    break;
                case "poison_thorn":
                    Filament(back,at,tint,.013f,.145f);
                    Shard(back+Vector3.down*.14f,dir*.098f,.064f,tint);
                    break;
                case "star":
                    Filament(back,at,tint,.016f,.085f);
                    Shard(at,rayRight*.37f,.051f,Color.white);
                    Shard(at,rayUp*.37f,.051f,Color.white);
                    break;
            }
        }

        // Fan-shaped trails use only witnessed positions. Never infer a
        // destination from a hidden target or extend through the true endpoint.
        private void DashSignature(Vector3 origin,Vector3 end,Color tint,float t,string clip)
        {
            if(t>=1f)return;
            var delta=end-origin;
            if(delta.sqrMagnitude<.001f)return;
            var side=Vector3.Cross(delta,Vector3.up).normalized;
            tint.a=.84f*(1f-t);
            if(clip=="wolf_leap")
            {
                var prev=origin;
                for(int j=1;j<=6;j++)
                {
                    float f=j/6f;
                    var point=origin+delta*f+Vector3.up*(3.45f*f*(1f-f));
                    Filament(prev,point,tint,.065f,.115f);
                    prev=point;
                }
                Scatter(end-Vector3.up*.48f,tint,t,false,3);
            }
            else if(clip is "rush" or "cross_cut")
            {
                float hand=clip=="rush"?1f:-1f;
                Filament(origin,end,tint,.028f,.19f);
                var edge=(side*hand+Vector3.up*.68f)*(.73f+.44f*t);
                Shard(end,edge,.13f,tint);
            }
            else if(clip=="shield_dash")
            {
                var wall=end+Vector3.up*.32f;
                for(int s=-1;s<=1;s+=2)
                {
                    var offset=side*(s*.48f);
                    Filament(origin+offset*.55f,wall+offset,tint,.013f,.13f);
                    Shard(wall+offset*.82f,Vector3.up*.61f,.1f,tint);
                }
            }
            else if(clip=="shadow_throw")
            {
                Shard(Vector3.Lerp(origin,end,.64f),delta*.35f,.31f*(1f-t),tint);
                Shard(end,side*.54f,.076f,tint);
            }
            else if(clip is "roll" or "sidestep")
            {
                var level=clip=="roll"?Vector3.down*.53f:Vector3.zero;
                for(int s=-1;s<=1;s+=2)
                {
                    var bend=origin+delta*.47f+side*(s*.38f)+level;
                    Filament(origin+level,bend,tint,.016f,.09f);
                    Filament(bend,end+level,tint,.09f,.016f);
                }
            }
            else ArcLink(origin,end,tint,t,true);
        }

        private void WitnessedSignature(OfflineSkirmish.SkillVisualCue cue,Vector3 point,
            Color tint,string clip,float t)
        {
            if(clip==null || t>=1f)return;
            var a=rayRight;var up=rayUp;
            tint.a=.9f*(1f-t);
            switch(cue.Kind)
            {
                case FlashKind.Cast:
                    if(clip=="dissolve" || clip=="tailwind")
                    {
                        for(int s=-1;s<=1;s+=2)
                        {
                            var edge=a*s*(clip=="dissolve"?.64f*(1-t):.36f+.38f*t);
                            Shard(point+edge+up*t,up*.55f+edge*.35f,.085f,tint);
                        }
                    }
                    else if(clip is "warcry" or "pack_howl")
                    {
                        bool wings=clip=="warcry";
                        for(int s=-1;s<=1;s+=2)
                        {
                            var root=point+up*.67f;
                            var flank=a*s*(.42f+.92f*t);
                            Filament(root,root+flank+up*.48f,tint,.24f,.024f);
                            Filament(root+up*.23f,root+flank*.76f+up*(wings?.86f:.51f),tint,.14f,.019f);
                        }
                    }
                    break;
                case FlashKind.Link:
                    if(clip=="bite")
                    {
                        for(int s=-1;s<=1;s+=2)
                        {
                            var edge=a*(s*.24f);
                            Shard(point+edge+up*(.44f*(1f-t)),up*.35f+edge*.34f,.09f,tint);
                            Shard(point+edge-up*(.44f*(1f-t)),up*.26f-edge*.34f,.076f,tint);
                        }
                    }
                    else if(clip=="mist_strike" || clip=="last_edge")
                    {
                        var center=clip=="mist_strike"?point-Vector3.up*.48f:point;
                        for(int s=-1;s<=1;s+=2)
                            Shard(center+a*(s*.6f*(1-t)),up*.61f-a*(s*.44f),.117f,tint);
                    }
                    else if(clip=="gentle_word")
                    {
                        Shard(point+up*.22f,up*(1.17f-.53f*t),.17f,tint);
                        Shard(point,a*.53f,.065f,tint);
                    }
                    break;
                case FlashKind.Shield:
                    bool forge=clip=="forge_heat";
                    if(forge)tint=new Color(1f,.46f,.11f,tint.a);
                    for(int i=0;i<3;i++)
                    {
                        var bearing=Heading17(2.0944f*i+.67f);
                        var plate=point+Vector3.up*.78f+bearing*(.74f-.27f*t);
                        Shard(plate,Vector3.up*(forge?.42f:.61f),.25f,tint);
                    }
                    break;
                case FlashKind.Heal:
                    // The caster may heal several recipients on the same tick.
                    // Emit one compact sign per actual recipient, no proxy range.
                    float side=clip=="prayer"?.19f:.29f;
                    Shard(point+up*(.5f+t),up*.29f,.062f,tint);
                    Shard(point+up*(.5f+t),a*side,.065f,tint);
                    break;
                case FlashKind.Control:
                    for(int s=-1;s<=1;s+=2)
                        Shard(point-Vector3.up*.42f+a*(s*.29f),up*.28f-a*(s*.12f),.08f,tint);
                    break;
                case FlashKind.Zone:
                    // A seismic slam can last a single tick. Preserve the
                    // witnessed dust burst, never an obsolete area boundary.
                    if(clip is "stone_skin" or "anvil")
                        Scatter(point-Vector3.up*.61f,tint,t,false,8);
                    break;
            }
        }

        private void Glimmer(OfflineSkirmish.SkillVisualCue cue,Color shade,float age,bool lineSafe,string clip=null)
        {
            if(age<0||age>=15f)return;
            bool ascending=cue.Kind==FlashKind.Heal||cue.Kind==FlashKind.Shield;
            if(ascending)shade=cue.Kind==FlashKind.Heal?new Color(.23f,1f,.53f):new Color(.25f,.76f,1f);
            bool line=cue.Kind==FlashKind.Link || cue.Kind==FlashKind.Dash || ascending;
            var point=Raised(cue.Point,ascending?.19f:.72f);
            if(!InShot(point)&&(!lineSafe||!line||!InShot(Raised(cue.Origin,.88f))))return;
            if(lineSafe && clip!=null)WitnessedSignature(cue,point,shade,clip,age/12f);
            if(line && lineSafe)
            {
                var origin=Raised(cue.Origin,.85f);
                if(cue.Kind==FlashKind.Dash)DashSignature(origin,point,shade,age/10f,clip);
                else if(clip==null || clip=="chain")ArcLink(origin,point,shade,age/10f,false);
                else if(ascending && RichLight)
                {
                    shade.a=Mathf.Clamp01(1f-age/10f)*.5f;
                    Filament(origin,point,shade,.016f,.07f);
                }
            }
            if(cue.Kind==FlashKind.Impact || (cue.Kind==FlashKind.Link && (clip==null || clip=="chain")) || ascending)
                Scatter(point,shade,age/15f,ascending,cue.Slot+cue.Target);
        }

        // Read the same kind/radius and pulse count as the authoritative kit.
        // This lookup is cosmetic and deliberately fails closed on ambiguity.
        private string FieldStyle(int owner,float radius,out int hits)
        {
            hits=0;
            if(actorArtKits==null || owner<0 || owner>=actorArtKits.Length)return null;
            var skills=actorArtKits[owner].skills;
            string clip=null;
            for(int i=0;i<skills.Length;i++)
            {
                var skill=skills[i];
                if(skill.kind!="aoe" || Mathf.Abs(skill.radius-radius)>.0001f)continue;
                if(clip!=null){hits=0;return null;}
                clip=ArtClip(owner,i+1);
                hits=skill.map_channel_hits;
            }
            return clip;
        }

        private void FieldLights(uint tick,float extra)
        {
            for(int j=0;j<sim.KitFieldCount && roomForLight;j++)
            {
                if(!sim.KitFieldVisible(j,sim.LocalTeam))continue;
                var visual=sim.KitFieldVisualOwner(j,sim.LocalTeam);
                if(visual.Owner<0)continue;
                var field=sim.KitFieldAt(j);
                var center=Raised(field.Center,.085f);
                if(!InShot(center))continue;
                float r=field.Radius;
                string clip=FieldStyle(visual.Owner,r,out int hits);
                if(clip==null)continue;
                var shade=Color.Lerp(SkillColor(visual.Owner),visual.Hostile?Red:Blue,.26f);
                shade.a=.73f;
                bool active=sim.KitFieldDealingDamage(j);
                uint span=field.EndsBefore>field.StartsAt?field.EndsBefore-field.StartsAt:1u;
                uint interval=hits>0?System.Math.Max(1u,span/(uint)hits):span;
                uint age=tick>=field.StartsAt?tick-field.StartsAt:0u;
                if(hits>0 && age/interval>=hits)continue;
                float phase=active?Mathf.Clamp01((age%interval+extra)/interval):0f;
                float drift=(tick%180u+extra)*Mathf.PI/90f;
                int count=RichLight?5:3;
                for(int k=0;k<count && roomForLight;k++)
                {
                    float angle=k*2f*Mathf.PI/count;
                    var radial=Heading17(angle);
                    float band=active?.79f:.88f;
                    var mark=center+radial*(r*band);
                    switch(clip)
                    {
                        case "field":
                            var tangent=Vector3.Cross(Vector3.up,radial);
                            var kink=mark-radial*(.08f+.16f*Mathf.Sin(drift*18f+k));
                            Filament(mark-tangent*.34f,kink,shade,.018f,.058f);
                            Filament(kink,mark+tangent*.34f,shade,.058f,.018f);
                            break;
                        case "stone_skin":
                        case "anvil":
                            var drop=active?Vector3.zero:Vector3.up*(.23f+.13f*Mathf.Cos(drift*8f));
                            Shard(mark+drop,radial*(clip=="anvil"?.28f:.19f),.078f,shade);
                            break;
                        case "quake":
                            if(active)
                            {
                                var hit=mark-radial*(phase*r*.56f);
                                Shard(hit,radial*.28f,.12f,shade);
                                if(RichLight)Spark(hit,shade,.27f*(1-phase));
                            }
                            else Shard(mark,Vector3.up*.35f,.11f,shade);
                            break;
                        case "volley":
                            // The authoritative five volleys share one edge.
                            if(active)
                            {
                                var strike=center+Heading17(angle+age/interval*.67f)*(r*(.33f+.28f*(k%2)));
                                var rise=Vector3.up*(1f-phase);
                                Shard(strike+rise*1.63f,Vector3.up*.43f,.065f,shade);
                                if(phase>.74f)Spark(strike,shade,.22f);
                            }
                            else Shard(mark,Vector3.up*.19f,.072f,shade);
                            break;
                        case "binds":
                            if(sim.KitFieldArmed(j))break;
                            var vine=radial*(active?.43f:.17f)+Vector3.up*(active?.44f:.09f);
                            Shard(mark+vine*.38f,vine,.106f,shade);
                            break;
                        case "mire":
                            var stream=Heading17(angle+drift)*r;
                            var inner=center+stream*(active?.78f-.36f*Mathf.Repeat(phase*3f,1f):.86f);
                            Filament(inner,inner+Vector3.Cross(Vector3.up,stream)*.18f,shade,.08f,.018f);
                            break;
                        case "weave":
                            Spark(mark,shade,.16f);
                            if(active)Filament(mark,center+Heading17(angle+4*Mathf.PI/count)*(r*band),shade,.036f,.036f);
                            break;
                        case "black_hole":
                            // The existing inner HUD rings retain the visible
                            // pulse clock. These points stay inside that clock.
                            var star=center+Heading17(angle+phase*1.76f)*(r*(active?.84f-.71f*phase:.87f));
                            Shard(star,radial*.18f,.077f,shade);
                            break;
                    }
                }
            }
        }

        private void VisibleStrike(int seat,Vector3 position,float t)
        {
            if(t<0f || t>=1f || !InShot(position))return;
            var shade=SkillColor(seat);
            var id=actorArtKits[seat].id;
            float angle=slashYaw[seat];
            var forward=Heading17(angle);
            var side=Vector3.Cross(forward,Vector3.up);
            var hand=position+Vector3.up*1.14f+forward*.42f;
            shade.a=1f-t;
            // Keep ranged muzzle flashes local to the weapon. Never invent
            // a missile or aim line toward a target outside the visible frame.
            if(id is "strizh" or "veya")
            {
                Shard(hand+forward*.36f,forward*.38f,.072f,shade);
                for(int s=-1;s<=1;s+=2)
                    Filament(hand+side*(s*.38f),hand+forward*(.2f+.31f*t),shade,.016f,.085f);
            }
            else if(id is "iskra" or "asteria" or "omela" or "tikhon")
            {
                Spark(hand+forward*.31f,shade,.29f*(1f-t));
                if(RichLight)Shard(hand+forward*.31f,rayUp*(.32f-.17f*t),.078f,shade);
            }
            else if(id=="ratibor")
            {
                var point=hand+forward*(.78f-.31f*t);
                Filament(hand,point,shade,.05f,.126f);
                Shard(point,forward*.24f,.122f,shade);
            }
            else
            {
                bool weight=slashHeavy[seat] || id is "granit" or "gorn";
                Sweep(position,angle,t,weight,shade,(int)slashTicks[seat]+seat);
                if(RichLight && id is "lada" or "mgla" or "klin")
                {
                    var rake=side*.51f+Vector3.up*(id=="klin"?-.41f:.41f);
                    int n=id=="lada"?3:2;
                    for(int i=0;i<n;i++)
                        Shard(hand+forward*.53f+Vector3.up*(.14f*i),rake,.051f,shade);
                }
            }
        }

        private void GuardianLight(uint tick,float extra)
        {
            var boss=sim.Guardian;
            if(boss==null || !sim.CanSeeGuardian(sim.LocalTeam) || boss.PhaseEnd<=boss.PhaseStart ||
                tick<boss.PhaseStart || tick>=boss.PhaseEnd)return;
            bool windup=boss.Phase==GuardianEncounter.Stance.Windup;
            if(!windup && boss.Phase!=GuardianEncounter.Stance.Impact)return;
            var origin=Raised(boss.Position,.14f);
            if(!InShot(origin))return;
            float t=Mathf.Clamp01((tick-boss.PhaseStart+extra)/(boss.PhaseEnd-boss.PhaseStart));
            var color=new Color(1f,.51f,.12f,windup?.37f+.53f*t:.85f*(1f-t));
            float arc=boss.Balance.attack_half_angle_deg*Mathf.Deg2Rad;
            for(int j=-1;j<=1;j++)
            {
                var direction=Heading17(boss.Facing+arc*j*.73f);
                var p=origin+direction*(boss.Balance.attack_range*(windup?.87f:.58f+t*.25f));
                if(windup)Shard(p,direction*.21f,.09f,color);
                else
                {
                    Filament(p-direction*.68f,p,color,.035f,.138f);
                    if(RichLight)Spark(p,color,.38f*(1f-t));
                }
            }
        }

        private void SubjectBeacon()
        {
            // PresentBrushCover already limits the veil to a living, witnessed
            // teammate. Follow the displayed model, never a hidden entity.
            if(veiledSubject==null || !veiledSubject.activeInHierarchy)return;
            var tr=veiledSubject.transform;
            var nose=tr.position+tr.forward*.83f+Vector3.up*1.61f;
            var tint=new Color(.74f,1f,.89f,.88f);
            for(int s=-1;s<=1;s+=2)
                Filament(nose-tr.forward*.32f+tr.right*(s*.24f),nose,tint,.046f,.087f);
        }

        // A ground ripple takes a single quad at either quality level.
        // Its radius is purely decorative and never represents cast range.
        private void Ripple(Vector3 center,float radius,Color shade)
        {
            var x=Vector3.right*radius;
            var z=Vector3.forward*radius;
            center.y=.038f;
            LightQuad(center-x-z,center-x+z,center+x+z,center+x-z,shade,shade,3);
        }

        private void ContactLight(Vector3 at,float t,float force,bool hostile,bool lethal)
        {
            if(t<0f || t>=1f || !InShot(at))return;
            float fade=(1f-t)*(1f-t);
            var tint=hostile?new Color(1f,.66f,.19f):new Color(1f,.27f,.15f);
            float strength=lethal?1f:.38f+.62f*force;
            var center=at+Vector3.up*(lethal?.45f:.84f);
            tint.a=fade*strength;
            Spark(center,Color.Lerp(tint,new Color(1f,.96f,.79f,tint.a),.59f),
                (.25f+.42f*strength)*(.52f+.48f*fade),1.2f);
            if(!RichLight)return;
            int bits=lethal?6:3;
            for(int j=0;j<bits;j++)
            {
                var outwards=Heading17(j*(2f*Mathf.PI/bits)+.69f);
                var edge=center+outwards*((.15f+.81f*t)*strength)+Vector3.up*((j%2==0?.67f:1.43f)-1.96f*t)*t;
                if(edge.y>.02f)Filament(edge-outwards*(.24f*fade),edge,tint,.055f,.008f);
            }
        }

        private void RecallLight(Vector3 at,float phase)
        {
            if(phase<0f || !InShot(at))return;
            float power=Mathf.Clamp01(phase*9f);
            float radius=.95f-.33f*phase;
            var tint=new Color(.18f,.89f,1f,power*(.45f+.35f*phase));
            Ripple(at,radius*1.52f,tint);
            int motes=RichLight?8:3;
            for(int j=0;j<motes;j++)
            {
                float t=Mathf.Repeat(phase*3f+j/(float)motes,1f);
                var heading=Heading17(phase*12.56637f+j*2.39996f);
                var p=at+heading*(radius*(1f-.62f*t))+Vector3.up*(.08f+t*1.96f);
                tint.a=power*4f*t*(1f-t);
                Spark(p,tint,.067f+.073f*phase,1.52f);
                if(RichLight)Filament(p-heading*.05f-Vector3.up*.39f,p,tint,.009f,.039f);
            }
        }

        private void FightLight()
        {
            uint tick=sim.TickIndex;
            float extra=playbackPaused||sim.Ended?0f:Mathf.Clamp01((float)timeBank*MatchMotion.TickRate);
            // Submit the confirmed contacts first. Even ten simultaneous
            // hits fit before the more expensive trails and ambient motes.
            if(!ReadOnlyView && sim.PlayerAt(playerIndex).Alive && proxies[playerIndex].activeInHierarchy)
            {
                var state=sim.RecallStatus(playerIndex);
                RecallLight(proxies[playerIndex].transform.position,
                    ArenaPresentation.RecallPhase(tick,state.End,state.Duration,extra));
            }
            for(int i=0;i<proxies.Length;i++)
            {
                if(impactTicks[i]==0 || tick-impactTicks[i]>=10 || !proxies[i].activeInHierarchy)continue;
                var actor=sim.PlayerAt(i);
                if(!(actor.Alive?sim.CanSeeHero(sim.LocalTeam,i):sim.CanSeeCorpse(sim.LocalTeam,i)) ||
                    (sim.UsesTeamVision&&!sim.CanSeePoint(sim.LocalTeam,contactPoints[i])))continue;
                ContactLight(Raised(contactPoints[i],0f),(tick-impactTicks[i]+extra)/10f,
                    contactForce[i],actor.Hero.Spec.Team!=sim.LocalTeam,!actor.Alive);
            }
            GuardianLight(tick,extra);
            FieldLights(tick,extra);
            for(int i=0;i<proxies.Length && i<slashTicks.Length && roomForLight;i++)
            {
                if(slashTicks[i]==0||tick-slashTicks[i]>9)continue;
                if(!sim.PlayerAt(i).Alive||!proxies[i].activeInHierarchy||!sim.CanSeeHero(sim.LocalTeam,i))
                {slashTicks[i]=0;continue;}
                VisibleStrike(i,proxies[i].transform.position,(tick-slashTicks[i]+extra)/9f);
            }
            for(int j=0;j<sim.KitProjectileCount && roomForLight;j++)
            {
                if(!sim.KitProjectileVisible(j,sim.LocalTeam)||sim.KitProjectileIsHook(j))continue;
                var bolt=sim.KitProjectileAt(j);
                var visual=sim.KitProjectileVisualOwner(j,sim.LocalTeam);
                var shade=Color.Lerp(SkillColor(visual.Owner),visual.Hostile?Red:Blue,.45f);
                float span=1.15f;
                if(visual.Hostile && sim.UsesTeamVision &&
                    !sim.CanSeePoint(sim.LocalTeam,bolt.Position-bolt.Direction*span))span=.16f;
                ShotTrail(Raised(bolt.Position,.9f),Raised(bolt.Direction,0f),shade,span,
                    ArtClip(visual.Owner,1),(tick%180u+extra)/MatchMotion.TickRate);
            }
            if(lanes!=null)
                for(int j=0;j<lanes.Objectives.BuildingCount && roomForLight;j++)
                {
                    if(!lanes.TryDefenseImpact(j,out uint shot,out N2 hit))continue;
                    var b=lanes.Objectives.BuildingAt(j);
                    var a=Raised(b.Position,b.IsCore?2.38f:3.08f);
                    a.z-=(b.IsCore?.06f:.15f)*lanes.KitBuildingRadius(j);
                    var target=Raised(hit,.6f);
                    var tint=b.Team==sim.LocalTeam?new Color(.53f,.84f,1f):new Color(1f,.42f,.09f);
                    float t=(tick-shot+extra)/9f;
                    var direction=(target-a).normalized;
                    Comet(Vector3.Lerp(a,target,Mathf.Clamp01(t*1.45f)),direction,tint,Mathf.Min(1.1f,t*5));
                    if(t>.55f)Scatter(target,tint,(t-.55f)/.5f,false,j);
                }
            for(int i=skillFlashes.Count-1;i>=0 && roomForLight;i--)
            {
                var flash=skillFlashes[i];var cue=flash.Cue;
                float age=tick-flash.Tick+extra;
                if(age>=15f || !sim.CanSeePoint(sim.LocalTeam,cue.Point) ||
                    (cue.Target>=0 && !sim.CanSeeHero(sim.LocalTeam,cue.Target)))continue;
                bool lineSafe=cue.HasOrigin && cue.Owner>=0 && sim.CanSeeHero(sim.LocalTeam,cue.Owner) &&
                    sim.CanSeePoint(sim.LocalTeam,cue.Origin);
                Glimmer(cue,lineSafe?SkillColor(cue.Owner):Color.white,age,lineSafe,
                    lineSafe?ArtClip(cue.Owner,cue.Slot):null);
            }
            WaveLights(tick,extra);
        }

        private void NetworkLight(MapSnapshot frame)
        {
            float extra=Mathf.Clamp((Time.unscaledTime-projectedAt)*MatchMotion.TickRate,0f,3f);
            if(frame.RecallEnd>frame.Tick && projectedActors.TryGetValue((MapEntityKind.Hero,frame.Seat),out var local)
                && local.activeInHierarchy)
                RecallLight(local.transform.position,ArenaPresentation.RecallPhase(
                    frame.Tick,frame.RecallEnd,frame.RecallDuration,extra));
            foreach(var e in frame.Entities)
            {
                if(!roomForLight)break;
                if(e.Kind!=MapEntityKind.Hero && e.Kind!=MapEntityKind.Projectile)continue;
                if(!projectedActors.TryGetValue((e.Kind,e.Id),out var root) || !root.activeInHierarchy)continue;
                var shade=e.Team==frame.Team?Blue:Red;
                if(e.Kind==MapEntityKind.Projectile)
                    Comet(root.transform.position,Heading17(e.Facing),shade,.68f);
                else if(e.AttackAt!=0 && e.Health>0 && frame.Tick-e.AttackAt<9)
                    Sweep(root.transform.position,e.Facing,(frame.Tick-e.AttackAt+extra)/9f,false,shade,e.Id);
            }
            // Only replay already witnessed points, never extrapolate a hidden
            // attacker from historical events or synthesize an origin.
            for(int i=frame.Effects.Length-1;i>=0 && roomForLight;i--)
            {
                var e=frame.Effects[i];
                float age=frame.Tick-e.Tick+extra;
                if(age>=15f)continue;
                var cue=e.Cue;
                if(cue.Target>=0 && !projectedActors.ContainsKey((MapEntityKind.Hero,cue.Target)))continue;
                bool known=cue.Owner>=0 && cue.HasOrigin && projectedActors.ContainsKey((MapEntityKind.Hero,cue.Owner));
                Glimmer(cue,known?(cue.Owner==frame.Seat?BattleHud.Cyan:BattleHud.Amber):Color.white,age,known);
            }
        }

        // Shafts, windborne flecks and fireflies use only fixed grove
        // locations. Neither path nor brightness reacts to a concealed actor.
        private void GroveLight(float time)
        {
            if(lightGroves==null || !RichLight)return;
            int shown=0;
            for(int i=0;i<lightGroves.Length && shown<5 && roomForLight;i++)
            {
                var bush=lightGroves[i];
                var center=new Vector3(bush.pos[0],.65f,bush.pos[1]);
                if(!InShot(center))continue;
                shown++;
                float phase=2.39996f*i;
                var x=new Vector3(1,0,0);
                if(i%3!=1)
                {
                    float wind=Mathf.Sin(phase+time*.41f);
                    var root=center+new Vector3(.28f*wind,-.57f,.73f);
                    var top=root+new Vector3(-1.6f+.13f*wind,3.8f,.94f);
                    for(int j=0;j<2;j++)
                    {
                        var offset=x*j*.60f;
                        float span=j==0?.68f:.17f;
                        var c=new Color(1f,.88f,.53f,(j==0?.041f:.026f)*(.84f+.13f*wind));
                        LightQuad(root+offset-x*span,top+offset-x*span*.42f,
                            top+offset+x*span*.42f,root+offset+x*span,c,c,2);
                    }
                }
                for(int j=0;j<6 && roomForLight;j++)
                {
                    float a=phase+j*2.39f,cycle=a+time*(.46f+.06f*(j%3));
                    var spot=center+new Vector3(Mathf.Sin(cycle)*bush.radii[0]*.97f,
                        .25f+Mathf.Sin(cycle*1.72f)*.38f,Mathf.Cos(cycle*.88f+a)*bush.radii[1]*.92f);
                    float pulse=Mathf.Max(0f,Mathf.Sin(a+time*1.56f));
                    var glow=j%3==0?new Color(.49f,1f,.86f):new Color(1f,.82f,.24f);
                    glow.a=.13f+.67f*pulse*pulse;
                    Spark(spot,glow,.038f+.037f*pulse,1.3f);
                    glow.a*=.19f;
                    Spark(spot,glow,.17f);
                }
            }
        }

        private bool RichLight=>!mobileSurfaceReduced && !lightPressure;
        private void DrawRadiance()
        {
            if(jadeRadiance==null || battleCamera==null || academy!=null)return;
            var frame=projectedQa!=null?projectedPlayback.Current:null;
            if(projectedQa!=null ? frame==null || frame.Ended : sim==null || sim.Ended || proxies==null)return;
            rayVertices.Clear();rayColors.Clear();rayCoords.Clear();rayIndices.Clear();
            quadLimit=RichLight?MaxQuads:96;
            var lens=battleCamera.transform;
            rayRight=lens.right;rayUp=lens.up;rayEye=lens.forward;
            SubjectBeacon();
            if(frame!=null)NetworkLight(frame);
            else FightLight();
            DrawBankResponse(frame);
            if(rayVertices.Count<quadLimit*2)
                GroveLight((frame!=null?frame.Tick:sim.TickIndex)/(float)MatchMotion.TickRate);
            if(rayVertices.Count==0)return;
            if(raysMesh==null)
            {
                raysMesh=new Mesh{name="Jade sparks and light"};
                raysMesh.MarkDynamic();
            }
            raysMesh.Clear();
            raysMesh.SetVertices(rayVertices);
            raysMesh.SetColors(rayColors);
            raysMesh.SetUVs(0,rayCoords);
            raysMesh.SetTriangles(rayIndices,0,true);
            Graphics.DrawMesh(raysMesh,Matrix4x4.identity,jadeRadiance,0,battleCamera,0,null,
                ShadowCastingMode.Off,false,null,LightProbeUsage.Off);
        }
    }
}
