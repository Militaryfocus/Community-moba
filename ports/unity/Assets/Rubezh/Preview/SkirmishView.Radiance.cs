using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
using N2=System.Numerics.Vector2;
using Contact=Rubezh.Simulation.OfflineSkirmish.ContactAccent;
using Cut=Rubezh.Preview.ArenaSkillLight.Cut;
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
        private readonly int[] lightHeroIndex=new int[10];
        private Vector3 rayRight,rayUp,rayEye;
        private int quadLimit,accentCount;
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
        // Soft accents share the existing mesh. Reserve its last 20 slots
        // for the original hit signs, telegraphs and projectile silhouettes.
        private enum Accent { Pool=9, Column=10, Dust=11, Spiral=12, Fault=13 }
        private bool TakeAccent(float alpha,int quads=1)
        {
            if(alpha<.012f || accentCount+quads>(RichLight?(CrowdedFight?12:28):CrowdedFight?4:6) ||
                rayVertices.Count+quads*4>(quadLimit-20)*4)return false;
            accentCount+=quads;
            return true;
        }

        private void GroundLight(Vector3 at,Color tint,float span,float opacity,
            Accent shape=Accent.Pool,float angle=0f)
        {
            tint.a*=opacity;
            if(!TakeAccent(tint.a))return;
            at.y=.045f;
            var x=angle==0f?Vector3.right*span:Heading17(angle)*span;
            var z=new Vector3(-x.z,0f,x.x);
            LightQuad(at-x-z,at-x+z,at+x+z,at+x-z,tint,tint,(int)shape);
        }

        // World-vertical, camera-facing curtain. The base is brightest and
        // the wider, feathered crown vanishes before intersecting the HUD.
        private void LightColumn(Vector3 at,Color tint,float width,float height,float opacity)
        {
            tint.a*=opacity;
            if(!TakeAccent(tint.a))return;
            var side=rayRight*width;
            var top=at+Vector3.up*height;
            LightQuad(at-side*.61f,at+side*.61f,top+side,top-side,tint,tint,(int)Accent.Column,0f,1f);
        }

        // Short, delayed dust plumes. Their feet stay pinned to the terrain
        // while the front spreads and the larger fragments fall back down.
        private void DebrisWake(Vector3 at,Color tint,float t,float radius)
        {
            if(!RichLight || CrowdedFight || t<=0f || t>=1f)return;
            float fan=t*(2f-t);
            var dust=Color.Lerp(new Color(.65f,.49f,.31f),tint,.29f);
            dust.a=2.75f*t*(1f-t);
            at.y=.044f;
            for(int j=0;j<4;j++)
            {
                if(!TakeAccent(dust.a))break;
                var dir=Heading17(.31f+1.57f*j);
                var foot=at+dir*(radius*(.21f+.63f*fan));
                var side=rayRight*(radius*(.23f+.31f*t));
                var head=foot+Vector3.up*(radius*(.12f+.47f*fan)*(j%2==0?1f:.74f))+dir*(radius*.16f);
                LightQuad(foot-side,foot+side,head+side,head-side,dust,dust,(int)Accent.Dust,0f,1f);
            }
        }

        private void Comet(Vector3 center,Vector3 direction,Color color,float span)
        {
            if(!InShot(center))return;
            color.a=.68f;
            Filament(center-direction*span,center+direction*.10f,color,.016f,.21f);
            Spark(center,color,.44f);
            if(!RichLight || CrowdedFight)return;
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
            Vector3 a=default,b=default,wake=default;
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
                if(j==steps-3)wake=p;
                if(j!=steps)continue;
                Spark(p,color,.13f+.09f*(1-t));
                // A short fan along the last three witnessed blade samples.
                // It rides above the stroke, with no second hit or endpoint.
                if(RichLight)
                {
                    shade.a=(heavy?.43f:.28f)*(1f-t);
                    if(!TakeAccent(shade.a))continue;
                    var width=axis*(heavy?.53f:.39f);
                    LightQuad(p-width*.5f,p+width*.5f,wake+width,wake-width,shade,shade,(int)Accent.Column,0f,1f);
                }
            }
        }

        private void SlamDust(Vector3 center,Color shade,float t)
        {
            if(t<0f||t>=1f||!InShot(center))return;
            float fade=(1f-t)*(1f-t);
            shade.a=.73f*fade;
            Spark(center,shade,.24f+.52f*fade);
            var stone=shade;
            stone.a=1f-t;
            GroundLight(center,stone,.68f+.91f*t*(2f-t),.92f,Accent.Fault);
            DebrisWake(center,stone,t,1.34f);
            int count=RichLight?6:3;
            for(int k=0;k<count && roomForLight;k++)
            {
                float phase=.67f+k*2.39996f;
                float strength=.63f+.14f*(k%4);
                var radial=Heading17(phase);
                var speed=radial*strength+Vector3.up*(1.3f+.47f*(k%3));
                var p=center+speed*t-Vector3.up*(2.14f*t*t);
                speed-=Vector3.up*(4.28f*t);
                if(p.y<.03f)continue;
                var c=Color.Lerp(shade,Color.white,.16f*(k%4));c.a=fade;
                Filament(p-speed*.13f,p,c,.012f,.062f*strength);
                if(RichLight && k%2==0)Spark(p,c,.072f);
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

        // Faceted strokes use the same material and mesh as the radiance pass.
        // Mirroring swaps the bevel and curvature without flipping the tip.
        private enum Stroke { Leaf=5, Stone=6, Crescent=7, Lance=8 }
        private void BrushStroke(Vector3 from,Vector3 to,float width,Color tint,Stroke brush,int mirror=1)
        {
            if(!roomForLight || tint.a<=0f)return;
            var side=Vector3.Cross(to-from,rayEye);
            if(side.sqrMagnitude<.000001f)return;
            side=side.normalized*(mirror*width);
            LightQuad(from-side,from+side,to+side,to-side,tint,tint,(int)brush);
        }

        // Two broad, short-lived silhouettes instead of an identical spray of
        // particles for every skill. Never aim back at the caster: the origin
        // of a projectile impact is the caster's current place, not its path.
        private void BreakStroke(Vector3 p,Color tint,float t,string clip)
        {
            if(t<0f || t>=1f)return;
            float lift=t*(2f-t);
            tint.a=.94f*(1f-t);
            var y=rayUp;
            for(int s=-1;s<=1;s+=2)
            {
                var x=rayRight*s;
                var start=p+x*(.06f+lift*.28f);
                switch(clip)
                {
                    case "spear_throw":
                    case "piercing_arrow":
                        bool lance=clip=="spear_throw";
                        var thrust=(x+y*(lance?.24f:.84f))*(.67f-.2f*t);
                        BrushStroke(start,start+thrust,lance?.19f:.12f,tint,lance?Stroke.Lance:Stroke.Leaf,s);
                        break;
                    case "sun_dart":
                    case "volley":
                        var ray=start+y*(.25f*lift);
                        BrushStroke(ray-y*.45f,ray+y*.51f,.21f,tint,Stroke.Crescent,s);
                        break;
                    case "poison_thorn":
                    case "mire":
                    case "binds":
                        var stalk=start-y*.49f;
                        BrushStroke(stalk,stalk+x*(.29f+lift*.16f)+y*.81f,.19f,tint,Stroke.Leaf,s);
                        break;
                    case "bolt":
                    case "field":
                        var charge=x*(.38f+.24f*lift)+y*(.24f*s);
                        Filament(p,p+charge,tint,.15f,.063f);
                        Filament(p+charge,p+charge*.76f+y*(s*.38f),tint,.09f,.016f);
                        break;
                    case "star":
                    case "weave":
                    case "black_hole":
                        float spin=t*2.35f;
                        var axis=x*Mathf.Cos(spin)+y*(s*Mathf.Sin(spin));
                        var cross=y*(s*Mathf.Cos(spin))-x*Mathf.Sin(spin);
                        var center=p+axis*(clip=="black_hole"?.59f-.5f*lift:.18f+.36f*lift);
                        BrushStroke(center-cross*.37f,center+cross*.37f,.18f,tint,Stroke.Crescent);
                        break;
                    case "hammer":
                    case "anvil":
                    case "stone_skin":
                    case "quake":
                    case "ram":
                        var chip=start+x*(.13f+lift*.38f)+y*(t*(1.9f-2.6f*t));
                        BrushStroke(chip-y*.31f,chip+y*.17f+x*.13f,.176f,tint,Stroke.Stone,s);
                        break;
                    default:
                        // Unknown and anonymous impacts remain identical.
                        Shard(start+x*.16f,x*.23f+y*(s*.18f),.084f,tint);
                        break;
                }
            }
            if(RichLight)Spark(p,tint,.18f+.34f*(1-lift));
        }

        // A single short pair of strokes per living actor. Hard control has
        // priority. No duration is predicted, no reference to a caster kept.
        private void StatusLight(Vector3 p,OfflineSkirmish.KitVisualStatus status,float clock)
        {
            if(status==0 || !roomForLight || !InShot(p))return;
            float pulse=Mathf.Sin(clock*2f*Mathf.PI);
            var up=Vector3.up;
            for(int s=-1;s<=1;s+=2)
            {
                var x=rayRight*s;
                if((status&OfflineSkirmish.KitVisualStatus.Stun)!=0)
                {
                    var star=p+up*1.67f+x*(.58f*pulse)+rayUp*(s*.14f*Mathf.Cos(clock*2f*Mathf.PI));
                    Shard(star,rayUp*.21f,.113f,new Color(1f,.76f,.13f,.94f));
                    if(RichLight)Shard(star,x*.17f,.067f,new Color(1f,.95f,.65f,.92f));
                }
                else if((status&OfflineSkirmish.KitVisualStatus.Root)!=0)
                {
                    var root=p+up*.07f+x*.54f;
                    BrushStroke(root,root+up*.69f-x*.22f,.17f,new Color(.51f,1f,.31f,.91f),Stroke.Leaf,s);
                }
                else if((status&OfflineSkirmish.KitVisualStatus.Taunt)!=0)
                {
                    var h=p+up*1.45f+x*(.68f+.11f*pulse);
                    BrushStroke(h+x*.22f,h-x*.29f,.19f,new Color(1f,.25f,.095f,.92f),Stroke.Lance,s);
                }
                else if((status&OfflineSkirmish.KitVisualStatus.Guard)!=0)
                {
                    var wall=p+up*(.88f+.075f*pulse)+x*.65f;
                    BrushStroke(wall-up*.49f,wall+up*.49f,.165f,new Color(.24f,.77f,1f,.74f),Stroke.Crescent,s);
                }
                else if((status&OfflineSkirmish.KitVisualStatus.Slow)!=0)
                {
                    var ice=p+x*.45f+up*.09f;
                    BrushStroke(ice,ice+x*.25f+up*(.39f+.06f*pulse),.116f,new Color(.52f,.89f,1f,.86f),Stroke.Stone,s);
                }
                else if((status&OfflineSkirmish.KitVisualStatus.Haste)!=0)
                {
                    var wind=p+x*.39f+up*(.43f+.09f*pulse);
                    BrushStroke(wind,wind+x*.4f+rayUp*.19f,.12f,new Color(.91f,1f,.43f,.74f),Stroke.Leaf,s);
                }
            }
        }

        // A projectile body remains visible even if the optional trail budget
        // has been spent. Identity cannot be reconstructed from anonymous shots.
        private void ShotTrail(Vector3 at,Vector3 dir,Color tint,float span,string clip,float time)
        {
            if(!InShot(at))return;
            if(CrowdedFight || clip==null || span<.3f)
            {
                Comet(at,dir,tint,span);
                return;
            }
            if(RichLight && ArtMotion && MotifRoom)
            {
                var art=ArenaSkillLight.For(clip);
                var edge=Inlay(art,tint,.67f);
                edge.a=.81f;
                Motif(at+dir*.17f,art.Main,edge,art.Size*.59f,art.Tilt+time*(art.Spin>0?2.094395f:-2.094395f));
            }
            var side=Vector3.Cross(dir,rayEye).normalized;
            var back=at-dir*span;
            tint.a=.87f;
            if(!RichLight)
            {
                var brush=clip switch
                {
                    "poison_thorn" or "piercing_arrow"=>Stroke.Leaf,
                    "sun_dart" or "star"=>Stroke.Crescent,
                    "hammer"=>Stroke.Stone,
                    _=>Stroke.Lance
                };
                BrushStroke(back,at,.17f,tint,brush);
                Spark(at,tint,.28f);
                return;
            }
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
                            BrushStroke(back+wing*.24f,at-dir*.29f,.117f,tint,Stroke.Leaf,i);
                        else Shard(at-dir*.04f+wing*.14f,dir*.16f,.053f,Color.white);
                    }
                    break;
                case "sun_dart":
                    BrushStroke(back,at,.21f,tint,Stroke.Crescent);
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
                    for(int i=-1;i<=1;i+=2)
                        BrushStroke(back+side*(i*.24f),at-dir*.43f,.12f,tint,Stroke.Leaf,i);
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
                for(int j=-1;j<=1;j++)
                {
                    var paw=end+rayRight*(j*.21f);
                    BrushStroke(paw+rayUp*.42f,paw-rayUp*.52f+rayRight*.28f,.09f,tint,Stroke.Crescent);
                }
            }
            else if(clip is "rush" or "cross_cut")
            {
                float hand=clip=="rush"?1f:-1f;
                Filament(origin,end,tint,.028f,.19f);
                var edge=(side*hand+Vector3.up*.68f)*(.73f+.44f*t);
                BrushStroke(end-edge,end+edge,.24f,tint,Stroke.Crescent,(int)hand);
                if(RichLight)BrushStroke(origin,end,.19f,tint,Stroke.Lance);
            }
            else if(clip=="shield_dash")
            {
                var wall=end+Vector3.up*.32f;
                for(int s=-1;s<=1;s+=2)
                {
                    var offset=side*(s*.48f);
                    Filament(origin+offset*.55f,wall+offset,tint,.013f,.13f);
                    BrushStroke(wall+offset-Vector3.up*.72f,wall+offset+Vector3.up*.59f,.24f,tint,Stroke.Stone,s);
                }
            }
            else if(clip=="shadow_throw")
            {
                for(int s=-1;s<=1;s+=2)
                    BrushStroke(origin+side*(s*.38f),end,.33f*(1f-t),tint,Stroke.Crescent,s);
            }
            else if(clip is "roll" or "sidestep")
            {
                var level=clip=="roll"?Vector3.down*.53f:Vector3.zero;
                for(int s=-1;s<=1;s+=2)
                {
                    var bend=origin+delta*.47f+side*(s*.38f)+level;
                    BrushStroke(origin+level,bend,.14f,tint,clip=="roll"?Stroke.Leaf:Stroke.Crescent,s);
                    Filament(bend,end+level,tint,.09f,.016f);
                }
            }
            else ArcLink(origin,end,tint,t,true);
        }

        private void WitnessedSignature(OfflineSkirmish.SkillVisualCue cue,Vector3 point,
            Color tint,string clip,float t)
        {
            if(t>=1f)return;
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
                            var wake=point+edge+up*t;
                            BrushStroke(wake-up*.37f,wake+up*.59f+edge*.38f,.19f,tint,
                                clip=="dissolve"?Stroke.Crescent:Stroke.Leaf,s);
                        }
                    }
                    else if(clip is "warcry" or "pack_howl")
                    {
                        bool wings=clip=="warcry";
                        for(int s=-1;s<=1;s+=2)
                        {
                            var root=point+up*.67f;
                            var flank=a*s*(.42f+.92f*t);
                            BrushStroke(root,root+flank+up*.48f,.23f,tint,wings?Stroke.Lance:Stroke.Crescent,s);
                            BrushStroke(root+up*.23f,root+flank*.76f+up*(wings?.86f:.51f),.18f,tint,
                                wings?Stroke.Leaf:Stroke.Crescent,s);
                        }
                    }
                    break;
                case FlashKind.Link:
                    if(clip=="bite")
                    {
                        for(int s=-1;s<=1;s+=2)
                        {
                            var edge=a*(s*.24f);
                            float gap=.57f*(1f-t)*(1f-t);
                            BrushStroke(point+edge+up*(gap+.29f),point+edge*.61f+up*(gap-.25f),.119f,tint,Stroke.Lance,s);
                            BrushStroke(point+edge-up*(gap+.29f),point+edge*.61f-up*(gap-.18f),.105f,tint,Stroke.Lance,-s);
                        }
                    }
                    else if(clip=="mist_strike" || clip=="last_edge")
                    {
                        var center=clip=="mist_strike"?point-Vector3.up*.48f:point;
                        for(int s=-1;s<=1;s+=2)
                        {
                            var cut=up*.71f-a*(s*.52f);
                            var meet=center+a*(s*.52f*(1-t));
                            BrushStroke(meet+cut,meet-cut,.20f,tint,clip=="last_edge"?Stroke.Lance:Stroke.Crescent,s);
                        }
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
                    if(RichLight)GroundLight(point,tint,1.03f-.23f*t,.44f);
                    for(int i=0;i<3;i++)
                    {
                        var bearing=Heading17(2.0944f*i+.67f);
                        var plate=point+Vector3.up*.78f+bearing*(.74f-.27f*t);
                        BrushStroke(plate-Vector3.up*.56f,plate+Vector3.up*.68f,.24f,tint,
                            forge?Stroke.Stone:Stroke.Crescent);
                    }
                    break;
                case FlashKind.Heal:
                    // The caster may heal several recipients on the same tick.
                    // Emit one compact sign per actual recipient, no proxy range.
                    float side=clip=="prayer"?.19f:.29f;
                    LightColumn(point,tint,.85f-.25f*t,1.36f+1.51f*t,.54f);
                    if(RichLight)GroundLight(point,tint,.71f+.39f*t,.43f);
                    Shard(point+up*(.5f+t),up*.29f,.062f,tint);
                    Shard(point+up*(.5f+t),a*side,.065f,tint);
                    for(int s=-1;s<=1;s+=2)
                    {
                        var petal=point+Vector3.up*(.15f+.68f*t)+a*(s*.31f);
                        BrushStroke(petal,petal+up*.59f+a*(s*.29f),.17f,tint,Stroke.Leaf,s);
                    }
                    break;
                case FlashKind.Control:
                    for(int s=-1;s<=1;s+=2)
                    {
                        var wedge=point+up*.19f+a*(s*(.87f-.49f*t));
                        BrushStroke(wedge,wedge-a*(s*.42f)-up*.32f,.19f,new Color(1f,.66f,.13f,tint.a),Stroke.Lance,s);
                    }
                    break;
                case FlashKind.Zone:
                    // A seismic slam can last a single tick. Preserve the
                    // witnessed dust burst, never an obsolete area boundary.
                    if(clip is "stone_skin" or "anvil")
                        SlamDust(point-Vector3.up*.61f,tint,t);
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
            if(!lineSafe)clip=null;
            if(clip!=null)
            {
                SkillBloom(point,cue.Kind,clip,shade,age);
            }
            if(CrowdedFight)
            {
                // One short core and, where allowed, a direction. The public
                // area, health text and status overlays are separate draws.
                if(cue.Kind==FlashKind.Cast || age>=10f)return;
                shade.a=.73f*(1f-age*.1f);
                if(cue.Kind==FlashKind.Control)shade=new Color(1f,.72f,.13f,shade.a);
                if(line && lineSafe)Filament(Raised(cue.Origin,.85f),point,shade,.016f,.069f);
                if(ascending)point+=Vector3.up*(.39f+.076f*age);
                Spark(point,shade,ascending?.31f:.39f,ascending?1.67f:1f);
                return;
            }
            if(cue.Kind==FlashKind.Impact)
            {
                BreakStroke(point,shade,age/10f,clip);
                // Only an identified strike can leave a stylized afterimage.
                // Keep its light at the witnessed point, never on a tracker.
                if(clip!=null && RichLight)
                {
                    float t=age/15f;
                    shade.a=1f-t;
                    bool heavy=clip is "hammer" or "anvil" or "quake" or "ram" or "stone_skin";
                    if(heavy)
                    {
                        GroundLight(point,shade,1.32f*(.66f+.48f*t),.79f,Accent.Fault);
                        DebrisWake(point,shade,t,1.05f);
                    }
                    else if(clip is "spear_throw" or "piercing_arrow" or "sun_dart" or "volley" or
                        "poison_thorn" or "mire" or "binds" or "bolt" or "field" or "star" or "weave" or "black_hole")
                        GroundLight(point,shade,.56f+.42f*t,.42f);
                }
                return;
            }
            // Heal, shield and hard control are public on a visible target,
            // even if the source cannot be identified.
            if(clip!=null || ascending || cue.Kind==FlashKind.Control)
                WitnessedSignature(cue,point,shade,clip,age/12f);
            if(line && lineSafe)
            {
                var origin=Raised(cue.Origin,.85f);
                if(cue.Kind==FlashKind.Dash)DashSignature(origin,point,shade,age/10f,clip);
                else if(!ascending && (clip==null || clip=="chain"))ArcLink(origin,point,shade,age/10f,false);
                else if(ascending && RichLight && age<10f)
                {
                    shade.a=Mathf.Clamp01(1f-age/10f)*.5f;
                    Filament(origin,point,shade,.016f,.07f);
                }
            }
            if(cue.Kind==FlashKind.Link && (clip==null || clip=="chain"))
                BreakStroke(point,shade,age/10f,clip=="chain"?"bolt":null);
        }

        // Read the same kind/radius and pulse count as the authoritative kit.
        // This lookup is cosmetic and deliberately fails closed on ambiguity.
        private string FieldStyle(int owner,float radius,out int hits,out uint lead)
        {
            hits=0;lead=0;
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
                lead=SkillTiming.Ticks(skill.windup_sec);
            }
            return clip;
        }

        private void FieldLights(uint tick,float extra)
        {
            for(int j=0;j<sim.KitFieldCount && roomForLight;j++)
            {
                if(!sim.KitFieldVisible(j,sim.LocalTeam))continue;
                var visual=sim.KitFieldVisualOwner(j,sim.LocalTeam);
                if(visual.Owner<0 || (CrowdedFight && !visual.Hostile && (ReadOnlyView || visual.Owner!=playerIndex)))continue;
                var field=sim.KitFieldAt(j);
                var center=Raised(field.Center,.085f);
                if(!InShot(center))continue;
                float r=field.Radius;
                string clip=FieldStyle(visual.Owner,r,out int hits,out uint lead);
                if(clip==null)continue;
                var shade=fineLevels[4]==0?Color.Lerp(SkillColor(visual.Owner),visual.Hostile?Red:Blue,.26f):
                    WarningDye(visual.Hostile);
                shade.a=.73f*AllyFieldAlpha(visual.Owner,visual.Hostile);
                bool active=sim.KitFieldDealingDamage(j);
                if(sim.KitFieldArmed(j))continue;
                float windup=tick<field.StartsAt && lead>0?
                    Mathf.Clamp01(1f-(field.StartsAt-tick-extra)/lead):1f;
                uint span=field.EndsBefore>field.StartsAt?field.EndsBefore-field.StartsAt:1u;
                uint interval=hits>0?System.Math.Max(1u,span/(uint)hits):span;
                uint age=tick>=field.StartsAt?tick-field.StartsAt:0u;
                if(hits>0 && age/interval>=hits)continue;
                float phase=active?Mathf.Clamp01((age%interval+extra)/interval):0f;
                float drift=(tick%180u+extra)*Mathf.PI/90f;
                FieldPattern(clip,center,r,phase,active,windup,drift,shade);
                // Stage effects only inside the authoritative boundary, after
                // the visibility, arming and final-pulse checks above.
                if(active)
                {
                    float release=1f-phase;
                    if(clip=="black_hole")
                        GroundLight(center,shade,r*(.65f+.46f*phase*release),.94f,Accent.Spiral,drift*2f);
                    else if(clip=="quake")
                        GroundLight(center,shade,r*(.79f-.19f*phase),.98f*release,Accent.Fault);
                    else if(clip=="field" && RichLight)
                    {
                        GroundLight(center,shade,r*.64f,.35f*release);
                        LightColumn(center,shade,.53f,2.52f,.61f*release);
                    }
                    else if(clip=="weave" && RichLight)
                        LightColumn(center,shade,.86f,1.72f,.42f*release);
                }
                int count=RichLight?5:3;
                for(int k=0;k<count && roomForLight;k++)
                {
                    float angle=k*2f*Mathf.PI/count;
                    var radial=Heading17(angle);
                    // Anticipation moves inwards. It never replaces or
                    // expands the exact gameplay boundary drawn separately.
                    float band=active?.79f:.92f-.13f*windup;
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
                            var drop=active?Vector3.zero:Vector3.up*(1.28f*(1f-windup*windup));
                            BrushStroke(mark+drop+Vector3.up*.61f,mark+drop,.16f,shade,Stroke.Stone);
                            break;
                        case "quake":
                            if(active)
                            {
                                var hit=mark-radial*(phase*r*.56f);
                                BrushStroke(hit,hit+Vector3.up*(.29f+.62f*(1-phase))+radial*.17f,.17f,shade,Stroke.Stone);
                                if(RichLight)Spark(hit,shade,.27f*(1-phase));
                            }
                            else BrushStroke(mark,mark+Vector3.up*(.29f+windup*.6f),.15f,shade,Stroke.Stone);
                            break;
                        case "volley":
                            // Each arrow reaches the terrain at the start of
                            // its damage interval. Never launch a sixth wave.
                            var pulse=age/interval;
                            if(active && phase<.47f)
                            {
                                var hit=center+Heading17(angle+pulse*.67f)*(r*(.33f+.28f*(k%2)));
                                var gold=shade;gold.a=1f-phase/.47f;
                                Spark(hit,gold,.42f);
                                if(RichLight)GroundLight(hit,gold,Mathf.Min(.68f,r*.34f),.42f);
                                if(RichLight)Shard(hit+Vector3.up*.21f,Vector3.up*.29f,.067f,gold);
                            }
                            if(!active || pulse+1<hits)
                            {
                                float travel=active?phase:windup;
                                float wave=active?pulse+1:0f;
                                var strike=center+Heading17(angle+wave*.67f)*(r*(.33f+.28f*(k%2)));
                                var head=strike+Vector3.up*(1.95f*(1f-travel*travel));
                                var sun=shade;sun.a=Mathf.Clamp01(3f*travel);
                                BrushStroke(head+Vector3.up*.93f,head,.13f,sun,Stroke.Lance);
                                if(RichLight)Filament(head+Vector3.up*1.16f,head,sun,.014f,.085f);
                            }
                            break;
                        case "binds":
                            var vine=Vector3.up*(active?.93f:.22f+.17f*windup)-radial*(active?.42f:.23f);
                            BrushStroke(mark,mark+vine,.175f,shade,Stroke.Leaf);
                            break;
                        case "mire":
                            var stream=Heading17(angle+drift)*r;
                            var inner=center+stream*(active?.78f-.36f*Mathf.Repeat(phase*3f,1f):.86f);
                            BrushStroke(inner,inner+Vector3.Cross(Vector3.up,stream)*.21f,.14f,shade,Stroke.Leaf);
                            break;
                        case "weave":
                            Spark(mark,shade,.16f);
                            if(active)Filament(mark,center+Heading17(angle+4*Mathf.PI/count)*(r*band),shade,.036f,.036f);
                            break;
                        case "black_hole":
                            // The existing inner HUD rings retain the visible
                            // pulse clock. These points stay inside that clock.
                            var star=center+Heading17(angle+phase*1.76f)*(r*(active?.84f-.71f*phase:.87f));
                            var orbit=Vector3.Cross(Vector3.up,star-center);
                            BrushStroke(star-orbit*.22f,star+orbit*.22f,.16f,shade,Stroke.Crescent);
                            break;
                    }
                }
            }
        }

        private void VisibleStrike(int seat,Vector3 position,float t)
        {
            WeaponStroke(position,t,actorArtKits[seat].id,slashYaw[seat],SkillColor(seat),
                slashHeavy[seat],(int)slashTicks[seat]+seat);
        }

        private void WeaponStroke(Vector3 position,float t,string id,float angle,Color shade,bool heavy,int parity)
        {
            if(t<0f || t>=1f || !InShot(position))return;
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
                    BrushStroke(hand+side*(s*.45f),hand+forward*(.2f+.31f*t),.13f,shade,
                        id=="strizh"?Stroke.Leaf:Stroke.Crescent,s);
            }
            else if(id is "iskra" or "asteria" or "omela" or "tikhon")
            {
                var tip=hand+forward*.31f;
                Spark(tip,shade,.34f-.19f*t);
                for(int s=-1;s<=1;s+=2)
                {
                    var wing=rayRight*s*(.37f+.16f*t);
                    if(id=="iskra")BrushStroke(tip,tip+wing+rayUp*(s*.25f),.13f,shade,Stroke.Lance,s);
                    else if(id=="asteria")Shard(tip,s==1?wing:rayUp*.48f,.068f,shade);
                    else BrushStroke(tip,tip+wing+rayUp*(id=="omela"?.32f:.12f),.12f,shade,
                        id=="omela"?Stroke.Leaf:Stroke.Crescent,s);
                }
            }
            else if(id=="ratibor")
            {
                var point=hand+forward*(.78f-.31f*t);
                Filament(hand,point,shade,.05f,.126f);
                BrushStroke(point-forward*.37f,point+forward*.32f,.18f,shade,Stroke.Lance);
            }
            else
            {
                bool weight=heavy || id is "granit" or "gorn";
                Sweep(position,angle,t,weight,shade,parity);
                if(id is "granit" or "gorn")
                {
                    var fist=hand+forward*.68f-Vector3.up*(.81f*t);
                    if(id=="gorn")shade=Color.Lerp(shade,new Color(1f,.41f,.09f,shade.a),.68f);
                    BrushStroke(fist+rayUp*.52f,fist-rayUp*.32f+side*.27f,.21f,shade,
                        id=="granit"?Stroke.Stone:Stroke.Lance);
                }
                else if(id is "lada" or "mgla" or "klin")
                {
                    var rake=side*.51f+Vector3.up*(id=="klin"?-.41f:.41f);
                    int n=id=="lada"?3:2;
                    for(int i=0;i<n;i++)
                    {
                        var line=hand+forward*.53f+Vector3.up*(.19f*i);
                        BrushStroke(line-rake,line+rake,id=="mgla"?.14f:.08f,shade,
                            id=="klin"?Stroke.Lance:Stroke.Crescent,id=="mgla"?-1:1);
                    }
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
            if(!windup)Impulse(origin,1f,(tick-boss.PhaseStart+extra)/8f);
            for(int j=-1;j<=1;j++)
            {
                var direction=Heading17(boss.Facing+arc*j*.73f);
                var p=origin+direction*(boss.Balance.attack_range*(windup?.87f:.58f+t*.25f));
                if(windup)
                {
                    float scale=boss.Balance.attack_range;
                    Motif(p-direction*(.62f-.3f*t),Cut.Seal,color,.31f+.23f*t,
                        boss.Facing+arc*j*.73f-1.57f,true);
                    BrushStroke(p-direction*(scale*(.41f-.29f*t)),p,.18f,color,Stroke.Lance);
                    if(RichLight)Spark(p,color,.12f+.17f*t);
                }
                else
                {
                    Motif(p,Cut.Flint,color,.64f+.39f*t,boss.Facing+arc*j*.73f,true);
                    if(j==0)DebrisWake(p,color,t,1.31f);
                    Filament(p-direction*.68f,p,color,.035f,.138f);
                    GroundLight(p,color,.66f+.32f*t,.74f,Accent.Fault,boss.Facing);
                    if(RichLight)Spark(p,color,.38f*(1f-t));
                }
            }
        }

        private void SubjectBeacon()
        {
            // Fixed brackets frame the local avatar only. Four contrasting
            // strokes and their underlay never identify a target or range.
            if(fineLevels[9]>0 && projectedQa==null && sim!=null && !ReadOnlyView &&
                proxies!=null && (uint)playerIndex<(uint)proxies.Length &&
                proxies[playerIndex]!=null && proxies[playerIndex].activeInHierarchy &&
                sim.PlayerAt(playerIndex).Alive)
            {
                var center=proxies[playerIndex].transform.position+Vector3.up*.92f;
                if(InShot(center))
                {
                    float alpha=fineLevels[9]==2?.98f:.62f;
                    var ink=new Color(.025f,.042f,.08f,alpha);
                    var rim=new Color(1f,.95f,.71f,alpha);
                    for(int s=-1;s<=1;s+=2)
                    {
                        var outer=center+rayRight*(s*.87f);
                        for(int v=-1;v<=1;v+=2)
                        {
                            var tip=outer-rayRight*(s*.14f)+rayUp*(v*.31f);
                            Filament(outer,tip,ink,.093f,.055f);
                            Filament(outer,tip,rim,.056f,.023f);
                        }
                    }
                }
            }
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
            // Measured HP loss, never an inferred critical hit or bearing.
            if(!CrowdedFight && (lethal || force>.47f))
            {
                Motif(center,lethal?Cut.Eclipse:Cut.Nova,tint,.46f+.42f*strength,.42f+.18f*t);
                if(RichLight)Motif(at+Vector3.up*.053f,Cut.Flint,tint,.71f+.43f*t,.69f,true);
            }
            Spark(center,Color.Lerp(tint,new Color(1f,.96f,.79f,tint.a),.59f),
                (.25f+.42f*strength)*(.52f+.48f*fade),1.2f);
            if(lethal || (!CrowdedFight && RichLight && force>.36f))
            {
                var echo=tint;
                echo.a=strength*(1f-t);
                GroundLight(at,echo,.59f+.52f*t,.51f);
                if(lethal)DebrisWake(at,tint,t,1.02f);
            }
            if(lethal)
            {
                for(int s=-1;s<=1;s+=2)
                {
                    var wing=center+rayRight*(s*(.16f+.53f*t))+Vector3.up*(t*.8f);
                    BrushStroke(wing,wing+rayRight*(s*.36f)+rayUp*.82f,.24f,tint,Stroke.Crescent,s);
                }
            }
            if(!RichLight || CrowdedFight)return;
            int bits=lethal?4:3;
            for(int j=0;j<bits;j++)
            {
                var outwards=Heading17(j*(2f*Mathf.PI/bits)+.69f);
                var edge=center+outwards*((.15f+.81f*t)*strength)+Vector3.up*((j%2==0?.67f:1.43f)-1.96f*t)*t;
                if(edge.y>.02f)Filament(edge-outwards*(.24f*fade),edge,tint,.055f,.008f);
            }
        }

        private void ContactFlourish(Vector3 at,float t,Contact accent)
        {
            if(!RichLight || !ArtMotion || CrowdedFight || !MotifRoom || !InShot(at) || t>=1f)return;
            var center=at+Vector3.up*.92f;
            if((accent&Contact.Critical)!=0)
            {
                var gold=new Color(1f,.79f,.25f,.94f*(1f-t));
                Motif(center,Cut.Nova,gold,.52f+.41f*t,.68f);
                Impulse(at,.79f,t*1.6f);
            }
            if((accent&(Contact.Ward|Contact.Shatter))==0)return;
            bool broken=(accent&Contact.Shatter)!=0;
            var ice=new Color(.39f,.91f,1f,.91f*(1f-t));
            for(int j=0;j<6 && MotifRoom;j++)
            {
                float a=j*Mathf.PI/3f;
                var dir=rayRight*Mathf.Cos(a)+rayUp*Mathf.Sin(a);
                float spread=broken?.48f+t*(.83f+.17f*(j%3)):.28f+.47f*t;
                var p=center+dir*spread;
                if(broken)Motif(p-Vector3.up*(t*t*.85f),Cut.Flint,ice,.25f-.12f*t,a+t*4f);
                else Motif(p,Cut.Seal,ice,.187f+.13f*t,a);
            }
        }

        private void RecallLight(Vector3 at,float phase,string clip=null)
        {
            if(!(phase>=0f && phase<=1f) || !InShot(at))return;
            float power=Mathf.Clamp01(phase*9f);
            float radius=.95f-.33f*phase;
            var tint=new Color(.18f,.89f,1f,power*(.45f+.35f*phase));
            Ripple(at,radius*1.52f,tint);
            LightColumn(at,tint,radius*1.14f,2.46f+1.36f*phase,.58f);
            Homeward(at,phase,clip,radius);
            if(epochBattleLevel>=5 && !ReadOnlyView && RichLight && !CrowdedFight &&
                ArtMotion && playerIndex>=0 && sim!=null)
            {
                var alloy=MasterworkTint(epochBattleArt);
                alloy.a=power*.85f;
                Cut seal=MasterworkCut(epochBattleArt,2);
                for(int j=0;j<6 && MotifRoom;j++)
                {
                    float angle=1.04719755f*j+phase*6.283185f;
                    var point=at+Heading17(angle)*(radius+.19f)+Vector3.up*(.26f+1.86f*phase*phase);
                    Motif(point,seal,alloy,.26f+.17f*phase,angle);
                }
            }
            if(RichLight && !CrowdedFight)
            {
                GroundLight(at,tint,radius*1.16f,.48f);
                // Keep side shafts visible around the recalling hero's body.
                for(int s=-1;s<=1;s+=2)
                {
                    float lift=Mathf.Repeat(phase*3f+s*.19f,1f);
                    var foot=at+rayRight*(s*radius*.78f);
                    LightColumn(foot,tint,.24f,1.39f+1.62f*lift,1.94f*lift*(1f-lift));
                }
            }
            int motes=CrowdedFight?1:RichLight?4:3;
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

        // Cache each visibility result once for all passes. Keep this scratch
        // array aligned with the bounded skill ledger, not the network feed.
        private const int FlashCapacity=48;
        private readonly byte[] flashRank=new byte[FlashCapacity];
        private readonly bool[] flashIdentified=new bool[FlashCapacity];

        private void ClassifyFight(uint tick,float extra)
        {
            int actors=0,events=0;
            for(int i=0;i<proxies.Length;i++)
                if(proxies[i].activeInHierarchy && sim.PlayerAt(i).Alive && sim.CanSeeHero(sim.LocalTeam,i)
                    && InShot(proxies[i].transform.position))actors++;
            for(int i=skillFlashes.Count-1;i>=0;i--)
            {
                flashRank[i]=byte.MaxValue;
                var flash=skillFlashes[i];
                var cue=flash.Cue;
                if(tick-flash.Tick+extra>=15f || !sim.CanSeePoint(sim.LocalTeam,cue.Point) ||
                    (cue.Target>=0 && !sim.CanSeeHero(sim.LocalTeam,cue.Target)))continue;
                bool known=cue.HasOrigin && cue.Owner>=0 && sim.CanSeeHero(sim.LocalTeam,cue.Owner) &&
                    sim.CanSeePoint(sim.LocalTeam,cue.Origin);
                if(!InShot(Raised(cue.Point,.72f)) && (!known || !InShot(Raised(cue.Origin,.88f))))continue;
                events++;
                flashIdentified[i]=known;
                bool hostile=known && sim.PlayerAt(cue.Owner).Hero.Spec.Team!=sim.LocalTeam;
                bool important=cue.Kind is FlashKind.Heal or FlashKind.Shield or FlashKind.Control;
                flashRank[i]=(byte)ArenaSkillLight.Importance(hostile,known && !ReadOnlyView && cue.Owner==playerIndex,
                    !ReadOnlyView && cue.Target==playerIndex,important,!known);
            }
            SetDensity(actors,events);
        }

        private void SkillLights(uint tick,float extra,bool priority)
        {
            for(int rank=0;rank<(CrowdedFight?5:1) && roomForLight;rank++)
            for(int i=skillFlashes.Count-1;i>=0 && roomForLight;i--)
            {
                if(flashRank[i]==byte.MaxValue || (CrowdedFight && flashRank[i]!=rank))continue;
                var flash=skillFlashes[i];var cue=flash.Cue;
                bool response=cue.Kind is FlashKind.Heal or FlashKind.Shield or FlashKind.Control;
                if(CrowdedFight)
                {
                    if((rank==0)!=priority)continue;
                    if(rank>=3 && rayVertices.Count>(quadLimit-24)*4)return;
                }
                else if(response!=priority)continue;
                bool known=flashIdentified[i];
                float age=tick-flash.Tick+extra;
                string clip=known?ArtClip(cue.Owner,cue.Slot):null;
                Glimmer(cue,known?SkillColor(cue.Owner):Color.white,age,known,clip);
                // Only this local stream can generate persistent marks or
                // equipped cosmetics. NetworkLight has no offline simulation.
                if(clip==null || CrowdedFight || !RichLight || !ArtMotion)continue;
                var point=Raised(cue.Point,.72f);
                if(!InShot(point))continue;
                if(cue.Kind is FlashKind.Impact or FlashKind.Dash or FlashKind.Zone or FlashKind.Link or FlashKind.Heal or FlashKind.Shield)
                    MasteryGlimmer(cue,point,age);
                if(cue.Kind is FlashKind.Impact or FlashKind.Dash or FlashKind.Zone)
                    MarkImpact(point,clip,age,flash.Tick);
            }
        }

        // Thin, inward-facing warnings fit inside already public enemy
        // zones. Never show an armed trap or derive a hidden caster's kit.
        private void FieldWarnings()
        {
            int budget=5;
            for(int j=0;j<sim.KitFieldCount && budget>0 && roomForLight;j++)
            {
                if(!sim.KitFieldVisible(j,sim.LocalTeam) || sim.KitFieldArmed(j) ||
                    !sim.KitFieldVisualOwner(j,sim.LocalTeam).Hostile)continue;
                var field=sim.KitFieldAt(j);
                var center=Raised(field.Center,.086f);
                if(!InShot(center) || field.Radius<=0f)continue;
                budget--;
                var ink=fineLevels[4]==0?new Color(1f,.29f,.08f,.84f):WarningDye(true);
                float r=field.Radius;
                for(int s=0;s<3;s++)
                {
                    var dir=Heading17(2.0943951f*s+.38f);
                    BrushStroke(center+dir*(.94f*r),center+dir*(.72f*r),
                        Mathf.Min(.15f,.09f*r),ink,Stroke.Lance);
                }
            }
        }

        private void AimingLight(Vector3 at,float clock)
        {
            if(aimingFinger<0 || !ArtMotion || !MotifRoom || !InShot(at))return;
            var art=ArenaSkillLight.For(ArtClip(playerIndex,aimingSkill));
            if(!art.Valid)return;
            var tint=Inlay(art,Color.white,.86f);
            tint.a=.59f;
            float spin=clock*2.0943951f;
            var offset=rayRight*(.47f*Mathf.Cos(spin))+rayUp*(.22f*Mathf.Sin(spin));
            var palm=at+Vector3.up*.92f;
            Motif(palm+offset,art.Edge,tint,.22f,art.Tilt+spin);
            Motif(palm-offset,art.Edge,tint,.22f,art.Tilt-spin);
        }

        private void FightLight()
        {
            uint tick=sim.TickIndex;
            float extra=playbackPaused||sim.Ended?0f:Mathf.Clamp01((float)timeBank*MatchMotion.TickRate);
            RefreshRelics(tick);
            ClassifyFight(tick,extra);
            float clock=(tick%180u+extra)/MatchMotion.TickRate;
            if(CrowdedFight)FieldWarnings();
            // The local channel and visible statuses keep priority over
            // projectile ornament, debris and distant ally flourishes.
            if(!ReadOnlyView && sim.PlayerAt(playerIndex).Alive && proxies[playerIndex].activeInHierarchy)
            {
                var state=sim.RecallStatus(playerIndex);
                RecallLight(proxies[playerIndex].transform.position,
                    ArenaPresentation.RecallPhase(tick,state.End,state.Duration,extra),ArtClip(playerIndex,1));
                AimingLight(proxies[playerIndex].transform.position,clock);
            }
            for(int i=0;i<proxies.Length;i++)
            {
                if(impactTicks[i]==0 || tick-impactTicks[i]>=10 || !proxies[i].activeInHierarchy)continue;
                var actor=sim.PlayerAt(i);
                if(!(actor.Alive?sim.CanSeeHero(sim.LocalTeam,i):sim.CanSeeCorpse(sim.LocalTeam,i)) ||
                    (sim.UsesTeamVision&&!sim.CanSeePoint(sim.LocalTeam,contactPoints[i])))continue;
                var origin=Raised(contactPoints[i],0f);
                float phase=(tick-impactTicks[i]+extra)/10f;
                ContactLight(origin,phase,contactForce[i],actor.Hero.Spec.Team!=sim.LocalTeam,!actor.Alive);
                if(contactAccents[i]!=Contact.None)ContactFlourish(origin,phase,contactAccents[i]);
            }
            GuardianLight(tick,extra);
            for(int i=0;i<proxies.Length && roomForLight;i++)
            {
                if(!proxies[i].activeInHierarchy || !sim.PlayerAt(i).Alive || !sim.CanSeeHero(sim.LocalTeam,i))continue;
                StatusLight(proxies[i].transform.position,sim.VisualStatus(i),clock);
                HookCharge(i,tick,extra);
            }
            HookLight(clock);
            if(sim.Neutrals is {} neutrals)
            {
                if(neutrals.CoordinatedTurtle)CreatureWarning(neutrals.Spirit,tick,extra,true,0);
                for(int j=0;j<neutrals.Monsters.Count && roomForLight;j++)
                    CreatureWarning(neutrals.Monsters[j],tick,extra,false,j+1);
            }
            SkillLights(tick,extra,true);
            for(int pass=0;pass<(CrowdedFight?2:1) && roomForLight;pass++)
            for(int j=0;j<sim.KitProjectileCount && roomForLight;j++)
            {
                if(!sim.KitProjectileVisible(j,sim.LocalTeam)||sim.KitProjectileIsHook(j))continue;
                var bolt=sim.KitProjectileAt(j);
                var visual=sim.KitProjectileVisualOwner(j,sim.LocalTeam);
                if(CrowdedFight && visual.Hostile!=(pass==0))continue;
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
                    var b=lanes.Objectives.BuildingAt(j);
                    FractureLight(j,tick,Raised(b.Position,0f),b.Team==sim.LocalTeam);
                    if(!lanes.TryDefenseImpact(j,out uint shot,out N2 hit))continue;
                    var a=Raised(b.Position,b.IsCore?2.38f:3.08f);
                    a.z-=(b.IsCore?.06f:.15f)*lanes.KitBuildingRadius(j);
                    var target=Raised(hit,.6f);
                    var tint=b.Team==sim.LocalTeam?new Color(.53f,.84f,1f):new Color(1f,.42f,.09f);
                    float t=(tick-shot+extra)/9f;
                    var direction=(target-a).normalized;
                    var head=Vector3.Lerp(a,target,Mathf.Clamp01(t*1.45f));
                    if(t<.69f && InShot(head))
                    {
                        BrushStroke(head-direction*Mathf.Min(1.17f,t*6f),head,.25f,tint,Stroke.Lance);
                        Spark(head,tint,.41f);
                        Motif(head,Cut.Ray,tint,.46f,.28f+2.6f*t);
                        if(RichLight)Filament(a,head,tint,.016f,.089f);
                    }
                    if(t>=.69f && InShot(target))
                    {
                        float land=(t-.69f)/.36f;
                        BreakStroke(target,tint,land,"hammer");
                        tint.a=1f-land;
                        Motif(target,Cut.Flint,tint,.53f+.39f*land,.52f);
                    }
                }
            if(CrowdedFight)CastLights(tick,extra);
            SkillLights(tick,extra,false);
            FieldLights(tick,extra);
            if(!CrowdedFight)CastLights(tick,extra);
            for(int i=0;i<proxies.Length && i<slashTicks.Length && roomForLight;i++)
            {
                if(slashTicks[i]==0||tick-slashTicks[i]>9)continue;
                if(!sim.PlayerAt(i).Alive||!proxies[i].activeInHierarchy||!sim.CanSeeHero(sim.LocalTeam,i))
                {slashTicks[i]=0;continue;}
                VisibleStrike(i,proxies[i].transform.position,(tick-slashTicks[i]+extra)/9f);
            }
            DuetLight(tick,extra);
            if(!CrowdedFight)WaveLights(tick,extra);
        }

        // Read only the spire's visibility-filtered presentation state. A
        // redacted tower or a stale snapshot cannot emit a break or collapse.
        private void FractureLight(int index,uint tick,Vector3 at,bool allied)
        {
            if(spires==null || index<0 || index>=spires.Length)return;
            var spire=spires[index];
            if(spire==null || !spire.Known || spire.Tick!=tick)return;
            bool falling=!spire.Alive && spire.Collapse>0f;
            bool hit=spire.Alive && spire.Impact>0f;
            if(!InShot(at))return;
            if(!spire.Alive && spire.Ruin && !falling && RichLight && !CrowdedFight)
                CrownLight(spire,tick,at,allied,index);
            if(spire.Alive && (spire.Wear>.6f || spire.Fire>0 || spire.Focus))
                CrownLight(spire,tick,at,allied,index);
            if(!falling && spire.Break<=0f && !hit)return;
            var tint=allied?new Color(.25f,.77f,1f):new Color(1f,.43f,.13f);
            if(!falling && spire.Break<=0f)
            {
                // Both sides catch the light; there is no attacker bearing.
                tint.a=.74f*spire.Impact;
                if(!TakeAccent(tint.a,2))return;
                for(int s=-1;s<=1;s+=2)
                {
                    var rim=at+rayRight*(s*(1.15f-.34f*spire.Impact))+Vector3.up*1.58f;
                    Shard(rim,rayUp*(.25f+.21f*spire.Impact)+rayRight*(s*.19f),.14f,tint);
                }
                if(RichLight)GroundLight(at,tint,1.82f,.47f);
                return;
            }
            float t=falling?spire.Collapse:1f-spire.Break;
            Impulse(at,falling?.91f:.56f,t*(falling?3f:2f));
            Rupture(at,tint,t,falling);
            tint.a=1f-t;
            if(falling && t>.48f)
            {
                float land=(t-.48f)/.52f;
                var stone=tint;
                stone.a=4f*land*(1f-land);
                GroundLight(at,stone,1.28f+1.22f*land,.79f,Accent.Fault);
                DebrisWake(at,stone,land,2.02f);
            }
            else if(!falling)LightColumn(at,tint,1.57f,3.55f,.52f);
            var top=at+Vector3.up*(falling?2.45f*(1-t*t):1.57f);
            Spark(top,tint,.91f,.64f);
            int n=RichLight?8:4;
            for(int k=0;k<n && roomForLight;k++)
            {
                var radial=Heading17(2f*Mathf.PI*k/n+.34f);
                var edge=top+radial*(.51f+1.57f*t)+Vector3.up*(t*(.82f+.56f*(k%3)-2.84f*t));
                if(edge.y<.27f)continue;
                var axis=Vector3.up*(.44f-.75f*t)+radial*(.12f+.47f*t);
                BrushStroke(edge-axis,edge+axis,falling?.21f:.14f,tint,falling?Stroke.Stone:Stroke.Crescent);
            }
        }

        private void HookCharge(int owner,uint tick,float extra)
        {
            if(hookWindups==null || hookWindups[owner]==0 || actorArtKits==null)return;
            uint lead=SkillTiming.Ticks(actorArtKits[owner].skills[0].windup_sec);
            uint elapsed=tick-hookWindups[owner];
            if(elapsed>=lead)return;
            var at=proxies[owner].transform.position+Vector3.up*1.12f;
            if(!InShot(at))return;
            float t=(elapsed+extra)/lead;
            var tint=sim.PlayerAt(owner).Hero.Spec.Team==sim.LocalTeam?Blue:Red;
            tint.a=.55f+.45f*t;
            for(int s=-1;s<=1;s+=2)
            {
                var claw=at+rayRight*(s*(1.12f-.59f*t));
                BrushStroke(claw-rayUp*.46f,claw+rayUp*.46f,.19f,tint,Stroke.Crescent,s);
            }
            if(RichLight)Spark(at,tint,.22f+t*.42f);
        }

        // Respect the same visibility gate as NeutralObjectiveView.Render.
        // Show the last half-second of the committed swing at the creature,
        // without pointing to or even reading its selected target.
        private void CreatureWarning(NeutralObjectives.Monster monster,uint tick,float extra,bool turtle,int index)
        {
            if(monster==null || !monster.Alive)return;
            bool warning=monster.Phase==NeutralObjectives.CampPhase.Windup &&
                monster.ImpactAt>tick && monster.ImpactAt-tick<=MatchMotion.TickRate/2;
            uint hit=creatureWitnesses!=null && index<creatureWitnesses.Length &&
                creatureWitnesses[index].Seen==tick ? creatureWitnesses[index].Hit : 0;
            bool struck=hit>0 && tick-hit<8;
            uint release=creatureWitnesses!=null && index<creatureWitnesses.Length &&
                creatureWitnesses[index].Seen==tick?creatureWitnesses[index].Release:0;
            bool swung=release>0 && tick-release<8;
            if(!warning && !struck && !swung)return;
            var center=Raised(monster.Position,monster.Radius*1.08f);
            if(!InShot(center) || (sim.UsesTeamVision &&
                !sim.CanSeePoint(sim.LocalTeam,monster.Position,monster.Radius)))return;
            if(swung)
            {
                float swing=(tick-release+extra)/8f;
                var tintClaw=new Color(1f,.69f,.31f,.88f*(1f-swing));
                var front=Heading17(monster.Facing);
                var paw=center+front*(monster.Radius*(.61f+.49f*swing));
                Motif(paw,turtle?Cut.Sabre:Cut.Claw,tintClaw,monster.Radius*1.14f,.87f-1.7f*swing);
                if(turtle)
                {
                    Impulse(center,.65f,swing);
                    DebrisWake(center,tintClaw,swing,monster.Radius*1.8f);
                }
            }
            if(struck && TakeAccent(.78f*(1f-(tick-hit+extra)/8f),2))
            {
                float age=(tick-hit+extra)/8f;
                var amber=new Color(1f,.76f,.34f,.78f*(1f-age));
                Motif(center,turtle?Cut.Flint:Cut.Nova,amber,monster.Radius*(.71f+.61f*age),.27f);
                for(int s=-1;s<=1;s+=2)
                {
                    var wing=rayRight*s;
                    var edge=center+wing*(monster.Radius*(.85f+.49f*age));
                    Shard(edge,wing*.19f+rayUp*(.24f-.18f*age),.082f,amber);
                }
                if(RichLight)GroundLight(center,amber,1.82f*monster.Radius,.54f);
            }
            if(!warning)return;
            float t=1f-2f*(monster.ImpactAt-tick-extra)/MatchMotion.TickRate;
            var tint=new Color(1f,.57f,.14f,.38f+.62f*t);
            var forward=Heading17(monster.Facing);
            var side=Vector3.Cross(forward,Vector3.up);
            for(int s=-1;s<=1;s+=2)
            {
                var flank=turtle?rayRight*s:side*s;
                var point=center+flank*(monster.Radius*(1.34f-.42f*t));
                if(!turtle)point+=forward*(monster.Radius*.74f);
                BrushStroke(point+Vector3.up*.39f,point-Vector3.up*.32f,
                    turtle?.26f:.15f,tint,turtle?Stroke.Crescent:Stroke.Lance,s);
            }
        }

        private void HookLight(float clock)
        {
            if(hookHands==null)return;
            for(int j=0;j<sim.HookVisualCount && roomForLight;j++)
            {
                if(!sim.TryHookVisual(j,sim.LocalTeam,out int owner,out var tip) ||
                    hookHands[owner]==null || !proxies[owner].activeInHierarchy)continue;
                var from=hookHands[owner].position;
                if(hookHands[owner]==proxies[owner].transform)from.y+=.9f;
                var to=Raised(tip,.9f);
                var delta=to-from;
                if(delta.sqrMagnitude<.02f || (!InShot(from) && !InShot(to)))continue;
                var tint=sim.PlayerAt(owner).Hero.Spec.Team==sim.LocalTeam?Blue:Red;
                var normal=Vector3.Cross(delta,rayEye).normalized;
                var axis=delta.normalized;
                for(int s=-1;s<=1;s+=2)
                    BrushStroke(to-axis*.57f+normal*(s*.27f),to,.16f,tint,Stroke.Crescent,s);
                if(RichLight)
                {
                    float f=Mathf.Repeat(clock*3f,1f);
                    Spark(from+delta*f,tint,.21f);
                    Spark(to,tint,.26f);
                }
            }
        }

        private void NetworkLight(MapSnapshot frame)
        {
            float extra=Mathf.Clamp((Time.unscaledTime-projectedAt)*MatchMotion.TickRate,0f,3f);
            // The index survives one snapshot. Only live, public, active
            // hero proxies can contribute a school, a status or pressure.
            int actors=0,events=0;
            for(int j=0;j<lightHeroIndex.Length;j++)lightHeroIndex[j]=-1;
            for(int j=0;j<frame.Entities.Length;j++)
            {
                var e=frame.Entities[j];
                if(e.Kind!=MapEntityKind.Hero || e.Health<=0 || (e.Flags&1)==0 ||
                    (uint)e.Id>=(uint)lightHeroIndex.Length ||
                    !projectedActors.TryGetValue((e.Kind,e.Id),out var root) || !root.activeInHierarchy)continue;
                lightHeroIndex[e.Id]=j;
                if(InShot(root.transform.position))actors++;
            }
            for(int i=frame.Effects.Length-1;i>=0 && events<12;i--)
            {
                var e=frame.Effects[i];
                int target=e.Cue.Target;
                if(frame.Tick-e.Tick+extra>=15f ||
                    (target>=0 && (target>=lightHeroIndex.Length || lightHeroIndex[target]<0)))continue;
                if(InShot(Raised(e.Cue.Point,.72f)))events++;
            }
            SetDensity(actors,events);
            if(frame.RecallEnd>frame.Tick && (uint)frame.Seat<(uint)lightHeroIndex.Length && lightHeroIndex[frame.Seat]>=0)
            {
                var hero=frame.Entities[lightHeroIndex[frame.Seat]];
                var local=projectedActors[(MapEntityKind.Hero,frame.Seat)];
                var kit=OriginalSkillClips(MapMatchWire.HeroId((MapHeroKind)hero.Variant));
                RecallLight(local.transform.position,ArenaPresentation.RecallPhase(
                    frame.Tick,frame.RecallEnd,frame.RecallDuration,extra),kit.Length==0?null:kit[0]);
            }
            for(int seat=0;seat<lightHeroIndex.Length;seat++)
            {
                if(lightHeroIndex[seat]<0)continue;
                var e=frame.Entities[lightHeroIndex[seat]];
                var root=projectedActors[(MapEntityKind.Hero,seat)];
                StatusLight(root.transform.position,(OfflineSkirmish.KitVisualStatus)(e.Flags>>2),
                    (frame.Tick%180u+extra)/MatchMotion.TickRate);
            }
            for(int pass=0;pass<(CrowdedFight?2:1) && roomForLight;pass++)
            for(int j=0;j<frame.Entities.Length && roomForLight;j++)
            {
                var e=frame.Entities[j];
                if(CrowdedFight && (e.Team!=frame.Team)!=(pass==0))continue;
                if(e.Kind==MapEntityKind.Projectile && projectedActors.TryGetValue((e.Kind,e.Id),out var root)
                    && root.activeInHierarchy)
                    Comet(root.transform.position,Heading17(e.Facing),e.Team==frame.Team?Blue:Red,.68f);
                else if(e.Kind==MapEntityKind.Building && e.Health>=0f && !CrowdedFight)
                    FractureLight(e.Id,frame.Tick,Raised(e.Position,0f),e.Team==frame.Team);
            }
            // Only replay already witnessed points, never extrapolate a hidden
            // attacker from historical events or synthesize an origin.
            for(int rank=0;rank<(CrowdedFight?5:1) && roomForLight;rank++)
            for(int i=frame.Effects.Length-1;i>=0 && roomForLight;i--)
            {
                var e=frame.Effects[i];
                float age=frame.Tick-e.Tick+extra;
                if(age>=15f)continue;
                var cue=e.Cue;
                if(cue.Target>=0 && (cue.Target>=lightHeroIndex.Length || lightHeroIndex[cue.Target]<0))continue;
                bool known=cue.HasOrigin && (uint)cue.Owner<(uint)lightHeroIndex.Length && lightHeroIndex[cue.Owner]>=0;
                if(CrowdedFight)
                {
                    bool hostile=known && frame.Entities[lightHeroIndex[cue.Owner]].Team!=frame.Team;
                    bool important=cue.Kind is FlashKind.Heal or FlashKind.Shield or FlashKind.Control;
                    if(ArenaSkillLight.Importance(hostile,known && cue.Owner==frame.Seat,
                        frame.Seat>=0 && cue.Target==frame.Seat,important,!known)!=rank)continue;
                    if(rank>=3 && rayVertices.Count>(quadLimit-24)*4)break;
                }
                Color shade=Color.white;
                string clip=null;
                if(known)
                {
                    var actor=frame.Entities[lightHeroIndex[cue.Owner]];
                    shade=actor.Team==frame.Team?Blue:Red;
                    var clips=OriginalSkillClips(MapMatchWire.HeroId((MapHeroKind)actor.Variant));
                    if(cue.Slot>0 && cue.Slot<=clips.Length)clip=clips[cue.Slot-1];
                }
                if(known && clip!=null && cue.Kind==FlashKind.Cast)
                    LaunchLight(Raised(cue.Origin,.88f),clip,shade,age);
                Glimmer(cue,shade,age,known,clip);
            }
            for(int seat=0;seat<lightHeroIndex.Length && roomForLight;seat++)
            {
                if(lightHeroIndex[seat]<0)continue;
                var e=frame.Entities[lightHeroIndex[seat]];
                if(e.AttackAt==0 || frame.Tick-e.AttackAt>=9)continue;
                var root=projectedActors[(MapEntityKind.Hero,seat)];
                WeaponStroke(root.transform.position,(frame.Tick-e.AttackAt+extra)/9f,
                    MapMatchWire.HeroId((MapHeroKind)e.Variant),e.Facing,e.Team==frame.Team?Blue:Red,false,seat);
            }
        }

        // Shafts, windborne flecks and fireflies use only fixed grove
        // locations. Neither path nor brightness reacts to a concealed actor.
        private void GroveLight(float time)
        {
            if(lightGroves==null || !RichLight)return;
            int mode=Front((uint)(time*MatchMotion.TickRate),out float amount);
            bool full=fineLevels[8]==2;
            int shown=0;
            for(int i=0;i<lightGroves.Length && shown<(fineLevels[6]==1?2:5) && roomForLight;i++)
            {
                var bush=lightGroves[i];
                var center=new Vector3(bush.pos[0],.65f,bush.pos[1]);
                if(!InShot(center))continue;
                shown++;
                float phase=2.39996f*i;
                var x=new Vector3(1,0,0);
                if(mode==4 && full)
                {
                    var fog=new Color(.71f,.82f,.91f,.13f*amount);
                    var dx=rayRight*2.36f;var dy=rayUp*.48f;
                    var foot=center+rayRight*(.72f*Mathf.Sin(time*.33f+phase))-.22f*Vector3.up;
                    LightQuad(foot-dx-dy,foot-dx+dy,foot+dx+dy,foot+dx-dy,fog,fog,2);
                }
                if(i%3!=1 || mode==7)
                {
                    float wind=Mathf.Sin(phase+time*.41f);
                    var root=center+new Vector3(.28f*wind,-.57f,.73f);
                    var top=root+new Vector3(-1.6f+.13f*wind,3.8f,.94f);
                    for(int j=0;j<2;j++)
                    {
                        var offset=x*j*.60f;
                        float span=j==0?.68f:.17f;
                        var c=new Color(1f,.88f,.53f,(j==0?.041f:.026f)*(.84f+.13f*wind));
                        if(full && mode!=0)c.a*=mode==7?1f+1.26f*amount:1f-.76f*amount;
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
                    glow.a=(.13f+.67f*pulse*pulse)*(mode==6 && full?1f+.28f*amount:1f);
                    Spark(spot,glow,.038f+.037f*pulse,1.3f);
                    glow.a*=.19f;
                    Spark(spot,glow,.17f);
                }
            }
        }

        private bool RichLight=>!mobileSurfaceReduced && !lightPressure && ArtTier>0 && fineLevels[2]>0;
        private void DrawRadiance()
        {
            Shader.SetGlobalVector(EmberId,Vector4.zero);
            SetDensity(0,0);
            shockForce=impactKick=0;
            shockWorld=impactOrigin=default;
            motifCount=0;
            if(jadeRadiance==null || battleCamera==null || academy!=null)return;
            var frame=projectedQa!=null?projectedPlayback.Current:null;
            if(projectedQa!=null ? frame==null : sim==null || proxies==null)return;
            uint tick=frame!=null?frame.Tick:sim.TickIndex;
            rayVertices.Clear();rayColors.Clear();rayCoords.Clear();rayIndices.Clear();
            quadLimit=RichLight?MaxQuads:96;
            accentCount=0;
            var lens=battleCamera.transform;
            rayRight=lens.right;rayUp=lens.up;rayEye=lens.forward;
            if(frame!=null?frame.Ended:sim.Ended)DrawFinale(tick,frame);
            else
            {
                finishingHeart=null;longFinale=skipFinale=false;
                SubjectBeacon();
                if(frame!=null)NetworkLight(frame);
                else FightLight();
                DrawBankResponse(frame);
                if(frame==null){LivingGate(tick);Relics(tick);}
                DrawWeather(tick);
                if(fineLevels[6]>0 && !CrowdedFight && rayVertices.Count<quadLimit*2)GroveLight(tick/(float)MatchMotion.TickRate);
            }
            ResolveImpulse(tick);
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
