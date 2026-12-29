using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        private static readonly int HourId=Shader.PropertyToID("_RiftHour");
        private float lightHour=-1f;

        // The entire battle uses the baked key direction. A rotating sun
        // would contradict the projected forest shadows. Vary colour, fill
        // and strength instead, without additional lights or fog volumes.
        private readonly struct Atmosphere
        {
            internal readonly Color Sun,Sky,Grading;
            internal readonly float Strength,Lamps;
            internal Atmosphere(Color sun,Color sky,Color grade,float strength,float lamps)
            {Sun=sun;Sky=sky;Grading=grade;Strength=strength;Lamps=lamps;}
        }
        private static readonly Atmosphere[] Hours={
            new Atmosphere(new Color(1f,.865f,.724f),new Color(.51f,.63f,.78f),
                new Color(.004f,.035f,.055f),1.04f,.04f),
            new Atmosphere(new Color(1f,.96f,.86f),new Color(.46f,.61f,.72f),
                new Color(.035f,.041f,.018f),1.19f,0f),
            new Atmosphere(new Color(1f,.832f,.635f),new Color(.55f,.588f,.701f),
                new Color(.102f,.035f,-.076f),1.18f,.06f),
            new Atmosphere(new Color(1f,.717f,.557f),new Color(.53f,.52f,.739f),
                new Color(.16f,-.032f,-.06f),1.13f,.64f),
            new Atmosphere(new Color(.866f,.87f,1f),new Color(.404f,.543f,.813f),
                new Color(-.128f,-.046f,.151f),1.09f,1f)
        };

        private void UpdateDaylight()
        {
            if(courtLight || academy!=null || riftSun==null)return;
            var frame=projectedQa!=null?projectedPlayback.Current:null;
            if(projectedQa!=null?frame==null:sim==null)return;
            uint tick=frame!=null?frame.Tick:sim.TickIndex;
            float hour=LegendCycle.Hour(tick,MatchMotion.TickRate);
            // Ten updates per simulation second suffice for cloud gradients.
            // Re-evaluate immediately on a load governor transition.
            bool active=fineLevels[0]!=0 && fineLevels[8]>0 && ArtMotion && !mobileSurfaceReduced && !lightPressure;
            uint stamp=tick/3u;
            if(hour==lightHour && dayWeather==active && (!active || stamp==weatherStamp))return;
            weatherStamp=stamp;dayWeather=active;
            lightHour=hour;
            int first=Mathf.Min(Hours.Length-2,Mathf.FloorToInt(hour));
            float blend=hour-first;
            var a=Hours[first];
            var b=Hours[first+1];
            var key=-riftSun.transform.forward;
            Color sun=Color.Lerp(a.Sun,b.Sun,blend);
            Color sky=Color.Lerp(a.Sky,b.Sky,blend);
            Color grade=Color.Lerp(a.Grading,b.Grading,blend);
            float strength=Mathf.Lerp(a.Strength,b.Strength,blend);
            float lamps=Mathf.Lerp(a.Lamps,b.Lamps,blend);
            GradeWeather(tick,ref sun,ref sky,ref strength);
            if(frame==null && sim?.Expedition is { Giant:true, Phase:3 } fight &&
                sim.PlayerAt(fight.Rival).Alive && sim.CanSeeHero(sim.LocalTeam,fight.Rival))
            {
                sun=Color.Lerp(sun,new Color(1f,.55f,.29f),.63f);
                sky=Color.Lerp(sky,new Color(.19f,.43f,.52f),.48f);
            }
            riftSun.color=sun;
            riftSun.intensity=strength;
            RenderSettings.ambientSkyColor=sky;
            RenderSettings.ambientEquatorColor=Color.Lerp(sky,new Color(.49f,.376f,.346f),.51f);
            RenderSettings.ambientGroundColor=Color.Lerp(new Color(.26f,.31f,.24f),sky,.14f);
            Shader.SetGlobalVector(KeyId,new Vector4(key.x,key.y,key.z,strength/1.25f));
            Shader.SetGlobalVector(SunTintId,new Vector4(sun.r,sun.g,sun.b,0));
            Shader.SetGlobalVector(SkyTintId,new Vector4(sky.r,sky.g,sky.b,1));
            Shader.SetGlobalVector(HourId,new Vector4(grade.r,grade.g,grade.b,lamps));
        }
    }
}
