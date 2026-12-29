using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private HeroCatalog.Vista venue;
        private Vector2 inspectionOrigin;
        private float inspectionSince,entryAt,previewAt;
        private bool canPreview;
        private string previewClip;
        private int tapClip;

        private void BeginTurn(int id,Vector2 point,Rect bounds,Rect exclude)
        {
            if(!lobbyOrbit.Begin(id,point.x,bounds.width,bounds.Contains(point) && !exclude.Contains(point)))return;
            inspectionOrigin=point;
            inspectionSince=Time.unscaledTime;
            canPreview=Input.touchCount<2;
        }

        private void Turn(int id,Vector2 point,bool release)
        {
            if(!lobbyOrbit.Owns(id))return;
            float threshold=Mathf.Max(6f,12f*Screen.height/720f);
            if(Input.touchCount>1 || (point-inspectionOrigin).sqrMagnitude>threshold*threshold)canPreview=false;
            lobbyOrbit.Move(id,point.x);
            if(!release)return;
            lobbyOrbit.End(id);
            if(!canPreview || Time.unscaledTime-inspectionSince>.32f || lobbyActor==null)return;
            // Do not turn blank areas or cards inside the orbit strip into buttons.
            var pin=battleCamera.WorldToScreenPoint(lobbyActor.transform.position+Vector3.up*1.06f);
            var delta=point-new Vector2(pin.x,Screen.height-pin.y);
            if(pin.z<=0 || Mathf.Abs(delta.x)>Screen.height*.175f || Mathf.Abs(delta.y)>Screen.height*.36f)return;
            PreviewAbility(tapClip);
            tapClip=(tapClip+1)%3;
        }

        // Reuse the fight's one dynamic mesh. No per-particle game objects,
        // new lights or additional texture sheets are needed in the lobby.
        private void DrawCourtArt()
        {
            if(projectedQa!=null || sim!=null || academy!=null || lobbyActor==null ||
                !lobbyActor.activeInHierarchy || battleCamera==null || jadeRadiance==null ||
                planOpen || historyOpen || positionsOpen || lobbyModes || lobbyDiagnostics ||
                lobbySkillOpen || lobbyAttributesOpen)return;
            float now=epochPage==EpochPage.Photo && photoFreeze ? photoTime : Time.unscaledTime;
            bool casting=showcasedSkill>=0 && previewClip!=null && now-previewAt<1.6f;
            if(!ArtMotion && !casting)return;
            rayVertices.Clear();rayColors.Clear();rayCoords.Clear();rayIndices.Clear();
            var lens=battleCamera.transform;
            rayRight=lens.right;rayUp=lens.up;rayEye=lens.forward;
            SetDensity(0,0);
            quadLimit=96;motifCount=0;accentCount=0;
            float particleTime=epochPage==EpochPage.Photo?now-photoPaused:now;
            var pivot=lobbyActor.transform.position;
            var theme=venue switch
            {
                HeroCatalog.Vista.Forge=>new Color(1,.40f,.09f,.69f),
                HeroCatalog.Vista.Moon=>new Color(.57f,.69f,1,.62f),
                HeroCatalog.Vista.Lotus=>new Color(.36f,.99f,.72f,.62f),
                _=>new Color(1,.79f,.39f,.55f)
            };
            float arrive=1f-Mathf.Clamp01((now-entryAt)/1.07f);
            if(ArtMotion)
            {
                int count=Mathf.RoundToInt(48*ArtParticles*FineDensity);
                float rate=venue==HeroCatalog.Vista.Forge?.29f:venue==HeroCatalog.Vista.Moon?.075f:.13f;
                for(int i=0;i<count;i++)
                {
                    float t=Mathf.Repeat(i*.618034f+particleTime*rate*(1f+(i%5)*.084f),1);
                    float side=(i&1)==0?1:-1;
                    float x=side*(.66f+(i%9)*.18f+.22f*Mathf.Sin(6*t+i));
                    float y=venue==HeroCatalog.Vista.Lotus?3.5f*(1-t):3.5f*t;
                    var point=pivot+rayRight*x+Vector3.up*y+rayEye*(.6f+.35f*(i%4));
                    var glow=theme;
                    glow.a*=Mathf.Sin(t*Mathf.PI)*(.67f+.32f*Mathf.Sin(i+particleTime*2));
                    float radius=.018f+.007f*(i%4);
                    if(venue==HeroCatalog.Vista.Lotus && i%4==0)
                        Motif(point,ArenaSkillLight.Cut.Plume,new Color(1,.62f,.72f,glow.a),radius*2.9f,i+4*t);
                    else Spark(point,glow,radius,venue==HeroCatalog.Vista.Forge?1.87f:1f);
                }
                if(arrive>0)
                {
                    var color=theme;color.a*=arrive;
                    for(int i=0;i<16;i++)
                    {
                        var dir=Heading17(2*Mathf.PI*i/16f);
                        var p=pivot+dir*(.79f+.46f*(1-arrive));
                        Spark(p+Vector3.up*((1f-arrive)*(.4f+.17f*(i%5))),color,.058f,2.4f);
                    }
                }
            }
            if(casting)
            {
                var art=ArenaSkillLight.For(previewClip);
                float age=(now-previewAt)*art.Duration/1.12f;
                if(art.Valid && age<art.Duration)
                {
                    Vector3 pin=pivot+Vector3.up*.90f+lobbyActor.transform.right*.46f-rayEye*.19f;
                    if(EpochWears(EpochHero))
                    {
                        theme=MasterworkTint(EpochHero);
                        var mark=MasterworkCut(EpochHero,showcasedSkill+1);
                        float cycle=age/art.Duration;
                        for(int j=0;j<3 && MotifRoom;j++)
                        {
                            float angle=j*2.0944f+cycle*art.Spin;
                            var axis=rayRight*Mathf.Cos(angle)+rayUp*Mathf.Sin(angle);
                            Motif(pin+axis*(.17f+.29f*cycle),mark,theme,.22f+.12f*cycle,angle);
                        }
                    }
                    LaunchLight(pin,previewClip,theme,age);
                    float strength=art.Intensity(age);
                    var ink=Inlay(art,theme,.67f);ink.a=.52f*strength;
                    Motif(pivot+Vector3.up*.055f,art.Edge,ink,1.22f,art.Tilt+age*.092f,true);
                }
            }
            if(rayVertices.Count==0)return;
            if(raysMesh==null){raysMesh=new Mesh{name="Jade sparks and light"};raysMesh.MarkDynamic();}
            raysMesh.Clear();
            raysMesh.SetVertices(rayVertices);raysMesh.SetColors(rayColors);raysMesh.SetUVs(0,rayCoords);
            raysMesh.SetTriangles(rayIndices,0,true);
            Graphics.DrawMesh(raysMesh,Matrix4x4.identity,jadeRadiance,0,battleCamera,0,null,
                ShadowCastingMode.Off,false,null,LightProbeUsage.Off);
        }
    }
}
