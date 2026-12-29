using UnityEngine;
using UnityEngine.Rendering;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public Light riftSun,courtRim,courtFill;
        public Renderer riftShafts;
        public Texture2D riftCanopy;
        private static readonly int KeyId=Shader.PropertyToID("_RiftKey");
        private static readonly int SunTintId=Shader.PropertyToID("_RiftSunTint");
        private static readonly int SkyTintId=Shader.PropertyToID("_RiftSkyTint");
        private static readonly int RimTintId=Shader.PropertyToID("_RiftRimTint");
        private static readonly int LightMapId=Shader.PropertyToID("_RiftLightMap");
        private bool courtLight,fullRiftLight;
        private Vector3 shadeAxis=new Vector3(-.573576f,0,.819152f);

        // Only change the rig when the venue changes. The directional light
        // also drives the cloth, armour, leaves, masonry and ground shaders.
        private void SetRiftLight(HeroCatalog.Vista? venue)
        {
            if(riftSun==null)return;
            courtLight=venue.HasValue;
            lightHour=-1f;
            Shader.SetGlobalVector(HourId,Vector4.zero);
            Shader.SetGlobalVector(FrontId,Vector4.zero);
            Shader.SetGlobalVector(GustId,Vector4.zero);
            Shader.SetGlobalVector(EmberId,Vector4.zero);
            float elevation=55f,yaw=-35f,intensity=1.15f;
            Color sun=new Color(1f,.91f,.78f),sky=new Color(.48f,.57f,.69f);
            Color horizon=new Color(.37f,.45f,.40f),bounce=new Color(.26f,.31f,.24f);
            Color rim=new Color(1f,.69f,.34f),fill=new Color(.40f,.74f,1f);
            if(courtLight)
            {
                switch(venue.Value)
                {
                    case HeroCatalog.Vista.Moon:
                        elevation=47f; yaw=-51f; intensity=1.02f;
                        sun=new Color(.78f,.87f,1f); sky=new Color(.43f,.52f,.82f);
                        horizon=new Color(.42f,.34f,.58f); bounce=new Color(.25f,.19f,.32f);
                        rim=new Color(.40f,.77f,1f); fill=new Color(.93f,.57f,.98f);
                        break;
                    case HeroCatalog.Vista.Lotus:
                        elevation=56f; yaw=34f; intensity=1.12f;
                        sun=new Color(1f,.96f,.80f); sky=new Color(.47f,.73f,.79f);
                        horizon=new Color(.32f,.54f,.48f); bounce=new Color(.27f,.36f,.25f);
                        rim=new Color(.36f,1f,.78f); fill=new Color(1f,.79f,.54f);
                        break;
                    case HeroCatalog.Vista.Forge:
                        elevation=26f; yaw=-58f; intensity=1.23f;
                        sun=new Color(1f,.69f,.43f); sky=new Color(.51f,.54f,.65f);
                        horizon=new Color(.66f,.36f,.25f); bounce=new Color(.60f,.25f,.12f);
                        rim=new Color(1f,.37f,.12f); fill=new Color(.48f,.64f,.95f);
                        break;
                    default:
                        elevation=33f; yaw=43f; intensity=1.19f;
                        sun=new Color(1f,.84f,.62f); sky=new Color(.56f,.67f,.83f);
                        horizon=new Color(.64f,.49f,.41f); bounce=new Color(.41f,.31f,.23f);
                        break;
                }
                if(courtRim!=null)courtRim.color=rim;
                if(courtFill!=null)courtFill.color=fill;
            }

            riftSun.transform.rotation=Quaternion.Euler(elevation,yaw,0);
            riftSun.color=sun;
            riftSun.intensity=intensity;
            riftSun.shadowStrength=courtLight?.82f:.74f;
            riftSun.shadowBias=courtLight?.032f:.048f;
            riftSun.shadowNormalBias=courtLight?.24f:.35f;
            RenderSettings.ambientMode=AmbientMode.Trilight;
            RenderSettings.ambientSkyColor=sky;
            RenderSettings.ambientEquatorColor=horizon;
            RenderSettings.ambientGroundColor=bounce;
            var key=-riftSun.transform.forward;
            if(!courtLight)shadeAxis=new Vector3(-key.x,0,-key.z).normalized;
            Shader.SetGlobalVector(KeyId,new Vector4(key.x,key.y,key.z,intensity/1.25f));
            Shader.SetGlobalVector(SunTintId,new Vector4(sun.r,sun.g,sun.b,courtLight?1f:0f));
            Shader.SetGlobalVector(SkyTintId,new Vector4(sky.r,sky.g,sky.b,1));
            Shader.SetGlobalVector(RimTintId,new Vector4(rim.r,rim.g,rim.b,courtLight?.65f:0f));
            // Bind just one map. The model samples either its own panorama
            // in the court or packed canopy coverage on the battlefield.
            Texture2D map=riftCanopy;
            if(courtLight)
            {
                int slot=(int)venue.Value;
                map=courtSkies!=null && slot<courtSkies.Length ? courtSkies[slot] : null;
            }
            Shader.SetGlobalTexture(LightMapId,map!=null?map:Texture2D.blackTexture);
            ConfigureRiftShadows();
        }

        private void ConfigureRiftShadows()
        {
            bool mobile=Application.isMobilePlatform;
            fullRiftLight=ArtTier>=2 && (!mobile || renderLimit>=720);
            if(mobileSurfaceReduced)return;
            QualitySettings.shadows=fineLevels[1]==0?ShadowQuality.Disable:
                fullRiftLight && fineLevels[1]==2?ShadowQuality.All:ShadowQuality.HardOnly;
            QualitySettings.shadowDistance=courtLight?10f:ArenaArtPolicy.ShadowRange(ArtTier);
        }

        private void ShowRiftLight()
        {
            UpdateDaylight();
            if(riftShafts==null)return;
            bool show=fullRiftLight && !mobileSurfaceReduced && !courtLight &&
                academy==null && (sim!=null || projectedQa!=null);
            if(riftShafts.enabled!=show)riftShafts.enabled=show;
        }

        private static void ClearRiftLight()
        {
            Shader.SetGlobalTexture(LightMapId,null);
            Shader.SetGlobalVector(FrontId,Vector4.zero);
            Shader.SetGlobalVector(GustId,Vector4.zero);
            Shader.SetGlobalVector(EmberId,Vector4.zero);
            Shader.SetGlobalVector(KeyId,Vector4.zero);
            Shader.SetGlobalVector(HourId,Vector4.zero);
            Shader.SetGlobalVector(SunTintId,Vector4.zero);
            Shader.SetGlobalVector(SkyTintId,Vector4.zero);
            Shader.SetGlobalVector(RimTintId,Vector4.zero);
        }
    }
}
