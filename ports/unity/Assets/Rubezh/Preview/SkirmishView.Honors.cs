using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private GameObject honorsCourt;
        private Mesh honorsArchitecture;
        private int honorsSlot,honorsItem,honorsRank=1,honorsGame;
        private readonly int[] honorWings={-1,-1};
        private readonly List<MasteryJournal.Score> honorWins=new List<MasteryJournal.Score>();
        private static readonly Vector3[] Exhibits=
        {
            new Vector3(0,1.56f,0),new Vector3(-2.01f,1.17f,-.3f),new Vector3(2.01f,1.17f,-.3f),
            new Vector3(-1.68f,2.77f,1.3f),new Vector3(1.68f,2.77f,1.3f),
            new Vector3(-.98f,.7f,-1.06f),new Vector3(.98f,.7f,-1.06f)
        };
        // One indexed room mesh, one material and up to three shared hero rigs.
        // Never create a collider or simulation entity for an exhibit.
        private sealed class CourtCarving
        {
            private readonly List<Vector3> v=new List<Vector3>(6000);
            private readonly List<Color> c=new List<Color>(6000);
            private readonly List<int> t=new List<int>(9000);
            private static readonly Vector3 X=Vector3.right,Y=Vector3.up,Z=Vector3.forward;
            private static readonly Color slate=new Color(.074f,.14f,.2f,.34f),deep=new Color(.02f,.048f,.1f,.12f),
                blue=new Color(.068f,.28f,.33f,.54f),jade=new Color(.08f,.52f,.47f,.59f),bronze=new Color(.43f,.24f,.1f,.67f),
                gold=new Color(.99f,.69f,.28f,.72f),lamp=new Color(.51f,.98f,.89f,1f),paper=new Color(.98f,.86f,.59f,.27f);
            private void Side(Vector3 a,Vector3 b,Vector3 d,Vector3 e,Color tint)
            {
                int i=v.Count;
                v.Add(a);v.Add(b);v.Add(d);v.Add(e);
                for(int j=0;j<4;j++)c.Add(tint);
                t.Add(i);t.Add(i+1);t.Add(i+2);t.Add(i);t.Add(i+2);t.Add(i+3);
            }
            private void Beam(Vector3 a,Vector3 b,float r,float end,Color tint,int n=8)
            {
                Vector3 axis=(b-a).normalized;
                Vector3 u=Vector3.Cross(axis,Mathf.Abs(axis.y)>.94f?X:Y).normalized;
                Vector3 w=Vector3.Cross(axis,u);
                Vector3 prev=u;
                for(int j=1;j<=n;j++)
                {
                    float angle=j*2f*Mathf.PI/n;
                    Vector3 q=u*Mathf.Cos(angle)+w*Mathf.Sin(angle);
                    Side(a+r*prev,a+r*q,b+end*q,b+end*prev,tint);
                    prev=q;
                }
            }
            private void Coin(Vector3 p,float radius,Color tint)
            {
                Beam(p-Y*radius,p,radius*.035f,radius*.66f,tint,6);
                Beam(p,p+Y*radius,radius*.66f,radius*.035f,tint,6);
            }
            private void Arc(Vector3 p,Vector3 u,Vector3 w,float radius,float thickness,Color tint,float span=360f)
            {
                Vector3 prev=p+radius*u;
                int steps=Mathf.CeilToInt(span/12f);
                for(int i=1;i<=steps;i++)
                {
                    float a=span*Mathf.Deg2Rad*i/steps;
                    var point=p+radius*(u*Mathf.Cos(a)+w*Mathf.Sin(a));
                    Beam(prev,point,thickness,thickness,tint,4);
                    prev=point;
                }
            }
            private void Dais(Vector3 p,float radius,float h,bool earned)
            {
                Beam(p,p+Y*h,radius,radius*.78f,slate,12);
                Beam(p+Y*h,p+Y*(h+.034f),radius*.78f,.001f,earned?jade:blue,12);
                for(int j=0;j<3;j++)
                {
                    float a=j*.45f;
                    var basePt=p+Y*h*a;
                    float r=radius*(1.015f-.21f*a);
                    Beam(basePt,basePt+Y*.036f,r,r,earned?gold:bronze,12);
                }
            }
            private void Standard(int sign,Color tint,int level)
            {
                var a=new Vector3(1.68f*sign,3.8f,1.3f);
                Beam(a-X*.67f,a+X*.67f,.034f,.034f,gold);
                for(int j=0;j<10;j++)
                {
                    Vector3 Edge(int index,bool bottom)
                    {
                        float f=index*.1f;
                        return a+X*(f-.5f)+Z*(.07f*Mathf.Sin(3.14f*f*4))-
                            Y*(bottom?1.69f-.57f*Mathf.Abs(f-.5f):0);
                    }
                    Side(Edge(j,false),Edge(j+1,false),Edge(j+1,true),Edge(j,true),j==0||j==9?gold:tint);
                }
                var jewel=a-Y*.78f-Z*.09f;
                Arc(jewel,X,Y,.29f,.015f,bronze);
                Coin(jewel,.19f,level>0?lamp:slate);
                for(int i=0;i<level;i++)Coin(jewel+X*((i-(level-1)*.5f)*.104f)-Y*.48f,.048f,gold);
            }
            private void Weapon(string id,Vector3 p,bool earned)
            {
                Color metal=earned?gold:bronze,light=earned?lamp:blue;
                if(id is "strizh" or "veya")
                {
                    Arc(p,-Y,X,.51f,.042f,metal,180);
                    Beam(p-Y*.51f,p+Y*.51f,.008f,.008f,paper);
                    Beam(p-X*.35f,p+X*.54f,.017f,.017f,metal);
                    Beam(p+X*.44f,p+X*.64f,.075f,.002f,light);
                }
                else if(id is "mgla" or "klin" or "lada")
                {
                    for(int i=-1;i<=1;i+=2)
                    {
                        Vector3 d=(Y+.51f*i*X).normalized;
                        Beam(p-d*.52f,p-d*.22f,.032f,.037f,bronze);
                        Beam(p-d*.22f,p+d*.55f,.09f,.004f,metal,5);
                        Coin(p-d*.22f,.068f,light);
                    }
                }
                else if(id=="ratibor")
                {
                    Arc(p,X,Y,.42f,.055f,metal);
                    Beam(p+Z*.09f,p-Z*.06f,.42f,.01f,blue,12);
                    Coin(p-Z*.085f,.25f,light);
                }
                else
                {
                    Beam(p-Y*.5f,p+Y*.26f,.049f,.03f,metal);
                    var top=p+Y*.24f;
                    if(id=="gorn")Beam(top-X*.37f,top+X*.37f,.155f,.155f,metal,6);
                    else if(id=="granit")
                    {
                        Arc(top,X,-Y,.27f,.048f,metal,219f);
                        Beam(top+X*.27f,top+X*.27f+Y*.23f,.077f,.002f,metal);
                    }
                    else Arc(top,X,Y,.24f,.036f,metal);
                    Coin(top-Z*.13f,.145f,light);
                }
            }
            internal Mesh Build(MasteryJournal.Card hero,int badges,int wins)
            {
                Side(new Vector3(-14,0,-6),new Vector3(-14,0,6),new Vector3(14,0,6),new Vector3(14,0,-6),slate);
                Side(new Vector3(-18,0,5),new Vector3(-18,11,5),new Vector3(18,11,5),new Vector3(18,0,5),deep);
                for(int i=-7;i<=7;i++)
                {
                    float x=i*1.52f;
                    var p=new Vector3(x,0,4.35f);
                    Beam(p,p+Y*5,.22f,.15f,blue);
                    for(int j=0;j<4;j++)Beam(p+Y*(.3f+j*1.36f),p+Y*(.39f+j*1.36f),.25f,.2f,bronze);
                    Beam(p+Y*3.1f,p+Y*4f+X*.76f,.075f,.1f,jade);
                    Beam(p+Y*3.1f,p+Y*4f-X*.76f,.075f,.1f,jade);
                    Coin(p+X*.76f+Y*3.42f,.18f,lamp);
                    Beam(new Vector3(x,.007f,-5),p,.009f,.009f,bronze,4);
                }
                for(int i=-3;i<5;i++)Beam(new Vector3(-11,.008f,i),new Vector3(11,.008f,i),.009f,.009f,bronze,4);
                var iris=new Vector3(0,1.98f,3.84f);
                for(int i=0;i<4;i++)Arc(iris,X,Y,1.73f-i*.11f,.016f,i==0?lamp:bronze);
                for(int i=0;i<24;i++)
                {
                    var q=Quaternion.AngleAxis(15*i,Z)*Y;
                    Beam(iris+q*1.54f,iris+q*(i%2==0?1.97f:1.75f),.068f,.001f,gold,5);
                }
                Dais(Vector3.zero,1.32f,.46f,hero.Rank>=2);
                Arc(Y*.026f,X,Z,1.58f,.02f,hero.Rank>=4?lamp:bronze);
                for(int sign=-1;sign<=1;sign+=2)
                {
                    Dais(new Vector3(3.10f*sign,0,1.52f),.76f,.83f,true);
                    Dais(new Vector3(sign*2.01f,0,-.3f),.64f,.68f,sign<0?wins>0:hero.Games>0);
                    Dais(new Vector3(sign*.98f,0,-1.06f),.46f,.49f,sign<0?hero.Games>0:wins>0);
                    Standard(sign,sign<0?badges>0?jade:slate:hero.Rank==7?new Color(.49f,.2f,.68f,.4f):blue,
                        sign<0?Math.Min(badges,7):hero.Rank);
                }
                Vector3 cup=Exhibits[1];
                Color trophy=wins>0?gold:bronze;
                Beam(cup-Y*.44f,cup-Y*.37f,.27f,.088f,trophy);
                Beam(cup-Y*.37f,cup-Y*.13f,.084f,.063f,trophy);
                Beam(cup-Y*.13f,cup+Y*.28f,.075f,.31f,trophy,12);
                Arc(cup+Y*.28f,X,Z,.305f,.028f,trophy);
                Coin(cup+Y*.34f,.15f,wins>0?lamp:blue);
                for(int s=-1;s<=1;s+=2)Arc(cup+X*s*.26f+Y*.08f,-Y,X*s,.17f,.03f,trophy,180);
                Weapon(hero.Hero,Exhibits[2],hero.Rank>=3);
                for(int s=-1;s<=1;s+=2)
                {
                    var p=Exhibits[5]-Y*.045f;
                    var edge=X*.32f*s+Y*.085f;
                    Side(p-Z*.22f,p+Z*.22f,p+edge+Z*.22f,p+edge-Z*.22f,paper);
                    for(int i=0;i<4;i++)Beam(p+edge*.18f+Y*.01f+Z*(.16f-i*.09f),p+edge*.85f+Y*.01f+Z*(.16f-i*.09f),.01f,.01f,bronze,4);
                }
                Coin(Exhibits[6]+Y*.16f,.34f,wins>0?lamp:blue);
                var mesh=new Mesh{name="Hall of Jade · "+hero.Hero};
                mesh.SetVertices(v);mesh.SetColors(c);mesh.SetTriangles(t,0,true);mesh.RecalculateNormals();
                return mesh;
            }
        }

        private void OpenHonorsCourt(int slot)
        {
            if(honorsCourt!=null)CloseHonorsCourt(false);
            // The daily challenge may feature a different hero from the journal.
            journalHero=Math.Max(0,Array.IndexOf(selectorSlots,slot));
            honorsSlot=slot;honorsItem=honorsGame=0;
            ClearGuest();
            if(lobbyActor!=null)lobbyActor.SetActive(false);
            var card=Journal.For(heroKits[slot].id);
            honorsRank=card.Rank;
            int wins=0;
            foreach(var h in Journal.Heroes)wins+=h.Wins;
            honorWins.Clear();
            for(int i=Journal.Recent.Count-1;i>=0;i--)
                if(Journal.Recent[i].Won>0)honorWins.Add(Journal.Recent[i]);
            honorWins.Sort((a,b)=>b.Damage.CompareTo(a.Damage));
            if(honorWins.Count>5)honorWins.RemoveRange(5,honorWins.Count-5);
            honorsCourt=new GameObject("Hall of Jade");
            honorsCourt.transform.SetParent(transform,false);
            honorsCourt.transform.position=new Vector3(0,150,0);
            honorsArchitecture=new CourtCarving().Build(card,Journal.Badges,wins);
            honorsCourt.AddComponent<MeshFilter>().sharedMesh=honorsArchitecture;
            var shell=honorsCourt.AddComponent<MeshRenderer>();
            shell.sharedMaterial=fineryMaterial;
            shell.shadowCastingMode=ShadowCastingMode.Off;
            shell.receiveShadows=false;
            honorsStatue=Statue(slot,new Vector3(0,.5f,0),1.02f,card.Xp>0);
            for(int j=0;j<2;j++)
            {
                int sign=j*2-1;
                honorWings[j]=-1;
                for(int k=1;k<selectorSlots.Length;k++)
                {
                    int next=selectorSlots[(journalHero+sign*k+selectorSlots.Length)%selectorSlots.Length];
                    if(next==slot||j==1&&next==honorWings[0]||Journal.For(heroKits[next].id).Rank<2)continue;
                    honorWings[j]=next;
                    Statue(next,new Vector3(3.1f*sign,.87f,1.52f),.84f,true);
                    break;
                }
            }
            FrameHonors();
        }
        private GameObject honorsStatue;
        private GameObject Statue(int slot,Vector3 at,float scale,bool earned)
        {
            var actor=Instantiate(avatars[slot],honorsCourt.transform);
            actor.transform.localPosition=at;
            actor.transform.localRotation=Quaternion.Euler(0,180+at.x*7,0);
            actor.transform.localScale*=scale*(heroKits[slot].id=="ratibor"?.92f:1f);
            DressPortrait(actor,slot,false);
            DressUnlocked(actor,slot);
            var animation=actor.GetComponentInChildren<Animation>(true);
            if(animation!=null&&animation.GetClip("idle")!=null)
            {
                animation.Play("idle");animation["idle"].normalizedTime=.17f;animation.Sample();animation.enabled=false;
            }
            foreach(var lod in actor.GetComponentsInChildren<LODGroup>(true))lod.ForceLOD(at.x==0?0:-1);
            foreach(var skin in actor.GetComponentsInChildren<Renderer>(true))
            {
                skin.shadowCastingMode=ShadowCastingMode.Off;
                if(earned||brushVeilMaterial==null)continue;
                var mats=skin.sharedMaterials;
                for(int i=0;i<mats.Length;i++)mats[i]=brushVeilMaterial;
                skin.sharedMaterials=mats;
            }
            return actor;
        }
        private void FrameHonors()
        {
            var origin=honorsCourt.transform.position;
            float depth=Mathf.Max(6.7f,9f/Mathf.Max(1f,battleCamera.aspect));
            var eye=new Vector3(0,2.5f,-depth);
            battleCamera.transform.SetPositionAndRotation(origin+eye,Quaternion.LookRotation(Vector3.up*1.19f-eye));
            battleCamera.fieldOfView=39f;
        }
        private bool UpdateHonorsCourt()
        {
            if(honorsCourt==null)return false;
            if(Input.GetKeyDown(KeyCode.Escape)){CloseHonorsCourt(true);return true;}
            FrameHonors();
            if(ArtMotion&&honorsStatue!=null)
                honorsStatue.transform.localRotation=Quaternion.Euler(0,180+Mathf.Sin(Time.unscaledTime*.42f)*12f,0);
            return true;
        }
        private void CloseHonorsCourt(bool returnToLobby)
        {
            if(honorsCourt==null)return;
            honorsCourt.SetActive(false);Destroy(honorsCourt);honorsCourt=null;
            if(honorsArchitecture!=null){Destroy(honorsArchitecture);honorsArchitecture=null;}
            if(returnToLobby)
            {
                if(lobbyActor!=null)lobbyActor.SetActive(true);
                FrameCourt(false);FramePanorama();
            }
        }
        private void DrawHonorsCourt()
        {
            var safe=BattleHud.SafeArea;
            float s=Scale;
            Rect A(float x,float y,float w,float h)=>new Rect(safe.center.x+(x-500)*s,safe.y+y*s,w*s,h*s);
            if(HomeButton(A(0,14,165,57),Label("HERO_SELECT_BACK"),19,s))
            {CloseHonorsCourt(true);return;}
            if(HomeButton(A(216,14,74,57),"‹",27,s))
            {OpenHonorsCourt(selectorSlots[(journalHero+selectorSlots.Length-1)%selectorSlots.Length]);return;}
            if(HomeButton(A(709,14,74,57),"›",27,s))
            {OpenHonorsCourt(selectorSlots[(journalHero+1)%selectorSlots.Length]);return;}
            var card=Journal.For(heroKits[honorsSlot].id);
            PickerText(A(292,8,413,37),MasterText("TAB5"),24,s,Sunlight,TextAnchor.MiddleCenter);
            PickerText(A(292,42,413,33),Label(heroStats[honorsSlot].name_key)+"   ·   "+Label("EP_RANK_"+card.Rank),
                18,s,LobbyCream,TextAnchor.MiddleCenter);
            if(HomeButton(A(825,14,175,57),MasterText("TAB3"),17,s))
            {CloseHonorsCourt(true);journalPage=3;return;}
            Rect Pin(Vector3 at,float width,float height)
            {
                var pt=battleCamera.WorldToScreenPoint(honorsCourt.transform.position+at);
                return new Rect(pt.x-width*.5f*s,Screen.height-pt.y-height*.5f*s,width*s,height*s);
            }
            for(int i=0;i<Exhibits.Length;i++)
            {
                var item=Pin(Exhibits[i],i==0?143:107,i==0?211:107);
                if(HomeHit(item))honorsItem=i;
                Emblem(BattleHud.Centered(new Vector2(item.center.x,item.yMax-7*s),i==honorsItem?30*s:19*s),
                    i==honorsItem?HomeIcon.Diamond:HomeIcon.Crest);
            }
            for(int i=0;i<2;i++)
                if(honorWings[i]>=0&&HomeHit(Pin(new Vector3((i*2-1)*3.1f,1.67f,1.52f),107,156)))
                {OpenHonorsCourt(honorWings[i]);return;}
            int wins=0;
            foreach(var h in Journal.Heroes)wins+=h.Wins;
            string info=honorsItem switch
            {
                0=>MasterText("RANK"+honorsRank)+"   ·   "+MasteryJournal.Card.Ranks[honorsRank-1]+" XP",
                1=>MasterText("WINS")+"  "+wins,
                2=>MasterText("RANK3")+"   ·   "+MasteryJournal.Card.Ranks[2]+" XP",
                3=>MasterText("TAB3")+"  "+Journal.Badges+" / "+MasteryJournal.TotalBadges,
                4=>Label("EP_"+card.Hero)+"   ·   "+(card.Rank==7?Label("EP_EARNED"):Label("EP_LOCK")),
                5=>MasterText("BEST")+"   "+card.BestKills+" / "+card.BestAssists+"    ·    "+Label("UNITY_END_DAMAGE")+" "+card.BestDamage,
                _=>MasterText("NOWINS")
            };
            if(honorsItem==6&&honorWins.Count>0)
            {
                var game=honorWins[honorsGame];
                info=(honorsGame+1)+" / "+honorWins.Count+"   ·   "+Label(heroStats[MasterSlot(game.Hero)].name_key)+
                    "  "+game.Kills+"/"+game.Deaths+"/"+game.Assists+"   ·   "+Label("UNITY_END_DAMAGE")+" "+game.Damage;
            }
            var lower=new Rect(safe.center.x-491*s,safe.yMax-160*s,982*s,143*s);
            BattleHud.Fill(lower,new Color(.017f,.042f,.08f,.91f));
            Rect B(float x,float y,float w,float h)=>new Rect(lower.x+x*s,lower.y+y*s,w*s,h*s);
            PickerText(B(88,5,806,37),MasterText("EXHIBIT"+honorsItem),22,s,Sunlight,TextAnchor.MiddleCenter);
            PickerText(B(78,39,826,40),info,19,s,LobbyCream,TextAnchor.MiddleCenter);
            if(honorsItem==6&&honorWins.Count>1)
            {
                if(HomeButton(B(10,8,65,58),"‹",23,s))honorsGame=(honorsGame+honorWins.Count-1)%honorWins.Count;
                if(HomeButton(B(906,8,65,58),"›",23,s))honorsGame=(honorsGame+1)%honorWins.Count;
            }
            for(int i=1;i<=7;i++)
            {
                var button=B(12+(i-1)*137,84,132,51);
                if(PickerTab(button,(card.Rank>=i?"◆ ":"◇ ")+Label("EP_RANK_"+i),s,honorsItem==0&&honorsRank==i))
                {honorsRank=i;honorsItem=0;}
            }
        }
    }
}
