using System;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private enum EpochPage { Closed, Hall, Master, Photo, Layout }
        private EpochPage epochPage;
        private HeroCatalog.Vista photoCourt,photoLight;
        private bool photoFreeze,photoTall,photoHidden;
        private float photoTime,photoZoom,photoYaw,photoPaused;
        private int photoPose,photoFocus;
        private Transform photoBone;
        private GameObject focusActor;
        private static readonly string[] FocusKeys={"EART_BODY","EART_FACE","EART_WEAPON"};
        private static readonly string[] PhotoPoses={"EP_POSE","EART_WIN","UNITY_LIVE_ATTACK","EART_RUN"};
        private float PhotoAspect=>photoTall?9f/16:16f/9;
        private void PlaceStudioCamera()
        {
            FrameCourt(false);
            if(battleCamera==null || lobbyActor==null || photoFocus==0)return;
            if(focusActor!=lobbyActor)
            {
                focusActor=lobbyActor;
                photoBone=null;
                string joint=photoFocus==1?"Head":EpochHero switch
                {
                    "asteria"=>"crystal", "iskra"=>"Core", "ratibor"=>"shield",
                    "granit" or "veya"=>"Hand.L", "gorn"=>"Hammer", "strizh"=>"Bow",
                    "omela"=>"Seed", "tikhon"=>"Lantern", "lada" or "mgla"=>"Claw.R",
                    _=>"Hand.R"
                };
                var source=FinerySource(lobbyActor);
                if(source!=null)
                    foreach(var bone in source.bones)
                        if(bone!=null && string.Equals(bone.name,joint,StringComparison.OrdinalIgnoreCase))
                        {photoBone=bone;break;}
            }
            if(photoBone==null)return;
            var lens=battleCamera.transform;
            // Keep the posed joint on the optical axis. The turntable
            // remains free to show both sides of the equipped weapon.
            float focus=Mathf.SmoothStep(0f,1f,photoZoom);
            float distance=Mathf.Lerp(4.85f,photoFocus==1?1.98f:2.86f,focus);
            lens.position=photoBone.position-lens.forward*distance;
        }

        private void FrameStudio()
        {
            PlaceStudioCamera();
            if(battleCamera==null)return;
            var crop=ArenaArtPolicy.StudioCrop(battleCamera.aspect,PhotoAspect);
            battleCamera.fieldOfView=ArenaArtPolicy.StudioField(battleCamera.fieldOfView,crop.Height);
            FramePanorama();
        }
        private string fitting,photoResult;
        private int EpochSlot=>selectorSlots[lobbyChoice];
        private string EpochHero=>heroKits[EpochSlot].id;
        private string EpochText(string key)=>Label(key);
        private const string WearKey="Arena.mastery.attire.";
        private static bool HasAttire(string id)=>CostumeCell(id)>=0;
        private bool EpochWears(string hero)=>HasAttire(hero) && (fitting!=null && sim==null ?
            fitting==hero : PlayerPrefs.GetInt(WearKey+hero,0)==1 && EpochLevel(hero)>=7);

        private void EnterEpoch()
        {
            epochPage=EpochPage.Hall;lobbyOrbit.Cancel();inspectClose=false;
            inspection=0;FrameCourt(false);FramePanorama();
        }

        private void ExitEpoch()
        {
            journalHero=-1;
            bool redraw=fitting!=null || epochPage==EpochPage.Photo;
            epochPage=epochPage==EpochPage.Hall?EpochPage.Closed:EpochPage.Hall;
            fitting=null;photoFreeze=photoHidden=false;dragPart=-1;
            if(redraw && sim==null)PickLobbyHero(lobbyChoice);
            FrameCourt(false);FramePanorama();
        }

        private bool UpdateEpochWindow()
        {
            if(epochCard && championPanel)
            {
                if(Input.GetKeyDown(KeyCode.Escape)&&!savingChampion)ExitEpochCard();
                return true;
            }
            if(epochPage==EpochPage.Closed || sim!=null || academy!=null || practice!=null)return false;
            if(epochPage==EpochPage.Master && UpdateHonorsCourt())return true;
            if(Input.GetKeyDown(KeyCode.Escape))
            {
                if(photoHidden)photoHidden=false;
                else ExitEpoch();
                return true;
            }
            PlaceGuests();
            if(epochPage==EpochPage.Photo)
            {
                inspection=photoZoom;
                if(lobbyActor!=null)lobbyActor.transform.rotation=Quaternion.AngleAxis(photoYaw,Vector3.up)*lobbyDefaultRotation;
                FrameStudio();
                if(!photoFreeze && showcasedSkill>=0 && showcase!=null && !showcase.isPlaying)
                {showcase.Play("idle");showcasedSkill=-1;}
            }
            else
            {
                inspection=0;FrameCourt(false);FramePanorama();
                if(showcase!=null && !showcase.isPlaying){showcase.Play("idle");showcasedSkill=-1;}
            }
            return true;
        }

        private void DrawEpochWindow(Rect safe,float s)
        {
            if(epochPage==EpochPage.Master)
            {
                if(DrawEpochMastery(EpochSlot))
                    epochPage=sim==null && practice==null?EpochPage.Hall:EpochPage.Closed;
                return;
            }
            if(epochPage==EpochPage.Layout){EditDeck(safe,s);return;}
            if(epochPage==EpochPage.Photo){DrawPhoto(safe,s);return;}
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),lobbyMainShade,ScaleMode.StretchToFill);
            int level=EpochLevel(EpochHero);
            Rect Row(float y,float height)=>new Rect(safe.xMax-480*s,safe.center.y+(y-350)*s,452*s,height*s);
            if(Event.current.type==EventType.Repaint)
            {
                BattleHud.Fill(Row(15,668),new Color(.018f,.062f,.092f,.94f));
                BattleHud.Fill(Row(15,3),Sunlight);
                BattleHud.Fill(Row(680,3),Sunlight);
            }
            void Title(int y,int h,string t,int font,Color c)=>PickerText(Row(y,h),t,font,s,c,TextAnchor.MiddleCenter);
            Title(30,46,Label("EP_TITLE"),30,Sunlight);
            Title(83,43,selectorNames[lobbyChoice],29,LobbyCream);
            Title(130,38,Label("EP_RANK_"+level)+"    ·    "+level+" / 7",22,SeaGlass);
            for(int i=1;i<=7;i++)
            {
                Rect gem=Row(174,24);gem.x+= (89+i*34)*s;gem.width=24*s;
                if(i<=level)Emblem(gem,HomeIcon.Diamond);
                else BattleHud.Fill(BattleHud.Centered(gem.center,10*s),LobbyQuiet,true);
            }
            bool Button(int y,string key,HomeIcon icon,bool gold=false)
            {var r=Row(y,70);r.xMin+=17*s;r.xMax-=17*s;return HomeButton(r,Label(key),23,s,icon,gold);}
            if(Button(219,"EP_TRIALS",HomeIcon.Practice,true))
            {fitting=null;epochPage=EpochPage.Master;PickLobbyHero(lobbyChoice);return;}
            if(Button(301,"EP_PHOTO",HomeIcon.Heroes))
            {
                photoResult=null;photoCourt=photoLight=HeroCatalog.Court(EpochHero);
                photoYaw=photoZoom=photoPaused=0;photoPose=photoFocus=0;focusActor=null;photoHidden=photoFreeze=photoTall=false;
                epochPage=EpochPage.Photo;PickLobbyHero(lobbyChoice);return;
            }
            if(Button(383,"EP_HUD",HomeIcon.Settings))
            {StartDeckEditor();return;}
            if(HasAttire(EpochHero))
            {
                Title(462,43,Label("EP_"+EpochHero)+"    ·    "+(level<7?Label("EP_LOCK"):Label("EP_EARNED")),17,Sunlight);
                Rect a=Row(511,65);a.xMin+=17*s;a.width=205*s;
                bool worn=EpochWears(EpochHero);
                if(worn)DrawHeroPortrait(new Rect(safe.x+30*s,safe.y+34*s,170*s,136*s),EpochSlot,Sunlight);
                if(HomeButton(a,Label(worn?"EP_BASE":"EP_TRY"),19,s))
                {fitting=worn?"":EpochHero;PickLobbyHero(lobbyChoice);return;}
                a.x+=213*s;
                if(level>=7)
                {
                    bool equipped=PlayerPrefs.GetInt(WearKey+EpochHero,0)==1;
                    if(HomeButton(a,Label(equipped?"EP_REMOVE":"EP_EQUIP"),19,s,gold:!equipped))
                    {
                        PlayerPrefs.SetInt(WearKey+EpochHero,equipped?0:1);PlayerPrefs.Save();
                        fitting=null;PickLobbyHero(lobbyChoice);return;
                    }
                }
                else PickerText(a,Label("EP_PREVIEW"),17,s,LobbyQuiet,TextAnchor.MiddleCenter);
            }
            else
            {
                Title(468,46,Label("EP_REWARD"),20,Sunlight);
                Title(519,41,Label("EP_TRIO"),18,SeaGlass);
            }
            if(Button(595,"LEG_BACK",HomeIcon.None)){ExitEpoch();return;}
            float x=safe.x+30*s,w=Mathf.Min(492*s,Row(0,0).x-x-18*s);
            if(HomeButton(new Rect(x,safe.yMax-95*s,w*.22f,69*s),"‹",32,s)){CycleEpoch(-1);return;}
            PickerText(new Rect(x+w*.22f,safe.yMax-95*s,w*.56f,69*s),selectorNames[lobbyChoice],26,s,LobbyCream,TextAnchor.MiddleCenter);
            if(HomeButton(new Rect(x+w*.78f,safe.yMax-95*s,w*.22f,69*s),"›",32,s))CycleEpoch(1);
        }

        private void CycleEpoch(int delta)
        {
            fitting=null;photoFreeze=false;photoResult=null;photoPose=0;photoPaused=0;
            PickLobbyHero((lobbyChoice+delta+selectorSlots.Length)%selectorSlots.Length);
            if(epochPage==EpochPage.Photo)SetRiftLight(photoLight);
        }

        private void FreezePose(bool freeze)
        {
            if(showcase==null || photoFreeze==freeze)return;
            float now=Time.unscaledTime;
            if(freeze)photoTime=now;
            else
            {
                float duration=Mathf.Max(0,now-photoTime);
                photoPaused+=duration;
                previewAt+=duration;
            }
            photoFreeze=freeze;
            if(lobbyActor!=null)lobbyActor.GetComponent<HeroChoreography>()?.SetStudioFreeze(freeze);
            foreach(AnimationState state in showcase)state.speed=freeze?0f:1f;
        }

        private void SetPhotoPose(int pose)
        {
            if(showcase==null)return;
            string clip=pose==2?"attack":pose==3?"run":"idle";
            if(showcase.GetClip(clip)==null)return;
            FreezePose(false);
            photoPose=pose;showcasedSkill=-1;previewClip=null;
            HeroChoreography.Champion(lobbyActor,pose==1);
            var rig=lobbyActor.GetComponent<HeroChoreography>();
            if(rig!=null)rig.Laureate=pose==1 && (EpochLevel(EpochHero)>=6 || EpochWears(EpochHero));
            showcase[clip].time=0f;
            showcase[clip].wrapMode=WrapMode.Loop;
            showcase.CrossFade(clip,.12f);
        }

        private void ScrubStudio(Rect area,float s)
        {
            if(showcase==null || showcasedSkill<0 || previewClip==null)return;
            var state=showcase[previewClip];
            if(state==null || state.length<=0)return;
            float old=Mathf.Clamp01(state.normalizedTime);
            var title=area;title.height=28*s;
            PickerText(title,Label("EART_FRAME")+"  "+Mathf.RoundToInt(old*100)+"%",16,s,SeaGlass,TextAnchor.MiddleCenter);
            area.yMin+=32*s;
            float next=GUI.HorizontalSlider(area,old,0,.999f);
            if(Mathf.Abs(next-old)<.0001f)return;
            FreezePose(false);
            showcase.Play(previewClip);
            state.normalizedTime=next;
            showcase.Sample();
            previewAt=Time.unscaledTime-state.time;
            FreezePose(true);
        }

        private void DrawPhoto(Rect safe,float s)
        {
            float w=219*s;
            Rect A(bool right,int y,int h=61)=>new Rect(right?safe.xMax-w-12*s:safe.x+12*s,
                safe.center.y+(y-360)*s,w,h*s);
            bool Hit(bool right,int y,string text,bool gold=false)=>HomeButton(A(right,y),text,19,s,gold:gold);
            if(photoHidden)
            {
                if(GUI.Button(new Rect(0,0,Screen.width,Screen.height),GUIContent.none,GUIStyle.none))photoHidden=false;
                return;
            }
            var crop=ArenaArtPolicy.StudioCrop(Screen.width/(float)Screen.height,PhotoAspect);
            float edge=Screen.width*(1f-crop.Width)*.5f,bar=Screen.height*(1f-crop.Height)*.5f;
            var shade=new Color(0,0,0,.54f);
            if(edge>0)
            {
                BattleHud.Fill(new Rect(0,0,edge,Screen.height),shade);
                BattleHud.Fill(new Rect(Screen.width-edge,0,edge,Screen.height),shade);
            }
            if(bar>0)
            {
                BattleHud.Fill(new Rect(0,0,Screen.width,bar),shade);
                BattleHud.Fill(new Rect(0,Screen.height-bar,Screen.width,bar),shade);
            }
            PickerText(A(false,8),selectorNames[lobbyChoice],23,s,LobbyCream,TextAnchor.MiddleCenter);
            if(Hit(false,76,Label("EP_NEXT"))){CycleEpoch(1);return;}
            if(Hit(false,147,Label("EP_SCENE")+"  "+Label("EP_V"+(int)photoCourt)))
            {
                photoCourt=(HeroCatalog.Vista)(((int)photoCourt+1)%4);
                // Changing the backdrop must not re-trigger the entrance or
                // clear the flare pinned to a frozen ability.
                float entered=entryAt;
                string clip=previewClip;
                DressCourt(EpochHero);SetRiftLight(photoLight);
                entryAt=entered;previewClip=clip;return;
            }
            if(Hit(false,218,Label("EP_LIGHT")+"  "+Label("EP_V"+(int)photoLight)))
            {photoLight=(HeroCatalog.Vista)(((int)photoLight+1)%4);SetRiftLight(photoLight);return;}
            if(Hit(false,289,Label("EART_POSE")+" · "+Label(PhotoPoses[photoPose])+" ›"))
            {SetPhotoPose(showcasedSkill>=0?0:(photoPose+1)%PhotoPoses.Length);return;}
            for(int i=0;i<3;i++)
                if(Hit(false,360+i*71,Label(heroKits[EpochSlot].skills[i].name_key)))
                {
                    FreezePose(false);photoPose=0;
                    HeroChoreography.Champion(lobbyActor,false);
                    PreviewAbility(i);return;
                }
            ScrubStudio(A(false,562,72),s);
            if(Hit(false,635,Label("LEG_BACK"))){ExitEpoch();return;}
            if(Hit(true,30,Label(photoFreeze?"EP_PLAY":"EP_FREEZE"))){FreezePose(!photoFreeze);return;}
            if(Hit(true,101,photoTall?"9 × 16":"16 × 9"))photoTall=!photoTall;
            if(Hit(true,172,Label("EP_HIDE"))){photoHidden=true;return;}
            if(HasAttire(EpochHero) && Hit(true,243,Label(EpochWears(EpochHero)?"EP_BASE":"EP_TRY")))
            {
                fitting=EpochWears(EpochHero)?"":EpochHero;photoFreeze=false;photoPaused=0;
                PickLobbyHero(lobbyChoice);SetRiftLight(photoLight);SetPhotoPose(photoPose);return;
            }
            void SetSlider(int y,string text,ref float current,float limit)
            {
                PickerText(A(true,y,36),text,18,s,Sunlight,TextAnchor.MiddleCenter);
                current=GUI.HorizontalSlider(A(true,y+40,40),current,0,limit);
            }
            SetSlider(331,Label("EP_TURN")+"   "+Mathf.RoundToInt(photoYaw)+"°",ref photoYaw,360);
            SetSlider(421,Label("EP_ZOOM"),ref photoZoom,1);
            if(Hit(true,505,Label(FocusKeys[photoFocus])+"   ›"))
            {
                photoFocus=(photoFocus+1)%FocusKeys.Length;
                focusActor=null;
                photoZoom=photoFocus==0?0:.78f;
            }
            if(photoResult!=null)PickerText(A(true,568),photoResult,16,s,LobbyCream,TextAnchor.MiddleCenter);
            if(Hit(true,635,Label("LEG_SAVE"),true))TakeStudioPhoto();
        }

        private void TakeStudioPhoto()
        {
            if(battleCamera==null || Event.current.type==EventType.Repaint)return;
            var old=battleCamera.targetTexture;var active=RenderTexture.active;
            var aspect=battleCamera.aspect;
            RenderTexture rt=null;Texture2D frame=null;
            try
            {
                int w=photoTall?1080:1920,h=photoTall?1920:1080;
                rt=RenderTexture.GetTemporary(w,h,24,RenderTextureFormat.ARGB32);
                battleCamera.targetTexture=rt;battleCamera.aspect=w/(float)h;
                PlaceStudioCamera();FramePanorama();
                battleCamera.Render();RenderTexture.active=rt;
                frame=new Texture2D(w,h,TextureFormat.RGB24,false);
                frame.ReadPixels(new Rect(0,0,w,h),0,0,false);
                photoResult=StoreEpochPng(frame,"Arena-"+EpochHero,false);
            }
            catch(Exception){photoResult=Label("LEG_FAILURE");}
            finally
            {
                battleCamera.targetTexture=old;battleCamera.ResetAspect();
                if(Mathf.Abs(aspect-battleCamera.aspect)>.001f)battleCamera.aspect=aspect;
                RenderTexture.active=active;
                if(frame!=null)Destroy(frame);
                if(rt!=null)RenderTexture.ReleaseTemporary(rt);
                FrameStudio();
            }
        }
    }
}
