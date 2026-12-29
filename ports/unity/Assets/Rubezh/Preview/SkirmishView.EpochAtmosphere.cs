using Rubezh.Simulation;
using UnityEngine;
using Cut=Rubezh.Preview.ArenaSkillLight.Cut;
using FlashKind=Rubezh.Simulation.OfflineSkirmish.SkillVisualKind;
using N2=System.Numerics.Vector2;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private static readonly int GustId=Shader.PropertyToID("_JadeGust");
        private static readonly int EmberId=Shader.PropertyToID("_JadeEmber");
        private static readonly int FrontId=Shader.PropertyToID("_JadeFront");
        // These are caps within the selected quality preset. Even a forced
        // downshift never alters cover, ground targeting or projectile meshes.
        private static readonly string[] FineKeys={"EART_SKY","EART_SHADOW","EART_FX","EART_ALLY",
            "EART_SIGHT","EART_PART","EART_WILD","EART_AA","EART_WEATHER","EART_CONTRAST","EART_HOLD","EART_MODEL"};
        private static readonly string[] FrontNames={"ART_OFF","ART_AUTO","EART_RAIN","EART_STORM",
            "EART_MIST","EART_GOLD","EART_NIGHT","EART_SUN"};
        private readonly int[] fineLevels={1,2,2,2,0,2,2,2,2,0,1,4};
        private float HitPause=>fineLevels[10]==0?0:fineLevels[10]==1?.023f:.038f;
        private static int FineCount(int i)=>i==0?FrontNames.Length:i==11?5:3;
        private bool fineOpen,dayWeather;
        private uint weatherStamp;
        private int weatherOffset;
        private const string FinePrefix="Arena.Fine.v1.";
        private void ReadFine()
        {
            for(int i=0;i<fineLevels.Length;i++)
                fineLevels[i]=Mathf.Clamp(PlayerPrefs.GetInt(FinePrefix+FineKeys[i],fineLevels[i]),0,FineCount(i)-1);
        }

        private string FineName(int i)
        {
            int value=fineLevels[i];
            if(i==0)return value<2?Label(FrontNames[value]):EpochText(FrontNames[value]);
            if(i==10)return value==0?Label("ART_OFF"):value==1?"23 ms":"38 ms";
            if(i==11)return value==3?"HD":Label(ArtLabel(value==4?-1:value));
            if(i==3)return value==2?Label("ART_AUTO"):value==1?"60%":"30%";
            if(i==4)return value==0?Label("ART_OFF"):EpochText(value==1?"EART_AMBER":"EART_PINK");
            if(i==5)return value==2?Label("ART_AUTO"):value==1?"60%":"30%";
            if(i==7 && value==1)return "FXAA";
            if(i==8 || i==9)return Label(value==2?"ART_HIGH":value==1?"ART_LOW":"ART_OFF");
            return Label(value==2?"ART_AUTO":value==1?"ART_LOW":"ART_OFF");
        }

        private void DrawFine(Rect safe,float s)
        {
            if(artTrial!=null){TrialOverlay(safe,s);return;}
            if(CloseHomeWindow(safe,958*s,646*s,s,EpochText("EART_TUNING"))){fineOpen=false;return;}
            Rect At(float x,float y,float w,float h)=>new Rect(safe.center.x+x*s,safe.center.y+y*s,w*s,h*s);
            for(int i=0;i<FineKeys.Length;i++)
            {
                string text=EpochText(FineKeys[i])+"  ·  "+FineName(i)+"  ›";
                if(!HomeButton(At(-436+i%2*444,-210+i/2*63,428,56),text,19,s))continue;
                int value=(fineLevels[i]+1)%FineCount(i);
                fineLevels[i]=value;
                PlayerPrefs.SetInt(FinePrefix+FineKeys[i],value);
                PlayerPrefs.Save();
                if(i==1||i==6||i==7||i==11)ApplyArtSettings();
                return;
            }
            PickerText(At(-430,162,860,49),trialResult??EpochText("EART_NOTE"),17,s,LobbyQuiet,TextAnchor.MiddleCenter);
            if(HomeButton(At(-436,226,428,66),Label("EART_TEST"),19,s))
            {BeginArtTrial();return;}
            if(HomeButton(At(8,226,428,66),Label("HD_GRAPHICS"),21,s,gold:true))fineOpen=false;
        }

        private Color WarningDye(bool hostile)=>fineLevels[4] switch
        {
            1=>hostile?new Color(1f,.68f,.03f):new Color(.14f,.62f,1f),
            2=>hostile?new Color(1f,.17f,.54f):new Color(.08f,.96f,.86f),
            _=>hostile?Red:Blue
        };

        // Choose a front from match data only. Weather is reconstructed from
        // the tick after seeking and never consumes gameplay RNG or stores a
        // position. The low preset skips all particles and extra reflections.
        private int Front(uint tick,out float level)
        {
            level=0;
            if(fineLevels[0]==0 || fineLevels[8]==0 || !ArtMotion || mobileSurfaceReduced || lightPressure)return 0;
            float seconds=tick/(float)MatchMotion.TickRate;
            int mode=fineLevels[0];
            float phase=(seconds+19f)/106f;
            float blend=phase-Mathf.FloorToInt(phase);
            if(mode==1)
            {
                int offset=projectedQa!=null?0:weatherOffset;
                mode=2+((Mathf.FloorToInt(phase)*5+offset+6)%6);
                level=Mathf.SmoothStep(0f,1f,Mathf.Min(blend,1f-blend)*6f);
            }
            else level=.88f+.12f*Mathf.Sin(.15f*seconds);
            return mode;
        }

        private void GradeWeather(uint tick,ref Color sun,ref Color sky,ref float intensity)
        {
            int front=Front(tick,out float level);
            float rain=(front==2||front==3)?level:0;
            float mist=front==4?level:0;
            float amber=front==5?level:0;
            float moon=front==6?level:0;
            float clear=front==7?level:0;
            float storm=front==3?level:0;
            // A diffuse distant glow, not a full-screen flash.
            float phase=(tick%811u)/(float)MatchMotion.TickRate-12.4f;
            float cloud=storm*Mathf.Clamp01(1f-Mathf.Abs(phase)*1.58f);
            float gust=storm*(.62f+.38f*Mathf.Sin(tick*.113f));
            Shader.SetGlobalVector(GustId,new Vector4(gust,cloud,clear,storm));
            Shader.SetGlobalVector(FrontId,new Vector4(rain,mist,amber,moon));
            sun=Color.Lerp(sun,new Color(.58f,.78f,.98f),rain*.46f+moon*.65f);
            sun=Color.Lerp(sun,new Color(1f,.67f,.33f),amber*.65f+clear*.21f);
            sky=Color.Lerp(sky,new Color(.29f,.42f,.66f),moon*.66f+storm*.49f);
            sky=Color.Lerp(sky,new Color(.76f,.87f,.95f),mist*.48f+cloud*.35f);
            intensity*=1f-.12f*rain-.16f*moon+.09f*clear+.13f*cloud;
        }

        private float FineDensity=>fineLevels[5]==0?.30f:fineLevels[5]==1?.60f:1f;
        private void DrawWeather(uint tick)
        {
            if(fineLevels[8]<2 || !RichLight || CrowdedFight || !ArtMotion || !roomForLight)return;
            int mode=Front(tick,out float amount);
            if(mode==0 || amount<.02f)return;
            var eye=battleCamera.transform.position;
            if(rayEye.y>=-.01f)return;
            var center=eye-rayEye*(eye.y/rayEye.y);
            // Tile in world space. A pan wraps only the far edge of the
            // particle field, not the drops in front of the player.
            float t=tick/(float)MatchMotion.TickRate;
            int n=(int)((mode==3?70:mode==2?52:mode==4?9:23)*ArtParticles*FineDensity);
            float x0=center.x-15f,z0=center.z-9f;
            if(mode==3)
            {
                float flare=.96f-Mathf.Abs((tick%811u)/(float)MatchMotion.TickRate-12.4f)*5.5f;
                if(flare>0)
                {
                    var top=center+rayRight*5f+rayUp*6.6f;
                    var flash=new Color(.65f,.79f,1f,flare*amount*.43f);
                    for(int j=0;j<5;j++)
                    {
                        var next=top-rayUp*.52f+rayRight*(j%2==0?-.41f:.28f);
                        Filament(top,next,flash,.083f-.011f*j,.069f-.011f*j);
                        top=next;
                    }
                }
            }
            if(mode==4 || mode==2 || mode==3)
            {
                for(int pond=0;pond<2;pond++)
                {
                    var bank=pond==0?new Vector3(jadePools.x,.08f,jadePools.y):
                        new Vector3(jadePools.z,.08f,jadePools.w);
                    if(!InShot(bank))continue;
                    for(int j=0;j<4 && roomForLight;j++)
                    {
                        float u=Mathf.Repeat(j*.25f+t*(mode==4?.064f:1.72f),1f);
                        var foot=bank+Heading17(2.4f*j)*(1f+.45f*(j%3));
                        float fade=4f*u*(1f-u)*amount;
                        if(mode==4)
                        {
                            foot+=rayRight*(u*2f-1f)+Vector3.up*.29f;
                            var dx=rayRight*2.7f;var dy=rayUp*.42f;
                            var fog=new Color(.69f,.84f,.92f,.16f*fade);
                            LightQuad(foot-dx-dy,foot-dx+dy,foot+dx+dy,foot+dx-dy,fog,fog,2);
                        }
                        else Ripple(foot,.11f+.64f*u,new Color(.61f,.84f,.98f,.54f*fade));
                    }
                }
            }
            for(int i=0;i<n && roomForLight;i++)
            {
                float a=i*19.317f,b=i*8.944f;
                bool rain=mode==2||mode==3;
                float age=Mathf.Repeat(i*.2791f+t*(rain?1.26f:mode==4?.084f:.23f),1f);
                float gust=mode==3?.88f+.26f*Mathf.Sin(t*3.4f):0f;
                float drift=rain?-(1.34f+gust)*Mathf.Min(.70f,age):.47f*t;
                var p=new Vector3(x0+Mathf.Repeat(a+drift-x0,30f),.055f,z0+Mathf.Repeat(b-z0,18f));
                if(rain)
                {
                    if(age>.70f)
                    {
                        float spread=(age-.70f)/.30f;
                        Ripple(p,.04f+.38f*spread,new Color(.53f,.79f,.91f,(1f-spread)*.43f*amount));
                        continue;
                    }
                    p.y+=6f*(.70f-age);
                    Filament(p,p+new Vector3(.076f+.16f*gust,.45f,.023f),new Color(.68f,.82f,.95f,.48f*amount),.022f,.008f);
                    continue;
                }
                float lit=4f*age*(1f-age)*amount;
                p.y+=.36f+Mathf.Sin(t*.9f+i)*.15f;
                if(mode==4)
                {
                    var dx=rayRight*3.4f;
                    var dy=rayUp*.61f;
                    Color fog=new Color(.70f,.80f,.91f,lit*.13f);
                    LightQuad(p-dx-dy,p-dx+dy,p+dx+dy,p+dx-dy,fog,fog,2);
                }
                else if(mode==5)
                {
                    p.y+=3.8f*(1f-age);
                    p.z+=.39f*Mathf.Sin(i+t*2.7f);
                    var blade=rayUp*(.11f*Mathf.Sin(t*5f+i))+rayRight*.063f;
                    Shard(p,blade,.074f,new Color(1f,.48f,.073f,.88f*lit));
                }
                else
                {
                    p.y+=age*1.7f;
                    Spark(p,mode==6?new Color(.56f,1f,.79f,lit):new Color(1f,.91f,.64f,.48f*lit),
                        mode==6?.115f:.073f);
                }
            }
        }

        // Limited ring of short-lived marks at already witnessed impacts.
        // Never attach one to a moving actor. A lost line of sight expires
        // the mark even when the owner remains visible.
        private struct Scorch
        {
            internal uint Tick;
            internal Vector3 Point;
            internal int Style;
        }
        private readonly Scorch[] scorch=new Scorch[16];
        private int scarCursor;
        private OfflineSkirmish marksOwner;
        private uint marksTick;

        private void MarkImpact(Vector3 at,string clip,float age,uint tick)
        {
            if(age>5 || !RichLight || CrowdedFight || !ArtMotion || fineLevels[2]==0)return;
            int kind=clip switch
            {
                "hammer" or "anvil" or "quake" or "ram" or "stone_skin"=>1,
                "bolt" or "chain" or "field"=>2,
                "star" or "black_hole" or "weave"=>3,
                "wolf_leap"=>5,
                "bite" or "poison_thorn" or "mire" or "binds"=>4,
                _=>0
            };
            if(kind==0)return;
            for(int i=0;i<scorch.Length;i++)
                if(scorch[i].Style!=0 && tick>=scorch[i].Tick && tick-scorch[i].Tick<10 &&
                    (scorch[i].Point-at).sqrMagnitude<.49f)return;
            scorch[scarCursor]=new Scorch{Tick=tick,Point=at,Style=kind};
            scarCursor=(scarCursor+1)%scorch.Length;
        }

        // Visibility can vanish for one tick between two rendered frames.
        // Expire the mark then, so regaining vision never resurrects a trace.
        private void RefreshRelics(uint tick)
        {
            if(marksOwner!=sim || tick<marksTick || tick-marksTick>1)
            {
                marksOwner=sim;scarCursor=0;ForgetPairs();
                System.Array.Clear(scorch,0,scorch.Length);
            }
            else if(tick==marksTick)return;
            marksTick=tick;
            for(int i=0;i<scorch.Length;i++)
            {
                ref var mark=ref scorch[i];
                if(mark.Style==0)continue;
                if(tick<mark.Tick || tick-mark.Tick>MatchMotion.TickRate*3 ||
                    (sim.UsesTeamVision&&!sim.CanSeePoint(sim.LocalTeam,new N2(mark.Point.x,mark.Point.z))))
                    mark=default;
            }
        }

        private void Relics(uint tick)
        {
            if(!RichLight || CrowdedFight || !ArtMotion)return;
            uint newest=0;
            Vector4 ember=default;
            for(int i=0;i<scorch.Length;i++)
            {
                ref var mark=ref scorch[i];
                if(mark.Style==0)continue;
                var p=mark.Point;
                if(!MotifRoom)break;
                if(!InShot(p))continue;
                float t=(tick-mark.Tick)/(3f*MatchMotion.TickRate);
                Color tint=mark.Style switch
                {
                    1=>new Color(.91f,.53f,.21f),
                    2=>new Color(.25f,.73f,1f),
                    3=>new Color(.83f,.41f,1f),
                    _=>new Color(.74f,.91f,.32f)
                };
                if(mark.Style==2 && mark.Tick>=newest)
                {
                    newest=mark.Tick;
                    ember=new Vector4(p.x,p.z,1f-t,1f);
                    tint=Color.Lerp(new Color(.16f,.08f,.041f),new Color(1f,.39f,.075f),Mathf.Clamp01(1-5*t));
                }
                tint.a=(1f-t)*.58f;
                p.y=.054f;
                if(mark.Style==5)
                {
                    for(int s=-1;s<=1;s+=2)
                    {
                        var pad=p+new Vector3(s*.23f,0,s*.14f);
                        GroundLight(pad,tint,.24f,.84f);
                        for(int k=-1;k<=1;k++)
                            GroundLight(pad+new Vector3(k*.12f,0,.19f-.04f*Mathf.Abs(k)),tint,.082f,.76f);
                    }
                }
                else GroundLight(p,tint,mark.Style==1?1.4f:1f,.78f,mark.Style==3?Accent.Spiral:Accent.Fault,i*.87f);
                if(t>.42f)continue;
                float u=t/.42f;
                for(int j=0;j<3;j++)
                {
                    float a=2.0944f*j+i;
                    var offset=Heading17(a+(mark.Style==3?u*3f:0f));
                    var bit=p+offset*(mark.Style==3?1.1f-u:.23f+u*.88f)+Vector3.up*(u*(1f-u)*2.56f);
                    tint.a=.86f*(1f-u);
                    Motif(bit,mark.Style==3||mark.Style==4?Cut.Petal:mark.Style==2?Cut.Bolt:Cut.Flint,tint,
                        .22f-.13f*u,a+4f*u);
                }
            }
            Shader.SetGlobalVector(EmberId,ember);
        }

        private void MasteryGlimmer(OfflineSkirmish.SkillVisualCue cue,Vector3 p,float age)
        {
            if(epochBattleArt==null || ReadOnlyView || cue.Owner!=playerIndex || !RichLight ||
                age>12f || CrowdedFight || !ArtMotion || !MotifRoom)return;
            float t=age/12f;
            bool iron=epochBattleArt=="granit",star=epochBattleArt=="asteria";
            if(!InShot(p))return;
            Color tint=MasterworkTint(epochBattleArt);
            tint.a=.88f*(1f-t*t);
            float theta=cue.Slot*.73f+t*(iron?1f:star?4f:-3f);
            if(cue.Kind==FlashKind.Cast)p+=Vector3.up*.39f;
            if(star && cue.Slot==3 && cue.Kind==FlashKind.Zone)
            {
                // Eclipse on the witnessed centre only. The true field edge is
                // still rendered independently and is never enlarged here.
                Motif(p,Cut.Eclipse,tint,.78f+.34f*t,theta);
                Motif(p,Cut.Corona,Color.Lerp(tint,new Color(1f,.88f,.58f,tint.a),.5f),
                    .71f+.43f*t,-theta);
            }
            int n=cue.Slot==3?5:3;
            for(int j=0;j<n && MotifRoom;j++)
            {
                float a=theta+6.283185f*j/n;
                var axis=rayRight*Mathf.Cos(a)+rayUp*Mathf.Sin(a);
                Cut brush=MasterworkCut(epochBattleArt,cue.Slot);
                Motif(p+axis*(.18f+.53f*t),brush,tint,.24f+.08f*cue.Slot,a);
            }
        }
    }
}
