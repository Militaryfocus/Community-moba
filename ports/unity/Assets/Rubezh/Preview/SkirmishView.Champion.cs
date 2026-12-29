using System;
using UnityEngine;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private bool championPanel,savingChampion,highlightSeeking;
        private int championSeat,highlightCount;
        private GameObject winnerModel;
        private Camera winnerCamera;
        private RenderTexture winnerImage;
        private string saveNote;
        private readonly int[] bestScenes=new int[3];
        private readonly string[] sceneCaptions=new string[3];
        private static ReplayTape highlightTape;
        private static int highlightIndex=-1,highlightSeat=-1;
        private int leadSeat=-1;
        private readonly System.Collections.Generic.List<int> sceneSeats=new System.Collections.Generic.List<int>(128);
        private int[] storyKills,storyDeaths;
        private bool[] standing;

        private void BeginSceneTracking()
        {
            sceneSeats.Clear();
            if(recording==null || ReadOnlyView || practice!=null || qaStressScene)return;
            storyKills=new int[sim.PlayerCount];storyDeaths=new int[sim.PlayerCount];
            standing=new bool[lanes?.Objectives.BuildingCount??0];
            for(int i=0;i<standing.Length;i++)standing[i]=lanes.Objectives.BuildingAt(i).Health>0;
        }

        // Save an allied camera suggestion in memory only. Neither tape
        // format nor simulation checkpoints depend on the viewing direction.
        private void TrackScene()
        {
            if(recording==null || storyKills==null || sceneSeats.Count>=recording.MarkerCount)return;
            var mark=recording.MarkerAt(sceneSeats.Count);
            int focus=-1;
            for(int i=0;i<sim.PlayerCount;i++)
            {
                if(sim.PlayerAt(i).Hero.Spec.Team!=sim.LocalTeam)continue;
                var row=sim.ResultRow(i);
                if(row.Kills>storyKills[i])focus=i;
                else if(row.Deaths>storyDeaths[i] && focus<0)focus=i;
                storyKills[i]=row.Kills;storyDeaths[i]=row.Deaths;
            }
            System.Numerics.Vector2? objective=null;
            for(int i=0;i<standing.Length;i++)
            {
                var b=lanes.Objectives.BuildingAt(i);
                if(standing[i] && b.Health<=0)objective=b.Position;
                standing[i]=b.Health>0;
            }
            if(mark.Has(ReplayEvent.Guardian) && sim.Guardian is {} boss)objective=boss.Position;
            if(mark.Has(ReplayEvent.River) && sim.Neutrals?.Spirit is {} river && sim.CanSeePoint(sim.LocalTeam,river.Position,river.Radius))
                objective=river.Position;
            if(objective.HasValue)focus=NearestLivingAlly(objective.Value);
            if(mark.Has(ReplayEvent.Death))focus=playerIndex;
            sceneSeats.Add(focus);
        }

        private void FrameHighlight()
        {
            if(leadSeat>=0 && leadSeat<sim.PlayerCount && sim.PlayerAt(leadSeat).Alive &&
                sim.PlayerAt(leadSeat).Hero.Spec.Team==sim.LocalTeam)observerIndex=leadSeat;
            leadSeat=-1;
        }

        private void StartHighlight(ReplayTape tape)
        {
            int k=highlightIndex;
            bool selected=highlightTape==tape;
            highlightTape=null;highlightIndex=-1;leadSeat=selected?highlightSeat:-1;highlightSeat=-1;
            if(!selected || replayPlayback==null || !replayPlayback.SeekHighlight(k))return;
            highlightSeeking=replayPlayback.Seeking.HasValue;
            if(highlightSeeking)SetMatchPause(true);else FrameHighlight();
        }

        private void ResumeHighlight()
        {
            if(!highlightSeeking || replayPlayback.Seeking.HasValue)return;
            highlightSeeking=false;
            FrameHighlight();
            if(!replayPlayback.Diverged && !qaApplicationPaused && qaApplicationFocused)SetMatchPause(false);
        }

        private void ChooseScenes()
        {
            highlightCount=0;
            if(lastReplay?.Complete!=true || recording!=null || ReadOnlyView || !CompatibleReplay(lastReplay))return;
            int n=lastReplay.MarkerCount;
            var ticks=new int[n];var scores=new int[n];
            for(int i=0;i<n;i++)
            {
                var m=lastReplay.MarkerAt(i);
                ticks[i]=m.Tick;
                scores[i]=(m.Has(ReplayEvent.Siege)?10:0)+(m.Has(ReplayEvent.Guardian)?6:0)+
                    (m.Has(ReplayEvent.River)?3:0)+(m.Has(ReplayEvent.Tower)?4:0)+
                    (m.Has(ReplayEvent.Kill)?3:0)+(m.Has(ReplayEvent.Death)?2:0);
            }
            highlightCount=LegendRules.Pick(ticks,scores,n,MatchMotion.TickRate,bestScenes);
            for(int j=0;j<highlightCount;j++)
            {
                var m=lastReplay.MarkerAt(bestScenes[j]);
                int sec=m.Tick/MatchMotion.TickRate;
                string key=m.Has(ReplayEvent.Siege)?"UNITY_REPLAY_SIEGE":m.Has(ReplayEvent.Guardian)?"UNITY_REPLAY_GUARDIAN":
                    m.Has(ReplayEvent.Tower)?"UNITY_REPLAY_TOWER":m.Has(ReplayEvent.River)?"UNITY_REPLAY_RIVER":
                    m.Has(ReplayEvent.Death)?"UNITY_REPLAY_DEATH":"UNITY_REPLAY_KILL";
                sceneCaptions[j]=$"{sec/60:00}:{sec%60:00}   "+Label(key);
            }
        }

        private int ChooseChampion()
        {
            var final=sim.FinalResult;
            int chosen=0;
            double top=-1;
            for(int team=0;team<=1;team++)
            {
                if(final.Winner.HasValue && final.Winner.Value!=team)continue;
                double damage=0,protection=0,objectives=0;
                for(int i=0;i<sim.PlayerCount;i++)
                {
                    if(final.Players[i].Team!=team)continue;
                    var a=sim.CombatAuditAt(i);
                    damage+=final.Players[i].Damage;
                    protection+=a.Heal+a.ShieldAbsorbed+a.GuardPrevented;
                    objectives+=a.NeutralDamage+a.BuildingDamage;
                }
                for(int i=0;i<sim.PlayerCount;i++)
                {
                    var r=final.Players[i];
                    if(r.Team!=team)continue;
                    var a=sim.CombatAuditAt(i);
                    double score=LegendRules.Merit(r.Kills,r.Assists,r.Deaths,LegendRules.Share(r.Damage,damage),
                        LegendRules.Share(a.Heal+a.ShieldAbsorbed+a.GuardPrevented,protection),
                        LegendRules.Share(a.NeutralDamage+a.BuildingDamage,objectives));
                    if(score<=top)continue;
                    top=score;chosen=i;
                }
            }
            return chosen;
        }

        private void OpenChampion()
        {
            if(championPanel || sim.FinalResult==null)return;
            championPanel=true;saveNote=null;
            championSeat=ChooseChampion();
            ChooseScenes();
            BuildWinner();
        }

        private void BuildWinner()
        {
            if(!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGB32))return;
            int slot=chronicleSlots[championSeat];
            int dim=ArtTier switch{0=>320,1=>448,2=>576,_=>720};
            winnerImage=new RenderTexture(dim,dim,16,RenderTextureFormat.ARGB32);
            if(!winnerImage.Create()){DropChampion();return;}
            var center=new Vector3(512,0,512);
            winnerModel=Instantiate(avatars[slot],center,Quaternion.LookRotation(new Vector3(.18f,0,-1)));
            DressPortrait(winnerModel,slot,!ReadOnlyView && championSeat==playerIndex);
            foreach(var t in winnerModel.GetComponentsInChildren<Transform>(true))t.gameObject.layer=28;
            foreach(var lod in winnerModel.GetComponentsInChildren<LODGroup>(true))lod.ForceLOD(0);
            var anim=winnerModel.GetComponentInChildren<Animation>(true);
            HeroChoreography.Attach(winnerModel,anim,heroKits[slot].id,true);
            if(anim!=null && anim.GetClip("idle")!=null)
            {anim.Stop();anim["idle"].wrapMode=WrapMode.Loop;anim.Play("idle");}
            HeroChoreography.Champion(winnerModel);
            var winnerRig=winnerModel.GetComponent<HeroChoreography>();
            if(winnerRig!=null && !ReadOnlyView && championSeat==playerIndex)
                winnerRig.Laureate=EpochLevel(heroKits[slot].id)>=6;
            winnerCamera=new GameObject("MVP").AddComponent<Camera>();
            bool spear=heroKits[slot].id=="ratibor";
            winnerCamera.transform.position=center+(spear?new Vector3(0,1.29f,-5.7f):new Vector3(0,1.14f,-4.7f));
            winnerCamera.cullingMask=1<<28;
            winnerCamera.targetTexture=winnerImage;
            winnerCamera.clearFlags=CameraClearFlags.SolidColor;
            winnerCamera.backgroundColor=Color.clear;
            winnerCamera.useOcclusionCulling=false;
            winnerCamera.fieldOfView=spear?33:31;winnerCamera.nearClipPlane=.1f;winnerCamera.farClipPlane=10;
            winnerCamera.allowHDR=false;winnerCamera.allowMSAA=false;
        }

        private void DropChampion()
        {
            if(winnerCamera!=null)
            {winnerCamera.enabled=false;winnerCamera.targetTexture=null;Destroy(winnerCamera.gameObject);winnerCamera=null;}
            if(winnerModel!=null){Destroy(winnerModel);winnerModel=null;}
            if(winnerImage!=null){winnerImage.Release();Destroy(winnerImage);winnerImage=null;}
        }

        private void CloseChampion()
        {
            epochCard=false;championPanel=false;
            DropChampion();
        }

        private void DrawChampion()
        {
            var panel=ResultPanel(1000,658);
            float s=Scale;
            Rect At(float x,float y,float w,float h)=>new Rect(panel.x+x*s,panel.y+y*s,w*s,h*s);
            int i=championSeat,slot=chronicleSlots[i];
            var r=sim.FinalResult.Players[i];
            var a=sim.CombatAuditAt(i);
            var crop=At(24,18,952,392);
            if(Event.current.type==EventType.Repaint)
            {
                Backdrop(crop,slot);
                BattleHud.Fill(At(24,18,952,3),Sunlight);
                BattleHud.Fill(At(24,407,952,3),Sunlight);
                if(winnerImage!=null)GUI.DrawTexture(At(38,21,386,386),winnerImage);
                else DrawHeroPortrait(At(83,95,286,237),slot,Sunlight);
                void Line(int top,string text,int size,Color color)=>
                    PickerText(At(424,top,528,45),text,size,s,color);
                Line(43,"MVP     ·     "+Label(r.Team==0?"UNITY_END_BLUE":"UNITY_END_RED"),28,Sunlight);
                Line(98,resultNames[i],37,LobbyCream);
                Line(151,$"K / D / A      {r.Kills}  /  {r.Deaths}  /  {r.Assists}",25,SeaGlass);
                Line(204,Label("UNITY_END_DAMAGE")+"     "+r.Damage,21,LobbyCream);
                Line(248,Label("LEG_AID")+"     "+(a.Heal+a.ShieldAbsorbed+a.GuardPrevented).ToString("0"),21,LobbyCream);
                Line(292,Label("LEG_GOALS")+"     "+(a.NeutralDamage+a.BuildingDamage).ToString("0"),21,LobbyCream);
                Line(341,Label("RESULT_GOLD")+"     "+r.Gold,21,Sunlight);
            }
            ResultLine(panel,416,42,Label(highlightCount>0?"LEG_SCENES":"LEG_NO_TAPE"),20,SeaGlass);
            for(int k=0;k<highlightCount;k++)
            {
                float width=936f/highlightCount;
                if(!HomeButton(At(36+k*width,461,width-8,63),sceneCaptions[k],18,s))continue;
                highlightIndex=bestScenes[k];highlightTape=lastReplay;
                highlightSeat=highlightIndex<sceneSeats.Count?sceneSeats[highlightIndex]:-1;
                CloseChampion();OpenLastReplay();return;
            }
            if(saveNote!=null)ResultLine(panel,526,38,saveNote,17,LobbyCream);
            if(HomeButton(At(46,568,274,66),Label("LEG_BACK"),21,s)){CloseChampion();return;}
            DrawEpochCardButton(At(334,568,314,66));
            if(HomeButton(At(662,568,292,66),Label("LEG_SAVE"),20,s,gold:true) && !savingChampion)
                StartCoroutine(SaveChampion(crop));
        }

        private System.Collections.IEnumerator SaveChampion(Rect card)
        {
            savingChampion=true;
            yield return new WaitForEndOfFrame();
            if(!championPanel || qaApplicationPaused || !qaApplicationFocused){savingChampion=false;yield break;}
            CaptureChampion(card);
            savingChampion=false;
        }

        private void CaptureChampion(Rect card,string prefix="Arena-MVP")
        {
            Texture2D image=null;
            try
            {
                int w=Mathf.FloorToInt(card.width),h=Mathf.FloorToInt(card.height);
                image=new Texture2D(w,h,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(Mathf.Round(card.x),Screen.height-Mathf.Round(card.yMax),w,h),0,0,false);
                var bytes=ImageConversion.EncodeToPNG(image);
                string name=prefix+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+".png";
                if(SaveGallery(name,bytes))saveNote=Label("LEG_GALLERY");
                else
                {
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(Application.persistentDataPath,prefix+".png"),bytes);
                    saveNote=Label("LEG_FILE")+"   ·   "+prefix+".png";
                }
            }
            catch(Exception){saveNote=Label("LEG_FAILURE");}
            finally
            {
                if(image!=null)Destroy(image);
            }
        }

        private static bool SaveGallery(string name,byte[] data)=>SaveGallery(name,data,false,out _);

        private static bool SaveGallery(string name,byte[] data,bool share,out bool opened)
        {
            opened=false;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var sdk=new AndroidJavaClass("android.os.Build$VERSION");
                if(sdk.GetStatic<int>("SDK_INT")<29)return false;
                using var unity=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity=unity.GetStatic<AndroidJavaObject>("currentActivity");
                using var resolver=activity.Call<AndroidJavaObject>("getContentResolver");
                using var images=new AndroidJavaClass("android.provider.MediaStore$Images$Media");
                using var collection=images.GetStatic<AndroidJavaObject>("EXTERNAL_CONTENT_URI");
                using var values=new AndroidJavaObject("android.content.ContentValues");
                values.Call("put","_display_name",name);
                values.Call("put","mime_type","image/png");
                values.Call("put","relative_path","Pictures/Arena");
                values.Call("put","is_pending","1");
                using var uri=resolver.Call<AndroidJavaObject>("insert",collection,values);
                if(uri==null)return false;
                bool published=false;
                try
                {
                    using var stream=resolver.Call<AndroidJavaObject>("openOutputStream",uri);
                    var signed=new sbyte[data.Length];
                    Buffer.BlockCopy(data,0,signed,0,data.Length);
                    try{stream.Call("write",signed);}
                    finally{stream.Call("close");}
                    values.Call("clear");
                    values.Call("put","is_pending","0");
                    published=resolver.Call<int>("update",uri,values,null,null)>0;
                    if(published && share)
                    {
                        try
                        {
                            using var intent=new AndroidJavaObject("android.content.Intent","android.intent.action.SEND");
                            using var type=intent.Call<AndroidJavaObject>("setType","image/png");
                            using var flags=intent.Call<AndroidJavaObject>("addFlags",1);
                            using var extra=intent.Call<AndroidJavaObject>("putExtra","android.intent.extra.STREAM",uri);
                            using var chooser=intent.CallStatic<AndroidJavaObject>("createChooser",intent,"Arena");
                            activity.Call("startActivity",chooser);opened=true;
                        }
                        catch(Exception){Debug.LogWarning("Arena: chooser unavailable; PNG saved");}
                    }
                    return published;
                }
                finally
                {
                    if(!published)resolver.Call<int>("delete",uri,null,null);
                }
            }
            catch(Exception){return false;}
#else
            return false;
#endif
        }
    }
}
