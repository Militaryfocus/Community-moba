using System;

namespace Rubezh.Preview
{
    // Presets are ceilings, never a promise about the device's frame rate.
    internal static class ArenaArtPolicy
    {
        internal const int Auto=-1;
        internal static int Saved(int value)=>value>=Auto && value<=3 ? value : Auto;
        internal static int Resolve(int preference,int ram,int shaderLevel,bool reduced)
        {
            if(reduced || shaderLevel<30)return 0;
            int request=Saved(preference);
            if(request==Auto)
                request=ram<3000 ? 0 : ram<5500 ? 1 : 2;
            if(shaderLevel<35 || ram<3000)return Math.Min(request,1);
            return ram<5500?Math.Min(request,2):request;
        }
        internal static int Edge(int tier,int nativeSize)=>
            MobileRenderBudget.Available(tier switch {0=>600,1=>720,2=>900,_=>1080},nativeSize);
        internal static float Particles(int tier)=>tier switch {0=>.30f,1=>.60f,2=>.85f,_=>1f};
        internal static int Samples(int tier)=>tier<2?0:tier==2?2:4;
        internal static int Mip(int tier)=>tier==0?2:tier==1?1:0;
        internal static int ShadowRange(int tier)=>tier switch {0=>24,1=>26,2=>30,_=>34};
        // Preview the same frustum that the studio renders to the PNG.
        // On tablets a landscape crop occupies less than the screen height.
        internal static (float Width,float Height) StudioCrop(float screenAspect,float targetAspect)
        {
            if(screenAspect<=0 || targetAspect<=0)return (1,1);
            return (Math.Min(1f,targetAspect/screenAspect),Math.Min(1f,screenAspect/targetAspect));
        }
        internal static float StudioField(float fov,float fraction)
        {
            if(fraction>=1f || fraction<=0f)return fov;
            const double halfDegree=Math.PI/360;
            return (float)(Math.Atan(Math.Tan(fov*halfDegree)/fraction)/halfDegree);
        }
        internal static bool AllowCamera(bool enabled,bool handsFree,bool aiming,bool locked,bool paused,bool observe)=>
            enabled && handsFree && !aiming && !locked && !paused && !observe;
    }
}
