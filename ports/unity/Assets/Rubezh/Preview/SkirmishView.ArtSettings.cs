using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private const string ArtKey="Arena.Quality.v1",KickKey="Arena.ImpactCamera.v1",FilmKey="Arena.Cinematics.v1";
        internal static int ArtTier { get; private set; }=1;
        internal static bool ArtMotion=>ArtTier>0;
        internal static float ArtParticles=>ArenaArtPolicy.Particles(ArtTier);
        private const int NoPreset=-2;
        private int artPreference,artRequest=NoPreset;
        private int cameraKick;
        private bool showFilms;
        private float KickStrength=>cameraKick==1?1f:cameraKick==2?.5f:0f;
        public ArenaEdgeFilter edgeFilter;
        private int initialMip,initialSamples;
        private float initialLod;
        private SkinWeights initialSkin;
        private static readonly int LeavesId=Shader.PropertyToID("_JadeLeaves");
        private static readonly int QualityId=Shader.PropertyToID("_ArenaQuality");
        private static string ArtLabel(int tier)=>tier switch
        {0=>"ART_LOW",1=>"ART_MEDIUM",2=>"ART_HIGH",3=>"ART_ULTRA",_=>"ART_AUTO"};

        private void ReadArtSettings()
        {
            ReadFine();
            artPreference=ArenaArtPolicy.Saved(PlayerPrefs.GetInt(ArtKey,ArenaArtPolicy.Auto));
            hapticEnabled=PlayerPrefs.GetInt(HapticKey,0)!=0;
            cameraKick=Mathf.Clamp(PlayerPrefs.GetInt(KickKey,0),0,2);
            showFilms=PlayerPrefs.GetInt(FilmKey,1)!=0;
            initialLod=QualitySettings.lodBias;
            initialSkin=QualitySettings.skinWeights;
            initialSamples=QualitySettings.antiAliasing;
            initialMip=QualitySettings.globalTextureMipmapLimit;
        }

        private int ResolveArtLevel()=>ArenaArtPolicy.Resolve(artPreference,
            SystemInfo.systemMemorySize,SystemInfo.graphicsShaderLevel,
            mobileSurfaceReduced || mobileGovernor?.ReducedSurface==true);

        private void ApplyArtSettings(bool reduced=false)
        {
            ArtTier=reduced?0:ResolveArtLevel();
            int model=fineLevels[11]==4?ArtTier:ArenaArtPolicy.Resolve(fineLevels[11],
                SystemInfo.systemMemorySize,SystemInfo.graphicsShaderLevel,reduced || mobileSurfaceReduced);
            QualitySettings.lodBias=model switch{0=>.60f,1=>.87f,2=>1.15f,_=>1.65f};
            QualitySettings.skinWeights=model<=1?SkinWeights.TwoBones:SkinWeights.FourBones;
            Shader.SetGlobalFloat(LeavesId,reduced?0:fineLevels[6]*.5f);
            Shader.SetGlobalFloat(QualityId,ArtTier);
            if(ArtTier==0)Shader.EnableKeyword(LowTerrainKeyword);
            else Shader.DisableKeyword(LowTerrainKeyword);
            if(edgeFilter!=null)edgeFilter.enabled=ArtTier>0 && fineLevels[7]>0 && (ArtTier==1||fineLevels[7]==1) && edgeFilter.filter!=null &&
                edgeFilter.filter.shader.isSupported;
            // Do not reload textures in combat. Mip selection only affects
            // mipmapped art, not the HUD, visibility texture or light data.
            if(!reduced)
            {
                int level=ArenaArtPolicy.Mip(ArtTier);
                if(QualitySettings.globalTextureMipmapLimit!=level)
                    QualitySettings.globalTextureMipmapLimit=level;
            }
            int samples=fineLevels[7]==2?ArenaArtPolicy.Samples(ArtTier):0;
            if(battleCamera!=null)battleCamera.allowMSAA=samples>0;
            if(QualitySettings.antiAliasing!=samples)QualitySettings.antiAliasing=samples;
            QualitySettings.shadowResolution=ArtTier switch
            {
                0=>ShadowResolution.Low,3=>ShadowResolution.High,_=>ShadowResolution.Medium
            };
            ConfigureRiftShadows();
        }

        private void ResetArtSettings()
        {
            Shader.DisableKeyword(LowTerrainKeyword);
            CloseArtTrial();
            QualitySettings.lodBias=initialLod;
            QualitySettings.skinWeights=initialSkin;
            Shader.SetGlobalFloat(LeavesId,1);
            Shader.SetGlobalFloat(QualityId,0);
            if(QualitySettings.antiAliasing!=initialSamples)QualitySettings.antiAliasing=initialSamples;
            if(QualitySettings.globalTextureMipmapLimit!=initialMip)QualitySettings.globalTextureMipmapLimit=initialMip;
        }

        private void ApplyArtRequest()
        {
            AdvanceArtTrial();
            if(artRequest==NoPreset || Input.touchCount!=0 || Input.GetMouseButton(0))return;
            int request=artRequest;
            artRequest=NoPreset;
            if(sim!=null||qaStress?.Running==true||projectedQa!=null||academy!=null)return;
            SaveDevicePerformance();
            artPreference=request;
            PlayerPrefs.SetInt(ArtKey,request);
            if(Application.isMobilePlatform)
            {
                int tier=ResolveArtLevel();
                renderLimit=ArenaArtPolicy.Edge(tier,Mathf.Min(mobileNativeWidth,mobileNativeHeight));
                PlayerPrefs.SetInt(RenderLimitKey,renderLimit);
                ApplyRenderLimit();
            }
            PlayerPrefs.Save();
            ApplyArtSettings();
            qaReport=null;qaReportDirty=false;LoadDevicePerformance();
        }

        private void DrawArtSettings(Rect safe,float s)
        {
            if(fineOpen){DrawFine(safe,s);return;}
            if(CloseHomeWindow(safe,958*s,646*s,s,Label("HD_GRAPHICS"))){BackHomePanel();return;}
            Rect At(float x,float y,float w,float h)=>new Rect(safe.center.x+x*s,safe.center.y+y*s,w*s,h*s);
            for(int i=0;i<5;i++)
            {
                int value=i-1;
                if(HomeButton(At(-436+i*176,-205,168,74),Label(ArtLabel(value)),21,s,gold:artPreference==value))
                {artRequest=value;return;}
            }
            string effective=Label("UX_ACTIVE")+"   "+Label(ArtLabel(ArtTier))+"    ·    "+Screen.width+" × "+Screen.height;
            PickerText(At(-428,-121,856,44),effective,22,s,SeaGlass,TextAnchor.MiddleCenter);
            bool mobile=Application.isMobilePlatform;
            if(mobile && HomeButton(At(-436,-65,428,73),Label("ART_RES")+"   "+renderLimit+"p  ›",21,s))
            {changeRenderLimit=true;return;}
            if(mobile && HomeButton(At(8,-65,428,73),Label("UNITY_QA_FPS_CAP")+"  "+Application.targetFrameRate+"  ›",21,s))
            {CycleFrameCap();return;}
            string Toggle(bool state)=>Label(state?"ART_ON":"ART_OFF");
            // Existing 0 and 1 still mean disabled and original intensity.
            string strength=cameraKick==0?Label("ART_OFF"):cameraKick==1?"100%":"50%";
            if(HomeButton(At(-436,25,428,73),Label("ART_SHAKE")+"  ·  "+strength+"  ›",20,s,gold:cameraKick>0))
            {cameraKick=(cameraKick+2)%3;PlayerPrefs.SetInt(KickKey,cameraKick);PlayerPrefs.Save();return;}
            if(HomeButton(At(8,25,428,73),Label("ART_FILM")+"  ·  "+Toggle(showFilms),20,s,gold:showFilms))
            {showFilms=!showFilms;PlayerPrefs.SetInt(FilmKey,showFilms?1:0);PlayerPrefs.Save();return;}
            PickerText(At(-436,116,544,46),Label(ArtTier switch
            {0=>"ART_LOW_NOTE",1=>"ART_MID_NOTE",2=>"ART_HIGH_NOTE",_=>"ART_TOP_NOTE"}),20,s,LobbyCream,TextAnchor.MiddleCenter);
            PickerText(At(-436,164,544,38),Label("ART_ADAPT"),17,s,LobbyQuiet,TextAnchor.MiddleCenter);
            if(HomeButton(At(124,121,312,77),EpochText("EART_TUNING")+"  ›",20,s,gold:true))
            {fineOpen=true;return;}
            if(mobile && HomeButton(At(-436,223,428,66),Label("LEG_HAPTIC")+"  ·  "+Toggle(hapticEnabled),20,s,gold:hapticEnabled))
            {hapticEnabled=!hapticEnabled;PlayerPrefs.SetInt(HapticKey,hapticEnabled?1:0);PlayerPrefs.Save();return;}
            if(qaReport!=null && HomeButton(At(mobile?8:-214,223,428,66),Label("UX_DIAGNOSTICS"),20,s,HomeIcon.Stats))
                lobbyDiagnostics=true;
        }
    }
}
